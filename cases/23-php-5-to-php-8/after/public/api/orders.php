<?php
declare(strict_types=1);
// Read every night by the accounting import. Its parser was written against the output of PHP 5:
// numbers of the database as strings, amounts as 249, 4.9 and 3.93. The scenario compares byte for byte.
require __DIR__ . '/../../src/bootstrap.php';

use Shop\Database;
use Shop\Money;
use Shop\Page;

if (!hash_equals(Database::env('API_KEY'), Page::field($_GET, 'key'))) {
    http_response_code(403);
    exit('Forbidden');
}

$day = DateTimeImmutable::createFromFormat('!Y-m-d', Page::field($_GET, 'day'));
$orders = $day === false ? [] : Database::all(
    'SELECT o.id, o.created, o.net, o.vat, o.shipping, o.total, c.id AS customer_id, c.name'
    . ' FROM orders o JOIN customers c ON c.id = o.customer_id WHERE o.created >= ? AND o.created < ? ORDER BY o.id',
    [$day->format('Y-m-d'), $day->modify('+1 day')->format('Y-m-d')]);

$out = [];
foreach ($orders as $order) {
    $lines = [];
    foreach (Database::all('SELECT p.sku, l.qty, l.price FROM order_lines l JOIN products p ON p.id = l.product_id'
        . ' WHERE l.order_id = ? ORDER BY l.id', [$order['id']]) as $line) {
        $lines[] = [
            'sku' => $line['sku'],
            'qty' => (string) $line['qty'],          // PDO returns an int; the old extension returned text
            'amount' => Money::forJson((int) $line['qty'] * Money::fromDecimal($line['price'])),
        ];
    }
    $out[] = [
        'id' => (string) $order['id'],
        'created' => $order['created'],
        'customer' => ['id' => (string) $order['customer_id'], 'name' => $order['name']],
        'goods' => Money::forJson(Money::fromDecimal($order['net']) + Money::fromDecimal($order['vat'])),
        'shipping' => Money::forJson(Money::fromDecimal($order['shipping'])),
        'total' => Money::forJson(Money::fromDecimal($order['total'])),
        'lines' => $lines,
    ];
}

header('Content-Type: application/json');
echo json_encode($out, JSON_THROW_ON_ERROR);
