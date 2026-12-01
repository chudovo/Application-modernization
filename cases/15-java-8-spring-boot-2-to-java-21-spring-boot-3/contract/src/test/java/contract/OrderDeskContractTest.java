package contract;

import static contract.Api.CLERK;
import static contract.Api.MANAGER;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertNotEquals;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.math.BigDecimal;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;

import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;

import com.fasterxml.jackson.databind.JsonNode;

/**
 * What the clients of the order desk rely on: the web front end, the warehouse scanners,
 * the nightly accounting import and the customers' tracking page.
 * Every version of the service has to pass all of it, on the database the old version left behind.
 */
@Tag("contract")
class OrderDeskContractTest {

    private static final String ONE_ORDER =
            "{\"customer\":\"Contract AG\",\"lines\":[{\"sku\":\"TAPE-50\",\"quantity\":2,\"unitPrice\":9.99}]}";

    // --- access

    @Test
    void health_is_public() {
        Api.Reply reply = Api.get("/api/public/health", null);
        assertEquals(200, reply.status());
        assertEquals("UP", reply.json().path("status").asText());
    }

    @Test
    void orders_require_a_login() {
        Api.Reply reply = Api.get("/api/orders/1001", null);
        assertEquals(401, reply.status());
        assertTrue(String.valueOf(reply.header("WWW-Authenticate")).startsWith("Basic"));
    }

    @Test
    void a_wrong_password_is_rejected() {
        assertEquals(401, Api.get("/api/orders/1001", "clerk:wrong").status());
    }

    @Test
    void a_clerk_cannot_cancel() {
        assertEquals(403, Api.post("/api/orders/1003/cancel", CLERK, null).status());
    }

    // --- reading what the old system wrote

    @Test
    void an_existing_order_reads_as_before() {
        JsonNode order = Api.get("/api/orders/1001", CLERK).json();
        assertEquals("A-1001", order.path("number").asText());
        assertEquals("Nordwind GmbH", order.path("customer").asText());
        assertEquals("SHIPPED", order.path("status").asText());
        assertEquals(3, order.path("lines").size());
        assertEquals("DRILL-18V", order.path("lines").path(2).path("sku").asText());
        assertEquals(0, new BigDecimal("1214.50").compareTo(order.path("lines").path(2).path("unitPrice").decimalValue()));
        assertEquals(0, new BigDecimal("1234.50").compareTo(order.path("total").decimalValue()));
    }

    @Test
    void times_of_existing_orders_do_not_move() {
        // Stored as 10:30 and 14:05 Berlin time: one in winter, one in summer.
        assertEquals("2024-03-05T09:30:00Z", Api.get("/api/orders/1001", CLERK).json().path("createdAt").asText());
        assertEquals("2024-07-15T12:05:00Z", Api.get("/api/orders/1002", CLERK).json().path("createdAt").asText());
    }

    @Test
    void the_confirmation_code_is_the_one_printed_on_old_delivery_notes() {
        assertEquals("0B1336D9", Api.get("/api/orders/1001", CLERK).json().path("confirmation").asText());
    }

    @Test
    void an_address_with_a_trailing_slash_still_answers() {
        // The warehouse scanners have called it this way since 2017.
        Api.Reply reply = Api.get("/api/orders/1001/", CLERK);
        assertEquals(200, reply.status());
        assertEquals("A-1001", reply.json().path("number").asText());
    }

    @Test
    void orders_of_a_customer_come_in_order() {
        JsonNode list = Api.get("/api/orders?customer=Nordwind%20GmbH", CLERK).json();
        assertEquals(2, list.size());
        assertEquals("A-1001", list.path(0).path("number").asText());
        assertEquals("A-1002", list.path(1).path("number").asText());
    }

    @Test
    void an_unknown_order_is_a_404_with_a_code() {
        Api.Reply reply = Api.get("/api/orders/999999", CLERK);
        assertEquals(404, reply.status());
        assertEquals("not_found", reply.json().path("code").asText());
    }

    // --- the public tracking page

    @Test
    void a_customer_can_track_an_order_without_a_login() {
        Api.Reply reply = Api.get("/api/public/track/A-1001", null);
        assertEquals(200, reply.status());
        assertEquals("SHIPPED", reply.json().path("status").asText());
    }

    @Test
    void tracking_an_unknown_number_is_a_404_not_a_login_prompt() {
        Api.Reply reply = Api.get("/api/public/track/A-0000", null);
        assertEquals(404, reply.status());
        assertEquals(404, reply.json().path("status").asInt());
        assertEquals("/api/public/track/A-0000", reply.json().path("path").asText());
    }

    // --- reports

    @Test
    void statistics_count_orders() {
        JsonNode before = Api.get("/api/stats", CLERK).json();
        assertTrue(before.path("orders").asLong() >= 3, "orders: " + before);
        assertEquals(201, Api.post("/api/orders", CLERK, ONE_ORDER).status());
        JsonNode after = Api.get("/api/stats", CLERK).json();
        assertEquals(before.path("orders").asLong() + 1, after.path("orders").asLong());
        assertEquals(before.path("open").asLong() + 1, after.path("open").asLong());
    }

