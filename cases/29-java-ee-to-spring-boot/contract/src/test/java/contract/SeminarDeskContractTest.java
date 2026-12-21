package contract;

import static contract.Api.CLERK;
import static contract.Api.MANAGER;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import org.junit.jupiter.api.MethodOrderer;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.TestMethodOrder;

import com.fasterxml.jackson.databind.JsonNode;

/**
 * What the clients of the seminar desk rely on: the booking page of the intranet, the accounting
 * import and the spreadsheet of the training department.
 * Every version of the application has to pass all of it, on the database the old version left behind.
 * The checks run in the order of their names.
 */
@Tag("contract")
@TestMethodOrder(MethodOrderer.MethodName.class)
class SeminarDeskContractTest {

    // --- access

    @Test
    void c01_health_is_public() {
        Api.Reply reply = Api.get("/api/health", null);
        assertEquals(200, reply.status());
        assertEquals("UP", reply.json().path("status").asText());
    }

    @Test
    void c02_the_api_requires_a_login() {
        Api.Reply reply = Api.get("/api/courses", null);
        assertEquals(401, reply.status());
        assertTrue(String.valueOf(reply.header("WWW-Authenticate")).startsWith("Basic"));
    }

    @Test
    void c03_a_wrong_password_is_rejected() {
        assertEquals(401, Api.get("/api/courses", "clerk:wrong").status());
    }

    @Test
    void c04_a_clerk_cannot_cancel_a_course() {
        Api.Reply reply = Api.post("/api/courses/PM-110/cancel", CLERK, null);
        assertEquals(403, reply.status());
        assertFalse(course("PM-110").path("cancelled").asBoolean());
    }

    @Test
    void c05_a_manager_cancels_a_course_and_its_bookings() {
        assertEquals(204, Api.post("/api/courses/SEC-150/cancel", MANAGER, null).status());
        assertTrue(course("SEC-150").path("cancelled").asBoolean());
        JsonNode booking = booking("B-00038");
        assertEquals("CANCELLED", booking.path("status").asText());
        assertTrue(booking.has("cancelledAt"));
    }

    // --- reading what the old system wrote

    @Test
    void c06_an_existing_booking_reads_as_before() {
        JsonNode booking = booking("B-00041");
        assertEquals("JAVA-101", booking.path("course").asText());
        assertEquals("Anna Lehmann", booking.path("participant").asText());
        assertEquals("CC-100", booking.path("costCenter").asText());
        assertEquals("CONFIRMED", booking.path("status").asText());
        assertEquals("vegetarian", booking.path("note").asText());
    }

    /** The accounting import parses this text. The server runs in Europe/Berlin; 10:30 there was 09:30 UTC. */
    @Test
    void c07_times_keep_their_format() {
        assertEquals("2026-03-05T09:30:00Z[UTC]", booking("B-00041").path("bookedAt").asText());
        assertEquals("2026-07-20T14:20:05Z[UTC]", booking("B-00042").path("cancelledAt").asText());
    }

    /** The booking page shows "cancelled on" when the field is there. */
    @Test
    void c08_a_field_without_a_value_is_absent() {
        JsonNode booking = booking("B-00043");
        assertFalse(booking.has("cancelledAt"), "cancelledAt: " + booking);
        assertFalse(booking.has("note"), "note: " + booking);
        assertFalse(booking.has("holdUntil"), "holdUntil: " + booking);
    }

    @Test
    void c09_an_unknown_booking_is_a_404() {
        assertEquals(404, Api.get("/api/bookings/B-99999", CLERK).status());
    }

    @Test
    void c10_the_course_list_without_a_limit_is_the_whole_list() {
        Api.Reply reply = Api.get("/api/courses", CLERK);
        assertEquals(200, reply.status());
        assertEquals(5, reply.json().size());
        assertEquals("ARCH-300", reply.json().get(0).path("code").asText());
    }

    @Test
    void c11_the_course_list_takes_a_limit() {
        Api.Reply reply = Api.get("/api/courses?limit=2", CLERK);
        assertEquals(200, reply.status());
        assertEquals(2, reply.json().size());
    }

    @Test
    void c12_a_course_shows_price_and_free_seats() {
        JsonNode course = course("SQL-200");
        assertTrue(Api.get("/api/courses/SQL-200", CLERK).body().contains("\"price\":390.00"), course.toString());
        assertEquals(0, course.path("seatsFree").asInt());
        assertEquals(2, course.path("capacity").asInt());
    }

