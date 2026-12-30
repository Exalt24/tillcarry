<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm;

interface Transport
{
    /**
     * @param list<string> $headers
     */
    public function send(string $method, string $url, array $headers, ?string $body): Response;
}
