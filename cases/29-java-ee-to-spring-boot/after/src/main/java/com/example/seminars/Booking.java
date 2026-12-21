package com.example.seminars;

import java.util.Date;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Temporal;
import jakarta.persistence.TemporalType;

@Entity
@Table(name = "booking")
public class Booking {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    @Column(name = "id")
    private Long id;

    @Column(name = "number")
    private String number;

    @Column(name = "course_code")
    private String course;

    @Column(name = "participant")
    private String participant;

    @Column(name = "email")
    private String email;

    @Column(name = "cost_center")
    private String costCenter;

    @Column(name = "status")
    private String status;

    @Column(name = "note")
    private String note;

    @Column(name = "invoice_no")
    private String invoiceNo;

    @Temporal(TemporalType.TIMESTAMP)
    @Column(name = "booked_at")
    private Date bookedAt;

    @Temporal(TemporalType.TIMESTAMP)
    @Column(name = "cancelled_at")
    private Date cancelledAt;

    @Temporal(TemporalType.TIMESTAMP)
    @Column(name = "hold_until")
    private Date holdUntil;

    public Long getId() { return id; }
    public String getNumber() { return number; }
    public void setNumber(String number) { this.number = number; }
    public String getCourse() { return course; }
    public void setCourse(String course) { this.course = course; }
    public String getParticipant() { return participant; }
    public void setParticipant(String participant) { this.participant = participant; }
    public String getEmail() { return email; }
    public void setEmail(String email) { this.email = email; }
    public String getCostCenter() { return costCenter; }
    public void setCostCenter(String costCenter) { this.costCenter = costCenter; }
    public String getStatus() { return status; }
    public void setStatus(String status) { this.status = status; }
    public String getNote() { return note; }
    public void setNote(String note) { this.note = note; }
    public String getInvoiceNo() { return invoiceNo; }
    public Date getBookedAt() { return bookedAt; }
    public void setBookedAt(Date bookedAt) { this.bookedAt = bookedAt; }
    public Date getCancelledAt() { return cancelledAt; }
    public void setCancelledAt(Date cancelledAt) { this.cancelledAt = cancelledAt; }
    public Date getHoldUntil() { return holdUntil; }
    public void setHoldUntil(Date holdUntil) { this.holdUntil = holdUntil; }
}
