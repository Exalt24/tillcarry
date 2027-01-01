"""The functions, views, procedures, triggers, event and export, checked against figures worked out in Python."""

import csv
import json
import time
from collections import defaultdict
from datetime import date, timedelta
from decimal import ROUND_HALF_UP, Decimal

import bench
import export_report
import opslib
import pymysql
import pytest

D = Decimal
CENT = D("0.01")


def q(db, sql, params=None):
    return opslib.query(db, sql, params)


def one(db, sql, params=None):
    return q(db, sql, params)[0][0]


def line_total(qty, price, discount, kind):
    """The till's rule: a percent off the line, or a fixed amount off each unit, rounded to the cent."""
    off = qty * (price * discount / 100 if kind == 0 else discount)
    return (qty * price - off.quantize(CENT, ROUND_HALF_UP)).quantize(CENT, ROUND_HALF_UP)


def drift(db):
    """Item and location pairs whose on-hand figure differs from the sum of their stock movements."""
    return q(db, """SELECT q.item_id, q.location_id FROM ospos_item_quantities q
        JOIN (SELECT trans_items, trans_location, SUM(trans_inventory) AS total FROM ospos_inventory GROUP BY 1, 2) AS m
          ON m.trans_items = q.item_id AND m.trans_location = q.location_id
        WHERE q.quantity <> m.total""")


def stock(db, item, location=1):
    return one(db, "SELECT fn_stock_on_hand(%s, %s)", (item, location))


def new_sale(db, status=0, when="2026-03-10 10:00:00"):
    q(db, "INSERT INTO ospos_sales (sale_time, employee_id, sale_status) VALUES (%s, 1, %s)", (when, status))
    return one(db, "SELECT LAST_INSERT_ID()")


def add_line(db, sale, item, qty, line=1, price="10.00", location=1):
    q(db, """INSERT INTO ospos_sales_items (sale_id, item_id, line, quantity_purchased, item_cost_price, item_unit_price, item_location)
        VALUES (%s, %s, %s, %s, 6.00, %s, %s)""", (sale, item, line, qty, price, location))


# ----- functions and views -------------------------------------------------------------------------------

@pytest.mark.parametrize("qty,price,discount,kind", [
    ("1.000", "10.00", "0.00", 0), ("3.000", "19.99", "5.00", 0), ("2.000", "7.25", "1.00", 1),
    ("0.500", "0.05", "0.00", 0), ("-2.000", "10.00", "10.00", 0), ("1.000", "33.33", "12.50", 0),
])
def test_line_total_function(db, qty, price, discount, kind):
    got = one(db, "SELECT fn_line_total(%s, %s, %s, %s)", (qty, price, discount, kind))
    assert got == line_total(D(qty), D(price), D(discount), kind)


def test_sale_total_function_and_view_agree_with_the_lines(db):
    sale = one(db, "SELECT MIN(sale_id) FROM ospos_sales WHERE sale_status = 0")
    lines = q(db, "SELECT quantity_purchased, item_unit_price, discount, discount_type FROM ospos_sales_items WHERE sale_id = %s", (sale,))
    want = sum(line_total(*row) for row in lines)
    assert one(db, "SELECT fn_sale_total(%s)", (sale,)) == want
    net, tax, paid = q(db, "SELECT net_total, tax, paid FROM v_sale_totals WHERE sale_id = %s", (sale,))[0]
    assert net == want
    assert paid == (net + tax).quantize(CENT)


def test_daily_sales_view_covers_completed_sales_only(db):
    assert one(db, "SELECT SUM(sales_count) FROM v_daily_sales") == one(db, "SELECT COUNT(*) FROM ospos_sales WHERE sale_status = 0")


# ----- daily close ---------------------------------------------------------------------------------------

