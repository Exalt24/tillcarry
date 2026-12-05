<?php

namespace App\Models;

use Database\Factories\UserFactory;
use Illuminate\Database\Eloquent\Attributes\Fillable;
use Illuminate\Database\Eloquent\Attributes\Hidden;
use Illuminate\Database\Eloquent\Factories\HasFactory;
use Illuminate\Foundation\Auth\User as Authenticatable;
use Laravel\Sanctum\HasApiTokens;

#[Fillable(['name', 'email', 'password', 'role'])]
#[Hidden(['password', 'remember_token'])]
class User extends Authenticatable
{
    /** @use HasFactory<UserFactory> */
    use HasApiTokens, HasFactory;

    public const MANAGER = 'manager';

    public const CASHIER = 'cashier';

    /** What a token may do is decided once, here, from the role at the moment it is issued. */
    public function tokenAbilities(): array
    {
        return match ($this->role) {
            self::MANAGER => ['items:read', 'sales:read', 'reports:read', 'exports:create'],
            default => ['items:read', 'sales:read'],
        };
    }

    protected function casts(): array
    {
        return [
            'email_verified_at' => 'datetime',
            'password' => 'hashed',
        ];
    }
}
