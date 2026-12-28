package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;

import org.apache.struts.action.ActionErrors;
import org.apache.struts.action.ActionMapping;
import org.apache.struts.action.ActionMessage;
import org.apache.struts.upload.FormFile;
import org.apache.struts.util.RequestUtils;
import org.apache.struts.validator.ValidatorForm;

import com.example.expenses.Money;

/**
 * The form of the three-step wizard. It lives in the session (scope="session" in struts-config.xml),
 * so step 2 still knows what step 1 collected. The rules for the fields are in validation.xml.
 */
public class ClaimForm extends ValidatorForm {

    private String purpose = "";
    private String costCentre = "";
    private String project = "";
    private String tripDate = "";
    private boolean overnight;
    private String amount = "";
    private int km;
    private transient FormFile receipt;
    private String receiptName;
    private String receiptType;
    private byte[] receiptBytes;

    /** Struts calls this before it copies the request into the form. */
    public void reset(ActionMapping mapping, HttpServletRequest request) {
        super.reset(mapping, request);
        // A browser sends nothing for a box that is not ticked, so the box is cleared first.
        // Only step 1 shows the box; on the other steps it keeps its value.
        if ("/step1".equals(mapping.getPath())) {
            overnight = false;
        }
        receipt = null;
    }

    public ActionErrors validate(ActionMapping mapping, HttpServletRequest request) {
        ActionErrors errors = super.validate(mapping, request);
        if (errors == null) {
            errors = new ActionErrors();
        }
        if (getPage() >= 2 && amount.trim().length() > 0
                && Money.parse(amount, RequestUtils.getUserLocale(request, null)) == null) {
            errors.add("amount", new ActionMessage("errors.number", "Auslagen"));
        }
        return errors;
    }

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
    public FormFile getReceipt() { return receipt; }
    public void setReceipt(FormFile receipt) { this.receipt = receipt; }
    public String getReceiptName() { return receiptName; }
    public void setReceiptName(String receiptName) { this.receiptName = receiptName; }
    public String getReceiptType() { return receiptType; }
    public void setReceiptType(String receiptType) { this.receiptType = receiptType; }
    public byte[] getReceiptBytes() { return receiptBytes; }
    public void setReceiptBytes(byte[] receiptBytes) { this.receiptBytes = receiptBytes; }
}
