<?php

namespace Tests\Feature;

use App\Models\User;
use Tests\TestCase;

class RegisterTest extends TestCase
{
    private function register(array $overrides = [])
    {
        return $this->postJson('/api/users', array_merge([
            'name' => 'New Cashier',
            'email' => 'new@t.test',
            'password' => 'long-enough-pass',
            'device' => 'phpunit',
        ], $overrides));
    }

    public function test_sign_up_creates_a_cashier_and_returns_a_working_token(): void
    {
        $res = $this->register()->assertCreated();

        $user = User::where('email', 'new@t.test')->firstOrFail();
        $this->assertSame(User::CASHIER, $user->role);
        $this->assertSame(['items:read', 'sales:read'], $res->json('abilities'));

        // The issued token authenticates: revoking it with DELETE /api/tokens succeeds, then it is refused.
        $this->withToken($res->json('token'))->deleteJson('/api/tokens')->assertNoContent();

        $this->app['auth']->forgetGuards();
        $this->withToken($res->json('token'))->deleteJson('/api/tokens')->assertUnauthorized();
    }

    public function test_a_role_sent_by_the_client_is_ignored(): void
    {
        $this->register(['role' => User::MANAGER])->assertCreated();

        $this->assertSame(User::CASHIER, User::where('email', 'new@t.test')->firstOrFail()->role);
    }

    public function test_a_short_password_and_a_taken_email_are_refused(): void
    {
        $this->register(['password' => 'short'])->assertUnprocessable()->assertJsonValidationErrors('password');

        $this->userWithRole(User::CASHIER)->forceFill(['email' => 'new@t.test'])->save();
        $this->register()->assertUnprocessable()->assertJsonValidationErrors('email');
    }

    public function test_password_is_stored_hashed(): void
    {
        $this->register()->assertCreated();

        $stored = User::where('email', 'new@t.test')->firstOrFail()->getRawOriginal('password');
        $this->assertNotSame('long-enough-pass', $stored);
    }

    public function test_sign_up_is_rate_limited(): void
    {
        for ($i = 0; $i < 5; $i++) {
            $this->register(['email' => "u{$i}@t.test"])->assertCreated();
        }

        $this->register(['email' => 'u6@t.test'])->assertStatus(429);
    }
}
