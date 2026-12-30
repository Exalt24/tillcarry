<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm;

final class CurlTransport implements Transport
{
    public function __construct(private readonly int $timeoutSeconds = 30)
    {
    }

    public function send(string $method, string $url, array $headers, ?string $body): Response
    {
        $handle = curl_init($url);
        curl_setopt_array($handle, [
            CURLOPT_CUSTOMREQUEST => $method,
            CURLOPT_HTTPHEADER => $headers,
            CURLOPT_RETURNTRANSFER => true,
            CURLOPT_CONNECTTIMEOUT => 5,
            CURLOPT_TIMEOUT => $this->timeoutSeconds,
        ]);
        if ($body !== null) {
            curl_setopt($handle, CURLOPT_POSTFIELDS, $body);
        }

        $received = curl_exec($handle);
        if ($received === false) {
            throw new SuiteCrmException("$method $url: " . curl_error($handle));
        }

        return new Response(curl_getinfo($handle, CURLINFO_RESPONSE_CODE), (string) $received);
    }
}
