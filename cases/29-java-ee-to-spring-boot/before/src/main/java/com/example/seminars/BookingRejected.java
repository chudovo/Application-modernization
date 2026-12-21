package com.example.seminars;

import javax.ejb.ApplicationException;

/** The desk says no: the course is full or cancelled, the booking is already cancelled. */
@ApplicationException(rollback = true)
public class BookingRejected extends RuntimeException {

    public BookingRejected(String message) {
        super(message);
    }
}
