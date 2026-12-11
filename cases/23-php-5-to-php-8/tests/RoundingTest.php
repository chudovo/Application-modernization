<?php
declare(strict_types=1);

use PHPUnit\Framework\TestCase;
use Shop\Money;

/**
 * before/tools/rounding-table.php, run on PHP 5.6, prints what the two round() calls of the old cart return
 * for every amount from 0.01 to 300.00, five discounts and both VAT rates. The integer arithmetic of the
 * finished version has to give the same cents in every row. The same table from PHP 8.5 shows what a port
 * that keeps round() would invoice.
 *
 *   docker compose exec -T before php < before/tools/rounding-table.php > tests/rounding-php56.txt
 *   docker compose exec -T first-port php < before/tools/rounding-table.php > tests/rounding-php85.txt
 */
final class RoundingTest extends TestCase
{
    public function test_integer_cents_give_what_php_5_6_gave(): void
    {
        $rows = 0;
        foreach ($this->table('rounding-php56.txt') as [$cents, $discount, $net, $gross7, $gross19]) {
            $lineNet = Money::afterDiscount((int) $cents, (int) $discount);
            $actual = [Money::toDecimal($lineNet), Money::toDecimal(Money::gross($lineNet, 7)), Money::toDecimal(Money::gross($lineNet, 19))];
            if ($actual !== [$net, $gross7, $gross19]) {
                self::fail("$cents cents, $discount %: PHP 5.6 gave $net / $gross7 / $gross19, Money gives " . implode(' / ', $actual));
            }
            $rows++;
        }
        self::assertSame(150000, $rows);
        echo "\nRESULT rounding: $rows combinations of amount and discount, 2 VAT rates each, integer cents equal PHP 5.6 in all of them\n";
    }

    public function test_round_of_php_8_5_gives_other_amounts(): void
    {
        $old = iterator_to_array($this->table('rounding-php56.txt'), false);
        $new = iterator_to_array($this->table('rounding-php85.txt'), false);
        self::assertCount(count($old), $new);
        $values = 0; $different = 0; $rowsDifferent = 0; $example = null;
        foreach ($old as $i => $row) {
            $rowDiffers = false;
            foreach ([2, 3, 4] as $column) {
                $values++;
                if ($row[$column] !== $new[$i][$column]) {
                    $different++;
                    $rowDiffers = true;
                    $example ??= sprintf('%s after %d %% discount: column %d is %s on PHP 5.6 and %s on PHP 8.5',
                        Money::toDecimal((int) $row[0]), $row[1], $column - 1, $row[$column], $new[$i][$column]);
                }
            }
            if ($rowDiffers) $rowsDifferent++;
        }
        echo "\nRESULT round(): $different of $values rounded amounts differ between PHP 5.6 and PHP 8.5, in $rowsDifferent of " . count($old) . " rows; first: $example\n";
        self::assertGreaterThan(0, $different, 'round() of this PHP agrees with PHP 5.6 everywhere; the README says otherwise');
    }

    private function table(string $file): Generator
    {
        $path = __DIR__ . '/' . $file;
        if (!is_file($path)) self::markTestSkipped("$file is missing; see the comment at the top of this file");
        foreach (new SplFileObject($path) as $line) {
            if (trim((string) $line) !== '') yield explode(' ', trim((string) $line));
        }
    }
}
