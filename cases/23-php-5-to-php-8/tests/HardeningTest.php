<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;

/**
 * What the finished version does that the old one never did. TARGET=after passes; TARGET=before fails all
 * of them, and the build checks that it does.
 */
final class HardeningTest extends TestCase
{
    private Browser $browser;
    private PDO $db;

    protected function setUp(): void
    {
        $this->db = TestDatabase::forTarget();
        TestDatabase::reset($this->db);
        $this->browser = new Browser(Target::url());
    }

    public function test_the_order_number_in_the_address_cannot_carry_sql(): void
    {
        $this->browser->signIn();
        $page = $this->browser->get('/order.php?id=' . rawurlencode(
            '0 UNION SELECT 1, NOW(), 0, 0, 0, 0, 0, password, login FROM users'));
        self::assertStringNotContainsString(md5(TestDatabase::ADMIN_PASSWORD), $page->body,
            'The page shows the stored password hash of admin');
        self::assertSame(['Order not found'], $page->errors());
    }

    public function test_the_md5_of_a_password_is_replaced_at_the_next_sign_in(): void
    {
        self::assertSame(md5(TestDatabase::ADMIN_PASSWORD), $this->storedPassword());
        self::assertSame(302, $this->browser->signIn()->status);
        $stored = $this->storedPassword();
        self::assertNotSame(md5(TestDatabase::ADMIN_PASSWORD), $stored, 'The password is still stored as md5');
        self::assertTrue(password_verify(TestDatabase::ADMIN_PASSWORD, $stored));

        // And the new hash signs in, and a wrong password still does not.
        self::assertSame(302, (new Browser(Target::url()))->signIn()->status);
        self::assertSame(200, (new Browser(Target::url()))->signIn('admin', 'wrong')->status);
    }

    public function test_signing_in_gives_a_new_session_number_in_a_cookie_scripts_cannot_read(): void
    {
        $first = $this->browser->get('/login.php');
        $before = $this->browser->cookie('PHPSESSID');
        self::assertNotNull($before);
        self::assertStringContainsStringIgnoringCase('HttpOnly', (string) $first->header('Set-Cookie'));
        self::assertStringContainsStringIgnoringCase('SameSite=Lax', (string) $first->header('Set-Cookie'));

        $this->browser->signIn();
        self::assertNotSame($before, $this->browser->cookie('PHPSESSID'), 'The session number of the visitor is kept after signing in');

        // Whoever knew the old number is not signed in with it.
        $stranger = new Browser(Target::url());
        $stranger->setCookie('PHPSESSID', $before);
        self::assertSame(302, $stranger->get('/customers.php')->status);
    }

    private function storedPassword(): string
    {
        return (string) $this->db->query("SELECT password FROM users WHERE login = 'admin'")->fetchColumn();
    }
}
