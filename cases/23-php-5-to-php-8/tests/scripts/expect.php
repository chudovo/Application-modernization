<?php
declare(strict_types=1);
// Runs a test file against a version that is known not to pass it, and fails unless it fails in exactly
// the documented places. The build stays green only while the README tells the truth.
//
//   TARGET=first-port php scripts/expect.php ContractTest.php 05 06 09 12 13 15 17 18 22 24
//   TARGET=unchanged  php scripts/expect.php ContractTest.php all
//   TARGET=before     php scripts/expect.php HardeningTest.php all

[$file, $expected] = [$argv[1], array_slice($argv, 2)];
$dir = dirname(__DIR__);
$phpunit = is_file("$dir/vendor/bin/phpunit") ? "$dir/vendor/bin/phpunit" : 'phpunit';
$log = tempnam(sys_get_temp_dir(), 'junit');
exec(escapeshellcmd($phpunit) . ' --bootstrap ' . escapeshellarg("$dir/bootstrap.php")
    . ' --log-junit ' . escapeshellarg($log) . ' ' . escapeshellarg("$dir/$file") . ' 2>&1', $output);

$xml = @simplexml_load_file($log);
if ($xml === false) {
    echo implode("\n", $output), "\n";
    exit(2);
}
$failed = [];
$passed = [];
foreach ($xml->xpath('//testcase') as $case) {
    $name = preg_replace('/^test_?/', '', (string) $case['name']);
    if (count($case->failure) + count($case->error) > 0) $failed[] = $name; else $passed[] = $name;
}
$total = count($failed) + count($passed);
$target = getenv('TARGET');

$key = static fn (string $name): string => preg_match('/^(\d+)_/', $name, $m) ? $m[1] : $name;
$failedKeys = array_map($key, $failed);
$expectedKeys = $expected === ['all'] ? array_map($key, array_merge($failed, $passed)) : $expected;
sort($failedKeys);
sort($expectedKeys);

echo "RESULT $target, $file: " . count($passed) . " of $total passed\n";
foreach ($failed as $name) echo "  fails: " . str_replace('_', ' ', $name) . "\n";
if ($total === 0 || $failedKeys !== $expectedKeys) {
    echo "Expected to fail: " . implode(' ', $expectedKeys) . "\nFailed:           " . implode(' ', $failedKeys) . "\n";
    exit(1);
}
echo "As documented.\n";
