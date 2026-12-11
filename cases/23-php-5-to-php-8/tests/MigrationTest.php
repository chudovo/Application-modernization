<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;

/**
 * Step 2: the text columns get the character set their bytes have had all along.
 * Runs in its own database (shop_unchanged is free once its scenarios have run).
 */
final class MigrationTest extends TestCase
{
    private const DATABASE = 'shop_unchanged';
    private const SCRIPTS = __DIR__ . '/../database';
    private PDO $legacy;

    protected function setUp(): void
    {
        $this->legacy = TestDatabase::connect(self::DATABASE, 'latin1');
        foreach (['order_lines', 'orders', 'products', 'customers', 'users'] as $table) $this->legacy->exec("DROP TABLE IF EXISTS $table");
        TestDatabase::runScript($this->legacy, self::SCRIPTS . '/schema.sql');
        TestDatabase::reset($this->legacy);
    }

    public function test_before_the_conversion_a_correct_connection_reads_every_umlaut_as_two_characters(): void
    {
        $utf8 = TestDatabase::connect(self::DATABASE, 'utf8mb4');
        $row = $utf8->query('SELECT name, CHAR_LENGTH(name) AS length, HEX(name) AS hex FROM customers WHERE id = 1')->fetch();
        self::assertSame('MÃ¼ller GmbH', $row['name']);
        self::assertSame(12, (int) $row['length']);
        self::assertSame(strtoupper(bin2hex('Müller GmbH')), $row['hex']);
    }

    public function test_the_conversion_keeps_every_byte_and_changes_what_they_mean(): void
    {
        $before = $this->legacy->query('SELECT id, HEX(name) AS name, HEX(city) AS city, HEX(email) AS email FROM customers ORDER BY id')->fetchAll();
        $this->convert();

        $utf8 = TestDatabase::connect(self::DATABASE, 'utf8mb4');
        self::assertSame($before, $utf8->query('SELECT id, HEX(name) AS name, HEX(city) AS city, HEX(email) AS email FROM customers ORDER BY id')->fetchAll());
        $row = $utf8->query('SELECT name, city, CHAR_LENGTH(name) AS length FROM customers WHERE id = 1')->fetch();
        self::assertSame(['Müller GmbH', 'Köln', 11], [$row['name'], $row['city'], (int) $row['length']]);
        // What the database could not do while it took ü for two characters:
        self::assertSame(['Müller GmbH'], $utf8->query("SELECT name FROM customers WHERE name LIKE 'MÜLL%'")->fetchAll(PDO::FETCH_COLUMN));
        // Under latin1 every name that begins with an umlaut was sorted next to A. Now each is with its letter.
        $utf8->exec("INSERT INTO customers (name, city, email) VALUES ('Übersee Handel', 'Würzburg', 'kontor@uebersee.example')");
        self::assertSame(
            ['Ärztehaus Nord', 'Bäckerei Schön', 'Müller GmbH', 'Nordwind Logistik', 'Übersee Handel', 'Zander KG'],
            $utf8->query('SELECT name FROM customers ORDER BY name')->fetchAll(PDO::FETCH_COLUMN)
        );

        TestDatabase::runScript($this->legacy, self::SCRIPTS . '/migration/04-widen-the-password-column.sql');
        self::assertSame([], $this->legacy->query("SELECT column_name FROM information_schema.columns WHERE table_schema = DATABASE() AND character_set_name = 'latin1'")->fetchAll());
    }

    public function test_the_first_check_finds_a_row_that_another_tool_wrote_in_real_latin1(): void
    {
        self::assertSame([], TestDatabase::queryScript($this->legacy, self::SCRIPTS . '/migration/01-find-text-that-is-not-utf8.sql'));

        // An import that talked to the database correctly: one byte for ö.
        TestDatabase::connect(self::DATABASE, 'utf8mb4')->exec("INSERT INTO customers (id, name, city, email) VALUES (50, 'Jörg Imports', 'Bonn', 'joerg@example.de')");
        $found = TestDatabase::queryScript($this->legacy, self::SCRIPTS . '/migration/01-find-text-that-is-not-utf8.sql');
        self::assertCount(1, $found);
        self::assertSame(['customers', 50], [$found[0]['tbl'], (int) $found[0]['id']]);

        // Converted anyway, a server in strict mode stops in the middle: the first ALTER TABLE has made the
        // columns binary, the second refuses the row. The application cannot work with the table like that.
        try {
            $this->convert();
            self::fail('The conversion went through with a latin1 row in the table');
        } catch (PDOException $e) {
            self::assertSame(1366, $e->errorInfo[1]);      // Incorrect string value
        }
        self::assertSame('varbinary(100)', $this->legacy->query("SHOW COLUMNS FROM customers LIKE 'name'")->fetch()['Type']);

        // A server without strict mode, as many old ones are, converts and damages the name for good.
        $this->convert(strict: false);
        $name = TestDatabase::connect(self::DATABASE, 'utf8mb4')->query('SELECT name FROM customers WHERE id = 50')->fetchColumn();
        self::assertNotSame('Jörg Imports', $name);
        echo "\nRESULT a latin1 row converted without the check: 'Jörg Imports' is stored as '" . $name . "'\n";
    }

    public function test_the_second_check_finds_addresses_that_become_one_and_the_same(): void
    {
        self::assertSame([], TestDatabase::queryScript($this->legacy, self::SCRIPTS . '/migration/02-find-values-that-become-equal.sql'));

        $insert = $this->legacy->prepare('INSERT INTO customers (id, name, city, email) VALUES (?, ?, ?, ?)');
        $insert->execute([60, 'Mueller Export', 'Kiel', 'buero@muller.example']);
        $insert->execute([61, 'Müller Export', 'Kiel', 'buero@müller.example']);
        $found = TestDatabase::queryScript($this->legacy, self::SCRIPTS . '/migration/02-find-values-that-become-equal.sql');
        self::assertCount(1, $found);
        self::assertSame(['customers.email', 60, 61], [$found[0]['col'], (int) $found[0]['first_id'], (int) $found[0]['second_id']]);

        try {
            $this->convert();
            self::fail('The conversion went through with two equal addresses');
        } catch (PDOException $e) {
            self::assertSame(1062, $e->errorInfo[1]);
        }
    }

    public function test_the_password_column_holds_a_modern_hash_only_after_script_04(): void
    {
        $hash = password_hash('werkstatt', PASSWORD_DEFAULT);
        try {
            $this->legacy->prepare('UPDATE users SET password = ? WHERE id = 1')->execute([$hash]);
            self::fail('CHAR(32) took a hash of ' . strlen($hash) . ' characters');
        } catch (PDOException $e) {
            self::assertSame(1406, $e->errorInfo[1]);      // Data too long for column
        }
        TestDatabase::runScript($this->legacy, self::SCRIPTS . '/migration/04-widen-the-password-column.sql');
        $this->legacy->prepare('UPDATE users SET password = ? WHERE id = 1')->execute([$hash]);
        self::assertSame($hash, $this->legacy->query('SELECT password FROM users WHERE id = 1')->fetchColumn());
    }

    private function convert(bool $strict = true): void
    {
        $db = $this->legacy;
        if (!$strict) {
            // Without strict mode the server cuts the invalid value instead of refusing it, as old servers did.
            $db = TestDatabase::connect(self::DATABASE, 'latin1');
            $db->exec("SET SESSION sql_mode = ''");
        }
        TestDatabase::runScript($db, self::SCRIPTS . '/migration/03-convert-text-to-utf8mb4.sql');
    }
}
