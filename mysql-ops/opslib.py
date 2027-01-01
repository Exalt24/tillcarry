"""Load the OSPOS schema into a MySQL database of its own, generate sales data in it, and install the SQL in sql/.

    python mysql-ops/opslib.py --sales 333334        # about a million sale lines

Every generated value comes from CRC32 of the row number, so the same arguments give the same data.
"""

from __future__ import annotations

import argparse
import os
import time
from pathlib import Path

from tillcarry.config import MysqlConfig
from tillcarry.db import mysql_connect
from tillcarry.seed import reset_source

HERE = Path(__file__).resolve().parent
ITEMS = 1000
SERVICE_ITEMS = 5  # the last few carry no stock
SUPPLIERS = 10
EMPLOYEES = 5
FIRST_DAY, DAYS = "2025-01-01", 730
OBJECT_FILES = ["01_tables.sql", "02_functions.sql", "03_views.sql", "04_procedures.sql", "05_triggers.sql", "06_events.sql"]


def config() -> MysqlConfig:
    return MysqlConfig(
        host=os.environ.get("TILLOPS_MYSQL_HOST", "127.0.0.1"),
        port=int(os.environ.get("TILLOPS_MYSQL_PORT", "13318")),
        user=os.environ.get("TILLOPS_MYSQL_USER", "root"),
        password=os.environ.get("TILLOPS_MYSQL_PASSWORD", "lab-only"),
        database=os.environ.get("TILLOPS_MYSQL_DB", "tillops"),
    )


def sql_dir() -> Path:
    """tests/mutation_check.py points this at a deliberately broken copy of sql/."""
    return Path(os.environ.get("TILLOPS_SQL_DIR") or HERE / "sql")


def connect(cfg: MysqlConfig | None = None):
    return mysql_connect(cfg or config())


def split_script(text: str) -> list[str]:
    """Split a script the way the mysql client does, including its DELIMITER lines."""
    delimiter, statements, buffer = ";", [], []
    for line in text.splitlines():
        stripped = line.strip()
        if stripped.upper().startswith("DELIMITER "):
            delimiter = stripped.split()[1]
            continue
        if not buffer and (not stripped or stripped.startswith("--")):
            continue
        buffer.append(line)
        if line.rstrip().endswith(delimiter):
            statements.append("\n".join(buffer).rstrip()[: -len(delimiter)])
            buffer = []
    if buffer:
        statements.append("\n".join(buffer))
    return statements


def run_file(conn, name: str) -> None:
    with conn.cursor() as cur:
        for statement in split_script((sql_dir() / name).read_text(encoding="utf8")):
            cur.execute(statement)


def query(conn, sql: str, params=None) -> list[tuple]:
    """Run one statement and return the rows of its first result set (a CALL leaves a status result behind)."""
    with conn.cursor() as cur:
        cur.execute(sql, params)
        rows = list(cur.fetchall())
        while cur.nextset():
            pass
    return rows


def reset_schema(cfg: MysqlConfig | None = None) -> None:
    """Drop and recreate the database with the OSPOS 3.3.9 tables and the application's reference rows."""
    cfg = cfg or config()
    admin = mysql_connect(cfg, database="")
    try:
        query(admin, f"CREATE DATABASE IF NOT EXISTS `{cfg.database}`")
    finally:
        admin.close()
    conn = connect(cfg)
    try:
        reset_source(conn)
    finally:
        conn.close()


