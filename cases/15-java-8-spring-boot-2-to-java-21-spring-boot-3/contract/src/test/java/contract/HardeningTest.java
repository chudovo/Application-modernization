package contract;

import static contract.Api.CLERK;
import static org.junit.jupiter.api.Assertions.assertEquals;

import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;

/**
 * Not part of the contract: the old service fails this, and nobody relies on it.
 * The security rule for cancelling names the address without a trailing slash,
 * and the old framework routed the address with one to the same method.
 */
@Tag("hardening")
class HardeningTest {

    @Test
    void a_clerk_cannot_cancel_through_the_address_with_a_trailing_slash() {
        Api.Reply reply = Api.post("/api/orders/1003/cancel/", CLERK, null);
        assertEquals(403, reply.status());
        assertEquals("NEW", Api.get("/api/orders/1003", CLERK).json().path("status").asText());
    }
}
