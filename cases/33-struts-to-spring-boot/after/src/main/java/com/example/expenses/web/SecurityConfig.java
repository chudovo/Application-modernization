package com.example.expenses.web;

import jakarta.servlet.DispatcherType;

import org.springframework.beans.factory.annotation.Value;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.security.config.annotation.web.builders.HttpSecurity;
import org.springframework.security.core.userdetails.UserDetailsService;
import org.springframework.security.web.SecurityFilterChain;

/**
 * What web.xml said: everything is for the role "employee", and the browser asks for the password (BASIC).
 * What struts-config.xml said in one attribute, roles="approver" on the action /approve: only an approver approves.
 */
@Configuration
public class SecurityConfig {

    @Bean
    SecurityFilterChain security(HttpSecurity http) throws Exception {
        http.authorizeHttpRequests(requests -> requests
                        // An error page is shown to whoever caused the error. Without this line a request that is
                        // refused before the login was read (a form with a stale CSRF token) is answered with 401.
                        .dispatcherTypeMatchers(DispatcherType.ERROR).permitAll()
                        .requestMatchers("/approve.do").hasRole("approver")
                        .anyRequest().hasRole("employee"))
                .httpBasic(basic -> basic.realmName("Reisekosten"));
        return http.build();
    }

    @Bean
    UserDetailsService users(@Value("${expenses.users}") String file) throws Exception {
        return TomcatUsers.read(file);
    }
}
