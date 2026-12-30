<?php

// Creates the OAuth2 client_credentials client the PHP client signs in with.
if (!defined('sugarEntry')) {
    define('sugarEntry', true);
}
chdir('/var/www/html/public/legacy');
require_once 'include/entryPoint.php';

$GLOBALS['current_user'] = BeanFactory::getBean('Users', '1');

$client = BeanFactory::newBean('OAuth2Clients');
$client->id = getenv('API_CLIENT_ID');
$client->new_with_id = true;
$client->name = 'tillcarry lab';
$client->secret = hash('sha256', getenv('API_CLIENT_SECRET'));
$client->allowed_grant_type = 'client_credentials';
$client->is_confidential = true;
$client->assigned_user_id = '1';
$client->save();

echo 'API client ' . $client->id . " created\n";
