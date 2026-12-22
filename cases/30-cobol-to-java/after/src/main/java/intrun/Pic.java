package intrun;

import java.math.BigDecimal;
import java.math.RoundingMode;

/**
 * The PICTURE of a numeric field. In COBOL a value is fitted to its field every time it is stored:
 * digits behind the last decimal place are cut off, digits in front of the first place are cut off as well,
 * and a field without S loses the sign. None of that is an error in the old program, and all of it is in the
 * files it wrote for thirty years. Every number this program keeps goes through store() or storeRounded().
 */
record Pic(int integerDigits, int scale, boolean signed) {

    /** PIC S9(n)V9(m). */
    static Pic signed(int integerDigits, int scale) {
        return new Pic(integerDigits, scale, true);
    }

    /** PIC 9(n)V9(m). */
    static Pic unsigned(int integerDigits, int scale) {
        return new Pic(integerDigits, scale, false);
    }

    int digits() {
        return integerDigits + scale;
    }

    /** MOVE, or COMPUTE without ROUNDED. */
    BigDecimal store(BigDecimal value) {
        return fit(value.setScale(scale, RoundingMode.DOWN));
    }

    /** COMPUTE ... ROUNDED: half a unit goes away from zero. */
    BigDecimal storeRounded(BigDecimal value) {
        return fit(value.setScale(scale, RoundingMode.HALF_UP));
    }

    private BigDecimal fit(BigDecimal value) {
        BigDecimal fitted = value.remainder(BigDecimal.TEN.pow(integerDigits));
        return signed ? fitted : fitted.abs();
    }
}
