<?php

namespace Tests;

use App\Models\OsposSale;
use App\Models\User;
use Illuminate\Foundation\Testing\DatabaseTransactions;
use Illuminate\Foundation\Testing\TestCase as BaseTestCase;
use Illuminate\Support\Facades\DB;
use Laravel\Sanctum\Sanctum;

/**
 * Tests run against the real PostgreSQL stack with the migrated till data in it (docker compose
 * up, tillcarry seed, tillcarry migrate). Every test rolls back, so the till data is never touched.
 */
abstract class TestCase extends BaseTestCase
{
    use DatabaseTransactions;

    protected function userWithRole(string $role): User
    {
        return User::factory()->create(['role' => $role]);
    }

    protected function actingAsRole(string $role): User
    {
        $user = $this->userWithRole($role);
        Sanctum::actingAs($user, $user->tokenAbilities());

        return $user;
    }

    /** The newest completed sale, then a window of days ending on it, so the tests do not depend on today's date. */
    protected function windowEndingAtLastSale(int $days = 60): array
    {
        $last = DB::table('ospos.ospos_sales')->where('sale_status', OsposSale::COMPLETED)->max('sale_time');
        $to = substr((string) $last, 0, 10);

        return [date('Y-m-d', strtotime("$to -$days days")), $to];
    }

    /**
     * One line's total worked out in PHP in whole cents with exact decimal arithmetic (bcmath), the
     * second way of getting the same number. Half a cent rounds away from zero, as PostgreSQL's ROUND does.
     */
    protected function lineCents(object $l): int
    {
        $gross = bcmul((string) $l->quantity_purchased, (string) $l->item_unit_price, 8);
        $net = ((int) $l->discount_type === 0)
            ? bcmul($gross, bcsub('1', bcdiv((string) $l->discount, '100', 8), 8), 16)
            : bcsub($gross, (string) $l->discount, 16);
        $half = bccomp($net, '0', 16) < 0 ? '-0.005' : '0.005';

        return (int) bcmul(bcadd(bcadd($net, $half, 16), '0', 2), '100', 0);
    }
}
