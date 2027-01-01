"""One small generated database per test module. Skipped when MySQL is not up, unless TILLOPS_REQUIRE_DB=1 (CI sets it)."""

import os
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import opslib  # noqa: E402

TEST_SALES = 3000  # about 9,000 lines over two years


@pytest.fixture(scope="module")
def db():
    try:
        opslib.reset_schema()
    except Exception as error:  # noqa: BLE001
        why = f"MySQL not reachable ({type(error).__name__}: {error}); run `docker compose -f mysql-ops/docker-compose.yml up -d --wait`"
        if os.environ.get("TILLOPS_REQUIRE_DB") == "1":
            pytest.fail(why)
        pytest.skip(why)
    conn = opslib.connect()
    opslib.generate(conn, TEST_SALES)
    opslib.install(conn)
    opslib.run_file(conn, "07_indexes.sql")
    yield conn
    conn.close()
