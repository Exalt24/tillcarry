<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Model;

class OsposPayment extends Model
{
    protected $table = 'ospos.ospos_sales_payments';

    protected $primaryKey = 'payment_id';

    public $timestamps = false;
}
