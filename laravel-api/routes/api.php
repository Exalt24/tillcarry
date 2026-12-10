<?php

use App\Http\Controllers\ExportController;
use App\Http\Controllers\ItemController;
use App\Http\Controllers\RegisterController;
use App\Http\Controllers\ReportController;
use App\Http\Controllers\SaleController;
use App\Http\Controllers\TokenController;
use Illuminate\Support\Facades\Route;

// Five attempts a minute per client address: enough for a person, too slow to guess passwords.
Route::post('/tokens', [TokenController::class, 'store'])->middleware('throttle:5,1');

// Self-service sign-up: same throttle as login, always a cashier, token issued on the spot.
Route::post('/users', [RegisterController::class, 'store'])->middleware('throttle:5,1');

Route::middleware('auth:sanctum')->group(function () {
    Route::delete('/tokens', [TokenController::class, 'destroy']);

    Route::get('/items', [ItemController::class, 'index'])->middleware('abilities:items:read');
    Route::get('/sales', [SaleController::class, 'index'])->middleware('abilities:sales:read');
    Route::get('/sales/{sale}', [SaleController::class, 'show'])->middleware('abilities:sales:read')->whereNumber('sale');

    Route::get('/reports/daily-sales', [ReportController::class, 'dailySales'])->middleware('abilities:reports:read');

    Route::post('/exports', [ExportController::class, 'store'])->middleware('abilities:exports:create');
    Route::get('/exports/{export}', [ExportController::class, 'show'])->middleware('abilities:exports:create');
});
