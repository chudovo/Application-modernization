<?php
declare(strict_types=1);

namespace Shop;

use PDO;

final class Database
{
    private static ?PDO $pdo = null;

    public static function connection(): PDO
    {
        if (self::$pdo === null) {
            // The character set is named here, always. Left out, the driver takes whatever the server
            // announces, and the application changes its behaviour on the day the server is replaced.
            //   latin1   while the tables still hold UTF-8 bytes in latin1 columns (step 1)
            //   utf8mb4  after database/migration/03-convert-text-to-utf8mb4.sql (step 2)
            $charset = self::env('DB_CHARSET');
            if (!in_array($charset, ['latin1', 'utf8mb4'], true)) {
                throw new \RuntimeException('DB_CHARSET must be latin1 or utf8mb4');
            }
            $dsn = sprintf('mysql:host=%s;dbname=%s;charset=%s', self::env('DB_HOST'), self::env('DB_NAME'), $charset);
            self::$pdo = new PDO($dsn, self::env('DB_USER'), self::env('DB_PASSWORD'), [
                PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
                PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC,
                PDO::ATTR_EMULATE_PREPARES => false,
            ]);
        }
        return self::$pdo;
    }

    /** @return array<int, array<string, mixed>> */
    public static function all(string $sql, array $parameters = []): array
    {
        $statement = self::connection()->prepare($sql);
        $statement->execute($parameters);
        return $statement->fetchAll();
    }

    /** @return array<string, mixed>|null */
    public static function one(string $sql, array $parameters = []): ?array
    {
        return self::all($sql, $parameters)[0] ?? null;
    }

    public static function isDuplicateKey(\PDOException $e): bool
    {
        return ($e->errorInfo[1] ?? null) === 1062;
    }

    public static function env(string $name): string
    {
        $value = getenv($name);
        if ($value === false || $value === '') {
            throw new \RuntimeException("Environment variable $name is not set");
        }
        return $value;
    }
}
