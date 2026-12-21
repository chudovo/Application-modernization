package com.example.seminars;

import java.net.URI;
import java.util.ArrayList;
import java.util.List;

import javax.ejb.EJB;
import javax.ejb.Stateless;
import javax.validation.Valid;
import javax.ws.rs.Consumes;
import javax.ws.rs.GET;
import javax.ws.rs.POST;
import javax.ws.rs.PUT;
import javax.ws.rs.Path;
import javax.ws.rs.PathParam;
import javax.ws.rs.Produces;
import javax.ws.rs.QueryParam;
import javax.ws.rs.core.MediaType;
import javax.ws.rs.core.Response;

@Stateless
@Path("/bookings")
@Produces(MediaType.APPLICATION_JSON)
@Consumes(MediaType.APPLICATION_JSON)
public class BookingResource {

    @EJB
    private BookingService bookings;

    @EJB
    private CourseService courses;

    @GET
    public List<BookingView> ofCourse(@QueryParam("course") String course) {
        List<BookingView> views = new ArrayList<>();
        for (Booking booking : bookings.ofCourse(course)) {
            views.add(BookingView.of(booking));
        }
        return views;
    }

    @GET
    @Path("/{number}")
    public BookingView get(@PathParam("number") String number) {
        return BookingView.of(bookings.find(number));
    }

    @POST
    public Response book(@Valid NewBooking request) throws BudgetExceededException {
        Booking booking = bookings.book(request);
        return Response.created(URI.create("bookings/" + booking.getNumber()))
                .entity(BookingView.of(booking)).build();
    }

    @POST
    @Path("/{number}/cancel")
    public BookingView cancel(@PathParam("number") String number) {
        return BookingView.of(bookings.cancel(number));
    }

    @PUT
    @Path("/{number}/note")
    public BookingView note(@PathParam("number") String number, NoteChange change) {
        Booking booking = bookings.find(number);
        booking.setNote(change.note);
        return BookingView.of(booking);
    }

    /** Moves a participant to another course: the old booking is cancelled, a new one is made. */
    @POST
    @Path("/{number}/rebook")
    public BookingView rebook(@PathParam("number") String number, Rebook target) throws BudgetExceededException {
        Booking old = bookings.cancel(number);
        NewBooking request = new NewBooking();
        request.course = target.course;
        request.participant = old.getParticipant();
        request.email = old.getEmail();
        request.costCenter = old.getCostCenter();
        return BookingView.of(bookings.book(request));
    }

    /** The invoice of a booking, or nothing while accounting has not written one. */
    @GET
    @Path("/{number}/invoice")
    public InvoiceView invoice(@PathParam("number") String number) {
        Booking booking = bookings.find(number);
        if (booking.getInvoiceNo() == null) {
            return null;
        }
        return new InvoiceView(booking.getInvoiceNo(), courses.find(booking.getCourse()).getPrice());
    }
}
