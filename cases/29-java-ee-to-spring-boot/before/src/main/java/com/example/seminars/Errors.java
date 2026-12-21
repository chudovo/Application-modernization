package com.example.seminars;

import java.util.Collections;

import javax.ejb.EJBAccessException;
import javax.ejb.EJBException;
import javax.persistence.NoResultException;
import javax.ws.rs.core.MediaType;
import javax.ws.rs.core.Response;
import javax.ws.rs.ext.ExceptionMapper;
import javax.ws.rs.ext.Provider;

/** Turns the exceptions of the beans into answers. */
public final class Errors {

    private Errors() {
    }

    static Response answer(int status, String message) {
        return Response.status(status).type(MediaType.APPLICATION_JSON)
                .entity(Collections.singletonMap("error", message)).build();
    }

    @Provider
    public static class Rejected implements ExceptionMapper<BookingRejected> {
        @Override
        public Response toResponse(BookingRejected e) {
            return answer(409, e.getMessage());
        }
    }

    @Provider
    public static class Budget implements ExceptionMapper<BudgetExceededException> {
        @Override
        public Response toResponse(BudgetExceededException e) {
            return answer(409, e.getMessage());
        }
    }

    /** The container wraps whatever a bean throws that is not an application exception. */
    @Provider
    public static class Wrapped implements ExceptionMapper<EJBException> {
        @Override
        public Response toResponse(EJBException e) {
            for (Throwable cause = e; cause != null; cause = cause.getCause()) {
                if (cause instanceof EJBAccessException) {
                    return answer(403, "Not allowed.");
                }
                if (cause instanceof NoResultException) {
                    return answer(404, "Not found.");
                }
            }
            return answer(500, "Internal error.");
        }
    }
}
