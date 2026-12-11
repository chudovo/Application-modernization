<?php
declare(strict_types=1);

require __DIR__ . '/support/Target.php';
require __DIR__ . '/support/Browser.php';
require __DIR__ . '/support/TestDatabase.php';

spl_autoload_register(static function (string $class): void {
    if (str_starts_with($class, 'Shop\\')) {
        require __DIR__ . '/../after/src/' . substr($class, 5) . '.php';
    }
});
