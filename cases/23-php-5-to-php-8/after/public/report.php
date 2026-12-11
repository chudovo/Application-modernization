<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

use Shop\Auth;
use Shop\Database;
use Shop\Money;
use Shop\Page;

Auth::requireLogin();

$typed = Page::field($_GET, 'day');
$day = $typed === '' ? new DateTimeImmutable('today') : DateTimeImmutable::createFromFormat('!Y-m-d', $typed);
if ($day === false || ($typed !== '' && $day->format('Y-m-d') !== $typed)) {
    Page::notFound('Report', 'Not a valid day');
}

$row = Database::one('SELECT COUNT(*) AS orders, SUM(total) AS total FROM orders WHERE created >= ? AND created < ?',
    [$day->format('Y-m-d'), $day->modify('+1 day')->format('Y-m-d')]);
$orders = (int) $row['orders'];
$total = Money::fromDecimal($row['total']);
// The old page divided by zero on a day without orders. PHP 5 turned that into false and printed 0,00; PHP 8 throws.
$average = $orders === 0 ? 0 : Money::divideHalfUp($total, $orders);

Page::header('Report for ' . $day->format('Y-m-d'));
?>
<table id="report">
  <tr><th>Orders</th><td id="orders"><?= $orders ?></td></tr>
  <tr><th>Turnover</th><td id="turnover"><?= Money::format($total) ?></td></tr>
  <tr><th>Average order</th><td id="average"><?= Money::format($average) ?></td></tr>
</table>
<?php Page::footer(); ?>
