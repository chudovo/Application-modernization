package contract;

import static contract.Api.CLERK;
import static org.junit.jupiter.api.Assertions.assertEquals;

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

/**
 * Two instances of the application on one database. Not part of the contract: the old application
 * ran as one server, and nothing in it had to hold with a second one next to it.
 */
@Tag("scale")
@TestMethodOrder(MethodOrderer.MethodName.class)
class ScaleTest {

    private static final String[] INSTANCES = {Api.BASE, Api.SECOND};

    @Test
    void s01_a_booking_made_on_one_instance_is_read_on_the_other() {
        Api.Reply made = Api.post(Api.BASE + "/api/bookings", CLERK, booking(false));
        assertEquals(201, made.status(), made.body());
        Api.Reply read = Api.get(Api.SECOND + "/api/bookings/" + made.json().path("number").asText(), CLERK);
        assertEquals(200, read.status());
        assertEquals("Sam Scale", read.json().path("participant").asText());
    }

    @Test
    void s02_forty_bookings_on_two_instances_get_forty_numbers() throws Exception {
        Set<String> numbers = new HashSet<>();
        for (Api.Reply reply : atOnce(40, false)) {
            assertEquals(201, reply.status(), reply.body());
            numbers.add(reply.json().path("number").asText());
        }
        assertEquals(40, numbers.size(), "different numbers");
    }

    /** Both instances run the timer. Every hold has to be released once, by one of them. */
    @Test
    void s03_thirty_holds_expire_once_each() throws Exception {
        int free = freeSeats();
        for (Api.Reply reply : atOnce(30, true)) {
            assertEquals(201, reply.status(), reply.body());
        }
        assertEquals(free - 30, freeSeats(), "seats held");
        Thread.sleep(6000);
        assertEquals(free, freeSeats(), "free seats after every hold has run out");
    }

    private static List<Api.Reply> atOnce(int count, boolean provisional) throws Exception {
        ExecutorService pool = Executors.newFixedThreadPool(20);
        try {
            List<Callable<Api.Reply>> calls = new ArrayList<>();
            for (int i = 0; i < count; i++) {
                String instance = INSTANCES[i % 2];
                calls.add(() -> Api.post(instance + "/api/bookings", CLERK, booking(provisional)));
            }
            List<Api.Reply> replies = new ArrayList<>();
            for (Future<Api.Reply> future : pool.invokeAll(calls)) {
                replies.add(future.get());
            }
            return replies;
        } finally {
            pool.shutdown();
        }
    }

    private static int freeSeats() {
        return Api.get(Api.BASE + "/api/courses/ARCH-300", CLERK).json().path("seatsFree").asInt();
    }

    private static String booking(boolean provisional) {
        return "{\"course\":\"ARCH-300\",\"participant\":\"Sam Scale\",\"email\":\"sam@example.com\","
                + "\"costCenter\":\"CC-100\",\"provisional\":" + provisional + "}";
    }
}