    @Test
    void c13_an_invoiced_booking_has_an_invoice() {
        Api.Reply reply = Api.get("/api/bookings/B-00041/invoice", CLERK);
        assertEquals(200, reply.status());
        assertEquals("R-2026-0412", reply.json().path("invoiceNo").asText());
        assertTrue(reply.body().contains("\"amount\":480.00"), reply.body());
    }

    /** The accounting import asks for every booking and skips the ones that answer 204. */
    @Test
    void c14_no_invoice_yet_is_a_204() {
        Api.Reply reply = Api.get("/api/bookings/B-00043/invoice", CLERK);
        assertEquals(204, reply.status());
        assertEquals("", reply.body());
    }

    // --- booking

    @Test
    void c15_a_booking_is_created() {
        int free = course("JAVA-101").path("seatsFree").asInt();
        Api.Reply reply = Api.post("/api/bookings", CLERK, newBooking("JAVA-101", "CC-100"));
        assertEquals(201, reply.status());
        String number = reply.json().path("number").asText();
        assertTrue(number.matches("B-\\d{5}"), number);
        assertTrue(String.valueOf(reply.header("Location")).endsWith("/api/bookings/" + number), reply.header("Location"));
        assertEquals("CONFIRMED", reply.json().path("status").asText());
        assertEquals("CONFIRMED", booking(number).path("status").asText());
        assertEquals(free - 1, course("JAVA-101").path("seatsFree").asInt());
    }

    /** The booking page puts the messages next to the fields named in the answer. */
    @Test
    void c16_an_invalid_booking_names_the_fields() {
        Api.Reply reply = Api.post("/api/bookings", CLERK,
                "{\"course\":\"JAVA-101\",\"participant\":\" \",\"email\":\"nope\",\"costCenter\":\"CC-100\"}");
        assertEquals(400, reply.status());
        Set<String> found = new HashSet<>();
        for (JsonNode violation : reply.json().path("parameterViolations")) {
            found.add(violation.path("path").asText() + ": " + violation.path("message").asText());
        }
        assertEquals(Set.of("book.arg0.participant: must not be blank",
                "book.arg0.email: must be a well-formed email address"), found, reply.body());
    }

    @Test
    void c17_a_full_course_takes_no_booking() {
        int before = bookingsOf("SQL-200").size();
        Api.Reply reply = Api.post("/api/bookings", CLERK, newBooking("SQL-200", "CC-100"));
        assertEquals(409, reply.status());
        assertTrue(reply.json().path("error").asText().contains("full"), reply.body());
        assertEquals(before, bookingsOf("SQL-200").size());
    }

    @Test
    void c18_a_booking_for_an_unknown_course_is_a_404() {
        assertEquals(404, Api.post("/api/bookings", CLERK, newBooking("NOPE-1", "CC-100")).status());
    }

    @Test
    void c19_a_booking_over_budget_leaves_nothing_behind() {
        int bookings = bookingsOf("JAVA-101").size();
        int free = course("JAVA-101").path("seatsFree").asInt();
        Api.Reply reply = Api.post("/api/bookings", CLERK, newBooking("JAVA-101", "CC-200"));
        assertEquals(409, reply.status());
        assertTrue(reply.json().path("error").asText().contains("budget"), reply.body());
        assertEquals(bookings, bookingsOf("JAVA-101").size(), "bookings on the course");
        assertEquals(free, course("JAVA-101").path("seatsFree").asInt(), "free seats");
    }

    @Test
    void c20_cancelling_gives_the_seat_back() {
        String number = book("JAVA-101");
        int free = course("JAVA-101").path("seatsFree").asInt();
        Api.Reply reply = Api.post("/api/bookings/" + number + "/cancel", CLERK, null);
        assertEquals(200, reply.status());
        assertEquals("CANCELLED", reply.json().path("status").asText());
        assertTrue(reply.json().has("cancelledAt"));
        assertEquals(free + 1, course("JAVA-101").path("seatsFree").asInt());
        assertEquals(409, Api.post("/api/bookings/" + number + "/cancel", CLERK, null).status());
    }

