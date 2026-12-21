package com.example.seminars;

import java.net.URI;
import java.util.ArrayList;
import java.util.List;

import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.http.ResponseEntity;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.PutMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;

import jakarta.validation.Valid;

@RestController
@RequestMapping("/api/bookings")
public class BookingController {

    @Autowired
    private BookingService bookings;

    @Autowired
    private CourseService courses;

    @GetMapping
    public List<BookingView> ofCourse(@RequestParam(name = "course", required = false) String course) {
        List<BookingView> views = new ArrayList<>();
        for (Booking booking : bookings.ofCourse(course)) {
            views.add(BookingView.of(booking));
        }
        return views;
    }

    @GetMapping("/{number}")
    public BookingView get(@PathVariable("number") String number) {
        return BookingView.of(bookings.find(number));
    }

    @PostMapping
    public ResponseEntity<BookingView> book(@Valid @RequestBody NewBooking request) throws BudgetExceededException {
        Booking booking = bookings.book(request);
        return ResponseEntity.created(URI.create("/api/bookings/" + booking.getNumber()))
                .body(BookingView.of(booking));
    }

    @PostMapping("/{number}/cancel")
    public BookingView cancel(@PathVariable("number") String number) {
        return BookingView.of(bookings.cancel(number));
    }

    @PutMapping("/{number}/note")
    public BookingView note(@PathVariable("number") String number, @RequestBody NoteChange change) {
        return BookingView.of(bookings.note(number, change.note));
    }

    @PostMapping("/{number}/rebook")
    public BookingView rebook(@PathVariable("number") String number, @RequestBody Rebook target)
            throws BudgetExceededException {
        return BookingView.of(bookings.rebook(number, target.course));
    }

    /** The invoice of a booking, or 204 while accounting has not written one: JAX-RS answered 204 for null. */
    @GetMapping("/{number}/invoice")
    public ResponseEntity<InvoiceView> invoice(@PathVariable("number") String number) {
        Booking booking = bookings.find(number);
        if (booking.getInvoiceNo() == null) {
            return ResponseEntity.noContent().build();
        }
        return ResponseEntity.ok(new InvoiceView(booking.getInvoiceNo(), courses.find(booking.getCourse()).getPrice()));
    }
}
