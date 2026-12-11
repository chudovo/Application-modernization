<?php
declare(strict_types=1);

// Included at the top of every page, as config.php was.

spl_autoload_register(static function (string $class): void {
    if (str_starts_with($class, 'Shop\\')) {
        require __DIR__ . '/' . substr($class, 5) . '.php';
    }
});

// A warning is a defect here. It ends the request and is written to the log; nothing goes on with a null.
set_error_handler(static function (int $severity, string $message, string $file, int $line): bool {
    throw new ErrorException($message, 0, $severity, $file, $line);
});

session_set_cookie_params([
    'httponly' => true,
    'samesite' => 'Lax',
    'secure' => ($_SERVER['HTTPS'] ?? '') === 'on',
]);
ini_set('session.use_strict_mode', '1');
session_start();
