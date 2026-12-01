package com.example.orderdesk;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.NoSuchElementException;
import java.util.TreeMap;

import org.springframework.http.HttpStatus;
import org.springframework.validation.FieldError;
import org.springframework.web.bind.MethodArgumentNotValidException;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestControllerAdvice;

@RestControllerAdvice
public class ApiErrors {

    @ExceptionHandler(MethodArgumentNotValidException.class)
    @ResponseStatus(HttpStatus.BAD_REQUEST)
    public Map<String, Object> invalid(MethodArgumentNotValidException e) {
        Map<String, String> fields = new TreeMap<>();
        for (FieldError error : e.getBindingResult().getFieldErrors()) {
            fields.put(error.getField(), error.getDefaultMessage());
        }
        Map<String, Object> body = new LinkedHashMap<>();
        body.put("code", "validation");
        body.put("fields", fields);
        return body;
    }

    @ExceptionHandler(NoSuchElementException.class)
    @ResponseStatus(HttpStatus.NOT_FOUND)
    public Map<String, Object> notFound() {
        Map<String, Object> body = new LinkedHashMap<>();
        body.put("code", "not_found");
        return body;
    }

    @ExceptionHandler(OrderConflict.class)
    @ResponseStatus(HttpStatus.CONFLICT)
    public Map<String, Object> conflict(OrderConflict e) {
        Map<String, Object> body = new LinkedHashMap<>();
        body.put("code", "conflict");
        body.put("message", e.getMessage());
        return body;
    }
}
