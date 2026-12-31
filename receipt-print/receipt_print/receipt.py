"""Turns an offer template (plain JSON a non-programmer can edit) into ESC/POS bytes, ending in a cut."""

from __future__ import annotations

from escpos.printer import Dummy

WIDTH = 42  # characters per line in font A on an 80 mm roll


def render(shop: str, template: dict, job_id: str, reprint: bool = False) -> bytes:
    p = Dummy()
    p.hw("INIT")
    p.set(align="center", bold=True, double_height=True, double_width=True)
    p.text(shop + "\n")
    p.set(align="center", bold=False, normal_textsize=True)
    p.text("-" * WIDTH + "\n")
    if reprint:
        p.set(align="center", bold=True)
        p.text("*** REPRINT ***\n")
    p.set(align="center", bold=True)
    p.text(template["title"] + "\n")
    p.set(align="left", bold=False)
    for line in template["lines"]:
        p.text(line + "\n")
    p.set(align="center")
    p.text("-" * WIDTH + "\n")
    p.text(f"Ref {job_id}\n")
    p.cut()
    return p.output
