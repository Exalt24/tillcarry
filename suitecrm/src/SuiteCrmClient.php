<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm;

/**
 * SuiteCRM's V8 JSON:API with an OAuth2 client_credentials client.
 *
 * The API returns quotes and angle brackets as HTML entities (can't comes back
 * as can&#039;t) while the database holds the plain characters, so every record
 * is decoded once.
 */
final class SuiteCrmClient
{
    private ?string $token = null;

    public function __construct(
        private readonly string $baseUrl,
        private readonly string $clientId,
        private readonly string $clientSecret,
        private readonly Transport $transport = new CurlTransport(),
    ) {
    }

    /**
     * @param array<string, string> $attributes
     * @return array<string, mixed> the created record: type, id, attributes
     */
    public function create(string $module, array $attributes): array
    {
        return $this->plain($this->call('POST', '/module', [
            'data' => ['type' => $module, 'attributes' => $attributes],
        ])['data']);
    }

    /**
     * @param array<string, string> $attributes only the fields to change
     * @return array<string, mixed>
     */
    public function update(string $module, string $id, array $attributes): array
    {
        return $this->plain($this->call('PATCH', '/module', [
            'data' => ['type' => $module, 'id' => $id, 'attributes' => $attributes],
        ])['data']);
    }

    /**
     * @return array<string, mixed>
     */
    public function find(string $module, string $id): array
    {
        return $this->plain($this->call('GET', "/module/$module/" . rawurlencode($id))['data']);
    }

    public function relate(string $module, string $id, string $relatedModule, string $relatedId): void
    {
        $this->call('POST', "/module/$module/" . rawurlencode($id) . '/relationships', [
            'data' => ['type' => $relatedModule, 'id' => $relatedId],
        ]);
    }

    /**
     * @param string $link the relationship name on the module, for example "contacts" on a case
     * @return list<array<string, mixed>>
     */
    public function related(string $module, string $id, string $link): array
    {
        $records = $this->call('GET', "/module/$module/" . rawurlencode($id) . "/relationships/$link")['data'] ?? [];

        return array_map($this->plain(...), $records);
    }

    /**
     * @param array<string, mixed> $record
     * @return array<string, mixed>
     */
    private function plain(array $record): array
    {
        foreach ($record['attributes'] ?? [] as $field => $value) {
            if (is_string($value)) {
                $record['attributes'][$field] = html_entity_decode($value, ENT_QUOTES | ENT_HTML5);
            }
        }

        return $record;
    }

    /**
     * @param array<string, mixed>|null $payload
     * @return array<string, mixed>
     */
    private function call(string $method, string $path, ?array $payload = null): array
    {
        $url = rtrim($this->baseUrl, '/') . '/legacy/Api/V8' . $path;
        $body = $payload === null ? null : json_encode($payload, JSON_THROW_ON_ERROR);

        $response = $this->send($method, $url, $body, $this->token ??= $this->fetchToken());

        // A token lasts an hour and can be revoked: get a new one and try once more.
        if ($response->status === 401) {
            $response = $this->send($method, $url, $body, $this->token = $this->fetchToken());
        }

        return $this->decode($method, $path, $response);
    }

    private function send(string $method, string $url, ?string $body, string $token): Response
    {
        return $this->transport->send($method, $url, [
            'Accept: application/vnd.api+json',
            'Content-Type: application/vnd.api+json',
            "Authorization: Bearer $token",
        ], $body);
    }

    private function fetchToken(): string
    {
        $response = $this->transport->send(
            'POST',
            rtrim($this->baseUrl, '/') . '/legacy/Api/access_token',
            ['Accept: application/json', 'Content-Type: application/json'],
            json_encode([
                'grant_type' => 'client_credentials',
                'client_id' => $this->clientId,
                'client_secret' => $this->clientSecret,
            ], JSON_THROW_ON_ERROR),
        );

        return $this->decode('POST', '/access_token', $response)['access_token']
            ?? throw new SuiteCrmException('The token answer carried no access_token', $response->status);
    }

    /**
     * @return array<string, mixed>
     */
    private function decode(string $method, string $path, Response $response): array
    {
        $decoded = json_decode($response->body, true);

        if ($response->status < 200 || $response->status >= 300) {
            $detail = $decoded['errors']['detail']
                ?? $decoded['message']
                ?? substr(strip_tags($response->body), 0, 200);

            throw new SuiteCrmException("$method $path answered {$response->status}: $detail", $response->status);
        }

        if (!is_array($decoded)) {
            throw new SuiteCrmException("$method $path answered {$response->status} without JSON", $response->status);
        }

        return $decoded;
    }
}
