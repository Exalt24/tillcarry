<?php

declare(strict_types=1);

namespace Tillcarry\SuiteCrm\Tests;

use PHPUnit\Framework\TestCase;
use Tillcarry\SuiteCrm\SuiteCrmClient;
use Tillcarry\SuiteCrm\SuiteCrmException;

/**
 * Offline: every answer here was recorded from the local SuiteCRM by
 * `php bin/demo.php --record tests/fixtures/suitecrm-exchanges.json`.
 */
final class ClientTest extends TestCase
{
    public function testTheRecordedRunReplaysRequestForRequest(): void
    {
        $exchanges = array_slice($this->recorded(), 0, 7);
        $replay = new ReplayTransport($exchanges);
        $crm = $this->client($replay);

        $contact = $crm->create('Contacts', [
            'first_name' => 'Marisol',
            'last_name' => 'Example',
            'email1' => 'marisol@example.test',
            'phone_work' => '+61 2 5550 0100',
        ]);
        $case = $crm->create('Cases', [
            'name' => "Till 2 can't print receipts",
            'status' => 'Open_New',
            'priority' => 'P2',
            'description' => 'Receipt printer on till 2 stopped after the Monday restart.',
        ]);
        $crm->relate('Cases', $case['id'], 'Contacts', $contact['id']);
        $crm->update('Cases', $case['id'], [
            'state' => 'Closed',
            'status' => 'Closed_Closed',
            'resolution' => 'Printer driver reinstalled and a test receipt printed.',
        ]);
        $read = $crm->find('Cases', $case['id'])['attributes'];
        $linked = $crm->related('Cases', $case['id'], 'contacts');

        self::assertSame('Closed', $read['state']);
        self::assertSame('Closed_Closed', $read['status']);
        self::assertSame('Printer driver reinstalled and a test receipt printed.', $read['resolution']);
        self::assertSame($contact['id'], $linked[0]['id']);
        self::assertSame(0, $replay->unused());

        // One token for six API calls, and every API call carries it.
        foreach (array_slice($replay->sent, 1) as $request) {
            self::assertContains('Authorization: Bearer redacted', $request['headers']);
        }
    }

    public function testHtmlEncodedTextIsDecoded(): void
    {
        [$token, $find] = [$this->recorded()[0], $this->recordedFind()];
        self::assertSame('Till 2 can&#039;t print receipts', $find['response']['data']['attributes']['name']);

        $read = $this->client(new ReplayTransport([$token, $find]))->find('Cases', $this->caseId());

        self::assertSame("Till 2 can't print receipts", $read['attributes']['name']);
    }

    public function testARefusedTokenIsReplacedAndTheCallSentAgain(): void
    {
        $token = $this->recorded()[0];
        $replay = new ReplayTransport([$token, $this->refusedCall(), $token, $this->recordedFind()]);

        $read = $this->client($replay)->find('Cases', $this->caseId());

        self::assertSame('Closed_Closed', $read['attributes']['status']);
        self::assertSame(0, $replay->unused());
    }

    public function testASecondRefusalIsReportedAndNotRetried(): void
    {
        $token = $this->recorded()[0];
        $replay = new ReplayTransport([$token, $this->refusedCall(), $token, $this->refusedCall()]);

        try {
            $this->client($replay)->find('Cases', $this->caseId());
            self::fail('a refused call must throw');
        } catch (SuiteCrmException $error) {
            self::assertSame(401, $error->status);
            self::assertSame(0, $replay->unused());
        }
    }

    public function testAWrongSecretStopsBeforeAnyApiCall(): void
    {
        $replay = new ReplayTransport([$this->recorded()[9]]);

        $this->expectException(SuiteCrmException::class);
        $this->expectExceptionMessage('Client authentication failed');

        $this->client($replay)->find('Cases', $this->caseId());
    }

    public function testAMissingRecordReportsSuiteCrmsReason(): void
    {
        $replay = new ReplayTransport([$this->recorded()[0], $this->recorded()[7]]);

        try {
            $this->client($replay)->find('Cases', '00000000-0000-0000-0000-000000000000');
            self::fail('a missing record must throw');
        } catch (SuiteCrmException $error) {
            self::assertSame(400, $error->status);
            self::assertStringContainsString('is not found', $error->getMessage());
        }
    }

    public function testAPageThatIsNotJsonIsNotTreatedAsData(): void
    {
        // Written by hand, not recorded: what a PHP crash or a proxy page looks like.
        $broken = ['status' => 200, 'response' => '<html><body>Fatal error</body></html>'] + $this->recordedFind();

        $this->expectException(SuiteCrmException::class);
        $this->expectExceptionMessage('without JSON');

        $this->client(new ReplayTransport([$this->recorded()[0], $broken]))->find('Cases', $this->caseId());
    }

    private function client(ReplayTransport $replay): SuiteCrmClient
    {
        return new SuiteCrmClient('http://suitecrm.test', 'tillcarry-lab', 'lab-only', $replay);
    }

    /**
     * The recording, in the order bin/demo.php makes its calls.
     *
     * @return list<array<string, mixed>>
     */
    private function recorded(): array
    {
        return json_decode((string) file_get_contents(__DIR__ . '/fixtures/suitecrm-exchanges.json'), true);
    }

    private function recordedFind(): array
    {
        return $this->recorded()[5];
    }

    private function refusedCall(): array
    {
        return $this->recorded()[8];
    }

    private function caseId(): string
    {
        return basename($this->recordedFind()['path']);
    }
}
