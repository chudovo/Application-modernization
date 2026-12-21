package com.example.seminars;

import java.math.BigDecimal;

public class InvoiceView {

    public String invoiceNo;
    public BigDecimal amount;

    public InvoiceView() {
    }

    public InvoiceView(String invoiceNo, BigDecimal amount) {
        this.invoiceNo = invoiceNo;
        this.amount = amount;
    }
}
