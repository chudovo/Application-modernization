<?php
// Read every night by the accounting import.
require '../config.php';

if ($_GET['key'] != $api_key) {
    header('HTTP/1.0 403 Forbidden');
    exit('Forbidden');
}

$day = mysqli_real_escape_string($link, $_GET['day']);
$orders = mysqli_query($link, "SELECT o.id, o.created, o.net, o.vat, o.shipping, o.total, c.id AS customer_id, c.name"
    . " FROM orders o, customers c WHERE c.id = o.customer_id"
    . " AND o.created >= '$day' AND o.created < DATE_ADD('$day', INTERVAL 1 DAY) ORDER BY o.id") or die(mysqli_error($link));

$out = array();
while ($order = mysqli_fetch_assoc($orders)) {
    $lines = array();
    $result = mysqli_query($link, 'SELECT p.sku, l.qty, l.price FROM order_lines l, products p'
        . ' WHERE p.id = l.product_id AND l.order_id = ' . $order['id'] . ' ORDER BY l.id');
    while ($line = mysqli_fetch_assoc($result)) {
        $lines[] = array('sku' => $line['sku'], 'qty' => $line['qty'], 'amount' => $line['qty'] * $line['price']);
    }
    $out[] = array(
        'id' => $order['id'],
        'created' => $order['created'],
        'customer' => array('id' => $order['customer_id'], 'name' => $order['name']),
        'goods' => $order['net'] + $order['vat'],
        'shipping' => $order['shipping'] + 0,
        'total' => $order['total'] + 0,
        'lines' => $lines,
    );
}

header('Content-Type: application/json');
echo json_encode($out);
