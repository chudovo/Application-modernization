<?php
require 'config.php';
require_login();

$day = $_GET['day'];
if ($day == '') $day = date('Y-m-d');
list($year, $month, $dom) = explode('-', $day);
if (!checkdate(intval($month), intval($dom), intval($year))) {
    page_header('Report');
    echo '<p class="errors">Not a valid day</p>';
    page_footer();
    exit;
}
$day = sprintf('%04d-%02d-%02d', $year, $month, $dom);

$result = mysqli_query($link, "SELECT COUNT(*) AS orders, SUM(total) AS total FROM orders"
    . " WHERE created >= '$day' AND created < DATE_ADD('$day', INTERVAL 1 DAY)") or die(mysqli_error($link));
$row = mysqli_fetch_assoc($result);
$average = $row['total'] / $row['orders'];

page_header('Report for ' . $day);
?>
<table id="report">
  <tr><th>Orders</th><td id="orders"><?php echo $row['orders']; ?></td></tr>
  <tr><th>Turnover</th><td id="turnover"><?php echo money($row['total']); ?></td></tr>
  <tr><th>Average order</th><td id="average"><?php echo money($average); ?></td></tr>
</table>
<?php page_footer(); ?>
