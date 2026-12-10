<?php

namespace App\Http\Controllers;

use App\Models\User;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Validation\Rules\Password;

class RegisterController extends Controller
{
    public function store(Request $request): JsonResponse
    {
        $data = $request->validate([
            'name' => ['required', 'string', 'max:255'],
            'email' => ['required', 'email', 'max:255', 'unique:users,email'],
            'password' => ['required', 'string', Password::min(10)],
            'device' => ['required', 'string', 'max:64'],
        ]);

        // Self-service sign-up always creates a cashier. The role is never read from the request.
        $user = User::create([
            'name' => $data['name'],
            'email' => $data['email'],
            'password' => $data['password'],
            'role' => User::CASHIER,
        ]);

        $token = $user->createToken($data['device'], $user->tokenAbilities(), now()->addDays(7));

        return response()->json([
            'token' => $token->plainTextToken,
            'abilities' => $user->tokenAbilities(),
            'expires_at' => $token->accessToken->expires_at,
        ], 201);
    }
}
