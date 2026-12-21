package com.example.seminars;

import java.util.Collections;
import java.util.Map;

import org.springframework.http.ResponseEntity;
import org.springframework.security.access.AccessDeniedException;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.RestControllerAdvice;

import jakarta.persistence.NoResultException;

/** Turns the exceptions of the services into answers. */
@RestControllerAdvice
public class Errors {

    static ResponseEntity<Map<String, String>> answer(int status, String message) {
        return ResponseEntity.status(status).body(Collections.singletonMap("error", message));
    }

    @ExceptionHandler(BookingRejected.class)
    public ResponseEntity<Map<String, String>> rejected(BookingRejected e) {
        return answer(409, e.getMessage());
    }

    @ExceptionHandler(BudgetExceededException.class)
    public ResponseEntity<Map<String, String>> budget(BudgetExceededException e) {
        return answer(409, e.getMessage());
    }

    @ExceptionHandler(AccessDeniedException.class)
    public ResponseEntity<Map<String, String>> denied(AccessDeniedException e) {
        return answer(403, "Not allowed.");
    }

    @ExceptionHandler(NoResultException.class)
    public ResponseEntity<Map<String, String>> notFound(NoResultException e) {
        return answer(404, "Not found.");
    }
}
