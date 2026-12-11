<?php
require 'config.php';

$errors = array();
if ($_SERVER['REQUEST_METHOD'] == 'POST') {
    $result = mysqli_query($link, 'SELECT id, login FROM users WHERE login = ' . q($_POST['login'])
        . ' AND password = ' . q(md5($_POST['password'])));
    if ($user = mysqli_fetch_assoc($result)) {
        $_SESSION['user_id'] = $user['id'];
        $_SESSION['login'] = $user['login'];
        header('Location: customers.php');
        exit;
    }
    $errors[] = 'Wrong login or password';
}

page_header('Sign in');
show_errors($errors);
?>
<form method="post" action="login.php">
  <p>Login <input type="text" name="login" value="<?php echo h($_POST['login']); ?>"></p>
  <p>Password <input type="password" name="password"></p>
  <p><input type="submit" value="Sign in"></p>
</form>
<?php page_footer(); ?>
