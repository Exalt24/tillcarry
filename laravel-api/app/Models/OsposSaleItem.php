<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;

/** The key is (sale_id, item_id, line); nothing here saves, so no single primary key is declared. */
class OsposSaleItem extends Model
{
    protected $table = 'ospos.ospos_sales_items';

    protected $primaryKey = null;

    public $incrementing = false;

    public $timestamps = false;

    public function item(): BelongsTo
    {
        return $this->belongsTo(OsposItem::class, 'item_id', 'item_id');
    }
}
