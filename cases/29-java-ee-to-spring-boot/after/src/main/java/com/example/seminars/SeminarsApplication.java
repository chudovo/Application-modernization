package com.example.seminars;

import org.springframework.boot.SpringApplication;
import org.springframework.boot.autoconfigure.SpringBootApplication;
import org.springframework.scheduling.annotation.EnableScheduling;

@SpringBootApplication
@EnableScheduling
public class SeminarsApplication {

    public static void main(String[] args) {
        SpringApplication.run(SeminarsApplication.class, args);
    }
}
