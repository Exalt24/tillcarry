<?php

namespace App\Http\Controllers;

use App\Models\User;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Hash;
use Illuminate\Validation\ValidationException;

class TokenController extends Controller
{
    public function store(Request $request): JsonResponse
    {
        $data = $request->validate([
            'email' => ['required', 'email'],
            'password' => ['required', 'string'],
            'device' => ['required', 'string', 'max:64'],
        ]);

        $user = User::where('email', $data['email'])->first();

        // Same message and the same hashing work whether the email exists or not.
        if (! Hash::check($data['password'], $user?->password ?? Hash::make('x')) || ! $user) {
            throw ValidationException::withMessages(['email' => ['These credentials do not match.']]);
        }

        $token = $user->createToken($data['device'], $user->tokenAbilities(), now()->addDays(7));

        return response()->json([
            'token' => $token->plainTextToken,
            'abilities' => $user->tokenAbilities(),
            'expires_at' => $token->accessToken->expires_at,
        ], 201);
    }

    public function destroy(Request $request): JsonResponse
    {
        $request->user()->currentAccessToken()->delete();

        return response()->json(null, 204);
    }
}
