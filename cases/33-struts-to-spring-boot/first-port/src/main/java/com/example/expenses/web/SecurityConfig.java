package com.example.expenses.web;

import org.springframework.beans.factory.annotation.Value;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.security.config.annotation.web.builders.HttpSecurity;
import org.springframework.security.core.userdetails.UserDetailsService;
import org.springframework.security.web.SecurityFilterChain;

/** What web.xml said: everything is for the role "employee", and the browser asks for the password (BASIC). */
@Configuration
public class SecurityConfig {

    @Bean
    SecurityFilterChain security(HttpSecurity http) throws Exception {
        http.authorizeHttpRequests(requests -> requests.anyRequest().hasRole("employee"))
                .httpBasic(basic -> basic.realmName("Reisekosten"));
        return http.build();
    }

    @Bean
    UserDetailsService users(@Value("${expenses.users}") String file) throws Exception {
        return TomcatUsers.read(file);
    }
}
