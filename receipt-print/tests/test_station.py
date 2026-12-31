"""The button rules, with a fake printer, so they run on any machine."""

import json
import random
import threading
from collections import Counter
from pathlib import Path

import pytest

pytest.importorskip("escpos")

from receipt_print import deck, offers  # noqa: E402
from receipt_print.ledger import Ledger  # noqa: E402
from receipt_print.station import Station  # noqa: E402

CONFIG = json.loads((Path(__file__).parent.parent / "config.sample.json").read_text(encoding="utf-8-sig"))


class Printer:
    def __init__(self, name="main", outcome="printed"):
        self.name, self.outcome, self.jobs = name, outcome, []

    def send(self, data, title):
        if self.outcome == "raise":
            raise OSError("cable pulled")
        self.jobs.append(data)
        return self.outcome, "fake"


class Clock:
    now = 100.0

    def __call__(self):
        return self.now


def station(tmp_path, *printers, config=None, clock=None):
    return Station(config or CONFIG, Ledger(str(tmp_path / "r.db")), list(printers), clock=clock or Clock(), rng=random.Random(1))


def test_a_print_is_logged_and_ends_with_a_cut(tmp_path):
    printer = Printer()
    s = station(tmp_path, printer)
    result = s.press("A")
    assert result.state == "printed"
    assert b"10% OFF PAINT" in printer.jobs[0]
    assert b"\x1dV" in printer.jobs[0]  # ESC/POS paper cut
    assert s.ledger.recent()[0][:3] == (result.job_id, "A", "printed")


def test_a_double_press_prints_once(tmp_path):
    clock, printer = Clock(), Printer()
    s = station(tmp_path, printer, clock=clock)
    assert s.press("A").state == "printed"
    clock.now += 0.3
    assert s.press("A").state == "ignored"
    clock.now += 2
    assert s.press("A").state == "printed"
    assert len(printer.jobs) == 2


def test_a_press_during_a_slow_print_is_ignored(tmp_path):
    entered, release = threading.Event(), threading.Event()

    class Slow(Printer):
        def send(self, data, title):
            entered.set()
            release.wait(5)
            return super().send(data, title)

    printer = Slow()
    s = station(tmp_path, printer)
    worker = threading.Thread(target=lambda: s.press("A"))
    worker.start()
    assert entered.wait(5)
    second = s.press("B")
    release.set()
    worker.join(5)
    assert second.state == "ignored"
    assert len(printer.jobs) == 1


def test_backup_printer_is_used_only_when_the_first_printed_nothing(tmp_path):
    main, backup = Printer("main", "not_printed"), Printer("backup")
    result = station(tmp_path, main, backup).press("A")
    assert result.state == "printed" and len(backup.jobs) == 1


@pytest.mark.parametrize("outcome", ["unknown", "raise"])
def test_backup_printer_is_not_used_when_paper_may_already_be_out(tmp_path, outcome):
    main, backup = Printer("main", outcome), Printer("backup")
    result = station(tmp_path, main, backup).press("A")
    assert result.state == "unknown" and "CHECK THE PAPER" in result.message
    assert backup.jobs == []


def test_a_failed_print_gives_the_cap_back(tmp_path):
    config = {**CONFIG, "offers": [{"id": "A", "title": "ONE ONLY", "cap": 1, "lines": []}]}
    clock, printer = Clock(), Printer(outcome="not_printed")
    s = station(tmp_path, printer, config=config, clock=clock)
    assert s.press("A").state == "not_printed"
    printer.outcome = "printed"
    clock.now += 5
    assert s.press("A").state == "printed"
    clock.now += 5
    assert s.press("A").state == "refused"
    assert s.press(None).state in ("ignored", "refused")


def test_power_cut_mid_print_is_reported_and_never_reprinted_by_itself(tmp_path):
    first = Ledger(str(tmp_path / "r.db"))
    first.reserve("B")
    again = Ledger(str(tmp_path / "r.db"))
    assert again.recover() == 1
    assert again.recent()[0][2] == "unknown"
    assert again.counts() == {"B": 1}


def test_reprint_needs_the_pin_is_marked_and_does_not_use_the_cap(tmp_path):
    clock, printer = Clock(), Printer()
    s = station(tmp_path, printer, clock=clock)
    first = s.press("C")
    clock.now += 5
    assert s.reprint("0000").state == "refused"
    assert len(printer.jobs) == 1
    again = s.reprint("2468")
    assert again.state == "printed" and b"*** REPRINT ***" in printer.jobs[1]
    assert s.ledger.recent()[0][4] == first.job_id
    assert s.ledger.counts() == {"C": 1}


def test_balanced_keeps_the_offers_even_and_caps_hold():
    rng, counts = random.Random(3), Counter()
    items = [{"id": "A"}, {"id": "B"}, {"id": "C", "cap": 5}]
    for _ in range(30):
        counts[offers.pick(items, "balanced", counts, rng)] += 1
    assert counts["C"] == 5 and abs(counts["A"] - counts["B"]) <= 1


def test_weighted_follows_the_weights_and_skips_zero():
    rng = random.Random(5)
    items = [{"id": "A", "weight": 9}, {"id": "B", "weight": 1}, {"id": "C", "weight": 0}]
    seen = Counter(offers.pick(items, "weighted", {}, rng) for _ in range(2000))
    assert seen["A"] > seen["B"] * 6 and seen["C"] == 0


def test_stream_deck_keys_fire_once_per_press():
    fired = []
    callback = deck.key_callback(["A", "B", "C"], fired.append)
    for key in (0, 2, 4, 7):
        callback(None, key, True)
        callback(None, key, False)
    assert fired == ["random", "B", "reprint"]


def test_attaching_to_the_library_dummy_stream_deck_neo():
    pytest.importorskip("StreamDeck")
    fired = []
    device = deck.attach(["A", "B", "C"], fired.append, transport="dummy", kind="Neo")
    assert device is not None and "Neo" in device.deck_type()
    device.key_callback(device, 1, True)
    device.close()
    assert fired == ["A"]
