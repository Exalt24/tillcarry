# laravel-api

A Laravel REST API over the PostgreSQL database that `tillcarry migrate` builds from the legacy till system. This is the rebuild half of the "salvage or rebuild?" question: it shows what a modern backend over the migrated data looks like.

It reads the migrated sales, items and payments and serves them behind token authentication with two roles. A queued job builds a daily sales export off the request path. The same Eloquent models also read the legacy MySQL database, so the two sides can be compared in tests.

Laravel 13 on PHP 8.4, Sanctum tokens, PostgreSQL 17 for the app and the migrated data, MySQL 8.4 for the legacy read, Redis 7 for the queue, PHPUnit for tests. It runs on the sample dataset the repository seeds. It is not a live shop's data.

A captured run (tokens for both roles, a refused request, a report, a queued export) is in [docs/laravel-api-captured.txt](https://github.com/Exalt24/tillcarry/blob/main/docs/laravel-api-captured.txt): real responses from the local stack.

## What it does

| Route | Who | What |
|---|---|---|
| `POST /api/tokens` | anyone, 5 tries a minute | Email and password for a token that expires in seven days. The token carries abilities decided by the role. |
| `DELETE /api/tokens` | signed in | Revokes the token in use. |
| `GET /api/items` | cashier, manager | Catalogue with `category`, `q` search and `per_page`. A cashier never receives `cost_price`. |
| `GET /api/sales`, `GET /api/sales/{id}` | cashier, manager | Completed sales with line totals, payments and the sale total. |
| `GET /api/reports/daily-sales?from&to` | manager | Sales count, revenue and paid amount per day, from one SQL query. |
| `POST /api/exports`, `GET /api/exports/{id}` | manager | Queues the daily sales CSV on Redis. A manager can only read their own exports. |

Money is summed by the database on exact decimals and sent as a string, never a float. `discount_type` 0 is a percent off the line and 1 a fixed amount off each unit, and the discount is rounded to the cent before it comes off, as the till's own `Sale_lib::get_item_discount` does. `total` is the sum of line totals before tax; `paid` is payments minus cash refunds, so it includes tax.

## Run it

Needs Docker. From the repository root:

```bash
docker compose up -d --wait                                # MySQL and PostgreSQL
tillcarry seed && tillcarry migrate                        # the till data the API reads (see the root README)
docker compose --profile laravel up -d --wait redis
docker compose --profile laravel run --rm php composer install
docker compose --profile laravel run --rm php php artisan migrate --force   # users, tokens, exports tables (schema public)
docker compose --profile laravel run --rm php php artisan db:seed --force   # a lab manager and a lab cashier
docker compose --profile laravel run --rm php php artisan test
docker compose --profile laravel run --rm php php artisan queue:work --stop-when-empty
```

The lab accounts are `manager@tillcarry.test` and `cashier@tillcarry.test`, both with the password `lab-only`, which only exists on this local stack.

## Tests

34 PHPUnit tests run against the real PostgreSQL stack with the migrated data in it. Each test rolls back, so the till data is never touched.

- **Authentication.** Wrong password and unknown email give the same answer. A revoked token stops working. The login route answers 429 after five tries.
- **Authorization both ways.** A cashier gets 403 on the report and the export and a manager gets 200 on the same routes. A cashier never sees `cost_price` and a manager does. One manager cannot read another manager's export.
- **Numbers.** A sale total and the daily report are each recounted a second way in PHP with exact decimal arithmetic (bcmath), row by row from the raw tables, and must match to the cent.
- **Discounts.** The seeded data has no fixed discounts, so a test adds a sale that does (a quantity of three, a fraction of one, a return) and checks the sale list, the sale detail, the daily report and the export against totals worked out by hand from the till's rule.
- **Queries.** The sale list issues the same number of queries for 5 rows or 100, and one sale with many lines costs a fixed number of queries.
- **Queue.** The job is queued once with a 202 answer. It writes the CSV. A redelivered job leaves the finished file alone. A job that gives up marks the export failed with the reason. A job really travels through Redis and a worker runs it.
- **Both databases.** The same item model and the same money SQL give the same catalogue and the same cents on the legacy MySQL database and the migrated PostgreSQL one. The only differences are the rows the migration quarantined, which the test checks against the rejects table.

`php tests/mutation_check.php` breaks the code one guard at a time (a missing ability check, a policy that always says yes, an eager load removed, a percent discount read as fixed, a fixed discount taken once per line instead of once per unit, a discount not rounded before it comes off, a percent sign passed unescaped to `LIKE`, a redelivered job that rewrites, suspended sales counted, the rate limit removed from login or from sign-up, the cost price sent to every token) and requires the suite to fail each time. 12 of 12 broken versions are caught. CI runs both in `.github/workflows/laravel-api.yml`.

## What was hard

Reporting over the migrated schema meant being exact about two things. The first is money: an early recount in PHP floats came out one cent off the database on one day, and the fix was the test (bcmath), because the database was right. The second is the shared model: `ospos.ospos_items` is a PostgreSQL schema and a table on one side and a MySQL database and a table on the other, and the schema-qualified table name lets one model read both.

## Limits

Read-only over the till data, on invented sample data, with no web front end. The abilities are a small fixed set per role. It has no admin screens, no Horizon, Passport or Nova, and no hosted deployment.
