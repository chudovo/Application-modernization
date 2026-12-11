<?php
declare(strict_types=1);
// Creates the tables in the database of every version. The database of the finished version is then
// taken through the migration scripts, with the seed rows in it, the way the real database would be.
require __DIR__ . '/../bootstrap.php';

$root = __DIR__ . '/../../database';
foreach (Target::names() as $target) {
    $db = TestDatabase::connect(Target::database($target), 'latin1');
    foreach (['order_lines', 'orders', 'products', 'customers', 'users'] as $table) $db->exec("DROP TABLE IF EXISTS $table");
    TestDatabase::runScript($db, "$root/schema.sql");
    TestDatabase::reset($db);
    if ($target === 'after') {
        foreach (['01-find-text-that-is-not-utf8.sql', '02-find-values-that-become-equal.sql'] as $check) {
            if (TestDatabase::queryScript($db, "$root/migration/$check")) {
                fwrite(STDERR, "$check found rows\n");
                exit(1);
            }
        }
        TestDatabase::runScript($db, "$root/migration/03-convert-text-to-utf8mb4.sql");
        TestDatabase::runScript($db, "$root/migration/04-widen-the-password-column.sql");
    }
    echo str_pad($target, 12), ' ', Target::database($target), " ready\n";
}
