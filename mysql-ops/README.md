# mysql-ops

A MySQL 8.4 database layer over the till's own schema (OSPOS 3.3.9, the same `schema/` files the migration uses): stored functions, views, stored procedures, triggers, a nightly event, CSV export, and one slow report made fast. The data is generated. It runs in its own container and database, so it does not touch the migration lab.

## Run it

Needs Docker and Python 3.11+. From the repository root:

```bash
pip install -e ".[dev]"
docker compose -f mysql-ops/docker-compose.yml up -d --wait   # MySQL 8.4 on 127.0.0.1:13318
python -m pytest -q mysql-ops/tests                           # 21 tests, small generated dataset
python mysql-ops/tests/mutation_check.py                      # 6 planted faults, each must turn a test red
python mysql-ops/bench.py                                     # about a million sale lines, before and after
python mysql-ops/export_report.py                             # yesterday's close and the reorder list as CSV
```

`bench.py` drops and rebuilds the `tillops` database. Connection settings come from `TILLOPS_MYSQL_HOST`, `_PORT`, `_USER`, `_PASSWORD` and `_DB`.

## What is in it

| File | What it holds |
| --- | --- |
| `sql/01_tables.sql` | `ops_` tables: price audit, daily close, repair findings. The till's tables are not altered. |
| `sql/02_functions.sql` | `fn_line_total`, `fn_sale_total`, `fn_stock_on_hand` |
| `sql/03_views.sql` | `v_sale_totals`, `v_daily_sales`, `v_item_monthly_sales`, `v_stock_status` |
| `sql/04_procedures.sql` | `sp_daily_close`, `sp_reorder_report`, `sp_item_summary_report`, `sp_repair_data` |
| `sql/05_triggers.sql` | price change audit; stock movement when a sale line is added, changed or removed, and when a sale is completed or cancelled |
| `sql/06_events.sql` | `ev_daily_close`, which closes yesterday at 00:10 UTC |
| `sql/07_indexes.sql` | the one added index |

The files use the `mysql` client's `DELIMITER` syntax, and CI loads `01` to `06` with that client as well as from Python.

## The slow report

The till's "Items summary" report, as OSPOS 3.3.9 builds it with default settings (`sql/report_before.sql`): two temporary tables and a final query, each filtering on `DATE(sale_time)`. I wrote the SQL out by hand from the PHP that builds it and timed it in MySQL; the PHP application was not run for the timing. Measured for one month on 999,602 sale lines and 333,334 sales.

| Step | Time | Change |
| --- | --- | --- |
| 1. As OSPOS builds it | 4,306 ms | none |
| 2. Same SQL, date range on `sale_time` | 339 ms | `DATE(sale_time) BETWEEN ...` replaced in three places |
| 3. Rewritten as one statement | 180 ms | no temporary tables; lines and taxes summed per item once |
| 4. Index on `(sale_status, sale_time, sale_type)` | 160 ms | `sql/07_indexes.sql` |

All four steps return the same 1,000 rows, and `bench.py` stops if one differs. Step 2 is where most of the time goes away: with `DATE()` around the column, MySQL reads every sale and every tax row; with a plain range it uses the `sale_time` index the till already has. The plan for filling the first temporary table shows it:

```
before: Index scan on sales_items_taxes using PRIMARY ... rows=999602
after:  Covering index range scan on sales using sale_time ... rows=13699
```

Full plans (`EXPLAIN ANALYZE` for every step) and timings are in [docs/bench.txt](docs/bench.txt).

Measured on an AMD Ryzen 7 9800X3D with 62 GB of RAM, Windows 11, MySQL 8.4.13 in Docker with the default 128 MB buffer pool, median of 5 runs after a warm-up run. Other work was running on the PC and timings moved between three runs: step 1 took 3.4 to 4.8 s and step 4 155 to 184 ms. The index is the smallest gain and in one of those runs it was within the noise.

The other jobs on the same data, one run each: `sp_daily_close` 14 ms, `sp_reorder_report` 124 ms (204 items to order), and a report-only `sp_repair_data` over everything 11.9 s.

## Data repair

`CALL sp_repair_data(0)` reports, `CALL sp_repair_data(1)` repairs, in one transaction:

| Check | Repair |
| --- | --- |
| on hand differs from the sum of the item's stock movements | set to the sum of the movements |
| movements exist with no on-hand row | add the row |
| a tax row for a sale line that does not exist (the till's own foreign key allows this) | delete, keeping a JSON copy |
| a payment for a sale that does not exist | delete, keeping a JSON copy |
| a sale's tax total differs from its line taxes by a cent or more | rewrite the total; reported only when the tax is split over several total rows |

The test plants one of each, checks that a report-only run changes nothing, repairs, and checks that a second run finds nothing.

## Tableau dashboard

`tableau/till.twbx` is a Tableau workbook over the same generated sample data, about a million sale lines. The data travels inside it as a Hyper extract, so it opens in the free Tableau Public without a database. This is the dashboard as Tableau Public 2025.1 draws it:

![Till overview dashboard in Tableau Public, built from generated sample data](tableau/dashboard.png)

| Sheet | What it shows | Rows come from |
| --- | --- | --- |
| Totals | net revenue, cost, margin, margin %, number of sales | `v_daily_sales`; margin and margin % are Tableau calculated fields |
| Sales by month | net revenue per month | `v_daily_sales` |
| Top items | the ten items with the most net revenue | `v_item_monthly_sales` |
| Categories | net revenue by category | `v_item_monthly_sales` |
| Reorder list | what to order for location `stock`, lowest days of cover first, from 30 days of sales and 14 days of cover | `sp_reorder_report` |

The totals on screen (313,359 completed sales, 66,406,271.57 net revenue, 47,617,698.45 cost) equal the same sums taken straight from `ospos_sales` and `ospos_sales_items`, without the views or the stored functions.

To rebuild it:

```bash
docker compose -f mysql-ops/docker-compose.yml up -d --wait
pip install -e ".[dev]" -r mysql-ops/tableau/requirements.txt
python mysql-ops/opslib.py                    # about a million sale lines
python mysql-ops/tableau/export_extract.py    # writes mysql-ops/tableau/till.twbx
python -m pytest -q mysql-ops/tableau         # every field the workbook names exists in the extract
```

`tableau/till.twb` is the workbook itself, as XML; `export_extract.py` packs it with the extract, so run the export again after changing it. The test reads the field names out of the workbook and checks them against the extract with the Hyper API, so CI needs no Tableau. Like `mysql-ops/tests`, it refills the `tillops` database with a small dataset.

## Rules the code follows

- A fixed discount is per unit and a percent discount is per line, as in the till's `Sale_lib::get_item_discount`.
- Stock moves for completed sales of items that carry stock. A return has a negative quantity and puts stock back.
- Days are UTC days.

## Limits

- Generated data: two stock locations and one tax rate. The report follows the till's default of prices without tax; tax-included pricing is not covered.
- The nightly event does not catch up a night the server was down.
- The repair leaves alone a stock figure that has no movement history.
