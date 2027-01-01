namespace Tillcarry.Api.Data;

/// <summary>
/// The money SQL. Totals are summed by PostgreSQL on exact numerics and read back as decimals.
/// Mirrors laravel-api's SalesMath so both APIs give the same cents over the same tables.
/// </summary>
public static class SalesSql
{
    public const string Sales = "ospos.ospos_sales";
    public const string Lines = "ospos.ospos_sales_items";
    public const string Payments = "ospos.ospos_sales_payments";

    /// <summary>
    /// One line's total. discount_type 0 is a percent off the line, 1 a fixed amount off each unit;
    /// the discount is rounded to the cent before it comes off (the same rule as Money.LineTotal).
    /// </summary>
    public static string LineTotal(string t) =>
        $"ROUND({t}.quantity_purchased * {t}.item_unit_price"
        + $" - ROUND({t}.quantity_purchased"
        + $" * CASE WHEN {t}.discount_type = 0 THEN {t}.item_unit_price * {t}.discount / 100 ELSE {t}.discount END, 2), 2)";

    public static string SaleTotal(string s) =>
        $"(SELECT COALESCE(SUM({LineTotal("li")}), 0) FROM {Lines} li WHERE li.sale_id = {s}.sale_id)";

    /// <summary>Payments minus cash refunds, so it includes tax.</summary>
    public static string SalePaid(string s) =>
        // COPY-OK: SQL text, never shown on a screen
        $"(SELECT COALESCE(SUM(p.payment_amount - p.cash_refund), 0) FROM {Payments} p WHERE p.sale_id = {s}.sale_id)";

    /// <summary>Completed sales, newest first, with total and paid. {0} status, {1} limit, {2} offset.</summary>
    public static readonly string SaleList =
        "SELECT s.sale_id, s.sale_time, s.customer_id, s.employee_id, s.invoice_number::text AS invoice_number,"
        + $" {SaleTotal("s")} AS total, {SalePaid("s")} AS paid"
        + $" FROM {Sales} s WHERE s.sale_status = {{0}}"
        + " ORDER BY s.sale_time DESC, s.sale_id DESC LIMIT {1} OFFSET {2}";

    /// <summary>One query grouped by day over completed sales in [from, to]. {0} status, {1} from, {2} to.</summary>
    public static readonly string DailySales =
        "SELECT CAST(s.sale_time AS date) AS day, COUNT(*) AS sales,"
        + $" SUM({SaleTotal("s")}) AS revenue, SUM({SalePaid("s")}) AS paid"
        + $" FROM {Sales} s"
        // COPY-OK: SQL text, never shown on a screen
        + " WHERE s.sale_status = {0} AND s.sale_time >= {1} AND s.sale_time < CAST({2} AS date) + 1"
        + " GROUP BY CAST(s.sale_time AS date) ORDER BY day";
}
