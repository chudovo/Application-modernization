package com.example.seminars;

import org.springframework.stereotype.Component;

import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;

/**
 * Hands out booking numbers. The old bean kept the last number in memory, and the container let one
 * caller in at a time. Here the database counts: one statement, safe for any number of callers and instances.
 */
@Component
public class BookingNumbers {

    @PersistenceContext
    private EntityManager em;

    public String next() {
        int number = ((Number) em.createNativeQuery(
                "UPDATE counter SET last_no = last_no + 1 WHERE name = 'booking' RETURNING last_no")
                .getSingleResult()).intValue();
        return String.format("B-%05d", number);
    }
}
