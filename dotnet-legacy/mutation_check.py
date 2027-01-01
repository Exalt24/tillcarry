"""Break the fixed code one guard at a time, in a temporary copy, and require the suite to fail each time.

Run from dotnet-legacy:  python mutation_check.py
Needs the .NET Core 2.1 SDK on PATH (global.json pins 2.1.818) and a warm NuGet cache (run `dotnet test tests/Tillcarry.Legacy.Tests` once first; each mutant restores from it).
A mutant whose anchor text is not found exactly once is an error, so a refactor cannot leave a mutant that silently tests nothing.
"""
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
S = "src/Tillcarry.Legacy/"

MUTANTS = [
    ("the list filter runs in memory again",
     [(S + "Controllers/SalesController.cs", ".Where(s => s.Status == 0);", ".Where(s => Money.IsCompleted(s.Status));"),
      (S + "Money.cs", "public static class Money\n    {", "public static class Money\n    {\n        public static bool IsCompleted(int s) { return s == 0; }")]),
    ("lines and payments are not loaded with the sales",
     [(S + "Controllers/SalesController.cs", ".Include(s => s.Items).Include(s => s.Payments).OrderBy", ".OrderBy")]),
    ("a halfway line total rounds to even",
     [(S + "Money.cs", ", MidpointRounding.AwayFromZero", "")]),
    ("a fixed discount comes off once per line, not once per unit",
     [(S + "Money.cs", "i.Discount / 100m : i.Discount;", "i.Discount / 100m : i.Discount / i.Quantity;")]),
    ("the discount is not rounded to the cent before it comes off",
     [(S + "Money.cs", "Cents(i.Quantity * offPerUnit)", "i.Quantity * offPerUnit")]),
    ("a refund counted as a payment",
     [(S + "Money.cs", "p.Kind == 1 ? -p.Amount : p.Amount", "p.Amount")]),
    ("the from time is exclusive",
     [(S + "Controllers/SalesController.cs", "s.SaleTime >= from.Value", "s.SaleTime > from.Value")]),
    ("the to time is inclusive",
     [(S + "Controllers/SalesController.cs", "s.SaleTime < to.Value", "s.SaleTime <= to.Value")]),
    ("a sale that is not completed has a detail page",
     [(S + "Controllers/SalesController.cs", "s.Id == id && s.Status == 0", "s.Id == id")]),
    ("any signature is accepted",
     [(S + "Controllers/PaymentsController.cs", "if (!CryptographicOperations.FixedTimeEquals(", "if (false && !CryptographicOperations.FixedTimeEquals(")]),
    ("a redelivered event is written again (check and index both removed)",
     [(S + "Controllers/PaymentsController.cs", "if (_db.Payments.Any(p => p.GatewayRef == evt.Id)) return Ok();\n", ""),
      (S + "Data/LegacyDbContext.cs", "b.Entity<Payment>().HasIndex(p => p.GatewayRef).IsUnique();", "")]),
    ("the unique index on the gateway event id is removed",
     [(S + "Data/LegacyDbContext.cs", "b.Entity<Payment>().HasIndex(p => p.GatewayRef).IsUnique();", "")]),
]


def run(cwd):
    p = subprocess.run(["dotnet", "test", "tests/Tillcarry.Legacy.Tests"], cwd=cwd, capture_output=True, text=True)
    return p.returncode, p.stdout + p.stderr


def main():
    only = sys.argv[1:]
    caught = 0
    ran = 0
    with tempfile.TemporaryDirectory() as tmp:
        for n, (name, edits) in enumerate(MUTANTS, 1):
            if only and not any(o in name for o in only):
                continue
            work = Path(tmp) / f"m{n}"
            shutil.copytree(ROOT, work, ignore=shutil.ignore_patterns("bin", "obj", "*.db", ".git", "mutation_check.py"))
            for rel, old, new in edits:
                f = work / rel
                text = f.read_text(encoding="utf-8").replace("\r\n", "\n")
                if text.count(old) != 1:
                    print(f"STALE ANCHOR in {rel}: {old[:60]!r} found {text.count(old)} times")
                    return 2
                f.write_text(text.replace(old, new), encoding="utf-8")
            code, out = run(work)
            ran += 1
            if code == 0:
                print(f"SURVIVED  {name}")
            elif "error CS" in out:
                print(f"DID NOT BUILD (not a catch)  {name}")
            else:
                caught += 1
                failed = [line.strip() for line in out.splitlines() if line.strip().startswith("X ")]
                print(f"caught    {name}  ({len(failed)} failing tests, first: {failed[0][2:80] if failed else '?'})")
            shutil.rmtree(work, ignore_errors=True)
    print(f"{caught} of {ran} mutants caught")
    return 0 if caught == ran else 1


if __name__ == "__main__":
    sys.exit(main())