    @Test
    void c21_a_note_is_stored() {
        String number = book("JAVA-101");
        Api.Reply reply = Api.put("/api/bookings/" + number + "/note", CLERK, "{\"note\":\"needs a parking space\"}");
        assertEquals(200, reply.status());
        assertEquals("needs a parking space", reply.json().path("note").asText());
        assertEquals("needs a parking space", booking(number).path("note").asText(), "read again");
    }

    @Test
    void c22_rebooking_moves_the_participant() {
        String number = book("JAVA-101");
        Api.Reply reply = Api.post("/api/bookings/" + number + "/rebook", CLERK, "{\"course\":\"ARCH-300\"}");
        assertEquals(200, reply.status());
        assertEquals("ARCH-300", reply.json().path("course").asText());
        assertEquals("CONFIRMED", reply.json().path("status").asText());
        assertEquals("CANCELLED", booking(number).path("status").asText());
    }

    @Test
    void c23_rebooking_to_a_full_course_keeps_the_old_booking() {
        String number = book("JAVA-101");
        Api.Reply reply = Api.post("/api/bookings/" + number + "/rebook", CLERK, "{\"course\":\"SQL-200\"}");
        assertEquals(409, reply.status());
        assertEquals("CONFIRMED", booking(number).path("status").asText(), "the old booking");
    }

    /** The test server holds a provisional booking for two seconds; production holds it for fifteen minutes. */
    @Test
    void c24_a_provisional_booking_expires() throws Exception {
        int free = course("ARCH-300").path("seatsFree").asInt();
        Api.Reply reply = Api.post("/api/bookings", CLERK,
                "{\"course\":\"ARCH-300\",\"participant\":\"Paula Provisional\",\"email\":\"paula@example.com\","
                        + "\"costCenter\":\"CC-100\",\"provisional\":true}");
        assertEquals(201, reply.status());
        assertEquals("PROVISIONAL", reply.json().path("status").asText());
        assertTrue(reply.json().has("holdUntil"));
        String number = reply.json().path("number").asText();

        String status = "PROVISIONAL";
        for (int i = 0; i < 20 && status.equals("PROVISIONAL"); i++) {
            Thread.sleep(500);
            status = booking(number).path("status").asText();
        }
        assertEquals("EXPIRED", status, "ten seconds after a hold of two");
        assertEquals(free, course("ARCH-300").path("seatsFree").asInt());
    }

    @Test
    void c25_twenty_bookings_at_once_get_twenty_numbers() throws Exception {
        ExecutorService pool = Executors.newFixedThreadPool(20);
        try {
            List<Callable<Api.Reply>> calls = new ArrayList<>();
            for (int i = 0; i < 20; i++) {
                calls.add(() -> Api.post("/api/bookings", CLERK, newBooking("ARCH-300", "CC-100")));
            }
            Set<String> numbers = new HashSet<>();
            int created = 0;
            for (Future<Api.Reply> future : pool.invokeAll(calls)) {
                Api.Reply reply = future.get();
                if (reply.status() == 201) {
                    created++;
                    numbers.add(reply.json().path("number").asText());
                }
            }
            assertEquals(20, created, "bookings created");
            assertEquals(20, numbers.size(), "different numbers");
        } finally {
            pool.shutdown();
        }
    }

    // --- helpers

    private static String newBooking(String course, String costCenter) {
        return "{\"course\":\"" + course + "\",\"participant\":\"Clara Contract\",\"email\":\"clara@example.com\","
                + "\"costCenter\":\"" + costCenter + "\"}";
    }

    private static String book(String course) {
        Api.Reply reply = Api.post("/api/bookings", CLERK, newBooking(course, "CC-100"));
        assertEquals(201, reply.status(), reply.body());
        return reply.json().path("number").asText();
    }

    private static JsonNode booking(String number) {
        Api.Reply reply = Api.get("/api/bookings/" + number, CLERK);
        assertEquals(200, reply.status(), reply.body());
        return reply.json();
    }

    private static JsonNode course(String code) {
        Api.Reply reply = Api.get("/api/courses/" + code, CLERK);
        assertEquals(200, reply.status(), reply.body());
        return reply.json();
    }

    private static JsonNode bookingsOf(String course) {
        Api.Reply reply = Api.get("/api/bookings?course=" + course, CLERK);
        assertEquals(200, reply.status(), reply.body());
        return reply.json();
    }
}
