package com.example.orderdesk;

import java.net.URI;
import java.time.Instant;
import java.util.List;
import java.util.NoSuchElementException;

import jakarta.validation.Valid;

import org.springframework.http.ResponseEntity;
import org.springframework.transaction.annotation.Transactional;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestBody;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/orders")
public class OrderController {

    private final OrderRepository orders;

    public OrderController(OrderRepository orders) {
        this.orders = orders;
    }

    @GetMapping("/{id}")
    public Order one(@PathVariable long id) {
        return orders.findById(id).orElseThrow(NoSuchElementException::new);
    }

    @GetMapping
    public List<Order> byCustomer(@RequestParam String customer) {
        return orders.findByCustomerOrderById(customer);
    }

    @PostMapping
    @Transactional
    public ResponseEntity<Order> create(@Valid @RequestBody NewOrder request) {
        Order order = new Order();
        order.setCustomer(request.getCustomer());
        order.setStatus(Order.Status.NEW);
        order.setCreatedAt(Instant.now());
        for (NewOrder.Line line : request.getLines()) {
            order.getLines().add(new OrderLine(line.getSku(), line.getQuantity(), line.getUnitPrice()));
        }
        orders.save(order);
        order.setNumber("A-" + order.getId());   // the id comes from the sequence, the number follows it
        return ResponseEntity.created(URI.create("/api/orders/" + order.getId())).body(order);
    }

    @PostMapping("/{id}/cancel")
    @Transactional
    public Order cancel(@PathVariable long id) {
        Order order = orders.findById(id).orElseThrow(NoSuchElementException::new);
        if (order.getStatus() == Order.Status.SHIPPED) {
            throw new OrderConflict("Order " + order.getNumber() + " is already shipped");
        }
        order.setStatus(Order.Status.CANCELLED);
        return order;
    }
}
