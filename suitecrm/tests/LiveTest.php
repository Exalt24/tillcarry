<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm\Tests;

use PHPUnit\Framework\Attributes\Group;
use PHPUnit\Framework\TestCase;
use Tillcarry\SuiteCrm\SuiteCrmClient;

#[Group('live')]
final class LiveTest extends TestCase
{
    public function testAContactAndACaseGoThroughTheRunningSuiteCrm(): void
    {
        $url = getenv('SUITECRM_URL');
        if ($url === false || $url === '') {
            self::markTestSkipped('set SUITECRM_URL=http://localhost:18082 with the stack up');
        }
        $crm = new SuiteCrmClient($url, 'tillcarry-lab', 'lab-only');
        $mark = bin2hex(random_bytes(4));

        $contact = $crm->create('Contacts', ['first_name' => 'Live', 'last_name' => "Test $mark"]);
        $case = $crm->create('Cases', ['name' => "Scanner won't pair $mark", 'status' => 'Open_New']);
        $crm->relate('Cases', $case['id'], 'Contacts', $contact['id']);
        $crm->update('Cases', $case['id'], ['state' => 'Closed', 'status' => 'Closed_Closed']);

        $read = $crm->find('Cases', $case['id'])['attributes'];
        self::assertSame("Scanner won't pair $mark", $read['name']);
        self::assertSame('Closed', $read['state']);
        self::assertSame('Closed_Closed', $read['status']);
        self::assertSame([$contact['id']], array_column($crm->related('Cases', $case['id'], 'contacts'), 'id'));
    }
}
