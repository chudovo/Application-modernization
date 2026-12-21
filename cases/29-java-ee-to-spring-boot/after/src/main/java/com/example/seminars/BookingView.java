package com.example.seminars;

import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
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
    public String bookedAt;
    public String cancelledAt;
    public String holdUntil;

    public static BookingView of(Booking booking) {
        BookingView view = new BookingView();
        view.number = booking.getNumber();
        view.course = booking.getCourse();
        view.participant = booking.getParticipant();
        view.email = booking.getEmail();
        view.costCenter = booking.getCostCenter();
        view.status = booking.getStatus();
        view.note = booking.getNote();
        view.bookedAt = text(booking.getBookedAt());
        view.cancelledAt = text(booking.getCancelledAt());
        view.holdUntil = text(booking.getHoldUntil());
        return view;
    }

    /** The format JSON-B gave a java.util.Date: 2026-03-05T09:30:00Z[UTC]. The accounting import parses it. */
    private static final DateTimeFormatter OLD_FORMAT = DateTimeFormatter.ISO_DATE_TIME.withZone(ZoneId.of("UTC"));

    private static String text(Date date) {
        return date == null ? null : OLD_FORMAT.format(date.toInstant());
    }
}
