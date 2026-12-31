# receipt-print

Receipt printing for a till on Windows, built around one problem: a printer that drops out must never turn one button press into two receipts.

![The operator window after three presses](docs/window.png)

*The operator window after three key presses, each sent through the Windows spooler to a test printer on this PC.*

## What happens to a press

1. A press is ignored while a print is running, or within the debounce window of the last one.
2. A row is written to SQLite before any byte leaves the PC. After a power cut that row is marked `unknown`, the operator is told to check the paper, and nothing reprints by itself.
3. The receipt is built as ESC/POS (python-escpos) from a plain JSON template and sent as a RAW job through the Windows spooler, ending in a paper cut.
4. The job is followed until it leaves the queue. If the printer does not take it in time, the job is cancelled in the queue first, so it cannot print later when the cable goes back in.
5. A backup printer is tried only when the first one certainly printed nothing.
6. A reprint needs the supervisor PIN, is marked `REPRINT` on paper and is linked to the original in the log.

Offer slips can be picked at random, balanced or weighted, each with an optional cap.

## Buttons

The window has on-screen buttons and keys (space, a, b, c, r), so any USB button box that types a key works. Elgato Stream Deck keys are read through the `streamdeck` library (`receipt_print/deck.py`).

## Run it

```powershell
cd receipt-print
pip install -r requirements.txt
python -m receipt_print.app config.sample.json
```

Put your Windows printer names in `printers` in `config.sample.json`. The first is the main printer and the second the backup.

## How it was checked

```powershell
python -m pytest -q tests                  # button rules, caps, reprint, 60 seeded random worlds
python scripts/virtual_printer_proof.py    # the real Windows spooler, on this PC
```

The second script adds a `Generic / Text Only` printer on a loopback port, catches the bytes Windows sends to it, then tries an unplugged printer and a paused one. It removes what it added. Its output from a run on Windows 11 is in [docs/spooler-proof.txt](docs/spooler-proof.txt).

It was built against that virtual printer and the Stream Deck library's own dummy device. Before a live event, run the same cases on the real printer and button box: unplug it mid print, open the cover, run out of paper.
