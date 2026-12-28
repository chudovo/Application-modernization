package contract;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertTrue;

import org.junit.jupiter.api.MethodOrderer;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.TestMethodOrder;

import contract.Browser.Page;

/**
 * Two things the old application does and the new one, on purpose, does not. They are written down as checks
 * so that the difference is a decision somebody can read, and the build fails if a third one appears.
 */
@Tag("difference")
@TestMethodOrder(MethodOrderer.MethodName.class)
class DifferenceTest {

    @Test
    void d01_kilometres_that_are_not_a_number_are_stored_as_zero() {
        Browser anna = new Browser(ExpenseDeskContractTest.ANNA);
        Page step2 = ExpenseDeskContractTest.step1(anna, "Fahrt nach Gera", "4100", "P-2301", "14.12.2026", false);
        Page confirm = ExpenseDeskContractTest.step2(step2, "5,00", "ca. 120");
        assertTrue(confirm.heading().contains("Schritt 3"), confirm.heading() + " " + confirm.errors());
        assertEquals("0", confirm.field("km"));
        confirm.click("Zurück").form("Weiter").submit("Abbrechen");
    }

    @Test
    void d02_a_form_sent_after_the_session_is_gone_is_checked_like_any_other() {
        Browser anna = new Browser(ExpenseDeskContractTest.ANNA);
        Page step2 = ExpenseDeskContractTest.step1(anna, "Vor der Mittagspause", "4100", "P-2301", "14.12.2026", false);
        Browser.Form form = step2.form("Weiter").type("amount", "5,00").type("km", "0");
        anna.forgetSession();
        Page page = form.submit("Weiter");
        assertEquals(200, page.status());
        assertTrue(page.errors().contains("Zweck ist erforderlich."), page.errors().toString());
    }
}
