package intrun;

import java.math.BigDecimal;
import java.text.DecimalFormat;
import java.text.DecimalFormatSymbols;
import java.util.Locale;

/** The two edited pictures of the protocol, with DECIMAL-POINT IS COMMA. */
final class Edited {
    private static final DecimalFormatSymbols SYMBOLS = DecimalFormatSymbols.getInstance(Locale.GERMANY);

    /** PIC Z.ZZZ.ZZ9 */
    static String count(BigDecimal value) {
        return String.format("%9s", new DecimalFormat("#,##0", SYMBOLS).format(value));
    }

    /** PIC ZZ.ZZZ.ZZZ.ZZ9,99- : the sign stands behind the number, and a positive number has a blank there. */
    static String amount(BigDecimal value) {
        return String.format("%17s", new DecimalFormat("#,##0.00", SYMBOLS).format(value.abs()))
                + (value.signum() < 0 ? "-" : " ");
    }
}
