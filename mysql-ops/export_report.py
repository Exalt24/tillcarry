"""Write one day's close and the reorder list to CSV files, for a scheduler (cron or Windows Task Scheduler).

    python mysql-ops/export_report.py                      # yesterday (UTC) into out/reports/
    python mysql-ops/export_report.py --day 2026-12-31 --out reports
"""

from __future__ import annotations

import argparse
import csv
from datetime import UTC, date, datetime, timedelta
from pathlib import Path

import opslib

CLOSE_COLUMNS = ["close_day", "sales_count", "line_count", "net_revenue", "cost", "margin", "tax"]
PAYMENT_COLUMNS = ["payment_type", "payments", "amount"]
REORDER_COLUMNS = ["item_id", "name", "supplier", "on_hand", "reorder_level", "sold_in_window", "days_of_cover", "suggested_order"]


def safe_cell(value):
    """A spreadsheet runs a cell that starts with one of these as a formula, and item names are user input."""
    if isinstance(value, str) and value.startswith(("=", "+", "-", "@", "\t", "\r")):
        return "'" + value
    return value


def write_csv(path: Path, header: list[str], rows: list[tuple]) -> Path:
    with path.open("w", encoding="utf8", newline="") as handle:
        writer = csv.writer(handle)
        writer.writerow(header)
        writer.writerows([safe_cell(v) for v in row] for row in rows)
    return path


def export(conn, day: date, out: Path, *, location: int = 1) -> list[Path]:
    out.mkdir(parents=True, exist_ok=True)
    opslib.query(conn, "CALL sp_daily_close(%s)", (day,))
    close = opslib.query(conn, f"SELECT {', '.join(CLOSE_COLUMNS)} FROM ops_daily_close WHERE close_day = %s", (day,))
    payments = opslib.query(
        conn, f"SELECT {', '.join(PAYMENT_COLUMNS)} FROM ops_daily_close_payments WHERE close_day = %s ORDER BY payment_type", (day,))
    reorder = opslib.query(conn, "CALL sp_reorder_report(%s, %s, 30, 14)", (location, day + timedelta(days=1)))
    return [
        write_csv(out / f"daily-close-{day}.csv", CLOSE_COLUMNS, close),
        write_csv(out / f"payments-{day}.csv", PAYMENT_COLUMNS, payments),
        write_csv(out / f"reorder-{day}-location{location}.csv", REORDER_COLUMNS, reorder),
    ]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--day", type=date.fromisoformat, default=datetime.now(UTC).date() - timedelta(days=1))
    parser.add_argument("--out", type=Path, default=Path("out/reports"))
    parser.add_argument("--location", type=int, default=1)
    args = parser.parse_args()
    conn = opslib.connect()
    try:
        for path in export(conn, args.day, args.out, location=args.location):
            print(path)
    finally:
        conn.close()


if __name__ == "__main__":
    main()
