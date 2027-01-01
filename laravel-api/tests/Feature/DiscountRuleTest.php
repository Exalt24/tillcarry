<?php

namespace Tests\Feature;

use App\Jobs\ExportDailySales;
use App\Models\Export;
use App\Models\OsposSale;
use App\Models\User;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Storage;
use Tests\TestCase;

/**
 * The seeded till data holds no fixed discounts, so each test adds one sale that does (rolled back
 * with the test). The expected figures are the till's own, worked by hand from OSPOS 3.3.9's
 * Sale_lib::get_item_discount: a fixed discount comes off each unit, and the discount is rounded to
 * the cent before it comes off.
 */
class DiscountRuleTest extends TestCase
{
    private const SALE = 900000001;

    /** Later than any seeded sale, so it is first in the list and alone on its day. */
    private const DAY = '2099-01-01';

    /** quantity, unit price, discount, discount type (0 percent, 1 fixed), the till's line total */
    private const LINES = [
        ['3.000', '83.18', '10.00', 1, '219.54'], // 10.00 off each of three
        ['0.500', '10.01', '0.25', 1, '4.88'],    // 0.125 off, taken as 0.13
        ['1.000', '83.15', '10.00', 0, '74.83'],  // 8.315 off, taken as 8.32
        ['-2.000', '5.00', '1.00', 1, '-8.00'],   // a return gives back 4.00 a unit, what was paid
    ];

    private const TOTAL = '291.25';

    protected function setUp(): void
    {
        parent::setUp();

        DB::table('ospos.ospos_sales')->insert([
            'sale_id' => self::SALE,
            'sale_time' => self::DAY.' 12:00:00',
            'employee_id' => DB::table('ospos.ospos_employees')->min('person_id'),
            'sale_status' => OsposSale::COMPLETED,
        ]);
        $item = DB::table('ospos.ospos_items')->min('item_id');
        $location = DB::table('ospos.ospos_stock_locations')->min('location_id');
        foreach (self::LINES as $i => [$quantity, $price, $discount, $type]) {
            DB::table('ospos.ospos_sales_items')->insert([
                'sale_id' => self::SALE, 'item_id' => $item, 'line' => $i + 1,
                'quantity_purchased' => $quantity, 'item_cost_price' => '1.00', 'item_unit_price' => $price,
                'discount' => $discount, 'discount_type' => $type, 'item_location' => $location,
            ]);
        }
    }

    public function test_the_sale_detail_takes_a_fixed_discount_off_each_unit(): void
    {
        $this->actingAsRole(User::CASHIER);

        $body = $this->getJson('/api/sales/'.self::SALE)->assertOk()->json('data');

        $this->assertSame(array_column(self::LINES, 4), array_column($body['lines'], 'line_total'));
        $this->assertSame(self::TOTAL, $body['total']);
    }

    public function test_the_sale_list_takes_a_fixed_discount_off_each_unit(): void
    {
        $this->actingAsRole(User::CASHIER);

        $newest = $this->getJson('/api/sales?per_page=1')->assertOk()->json('data.0');

        $this->assertSame(self::SALE, $newest['sale_id']);
        $this->assertSame(self::TOTAL, $newest['total']);
    }

    public function test_the_daily_report_and_its_export_take_a_fixed_discount_off_each_unit(): void
    {
        Storage::fake('local');
        $manager = $this->actingAsRole(User::MANAGER);

        $this->getJson('/api/reports/daily-sales?from='.self::DAY.'&to='.self::DAY)
            ->assertOk()->assertJsonPath('days.0.revenue', self::TOTAL);

        $export = Export::create(['user_id' => $manager->id, 'from_date' => self::DAY, 'to_date' => self::DAY]);
        (new ExportDailySales($export->id))->handle();

        $this->assertStringContainsString(self::DAY.',1,'.self::TOTAL.',', Storage::disk('local')->get($export->refresh()->path));
    }

    public function test_the_second_way_of_totalling_a_line_agrees_with_the_till(): void
    {
        foreach (DB::table('ospos.ospos_sales_items')->where('sale_id', self::SALE)->orderBy('line')->get() as $i => $line) {
            $this->assertSame((int) round((float) self::LINES[$i][4] * 100), $this->lineCents($line));
        }
    }
}
