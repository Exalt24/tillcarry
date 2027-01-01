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
     * second way of getting the same number. The discount is worked out first and rounded to the cent, a
     * fixed one once for each unit, as the till does. Half a cent rounds away from zero, as PostgreSQL's
     * ROUND does.
     */
    protected function lineCents(object $l): int
    {
        $gross = bcmul((string) $l->quantity_purchased, (string) $l->item_unit_price, 8);
        $offPerUnit = ((int) $l->discount_type === 0)
            ? bcdiv(bcmul((string) $l->item_unit_price, (string) $l->discount, 8), '100', 8)
            : (string) $l->discount;
        $off = $this->toCent(bcmul((string) $l->quantity_purchased, $offPerUnit, 16));

        return (int) bcmul($this->toCent(bcsub($gross, $off, 16)), '100', 0);
    }

    private function toCent(string $amount): string
    {
        $half = bccomp($amount, '0', 16) < 0 ? '-0.005' : '0.005';

        return bcadd(bcadd($amount, $half, 16), '0', 2);
    }
}
