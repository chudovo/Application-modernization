package com.example.orderdesk;

import java.util.List;
import java.util.Optional;

import org.springframework.data.jpa.repository.JpaRepository;

public interface OrderRepository extends JpaRepository<Order, Long> {

    List<Order> findByCustomerOrderById(String customer);

    Optional<Order> findByNumber(String number);
}
