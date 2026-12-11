<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

use Shop\Auth;
use Shop\Page;

$errors = [];
$login = Page::field($_POST, 'login');
if ($_SERVER['REQUEST_METHOD'] === 'POST') {
    $password = is_string($_POST['password'] ?? null) ? $_POST['password'] : '';
    if (Auth::signIn($login, $password)) {
        header('Location: customers.php');
        exit;
    }
    $errors[] = 'Wrong login or password';
}

Page::header('Sign in');
Page::errors($errors);
?>
<form method="post" action="login.php">
  <p>Login <input type="text" name="login" value="<?= Page::h($login) ?>"></p>
  <p>Password <input type="password" name="password"></p>
  <p><input type="submit" value="Sign in"></p>
</form>
<?php Page::footer(); ?>
