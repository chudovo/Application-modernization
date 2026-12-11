<?php
declare(strict_types=1);

/**
 * Puts the same rows into the database of the version under test before every scenario.
 *
 * The rows are written the way the application of that database writes them. For the old schema that is
 * UTF-8 text sent over a latin1 connection, which is how "Müller" came to be stored as "MÃ¼ller".
 */
final class TestDatabase
{
    public const ADMIN_PASSWORD = 'werkstatt';

    public static function connect(string $database, string $charset, string $user = 'root', string $password = 'root'): PDO
    {
        $host = getenv('DB_HOST') ?: '127.0.0.1';
        $port = getenv('DB_PORT') ?: '33061';
        return new PDO("mysql:host=$host;port=$port;dbname=$database;charset=$charset", $user, $password, [
            PDO::ATTR_ERRMODE => PDO::ERRMODE_EXCEPTION,
            PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC,
        ]);
    }

    public static function forTarget(?string $target = null): PDO
    {
        return self::connect(Target::database($target), Target::charset($target));
    }

    /** Runs a script the way the mysql client would: statement by statement. */
    public static function runScript(PDO $db, string $file): void
    {
        $sql = preg_replace('/^\s*--.*$/m', '', file_get_contents($file));
        foreach (array_filter(array_map('trim', explode(';', $sql))) as $statement) {
            $db->exec($statement);
        }
    }

    /** @return array[] rows of a script that consists of one SELECT */
    public static function queryScript(PDO $db, string $file): array
    {
        $sql = trim(preg_replace('/^\s*--.*$/m', '', file_get_contents($file)), " \n;");
        return $db->query($sql)->fetchAll();
    }

    public static function reset(PDO $db): void
    {
        foreach (['order_lines', 'orders', 'products', 'customers', 'users'] as $table) $db->exec("TRUNCATE TABLE $table");

        $db->prepare('INSERT INTO users (id, login, password) VALUES (1, ?, ?)')->execute(['admin', md5(self::ADMIN_PASSWORD)]);

        $customer = $db->prepare('INSERT INTO customers (id, name, city, email) VALUES (?, ?, ?, ?)');
        foreach ([
            [1, 'Müller GmbH', 'Köln', 'einkauf@mueller-gmbh.example'],
            [2, 'Ärztehaus Nord', 'Lübeck', 'verwaltung@aerztehaus-nord.example'],
            [3, 'Zander KG', 'Berlin', 'info@zander.example'],
            [4, 'Bäckerei Schön', 'Fürth', 'kontakt@baeckerei-schoen.example'],
            [5, 'Nordwind Logistik', 'Hamburg', 'order@nordwind.example'],
        ] as $row) $customer->execute($row);

        $product = $db->prepare('INSERT INTO products (id, sku, name, price, vat_percent) VALUES (?, ?, ?, ?, ?)');
        foreach ([
            [1, 'A-100', 'Dichtung 40 mm', '1.10', 19],
            [2, 'A-200', 'Kugelhahn 1/2 Zoll', '12.50', 19],
            [3, 'A-250', 'Filtereinsatz', '2.50', 19],
            [4, 'B-300', 'Fachbuch Hydraulik', '40.00', 7],
            [5, 'C-900', 'Pumpe P9', '249.00', 19],
        ] as $row) $product->execute($row);

        // Two orders of 2 March 2026, as the old application stored them.
        $db->exec("INSERT INTO orders (id, customer_id, created, discount_percent, net, vat, shipping, total) VALUES
            (1, 3, '2026-03-02 09:15:00', 0, 3.30, 0.63, 4.90, 8.83),
            (2, 5, '2026-03-02 14:40:00', 0, 249.00, 47.31, 0.00, 296.31)");
        $db->exec("INSERT INTO order_lines (order_id, product_id, qty, price) VALUES (1, 1, 3, 1.10), (2, 5, 1, 249.00)");
    }
}
