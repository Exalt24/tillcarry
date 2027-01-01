"""The workbook may only name fields the extract really has. Needs tableauhyperapi but not Tableau.

    python -m pytest -q mysql-ops/tableau

The last test also needs the ops MySQL. It empties the database it is pointed at, like mysql-ops/tests does, and is
skipped when MySQL is not up unless TILLOPS_REQUIRE_DB=1 (CI sets it).
"""

import os
import re
import sys
import tempfile
import zipfile
from pathlib import Path
from xml.etree import ElementTree

import pytest
from tableauhyperapi import Connection, HyperProcess, TableName, Telemetry

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent)]

import export_extract  # noqa: E402
import opslib  # noqa: E402

TWB = (HERE / "till.twb").read_text(encoding="utf8")
TWBX = HERE / "till.twbx"
NAME = re.compile(r"\[([^\[\]]+)\]")
QUALIFIED = re.compile(r"\[(federated\.[^\]]+)\]\.\[([^\]]+)\]")
BUILT_IN = {":Measure Names", "Multiple Values"}


def unresolved(twb: str, tables: dict[str, set[str]]) -> list[str]:
    """Every reference in the workbook that does not lead to a column of the table its data source reads."""
    root = ElementTree.fromstring(twb)
    problems: list[str] = []
    real, calculated = {}, {}
    for source in root.findall("datasources/datasource"):
        name, table = source.get("name"), source.find("connection/relation").get("name")
        if table not in tables:
            problems.append(f"{name}: no table {table} in the extract")
        real[name] = tables.get(table, set())
        calculated[name] = {c.get("name").strip("[]") for c in source.findall("column") if c.find("calculation") is not None}

    def check(source: str, field: str, where: str) -> None:
        if field not in real.get(source, set()) | calculated.get(source, set()):
            problems.append(f"{where}: {source} has no field {field}")

    def check_columns(element, source: str, where: str) -> None:
        for column in element.findall("column"):
            check(source, column.get("name").strip("[]"), where)
            for calculation in column.findall("calculation"):
                for field in NAME.findall(calculation.get("formula")):
                    check(source, field, f"{where}, formula of {column.get('caption')}")

    for source in root.findall("datasources/datasource"):
        check_columns(source, source.get("name"), "data source")

    sheets = set()
    for sheet in root.findall("worksheets/worksheet"):
        title = sheet.get("name")
        sheets.add(title)
        instances = {}
        for block in sheet.iter("datasource-dependencies"):
            source = block.get("datasource")
            check_columns(block, source, title)
            instances[source] = {i.get("name").strip("[]") for i in block.findall("column-instance")}
            for instance in block.findall("column-instance"):
                check(source, instance.get("column").strip("[]"), title)
        for element in sheet.iter():
            for value in [element.text or "", *element.attrib.values()]:
                for source, instance in QUALIFIED.findall(value):
                    if instance not in instances.get(source, set()) | BUILT_IN:
                        problems.append(f"{title}: [{source}].[{instance}] is not declared on this sheet")
        declared = set().union(*instances.values()) | BUILT_IN if instances else BUILT_IN
        for group in sheet.iter("groupfilter"):
            level = (group.get("level") or "").strip("[]")
            if level and level not in declared:
                problems.append(f"{title}: filter level [{level}] is not declared on this sheet")
            for field in NAME.findall(group.get("expression") or ""):
                for source in instances:
                    check(source, field, f"{title}, filter expression")

    for element in [*root.findall("dashboards/dashboard//zone"), *root.findall("windows/window//viewpoint")]:
        if element.get("name") and element.get("name") not in sheets:
            problems.append(f"dashboard: no worksheet {element.get('name')}")
    return problems


def extract_columns(twbx: Path) -> dict[str, set[str]]:
    with tempfile.TemporaryDirectory() as tmp:
        with zipfile.ZipFile(twbx) as archive:
            hyper_file = archive.extract(export_extract.EXTRACT_IN_PACKAGE, tmp)
        with HyperProcess(Telemetry.DO_NOT_SEND_USAGE_DATA_TO_TABLEAU, parameters={"log_dir": tmp}) as hyper:
            with Connection(hyper.endpoint, hyper_file) as extract:
                return {
                    name.name.unescaped: {c.name.unescaped for c in extract.catalog.get_table_definition(name).columns}
                    for name in extract.catalog.get_table_names("Extract")
                }


def declared_columns() -> dict[str, set[str]]:
    return {name: {c.name.unescaped for c in columns} for name, columns in export_extract.TABLES.items()}


def test_the_committed_package_holds_the_committed_workbook():
    with zipfile.ZipFile(TWBX) as archive:
        packaged = archive.read("till.twb").decode("utf8")
    assert packaged.replace("\r\n", "\n") == TWB.replace("\r\n", "\n"), "run export_extract.py again"


def test_every_field_exists_in_the_committed_extract():
    columns = extract_columns(TWBX)
    assert columns == declared_columns(), "run export_extract.py again"
    assert unresolved(TWB, columns) == []


@pytest.mark.parametrize("right,wrong", [
    ("SUM([net_revenue]) - SUM([cost])", "SUM([net_revenue]) - SUM([costs])"),
    ("<rows>[federated.items].[none:category:nk]</rows>", "<rows>[federated.items].[none:aisle:nk]</rows>"),
    ("name='[suggested_order]'", "name='[order_qty]'"),
    ("name='reorder' table=", "name='restock' table="),
    ("name='Top items' w=", "name='Best items' w="),
])
def test_a_wrong_reference_is_reported(right, wrong):
    broken = TWB.replace(right, wrong)
    assert broken != TWB
    assert unresolved(broken, declared_columns())


def test_export_from_the_database_carries_the_figures_of_the_views(tmp_path):
    try:
        opslib.reset_schema()
    except Exception as error:  # noqa: BLE001
        why = f"MySQL not reachable ({type(error).__name__}: {error})"
        if os.environ.get("TILLOPS_REQUIRE_DB") == "1":
            pytest.fail(why)
        pytest.skip(why)
    conn = opslib.connect()
    try:
        opslib.generate(conn, 3000)
        opslib.install(conn)
        out = tmp_path / "till.twbx"
        counts = export_extract.package(conn, out)
        revenue = opslib.query(conn, "SELECT SUM(net_revenue), SUM(cost) FROM v_daily_sales")[0]
    finally:
        conn.close()

    assert unresolved(TWB, extract_columns(out)) == []
    with zipfile.ZipFile(out) as archive:
        hyper_file = archive.extract(export_extract.EXTRACT_IN_PACKAGE, tmp_path)
    with HyperProcess(Telemetry.DO_NOT_SEND_USAGE_DATA_TO_TABLEAU, parameters={"log_dir": str(tmp_path)}) as hyper:
        with Connection(hyper.endpoint, hyper_file) as extract:
            for table in ("daily_sales", "item_sales"):
                got = extract.execute_list_query(f"SELECT SUM(net_revenue), SUM(cost) FROM {TableName('Extract', table)}")[0]
                assert [str(v) for v in got] == [str(v) for v in revenue], table
            assert extract.execute_scalar_query(f"SELECT COUNT(*) FROM {TableName('Extract', 'reorder')}") == counts["reorder"] > 0
