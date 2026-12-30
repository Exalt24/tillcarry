<?php

// Creates a contact and a case in a running SuiteCRM, links them, updates the case and reads it back.
// With --record <file> it also saves the real requests and responses the offline tests replay.

declare(strict_types=1);

use Tillcarry\SuiteCrm\CurlTransport;
use Tillcarry\SuiteCrm\RecordingTransport;
use Tillcarry\SuiteCrm\SuiteCrmClient;
use Tillcarry\SuiteCrm\SuiteCrmException;

require __DIR__ . '/../vendor/autoload.php';

$url = getenv('SUITECRM_URL') ?: 'http://localhost:18082';
$recordTo = ($argv[1] ?? '') === '--record' ? $argv[2] : null;

$recorder = new RecordingTransport(new CurlTransport());
$crm = new SuiteCrmClient(
    $url,
    getenv('SUITECRM_CLIENT_ID') ?: 'tillcarry-lab',
    getenv('SUITECRM_CLIENT_SECRET') ?: 'lab-only',
    $recorder,
);

$contact = $crm->create('Contacts', [
    'first_name' => 'Marisol',
    'last_name' => 'Example',
    'email1' => 'marisol@example.test',
    'phone_work' => '+61 2 5550 0100',
]);
echo "created contact {$contact['id']}: {$contact['attributes']['first_name']} {$contact['attributes']['last_name']}\n";

$case = $crm->create('Cases', [
    'name' => "Till 2 can't print receipts",
    'status' => 'Open_New',
    'priority' => 'P2',
    'description' => 'Receipt printer on till 2 stopped after the Monday restart.',
]);
echo "created case {$case['id']}: status {$case['attributes']['status']}, priority {$case['attributes']['priority']}\n";

$crm->relate('Cases', $case['id'], 'Contacts', $contact['id']);
echo "linked the contact to the case\n";

// The web screen sets state from status; over the API both have to be sent.
$crm->update('Cases', $case['id'], [
    'state' => 'Closed',
    'status' => 'Closed_Closed',
    'resolution' => 'Printer driver reinstalled and a test receipt printed.',
]);
echo "updated the case\n";

$read = $crm->find('Cases', $case['id'])['attributes'];
echo "read back case number {$read['case_number']}\n";
echo "  name:       {$read['name']}\n";
echo "  status:     {$read['status']} (state {$read['state']})\n";
echo "  resolution: {$read['resolution']}\n";

foreach ($crm->related('Cases', $case['id'], 'contacts') as $linked) {
    echo "  contact:    {$linked['attributes']['first_name']} {$linked['attributes']['last_name']}\n";
}

try {
    $crm->find('Cases', '00000000-0000-0000-0000-000000000000');
} catch (SuiteCrmException $error) {
    echo "a case that does not exist: {$error->getMessage()}\n";
}

if ($recordTo !== null) {
    // Two refusals the offline tests need: a bad bearer token and a wrong client secret.
    $recorder->send('GET', "$url/legacy/Api/V8/module/Cases/{$case['id']}", [
        'Accept: application/vnd.api+json',
        'Authorization: Bearer not-a-token',
    ], null);
    try {
        (new SuiteCrmClient($url, 'tillcarry-lab', 'wrong-secret', $recorder))->find('Cases', $case['id']);
    } catch (SuiteCrmException $error) {
        echo "a wrong client secret: {$error->getMessage()}\n";
    }

    file_put_contents($recordTo, json_encode(
        $recorder->exchanges,
        JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES | JSON_THROW_ON_ERROR,
    ) . "\n");
    echo 'recorded ' . count($recorder->exchanges) . " exchanges\n";
}
