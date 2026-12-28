package com.example.expenses.web;

/**
 * The form of the three-step wizard. It lives in the session (@SessionAttributes on the controller),
 * so step 2 still knows what step 1 collected. Every field is text, as the browser sends it;
 * ClaimRules says what is valid.
 */
public class ClaimForm {

    private String purpose = "";
    private String costCentre = "";
    private String project = "";
    private String tripDate = "";
    private boolean overnight;
    private String amount = "";
    private String km = "0";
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
    public String getKm() { return km; }
    public void setKm(String km) { this.km = km; }
    public String getReceiptName() { return receiptName; }
    public void setReceiptName(String receiptName) { this.receiptName = receiptName; }
    public String getReceiptType() { return receiptType; }
    public void setReceiptType(String receiptType) { this.receiptType = receiptType; }
    public byte[] getReceiptBytes() { return receiptBytes; }
    public void setReceiptBytes(byte[] receiptBytes) { this.receiptBytes = receiptBytes; }
}
