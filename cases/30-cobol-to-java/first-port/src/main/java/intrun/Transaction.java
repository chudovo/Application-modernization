package intrun;

import java.nio.charset.StandardCharsets;

/** TXNREC: one transaction of the period, 40 bytes. */
final class Transaction {
    static final int LENGTH = 40;

    final byte[] record;
    final String accountNo;
    final String valueDate;
    final String amount;

    Transaction(byte[] rec) {
        record = rec;
        String text = new String(rec, StandardCharsets.ISO_8859_1);
        accountNo = text.substring(0, 10);
        valueDate = text.substring(10, 18);
        amount = text.substring(18, 27);
    }
}
