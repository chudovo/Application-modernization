package com.example.orderdesk;

public class OrderConflict extends RuntimeException {

    public OrderConflict(String message) {
        super(message);
    }
}
