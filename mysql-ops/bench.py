"""Time the slow monthly report, then each change that speeds it up, and write the EXPLAIN ANALYZE plans.

    python mysql-ops/bench.py                      # generates about a million sale lines first
    python mysql-ops/bench.py --sales 5000 --out out/bench.txt
"""

from __future__ import annotations

import argparse
import platform
import statistics
import time
from pathlib import Path

import opslib

HERE = Path(__file__).resolve().parent
MONTH = ("2026-06-01", "2026-06-30")
RUNS = 5


def before_statements() -> list[str]:
    return opslib.split_script((opslib.sql_dir() / "report_before.sql").read_text(encoding="utf8"))


def rewritten_statement() -> str:
    """The shipped procedure's own statement, with its two parameters filled in."""
    text = (opslib.sql_dir() / "04_procedures.sql").read_text(encoding="utf8")
    body = text.split("CREATE PROCEDURE sp_item_summary_report", 1)[1].split("BEGIN", 1)[1].split("END$$", 1)[0]
    return body.strip().rstrip(";").replace("p_from", f"'{MONTH[0]}'").replace("p_to", f"'{MONTH[1]}'")


def variants() -> dict[str, list[str]]:
    """The report at each step, as the list of statements one run of it executes."""
    as_written = before_statements()
    ranged = []
    for statement in as_written:
        for column in ("DATE(sale_time)", "DATE(sales.sale_time)"):
            statement = statement.replace(
                f"{column} BETWEEN '{MONTH[0]}' AND '{MONTH[1]}'",
                f"{column[5:-1]} >= '{MONTH[0]}' AND {column[5:-1]} < '2026-07-01'")
        ranged.append(statement)
    assert not any("DATE(" in s.upper().replace("UPDATE(", "") for s in ranged)
    return {"1 as OSPOS 3.3.9 builds it": as_written, "2 same SQL, date range on sale_time": ranged,
            "3 rewritten as one statement": [rewritten_statement()]}


def run(conn, statements: list[str]) -> list[tuple]:
    """Execute every statement and return the rows of the last one."""
    rows: list[tuple] = []
    for statement in statements:
        rows = opslib.query(conn, statement)
    return rows


def explain(conn, statements: list[str]) -> str:
    """EXPLAIN ANALYZE of every SELECT a run performs, including the ones that fill the temporary tables."""
    plans = []
    for statement in statements:
        if statement.lstrip().startswith("CREATE TEMPORARY TABLE"):
            name = statement.split()[3]
            select = statement[statement.index("\n(") + 2 : statement.rstrip().rindex(")")]
            plans.append(f"-- filling {name}\n" + opslib.query(conn, "EXPLAIN ANALYZE " + select)[0][0])
        if statement.lstrip().startswith("SELECT"):
            plans.append("-- the report\n" + opslib.query(conn, "EXPLAIN ANALYZE " + statement)[0][0])
        else:
            opslib.query(conn, statement)
    return "\n".join(plans)


def timed(conn, statements: list[str]) -> tuple[float, list[tuple]]:
    run(conn, statements)  # warm the buffer pool, not counted
    times, rows = [], []
    for _ in range(RUNS):
        start = time.perf_counter()
        rows = run(conn, statements)
        times.append(time.perf_counter() - start)
    return statistics.median(times), rows

def once(conn, sql: str, params=None) -> tuple[float, list[tuple]]:
    start = time.perf_counter()
    rows = opslib.query(conn, sql, params)
    return time.perf_counter() - start, rows


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--sales", type=int, default=333_334)
    parser.add_argument("--out", type=Path, default=HERE / "docs" / "bench.txt")
    args = parser.parse_args()

    out: list[str] = []

    def say(line: str = "") -> None:
        print(line, flush=True)
        out.append(line)

    conn = opslib.build(args.sales, indexes=False, log=print)
    counts = {t: opslib.query(conn, f"SELECT COUNT(*) FROM {t}")[0][0] for t in ("ospos_sales", "ospos_sales_items", "ospos_inventory", "ospos_items")}
    version = opslib.query(conn, "SELECT VERSION(), @@innodb_buffer_pool_size DIV 1048576")[0]
    say(f"MySQL {version[0]}, innodb_buffer_pool_size {version[1]} MB, client on {platform.system()} {platform.release()}")
    say("rows: " + ", ".join(f"{t} {n}" for t, n in counts.items()))
    say(f"report: the till's Items summary, {MONTH[0]} to {MONTH[1]}; median of {RUNS} runs after one warm-up run")
    say()

    steps = variants()
    results, plans = {}, {}
    for name, statements in steps.items():
        results[name] = timed(conn, statements)
        plans[name] = explain(conn, statements)
    opslib.run_file(conn, "07_indexes.sql")
    opslib.query(conn, "ANALYZE TABLE ospos_sales")
    last = "4 plus index (sale_status, sale_time, sale_type)"
    final = list(steps.values())[-1]
    results[last] = timed(conn, final)
    plans[last] = explain(conn, final)

    baseline = results[next(iter(steps))]
    for name, (seconds, rows) in results.items():
        same = "same rows as step 1" if rows == baseline[1] else "ROWS DIFFER"
        say(f"{name:<50} {seconds * 1000:9.1f} ms   {len(rows)} rows, {same}")
    say(f"step 1 to step 4: {baseline[0] / results[last][0]:.1f} times faster")
    if any(rows != baseline[1] for _, rows in results.values()):
        raise SystemExit("a tuned query returned different rows")
    say()

    say("other jobs on the same data, one run each:")
    seconds, _ = once(conn, "CALL sp_daily_close('2026-06-15')")
    say(f"  sp_daily_close('2026-06-15')                 {seconds * 1000:9.1f} ms")
    seconds, rows = once(conn, "CALL sp_reorder_report(1, '2027-01-01', 30, 14)")
    say(f"  sp_reorder_report(1, '2027-01-01', 30, 14)   {seconds * 1000:9.1f} ms   {len(rows)} items to order")
    seconds, rows = once(conn, "CALL sp_repair_data(0)")
    say(f"  sp_repair_data(0), a check of the whole data {seconds * 1000:9.1f} ms   {sum(r[2] for r in rows)} problems found")

    for name, plan in plans.items():
        say()
        say(f"=== EXPLAIN ANALYZE, {name}")
        say(plan)
    conn.close()
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text("\n".join(out) + "\n", encoding="utf8", newline="\n")


if __name__ == "__main__":
    main()
