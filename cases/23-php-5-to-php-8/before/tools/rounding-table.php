<?php
// Prints what the two round() calls of cart.php return on this PHP, for every amount from 0.01 to 300.00.
// Run on PHP 5.6 it gives the amounts the shop has been invoicing. tests/RoundingTest.php compares.
foreach (array(0, 3, 5, 10, 15) as $discount) {
    for ($cents = 1; $cents <= 30000; $cents++) {
        $net = $cents / 100;
        $line_net = round($net * (100 - $discount) / 100, 2);
        echo $cents, ' ', $discount, ' ', number_format($line_net, 2, '.', '');
        foreach (array(7, 19) as $vat) {
            echo ' ', number_format(round($line_net * (1 + $vat / 100), 2), 2, '.', '');
        }
        echo "\n";
    }
}
