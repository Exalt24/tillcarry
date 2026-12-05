<?php

namespace App\Http\Controllers;

use App\Http\Resources\SaleResource;
use App\Models\OsposSale;
use App\Services\SalesMath;
use Illuminate\Database\Eloquent\Builder;
use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\AnonymousResourceCollection;

class SaleController extends Controller
{
    public function index(Request $request): AnonymousResourceCollection
    {
        $data = $request->validate([
            'per_page' => ['sometimes', 'integer', 'min:1', 'max:100'],
        ]);

        $sales = $this->withTotals(OsposSale::query())
            ->where('sale_status', OsposSale::COMPLETED)
            ->orderByDesc('sale_time')->orderByDesc('sale_id')
            ->paginate($data['per_page'] ?? 25);

        return SaleResource::collection($sales);
    }

    public function show(int $sale): SaleResource
    {
        $model = $this->withTotals(OsposSale::query())
            ->with([
                // The lines, their item names and the payments: three more queries whatever the line count.
                'lines' => fn ($q) => $q->select('ospos.ospos_sales_items.*')
                    ->selectRaw(SalesMath::lineTotalSql().' AS line_total'),
                'lines.item:item_id,name',
                'payments',
            ])
            ->findOrFail($sale);

        return new SaleResource($model);
    }

    private function withTotals(Builder $query): Builder
    {
        return $query
            ->select(SalesMath::SALES.'.*')
            ->selectRaw(SalesMath::saleTotalSubquery().' AS total')
            ->selectRaw(SalesMath::salePaidSubquery().' AS paid');
    }
}
