package com.example.expenses.web;

import java.util.UUID;

import jakarta.servlet.http.HttpSession;

import org.springframework.web.util.WebUtils;

/**
 * saveToken() and isTokenValid() of Struts: one token per wizard, good for one "Speichern".
 * The CSRF token of Spring Security is not that. It belongs to the session and is valid for every click.
 */
final class FormToken {

    static final String NAME = "formToken";

    private FormToken() {
    }

    static void issue(HttpSession session) {
        session.setAttribute(NAME, UUID.randomUUID().toString());
    }

    /** @return true exactly once for a token that was issued */
    static boolean use(HttpSession session, String sent) {
        synchronized (WebUtils.getSessionMutex(session)) {
            Object issued = session.getAttribute(NAME);
            session.removeAttribute(NAME);
            return issued != null && issued.equals(sent);
        }
    }
}
