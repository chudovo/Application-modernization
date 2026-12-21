package com.example.seminars;

import javax.ejb.EJB;
import javax.ejb.Schedule;
import javax.ejb.Singleton;
import javax.ejb.Startup;

/** Gives the seats of provisional bookings back when their hold has run out. */
@Singleton
@Startup
public class HoldExpiry {

    @EJB
    private BookingService bookings;

    @Schedule(hour = "*", minute = "*", second = "*", persistent = false)
    public void run() {
        bookings.expireHolds();
    }
}
