"""Seeded random worlds: presses, double presses, manual offers, reprints, failing printers, restarts
and power cuts, all mixed. After every step the rules below must hold."""

import random

import pytest

pytest.importorskip("escpos")

from receipt_print.ledger import COUNTED, Ledger  # noqa: E402
from receipt_print.station import Station  # noqa: E402

OUTCOMES = ["printed", "printed", "printed", "not_printed", "unknown", "raise"]


class Clock:
    now = 0.0

    def __call__(self):
        return self.now


class Printer:
    def __init__(self, name, rng, log):
        self.name, self.rng, self.log = name, rng, log

    def send(self, data, title):
        outcome = self.rng.choice(OUTCOMES)
        self.log.append((title, self.name, outcome))
        if outcome == "raise":
            raise OSError("cable pulled")
        return outcome, "random world"


@pytest.mark.parametrize("seed", range(60))
def test_rules_hold_in_a_random_world(tmp_path, seed):
    rng = random.Random(seed)
    caps = {"A": None, "B": rng.randint(1, 5), "C": rng.randint(1, 3)}
    config = {
        "shop": "T",
        "mode": rng.choice(["random", "balanced", "weighted"]),
        "debounce_seconds": 1.5,
        "reprint_pin": "1",
        "offers": [{"id": k, "title": k, "lines": [], "cap": v, "weight": rng.randint(1, 4)} for k, v in caps.items()],
    }
    clock, sends, path = Clock(), [], str(tmp_path / "w.db")

    def start():
        ledger = Ledger(path)
        ledger.recover()
        return Station(config, ledger, [Printer("main", rng, sends), Printer("backup", rng, sends)], clock=clock, rng=rng), ledger

    station, ledger = start()
    last_done = None
    for _step in range(120):
        clock.now += rng.choice([0.1, 0.5, 2, 30])
        kind = rng.choice(["random", "random", "manual", "reprint", "bad_pin", "restart", "power_cut"])
        before = len(sends)
        if kind == "restart":
            station, ledger = start()
            last_done = None
            continue
        if kind == "power_cut":
            ledger.reserve(rng.choice("A"))
            station, ledger = start()
            last_done = None
            assert not [r for r in ledger.recent(500) if r[2] == "reserved"]
            continue
        if kind == "bad_pin":
            assert station.reprint("9").state == "refused" and len(sends) == before
            continue
        too_soon = last_done is not None and clock.now - last_done < 1.5
        result = station.reprint("1") if kind == "reprint" else station.press(None if kind == "random" else rng.choice("ABC"))
        if too_soon:
            assert result.state == "ignored" and len(sends) == before
            continue
        last_done = clock.now
        new = sends[before:]
        # A second printer is tried only after the first certainly printed nothing.
        assert len(new) <= 2 and (len(new) < 2 or new[0][2] == "not_printed")
        if new:
            row = next(r for r in ledger.recent(500) if r[0] == result.job_id)
            assert row[2] == result.state and result.state in ("printed", "not_printed", "unknown")
            assert new[-1][2] == result.state or (new[-1][2] == "raise" and result.state == "unknown")
        counts = ledger.counts()
        for offer, cap in caps.items():
            assert cap is None or counts.get(offer, 0) <= cap + _power_cut_rows(ledger, offer)


def _power_cut_rows(ledger, offer):
    return len([r for r in ledger.recent(500) if r[1] == offer and r[5].startswith("interrupted") and r[2] in COUNTED])
