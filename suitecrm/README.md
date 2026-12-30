# suitecrm

A small plain PHP client for the SuiteCRM V8 JSON:API. It signs in with an OAuth2 client credentials client, creates a contact and a case, links them, closes the case and reads it back. No framework and no SDK: cURL, JSON and one class (`src/SuiteCrmClient.php`).

It was run against a local SuiteCRM 8.10.4 in Docker with MariaDB 11.4, installed by SuiteCRM's own command line installer, with made-up data. The real output is in [docs/suitecrm-captured.txt](https://github.com/Exalt24/tillcarry/blob/main/docs/suitecrm-captured.txt).

## Run it

Needs Docker, PHP 8.3+ with cURL, and Composer. From this folder:

```bash
docker compose up -d --wait      # MariaDB, then SuiteCRM: the first start installs it
composer install
php bin/demo.php
docker compose down -v           # removes everything the stack wrote
```

The image downloads the official release zip and checks its SHA-256. SuiteCRM listens on `http://localhost:18082`, local only. The admin login is `admin` / `Lab-only-1` and the API client is `tillcarry-lab` / `lab-only`, which only exist on this local stack. The installer prints one failed check, because inside the container it cannot reach the address the site has on the host.

## Tests

```bash
php vendor/bin/phpunit --exclude-group live                          # no SuiteCRM needed
SUITECRM_URL=http://localhost:18082 php vendor/bin/phpunit           # adds the live test
```

Seven offline tests replay responses recorded from the running SuiteCRM and fail if the client sends a different request from the one SuiteCRM answered. They cover the whole flow, a refused token being replaced once, a wrong secret, a missing record and an answer that is not JSON. One live test puts a new contact and case through the running system. CI runs the offline tests only (`.github/workflows/suitecrm.yml`), so it never pulls SuiteCRM.

`php bin/demo.php --record tests/fixtures/suitecrm-exchanges.json` records the responses again. Tokens and the client secret are blanked.

## What the running system showed

- The API returns quotes as HTML entities: `can't` comes back as `can&#039;t`. The client decodes them.
- Setting a case's `status` to `Closed_Closed` over the API leaves `state` at `Open`. The web screen keeps the two together; over the API the client has to send both.
- A record that does not exist answers 400 with a reason, not 404.
- OAuth2 keys and the API client are not ready after the command line install. `docker/start.sh` creates both.

## Limits

One lab install with made-up data, over plain HTTP. The client covers create, read, update and relationships: no delete, search or paging. SuiteCRM cleans text as it saves it (a `<c>` typed into a case name is dropped), which a client cannot undo.
