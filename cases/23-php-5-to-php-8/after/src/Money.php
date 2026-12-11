<?php
declare(strict_types=1);

namespace Shop;

/**
 * Amounts are whole cents. The old code multiplied floats and called round(), and what round() returns
 * for a value like 2.50 * 1.19 depends on the PHP version: 2.98 up to PHP 8.3, 2.97 from PHP 8.4.
 * The integer arithmetic below gives what PHP 5.6 gave; tests/RoundingTest.php compares all of it.
 */
final class Money
{
    /** "249.00" as MySQL returns a DECIMAL(10,2), or null for the SUM() of no rows. */
    public static function fromDecimal(?string $decimal): int
    {
        if ($decimal === null) return 0;
        if (!preg_match('/^(-?)(\d+)(?:\.(\d{1,2}))?$/', $decimal, $m)) {
            throw new \InvalidArgumentException("Not an amount: '$decimal'");
        }
        $cents = (int) $m[2] * 100 + (int) str_pad($m[3] ?? '', 2, '0');
        return $m[1] === '-' ? -$cents : $cents;
    }

    public static function toDecimal(int $cents): string
    {
        return sprintf('%s%d.%02d', $cents < 0 ? '-' : '', intdiv(abs($cents), 100), abs($cents) % 100);
    }

    /** 156715 => "1.567,15" */
    public static function format(int $cents): string
    {
        return ($cents < 0 ? '-' : '') . number_format(intdiv(abs($cents), 100), 0, ',', '.') . ',' . sprintf('%02d', abs($cents) % 100);
    }

    public static function afterDiscount(int $cents, int $percent): int
    {
        return self::divideHalfUp($cents * (100 - $percent), 100);
    }

    public static function gross(int $netCents, int $vatPercent): int
    {
        return self::divideHalfUp($netCents * (100 + $vatPercent), 100);
    }

    /** For amounts that are not negative. */
    public static function divideHalfUp(int $numerator, int $denominator): int
    {
        return intdiv(2 * $numerator + $denominator, 2 * $denominator);
    }

    /**
     * The number as the accounting import has always received it: 249, 4.9, 3.93.
     * json_encode() of PHP 5.6 printed 14 significant digits. From PHP 7.1 it prints as many as it takes to
     * read the same float back, so the result of 3 * 1.10 comes out as 3.3000000000000003.
     * Cents divided by 100 are the float nearest to the amount, and that one is printed as 3.3.
     */
    public static function forJson(int $cents): int|float
    {
        return $cents / 100;
    }
}