def expected_close(db, day):
    lines = q(db, """SELECT s.sale_id, li.quantity_purchased, li.item_unit_price, li.discount, li.discount_type, li.item_cost_price
        FROM ospos_sales s JOIN ospos_sales_items li ON li.sale_id = s.sale_id
        WHERE s.sale_status = 0 AND DATE(s.sale_time) = %s""", (day,))
    payments = defaultdict(D)
    for kind, amount in q(db, """SELECT p.payment_type, p.payment_amount - p.cash_refund FROM ospos_sales s
            JOIN ospos_sales_payments p ON p.sale_id = s.sale_id WHERE s.sale_status = 0 AND DATE(s.sale_time) = %s""", (day,)):
        payments[kind] += amount
    return (len({r[0] for r in lines}), len(lines), sum(line_total(*r[1:5]) for r in lines),
            sum((r[1] * r[5]).quantize(CENT, ROUND_HALF_UP) for r in lines)), dict(payments)


def close_of(db, day):
    head = q(db, "SELECT sales_count, line_count, net_revenue, cost, margin, tax FROM ops_daily_close WHERE close_day = %s", (day,))[0]
    payments = dict(q(db, "SELECT payment_type, amount FROM ops_daily_close_payments WHERE close_day = %s", (day,)))
    return head, payments


def test_daily_close_matches_the_raw_rows_and_can_be_rerun(db):
    # A day that also has a suspended or cancelled sale, so counting one would show.
    day = str(one(db, """SELECT DATE(sale_time) FROM ospos_sales WHERE sale_time < '2026-01-01'
        GROUP BY DATE(sale_time) HAVING SUM(sale_status = 0) > 1 AND SUM(sale_status <> 0) > 0 ORDER BY 1 LIMIT 1"""))
    q(db, "CALL sp_daily_close(%s)", (day,))
    first = close_of(db, day)
    q(db, "CALL sp_daily_close(%s)", (day,))
    assert close_of(db, day) == first
    (sales, lines, revenue, cost, margin, tax), payments = first
    want, want_payments = expected_close(db, day)
    assert want[0] > 0
    assert (sales, lines, revenue, cost) == want
    assert margin == revenue - cost
    assert payments == want_payments
    assert sum(payments.values()) == revenue + tax


def test_daily_close_of_an_empty_day_is_zero_and_a_future_day_is_refused(db):
    q(db, "CALL sp_daily_close('2024-01-01')")
    assert close_of(db, "2024-01-01") == ((0, 0, D("0.00"), D("0.00"), D("0.00"), D("0.00")), {})
    with pytest.raises(pymysql.err.OperationalError, match="not in the future"):
        q(db, "CALL sp_daily_close(CURRENT_DATE + INTERVAL 1 DAY)")


# ----- reorder report ------------------------------------------------------------------------------------

def test_reorder_report_suggests_whole_packs_for_short_stock(db):
    q(db, "UPDATE ospos_item_quantities SET quantity = 3 WHERE item_id = 1 AND location_id = 1")
    q(db, "UPDATE ospos_item_quantities SET quantity = 5000 WHERE item_id = 2 AND location_id = 1")
    try:
        rows = {r[0]: r for r in q(db, "CALL sp_reorder_report(1, '2027-01-01', 30, 14)")}
        assert 2 not in rows
        _, _, supplier, on_hand, level, sold, _, suggested = rows[1]
        assert supplier.startswith("Supplier ")
        shortfall = level + sold * 14 / 30 - on_hand
        assert suggested >= shortfall > suggested - 12
        assert suggested % 12 == 0
        assert not [r for r in rows if r > 995], "service items carry no stock"
    finally:
        for item in (1, 2):  # put the ledger figure back
            q(db, """UPDATE ospos_item_quantities SET quantity =
                (SELECT SUM(trans_inventory) FROM ospos_inventory WHERE trans_items = %s AND trans_location = 1)
                WHERE item_id = %s AND location_id = 1""", (item, item))


def test_reorder_report_refuses_a_zero_window(db):
    with pytest.raises(pymysql.err.OperationalError, match="window of 1 day"):
        q(db, "CALL sp_reorder_report(1, '2027-01-01', 0, 14)")


# ----- triggers ------------------------------------------------------------------------------------------

