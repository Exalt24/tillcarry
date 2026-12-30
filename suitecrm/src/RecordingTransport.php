<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm;

/**
 * Passes every request to a real transport and keeps what was asked and answered,
 * so the offline tests replay real SuiteCRM responses. Headers are not kept, and
 * the token and client secret are blanked.
 */
final class RecordingTransport implements Transport
{
    /** @var list<array<string, mixed>> */
    public array $exchanges = [];

    public function __construct(private readonly Transport $inner)
    {
    }

    public function send(string $method, string $url, array $headers, ?string $body): Response
    {
        $response = $this->inner->send($method, $url, $headers, $body);

        $this->exchanges[] = [
            'method' => $method,
            'path' => (string) parse_url($url, PHP_URL_PATH),
            'request' => $this->redact($body),
            'status' => $response->status,
            'response' => $this->redact($response->body),
        ];

        return $response;
    }

    private function redact(?string $json): mixed
    {
        if ($json === null) {
            return null;
        }
        $data = json_decode($json, true);
        if (!is_array($data)) {
            return $json;
        }
        foreach (['access_token', 'client_secret', 'refresh_token'] as $key) {
            if (isset($data[$key])) {
                $data[$key] = 'redacted';
            }
        }

        return $data;
    }
}
