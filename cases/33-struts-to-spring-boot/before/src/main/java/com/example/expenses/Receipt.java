package com.example.expenses;

/** The scanned receipt of a claim. */
public class Receipt {

    public final String name;
    public final String type;
    public final byte[] bytes;

    public Receipt(String name, String type, byte[] bytes) {
        this.name = name;
        this.type = type;
        this.bytes = bytes;
    }
}
