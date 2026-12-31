"""The operator window. Run: python -m receipt_print.app config.sample.json"""

from __future__ import annotations

import json
import queue
import sys
import threading
import tkinter as tk
from tkinter import simpledialog

from . import deck
from .ledger import Ledger
from .spooler import WindowsSpooler
from .station import Station

COLOURS = {"printed": "#1b7f3b", "not_printed": "#b42318", "unknown": "#b54708", "ignored": "#475467", "refused": "#b42318"}


class App:
    def __init__(self, root: tk.Tk, station: Station, offer_ids: list[str]):
        self.root = root
        self.station = station
        self.events: queue.Queue = queue.Queue()
        root.title("Receipt station")
        root.configure(padx=16, pady=16)
        self.status = tk.Label(root, text="Ready", font=("Segoe UI", 14, "bold"), anchor="w", width=62, wraplength=560, justify="left")
        self.status.grid(row=0, column=0, columnspan=5, sticky="w", pady=(0, 12))
        tk.Button(root, text="PRINT (space)", font=("Segoe UI", 16, "bold"), width=18, height=2, command=lambda: self.do("random")).grid(row=1, column=0, padx=4)
        for column, offer in enumerate(offer_ids[:3], start=1):
            tk.Button(root, text=f"{offer} ({offer.lower()})", width=8, height=3, command=lambda o=offer: self.do(o)).grid(row=1, column=column, padx=4)
            root.bind(f"<KeyRelease-{offer.lower()}>", lambda _e, o=offer: self.do(o))
        tk.Button(root, text="Reprint (r)", width=10, height=3, command=lambda: self.do("reprint")).grid(row=1, column=4, padx=4)
        # KeyRelease, not KeyPress: holding a key repeats KeyPress.
        root.bind("<KeyRelease-space>", lambda _e: self.do("random"))
        root.bind("<KeyRelease-r>", lambda _e: self.do("reprint"))
        self.log = tk.Listbox(root, width=86, height=8, font=("Consolas", 10))
        self.log.grid(row=2, column=0, columnspan=5, pady=(12, 0))
        self.refresh()
        self.root.after(50, self.drain)

    def do(self, action: str) -> None:
        if action == "reprint":
            pin = simpledialog.askstring("Reprint", "Supervisor PIN", show="*", parent=self.root)
            if pin is None:
                return
            job = lambda: self.station.reprint(pin)  # noqa: E731
        else:
            job = lambda: self.station.press(None if action == "random" else action)  # noqa: E731
        self.status.config(text="Printing...", fg="#1d2939")
        threading.Thread(target=lambda: self.events.put(("result", job())), daemon=True).start()

    def drain(self) -> None:
        while not self.events.empty():
            kind, value = self.events.get()
            if kind == "button":
                self.do(value)
            else:
                label = f"{value.offer}: " if value.offer else ""
                self.status.config(text=label + value.message, fg=COLOURS[value.state])
                self.refresh()
        self.root.after(50, self.drain)

    def refresh(self) -> None:
        self.log.delete(0, "end")
        for job_id, offer, state, printer, reprint_of, _detail in self.station.ledger.recent():
            extra = f"  reprint of {reprint_of}" if reprint_of else ""
            self.log.insert("end", f"{job_id}  offer {offer}  {state:<11} {printer or ''}{extra}")


def main(argv: list[str]) -> int:
    with open(argv[1] if len(argv) > 1 else "config.sample.json", encoding="utf-8") as handle:
        config = json.load(handle)
    ledger = Ledger(config.get("database", "receipts.db"))
    interrupted = ledger.recover()
    printers = [WindowsSpooler(name, timeout=config.get("print_timeout_seconds", 8)) for name in config["printers"]]
    offer_ids = [o["id"] for o in config["offers"]]
    root = tk.Tk()
    app = App(root, Station(config, ledger, printers), offer_ids)
    if interrupted:
        app.status.config(text=f"{interrupted} print(s) were interrupted last time. CHECK THE PAPER.", fg=COLOURS["unknown"])
    device = deck.attach(offer_ids, lambda action: app.events.put(("button", action)))
    try:
        root.mainloop()
    finally:
        if device:
            device.close()
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
