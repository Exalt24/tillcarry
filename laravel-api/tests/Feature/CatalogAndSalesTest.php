<?php

namespace Tests\Feature;

use App\Models\OsposSale;
use App\Models\User;
use Illuminate\Support\Facades\DB;
use Tests\TestCase;

class CatalogAndSalesTest extends TestCase
{
    private function countQueries(callable $call): int
    {
        DB::flushQueryLog();
        DB::enableQueryLog();
        $call();
        $n = count(DB::getQueryLog());
        DB::disableQueryLog();

        return $n;
    }

    public function test_item_search_filters_and_treats_a_percent_sign_literally(): void
    {
        $this->actingAsRole(User::CASHIER);
        $name = DB::table('ospos.ospos_items')->where('deleted', 0)->value('name');
        $needle = mb_strtolower(mb_substr($name, 0, 4));

        $rows = $this->getJson('/api/items?per_page=100&q='.urlencode($needle))->assertOk()->json('data');
        $this->assertNotEmpty($rows);
        foreach ($rows as $r) {
            $this->assertStringContainsString($needle, mb_strtolower($r['name']));
        }

        // A bare % would match everything if it were passed through to LIKE unescaped.
        $this->getJson('/api/items?q='.urlencode('%'))->assertOk()->assertJsonCount(0, 'data');
    }

    public function test_item_list_hides_deleted_items_and_validates_the_page_size(): void
    {
        $this->actingAsRole(User::CASHIER);
        $live = DB::table('ospos.ospos_items')->where('deleted', 0)->count();

        $this->assertSame($live, $this->getJson('/api/items?per_page=1')->assertOk()->json('meta.total'));
        $this->getJson('/api/items?per_page=500')->assertStatus(422);
    }

    public function test_a_sale_total_matches_the_total_worked_out_a_second_way(): void
    {
        $this->actingAsRole(User::CASHIER);
        $id = DB::table('ospos.ospos_sales_items')->select('sale_id')->groupBy('sale_id')
            ->orderByRaw('COUNT(*) DESC')->value('sale_id');

        $lines = DB::table('ospos.ospos_sales_items')->where('sale_id', $id)->get();
        $expected = intdiv(array_sum($lines->map(fn ($l) => $this->lineCents($l))->all()), 1);

        $body = $this->getJson("/api/sales/$id")->assertOk()->json('data');

        $this->assertCount($lines->count(), $body['lines']);
        $this->assertSame(number_format($expected / 100, 2, '.', ''), number_format((float) $body['total'], 2, '.', ''));
        $this->assertSame($expected, (int) round(array_sum(array_map(fn ($l) => (float) $l['line_total'], $body['lines'])) * 100));
    }

    public function test_the_sale_list_runs_the_same_number_of_queries_for_5_rows_or_100(): void
    {
        $this->actingAsRole(User::CASHIER);

        $small = $this->countQueries(fn () => $this->getJson('/api/sales?per_page=5')->assertOk());
        $large = $this->countQueries(fn () => $this->getJson('/api/sales?per_page=100')->assertOk());

        $this->assertSame($small, $large, 'the sale list must not issue a query per row');
        $this->assertLessThanOrEqual(6, $large);
    }

    public function test_one_sale_with_many_lines_costs_a_fixed_number_of_queries(): void
    {
        $this->actingAsRole(User::CASHIER);
        $id = DB::table('ospos.ospos_sales_items')->select('sale_id')->groupBy('sale_id')
            ->orderByRaw('COUNT(*) DESC')->value('sale_id');
        $this->assertGreaterThan(1, DB::table('ospos.ospos_sales_items')->where('sale_id', $id)->count());

        $n = $this->countQueries(fn () => $this->getJson("/api/sales/$id")->assertOk());

        // token lookup, the sale with its two sums, the lines, the item names, the payments
        $this->assertLessThanOrEqual(7, $n);
    }

    public function test_an_unknown_or_non_numeric_sale_is_404(): void
    {
        $this->actingAsRole(User::CASHIER);
        $max = (int) DB::table('ospos.ospos_sales')->max('sale_id');

        $this->getJson('/api/sales/'.($max + 1000))->assertNotFound();
        $this->getJson('/api/sales/abc')->assertNotFound();
        $this->assertSame(0, OsposSale::query()->where('sale_id', $max + 1000)->count());
    }
}
