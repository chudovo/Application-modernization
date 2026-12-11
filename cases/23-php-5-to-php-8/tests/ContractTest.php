<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;

/**
 * What the people in the office, and the accounting import, get from the application.
 * Every version has to pass all of it: TARGET=before, TARGET=after-step1, TARGET=after.
 */
final class ContractTest extends TestCase
{
    private const NORDWIND = 5;
    private Browser $browser;
    private PDO $db;

    protected function setUp(): void
    {
        $this->db = TestDatabase::forTarget();
        TestDatabase::reset($this->db);
        $this->browser = new Browser(Target::url());
    }

    // ---------------------------------------------------------------- signing in

    public function test01_a_page_sends_a_visitor_without_a_session_to_the_sign_in_page(): void
    {
        foreach (['/customers.php', '/order_new.php', '/order.php?id=1', '/report.php?day=2026-03-02'] as $page) {
            $response = $this->browser->get($page);
            self::assertSame(302, $response->status, $page);
            self::assertSame('login.php', $response->header('Location'), $page);
        }
    }

    public function test02_a_wrong_password_is_refused(): void
    {
        $response = $this->browser->signIn('admin', 'Werkstatt');
        self::assertSame(200, $response->status);
        self::assertSame(['Wrong login or password'], $response->errors());
        self::assertSame(302, $this->browser->get('/customers.php')->status);
    }

    public function test03_an_account_that_has_existed_for_years_signs_in_with_its_password(): void
    {
        $response = $this->browser->signIn();
        self::assertSame(302, $response->status);
        self::assertSame('customers.php', $response->header('Location'));
        $page = $this->browser->get('/customers.php');
        self::assertSame(200, $page->status);
        self::assertStringContainsString('Signed in as admin', $page->body);
    }

    public function test04_signing_out_ends_the_session(): void
    {
        $this->browser->signIn();
        self::assertSame(200, $this->browser->get('/customers.php')->status);
        self::assertSame('login.php', $this->browser->get('/logout.php')->header('Location'));
        self::assertSame(302, $this->browser->get('/customers.php')->status);
    }

    // ---------------------------------------------------------------- customers

    public function test05_names_stored_years_ago_are_shown_with_their_umlauts(): void
    {
        $this->browser->signIn();
        $page = $this->browser->get('/customers.php');
        self::assertStringContainsString('charset=utf-8', strtolower((string) $page->header('Content-Type')));
        self::assertSame(
            ['Ärztehaus Nord', 'Bäckerei Schön', 'Müller GmbH', 'Nordwind Logistik', 'Zander KG'],
            $page->xpath("//td[@class='name']")
        );
        self::assertSame('5 customers', $page->text('count'));
    }

    public function test06_search_finds_a_name_by_a_part_that_has_an_umlaut(): void
    {
        $this->browser->signIn();
        $page = $this->browser->get('/customers.php?q=' . rawurlencode('Mül'));
        self::assertSame(['Müller GmbH'], $page->xpath("//td[@class='name']"));
    }

    public function test07_search_does_not_care_about_upper_and_lower_case(): void
    {
        $this->browser->signIn();
        $page = $this->browser->get('/customers.php?q=zander');
        self::assertSame(['Zander KG'], $page->xpath("//td[@class='name']"));
    }

    public function test08_a_new_customer_is_stored_and_shown_as_typed(): void
    {
        $this->browser->signIn();
        $response = $this->browser->post('/customers.php', [
            'name' => "O'Brien & Söhne <Export>", 'city' => 'Düsseldorf', 'email' => 'office@obrien.example',
        ]);
        self::assertSame(302, $response->status);
        $page = $this->browser->get('/customers.php?q=' . rawurlencode("O'Brien"));
        self::assertSame(["O'Brien & Söhne <Export>"], $page->xpath("//td[@class='name']"));
        self::assertStringContainsString('&amp; S', $page->body);
        self::assertStringContainsString('&lt;Export&gt;', $page->body);
        self::assertStringContainsString('Düsseldorf', $page->body);
    }

