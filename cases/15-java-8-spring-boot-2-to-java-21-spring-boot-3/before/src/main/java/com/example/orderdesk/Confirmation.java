package com.example.orderdesk;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;

import javax.xml.bind.DatatypeConverter;

final class Confirmation {

    private Confirmation() { }

    static String of(String orderNumber) {
        try {
            byte[] hash = MessageDigest.getInstance("SHA-256").digest(orderNumber.getBytes(StandardCharsets.UTF_8));
            return DatatypeConverter.printHexBinary(hash).substring(0, 8);
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }
}
