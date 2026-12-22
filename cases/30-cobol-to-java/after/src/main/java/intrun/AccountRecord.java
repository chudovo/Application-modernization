package intrun;

import java.math.BigDecimal;

/**
 * ACCTREC, one record of the account master: 80 bytes, read and written in place.
 *
 *   ACCT-NO           X(10)                  0
 *   ACCT-BRANCH       X(3)                  10
 *   ACCT-NAME         X(30)                 13   never decoded, copied as bytes
 *   ACCT-PRODUCT      X(3)                  43
 *   ACCT-STATUS       X                     46
 *   ACCT-BALANCE      S9(9)V99 COMP-3       47
 *   ACCT-OPENED       9(8)                  53
 *   ACCT-CLOSED       9(8)                  61
 *   ACCT-INT-YTD      S9(7)V99 COMP-3       69
 *   ACCT-EXEMPT-LEFT  9(5)V99  COMP-3       74
 *   FILLER            X(2)                  78
 */
final class AccountRecord {
    static final int LENGTH = 80;
    static final Pic BALANCE = Pic.signed(9, 2);
    static final Pic INT_YTD = Pic.signed(7, 2);
    static final Pic EXEMPT_LEFT = Pic.unsigned(5, 2);

    final byte[] bytes;
    private final HostFormat format;

    AccountRecord(byte[] bytes, HostFormat format) {
        this.bytes = bytes;
        this.format = format;
    }

    String no() { return format.text(bytes, 0, 10); }
    String branch() { return format.text(bytes, 10, 3); }
    String product() { return format.text(bytes, 43, 3); }
    boolean isClosed() { return format.text(bytes, 46, 1).equals("C"); }

    BigDecimal balance() { return HostFormat.packed(bytes, 47, 6, 2); }
    void balance(BigDecimal value) { HostFormat.putPacked(bytes, 47, BALANCE, value); }

    /** The dates are numbers of eight digits and nothing more: 00000000 and 99999999 both occur. */
    int opened() { return format.zoned(bytes, 53, 8, 0).intValue(); }
    int closed() { return format.zoned(bytes, 61, 8, 0).intValue(); }

    BigDecimal interestYtd() { return HostFormat.packed(bytes, 69, 5, 2); }
    void interestYtd(BigDecimal value) { HostFormat.putPacked(bytes, 69, INT_YTD, value); }

    BigDecimal exemptLeft() { return HostFormat.packed(bytes, 74, 4, 2); }
    void exemptLeft(BigDecimal value) { HostFormat.putPacked(bytes, 74, EXEMPT_LEFT, value); }
}
