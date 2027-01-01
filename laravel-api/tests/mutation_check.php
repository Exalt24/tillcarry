<?php

/**
 * Breaks the application one guard at a time and requires the test suite to fail each time.
 * Run inside the php container:  docker compose --profile laravel run --rm php php tests/mutation_check.php
 * Every file is restored afterwards, even when a run dies halfway.
 */
$root = dirname(__DIR__);

$mutants = [
    ['a cashier token reaches the reports', 'routes/api.php',
        "->middleware('abilities:reports:read')", ''],
    ['the cost price goes to every token', 'app/Http/Resources/ItemResource.php',
        "\$this->when(\$request->user()->tokenCan('reports:read'), \$this->cost_price)", '$this->cost_price'],
    ['any manager reads any export', 'app/Policies/ExportPolicy.php',
        'return $export->user_id === $user->id;', 'return true;'],
    ['the item name is looked up row by row', 'app/Http/Controllers/SaleController.php',
        "'lines.item:item_id,name',", ''],
    ['a percent discount is read as a fixed one', 'app/Services/SalesMath.php',
        "CASE WHEN {\$t}.discount_type = 0 THEN", "CASE WHEN {\$t}.discount_type = 9 THEN"],
    ['a fixed discount comes off once per line, not once per unit', 'app/Services/SalesMath.php',
        "ELSE {\$t}.discount END", "ELSE {\$t}.discount / {\$t}.quantity_purchased END"],
    ['the discount is not rounded to the cent before it comes off', 'app/Services/SalesMath.php',
        'END, 2), 2)', 'END, 6), 2)'],
    ['a typed percent sign matches every item', 'app/Http/Controllers/ItemController.php',
        "addcslashes(mb_strtolower(\$v), '%_'.chr(92))", 'mb_strtolower($v)'],
    ['a redelivered export is written again', 'app/Jobs/ExportDailySales.php',
        'if ($export->status === Export::DONE) {', 'if (false) {'],
    ['the report counts suspended sales too', 'app/Services/SalesMath.php',
        'WHERE s.sale_status = ? AND', 'WHERE s.sale_status >= ? AND'],
    ['the login route has no rate limit', 'routes/api.php',
        "[TokenController::class, 'store'])->middleware('throttle:5,1')", "[TokenController::class, 'store'])"],
    ['the sign-up route has no rate limit', 'routes/api.php',
        "[RegisterController::class, 'store'])->middleware('throttle:5,1')", "[RegisterController::class, 'store'])"],
];

$caught = 0;
foreach ($mutants as [$name, $file, $from, $to]) {
    $path = "$root/$file";
    $original = file_get_contents($path);
    if (substr_count($original, $from) !== 1) {
        fwrite(STDERR, "SKIPPED (pattern not found exactly once): $name\n");
        continue;
    }
    file_put_contents($path, str_replace($from, $to, $original));
    try {
        exec('cd '.escapeshellarg($root).' && php artisan test --stop-on-failure > /dev/null 2>&1', $out, $code);
    } finally {
        file_put_contents($path, $original);
    }
    $ok = $code !== 0;
    $caught += $ok ? 1 : 0;
    echo ($ok ? 'CAUGHT   ' : 'SURVIVED ').$name."\n";
}

echo "\n$caught of ".count($mutants)." mutants caught\n";
exit($caught === count($mutants) ? 0 : 1);
