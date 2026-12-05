<?php

namespace App\Services;

use App\Models\OsposSale;
use Illuminate\Support\Collection;
use Illuminate\Support\Facades\DB;

/**
 * Money is summed by the database on exact decimals and travels as a string, never a float.
 * discount_type 0 is a percent off the line and 1 a fixed amount off the line (the till's own
 * convention, read from its schema and data).
 */
class SalesMath
{
    public const SALES = 'ospos.ospos_sales';

    public const LINES = 'ospos.ospos_sales_items';

    public const PAYMENTS = 'ospos.ospos_sales_payments';

    /** The expression for one line's total; $t is the table name or alias the line rows come from. */
    public static function lineTotalSql(string $t = self::LINES): string
    {
        return "ROUND(({$t}.quantity_purchased * {$t}.item_unit_price"
            ." * CASE WHEN {$t}.discount_type = 0 THEN (1 - {$t}.discount / 100) ELSE 1 END)"
            ." - CASE WHEN {$t}.discount_type = 1 THEN {$t}.discount ELSE 0 END, 2)";
    }

    /** A correlated sub-select: the total of one sale's lines, for the outer sale row $s. */
    public static function saleTotalSubquery(string $s = self::SALES): string
    {
        return '(SELECT COALESCE(SUM('.self::lineTotalSql('li').'), 0) FROM '.self::LINES." li WHERE li.sale_id = {$s}.sale_id)";
    }

    public static function salePaidSubquery(string $s = self::SALES): string
    {
        return '(SELECT COALESCE(SUM(p.payment_amount - p.cash_refund), 0) FROM '.self::PAYMENTS." p WHERE p.sale_id = {$s}.sale_id)";
    }

    /**
     * One query, grouped by day, over completed sales in [from, to]. The sale_time filter is a
     * plain range on the indexed column so the planner can use ospos_sales_sale_time.
     */
    public static function dailySales(string $from, string $to): Collection
    {
        $sql = 'SELECT CAST(s.sale_time AS date) AS day, COUNT(*) AS sales,'
            .' SUM('.self::saleTotalSubquery('s').') AS revenue,'
            .' SUM('.self::salePaidSubquery('s').') AS paid'
            .' FROM '.self::SALES.' s'
            .' WHERE s.sale_status = ? AND s.sale_time >= ? AND s.sale_time < CAST(? AS date) + 1'
            .' GROUP BY CAST(s.sale_time AS date) ORDER BY day';

        return collect(DB::select($sql, [OsposSale::COMPLETED, $from, $to]));
    }
}
