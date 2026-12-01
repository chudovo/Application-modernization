package com.example.orderdesk;

import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;

import org.springframework.http.HttpStatus;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

/** What customers may see without logging in. */
@RestController
@RequestMapping("/api/public")
public class PublicController {

    private final OrderRepository orders;

    public PublicController(OrderRepository orders) {
        this.orders = orders;
    }

    @GetMapping("/health")
    public Map<String, String> health() {
        return Collections.singletonMap("status", "UP");
    }

    @GetMapping("/track/{number}")
    public Map<String, String> track(@PathVariable String number) {
        Order order = orders.findByNumber(number)
                .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND));
        Map<String, String> body = new LinkedHashMap<>();
        body.put("number", order.getNumber());
        body.put("status", order.getStatus().name());
        return body;
    }
}