def generate(conn, sales: int, log=lambda *_: None) -> None:
    """Fill the empty schema. Stock movements add up to the on-hand figures and tax headers to their lines."""
    started = time.perf_counter()
    query(conn, "SET SESSION cte_max_recursion_depth = %s", (max(sales, ITEMS) + 10,))
    query(conn, "CREATE TABLE ops_gen_n (n INT NOT NULL PRIMARY KEY)")
    query(conn, f"""INSERT INTO ops_gen_n
        WITH RECURSIVE seq (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < {max(sales, ITEMS)}) SELECT n FROM seq""")

    people = EMPLOYEES + SUPPLIERS
    query(conn, f"""INSERT INTO ospos_people (first_name, last_name, phone_number, email, address_1, address_2, city, state, zip, country,
        comments, person_id)
        SELECT 'Person', CONCAT('No ', n), '555-0100', CONCAT('p', n, '@example.test'), '', '', '', '', '', 'PH', '', n
        FROM ops_gen_n WHERE n <= {people}""")
    query(conn, f"""INSERT INTO ospos_employees (username, password, person_id)
        SELECT CONCAT('clerk', n), 'not-a-real-hash', n FROM ops_gen_n WHERE n <= {EMPLOYEES}""")
    query(conn, f"""INSERT INTO ospos_suppliers (person_id, company_name, agency_name, category)
        SELECT n, CONCAT('Supplier ', n), '', 0 FROM ops_gen_n WHERE n > {EMPLOYEES} AND n <= {people}""")
    query(conn, "INSERT INTO ospos_stock_locations (location_id, location_name, deleted) VALUES (2, 'backroom', 0)")
    query(conn, "INSERT INTO ospos_tax_categories (tax_category_id, tax_category, tax_group_sequence) VALUES (1, 'Standard', 1)")
    query(conn, "INSERT INTO ospos_tax_jurisdictions (jurisdiction_id, jurisdiction_name, tax_group, tax_type) VALUES (1, 'National', 'VAT', 1)")
    query(conn, f"""INSERT INTO ospos_items (item_id, name, category, supplier_id, item_number, description, cost_price, unit_price,
        reorder_level, receiving_quantity, allow_alt_description, is_serialized, stock_type, tax_category_id)
        SELECT n, CONCAT('Item ', LPAD(n, 4, '0')), ELT(1 + n % 5, 'Beverages', 'Snacks', 'Hardware', 'Stationery', 'Personal Care'),
               {EMPLOYEES} + 1 + n % {SUPPLIERS}, CONCAT('49', LPAD(n, 10, '0')), '',
               ROUND(1 + CRC32(CONCAT('c', n)) % 5000 / 100, 2), ROUND(ROUND(1 + CRC32(CONCAT('c', n)) % 5000 / 100, 2) * 1.4, 2),
               20, 12, 0, 0, IF(n > {ITEMS - SERVICE_ITEMS}, 1, 0), 1
        FROM ops_gen_n WHERE n <= {ITEMS}""")

    query(conn, f"""INSERT INTO ospos_sales (sale_id, sale_time, employee_id, sale_status, sale_type)
        SELECT n,
               TIMESTAMP(DATE_ADD('{FIRST_DAY}', INTERVAL FLOOR((n - 1) * {DAYS} / {sales}) DAY),
                         SEC_TO_TIME(28800 + CRC32(CONCAT('t', n)) % 43200)),
               1 + CRC32(CONCAT('e', n)) % {EMPLOYEES},
               CASE WHEN CRC32(CONCAT('s', n)) % 100 < 3 THEN 2 WHEN CRC32(CONCAT('s', n)) % 100 < 6 THEN 1 ELSE 0 END,
               0
        FROM ops_gen_n WHERE n <= {sales}""")
    log(f"  {sales} sales ({time.perf_counter() - started:.0f} s)")

    net = ("ROUND(quantity_purchased * item_unit_price"
           " - ROUND(quantity_purchased * IF(discount_type = 0, item_unit_price * discount / 100, discount), 2), 2)")
    chunk = 20_000
    for low in range(1, sales + 1, chunk):
        between = f"BETWEEN {low} AND {low + chunk - 1}"
        query(conn, "START TRANSACTION")
        query(conn, f"""INSERT INTO ospos_sales_items (sale_id, item_id, line, quantity_purchased, item_cost_price, item_unit_price,
            discount, discount_type, item_location)
            SELECT s.sale_id, i.item_id, l.line, 1 + CRC32(CONCAT('q', s.sale_id, '-', l.line)) % 3, i.cost_price, i.unit_price,
                   CASE CRC32(CONCAT('d', s.sale_id, '-', l.line)) % 20 WHEN 0 THEN 5 WHEN 1 THEN 1 ELSE 0 END,
                   IF(CRC32(CONCAT('d', s.sale_id, '-', l.line)) % 20 = 1, 1, 0),
                   1 + CRC32(CONCAT('l', s.sale_id)) % 2
            FROM ospos_sales s
            JOIN (SELECT 1 AS line UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5) AS l
              ON l.line <= 1 + CRC32(CONCAT('n', s.sale_id)) % 5
            JOIN ospos_items i ON i.item_id = 1 + (CRC32(CONCAT('i', s.sale_id)) + l.line * 137) % {ITEMS}
            WHERE s.sale_id {between}""")
        query(conn, f"""INSERT INTO ospos_sales_items_taxes (sale_id, item_id, line, name, percent, item_tax_amount)
            SELECT sale_id, item_id, line, 'VAT', 12, ROUND({net} * 0.12, 4) FROM ospos_sales_items WHERE sale_id {between}""")
        query(conn, f"""INSERT INTO ospos_sales_taxes (sale_id, jurisdiction_id, tax_category_id, tax_type, tax_group, sale_tax_basis,
            sale_tax_amount, name, tax_rate)
            SELECT li.sale_id, 1, 1, 1, 'VAT', SUM({net}), ROUND(SUM(ROUND({net} * 0.12, 4)), 2), 'VAT', 12
            FROM ospos_sales_items li WHERE li.sale_id {between} GROUP BY li.sale_id""")
        query(conn, f"""INSERT INTO ospos_sales_payments (sale_id, payment_type, payment_amount, employee_id, payment_time)
            SELECT s.sale_id, ELT(1 + CRC32(CONCAT('p', s.sale_id)) % 3, 'Cash', 'Credit Card', 'Debit Card'),
                   t.sale_tax_basis + t.sale_tax_amount, s.employee_id, s.sale_time
            FROM ospos_sales s JOIN ospos_sales_taxes t ON t.sale_id = s.sale_id
            WHERE s.sale_status = 0 AND s.sale_id {between}""")
        query(conn, f"""INSERT INTO ospos_inventory (trans_items, trans_user, trans_date, trans_comment, trans_location, trans_inventory)
            SELECT li.item_id, s.employee_id, s.sale_time, CONCAT('POS ', s.sale_id), li.item_location, -li.quantity_purchased
            FROM ospos_sales s
            JOIN ospos_sales_items li ON li.sale_id = s.sale_id
            JOIN ospos_items i ON i.item_id = li.item_id
            WHERE s.sale_status = 0 AND i.stock_type = 0 AND s.sale_id {between}""")
        query(conn, "COMMIT")
    log(f"  lines, taxes, payments and stock movements ({time.perf_counter() - started:.0f} s)")

    # Opening stock is what was sold plus what is left on the shelf, dated before the first sale.
    remaining = "CRC32(CONCAT('r', i.item_id, '-', loc.location_id)) % 200"
    query(conn, f"""INSERT INTO ospos_inventory (trans_items, trans_user, trans_date, trans_comment, trans_location, trans_inventory)
        SELECT i.item_id, 1, '2024-12-31 00:00:00', 'Opening stock', loc.location_id, {remaining} - COALESCE(sold.qty, 0)
        FROM ospos_items i
        CROSS JOIN ospos_stock_locations loc
        LEFT JOIN (SELECT trans_items, trans_location, SUM(trans_inventory) AS qty FROM ospos_inventory
                    GROUP BY trans_items, trans_location) AS sold
          ON sold.trans_items = i.item_id AND sold.trans_location = loc.location_id
        WHERE i.stock_type = 0""")
    query(conn, """INSERT INTO ospos_item_quantities (item_id, location_id, quantity)
        SELECT trans_items, trans_location, SUM(trans_inventory) FROM ospos_inventory GROUP BY trans_items, trans_location""")
    query(conn, "DROP TABLE ops_gen_n")
    query(conn, """ANALYZE TABLE ospos_sales, ospos_sales_items, ospos_sales_items_taxes, ospos_sales_taxes, ospos_sales_payments,
        ospos_inventory, ospos_item_quantities, ospos_items""")
    log(f"  opening stock and statistics ({time.perf_counter() - started:.0f} s)")


def install(conn) -> None:
    """Add the ops_ tables, functions, views, procedures, triggers and the nightly event. Indexes are separate."""
    query(conn, "SET time_zone = '+00:00'")
    for name in OBJECT_FILES:
        run_file(conn, name)


def build(sales: int, *, indexes: bool = True, log=lambda *_: None):
    """Fresh database with data and objects. Returns an open connection."""
    reset_schema()
    conn = connect()
    generate(conn, sales, log)
    install(conn)
    if indexes:
        run_file(conn, "07_indexes.sql")
    return conn


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--sales", type=int, default=333_334, help="number of sales, about 3 lines each")
    args = parser.parse_args()
    conn = build(args.sales, log=print)
    for table in ("ospos_sales", "ospos_sales_items", "ospos_inventory"):
        print(f"{table}: {query(conn, f'SELECT COUNT(*) FROM {table}')[0][0]} rows")
    conn.close()


if __name__ == "__main__":
    main()
