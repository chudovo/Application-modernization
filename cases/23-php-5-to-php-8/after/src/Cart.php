<?php
declare(strict_types=1);

namespace Shop;

final class Cart
{
    public const SHIPPING = 490;          // flat rate, cents
    public const FREE_FROM = 10000;       // net value from which shipping is free, cents

    /** @var list<array{product_id: int, qty: int, price: int, vat_percent: int}> */
    private array $lines = [];

    /**
     * @param array{id: int, price: string, vat_percent: int} $product a row of the products table
     * @param string $typed the quantity field as it was sent
     * @return string|null what is wrong with the quantity, if anything
     */
    public function add(array $product, string $typed): ?string
    {
        $typed = trim($typed);
        // A row of the form that was left empty. The old code got there by multiplying '' by the price.
        if ($typed === '' || $typed === '0') return null;
        if (!ctype_digit($typed) || strlen($typed) > 6) return 'Quantity must be a whole number';

        $this->lines[] = [
            'product_id' => (int) $product['id'],
            'qty' => (int) $typed,
            'price' => Money::fromDecimal($product['price']),
            'vat_percent' => (int) $product['vat_percent'],
        ];
        return null;
    }

    public function isEmpty(): bool
    {
        return $this->lines === [];
    }

    /** @return list<array{product_id: int, qty: int, price: int, vat_percent: int}> */
    public function lines(): array
    {
        return $this->lines;
    }

    /** @return array{net: int, vat: int, shipping: int, total: int} cents */
    public function totals(int $discountPercent): array
    {
        $net = 0;
        $gross = 0;
        foreach ($this->lines as $line) {
            $lineNet = Money::afterDiscount($line['qty'] * $line['price'], $discountPercent);
            $net += $lineNet;
            $gross += Money::gross($lineNet, $line['vat_percent']);
        }
        $shipping = $net >= self::FREE_FROM ? 0 : self::SHIPPING;
        return ['net' => $net, 'vat' => $gross - $net, 'shipping' => $shipping, 'total' => $gross + $shipping];
    }
}
