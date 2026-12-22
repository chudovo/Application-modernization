package intrun;

import java.math.BigDecimal;
import java.math.BigInteger;
import java.time.LocalDate;
import java.time.format.DateTimeFormatter;

/** The number formats of the host files: COMP-3, zoned with the sign on the last digit, dates as 8 digits. */
final class Numbers {
    private static final String POSITIVE = "{ABCDEFGHI";
    private static final String NEGATIVE = "}JKLMNOPQR";

    /** COMP-3: two digits to a byte, the sign in the last half byte (D is negative). */
    static BigDecimal unpack(byte[] rec, int offset, int length, int scale) {
        StringBuilder digits = new StringBuilder();
        for (int i = offset; i < offset + length; i++) {
            digits.append((rec[i] >> 4) & 0x0F);
            if (i < offset + length - 1) digits.append(rec[i] & 0x0F);
        }
        BigInteger n = new BigInteger(digits.toString());
        boolean negative = (rec[offset + length - 1] & 0x0F) == 0x0D;
        return new BigDecimal(negative ? n.negate() : n, scale);
    }

    static byte[] pack(BigDecimal value, int length, int scale, boolean signed) {
        String digits = value.abs().movePointRight(scale).toBigIntegerExact().toString();
        digits = "0".repeat(length * 2 - 1 - digits.length()) + digits;
        byte[] out = new byte[length];
        for (int i = 0; i < length - 1; i++) {
            out[i] = (byte) ((digits.charAt(2 * i) - '0') << 4 | (digits.charAt(2 * i + 1) - '0'));
        }
        int sign = !signed ? 0x0F : value.signum() < 0 ? 0x0D : 0x0C;
        out[length - 1] = (byte) ((digits.charAt(2 * length - 2) - '0') << 4 | sign);
        return out;
    }

    static boolean isZoned(String field) {
        for (int i = 0; i < field.length() - 1; i++) {
            if (!Character.isDigit(field.charAt(i))) return false;
        }
        char last = field.charAt(field.length() - 1);
        return Character.isDigit(last) || POSITIVE.indexOf(last) >= 0 || NEGATIVE.indexOf(last) >= 0;
    }

    static BigDecimal unzone(String field, int scale) {
        char last = field.charAt(field.length() - 1);
        String head = field.substring(0, field.length() - 1);
        if (NEGATIVE.indexOf(last) >= 0) return new BigDecimal(new BigInteger(head + NEGATIVE.indexOf(last)).negate(), scale);
        if (POSITIVE.indexOf(last) >= 0) return new BigDecimal(new BigInteger(head + POSITIVE.indexOf(last)), scale);
        return new BigDecimal(new BigInteger(field), scale);
    }

    static String zone(BigDecimal value, int digits, int scale) {
        String s = value.abs().movePointRight(scale).toBigIntegerExact().toString();
        s = "0".repeat(digits - s.length()) + s;
        int last = s.charAt(digits - 1) - '0';
        return s.substring(0, digits - 1) + (value.signum() < 0 ? NEGATIVE : POSITIVE).charAt(last);
    }

    static boolean isDigits(String field) {
        return field.chars().allMatch(Character::isDigit);
    }

    /** A date of the host, YYYYMMDD. Eight zeros: no date. */
    static LocalDate date(String field) {
        return field.equals("00000000") ? null : LocalDate.parse(field, DateTimeFormatter.BASIC_ISO_DATE);
    }

    static String date(LocalDate date) {
        return date == null ? "00000000" : date.format(DateTimeFormatter.BASIC_ISO_DATE);
    }
}
