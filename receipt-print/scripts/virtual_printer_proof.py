"""Drives the real Windows spooler against a printer that lives on this PC.

It adds a "Generic / Text Only" printer on a loopback TCP port, listens on that port to catch the exact
bytes Windows sends, then stops listening to act as an unplugged printer. Everything it adds is removed.
Needs Windows. Run: python scripts/virtual_printer_proof.py
"""

from __future__ import annotations

import json
import socket
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(HERE))

import win32print  # noqa: E402
from receipt_print.ledger import Ledger  # noqa: E402
from receipt_print.spooler import WindowsSpooler  # noqa: E402
from receipt_print.station import Station  # noqa: E402

DRIVER = "Generic / Text Only"
MAIN, DEAD = "tillcarry-proof-main", "tillcarry-proof-unplugged"
PORTS = {MAIN: 9111, DEAD: 9112}


def powershell(command: str) -> None:
    subprocess.run(["powershell", "-NoProfile", "-Command", command], check=True, capture_output=True, timeout=120)


class Listener(threading.Thread):
    def __init__(self, port: int):
        super().__init__(daemon=True)
        self.jobs: list[bytes] = []
        self.server = socket.create_server(("127.0.0.1", port))

    def run(self) -> None:
        while True:
            try:
                connection, _ = self.server.accept()
            except OSError:
                return
            with connection:
                chunks = b""
                while chunk := connection.recv(4096):
                    chunks += chunk
            if chunks:
                self.jobs.append(chunks)


def pause(printer: str, method: str) -> None:
    powershell(f"Get-CimInstance Win32_Printer -Filter \"Name='{printer}'\" | Invoke-CimMethod -MethodName {method} | Out-Null")


def live_jobs(printer: str) -> int:
    """Jobs that could still print: rows already marked for deletion cannot."""
    handle = win32print.OpenPrinter(printer)
    try:
        jobs = win32print.EnumJobs(handle, 0, 100, 1)
    finally:
        win32print.ClosePrinter(handle)
    gone = win32print.JOB_STATUS_DELETING | win32print.JOB_STATUS_DELETED
    return len([j for j in jobs if not j["Status"] & gone])


def main() -> int:
    powershell(f"if (-not (Get-PrinterDriver -Name '{DRIVER}' -ErrorAction SilentlyContinue)) {{ Add-PrinterDriver -Name '{DRIVER}' }}")
    for name, port in PORTS.items():
        powershell(f"Add-PrinterPort -Name '{name}' -PrinterHostAddress '127.0.0.1' -PortNumber {port}; Add-Printer -Name '{name}' -DriverName '{DRIVER}' -PortName '{name}'")
    listener = Listener(PORTS[MAIN])
    listener.start()
    checks: list[tuple[str, bool]] = []
    try:
        config = json.loads((HERE / "config.sample.json").read_text(encoding="utf-8-sig"))
        config["debounce_seconds"] = 0
        ledger = Ledger(str(Path(tempfile.mkdtemp()) / "proof.db"))

        good = Station(config, ledger, [WindowsSpooler(MAIN, timeout=20)]).press("A")
        time.sleep(1)
        checks.append((f"print through the spooler: {good.message}", good.state == "printed"))
        checks.append((f"printer port received {len(listener.jobs)} job with the offer text and a cut",
                       len(listener.jobs) == 1 and b"10% OFF PAINT" in listener.jobs[0] and b"\x1dV" in listener.jobs[0]))

        stuck = Station(config, ledger, [WindowsSpooler(DEAD, timeout=4)]).press("B")
        print(f"  unplugged printer says: {stuck.state}: {stuck.message}")
        time.sleep(2)
        left = live_jobs(DEAD)
        checks.append((f"unplugged printer is not reported as printed ({stuck.state})", stuck.state != "printed"))
        checks.append((f"no job is left in the queue that could print later ({left} left)", left == 0))

        over = Station(config, ledger, [WindowsSpooler("tillcarry-proof-missing"), WindowsSpooler(MAIN, timeout=20)]).press("C")
        time.sleep(1)
        checks.append((f"missing first printer, backup used: {over.message}", over.state == "printed" and len(listener.jobs) == 2))

        # A paused printer keeps jobs for later. The job must be gone, so resuming it prints nothing.
        pause(MAIN, "Pause")
        held = Station(config, ledger, [WindowsSpooler(MAIN, timeout=4)]).press("B")
        print(f"  paused printer says: {held.state}: {held.message}")
        pause(MAIN, "Resume")
        time.sleep(6)  # fixed-wait-ok: proving that nothing arrives needs a window, there is no event to poll
        checks.append((f"paused printer reports nothing printed ({held.state})", held.state == "not_printed"))
        checks.append((f"after resuming, the cancelled job never arrives ({len(listener.jobs)} jobs in total)", len(listener.jobs) == 2))
        for row in ledger.recent():
            print("  ledger:", row[:4])
    finally:
        listener.server.close()
        for name in PORTS:
            powershell(f"Get-PrintJob -PrinterName '{name}' -ErrorAction SilentlyContinue | Remove-PrintJob; Remove-Printer -Name '{name}'")
        time.sleep(2)
        for name in PORTS:
            subprocess.run(["powershell", "-NoProfile", "-Command", f"Remove-PrinterPort -Name '{name}'"], capture_output=True, timeout=120)
    for label, ok in checks:
        print("PASS" if ok else "FAIL", label)
    return 0 if all(ok for _, ok in checks) else 1


if __name__ == "__main__":
    raise SystemExit(main())
