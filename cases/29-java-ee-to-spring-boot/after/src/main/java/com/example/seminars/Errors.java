package com.example.seminars;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import org.springframework.http.ResponseEntity;
import org.springframework.security.access.AccessDeniedException;
import org.springframework.validation.FieldError;
import org.springframework.web.bind.MethodArgumentNotValidException;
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

    /**
     * The violation report RESTEasy sent. The booking page reads parameterViolations and matches the
     * fields by the end of the path; "book.arg0" was the method and the argument of the old resource.
     */
    @ExceptionHandler(MethodArgumentNotValidException.class)
    public ResponseEntity<Map<String, Object>> invalid(MethodArgumentNotValidException e) {
        List<Map<String, Object>> violations = new ArrayList<>();
        for (FieldError error : e.getBindingResult().getFieldErrors()) {
            Map<String, Object> violation = new LinkedHashMap<>();
            violation.put("constraintType", "PARAMETER");
            violation.put("message", error.getDefaultMessage());
            violation.put("path", "book.arg0." + error.getField());
            violation.put("value", String.valueOf(error.getRejectedValue()));
            violations.add(violation);
        }
        Map<String, Object> report = new LinkedHashMap<>();
        report.put("classViolations", Collections.emptyList());
        report.put("parameterViolations", violations);
        report.put("propertyViolations", Collections.emptyList());
        report.put("returnValueViolations", Collections.emptyList());
        return ResponseEntity.badRequest().body(report);
    }

    @ExceptionHandler(NoResultException.class)
    public ResponseEntity<Map<String, String>> notFound(NoResultException e) {
        return answer(404, "Not found.");
    }
}
