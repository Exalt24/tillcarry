<?php

namespace Database\Seeders;

use App\Models\User;
use Illuminate\Database\Seeder;

class DatabaseSeeder extends Seeder
{
    /** Lab-only accounts for the local stack. The password is the same word as the lab database one. */
    public function run(): void
    {
        User::updateOrCreate(['email' => 'manager@tillcarry.test'], [
            'name' => 'Lab manager', 'password' => 'lab-only', 'role' => User::MANAGER,
        ]);
        User::updateOrCreate(['email' => 'cashier@tillcarry.test'], [
            'name' => 'Lab cashier', 'password' => 'lab-only', 'role' => User::CASHIER,
        ]);
    }
}
