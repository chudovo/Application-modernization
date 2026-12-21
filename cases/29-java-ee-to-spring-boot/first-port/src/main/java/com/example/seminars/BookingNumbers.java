package com.example.seminars;

import org.springframework.stereotype.Component;

import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;

/**
 * Hands out booking numbers. The last number is kept in memory and written to the counter table,
 * so that a restart continues where the server stopped.
 */
@Component
public class BookingNumbers {

    @PersistenceContext
    private EntityManager em;

    private int last = -1;

    public String next() {
        if (last < 0) {
            last = ((Number) em.createNativeQuery("SELECT last_no FROM counter WHERE name = 'booking'")
                    .getSingleResult()).intValue();
        }
        int number = last + 1;
        em.createNativeQuery("UPDATE counter SET last_no = ?1 WHERE name = 'booking'")
                .setParameter(1, number).executeUpdate();
        last = number;
        return String.format("B-%05d", number);
    }
}
