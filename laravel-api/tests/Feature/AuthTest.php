<?php

namespace Tests\Feature;

use App\Models\User;
use Tests\TestCase;

class AuthTest extends TestCase
{
    private function login(string $email, string $password)
    {
        return $this->postJson('/api/tokens', ['email' => $email, 'password' => $password, 'device' => 'phpunit']);
    }

    public function test_a_manager_and_a_cashier_get_different_abilities(): void
    {
        $this->userWithRole(User::MANAGER)->forceFill(['email' => 'm@t.test', 'password' => 'secret-pass'])->save();
        $this->userWithRole(User::CASHIER)->forceFill(['email' => 'c@t.test', 'password' => 'secret-pass'])->save();

        $m = $this->login('m@t.test', 'secret-pass')->assertCreated();
        $c = $this->login('c@t.test', 'secret-pass')->assertCreated();

        $this->assertContains('reports:read', $m->json('abilities'));
        $this->assertNotContains('reports:read', $c->json('abilities'));
        $this->assertNotContains('exports:create', $c->json('abilities'));
    }

    public function test_a_wrong_password_and_an_unknown_email_look_the_same(): void
    {
        $this->userWithRole(User::MANAGER)->forceFill(['email' => 'm@t.test', 'password' => 'secret-pass'])->save();

        $wrong = $this->login('m@t.test', 'nope')->assertStatus(422);
        $unknown = $this->login('nobody@t.test', 'nope')->assertStatus(422);

        $this->assertSame($wrong->json('errors'), $unknown->json('errors'));
    }

    public function test_no_token_means_401_on_every_data_route(): void
    {
        foreach (['/api/items', '/api/sales', '/api/sales/1', '/api/reports/daily-sales?from=2025-01-01&to=2025-01-02'] as $url) {
            $this->getJson($url)->assertUnauthorized();
        }
        $this->postJson('/api/exports', [])->assertUnauthorized();
    }

    public function test_a_token_stops_working_once_it_is_revoked(): void
    {
        $this->userWithRole(User::MANAGER)->forceFill(['email' => 'm@t.test', 'password' => 'secret-pass'])->save();
        $token = $this->login('m@t.test', 'secret-pass')->json('token');

        $this->withToken($token)->getJson('/api/items')->assertOk();
        $this->withToken($token)->deleteJson('/api/tokens')->assertNoContent();

        $this->app['auth']->forgetGuards();
        $this->withToken($token)->getJson('/api/items')->assertUnauthorized();
    }

    public function test_the_login_route_is_rate_limited(): void
    {
        for ($i = 0; $i < 5; $i++) {
            $this->login('nobody@t.test', 'nope')->assertStatus(422);
        }
        $this->login('nobody@t.test', 'nope')->assertStatus(429);
    }
}