    public function test09_an_e_mail_address_that_is_already_registered_is_refused_with_a_message(): void
    {
        $this->browser->signIn();
        $response = $this->browser->post('/customers.php', [
            'name' => 'Zander Zweigstelle', 'city' => 'Potsdam', 'email' => 'info@zander.example',
        ]);
        self::assertSame(200, $response->status);
        self::assertSame(['This e-mail address is already registered'], $response->errors());
        self::assertSame('5 customers', $this->browser->get('/customers.php')->text('count'));
    }

    public function test10_a_customer_needs_a_name_and_a_valid_e_mail_address(): void
    {
        $this->browser->signIn();
        $response = $this->browser->post('/customers.php', ['name' => ' ', 'city' => 'Bonn', 'email' => 'nobody at example']);
        self::assertSame(['Name is required', 'E-mail address is not valid'], $response->errors());
        self::assertSame('5 customers', $response->text('count'));
    }

    // ---------------------------------------------------------------- orders

    public function test11_an_order_with_two_vat_rates(): void
    {
        $order = $this->placeOrder(['C-900' => '5', 'B-300' => '2'], '0');
        self::assertSame('Nordwind Logistik, Hamburg', $order->text('customer'));
        self::assertSame(
            ['B-300', 'Fachbuch Hydraulik', '2', '40,00', '80,00', 'C-900', 'Pumpe P9', '5', '249,00', '1.245,00'],
            $order->xpath("//table[@id='lines']//td")
        );
        $this->assertTotals($order, net: '1.325,00', vat: '242,15', shipping: '0,00', total: '1.567,15');
    }

    public function test12_an_order_below_100_euros_is_charged_shipping(): void
    {
        $order = $this->placeOrder(['A-200' => '2'], '0');
        $this->assertTotals($order, net: '25,00', vat: '4,75', shipping: '4,90', total: '34,65');
    }

    public function test13_a_gross_amount_that_ends_on_half_a_cent_is_rounded_up(): void
    {
        // 2.50 with 19 % VAT is 2.975.
        $order = $this->placeOrder(['A-250' => '1', 'C-900' => '1'], '0');
        $this->assertTotals($order, net: '251,50', vat: '47,79', shipping: '0,00', total: '299,29');
    }

    public function test14_a_discount_is_taken_off_every_line_before_vat(): void
    {
        $order = $this->placeOrder(['C-900' => '1', 'B-300' => '2'], '10');
        self::assertSame('10 %', $order->text('discount'));
        $this->assertTotals($order, net: '296,10', vat: '47,62', shipping: '0,00', total: '343,72');
    }

    public function test15_the_discount_field_may_be_left_empty(): void
    {
        $order = $this->placeOrder(['C-900' => '1'], '');
        self::assertSame('0 %', $order->text('discount'));
        $this->assertTotals($order, net: '249,00', vat: '47,31', shipping: '0,00', total: '296,31');
    }

    public function test16_a_discount_above_50_is_refused(): void
    {
        $this->browser->signIn();
        $response = $this->postOrder(['C-900' => '1'], '60');
        self::assertSame(['Discount must be a whole number between 1 and 50'], $response->errors());
        self::assertSame(2, $this->orderCount());
    }

    public function test17_a_line_without_a_quantity_is_left_out(): void
    {
        $order = $this->placeOrder(['C-900' => '1', 'A-200' => ''], '0');
        self::assertSame(['C-900', 'Pumpe P9', '1', '249,00', '249,00'], $order->xpath("//table[@id='lines']//td"));
        $this->assertTotals($order, net: '249,00', vat: '47,31', shipping: '0,00', total: '296,31');
    }

    public function test18_an_order_without_lines_is_refused_with_a_message(): void
    {
        $this->browser->signIn();
        // What the browser sends after every row of the form has been removed.
        $response = $this->browser->post('/order_new.php', ['customer_id' => self::NORDWIND, 'discount' => '0']);
        self::assertSame(200, $response->status);
        self::assertSame(['Add at least one line'], $response->errors());
        self::assertSame(2, $this->orderCount());
    }

