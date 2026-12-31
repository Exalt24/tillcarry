"""The rules behind the buttons: one job at a time, double presses ignored, reprints only with the PIN,
and a backup printer used only when the first one certainly printed nothing."""

from __future__ import annotations

import hmac
import random
import threading
import time
from dataclasses import dataclass

from . import offers as picker
from .ledger import Ledger
from .receipt import render


@dataclass
class Result:
    state: str  # printed, not_printed, unknown, ignored, refused
    message: str
    offer: str = ""
    job_id: str = ""


class Station:
    def __init__(self, config: dict, ledger: Ledger, printers: list, clock=time.monotonic, rng: random.Random | None = None):
        self.config = config
        self.ledger = ledger
        self.printers = printers
        self.clock = clock
        self.rng = rng or random.SystemRandom()
        self.busy = threading.Lock()
        self.last_press = float("-inf")

    def press(self, offer: str | None = None) -> Result:
        """offer=None is the randomized button, an offer id is the manual button for it."""
        return self._guarded(lambda: self._new(offer))

    def reprint(self, pin: str) -> Result:
        if not hmac.compare_digest(pin.encode(), str(self.config["reprint_pin"]).encode()):
            return Result("refused", "wrong PIN")
        return self._guarded(self._again)

    def _guarded(self, action) -> Result:
        if not self.busy.acquire(blocking=False):
            return Result("ignored", "a print is already running")
        try:
            if self.clock() - self.last_press < self.config.get("debounce_seconds", 1.5):
                return Result("ignored", "pressed again too soon")
            result = action()
            self.last_press = self.clock()
            return result
        finally:
            self.busy.release()

    def _new(self, offer: str | None) -> Result:
        by_id = {o["id"]: o for o in self.config["offers"]}
        counts = self.ledger.counts()
        if offer is None:
            try:
                offer = picker.pick(self.config["offers"], self.config.get("mode", "random"), counts, self.rng)
            except picker.SoldOut as exc:
                return Result("refused", str(exc))
        else:
            cap = by_id[offer].get("cap")
            if cap is not None and counts.get(offer, 0) >= cap:
                return Result("refused", f"offer {offer} has reached its cap", offer)
        return self._send(by_id[offer], reprint_of=None)

    def _again(self) -> Result:
        last = self.ledger.last()
        if last is None:
            return Result("refused", "nothing has been printed yet")
        job_id, offer, _state = last
        by_id = {o["id"]: o for o in self.config["offers"]}
        return self._send(by_id[offer], reprint_of=job_id)

    def _send(self, template: dict, reprint_of: str | None) -> Result:
        job_id = self.ledger.reserve(template["id"], reprint_of)
        data = render(self.config["shop"], template, job_id, reprint=reprint_of is not None)
        state, detail, used = "not_printed", "no printer configured", None
        for printer in self.printers:
            used = printer.name
            try:
                state, detail = printer.send(data, f"receipt {job_id}")
            except Exception as exc:  # the driver can fail after taking bytes, so never call this not printed
                state, detail = "unknown", f"{type(exc).__name__}: {exc}"
            if state != "not_printed":
                break
        self.ledger.finish(job_id, state, used, detail)
        words = {
            "printed": f"printed on {used}",
            "not_printed": f"nothing printed: {detail}",
            "unknown": f"CHECK THE PAPER before pressing again: {detail}",
        }
        return Result(state, words[state], template["id"], job_id)
