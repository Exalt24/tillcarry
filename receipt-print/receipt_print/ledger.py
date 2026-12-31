"""SQLite record of every print attempt. A row is written before any byte leaves the PC,
so a power cut can never leave a receipt nobody knows about."""

from __future__ import annotations

import sqlite3
import time
import uuid

# reserved: written, outcome not known yet. unknown: it may or may not be on paper.
COUNTED = ("reserved", "printed", "unknown")

SCHEMA = """
CREATE TABLE IF NOT EXISTS jobs (
    job_id     TEXT PRIMARY KEY,
    created    REAL NOT NULL,
    offer      TEXT NOT NULL,
    state      TEXT NOT NULL CHECK (state IN ('reserved', 'printed', 'not_printed', 'unknown')),
    printer    TEXT,
    reprint_of TEXT REFERENCES jobs(job_id),
    detail     TEXT NOT NULL DEFAULT ''
);
"""


class Ledger:
    def __init__(self, path: str):
        self.db = sqlite3.connect(path, check_same_thread=False, isolation_level=None)
        self.db.execute("PRAGMA journal_mode=WAL")
        self.db.execute("PRAGMA synchronous=FULL")
        self.db.executescript(SCHEMA)

    def recover(self) -> int:
        """Call at startup: a row still 'reserved' was interrupted mid print."""
        cur = self.db.execute("UPDATE jobs SET state='unknown', detail='interrupted before an outcome was recorded' WHERE state='reserved'")
        return cur.rowcount

    def reserve(self, offer: str, reprint_of: str | None = None) -> str:
        job_id = uuid.uuid4().hex[:12]
        self.db.execute(
            "INSERT INTO jobs (job_id, created, offer, state, reprint_of) VALUES (?, ?, ?, 'reserved', ?)",
            (job_id, time.time(), offer, reprint_of),
        )
        return job_id

    def finish(self, job_id: str, state: str, printer: str | None, detail: str = "") -> None:
        self.db.execute("UPDATE jobs SET state=?, printer=?, detail=? WHERE job_id=?", (state, printer, detail, job_id))

    def counts(self) -> dict[str, int]:
        """How many of each offer are out, or may be out. Reprints replace a slip, so they do not count twice."""
        marks = ",".join("?" for _ in COUNTED)
        rows = self.db.execute(f"SELECT offer, COUNT(*) FROM jobs WHERE reprint_of IS NULL AND state IN ({marks}) GROUP BY offer", COUNTED)
        return dict(rows.fetchall())

    def last(self) -> tuple[str, str, str] | None:
        return self.db.execute("SELECT job_id, offer, state FROM jobs ORDER BY rowid DESC LIMIT 1").fetchone()

    def recent(self, limit: int = 8) -> list[tuple]:
        return self.db.execute("SELECT job_id, offer, state, printer, reprint_of, detail FROM jobs ORDER BY rowid DESC LIMIT ?", (limit,)).fetchall()
