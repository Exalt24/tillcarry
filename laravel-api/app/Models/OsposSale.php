<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\HasMany;

class OsposSale extends Model
{
    public const COMPLETED = 0;

    protected $table = 'ospos.ospos_sales';

    protected $primaryKey = 'sale_id';

    public $timestamps = false;

    protected function casts(): array
    {
        return ['sale_time' => 'datetime'];
    }

    public function lines(): HasMany
    {
        return $this->hasMany(OsposSaleItem::class, 'sale_id', 'sale_id')->orderBy('line');
    }

    public function payments(): HasMany
    {
        return $this->hasMany(OsposPayment::class, 'sale_id', 'sale_id')->orderBy('payment_id');
    }
}
