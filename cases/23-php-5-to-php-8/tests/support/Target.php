<?php
declare(strict_types=1);

/** Which version the scenarios run against. Chosen with the environment variable TARGET. */
final class Target
{
    private const ALL = [
        // name            => [port, database, charset of the connection that wrote the data]
        'before'      => [8081, 'shop_before', 'latin1'],
        'unchanged'   => [8082, 'shop_unchanged', 'latin1'],
        'first-port'  => [8083, 'shop_first_port', 'latin1'],
        'after-step1' => [8084, 'shop_after_step1', 'latin1'],
        'after'       => [8085, 'shop_after', 'utf8mb4'],
    ];

    public static function name(): string
    {
        $name = getenv('TARGET') ?: 'before';
        if (!isset(self::ALL[$name])) {
            throw new RuntimeException("Unknown TARGET '$name'. One of: " . implode(', ', array_keys(self::ALL)));
        }
        return $name;
    }

    public static function names(): array { return array_keys(self::ALL); }
    public static function url(?string $name = null): string { return 'http://127.0.0.1:' . self::ALL[$name ?? self::name()][0]; }
    public static function database(?string $name = null): string { return self::ALL[$name ?? self::name()][1]; }
    public static function charset(?string $name = null): string { return self::ALL[$name ?? self::name()][2]; }
}
