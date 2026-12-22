package intrun;

import java.math.BigDecimal;
import java.nio.charset.StandardCharsets;
import java.time.LocalDate;

/** ACCTREC: one record of the account master, 80 bytes. */
final class Account {
    static final int LENGTH = 80;

    String no;
    String branch;
    String name;
    String product;
    String status;
    BigDecimal balance;
    LocalDate opened;
    LocalDate closed;      // null: the account is open
    BigDecimal interestYtd;
    BigDecimal exemptLeft;

    static Account read(byte[] rec) {
        Account a = new Account();
        a.no = text(rec, 0, 10);
        a.branch = text(rec, 10, 3);
        a.name = text(rec, 13, 30).stripTrailing();
        a.product = text(rec, 43, 3);
        a.status = text(rec, 46, 1);
        a.balance = Numbers.unpack(rec, 47, 6, 2);
        a.opened = Numbers.date(text(rec, 53, 8));
        a.closed = Numbers.date(text(rec, 61, 8));
        a.interestYtd = Numbers.unpack(rec, 69, 5, 2);
        a.exemptLeft = Numbers.unpack(rec, 74, 4, 2);
        return a;
    }

    byte[] write() {
        java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream(LENGTH);
        out.writeBytes(String.format("%-10s%-3s%-30s%-3s%-1s", no, branch, name, product, status).getBytes());
        out.writeBytes(Numbers.pack(balance, 6, 2, true));
        out.writeBytes((Numbers.date(opened) + Numbers.date(closed)).getBytes());
        out.writeBytes(Numbers.pack(interestYtd, 5, 2, true));
        out.writeBytes(Numbers.pack(exemptLeft, 4, 2, false));
        out.writeBytes("  ".getBytes());
        return out.toByteArray();
    }

    boolean isClosed() {
        return status.equals("C");
    }

    static String text(byte[] rec, int offset, int length) {
        return new String(rec, offset, length, StandardCharsets.ISO_8859_1);
    }
}
