<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;

/**
 * Step 1 of the move: the finished version runs on the database as it is, next to the old application.
 * Part of the office can be switched, and switched back. Both read and write the same rows here.
 */
final class SideBySideTest extends TestCase
{
    private const OLD = 'http://127.0.0.1:8086';
    private Browser $old;
    private Browser $new;

    protected function setUp(): void
    {
        TestDatabase::reset(TestDatabase::forTarget('after-step1'));
        $this->old = new Browser(self::OLD);
        $this->new = new Browser(Target::url('after-step1'));
        self::assertSame(302, $this->old->signIn()->status);
        self::assertSame(302, $this->new->signIn()->status);
    }

    public function test_a_customer_saved_in_one_version_reads_the_same_in_the_other(): void
    {
        $this->new->post('/customers.php', ['name' => 'Jörg Weiß e.K.', 'city' => 'Görlitz', 'email' => 'j.weiss@example.de']);
        $this->old->post('/customers.php', ['name' => 'Übersee Handel', 'city' => 'Würzburg', 'email' => 'kontor@uebersee.example']);
        // The order is the one the office knows: while the columns are latin1, Ü is sorted next to A.
        // It changes with the conversion of step 2, see MigrationTest.
        $expected = ['Ärztehaus Nord', 'Übersee Handel', 'Bäckerei Schön', 'Jörg Weiß e.K.', 'Müller GmbH', 'Nordwind Logistik', 'Zander KG'];
        self::assertSame($expected, $this->old->get('/customers.php')->xpath("//td[@class='name']"));
        self::assertSame($expected, $this->new->get('/customers.php')->xpath("//td[@class='name']"));
    }

    public function test_an_order_placed_in_one_version_shows_the_same_amounts_in_the_other(): void
    {
        $fields = ['customer_id' => 1, 'discount' => '5', 'sku' => ['A-250', 'A-100', 'B-300'], 'qty' => ['3', '7', '1']];
        $fromOld = (string) $this->old->post('/order_new.php', $fields)->header('Location');
        $fromNew = (string) $this->new->post('/order_new.php', $fields)->header('Location');
        self::assertNotSame($fromOld, $fromNew);

        $pages = [
            $this->old->get("/$fromOld"), $this->new->get("/$fromOld"),
            $this->old->get("/$fromNew"), $this->new->get("/$fromNew"),
        ];
        $read = static fn (Response $page): array => [
            $page->text('customer'), $page->xpath("//table[@id='lines']//td"), $page->xpath("//table[@id='totals']//td"),
        ];
        self::assertSame('Müller GmbH, Köln', $pages[0]->text('customer'));
        self::assertNotSame('', $pages[0]->text('total'));
        foreach ($pages as $page) self::assertSame($read($pages[0]), $read($page));
    }

    public function test_signing_in_with_the_new_version_leaves_the_account_usable_in_the_old_one(): void
    {
        $db = TestDatabase::forTarget('after-step1');
        self::assertSame(md5(TestDatabase::ADMIN_PASSWORD), $db->query("SELECT password FROM users WHERE id = 1")->fetchColumn());
        self::assertSame(302, (new Browser(self::OLD))->signIn()->status);
    }
}
