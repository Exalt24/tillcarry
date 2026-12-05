<?php

namespace Tests\Feature;

use App\Models\User;
use Tests\TestCase;

class AuthorizationTest extends TestCase
{
    public function test_a_cashier_is_refused_the_manager_routes(): void
    {
        $this->actingAsRole(User::CASHIER);

        $this->getJson('/api/reports/daily-sales?from=2025-01-01&to=2025-01-31')->assertForbidden();
        $this->postJson('/api/exports', ['from' => '2025-01-01', 'to' => '2025-01-31'])->assertForbidden();
    }

    public function test_a_manager_is_let_through_the_same_routes(): void
    {
        $this->actingAsRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale();

        $this->getJson("/api/reports/daily-sales?from=$from&to=$to")->assertOk();
    }

    public function test_the_cost_price_reaches_a_manager_and_never_a_cashier(): void
    {
        $this->actingAsRole(User::CASHIER);
        $this->assertArrayNotHasKey('cost_price', $this->getJson('/api/items?per_page=3')->assertOk()->json('data.0'));

        $this->actingAsRole(User::MANAGER);
        $this->assertArrayHasKey('cost_price', $this->getJson('/api/items?per_page=3')->assertOk()->json('data.0'));
    }

    public function test_one_manager_cannot_read_another_managers_export(): void
    {
        $mine = $this->actingAsRole(User::MANAGER);
        [$from, $to] = $this->windowEndingAtLastSale();
        $id = $this->postJson('/api/exports', ['from' => $from, 'to' => $to])->assertStatus(202)->json('id');

        $this->getJson("/api/exports/$id")->assertOk();

        $this->app['auth']->forgetGuards();
        $this->actingAsRole(User::MANAGER);
        $this->getJson("/api/exports/$id")->assertForbidden();

        $this->assertNotNull($mine->id);
    }
}
