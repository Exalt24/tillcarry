"""Plant one fault at a time in a copy of sql/ and require the tests to turn red. Exits 1 if a fault gets through.

    python mysql-ops/tests/mutation_check.py
"""

from __future__ import annotations

import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
SQL = HERE.parent / "sql"

# name, file, the correct text, the broken text, the test that must fail
FAULTS = [
    ("a cancelled sale does not give its stock back", "05_triggers.sql",
     "SET v_sign = IF(NEW.sale_status = 0, -1, 1);", "SET v_sign = IF(NEW.sale_status = 0, -1, 0);", "only_completed_sales_hold_stock"),
    ("the daily close counts suspended and cancelled sales", "04_procedures.sql",
     "WHERE s.sale_status = 0 AND s.sale_time >= p_day AND s.sale_time < p_day + INTERVAL 1 DAY;",
     "WHERE s.sale_time >= p_day AND s.sale_time < p_day + INTERVAL 1 DAY;", "daily_close_matches"),
    ("a fixed discount is ignored", "02_functions.sql",
     "p_price * p_discount / 100, p_discount)", "p_price * p_discount / 100, 0)", "line_total_function"),
    ("any item edit writes a price audit row", "05_triggers.sql",
     "IF NOT (OLD.cost_price <=> NEW.cost_price AND OLD.unit_price <=> NEW.unit_price) THEN", "IF TRUE THEN", "price_change_is_audited"),
    ("the repair deletes the orphan tax row without touching the payment", "04_procedures.sql",
     "WHERE f.run_id = v_run AND f.check_name = 'orphan_payment';", "WHERE f.run_id = v_run AND f.check_name = 'none';",
     "repair_finds_the_planted_problems"),
    ("the rewritten report takes a fixed discount once per line, not per unit", "04_procedures.sql",
     "ELSE li.quantity_purchased * (li.item_unit_price - li.discount) END", "ELSE li.quantity_purchased * li.item_unit_price - li.discount END",
     "tills_own_report"),
]


def run_tests(sql_dir: Path, select: str) -> int:
    env = dict(os.environ, TILLOPS_SQL_DIR=str(sql_dir), TILLOPS_REQUIRE_DB="1")
    command = [sys.executable, "-m", "pytest", "-q", "-p", "no:cacheprovider", str(HERE / "test_mysql_ops.py"), "-k", select]
    try:
        return subprocess.run(command, env=env, capture_output=True, encoding="utf-8", errors="replace", timeout=300).returncode
    except subprocess.TimeoutExpired:
        return -1  # not 1, so a hung run never counts as a caught fault


def main() -> int:
    survivors = []
    with tempfile.TemporaryDirectory() as tmp:
        everything = " or ".join(fault[4] for fault in FAULTS)
        if run_tests(SQL, everything) != 0:
            print("the selected tests fail on the unchanged SQL, so the check proves nothing")
            return 1
        for number, (name, file, good, bad, test) in enumerate(FAULTS):
            broken = Path(tmp) / str(number)
            shutil.copytree(SQL, broken)
            text = (broken / file).read_text(encoding="utf8")
            if good not in text:
                print(f"fault '{name}' no longer matches {file}")
                return 1
            (broken / file).write_text(text.replace(good, bad), encoding="utf8")
            code = run_tests(broken, test)
            caught = code == 1  # 1 is a failed test; any other code means the run itself broke
            print(f"{'caught ' if caught else 'MISSED '} {name} (test -k {test}, pytest exit {code})")
            if not caught:
                survivors.append(name)
    print(f"{len(FAULTS) - len(survivors)} of {len(FAULTS)} planted faults turned a test red")
    return 1 if survivors else 0


if __name__ == "__main__":
    sys.exit(main())
