<?php

namespace App\Http\Controllers;

use App\Jobs\ExportDailySales;
use App\Models\Export;
use Carbon\Carbon;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Gate;

class ExportController extends Controller
{
    public function store(Request $request): JsonResponse
    {
        $data = $request->validate([
            'from' => ['required', 'date_format:Y-m-d'],
            'to' => ['required', 'date_format:Y-m-d', 'after_or_equal:from'],
        ]);

        if (Carbon::parse($data['from'])->diffInDays(Carbon::parse($data['to'])) > 366) {
            return response()->json(['message' => 'The range is limited to one year.'], 422);
        }

        $export = Export::create([
            'user_id' => $request->user()->id,
            'from_date' => $data['from'],
            'to_date' => $data['to'],
            'status' => Export::QUEUED,
        ]);

        ExportDailySales::dispatch($export->id);

        return response()->json($this->shape($export), 202);
    }

    public function show(Request $request, Export $export): JsonResponse
    {
        Gate::authorize('view', $export);

        return response()->json($this->shape($export));
    }

    private function shape(Export $e): array
    {
        return [
            'id' => $e->id, 'status' => $e->status, 'from' => $e->from_date->toDateString(),
            'to' => $e->to_date->toDateString(), 'rows' => $e->rows, 'error' => $e->error,
        ];
    }
}
