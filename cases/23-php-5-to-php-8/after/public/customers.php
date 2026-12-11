<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

use Shop\Auth;
use Shop\Database;
use Shop\Page;

Auth::requireLogin();

$errors = [];
$name = Page::field($_POST, 'name');
$city = Page::field($_POST, 'city');
$email = Page::field($_POST, 'email');
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    if ($name === '') $errors[] = 'Name is required';
    if (!preg_match('/^[a-z0-9._-]+@[a-z0-9.-]+\.[a-z]{2,}$/i', $email)) $errors[] = 'E-mail address is not valid';
    if ($errors === []) {
        try {
            Database::connection()
                ->prepare('INSERT INTO customers (name, city, email) VALUES (?, ?, ?)')
                ->execute([$name, $city, $email]);
            header('Location: customers.php');
            exit;
        } catch (PDOException $e) {
            // The old code looked at the return value of mysql_query(). The drivers of PHP 8 throw.
            if (!Database::isDuplicateKey($e)) throw $e;
            $errors[] = 'This e-mail address is already registered';
        }
    }
}

$search = Page::field($_GET, 'q');
if ($search !== '') {
    $pattern = '%' . addcslashes($search, '%_\\') . '%';
    $customers = Database::all('SELECT id, name, city, email FROM customers WHERE name LIKE ? ORDER BY name', [$pattern]);
} else {
    $customers = Database::all('SELECT id, name, city, email FROM customers ORDER BY name');
}

Page::header('Customers');
Page::errors($errors);
?>
<form method="get" action="customers.php">
  <p>Search <input type="text" name="q" value="<?= Page::h($search) ?>"> <input type="submit" value="Search"></p>
</form>
<table id="customers">
  <tr><th>No.</th><th>Name</th><th>City</th><th>E-mail</th></tr>
<?php foreach ($customers as $row) { ?>
  <tr><td><?= Page::h($row['id']) ?></td><td class="name"><?= Page::h($row['name']) ?></td><td><?= Page::h($row['city']) ?></td><td><?= Page::h($row['email']) ?></td></tr>
<?php } ?>
</table>
<p id="count"><?= count($customers) ?> customers</p>
<h2>New customer</h2>
<form method="post" action="customers.php">
  <p>Name <input type="text" name="name" value="<?= Page::h($name) ?>"></p>
  <p>City <input type="text" name="city" value="<?= Page::h($city) ?>"></p>
  <p>E-mail <input type="text" name="email" value="<?= Page::h($email) ?>"></p>
  <p><input type="submit" value="Save"></p>
</form>
<?php Page::footer(); ?>
