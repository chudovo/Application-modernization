package com.example.expenses;

import java.math.BigDecimal;
import java.math.RoundingMode;
import java.text.DecimalFormat;
import java.text.NumberFormat;
import java.text.ParsePosition;
import java.util.Locale;

/** Reads an amount the way the user's language writes it: 1.234,50 in German, 1,234.50 in English. */
public final class Money {

    private Money() {
    }

    /** @return the amount, or null if the text is not a number */
    public static BigDecimal parse(String text, Locale locale) {
        String trimmed = text == null ? "" : text.trim();
        DecimalFormat format = (DecimalFormat) NumberFormat.getNumberInstance(locale);
        format.setParseBigDecimal(true);
        ParsePosition position = new ParsePosition(0);
        Number number = format.parse(trimmed, position);
        if (number == null || position.getIndex() != trimmed.length()) {
            return null;
        }
        return ((BigDecimal) number).setScale(2, RoundingMode.HALF_UP);
    }
}
