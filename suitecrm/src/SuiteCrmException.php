<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm;

use RuntimeException;

final class SuiteCrmException extends RuntimeException
{
    public function __construct(string $message, public readonly int $status = 0)
    {
        parent::__construct($message);
    }
}