def test_price_change_is_audited_once_and_other_changes_are_not(db):
    old_cost, old_price = q(db, "SELECT cost_price, unit_price FROM ospos_items WHERE item_id = 10")[0]
    before = one(db, "SELECT COUNT(*) FROM ops_price_audit")
    q(db, "SET @app_user = 'mgr.santos'")
    q(db, "UPDATE ospos_items SET name = 'Renamed' WHERE item_id = 10")
    q(db, "UPDATE ospos_items SET unit_price = unit_price WHERE item_id = 10")
    assert one(db, "SELECT COUNT(*) FROM ops_price_audit") == before
    q(db, "UPDATE ospos_items SET unit_price = unit_price + 1.50 WHERE item_id = 10")
    q(db, "SET @app_user = NULL")
    rows = q(db, """SELECT item_id, old_cost_price, new_cost_price, old_unit_price, new_unit_price, changed_by
        FROM ops_price_audit ORDER BY audit_id DESC LIMIT 1""")
    assert one(db, "SELECT COUNT(*) FROM ops_price_audit") == before + 1
    assert rows[0] == (10, old_cost, old_cost, old_price, old_price + D("1.50"), "mgr.santos")


def test_a_sale_line_takes_stock_and_changing_or_voiding_it_gives_it_back(db):
    start = stock(db, 20)
    sale = new_sale(db)
    add_line(db, sale, 20, 4)
    assert stock(db, 20) == start - 4
    q(db, "UPDATE ospos_sales_items SET quantity_purchased = 1 WHERE sale_id = %s", (sale,))
    assert stock(db, 20) == start - 1
    q(db, "UPDATE ospos_sales_items SET item_location = 2 WHERE sale_id = %s", (sale,))
    assert stock(db, 20) == start
    q(db, "UPDATE ospos_sales_items SET item_location = 1 WHERE sale_id = %s", (sale,))
    q(db, "DELETE FROM ospos_sales_items WHERE sale_id = %s", (sale,))
    assert stock(db, 20) == start
    assert drift(db) == []


def test_only_completed_sales_hold_stock(db):
    start, other = stock(db, 21), stock(db, 22)
    sale = new_sale(db, status=1)  # suspended
    add_line(db, sale, 21, 2, line=1)
    add_line(db, sale, 21, 3, line=2)  # the same item twice in one sale
    add_line(db, sale, 22, 1, line=3)
    assert (stock(db, 21), stock(db, 22)) == (start, other)
    q(db, "UPDATE ospos_sales SET sale_status = 0 WHERE sale_id = %s", (sale,))
    assert (stock(db, 21), stock(db, 22)) == (start - 5, other - 1)
    q(db, "UPDATE ospos_sales SET comment = 'no status change' WHERE sale_id = %s", (sale,))
    assert (stock(db, 21), stock(db, 22)) == (start - 5, other - 1)
    q(db, "UPDATE ospos_sales SET sale_status = 2 WHERE sale_id = %s", (sale,))  # cancelled
    assert (stock(db, 21), stock(db, 22)) == (start, other)
    assert drift(db) == []


def test_a_return_restocks_and_a_service_item_moves_nothing(db):
    start = stock(db, 23)
    sale = new_sale(db)
    add_line(db, sale, 23, -2, line=1)
    movements = one(db, "SELECT COUNT(*) FROM ospos_inventory")
    add_line(db, sale, 1000, 1, line=2)
    assert stock(db, 23) == start + 2
    assert one(db, "SELECT COUNT(*) FROM ospos_inventory") == movements
    assert drift(db) == []


# ----- repair --------------------------------------------------------------------------------------------

def findings(db):
    return {name: found for _, name, found, _ in q(db, "CALL sp_repair_data(0)")}


