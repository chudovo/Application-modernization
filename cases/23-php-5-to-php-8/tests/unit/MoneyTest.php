<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;
use Shop\Cart;
use Shop\Money;

/** The rules of the shop, without a web server and without a database. */
final class MoneyTest extends TestCase
{
    public function test_a_decimal_of_the_database_becomes_cents(): void
    {
        self::assertSame(24900, Money::fromDecimal('249.00'));
        self::assertSame(110, Money::fromDecimal('1.1'));
        self::assertSame(5, Money::fromDecimal('0.05'));
        self::assertSame(-490, Money::fromDecimal('-4.90'));
        self::assertSame(0, Money::fromDecimal(null));
        self::assertSame(199900, Money::fromDecimal('1999'));
    }

    public function test_text_that_is_not_an_amount_is_an_error_and_not_zero(): void
    {
        $this->expectException(InvalidArgumentException::class);
        Money::fromDecimal('12,50');
    }

    public function test_cents_become_a_decimal_for_the_database(): void
    {
        self::assertSame('249.00', Money::toDecimal(24900));
        self::assertSame('0.05', Money::toDecimal(5));
        self::assertSame('-4.90', Money::toDecimal(-490));
    }

    public function test_amounts_are_printed_the_german_way(): void
    {
        self::assertSame('1.567,15', Money::format(156715));
        self::assertSame('0,00', Money::format(0));
        self::assertSame('0,05', Money::format(5));
        self::assertSame('1.234.567,00', Money::format(123456700));
        self::assertSame('-4,90', Money::format(-490));
    }

    public function test_half_a_cent_goes_up(): void
    {
        self::assertSame(298, Money::gross(250, 19));        // 2.975
        self::assertSame(107, Money::gross(100, 7));
        self::assertSame(26668, Money::gross(22410, 19));    // 266.679
        self::assertSame(22410, Money::afterDiscount(24900, 10));
        self::assertSame(15257, Money::divideHalfUp(30514, 2));
        self::assertSame(2, Money::divideHalfUp(3, 2));
    }

    public function test_json_numbers_look_as_php_5_printed_them(): void
    {
        self::assertSame('[249,4.9,3.93,0,3.3]', json_encode(array_map([Money::class, 'forJson'], [24900, 490, 393, 0, 330])));
    }

    public function test_a_cart_ignores_empty_rows_and_refuses_what_is_not_a_number(): void
    {
        $pump = ['id' => 5, 'price' => '249.00', 'vat_percent' => 19];
        $cart = new Cart();
        self::assertNull($cart->add($pump, ''));
        self::assertNull($cart->add($pump, ' 0 '));
        self::assertTrue($cart->isEmpty());
        self::assertSame('Quantity must be a whole number', $cart->add($pump, '2 Stk'));
        self::assertSame('Quantity must be a whole number', $cart->add($pump, '-1'));
        self::assertSame('Quantity must be a whole number', $cart->add($pump, '2.5'));
        self::assertTrue($cart->isEmpty());
        self::assertNull($cart->add($pump, '2'));
        self::assertCount(1, $cart->lines());
    }

    public function test_totals_of_a_cart(): void
    {
        $cart = new Cart();
        $cart->add(['id' => 5, 'price' => '249.00', 'vat_percent' => 19], '1');
        $cart->add(['id' => 4, 'price' => '40.00', 'vat_percent' => 7], '2');
        self::assertSame(['net' => 32900, 'vat' => 5291, 'shipping' => 0, 'total' => 38191], $cart->totals(0));
        self::assertSame(['net' => 29610, 'vat' => 4762, 'shipping' => 0, 'total' => 34372], $cart->totals(10));
    }

    public function test_shipping_is_charged_below_100_euros_net(): void
    {
        $cart = new Cart();
        $cart->add(['id' => 2, 'price' => '12.50', 'vat_percent' => 19], '2');
        self::assertSame(['net' => 2500, 'vat' => 475, 'shipping' => 490, 'total' => 3465], $cart->totals(0));
        $cart->add(['id' => 2, 'price' => '12.50', 'vat_percent' => 19], '6');
        self::assertSame(0, $cart->totals(0)['shipping']);
        self::assertSame(490, $cart->totals(1)['shipping']);
    }
}
