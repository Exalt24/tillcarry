<?php

namespace App\Http\Resources;

use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\JsonResource;

class SaleResource extends JsonResource
{
    public function toArray(Request $request): array
    {
        return [
            'sale_id' => $this->sale_id,
            'sale_time' => $this->sale_time?->toIso8601String(),
            'customer_id' => $this->customer_id,
            'employee_id' => $this->employee_id,
            'invoice_number' => $this->invoice_number,
            'total' => $this->total,
            'paid' => $this->paid,
            'lines' => $this->whenLoaded('lines', fn () => $this->lines->map(fn ($l) => [
                'line' => $l->line,
                'item_id' => $l->item_id,
                'name' => $l->item?->name,
                'quantity' => $l->quantity_purchased,
                'unit_price' => $l->item_unit_price,
                'discount' => $l->discount,
                'discount_type' => $l->discount_type === 0 ? 'percent' : 'fixed',
                'line_total' => $l->line_total,
            ])),
            'payments' => $this->whenLoaded('payments', fn () => $this->payments->map(fn ($p) => [
                'type' => $p->payment_type,
                'amount' => $p->payment_amount,
                'cash_refund' => $p->cash_refund,
            ])),
        ];
    }
}
