<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

use Shop\Auth;
use Shop\Database;
use Shop\Money;
use Shop\Page;

Auth::requireLogin();

// The old page put $_GET['id'] into the statement as it came.
$id = Page::field($_GET, 'id');
$order = ctype_digit($id) && strlen($id) <= 9
    ? Database::one('SELECT o.id, o.created, o.discount_percent, o.net, o.vat, o.shipping, o.total, c.name, c.city'
        . ' FROM orders o JOIN customers c ON c.id = o.customer_id WHERE o.id = ?', [(int) $id])
    : null;
if ($order === null) Page::notFound('Order', 'Order not found');

$lines = Database::all('SELECT p.sku, p.name, l.qty, l.price FROM order_lines l JOIN products p ON p.id = l.product_id'
    . ' WHERE l.order_id = ? ORDER BY p.sku, l.id', [$order['id']]);

Page::header('Order ' . $order['id']);
?>
<p id="customer"><?= Page::h($order['name']) ?>, <?= Page::h($order['city']) ?></p>
<table id="lines">
  <tr><th>Article</th><th>Name</th><th>Quantity</th><th>Price</th><th>Amount</th></tr>
<?php foreach ($lines as $line) { $price = Money::fromDecimal($line['price']); ?>
  <tr><td><?= Page::h($line['sku']) ?></td><td><?= Page::h($line['name']) ?></td><td><?= Page::h($line['qty']) ?></td><td><?= Money::format($price) ?></td><td><?= Money::format((int) $line['qty'] * $price) ?></td></tr>
<?php } ?>
</table>
<table id="totals">
  <tr><th>Discount</th><td id="discount"><?= Page::h($order['discount_percent']) ?> %</td></tr>
  <tr><th>Net</th><td id="net"><?= Money::format(Money::fromDecimal($order['net'])) ?></td></tr>
  <tr><th>VAT</th><td id="vat"><?= Money::format(Money::fromDecimal($order['vat'])) ?></td></tr>
  <tr><th>Shipping</th><td id="shipping"><?= Money::format(Money::fromDecimal($order['shipping'])) ?></td></tr>
  <tr><th>Total</th><td id="total"><?= Money::format(Money::fromDecimal($order['total'])) ?></td></tr>
</table>
<?php Page::footer(); ?>
