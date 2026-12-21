package com.example.seminars;

import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.scheduling.annotation.Scheduled;
import org.springframework.stereotype.Component;

/** Gives the seats of provisional bookings back when their hold has run out. */
@Component
public class HoldExpiry {

    @Autowired
    private BookingService bookings;

    @Scheduled(cron = "* * * * * *")
    public void run() {
        bookings.expireHolds();
    }
}
