"""Read the reporting views into a Tableau extract and package it with till.twb as till.twbx.

    python mysql-ops/tableau/export_extract.py                 # writes mysql-ops/tableau/till.twbx
    python mysql-ops/tableau/export_extract.py --out out/till.twbx

The database has to be built first (python mysql-ops/opslib.py). Connection settings are the ones opslib.py reads.
"""

from __future__ import annotations

import argparse
import sys
import tempfile
import zipfile
from datetime import date
from pathlib import Path

from tableauhyperapi import NOT_NULLABLE, NULLABLE, Connection, CreateMode, HyperProcess, Inserter, SqlType, TableDefinition, TableName, Telemetry

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))

import opslib  # noqa: E402

WORKBOOK = HERE / "till.twb"
EXTRACT_IN_PACKAGE = "Data/Extracts/till.hyper"  # the path till.twb connects to
WINDOW_DAYS, COVER_DAYS = 30, 14

INT, TEXT, DATE, MONEY, NUMBER = SqlType.big_int(), SqlType.text(), SqlType.date(), SqlType.numeric(18, 2), SqlType.double()


def column(name: str, kind: SqlType, *, nullable: bool = False) -> TableDefinition.Column:
    return TableDefinition.Column(name, kind, NULLABLE if nullable else NOT_NULLABLE)


TABLES = {
    "daily_sales": [
        column("sale_day", DATE), column("sales_count", INT), column("line_count", INT),
        column("net_revenue", MONEY), column("cost", MONEY),
    ],
    "item_sales": [
        column("sale_month", DATE), column("item_id", INT), column("item", TEXT), column("category", TEXT),
        column("quantity", NUMBER), column("net_revenue", MONEY), column("cost", MONEY),
    ],
    "reorder": [
        column("location", TEXT), column("item_id", INT), column("item", TEXT), column("supplier", TEXT, nullable=True),
        column("on_hand", NUMBER), column("reorder_level", NUMBER), column("sold_30_days", NUMBER),
        column("days_of_cover", NUMBER, nullable=True), column("suggested_order", NUMBER),
    ],
}


def rows(conn) -> dict[str, list[list]]:
    """The rows of each extract table, in the column order of TABLES."""
    daily = opslib.query(conn, "SELECT sale_day, sales_count, line_count, net_revenue, cost FROM v_daily_sales ORDER BY sale_day")
    items = opslib.query(conn, """SELECT sale_month, item_id, name, category, quantity, net_revenue, cost
        FROM v_item_monthly_sales ORDER BY sale_month, item_id""")
    as_of = opslib.query(conn, "SELECT DATE(MAX(sale_time)) + INTERVAL 1 DAY FROM ospos_sales")[0][0]
    reorder = []
    for location_id, location in opslib.query(conn, "SELECT location_id, location_name FROM ospos_stock_locations WHERE deleted = 0 ORDER BY 1"):
        for row in opslib.query(conn, "CALL sp_reorder_report(%s, %s, %s, %s)", (location_id, as_of, WINDOW_DAYS, COVER_DAYS)):
            reorder.append([location, *row])
    # tillcarry's connection returns dates as text. DECIMAL quantities become floats for the double columns; money stays Decimal.
    return {
        "daily_sales": [[date.fromisoformat(r[0]), *r[1:]] for r in daily],
        "item_sales": [[date.fromisoformat(r[0]), *r[1:4], float(r[4]), *r[5:]] for r in items],
        "reorder": [[*r[:4], *(None if v is None else float(v) for v in r[4:])] for r in reorder],
    }


def write_hyper(path: Path, data: dict[str, list[list]]) -> None:
    with tempfile.TemporaryDirectory() as logs:
        with HyperProcess(Telemetry.DO_NOT_SEND_USAGE_DATA_TO_TABLEAU, parameters={"log_dir": logs}) as hyper:
            with Connection(hyper.endpoint, path, CreateMode.CREATE_AND_REPLACE) as extract:
                extract.catalog.create_schema("Extract")
                for name, columns in TABLES.items():
                    table = TableDefinition(TableName("Extract", name), columns)
                    extract.catalog.create_table(table)
                    with Inserter(extract, table) as inserter:
                        inserter.add_rows(data[name])
                        inserter.execute()


def package(conn, out: Path) -> dict[str, int]:
    """Write the packaged workbook and return the number of rows in each table."""
    data = rows(conn)
    out.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        hyper_file = Path(tmp) / "till.hyper"
        write_hyper(hyper_file, data)
        with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as archive:
            archive.writestr("till.twb", WORKBOOK.read_text(encoding="utf8"))
            archive.write(hyper_file, EXTRACT_IN_PACKAGE)
    return {name: len(table) for name, table in data.items()}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--out", type=Path, default=HERE / "till.twbx")
    args = parser.parse_args()
    conn = opslib.connect()
    try:
        counts = package(conn, args.out)
    finally:
        conn.close()
    for name, count in counts.items():
        print(f"{name}: {count} rows")
    print(args.out)


if __name__ == "__main__":
    main()
