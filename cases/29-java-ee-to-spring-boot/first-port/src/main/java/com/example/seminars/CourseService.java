package com.example.seminars;

import java.util.Date;
import java.util.List;

import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import jakarta.annotation.security.PermitAll;
import jakarta.annotation.security.RolesAllowed;
import jakarta.persistence.EntityManager;
import jakarta.persistence.NoResultException;
import jakarta.persistence.PersistenceContext;

@Service
@Transactional
@PermitAll
public class CourseService {

    @PersistenceContext
    private EntityManager em;

    @Autowired
    private BudgetService budget;

    public Course find(String code) {
        Course course = em.find(Course.class, code);
        if (course == null) {
            throw new NoResultException("No course " + code);
        }
        return course;
    }

    public List<Course> list(int limit) {
        return em.createQuery("SELECT c FROM Course c ORDER BY c.code", Course.class)
                .setMaxResults(limit == 0 ? Integer.MAX_VALUE : limit).getResultList();
    }

    public void takeSeat(String code) {
        int changed = em.createNativeQuery(
                "UPDATE course SET seats_taken = seats_taken + 1 WHERE code = ?1 AND seats_taken < capacity AND NOT cancelled")
                .setParameter(1, code).executeUpdate();
        if (changed == 0) {
            throw new BookingRejected("Course " + code + " is full or cancelled.");
        }
    }

    public void freeSeat(String code) {
        em.createNativeQuery("UPDATE course SET seats_taken = seats_taken - 1 WHERE code = ?1")
                .setParameter(1, code).executeUpdate();
    }

    /** Cancels the course and every booking on it. Only a manager may do that. */
    @RolesAllowed("manager")
    public void cancel(String code) {
        Course course = find(code);
        if (course.isCancelled()) {
            throw new BookingRejected("Course " + code + " is already cancelled.");
        }
        List<Booking> bookings = em.createQuery(
                "SELECT b FROM Booking b WHERE b.course = :course AND b.status IN ('CONFIRMED', 'PROVISIONAL')", Booking.class)
                .setParameter("course", code).getResultList();
        for (Booking booking : bookings) {
            booking.setStatus("CANCELLED");
            booking.setHoldUntil(null);
            booking.setCancelledAt(new Date());
            budget.refund(booking.getCostCenter(), course.getPrice());
        }
        em.createNativeQuery("UPDATE course SET seats_taken = 0, cancelled = true WHERE code = ?1")
                .setParameter(1, code).executeUpdate();
    }
}
