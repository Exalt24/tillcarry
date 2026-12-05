<?php

namespace App\Http\Controllers;

use App\Http\Resources\ItemResource;
use App\Models\OsposItem;
use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\AnonymousResourceCollection;

class ItemController extends Controller
{
    public function index(Request $request): AnonymousResourceCollection
    {
        $data = $request->validate([
            'category' => ['sometimes', 'string', 'max:255'],
            'q' => ['sometimes', 'string', 'max:100'],
            'per_page' => ['sometimes', 'integer', 'min:1', 'max:100'],
        ]);

        $items = OsposItem::query()
            ->where('deleted', 0)
            ->when($data['category'] ?? null, fn ($q, $v) => $q->where('category', $v))
            ->when($data['q'] ?? null, function ($q, $v) {
                // A bound parameter, and the caller's own % and _ are escaped so they match literally.
                $like = '%'.addcslashes(mb_strtolower($v), '%_'.chr(92)).'%';
                $q->whereRaw('LOWER(name) LIKE ?', [$like]);
            })
            ->orderBy('item_id')
            ->paginate($data['per_page'] ?? 25);

        return ItemResource::collection($items);
    }
}
