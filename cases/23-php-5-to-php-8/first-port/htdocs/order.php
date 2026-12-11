<?php
require 'config.php';
require_login();

$result = mysqli_query($link, 'SELECT o.id, o.created, o.discount_percent, o.net, o.vat, o.shipping, o.total, c.name, c.city'
    . ' FROM orders o, customers c WHERE c.id = o.customer_id AND o.id = ' . $_GET['id']);
$order = $result ? mysqli_fetch_assoc($result) : false;

if (!$order) {
    page_header('Order');
    echo '<p class="errors">Order not found</p>';
    page_footer();
    exit;
}

$lines = array();
$result = mysqli_query($link, 'SELECT p.sku, p.name, l.qty, l.price FROM order_lines l, products p'
    . ' WHERE p.id = l.product_id AND l.order_id = ' . $order['id']);
while ($row = mysqli_fetch_assoc($result)) $lines[] = $row;
usort($lines, function ($a, $b) { return strcmp($a["sku"], $b["sku"]); });

page_header('Order ' . $order['id']);
?>
<p id="customer"><?php echo h($order['name']); ?>, <?php echo h($order['city']); ?></p>
<table id="lines">
  <tr><th>Article</th><th>Name</th><th>Quantity</th><th>Price</th><th>Amount</th></tr>
<?php foreach ($lines as $line) { ?>
  <tr><td><?php echo h($line['sku']); ?></td><td><?php echo h($line['name']); ?></td><td><?php echo $line['qty']; ?></td><td><?php echo money($line['price']); ?></td><td><?php echo money($line['qty'] * $line['price']); ?></td></tr>
<?php } ?>
</table>
<table id="totals">
  <tr><th>Discount</th><td id="discount"><?php echo $order['discount_percent']; ?> %</td></tr>
  <tr><th>Net</th><td id="net"><?php echo money($order['net']); ?></td></tr>
  <tr><th>VAT</th><td id="vat"><?php echo money($order['vat']); ?></td></tr>
  <tr><th>Shipping</th><td id="shipping"><?php echo money($order['shipping']); ?></td></tr>
  <tr><th>Total</th><td id="total"><?php echo money($order['total']); ?></td></tr>
</table>
<?php page_footer(); ?>
