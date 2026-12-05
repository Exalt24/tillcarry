<?php

namespace Tests\Feature;

use App\Models\OsposItem;
use App\Services\SalesMath;
use Illuminate\Support\Facades\DB;
use Tests\TestCase;

/** The same Eloquent models and the same money SQL read the legacy MySQL database and the migrated PostgreSQL one. */
class LegacyMysqlTest extends TestCase
{
    public function test_the_item_model_gives_the_same_catalogue_on_both_databases(): void
    {
        $pg = OsposItem::query()->where('deleted', 0);
        $inPg = $pg->clone()->pluck('item_id')->all();
        $my = OsposItem::on('legacy')->where('deleted', 0);

        $this->assertGreaterThan(0, count($inPg));
        // The migration quarantines a row whose key parent is missing; every other item must be in both.
        $quarantined = DB::table('ospos._tillcarry_rejects')->where('table_name', 'ospos_items')->count();
        $this->assertSame($my->clone()->count() - $quarantined, count($inPg));

        $mine = $my->clone()->whereIn('item_id', $inPg);
        $this->assertSame(number_format((float) $mine->sum('unit_price'), 2), number_format((float) $pg->sum('unit_price'), 2));
    }

    public function test_one_sale_adds_up_to_the_same_cents_on_both_databases(): void
    {
        $id = DB::table('ospos.ospos_sales_items')->select('sale_id')->groupBy('sale_id')
            ->orderByRaw('COUNT(*) DESC')->value('sale_id');
        $sql = 'SELECT SUM('.SalesMath::lineTotalSql().') AS t FROM '.SalesMath::LINES.' WHERE sale_id = ?';

        $this->assertSame(
            DB::connection('legacy')->table(SalesMath::LINES)->where('sale_id', $id)->count(),
            DB::connection('pgsql')->table(SalesMath::LINES)->where('sale_id', $id)->count(),
            'the sale lost a line to quarantine, pick another sale',
        );

        $pg = DB::connection('pgsql')->selectOne($sql, [$id])->t;
        $my = DB::connection('legacy')->selectOne($sql, [$id])->t;

        $this->assertSame(number_format((float) $my, 2, '.', ''), number_format((float) $pg, 2, '.', ''));
    }
}
