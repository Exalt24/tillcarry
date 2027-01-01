"""Breaks the application one guard at a time and requires the test suite to fail each time.

Run from the dotnet-api folder with the lab stack up and the till data migrated:

    python tests/mutation_check.py            # every mutant
    python tests/mutation_check.py 1-6        # a slice, 1 based

Every file is put back afterwards, even when a run dies halfway.
"""
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = "src/Tillcarry.Api/"

# (what was broken, file, text that must appear exactly once, replacement)
MUTANTS = [
    ("a cashier token reaches the reports", SRC + "Controllers/ReportsController.cs",
     "[Authorize(Policy = Abilities.ReportsRead)]", "[Authorize]"),
    ("a cashier is given the manager abilities", SRC + "Domain/Roles.cs",
     ": [ItemsRead, SalesRead];", ": [ItemsRead, SalesRead, ReportsRead, ExportsCreate];"),
    ("the cost price goes to every token", SRC + "Controllers/ItemsController.cs",
     "seesCost ? Money.Text(i.CostPrice) : null", "Money.Text(i.CostPrice)"),
    ("any manager reads any export", SRC + "Domain/Roles.cs",
     "exportOwnerId == userId", "true"),
    ("a line total rounds half to even instead of half away from zero", SRC + "Domain/Money.cs",
     "Math.Round(value, 2, MidpointRounding.AwayFromZero)", "Math.Round(value, 2)"),
    ("the SQL line total rounds to a whole unit instead of the cent", SRC + "Data/SalesSql.cs",
     "END, 2), 2)\";", "END, 2))\";"),
    ("a percent discount is read as something else in SQL", SRC + "Data/SalesSql.cs",
     "CASE WHEN {t}.discount_type = 0 THEN", "CASE WHEN {t}.discount_type = 9 THEN"),
    ("a percent discount is read as something else in C#", SRC + "Domain/Money.cs",
     "discountType == PercentDiscount ? unitPrice", "discountType == 9 ? unitPrice"),
    ("a fixed discount comes off once per line, not once per unit, in SQL", SRC + "Data/SalesSql.cs",
     "ELSE {t}.discount END", "ELSE {t}.discount / {t}.quantity_purchased END"),
    ("a fixed discount comes off once per line, not once per unit, in C#", SRC + "Domain/Money.cs",
     "discount / 100m : discount;", "discount / 100m : discount / quantity;"),
    ("the discount is not rounded to the cent before it comes off in SQL", SRC + "Data/SalesSql.cs",
     "END, 2), 2)", "END, 6), 2)"),
    ("the discount is not rounded to the cent before it comes off in C#", SRC + "Domain/Money.cs",
     "Round(quantity * offPerUnit)", "quantity * offPerUnit"),
    ("a typed percent sign matches every item", SRC + "Domain/LikeEscape.cs",
     'input.Replace("\\\\", "\\\\\\\\").Replace("%", "\\\\%").Replace("_", "\\\\_")', "input"),
    ("a redelivered export is written again", SRC + "Exports/ExportWorker.cs",
     "if (export.Status == ExportStatus.Done) return;", 'if (export.Status == "never") return;'),
    ("the report counts suspended and cancelled sales", SRC + "Data/SalesSql.cs",
     "WHERE s.sale_status = {0} AND s.sale_time", "WHERE s.sale_status >= {0} AND s.sale_time"),
    ("the sign-in route has no rate limit", SRC + "Controllers/TokensController.cs",
     "[EnableRateLimiting(LoginLimiter)]", ""),
    ("deleted items are listed", SRC + "Controllers/ItemsController.cs",
     "Where(i => !i.Deleted)", "Where(i => true)"),
    ("item names are not loaded with a sale", SRC + "Controllers/SalesController.cs",
     ".ThenInclude(l => l.Item)", ""),
    ("the till data can be saved to", SRC + "Data/TillDbContext.cs",
     "if (touched) throw", "if (touched && false) throw"),
    ("a token is stored as itself, not as its hash", SRC + "Controllers/TokensController.cs",
     "TokenHash = TokenHasher.Hash(plain),", "TokenHash = plain,"),
    ("an expired token still signs in", SRC + "Auth/TokenAuthenticationHandler.cs",
     "t.TokenHash == hash && t.ExpiresAt > now", "t.TokenHash == hash"),
    ("an export has no length limit", SRC + "Controllers/Requests.cs",
     "protected override int? MaxDays => OneYearInDays;", "protected override int? MaxDays => null;"),
]


def parse_slice(arg):
    if not arg:
        return 1, len(MUTANTS)
    lo, _, hi = arg.partition("-")
    return int(lo), int(hi or lo)


def main():
    lo, hi = parse_slice(sys.argv[1] if len(sys.argv) > 1 else "")
    caught = ran = 0
    for number, (name, rel, old, new) in enumerate(MUTANTS, start=1):
        if not lo <= number <= hi:
            continue
        path = ROOT / rel
        original = path.read_text(encoding="utf-8")
        if original.count(old) != 1:
            print(f"SKIPPED  {number:2} (pattern not found exactly once): {name}")
            continue
        path.write_text(original.replace(old, new), encoding="utf-8", newline="")
        try:
            result = subprocess.run(
                ["dotnet", "test", "TillcarryApi.slnx", "--nologo", "-v", "q"],
                cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=480)
        except subprocess.TimeoutExpired:
            print(f"TIMEOUT  {number:2} {name}", flush=True)
            ran += 1
            continue
        finally:
            path.write_text(original, encoding="utf-8", newline="")
        ran += 1
        # A mutant that does not compile proves nothing, so it never counts as caught.
        if "error CS" in result.stdout:
            print(f"BROKEN   {number:2} {name} (does not compile)", flush=True)
            continue
        ok = result.returncode != 0
        caught += ok
        print(f"{'CAUGHT  ' if ok else 'SURVIVED'} {number:2} {name}", flush=True)

    print(f"\n{caught} of {ran} mutants caught")
    return 0 if caught == ran else 1


if __name__ == "__main__":
    sys.exit(main())
