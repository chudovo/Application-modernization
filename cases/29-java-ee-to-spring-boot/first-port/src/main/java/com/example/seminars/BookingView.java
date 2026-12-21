package com.example.seminars;

import java.util.Date;

/** A booking as the clients see it. */
public class BookingView {

    public String number;
    public String course;
    public String participant;
    public String email;
    public String costCenter;
    public String status;
    public String note;
    public Date bookedAt;
    public Date cancelledAt;
    public Date holdUntil;

    public static BookingView of(Booking booking) {
        BookingView view = new BookingView();
        view.number = booking.getNumber();
        view.course = booking.getCourse();
        view.participant = booking.getParticipant();
        view.email = booking.getEmail();
        view.costCenter = booking.getCostCenter();
        view.status = booking.getStatus();
        view.note = booking.getNote();
        view.bookedAt = booking.getBookedAt();
        view.cancelledAt = booking.getCancelledAt();
        view.holdUntil = booking.getHoldUntil();
        return view;
    }
}