def test_repair_finds_the_planted_problems_fixes_them_and_keeps_copies(db):
    assert findings(db) == {}, "generated data starts consistent"

    on_hand = stock(db, 30)
    q(db, "UPDATE ospos_item_quantities SET quantity = quantity + 7 WHERE item_id = 30 AND location_id = 1")
    lost = stock(db, 31, 2)
    q(db, "DELETE FROM ospos_item_quantities WHERE item_id = 31 AND location_id = 2")
    sale, item, line = q(db, "SELECT sale_id, item_id, line FROM ospos_sales_items_taxes ORDER BY sale_id, line LIMIT 1")[0]
    # The till's key checks sale_id and item_id separately, so a tax row for a line that never existed is accepted.
    q(db, "INSERT INTO ospos_sales_items_taxes (sale_id, item_id, line, name, percent, item_tax_amount) VALUES (%s, %s, 99, 'VAT', 12, 1.23)",
      (sale, item))
    q(db, "SET SESSION foreign_key_checks = 0")
    q(db, "INSERT INTO ospos_sales_payments (payment_id, sale_id, payment_type, payment_amount) VALUES (9000001, 8000001, 'Cash', 12.34)")
    q(db, "SET SESSION foreign_key_checks = 1")
    header = one(db, "SELECT sale_tax_amount FROM ospos_sales_taxes WHERE sale_id = %s", (sale,))
    q(db, "UPDATE ospos_sales_taxes SET sale_tax_amount = sale_tax_amount + 0.01 WHERE sale_id = %s", (sale,))

    planted = {"missing_stock_row": 1, "orphan_line_tax": 1, "orphan_payment": 1, "stock_drift": 1, "tax_header_mismatch": 1}
    assert findings(db) == planted
    assert stock(db, 30) == on_hand + 7, "a check changes nothing"

    result = {name: (found, repaired) for _, name, found, repaired in q(db, "CALL sp_repair_data(1)")}
    assert result == {name: (1, 1) for name in planted}
    assert findings(db) == {}
    assert stock(db, 30) == on_hand
    assert stock(db, 31, 2) == lost
    assert one(db, "SELECT sale_tax_amount FROM ospos_sales_taxes WHERE sale_id = %s", (sale,)) == header
    assert one(db, "SELECT COUNT(*) FROM ospos_sales_items_taxes WHERE line = 99") == 0
    assert one(db, "SELECT COUNT(*) FROM ospos_sales_items_taxes WHERE sale_id = %s AND line = %s", (sale, line)) == 1
    copies = {name: json.loads(row) for name, row in q(db, "SELECT check_name, row_copy FROM ops_repair_finding WHERE row_copy IS NOT NULL AND repaired = 1")}
    assert copies["orphan_payment"]["sale_id"] == 8000001 and copies["orphan_payment"]["payment_amount"] == 12.34
    assert copies["orphan_line_tax"]["line"] == 99


def test_repair_reports_but_does_not_rewrite_a_tax_split_over_two_header_rows(db):
    sale = one(db, "SELECT MAX(sale_id) FROM ospos_sales_taxes")
    q(db, """INSERT INTO ospos_sales_taxes (sale_id, jurisdiction_id, tax_category_id, tax_type, tax_group, sale_tax_basis, sale_tax_amount,
        name, tax_rate) VALUES (%s, 1, 1, 1, 'VAT', 0, 5, 'VAT', 12)""", (sale,))
    try:
        result = [(name, found, repaired) for _, name, found, repaired in q(db, "CALL sp_repair_data(1)")]
        assert result == [("tax_header_mismatch", 1, 0)]
    finally:
        q(db, "DELETE FROM ospos_sales_taxes WHERE sale_id = %s AND sale_tax_basis = 0", (sale,))


# ----- the slow report, the event and the export ---------------------------------------------------------

