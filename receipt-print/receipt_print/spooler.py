"""Sends raw bytes through the Windows print spooler and says what really happened.

The trap this module exists for: when a USB printer is unplugged or paused, Windows keeps the job and
prints it later. The operator presses the button again and two receipts come out. So a job that does
not leave the queue in time is deleted from the queue before anyone is told it failed.
"""

from __future__ import annotations

import time

import pywintypes
import win32print

BAD_PRINTER = (
    win32print.PRINTER_STATUS_OFFLINE
    | win32print.PRINTER_STATUS_PAPER_OUT
    | win32print.PRINTER_STATUS_PAPER_JAM
    | win32print.PRINTER_STATUS_PAPER_PROBLEM
    | win32print.PRINTER_STATUS_DOOR_OPEN
    | win32print.PRINTER_STATUS_ERROR
    | win32print.PRINTER_STATUS_NOT_AVAILABLE
)
BAD_JOB = win32print.JOB_STATUS_ERROR | win32print.JOB_STATUS_OFFLINE | win32print.JOB_STATUS_PAPEROUT | win32print.JOB_STATUS_BLOCKED_DEVQ
DONE_JOB = win32print.JOB_STATUS_PRINTED | win32print.JOB_STATUS_DELETED
WORK_OFFLINE = 0x400  # PRINTER_ATTRIBUTE_WORK_OFFLINE


class WindowsSpooler:
    def __init__(self, printer: str, timeout: float = 8.0, poll: float = 0.1):
        self.name = printer
        self.timeout = timeout
        self.poll = poll

    def problem(self) -> str:
        """Empty string when the printer looks ready, otherwise why not."""
        try:
            handle = win32print.OpenPrinter(self.name)
        except pywintypes.error as exc:
            return f"printer not found: {exc.strerror}"
        try:
            info = win32print.GetPrinter(handle, 2)
        finally:
            win32print.ClosePrinter(handle)
        if info["Attributes"] & WORK_OFFLINE:
            return "printer is set to work offline"
        if info["Status"] & BAD_PRINTER:
            return f"printer reports status 0x{info['Status']:x} (offline, paper or cover)"
        return ""

    def send(self, data: bytes, title: str) -> tuple[str, str]:
        """Returns (state, detail), state being 'printed', 'not_printed' or 'unknown'."""
        reason = self.problem()
        if reason:
            return "not_printed", reason
        handle = win32print.OpenPrinter(self.name)
        try:
            job = win32print.StartDocPrinter(handle, 1, (title, None, "RAW"))
            try:
                win32print.StartPagePrinter(handle)
                written = win32print.WritePrinter(handle, data)
                win32print.EndPagePrinter(handle)
            finally:
                win32print.EndDocPrinter(handle)
            if written != len(data):
                return "unknown", f"spooler took {written} of {len(data)} bytes"
            return self._follow(handle, job)
        finally:
            win32print.ClosePrinter(handle)

    def _follow(self, handle, job: int) -> tuple[str, str]:
        started = False
        deadline = time.monotonic() + self.timeout
        status = 0
        while time.monotonic() < deadline:
            try:
                status = win32print.GetJob(handle, job, 1)["Status"]
            except pywintypes.error:
                return "printed", "job left the queue"
            if status & DONE_JOB:
                return "printed", "spooler marked the job printed"
            started = started or bool(status & win32print.JOB_STATUS_PRINTING)
            if status & BAD_JOB:
                break
            time.sleep(self.poll)
        try:
            win32print.SetJob(handle, job, 0, None, win32print.JOB_CONTROL_DELETE)
        except pywintypes.error:
            pass  # it may have finished in this instant: the check below settles it
        if not self._cancelled(handle, job):
            return "unknown", "job could not be removed from the queue"
        if started:
            return "unknown", f"stopped part way (job status 0x{status:x}), cancelled in the queue"
        return "not_printed", f"not taken by the printer in {self.timeout:g}s (job status 0x{status:x}), cancelled in the queue"

    def _cancelled(self, handle, job: int) -> bool:
        """Gone, or marked for deletion: a port monitor still retrying the device keeps the row a while."""
        deadline = time.monotonic() + 3
        while True:
            try:
                status = win32print.GetJob(handle, job, 1)["Status"]
            except pywintypes.error:
                return True
            if status & (win32print.JOB_STATUS_DELETING | win32print.JOB_STATUS_DELETED):
                return True
            if time.monotonic() > deadline:
                return False
            time.sleep(self.poll)
