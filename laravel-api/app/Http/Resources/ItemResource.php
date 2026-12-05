<?php

namespace App\Http\Resources;

use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\JsonResource;

class ItemResource extends JsonResource
{
    public function toArray(Request $request): array
    {
        return [
            'item_id' => $this->item_id,
            'name' => $this->name,
            'category' => $this->category,
            'item_number' => $this->item_number,
            'unit_price' => $this->unit_price,
            // What the shop paid is a manager's number: a cashier token never receives the field.
            'cost_price' => $this->when($request->user()->tokenCan('reports:read'), $this->cost_price),
        ];
    }
}
