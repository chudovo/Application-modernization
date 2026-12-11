<?php
require 'config.php';
require_login();

$errors = array();
if ($_SERVER['REQUEST_METHOD'] == 'POST') {
    $name = trim($_POST['name']);
    $city = trim($_POST['city']);
    $email = trim($_POST['email']);
    if ($name == '') $errors[] = 'Name is required';
    if (!valid_email($email)) $errors[] = 'E-mail address is not valid';
    if (count($errors) == 0) {
        $ok = mysqli_query($link, 'INSERT INTO customers (name, city, email) VALUES (' . q($name) . ', ' . q($city) . ', ' . q($email) . ')');
        if (!$ok) {
            if (mysqli_errno($link) == 1062) {
                $errors[] = 'This e-mail address is already registered';
            } else {
                die(mysqli_error($link));
            }
        } else {
            header('Location: customers.php');
            exit;
        }
    }
}

$search = trim($_GET['q']);
$sql = 'SELECT id, name, city, email FROM customers';
if ($search != '') {
    $sql .= " WHERE name LIKE '%" . mysqli_real_escape_string($link, $search) . "%'";
}
$sql .= ' ORDER BY name';
$result = mysqli_query($link, $sql) or die(mysqli_error($link));

page_header('Customers');
show_errors($errors);
?>
<form method="get" action="customers.php">
  <p>Search <input type="text" name="q" value="<?php echo h($search); ?>"> <input type="submit" value="Search"></p>
</form>
<table id="customers">
  <tr><th>No.</th><th>Name</th><th>City</th><th>E-mail</th></tr>
<?php while ($row = mysqli_fetch_assoc($result)) { ?>
  <tr><td><?php echo $row['id']; ?></td><td class="name"><?php echo h($row['name']); ?></td><td><?php echo h($row['city']); ?></td><td><?php echo h($row['email']); ?></td></tr>
<?php } ?>
</table>
<p id="count"><?php echo mysqli_num_rows($result); ?> customers</p>
<h2>New customer</h2>
<form method="post" action="customers.php">
  <p>Name <input type="text" name="name" value="<?php echo h($_POST['name']); ?>"></p>
  <p>City <input type="text" name="city" value="<?php echo h($_POST['city']); ?>"></p>
  <p>E-mail <input type="text" name="email" value="<?php echo h($_POST['email']); ?>"></p>
  <p><input type="submit" value="Save"></p>
</form>
<?php page_footer(); ?>
