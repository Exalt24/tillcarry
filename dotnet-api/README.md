# dotnet-api

A C# / ASP.NET Core REST API over the PostgreSQL database that `tillcarry migrate` builds from the legacy till system.

It answers the same rebuild question as [laravel-api](https://github.com/Exalt24/tillcarry/blob/main/laravel-api/README.md), a second time in .NET. The tables, the endpoints, the two roles, the auth rule and the export behaviour are the same.

It reads the migrated sales, items and payments through EF Core with Npgsql and serves them behind token authentication with two roles. A hosted background service builds a daily sales export off the request path. The existing `ospos` schema is mapped, never migrated or altered; the API's own tables (users, tokens, exports) live next to it in a separate `dotnet_api` schema that the API creates when it starts.

ASP.NET Core on .NET 10 (the current LTS), EF Core 10 with Npgsql, PostgreSQL 17, xUnit and `WebApplicationFactory` for tests. It runs on the sample dataset the repository seeds. It is not a live shop's data.

A captured run against the container (tokens for both roles, a refused request, a report, a queued export) is in [docs/dotnet-api-captured.txt](https://github.com/Exalt24/tillcarry/blob/main/docs/dotnet-api-captured.txt): real responses from the local stack. The test and mutation output is in [docs/dotnet-api-test-run.txt](https://github.com/Exalt24/tillcarry/blob/main/docs/dotnet-api-test-run.txt).

## What it does

| Route | Who | What |
|---|---|---|
| `POST /api/tokens` | anyone, 5 tries a minute | Email and password for a token that expires in seven days. The token carries abilities decided by the role. |
| `DELETE /api/tokens` | signed in | Revokes the token in use. |
| `GET /api/items` | cashier, manager | Catalogue with `category`, `q` search, `per_page` and `page`. A cashier never receives `cost_price`. |
| `GET /api/sales`, `GET /api/sales/{id}` | cashier, manager | Completed sales with line totals, payments and the sale total. |
| `GET /api/reports/daily-sales?from&to` | manager | Sales count, revenue and paid amount per day, from one SQL query. |
| `POST /api/exports`, `GET /api/exports/{id}` | manager | Queues the daily sales CSV. A manager can only read their own exports. |

Money is a `decimal` from the column to the response and is sent as a string, never a float. `discount_type` 0 is a percent off the line and 1 a fixed amount off each unit, and the discount is rounded to the cent before it comes off, as the till's own `Sale_lib::get_item_discount` does. A line total is rounded to the cent, half away from zero, which is what PostgreSQL's `ROUND` does and what `Math.Round` does not do by default. `total` is the sum of line totals before tax; `paid` is payments minus cash refunds, so it includes tax. A test checks that a reflection scan finds no `double` or `float` property in the models or responses.

## Auth and the role rule

A token is 32 random bytes. Only its SHA-256 hash is stored, so a copy of the table cannot sign anyone in. A sign-in with an unknown email and one with a wrong password get the same 422 answer and run the same password hashing work. The sign-in route is limited to five tries a minute per client address with the built-in rate limiter.

What a token may do is decided once, from the role at the moment it is issued: a manager token holds `items:read`, `sales:read`, `reports:read` and `exports:create`, a cashier token holds the first two. Each endpoint requires one ability through an authorization policy, so a cashier gets 403 on the report and the export, and a role the code does not know gets the cashier set. `cost_price` is sent only to a token that holds `reports:read`.

## Run it

Needs Docker and the .NET 10 SDK. From the repository root:

```bash
docker compose up -d --wait                         # MySQL and PostgreSQL
tillcarry seed && tillcarry migrate                 # the till data the API reads (see the root README)
cd dotnet-api
dotnet test                                         # 89 tests against that PostgreSQL
dotnet run --project src/Tillcarry.Api              # http://localhost:5000 (the port is printed at start up)
```

Or as a container, with the two lab accounts created at start up and the API on port 18080:

```bash
docker compose --profile dotnet up -d --build dotnet-api
curl -s http://127.0.0.1:18080/up
```

The lab accounts are `manager@tillcarry.test` and `cashier@tillcarry.test`, both with the password `lab-only`, which only exists on this local stack. They are created only when `Lab__SeedUsers` is `true`, which the compose service and the test host set. The database comes from `TILLCARRY_PG_HOST`, `TILLCARRY_PG_PORT`, `TILLCARRY_PG_USER`, `TILLCARRY_PG_PASSWORD` and `TILLCARRY_PG_DATABASE`, the same names the Python tool uses, or from one `ConnectionStrings__Postgres` value. The defaults point at the repository's compose PostgreSQL.

## The export

`POST /api/exports` validates the range (a year at most), stores an export row as `queued`, puts its id on an in-process channel and answers 202. A hosted `BackgroundService` reads the channel, builds the CSV with the same query the report uses and marks the row `done`. It tries three times with a wait of 5 and then 30 seconds, and a job that gives up marks the export `failed` with the reason. A redelivered job finds the export already done and leaves the file alone. When the process starts it queues every export a stopped process left `queued` or `running`, so a restart loses no work.

This differs from the Laravel part on purpose: the queue is in the API process, not Redis. The state lives in PostgreSQL, so the export survives a restart, but a second API instance would not share the channel.

## Tests

89 tests, 38 unit and 51 integration, in `tests/Tillcarry.Api.Tests`. The integration tests start the real application with `WebApplicationFactory` against the PostgreSQL stack with the migrated data in it. They write to the API's own tables and, for the discount tests, add one sale to the till tables; they remove both.

- **Authentication.** Wrong password and unknown email give the same answer. A revoked token and an expired token stop working. Only the hash of a token is stored. The sign-in route answers 429 after five tries.
- **Authorization both ways.** A cashier gets 403 on the report and the export and a manager gets 200 and 202 on the same routes. A cashier never sees `cost_price` and a manager does. One manager cannot read another manager's export.
- **Numbers.** Every sale total on a page of 100, and every day of the September report, is recounted a second way from the raw rows with plain decimal arithmetic and must match to the cent. The sale list (summed by PostgreSQL) and the sale detail (summed in C# with `Money.LineTotal`) must agree on 150 sales. Unit tests pin the half-away-from-zero rule, a percent and a fixed discount, and fractional quantities. The seeded data has no fixed discounts, so the integration tests add a sale that does and check the list, the detail and the daily report against totals worked out by hand from the till's rule.
- **Queries.** The sale list issues the same number of queries for 5 rows or 100, and one sale with five lines costs the same as one with a single line, with every item name loaded.
- **Search and paging.** The category and name filters give the same counts as plain SQL. A typed `%` or `_` matches literally, so it finds nothing. A page size of 0 or 101 is a 422. Deleted items are never listed and suspended or cancelled sales are never counted.
- **Export.** A 202 first, then the worker finishes and the CSV matches the report row for row. A redelivered job leaves the file alone. A job that cannot write ends as `failed` with a reason. A restart finishes an export left queued.
- **The till data is read only.** Saving a change to a till entity throws, and the test runs inside a transaction that is rolled back so even a broken guard cannot change the data.

`python tests/mutation_check.py` breaks the code one guard at a time and requires the suite to fail each time. The 22 broken versions are: a cashier token reaching the report, a cashier given the manager abilities, the cost price sent to every token, any manager reading any export, a line total rounded half to even, the SQL line total rounded to a whole unit, a percent discount read as something else in SQL and in C#, a fixed discount taken once per line in SQL and in C#, a discount not rounded before it comes off in SQL and in C#, a typed percent sign left unescaped, a redelivered export rewritten, suspended sales counted, the sign-in rate limit removed, deleted items listed, item names not loaded, the till data made writable, a token stored as itself, an expired token accepted and the export length limit removed. 22 of 22 were caught, run as two slices of eleven; the output is in `docs/dotnet-api-test-run.txt`. The money rounding guard and the role rule are among them: deleting `MidpointRounding.AwayFromZero` fails the rounding tests, and giving a cashier the manager abilities fails the role tests. CI runs the build, the tests and this check in `.github/workflows/dotnet-api.yml` on `ubuntu-latest` only.

## What was hard

Two things. The first is rounding. .NET's `Math.Round` goes to the even neighbour at a halfway value and PostgreSQL's `ROUND` goes away from zero, so 0.125 is 0.12 in one and 0.13 in the other. The detail endpoint sums in C# and the list sums in SQL, and the only reason that is safe is a test that makes them agree on real rows and a mutation check that breaks each side. The second is the shared database: the API has to add users, tokens and exports without touching the schema `tillcarry verify` just proved, so they go in their own schema, created idempotently under an advisory lock, and a guard refuses to save anything to the till entities.

## Limits

Read-only over the till data, on invented sample data, with no web front end. The queue is in-process. The abilities are a small fixed set per role. There are no admin screens, no refresh tokens, and no hosted deployment. It was built and tested on SDK 10.0.405 with the target `net10.0`.
