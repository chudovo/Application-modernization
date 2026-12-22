package intrun;

import java.math.BigDecimal;

/**
 * TXNREC, one transaction of the period: 40 bytes.
 *
 *   TXN-ACCT-NO     X(10)        0
 *   TXN-VALUE-DATE  9(8)        10
 *   TXN-AMOUNT      S9(7)V99    18   zoned, the sign on the last digit
 *   TXN-CODE        X(2)        27
 *   TXN-TEXT        X(11)       29
 */
final class TransactionRecord {
    static final int LENGTH = 40;

    final byte[] bytes;
    private final HostFormat format;

    TransactionRecord(byte[] bytes, HostFormat format) {
        this.bytes = bytes;
        this.format = format;
    }

    String accountNo() { return format.text(bytes, 0, 10); }

    boolean valueDateIsNumeric() { return format.isNumeric(bytes, 10, 8); }
    int valueDate() { return format.zoned(bytes, 10, 8, 0).intValue(); }

    boolean amountIsNumeric() { return format.isSignedNumeric(bytes, 18, 9); }
    BigDecimal amount() { return format.zoned(bytes, 18, 9, 2); }
}
