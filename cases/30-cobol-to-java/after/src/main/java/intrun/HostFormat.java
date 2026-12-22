package intrun;

import java.math.BigDecimal;
import java.math.BigInteger;
import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;

/**
 * How the bytes of a host file are read. Two variants, chosen by INTRUN_ENCODING:
 *
 *   EBCDIC  the files as they lie on the host: text in code page 273, zoned numbers with the sign in the
 *           upper half of the last byte (C or F positive, D negative)
 *   ASCII   the same files after a text conversion, as GnuCOBOL on Linux reads them: text in ISO-8859-1,
 *           the sign of a zoned number as the character the host byte turned into ({ A-I, } J-R)
 *
 * Packed numbers (COMP-3) are the same bytes in both. Text is never decoded to be written again: a field
 * that the run does not change is copied as bytes.
 */
enum HostFormat {
    ASCII(StandardCharsets.ISO_8859_1),
    EBCDIC(Charset.forName("IBM273"));

    private static final Charset HOST = Charset.forName("IBM273");
    private static final String POSITIVE = "{ABCDEFGHI";
    private static final String NEGATIVE = "}JKLMNOPQR";

    final Charset charset;

    HostFormat(Charset charset) {
        this.charset = charset;
    }

    static HostFormat fromEnvironment() {
        return "ebcdic".equalsIgnoreCase(System.getenv("INTRUN_ENCODING")) ? EBCDIC : ASCII;
    }

    String text(byte[] rec, int offset, int length) {
        return new String(rec, offset, length, charset);
    }

    void putText(byte[] rec, int offset, int length, String value) {
        byte[] raw = String.format("%-" + length + "s", value).getBytes(charset);
        if (raw.length != length) throw new IllegalArgumentException("does not fit " + length + " bytes: " + value);
        System.arraycopy(raw, 0, rec, offset, length);
    }

    /**
     * Compares two keys the way the host does. On the host a letter is less than a digit, and the files
     * come sorted that way. String.compareTo has it the other way round.
     */
    int compareKeys(String a, String b) {
        byte[] x = a.getBytes(HOST), y = b.getBytes(HOST);
        for (int i = 0; i < Math.min(x.length, y.length); i++) {
            int difference = (x[i] & 0xFF) - (y[i] & 0xFF);
            if (difference != 0) return difference;
        }
        return x.length - y.length;
    }

    /** IF field NUMERIC, for an unsigned zoned field. */
    boolean isNumeric(byte[] rec, int offset, int length) {
        for (int i = offset; i < offset + length; i++) {
            if (digit(rec[i]) < 0) return false;
        }
        return true;
    }

    /** IF field NUMERIC, for a signed zoned field. */
    boolean isSignedNumeric(byte[] rec, int offset, int length) {
        return isNumeric(rec, offset, length - 1) && lastDigit(rec[offset + length - 1]) != null;
    }

    BigDecimal zoned(byte[] rec, int offset, int length, int scale) {
        BigInteger n = BigInteger.ZERO;
        for (int i = offset; i < offset + length - 1; i++) {
            n = n.multiply(BigInteger.TEN).add(BigInteger.valueOf(digit(rec[i])));
        }
        int[] last = lastDigit(rec[offset + length - 1]);
        n = n.multiply(BigInteger.TEN).add(BigInteger.valueOf(last[0]));
        return new BigDecimal(last[1] < 0 ? n.negate() : n, scale);
    }

    void putZoned(byte[] rec, int offset, Pic pic, BigDecimal value) {
        String digits = digits(pic, value);
        int length = digits.length();
        for (int i = 0; i < length; i++) {
            int d = digits.charAt(i) - '0';
            boolean last = i == length - 1 && pic.signed();
            if (this == EBCDIC) {
                rec[offset + i] = (byte) ((!last ? 0xF0 : value.signum() < 0 ? 0xD0 : 0xC0) + d);
            } else {
                rec[offset + i] = (byte) (!last ? '0' + d : (value.signum() < 0 ? NEGATIVE : POSITIVE).charAt(d));
            }
        }
    }

    private int digit(byte b) {
        int d = this == EBCDIC ? (b & 0xFF) - 0xF0 : b - '0';
        return d >= 0 && d <= 9 ? d : -1;
    }

    /** The last byte of a signed zoned number: digit and sign, or null if it is neither. */
    private int[] lastDigit(byte b) {
        if (digit(b) >= 0) return new int[] {digit(b), 1};
        if (this == EBCDIC) {
            int zone = (b & 0xF0) >> 4, d = b & 0x0F;
            return d <= 9 && (zone == 0xC || zone == 0xD) ? new int[] {d, zone == 0xD ? -1 : 1} : null;
        }
        char c = (char) (b & 0xFF);
        if (POSITIVE.indexOf(c) >= 0) return new int[] {POSITIVE.indexOf(c), 1};
        if (NEGATIVE.indexOf(c) >= 0) return new int[] {NEGATIVE.indexOf(c), -1};
        return null;
    }

    /** COMP-3: two digits to a byte, the sign in the last half byte. D is negative, C and F are positive. */
    static BigDecimal packed(byte[] rec, int offset, int length, int scale) {
        BigInteger n = BigInteger.ZERO;
        for (int i = offset; i < offset + length; i++) {
            n = n.multiply(BigInteger.TEN).add(BigInteger.valueOf((rec[i] >> 4) & 0x0F));
            if (i < offset + length - 1) n = n.multiply(BigInteger.TEN).add(BigInteger.valueOf(rec[i] & 0x0F));
        }
        boolean negative = (rec[offset + length - 1] & 0x0F) == 0x0D;
        return new BigDecimal(negative ? n.negate() : n, scale);
    }

    static void putPacked(byte[] rec, int offset, Pic pic, BigDecimal value) {
        String digits = digits(pic, value);
        if (digits.length() % 2 == 0) digits = "0" + digits;
        int length = (digits.length() + 1) / 2;
        for (int i = 0; i < length - 1; i++) {
            rec[offset + i] = (byte) ((digits.charAt(2 * i) - '0') << 4 | (digits.charAt(2 * i + 1) - '0'));
        }
        int sign = !pic.signed() ? 0x0F : value.signum() < 0 ? 0x0D : 0x0C;
        rec[offset + length - 1] = (byte) ((digits.charAt(digits.length() - 1) - '0') << 4 | sign);
    }

    private static String digits(Pic pic, BigDecimal value) {
        String s = pic.store(value).abs().movePointRight(pic.scale()).toBigIntegerExact().toString();
        return "0".repeat(pic.digits() - s.length()) + s;
    }
}
