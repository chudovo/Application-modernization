package com.example.expenses;

/** The claim does not exist, or it belongs to somebody else. */
public class ClaimNotFoundException extends Exception {

    public ClaimNotFoundException(String id) {
        super("No claim " + id);
    }
}
