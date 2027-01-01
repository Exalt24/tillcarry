# dotnet-legacy

A sales and payments API on .NET Core 2.1 and EF Core 2.0, kept on those versions on purpose, with the tests that were written before each change, the four defects they found and fixed, and a fifth found by reading the till's source.

It sits next to [dotnet-api](https://github.com/Exalt24/tillcarry/blob/main/dotnet-api/README.md), which is the same till data on .NET 10. This one answers a different question: what does it take to change a service that has to stay on .NET Core 2.1 and Entity Framework Core 2.0, where the test coverage starts at nothing?

The first commit of this folder is the service as it came, written the way a service of that age usually is, with seven tests that only pin what it does today. The second commit fixes four defects those tests exposed, one behaviour at a time, and the second suite asserts the corrected behaviour. `git log -- dotnet-legacy` shows both steps.

## The four fixes

| What the characterization tests showed | The fix | The test that holds it | The mutant that proves the test |
|---|---|---|---|
| The list filter called two helper methods, so EF Core 2.0 could not translate it and ran it in memory (a "could not be translated and will be evaluated locally" warning, and every sale loaded first) | The filter written inline, so the `WHERE` is in the SQL | `The_list_filter_is_translated_to_sql` reads the logged command for `"Status" = 0` and `"SaleTime" >=`, and fails on any evaluated-locally warning | the helper method put back |
| Two more queries per sale (lines, then payments), so 23 sales cost 47 queries | `Include` for both, so the count is 3 whether 6 or 60 sales come back | `The_query_count_does_not_grow_with_the_rows` | the `Include` removed |
| `Math.Round` goes to the even neighbour at a halfway value: 0.125 was 0.12 and 0.135 was 0.14 | `MidpointRounding.AwayFromZero`, which is what the till's own reports show | a theory of seven halfway cases, and a recount of every sale total from the raw rows with plain decimal arithmetic | the rounding argument removed |
| A gateway that delivers an event twice paid the sale twice | The event id is checked first and has a unique index behind it, so a redelivery answers 200 and writes nothing, and a race between two deliveries keeps one row | `A_redelivered_webhook_pays_once_and_still_answers_200`, `The_unique_index_refuses_a_second_row_for_one_gateway_event` | the check and the index removed, and the index alone removed |

A fifth defect was fixed later. The service took a fixed discount off once per line, and the till it follows (OSPOS 3.3.9, `Sale_lib::get_item_discount`) takes it off each unit and rounds the discount to the cent first. The recount in the tests had used the same formula as the service, so the two agreed with each other. `A_discount_comes_off_as_the_till_takes_it_off` and `A_seeded_sale_takes_its_fixed_discount_off_each_unit` now hold totals worked out by hand from the till's rule.

The webhook signature is also compared in constant time now. That change is not visible to a test, so no test claims it.

## Run it

```bash
# needs the .NET Core 2.1 SDK (global.json pins 2.1.818); the first restore is slow
cd dotnet-legacy
dotnet test tests/Tillcarry.Legacy.Tests       # 26 tests, about 3 seconds
python mutation_check.py                       # 12 mutants, each in a temporary copy
dotnet run --project src/Tillcarry.Legacy      # creates and seeds till-legacy.db, then serves /api/sales
```

`python mutation_check.py` breaks the code one guard at a time and requires the suite to fail each time: the helper-method filter, the removed `Include`, rounding to even, a fixed discount taken once per line, a discount not rounded before it comes off, a refund counted as a payment, an exclusive from time, an inclusive to time, a detail page for a sale that is not completed, any signature accepted, the redelivery check and index removed, and the index alone removed. 12 of 12 were caught; the output is in [docs/dotnet-legacy-test-run.txt](https://github.com/Exalt24/tillcarry/blob/main/docs/dotnet-legacy-test-run.txt). Removing only the pre-check leaves the behaviour right, because the unique index still keeps one row, so that is not counted as a mutant.

CI runs the 26 tests in `.github/workflows/dotnet-legacy.yml` inside Microsoft's own `dotnet/core/sdk:2.1` image on `ubuntu-latest`, because the 2.1 runtime needs OpenSSL 1.x and today's runner images do not carry it.

## What was hard

Three things, all of them version traps rather than logic.

The `Microsoft.AspNetCore.App` metapackage of the 2.1 line carries EF Core 2.1, so referencing it would quietly replace the 2.0 provider this folder is meant to stay on. The project references the individual `Microsoft.AspNetCore` and `Microsoft.AspNetCore.Mvc` packages and pins `Microsoft.EntityFrameworkCore.Sqlite` 2.0.3 explicitly.

The 2.1 test host (`WebApplicationFactory`) finds the application through a method named exactly `CreateWebHostBuilder(string[] args)` on `Program`, and the first run failed until `Program` had one.

The SQLite provider runs a `PRAGMA foreign_keys` command every time a connection opens, and EF Core logs it as an executed command, so counting commands doubled every number. The tests count executed `SELECT`s only.

## Stack

C#, ASP.NET Core 2.1 (MVC), EF Core 2.0.3 with SQLite, xUnit 2.4 and `Microsoft.AspNetCore.Mvc.Testing` 2.1, the .NET Core 2.1.818 SDK.

## Limits

SQLite, not PostgreSQL, so the suite needs no database service; the PostgreSQL work is in [dotnet-api](https://github.com/Exalt24/tillcarry/blob/main/dotnet-api/README.md). Sample data written by `Seeder`, and the signing secret in `appsettings.json` is a lab value. One list endpoint, one detail endpoint and one webhook, with no authentication on the read routes. Runs on a machine that still has a .NET Core 2.1 runtime, which Microsoft stopped supporting in 2021.
