package com.example.seminars;

import jakarta.validation.constraints.Email;
import jakarta.validation.constraints.NotBlank;

/** The body of POST /api/bookings. */
public class NewBooking {

    @NotBlank
    public String course;

    @NotBlank
    public String participant;

    @NotBlank
    @Email
    public String email;

    @NotBlank
    public String costCenter;

    /** A provisional booking holds the seat for a while and expires unless it is confirmed. */
    public boolean provisional;
}
