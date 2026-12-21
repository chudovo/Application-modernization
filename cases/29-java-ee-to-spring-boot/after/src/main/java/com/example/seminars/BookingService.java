package com.example.seminars;

import java.util.Date;
import java.util.List;

import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import jakarta.persistence.EntityManager;
import jakarta.persistence.PersistenceContext;

@Service
@Transactional(rollbackFor = BudgetExceededException.class)
public class BookingService {

    @PersistenceContext
    private EntityManager em;

    @Autowired
    private BookingNumbers numbers;

    @Autowired
    private BudgetService budget;

    @Autowired
    private CourseService courses;

    @Value("${seminars.hold.seconds}")
    private int holdSeconds;

    public Booking find(String number) {
        return em.createQuery("SELECT b FROM Booking b WHERE b.number = :number", Booking.class)
                .setParameter("number", number).getSingleResult();
    }

    public List<Booking> ofCourse(String course) {
        return em.createQuery("SELECT b FROM Booking b WHERE b.course = :course ORDER BY b.number", Booking.class)
                .setParameter("course", course).getResultList();
    }

    public Booking book(NewBooking request) throws BudgetExceededException {
        Course course = courses.find(request.course);

        Booking booking = new Booking();
        booking.setNumber(numbers.next());
        booking.setCourse(course.getCode());
        booking.setParticipant(request.participant);
        booking.setEmail(request.email);
        booking.setCostCenter(request.costCenter);
        booking.setBookedAt(new Date());
        if (request.provisional) {
            booking.setStatus("PROVISIONAL");
            booking.setHoldUntil(new Date(System.currentTimeMillis() + 1000L * holdSeconds));
        } else {
            booking.setStatus("CONFIRMED");
        }
        em.persist(booking);

        courses.takeSeat(course.getCode());
        budget.charge(request.costCenter, course.getPrice());
        return booking;
    }

    public Booking cancel(String number) {
        Booking booking = find(number);
        if (!"CONFIRMED".equals(booking.getStatus()) && !"PROVISIONAL".equals(booking.getStatus())) {
            throw new BookingRejected("Booking " + number + " is " + booking.getStatus().toLowerCase() + ".");
        }
        booking.setStatus("CANCELLED");
        booking.setHoldUntil(null);
        booking.setCancelledAt(new Date());
        courses.freeSeat(booking.getCourse());
        budget.refund(booking.getCostCenter(), courses.find(booking.getCourse()).getPrice());
        return booking;
    }

    public Booking note(String number, String note) {
        Booking booking = find(number);
        booking.setNote(note);
        return booking;
    }

    /**
     * Moves a participant to another course: the old booking is cancelled, a new one is made.
     * Both happen in this one transaction, or neither does.
     */
    public Booking rebook(String number, String course) throws BudgetExceededException {
        Booking old = cancel(number);
        NewBooking request = new NewBooking();
        request.course = course;
        request.participant = old.getParticipant();
        request.email = old.getEmail();
        request.costCenter = old.getCostCenter();
        return book(request);
    }

    /** Called by the timer once a second. */
    public int expireHolds() {
        List<Booking> due = em.createQuery(
                "SELECT b FROM Booking b WHERE b.status = 'PROVISIONAL' AND b.holdUntil < :now", Booking.class)
                .setParameter("now", new Date()).getResultList();
        int expired = 0;
        for (Booking booking : due) {
            // Every instance runs the timer. The one whose UPDATE changes the row releases the seat;
            // the other one waits for that row, finds the status changed and changes nothing.
            int claimed = em.createQuery(
                    "UPDATE Booking b SET b.status = 'EXPIRED', b.holdUntil = NULL WHERE b.id = :id AND b.status = 'PROVISIONAL'")
                    .setParameter("id", booking.getId()).executeUpdate();
            if (claimed == 1) {
                courses.freeSeat(booking.getCourse());
                budget.refund(booking.getCostCenter(), courses.find(booking.getCourse()).getPrice());
                expired++;
            }
        }
        return expired;
    }

}
