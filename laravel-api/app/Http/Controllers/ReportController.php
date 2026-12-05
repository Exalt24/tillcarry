<?php

namespace App\Http\Controllers;

use App\Services\SalesMath;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

class ReportController extends Controller
{
    public function dailySales(Request $request): JsonResponse
    {
        $data = $request->validate([
            'from' => ['required', 'date_format:Y-m-d'],
            'to' => ['required', 'date_format:Y-m-d', 'after_or_equal:from'],
        ]);

        return response()->json([
            'from' => $data['from'],
            'to' => $data['to'],
            'days' => SalesMath::dailySales($data['from'], $data['to'])->map(fn ($r) => [
                'day' => $r->day,
                'sales' => (int) $r->sales,
                'revenue' => number_format((float) $r->revenue, 2, '.', ''),
                'paid' => number_format((float) $r->paid, 2, '.', ''),
            ])->values(),
        ]);
    }
}
