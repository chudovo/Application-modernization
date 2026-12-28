package com.example.expenses.web;

import java.time.LocalDate;
import java.time.format.DateTimeFormatter;
import java.time.format.DateTimeParseException;
import java.time.format.ResolverStyle;
import java.util.Locale;

import org.springframework.validation.Errors;

import com.example.expenses.Money;

/**
 * The rules of validation.xml, with the three habits of the Struts validator that were never written there:
 * a field that is only blanks is empty, a rule other than "required" does not look at an empty field,
 * and a field gets one message, for the first rule it breaks.
 */
final class ClaimRules {

    /** uuuu and STRICT: the 31st of February is no date. With yyyy and the default it would be the 28th. */
    private static final DateTimeFormatter DATE = DateTimeFormatter.ofPattern("dd.MM.uuuu").withResolverStyle(ResolverStyle.STRICT);

    private ClaimRules() {
    }

    /** page="1" */
    static void step1(ClaimForm form, Errors errors) {
        required(errors, "purpose", form.getPurpose(), "Zweck");
        if (required(errors, "costCentre", form.getCostCentre(), "Kostenstelle")) {
            mask(errors, "costCentre", form.getCostCentre(), "^[0-9]{4}$", "Kostenstelle");
        }
        if (!form.getProject().isBlank()) {
            mask(errors, "project", form.getProject(), "^P-[0-9]{4}$", "Projekt");
        }
        if (required(errors, "tripDate", form.getTripDate(), "Reisedatum") && date(form.getTripDate()) == null) {
            errors.rejectValue("tripDate", "errors.date", "Reisedatum ist kein Datum.");
        }
    }

    /** page="2": Struts checked the fields of page 1 again, and so does this. */
    static void step2(ClaimForm form, Errors errors, Locale locale) {
        step1(form, errors);
        if (required(errors, "amount", form.getAmount(), "Auslagen") && Money.parse(form.getAmount(), locale) == null) {
            errors.rejectValue("amount", "errors.number", "Auslagen ist keine Zahl.");
        }
        if (km(form.getKm()) < 0) {
            errors.rejectValue("km", "errors.number", "Kilometer ist keine Zahl.");
        }
    }

    static LocalDate date(String text) {
        try {
            return LocalDate.parse(text, DATE);
        } catch (DateTimeParseException e) {
            return null;
        }
    }

    /** @return the kilometres, 0 for an empty field as before, -1 for anything that is not a whole number */
    static int km(String text) {
        if (text == null || text.isBlank()) {
            return 0;
        }
        try {
            return Math.max(-1, Integer.parseInt(text.trim()));
        } catch (NumberFormatException e) {
            return -1;
        }
    }

    private static boolean required(Errors errors, String field, String value, String label) {
        if (value == null || value.isBlank()) {
            errors.rejectValue(field, "errors.required", label + " ist erforderlich.");
            return false;
        }
        return true;
    }

    private static void mask(Errors errors, String field, String value, String pattern, String label) {
        if (!value.matches(pattern)) {
            errors.rejectValue(field, "errors.invalid", label + " ist ungültig.");
        }
    }
}