def test_every_tuning_step_returns_what_the_tills_own_report_returns(db):
    # One of each thing that could make a rewrite drift: a fixed discount on several units, a return, a cash
    # rounding payment and two tax rows on one line.
    sale = new_sale(db, when="2026-06-10 12:00:00")
    add_line(db, sale, 40, 3, line=1, price="9.99")
    add_line(db, sale, 41, -1, line=2)
    q(db, "UPDATE ospos_sales_items SET discount = 0.75, discount_type = 1 WHERE sale_id = %s AND line = 1", (sale,))
    q(db, """INSERT INTO ospos_sales_items_taxes (sale_id, item_id, line, name, percent, item_tax_amount)
        VALUES (%s, 40, 1, 'VAT', 12, 3.3264), (%s, 40, 1, 'City', 1, 0.2772)""", (sale, sale))
    q(db, """INSERT INTO ospos_sales_payments (sale_id, payment_type, payment_amount, cash_adjustment)
        VALUES (%s, 'Cash', 19.00, 0), (%s, 'Rounding', -0.02, 1)""", (sale, sale))
    try:
        results = {name: bench.run(db, statements) for name, statements in bench.variants().items()}
        rows = list(results.values())
        assert all(r == rows[0] for r in rows[1:]), "a faster query must give the same answer"
        assert q(db, "CALL sp_item_summary_report('2026-06-01', '2026-06-30')") == rows[0]
        june = "s.sale_status = 0 AND s.sale_time >= '2026-06-01' AND s.sale_time < '2026-07-01'"
        sold = one(db, f"SELECT SUM(li.quantity_purchased) FROM ospos_sales s JOIN ospos_sales_items li ON li.sale_id = s.sale_id WHERE {june}")
        assert sum(r[4] for r in rows[0]) == sold
        items = one(db, f"SELECT COUNT(DISTINCT li.item_id) FROM ospos_sales s JOIN ospos_sales_items li ON li.sale_id = s.sale_id WHERE {june}")
        assert len(rows[0]) == items > 200
    finally:
        q(db, "UPDATE ospos_sales SET sale_status = 2 WHERE sale_id = %s", (sale,))
        q(db, "DELETE FROM ospos_sales_items_taxes WHERE sale_id = %s", (sale,))
        q(db, "DELETE FROM ospos_sales_payments WHERE sale_id = %s", (sale,))

def test_nightly_event_is_enabled_and_closes_yesterday_when_it_fires(db):
    status, every, unit = q(db, """SELECT status, interval_value, interval_field FROM information_schema.events
        WHERE event_schema = DATABASE() AND event_name = 'ev_daily_close'""")[0]
    assert (status, str(every), unit) == ("ENABLED", "1", "DAY")
    assert one(db, "SELECT @@GLOBAL.event_scheduler") == "ON"
    yesterday = one(db, "SELECT CURRENT_DATE - INTERVAL 1 DAY")
    q(db, "DELETE FROM ops_daily_close WHERE close_day = %s", (yesterday,))
    q(db, "ALTER EVENT ev_daily_close ON SCHEDULE EVERY 1 SECOND")
    try:
        deadline = time.monotonic() + 20
        count = 0
        while not count and time.monotonic() < deadline:
            time.sleep(0.2)
            count = one(db, "SELECT COUNT(*) FROM ops_daily_close WHERE close_day = %s", (yesterday,))
        assert count == 1, "the scheduler did not run the event"
    finally:
        q(db, "ALTER EVENT ev_daily_close ON SCHEDULE EVERY 1 DAY STARTS (CURRENT_DATE + INTERVAL 1 DAY + INTERVAL 10 MINUTE)")


def test_export_writes_the_close_payments_and_reorder_csv(db, tmp_path):
    day = date(2025, 5, 21)
    q(db, "UPDATE ospos_items SET name = '=HYPERLINK(1)' WHERE item_id = 1")
    q(db, "UPDATE ospos_item_quantities SET quantity = 0 WHERE item_id = 1 AND location_id = 1")
    close_file, payments_file, reorder_file = export_report.export(db, day, tmp_path)
    (sales, lines, revenue, cost), payments = expected_close(db, day.isoformat())
    head = list(csv.DictReader(close_file.open(encoding="utf8")))
    assert head == [{"close_day": "2025-05-21", "sales_count": str(sales), "line_count": str(lines), "net_revenue": str(revenue),
                     "cost": str(cost), "margin": str(revenue - cost), "tax": head[0]["tax"]}]
    assert {r["payment_type"]: D(r["amount"]) for r in csv.DictReader(payments_file.open(encoding="utf8"))} == payments
    names = {r["item_id"]: r["name"] for r in csv.DictReader(reorder_file.open(encoding="utf8"))}
    assert names["1"] == "'=HYPERLINK(1)", "a formula in a name is written as text"
    assert date.fromisoformat(head[0]["close_day"]) + timedelta(days=1) == date(2025, 5, 22)
