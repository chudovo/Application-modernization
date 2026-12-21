package com.example.seminars;

/**
 * A checked exception, so that every caller has to decide what to do about it.
 * It carried @ApplicationException(rollback = true). Spring commits on a checked exception
 * unless the transaction names it: see rollbackFor on the services.
 */
public class BudgetExceededException extends Exception {

    public BudgetExceededException(String costCenter) {
        super("The budget of cost center " + costCenter + " does not cover this booking.");
    }
}