    public function test19_an_unknown_article_is_named_and_nothing_is_stored(): void
    {
        $this->browser->signIn();
        $response = $this->postOrder(['C-900' => '1', 'X-1' => '3'], '0');
        self::assertSame(['Unknown article X-1'], $response->errors());
        self::assertSame(2, $this->orderCount());
    }

    public function test20_an_order_number_that_does_not_exist(): void
    {
        $this->browser->signIn();
        self::assertSame(['Order not found'], $this->browser->get('/order.php?id=999')->errors());
    }

    // ---------------------------------------------------------------- report

    public function test21_the_report_of_a_day(): void
    {
        $this->browser->signIn();
        $report = $this->browser->get('/report.php?day=2026-03-02');
        self::assertSame('2', $report->text('orders'));
        self::assertSame('305,14', $report->text('turnover'));
        self::assertSame('152,57', $report->text('average'));
    }

    public function test22_the_report_of_a_day_without_orders(): void
    {
        $this->browser->signIn();
        $report = $this->browser->get('/report.php?day=2026-03-03');
        self::assertSame(200, $report->status);
        self::assertSame('0', $report->text('orders'));
        self::assertSame('0,00', $report->text('turnover'));
        self::assertSame('0,00', $report->text('average'));
    }

    // ---------------------------------------------------------------- the accounting import

    public function test23_the_import_is_refused_without_its_key(): void
    {
        self::assertSame(403, $this->browser->get('/api/orders.php?day=2026-03-02&key=guess')->status);
        self::assertSame(403, $this->browser->get('/api/orders.php?day=2026-03-02')->status);
    }

    public function test24_the_import_gets_the_same_json_byte_for_byte(): void
    {
        $response = $this->browser->get('/api/orders.php?day=2026-03-02&key=accounting-import');
        self::assertSame(200, $response->status);
        self::assertSame(
            '[{"id":"1","created":"2026-03-02 09:15:00","customer":{"id":"3","name":"Zander KG"},'
            . '"goods":3.93,"shipping":4.9,"total":8.83,"lines":[{"sku":"A-100","qty":"3","amount":3.3}]},'
            . '{"id":"2","created":"2026-03-02 14:40:00","customer":{"id":"5","name":"Nordwind Logistik"},'
            . '"goods":296.31,"shipping":0,"total":296.31,"lines":[{"sku":"C-900","qty":"1","amount":249}]}]',
            $response->body
        );
    }

    // ---------------------------------------------------------------- helpers

    /** @param array<string, string> $lines article number => quantity as typed */
    private function postOrder(array $lines, string $discount): Response
    {
        return $this->browser->post('/order_new.php', [
            'customer_id' => self::NORDWIND,
            'discount' => $discount,
            'sku' => array_map('strval', array_keys($lines)),
            'qty' => array_values($lines),
        ]);
    }

    private function placeOrder(array $lines, string $discount): Response
    {
        $this->browser->signIn();
        $response = $this->postOrder($lines, $discount);
        self::assertSame(302, $response->status, 'The order was not accepted: ' . implode('; ', $response->errors()));
        self::assertMatchesRegularExpression('/^order\.php\?id=\d+$/', (string) $response->header('Location'));
        $order = $this->browser->get('/' . $response->header('Location'));
        self::assertSame(200, $order->status);
        return $order;
    }

    private function assertTotals(Response $order, string $net, string $vat, string $shipping, string $total): void
    {
        self::assertSame(
            ['net' => $net, 'vat' => $vat, 'shipping' => $shipping, 'total' => $total],
            ['net' => $order->text('net'), 'vat' => $order->text('vat'), 'shipping' => $order->text('shipping'), 'total' => $order->text('total')]
        );
    }

    private function orderCount(): int
    {
        return (int) $this->db->query('SELECT COUNT(*) FROM orders')->fetchColumn();
    }
}
