"""Which offer slip prints next: random, balanced or weighted, each with an optional cap."""

from __future__ import annotations

import random

MODES = ("random", "balanced", "weighted")


class SoldOut(Exception):
    pass


def pick(offers: list[dict], mode: str, counts: dict[str, int], rng: random.Random) -> str:
    if mode not in MODES:
        raise ValueError(f"unknown mode {mode!r}, expected one of {MODES}")
    open_offers = [o for o in offers if o.get("cap") is None or counts.get(o["id"], 0) < o["cap"]]
    if mode == "weighted":
        open_offers = [o for o in open_offers if o.get("weight", 1) > 0]
    if not open_offers:
        raise SoldOut("every offer has reached its cap")
    if mode == "weighted":
        return rng.choices(open_offers, weights=[o.get("weight", 1) for o in open_offers])[0]["id"]
    if mode == "balanced":
        fewest = min(counts.get(o["id"], 0) for o in open_offers)
        open_offers = [o for o in open_offers if counts.get(o["id"], 0) == fewest]
    return rng.choice(open_offers)["id"]