    @Test
    void the_accounting_export_keeps_its_format() {
        Api.Reply reply = Api.get("/api/export/orders.csv", CLERK);
        assertEquals(200, reply.status());
        assertTrue(String.valueOf(reply.header("Content-Type")).startsWith("text/csv"));
        String[] lines = reply.body().split("\n");
        assertEquals("number;customer;created;total", lines[0]);
        // The import splits the date at the blank and the amount at the blank before the currency sign.
        assertEquals("A-1001;Nordwind GmbH;05.03.2024 10:30:00;1.234,50 €", lines[1]);
        assertEquals("A-1003;Hafen & Söhne;29.11.2024 08:15:30;59,40 €", lines[3]);
    }

    // --- writing

    @Test
    void a_new_order_is_created() {
        Api.Reply created = Api.post("/api/orders", CLERK, ONE_ORDER);
        assertEquals(201, created.status());
        JsonNode order = created.json();
        long id = order.path("id").asLong();
        assertEquals("/api/orders/" + id, created.header("Location"));
        assertEquals("A-" + id, order.path("number").asText());
        assertEquals("NEW", order.path("status").asText());
        assertEquals(0, new BigDecimal("19.98").compareTo(order.path("total").decimalValue()));

        JsonNode read = Api.get("/api/orders/" + id, CLERK).json();
        assertEquals("A-" + id, read.path("number").asText());
        assertEquals(1, read.path("lines").size());
    }

    @Test
    void new_ids_continue_where_the_old_system_stopped() {
        long first = Api.post("/api/orders", CLERK, ONE_ORDER).json().path("id").asLong();
        long second = Api.post("/api/orders", CLERK, ONE_ORDER).json().path("id").asLong();
        assertTrue(first >= 2000, "first id: " + first);
        assertTrue(second > first, first + " then " + second);
    }

    @Test
    void a_new_order_carries_the_current_time() {
        JsonNode order = Api.post("/api/orders", CLERK, ONE_ORDER).json();
        Instant created = Instant.parse(order.path("createdAt").asText());
        assertClose(Instant.now(), created);
        // And read back from the database it is still the current time.
        Instant read = Instant.parse(Api.get("/api/orders/" + order.path("id").asLong(), CLERK).json()
                .path("createdAt").asText());
        assertClose(Instant.now(), read);
    }

    @Test
    void a_new_order_is_stored_in_office_time_like_the_old_rows() {
        String number = Api.post("/api/orders", CLERK, ONE_ORDER).json().path("number").asText();
        String line = Api.get("/api/export/orders.csv", CLERK).body().lines()
                .filter(l -> l.startsWith(number + ";")).findFirst().orElseThrow();
        LocalDateTime exported = LocalDateTime.parse(line.split(";")[2],
                DateTimeFormatter.ofPattern("dd.MM.yyyy HH:mm:ss"));
        assertClose(Instant.now(), exported.atZone(ZoneId.of("Europe/Berlin")).toInstant());
    }

    @Test
    void an_invalid_order_is_a_400_that_names_the_fields() {
        Api.Reply reply = Api.post("/api/orders", CLERK,
                "{\"customer\":\"\",\"lines\":[{\"sku\":\"TAPE-50\",\"quantity\":0,\"unitPrice\":9.99}]}");
        assertEquals(400, reply.status());
        assertEquals("validation", reply.json().path("code").asText());
        assertNotNull(reply.json().path("fields").get("customer"));
        assertNotNull(reply.json().path("fields").get("lines[0].quantity"));
    }

    @Test
    void a_broken_body_is_a_400() {
        Api.Reply reply = Api.post("/api/orders", CLERK, "{\"customer\":");
        assertEquals(400, reply.status());
        assertEquals(400, reply.json().path("status").asInt());
    }

    @Test
    void a_manager_cancels_an_open_order() {
        long id = Api.post("/api/orders", CLERK, ONE_ORDER).json().path("id").asLong();
        Api.Reply reply = Api.post("/api/orders/" + id + "/cancel", MANAGER, null);
        assertEquals(200, reply.status());
        assertEquals("CANCELLED", reply.json().path("status").asText());
        assertEquals("CANCELLED", Api.get("/api/orders/" + id, CLERK).json().path("status").asText());
    }

    @Test
    void a_shipped_order_cannot_be_cancelled() {
        Api.Reply reply = Api.post("/api/orders/1001/cancel", MANAGER, null);
        assertEquals(409, reply.status());
        assertEquals("conflict", reply.json().path("code").asText());
        assertNotEquals("CANCELLED", Api.get("/api/orders/1001", CLERK).json().path("status").asText());
    }

    private static void assertClose(Instant expected, Instant actual) {
        long seconds = Math.abs(Duration.between(expected, actual).getSeconds());
        assertTrue(seconds < 120, "expected about " + expected + ", got " + actual);
    }
}
