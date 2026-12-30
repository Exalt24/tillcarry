<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm\Tests;

use PHPUnit\Framework\Assert;
use Tillcarry\SuiteCrm\Response;
use Tillcarry\SuiteCrm\Transport;

/**
 * Answers with recorded SuiteCRM responses, in order, and fails the test when the
 * request differs from the one SuiteCRM was sent when the answer was recorded.
 */
final class ReplayTransport implements Transport
{
    /** @var list<array{method: string, path: string, headers: list<string>}> */
    public array $sent = [];

    /**
     * @param list<array<string, mixed>> $exchanges
     */
    public function __construct(private array $exchanges)
    {
    }

    public function send(string $method, string $url, array $headers, ?string $body): Response
    {
        $expected = array_shift($this->exchanges);
        Assert::assertNotNull($expected, "the client sent one request too many: $method $url");

        $path = (string) parse_url($url, PHP_URL_PATH);
        Assert::assertSame("{$expected['method']} {$expected['path']}", "$method $path");

        // The recording blanks the secret and keeps a bad-token call without its body.
        $request = $body === null ? null : json_decode($body, true);
        if (isset($request['client_secret'])) {
            $request['client_secret'] = 'redacted';
        }
        Assert::assertSame($expected['request'], $request);

        $this->sent[] = ['method' => $method, 'path' => $path, 'headers' => $headers];

        $response = $expected['response'];

        return new Response($expected['status'], is_string($response) ? $response : json_encode($response));
    }

    public function unused(): int
    {
        return count($this->exchanges);
    }
}
