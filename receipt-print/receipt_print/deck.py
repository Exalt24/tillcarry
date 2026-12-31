"""Elgato Stream Deck keys as station buttons: key 0 random, keys 1 to 3 manual offers, key 4 reprint.
Any other USB button box that types a letter is already covered by the window's keyboard keys."""

from __future__ import annotations


def actions(offer_ids: list[str]) -> dict[int, str]:
    keys = {0: "random", 4: "reprint"}
    for index, offer in enumerate(offer_ids[:3], start=1):
        keys[index] = offer
    return keys


def key_callback(offer_ids: list[str], on_action):
    table = actions(offer_ids)

    def callback(_deck, key: int, pressed: bool) -> None:
        # Fire on the way down only, so one press is one action.
        if pressed and key in table:
            on_action(table[key])

    return callback


def attach(offer_ids: list[str], on_action, transport: str | None = None, kind: str | None = None):
    """Opens the first Stream Deck found and returns it, or None when there is none."""
    from StreamDeck.DeviceManager import DeviceManager

    try:
        decks = DeviceManager(transport=transport).enumerate()
    except Exception:  # no hidapi.dll or no device: the window and keyboard still work
        return None
    if kind:
        decks = [d for d in decks if kind.lower() in d.deck_type().lower()]
    if not decks:
        return None
    deck = decks[0]
    deck.open()
    deck.set_key_callback(key_callback(offer_ids, on_action))
    return deck
