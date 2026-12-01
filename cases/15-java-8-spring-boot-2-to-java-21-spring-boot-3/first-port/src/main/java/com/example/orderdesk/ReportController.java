package com.example.orderdesk;

import java.math.BigInteger;
import java.text.NumberFormat;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
import java.time.format.FormatStyle;
import java.util.LinkedHashMap;
import java.util.Locale;
import java.util.Map;

import jakarta.persistence.EntityManager;

import org.springframework.data.domain.Sort;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api")
public class ReportController {

    private static final ZoneId OFFICE = ZoneId.of("Europe/Berlin");

    private final EntityManager em;
    private final OrderRepository orders;

    public ReportController(EntityManager em, OrderRepository orders) {
        this.em = em;
        this.orders = orders;
    }

    @GetMapping("/stats")
    public Map<String, Long> stats() {
        BigInteger all = (BigInteger) em.createNativeQuery("select count(*) from orders").getSingleResult();
        BigInteger open = (BigInteger) em.createNativeQuery("select count(*) from orders where status = 'NEW'")
                .getSingleResult();
        Map<String, Long> body = new LinkedHashMap<>();
        body.put("orders", all.longValue());
        body.put("open", open.longValue());
        return body;
    }

    /** The nightly export that the accounting system imports. */
    @GetMapping(value = "/export/orders.csv", produces = "text/csv;charset=UTF-8")
    public String export() {
        DateTimeFormatter created = DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM)
                .withLocale(Locale.GERMANY).withZone(OFFICE);
        NumberFormat money = NumberFormat.getCurrencyInstance(Locale.GERMANY);
        StringBuilder csv = new StringBuilder("number;customer;created;total\n");
        for (Order order : orders.findAll(Sort.by("id"))) {
            csv.append(order.getNumber()).append(';')
               .append(order.getCustomer()).append(';')
               .append(created.format(order.getCreatedAt())).append(';')
               .append(money.format(order.getTotal())).append('\n');
        }
        return csv.toString();
    }
}
