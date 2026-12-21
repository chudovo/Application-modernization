package com.example.seminars;

import javax.ejb.ApplicationException;

/** A checked exception, so that every caller has to decide what to do about it. */
@ApplicationException(rollback = true)
public class BudgetExceededException extends Exception {

    public BudgetExceededException(String costCenter) {
        super("The budget of cost center " + costCenter + " does not cover this booking.");
    }
}
