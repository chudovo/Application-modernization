<?php
require 'config.php';
require 'cart.php';
require_login();

$errors = array();
if ($_SERVER['REQUEST_METHOD'] == 'POST') {
    $customer_id = intval($_POST['customer_id']);
    $result = mysqli_query($link, 'SELECT id FROM customers WHERE id = ' . $customer_id);
    if (mysqli_num_rows($result) == 0) $errors[] = 'Choose a customer';

    $discount = $_POST['discount'];
    if ($discount == 0) {
        $discount = 0;                // the field was left empty
    } else if (!preg_match('/^[0-9]+$/', $discount) || $discount > 50) {
        $errors[] = 'Discount must be a whole number between 1 and 50';
    }

    $skus = $_POST['sku'];
    $qtys = $_POST['qty'];
    if (count($skus) == 0) $errors[] = 'Add at least one line';

    $cart = new Cart();
    for ($i = 0; $i < count($skus); $i++) {
        if (trim($skus[$i]) == '') continue;
        $result = mysqli_query($link, 'SELECT id, price, vat_percent FROM products WHERE sku = ' . q(trim($skus[$i])));
        if ($product = mysqli_fetch_assoc($result)) {
            $cart->add($product, trim($qtys[$i]));
        } else {
            $errors[] = 'Unknown article ' . trim($skus[$i]);
        }
    }
    if (count($errors) == 0 && count($cart->lines) == 0) $errors[] = 'Add at least one line';

    if (count($errors) == 0) {
        $totals = $cart->totals($discount);
        mysqli_query($link, 'INSERT INTO orders (customer_id, created, discount_percent, net, vat, shipping, total) VALUES ('
            . $customer_id . ', NOW(), ' . intval($discount) . ', ' . $totals['net'] . ', ' . $totals['vat'] . ', '
            . $totals['shipping'] . ', ' . $totals['total'] . ')') or die(mysqli_error($link));
        $order_id = mysqli_insert_id($link);
        foreach ($cart->lines as $line) {
            mysqli_query($link, 'INSERT INTO order_lines (order_id, product_id, qty, price) VALUES (' . $order_id . ', '
                . $line['product_id'] . ', ' . intval($line['qty']) . ', ' . $line['price'] . ')') or die(mysqli_error($link));
        }
        header('Location: order.php?id=' . $order_id);
        exit;
    }
}

$customers = mysqli_query($link, 'SELECT id, name FROM customers ORDER BY name');
page_header('New order');
show_errors($errors);
?>
<form method="post" action="order_new.php">
  <p>Customer <select name="customer_id">
<?php while ($row = mysqli_fetch_assoc($customers)) { ?>
    <option value="<?php echo $row['id']; ?>"><?php echo h($row['name']); ?></option>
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
<?php page_footer(); ?>
