package com.example.expenses;

import java.math.BigDecimal;
import java.util.Date;

/** One travel expense claim. */
public class Claim {

    /** What the company pays for a kilometre driven in a private car. */
    public static final BigDecimal PER_KM = new BigDecimal("0.30");

    private int id;
    private String number;
    private String owner;
    private String purpose;
    private String costCentre;
    private String project;
    private Date tripDate;
    private boolean overnight;
    private BigDecimal amount;
    private int km;
    private String status;
    private String approvedBy;
    private String receiptName;

    public BigDecimal getTotal() {
        return amount.add(PER_KM.multiply(BigDecimal.valueOf(km))).setScale(2);
    }

    public boolean isOpen() {
        return "offen".equals(status);
    }

    public boolean isReceiptPresent() {
        return receiptName != null;
    }

    public int getId() { return id; }
    public void setId(int id) { this.id = id; }
    public String getNumber() { return number; }
    public void setNumber(String number) { this.number = number; }
    public String getOwner() { return owner; }
    public void setOwner(String owner) { this.owner = owner; }
    public String getPurpose() { return purpose; }
    public void setPurpose(String purpose) { this.purpose = purpose; }
    public String getCostCentre() { return costCentre; }
    public void setCostCentre(String costCentre) { this.costCentre = costCentre; }
    public String getProject() { return project; }
    public void setProject(String project) { this.project = project; }
    public Date getTripDate() { return tripDate; }
    public void setTripDate(Date tripDate) { this.tripDate = tripDate; }
    public boolean isOvernight() { return overnight; }
    public void setOvernight(boolean overnight) { this.overnight = overnight; }
    public BigDecimal getAmount() { return amount; }
    public void setAmount(BigDecimal amount) { this.amount = amount; }
    public int getKm() { return km; }
    public void setKm(int km) { this.km = km; }
    public String getStatus() { return status; }
    public void setStatus(String status) { this.status = status; }
    public String getApprovedBy() { return approvedBy; }
    public void setApprovedBy(String approvedBy) { this.approvedBy = approvedBy; }
    public String getReceiptName() { return receiptName; }
    public void setReceiptName(String receiptName) { this.receiptName = receiptName; }
}
