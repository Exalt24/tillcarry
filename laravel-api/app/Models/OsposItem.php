<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Model;

/**
 * A row of the migrated till system's item table. The table name is schema qualified on purpose:
 * "ospos.ospos_items" is the PostgreSQL schema tillcarry builds and also the MySQL database the
 * legacy system runs in, so the same model reads either side.
 */
class OsposItem extends Model
{
    protected $table = 'ospos.ospos_items';

    protected $primaryKey = 'item_id';

    public $timestamps = false;
}
