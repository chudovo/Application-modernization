<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

use Shop\Auth;
use Shop\Cart;
use Shop\Database;
use Shop\Money;
use Shop\Page;

Auth::requireLogin();

$errors = [];
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    $customerId = (int) Page::field($_POST, 'customer_id');
    if (Database::one('SELECT id FROM customers WHERE id = ?', [$customerId]) === null) $errors[] = 'Choose a customer';

    // The old test was `$discount == 0`, which was true for an empty field up to PHP 7 and is false in PHP 8.
    // It was also true for 'abc'. An empty field still means no discount; 'abc' is now an error.
    $typed = Page::field($_POST, 'discount');
    $discount = 0;
    if ($typed !== '' && $typed !== '0') {
        if (ctype_digit($typed) && strlen($typed) <= 2 && (int) $typed >= 1 && (int) $typed <= 50) {
            $discount = (int) $typed;
        } else {
            $errors[] = 'Discount must be a whole number between 1 and 50';
        }
    }

    // After the last row of the form is removed the browser sends no sku field at all.
    $skus = Page::listField($_POST, 'sku');
    $quantities = Page::listField($_POST, 'qty');
    if ($skus === []) $errors[] = 'Add at least one line';

    $cart = new Cart();
    foreach ($skus as $i => $sku) {
        $sku = trim($sku);
        if ($sku === '') continue;
        $product = Database::one('SELECT id, price, vat_percent FROM products WHERE sku = ?', [$sku]);
        if ($product === null) {
            $errors[] = 'Unknown article ' . $sku;
            continue;
        }
        $problem = $cart->add($product, $quantities[$i] ?? '');
        if ($problem !== null) $errors[] = "$problem ($sku)";
    }
    if ($errors === [] && $cart->isEmpty()) $errors[] = 'Add at least one line';

    if ($errors === []) {
        $totals = $cart->totals($discount);
        $db = Database::connection();
        // The old code wrote the order and its lines one statement at a time, with nothing around them.
        $db->beginTransaction();
        $db->prepare('INSERT INTO orders (customer_id, created, discount_percent, net, vat, shipping, total) VALUES (?, NOW(), ?, ?, ?, ?, ?)')
           ->execute([$customerId, $discount, Money::toDecimal($totals['net']), Money::toDecimal($totals['vat']),
                      Money::toDecimal($totals['shipping']), Money::toDecimal($totals['total'])]);
        $orderId = (int) $db->lastInsertId();
        $insert = $db->prepare('INSERT INTO order_lines (order_id, product_id, qty, price) VALUES (?, ?, ?, ?)');
        foreach ($cart->lines() as $line) {
            $insert->execute([$orderId, $line['product_id'], $line['qty'], Money::toDecimal($line['price'])]);
        }
        $db->commit();
        header('Location: order.php?id=' . $orderId);
        exit;
    }
}

$customers = Database::all('SELECT id, name FROM customers ORDER BY name');
Page::header('New order');
Page::errors($errors);
?>
<form method="post" action="order_new.php">
  <p>Customer <select name="customer_id">
<?php foreach ($customers as $row) { ?>
    <option value="<?= Page::h($row['id']) ?>"><?= Page::h($row['name']) ?></option>
<?php } ?>
  </select></p>
  <p>Discount, % <input type="text" name="discount" size="3"></p>
  <table>
    <tr><th>Article</th><th>Quantity</th></tr>
<?php for ($i = 0; $i < 5; $i++) { ?>
    <tr><td><input type="text" name="sku[]"></td><td><input type="text" name="qty[]" size="4"></td></tr>
<?php } ?>
  </table>
  <p><input type="submit" value="Save order"></p>
</form>
<?php Page::footer(); ?>
