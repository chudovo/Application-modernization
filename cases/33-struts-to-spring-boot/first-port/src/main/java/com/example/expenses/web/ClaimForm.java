package com.example.expenses.web;

import jakarta.validation.constraints.NotBlank;
import jakarta.validation.constraints.Pattern;

/**
 * The form of the three-step wizard. It lives in the session (@SessionAttributes on the controller),
 * so step 2 still knows what step 1 collected. The rules of validation.xml are annotations now.
 */
public class ClaimForm {

    /** page="1" in validation.xml */
    public interface Step1 {
    }

    /** page="2" in validation.xml */
    public interface Step2 {
    }

    @NotBlank(message = "Zweck ist erforderlich.", groups = Step1.class)
    private String purpose = "";

    @NotBlank(message = "Kostenstelle ist erforderlich.", groups = Step1.class)
    @Pattern(regexp = "^[0-9]{4}$", message = "Kostenstelle ist ungültig.", groups = Step1.class)
    private String costCentre = "";

    @Pattern(regexp = "^P-[0-9]{4}$", message = "Projekt ist ungültig.", groups = Step1.class)
    private String project = "";

    @NotBlank(message = "Reisedatum ist erforderlich.", groups = Step1.class)
    @Pattern(regexp = "^[0-9]{2}\\.[0-9]{2}\\.[0-9]{4}$", message = "Reisedatum ist kein Datum.", groups = Step1.class)
    private String tripDate = "";

    private boolean overnight;

    @NotBlank(message = "Auslagen ist erforderlich.", groups = Step2.class)
    private String amount = "";

    private int km;
    private String receiptName;
    private String receiptType;
    private byte[] receiptBytes;

    public String getPurpose() { return purpose; }
    public void setPurpose(String purpose) { this.purpose = purpose; }
    public String getCostCentre() { return costCentre; }
    public void setCostCentre(String costCentre) { this.costCentre = costCentre; }
    public String getProject() { return project; }
    public void setProject(String project) { this.project = project; }
    public String getTripDate() { return tripDate; }
    public void setTripDate(String tripDate) { this.tripDate = tripDate; }
    public boolean isOvernight() { return overnight; }
    public void setOvernight(boolean overnight) { this.overnight = overnight; }
    public String getAmount() { return amount; }
    public void setAmount(String amount) { this.amount = amount; }
    public int getKm() { return km; }
    public void setKm(int km) { this.km = km; }
    public String getReceiptName() { return receiptName; }
    public void setReceiptName(String receiptName) { this.receiptName = receiptName; }
    public String getReceiptType() { return receiptType; }
    public void setReceiptType(String receiptType) { this.receiptType = receiptType; }
    public byte[] getReceiptBytes() { return receiptBytes; }
    public void setReceiptBytes(byte[] receiptBytes) { this.receiptBytes = receiptBytes; }
}
