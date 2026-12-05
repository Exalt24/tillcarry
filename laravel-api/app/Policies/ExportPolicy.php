<?php

namespace App\Policies;

use App\Models\Export;
use App\Models\User;

class ExportPolicy
{
    /** A manager sees only the exports they asked for, not another manager's. */
    public function view(User $user, Export $export): bool
    {
        return $export->user_id === $user->id;
    }
}
