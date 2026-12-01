package com.example.orderdesk;

import java.text.DecimalFormat;
import java.text.DecimalFormatSymbols;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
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
        // Hibernate 5 returned BigInteger here, Hibernate 6 returns Long. Number is true for both.
        Number all = (Number) em.createNativeQuery("select count(*) from orders").getSingleResult();
        Number open = (Number) em.createNativeQuery("select count(*) from orders where status = 'NEW'")
                .getSingleResult();
        Map<String, Long> body = new LinkedHashMap<>();
        body.put("orders", all.longValue());
        body.put("open", open.longValue());
        return body;
    }

    /** The nightly export that the accounting system imports. */
    @GetMapping(value = "/export/orders.csv", produces = "text/csv;charset=UTF-8")
    public String export() {
        // The format is part of the interface to accounting, so it is written out here.
        // "Medium date in German" is whatever the locale data of the running JDK says it is.
        DateTimeFormatter created = DateTimeFormatter.ofPattern("dd.MM.yyyy HH:mm:ss").withZone(OFFICE);
        DecimalFormat money = new DecimalFormat("#,##0.00 €", DecimalFormatSymbols.getInstance(Locale.ROOT));
        money.setDecimalFormatSymbols(germanSeparators());
        StringBuilder csv = new StringBuilder("number;customer;created;total\n");
        for (Order order : orders.findAll(Sort.by("id"))) {
            csv.append(order.getNumber()).append(';')
               .append(order.getCustomer()).append(';')
               .append(created.format(order.getCreatedAt())).append(';')
               .append(money.format(order.getTotal())).append('\n');
        }
        return csv.toString();
    }

    private static DecimalFormatSymbols germanSeparators() {
        DecimalFormatSymbols symbols = new DecimalFormatSymbols(Locale.ROOT);
        symbols.setGroupingSeparator('.');
        symbols.setDecimalSeparator(',');
        return symbols;
    }
}
