package contract;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.List;
import java.util.Map;
import java.util.Random;

import org.junit.jupiter.api.MethodOrderer;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.TestMethodOrder;

import contract.Browser.Page;

/**
 * What the expense desk does, seen from a browser. The checks do not know which version they talk to:
 * they follow links by their text, fill in fields by their name and press buttons by their label.
 */
@Tag("contract")
@TestMethodOrder(MethodOrderer.MethodName.class)
class ExpenseDeskContractTest {

    static final String ANNA = "anna:anna-pass";
    static final String BERND = "bernd:bernd-pass";
    static final String CARLA = "carla:carla-pass";

    // ---- helpers: the wizard, step by step

    static Page newClaim(Browser browser) {
        Page step1 = browser.get("/claims.do").click("Neue Abrechnung");
        assertTrue(step1.heading().contains("Schritt 1"), step1.heading());
        return step1;
    }

    static Page step1(Browser browser, String purpose, String costCentre, String project, String date, boolean overnight) {
        return newClaim(browser).form("Weiter").type("purpose", purpose).type("costCentre", costCentre)
                .type("project", project).type("tripDate", date).tick("overnight", overnight).submit("Weiter");
    }

    static Page step2(Page step2, String amount, String km) {
        assertTrue(step2.heading().contains("Schritt 2"), step2.heading() + " " + step2.errors());
        return step2.form("Weiter").type("amount", amount).type("km", km).submit("Weiter");
    }

    static Page save(Page confirm) {
        assertTrue(confirm.heading().contains("Schritt 3"), confirm.heading() + " " + confirm.errors());
        Page list = confirm.form("Speichern").submit("Speichern");
        assertEquals("Reisekostenabrechnungen", list.heading());
        return list;
    }

    /** The page of the claim that was saved last by this user. */
    static Page lastClaim(Page list) {
        List<String> numbers = list.texts("td.number");
        return list.click(numbers.get(numbers.size() - 1));
    }

    static int count(Browser browser) {
        return browser.get("/claims.do").texts("tr.claim").size();
    }

    // ---- who sees what

    @Test
    void c01_nothing_without_a_login() {
        assertEquals(401, new Browser(null).get("/claims.do").status());
    }

    @Test
    void c02_an_employee_sees_the_own_claims() {
        Page list = new Browser(BERND).get("/claims.do");
        assertEquals(200, list.status());
        assertTrue(list.texts("td.number").containsAll(List.of("RK-0002", "RK-0004", "RK-0006")), list.texts("td.number").toString());
        assertEquals(List.of("bernd"), list.texts("td.owner").stream().distinct().toList());
        Page claim = list.click("RK-0002");
        assertEquals("Messe Hannover, Standdienst", claim.field("purpose"));
        assertEquals("22.09.2026", claim.field("tripDate"));
        assertEquals("genehmigt", claim.field("status"));
        assertEquals("carla", claim.field("approvedBy"));
    }

    @Test
    void c03_an_approver_sees_all_claims() {
        Page list = new Browser(CARLA).get("/claims.do");
        assertTrue(list.texts("td.number").containsAll(List.of("RK-0001", "RK-0002", "RK-0005")), list.texts("td.number").toString());
        assertTrue(list.texts("td.owner").containsAll(List.of("anna", "bernd")));
    }

    // ---- the wizard

    @Test
    void c04_a_claim_goes_through_three_steps_and_is_stored() {
        Browser anna = new Browser(ANNA);
        Page confirm = step2(step1(anna, "Kundentermin Leipzig", "4100", "P-2301", "15.12.2026", true), "120,00", "100");
        assertEquals("Kundentermin Leipzig", confirm.field("purpose"));
        assertEquals("ja", confirm.field("overnight"));
        Page claim = lastClaim(save(confirm));
        assertTrue(claim.heading().matches("Abrechnung RK-\\d{4}"), claim.heading());
        assertEquals("anna", claim.field("owner"));
        assertEquals("Kundentermin Leipzig", claim.field("purpose"));
        assertEquals("4100", claim.field("costCentre"));
        assertEquals("P-2301", claim.field("project"));
        assertEquals("15.12.2026", claim.field("tripDate"));
        assertEquals("ja", claim.field("overnight"));
        assertEquals("120,00", claim.field("amount"));
        assertEquals("100", claim.field("km"));
        assertEquals("150,00", claim.field("total"));
        assertEquals("offen", claim.field("status"));
    }

    @Test
    void c05_umlauts_and_german_amounts_come_back_as_typed() {
        Browser anna = new Browser(ANNA);
        Page claim = lastClaim(save(step2(step1(anna, "Kundenbesuch Köln – Müller & Söhne", "4100", "P-2301", "01.12.2026", false),
                "1.234,50", "10")));
        assertEquals("Kundenbesuch Köln – Müller & Söhne", claim.field("purpose"));
        assertEquals("1.234,50", claim.field("amount"));
        assertEquals("1.237,50", claim.field("total"));
    }

    @Test
    void c06_markup_in_a_field_is_shown_as_text() {
        Browser anna = new Browser(ANNA);
        String purpose = "<b>Messe</b> <script>document.title='x'</script>";
        Page list = save(step2(step1(anna, purpose, "4100", "P-2301", "02.12.2026", false), "10,00", "0"));
        assertTrue(list.html().select("td.purpose b, td.purpose script").isEmpty(), "the list has elements made from the purpose");
        assertTrue(list.texts("td.purpose").contains(purpose), list.texts("td.purpose").toString());
        Page claim = lastClaim(list);
        assertTrue(claim.html().select("#purpose b, #purpose script").isEmpty(), "the page has elements made from the purpose");
        assertEquals(purpose, claim.field("purpose"));
    }

    @Test
    void c07_step_1_names_every_missing_field_and_keeps_what_was_typed() {
        Page page = step1(new Browser(ANNA), "", "   ", "P-2301", "", false);
        assertTrue(page.heading().contains("Schritt 1"), page.heading());
        assertEquals(List.of("Kostenstelle ist erforderlich.", "Reisedatum ist erforderlich.", "Zweck ist erforderlich."),
                page.errors().stream().sorted().toList());
        assertEquals("P-2301", page.form("Weiter").value("project"));
    }

    @Test
    void c08_a_cost_centre_has_four_digits() {
        Page page = step1(new Browser(ANNA), "Kundentermin", "41AB", "P-2301", "03.12.2026", false);
        assertEquals(List.of("Kostenstelle ist ungültig."), page.errors());
        assertEquals("41AB", page.form("Weiter").value("costCentre"));
    }

    @Test
    void c09_a_day_that_does_not_exist_is_not_a_date() {
        Page page = step1(new Browser(ANNA), "Kundentermin", "4100", "P-2301", "31.02.2026", false);
        assertTrue(page.heading().contains("Schritt 1"), page.heading());
        assertEquals(List.of("Reisedatum ist kein Datum."), page.errors());
    }

    @Test
    void c10_the_project_may_be_left_empty() {
        Page page = step1(new Browser(ANNA), "Kundentermin", "4100", "", "03.12.2026", false);
        assertTrue(page.heading().contains("Schritt 2"), page.heading() + " " + page.errors());
    }

    @Test
    void c11_a_project_that_is_given_has_the_form_P_1234() {
        Page page = step1(new Browser(ANNA), "Kundentermin", "4100", "2301", "03.12.2026", false);
        assertEquals(List.of("Projekt ist ungültig."), page.errors());
    }

    @Test
    void c12_step_2_wants_an_amount_that_is_a_number() {
        Page step2 = step1(new Browser(ANNA), "Kundentermin", "4100", "P-2301", "03.12.2026", false);
        Page missing = step2(step2, "", "0");
        assertEquals(List.of("Auslagen ist erforderlich."), missing.errors());
        Page wrong = step2(missing, "zwölf", "0");
        assertEquals(List.of("Auslagen ist keine Zahl."), wrong.errors());
        assertEquals("zwölf", wrong.form("Weiter").value("amount"));
    }

    @Test
    void c13_kilometres_left_empty_are_zero() {
        Browser anna = new Browser(ANNA);
        Page confirm = step2(step1(anna, "Bahnfahrt Erfurt", "4100", "P-2301", "04.12.2026", false), "64,90", "");
        assertTrue(confirm.heading().contains("Schritt 3"), confirm.heading() + " " + confirm.errors());
        assertEquals("0", confirm.field("km"));
        Page claim = lastClaim(save(confirm));
        assertEquals("0", claim.field("km"));
        assertEquals("64,90", claim.field("total"));
    }

    @Test
    void c14_going_back_keeps_the_fields_and_a_box_can_be_unticked() {
        Browser anna = new Browser(ANNA);
        Page step2 = step1(anna, "Werksbesuch Jena", "4100", "P-2301", "05.12.2026", true);
        Page back = step2.click("Zurück");
        assertEquals("Werksbesuch Jena", back.form("Weiter").value("purpose"));
        assertEquals("05.12.2026", back.form("Weiter").value("tripDate"));
        assertTrue(back.form("Weiter").isTicked("overnight"));
        Page confirm = step2(back.form("Weiter").tick("overnight", false).submit("Weiter"), "20,00", "0");
        assertEquals("nein", confirm.field("overnight"));
        assertEquals("nein", lastClaim(save(confirm)).field("overnight"));
    }

    @Test
    void c15_a_claim_that_was_not_finished_is_still_there() {
        Browser anna = new Browser(ANNA);
        step1(anna, "Angefangen und liegen gelassen", "4100", "P-2301", "06.12.2026", false);
        Page again = newClaim(anna);
        assertEquals("Angefangen und liegen gelassen", again.form("Weiter").value("purpose"));
        again.form("Weiter").submit("Abbrechen");
    }

    @Test
    void c16_abbrechen_throws_the_unfinished_claim_away() {
        Browser anna = new Browser(ANNA);
        int before = count(anna);
        Page step2 = step1(anna, "Doch nicht gefahren", "4100", "P-2301", "07.12.2026", true);
        Page list = step2.form("Weiter").submit("Abbrechen");
        assertEquals("Reisekostenabrechnungen", list.heading());
        assertEquals(before, count(anna));
        Page fresh = newClaim(anna);
        assertEquals("", fresh.form("Weiter").value("purpose"));
        assertFalse(fresh.form("Weiter").isTicked("overnight"));
    }

    @Test
    void c17_after_a_claim_is_saved_the_next_one_starts_empty() {
        Browser anna = new Browser(ANNA);
        save(step2(step1(anna, "Erste von zweien", "4100", "P-2301", "08.12.2026", true), "11,00", "5"));
        Page fresh = newClaim(anna);
        assertEquals("", fresh.form("Weiter").value("purpose"));
        assertEquals("", fresh.form("Weiter").value("costCentre"));
        assertFalse(fresh.form("Weiter").isTicked("overnight"));
    }

    @Test
    void c18_the_confirmation_is_shown_once() {
        Browser anna = new Browser(ANNA);
        Page list = save(step2(step1(anna, "Bestätigung", "4100", "P-2301", "09.12.2026", false), "12,00", "0"));
        List<String> numbers = list.texts("td.number");
        assertEquals(List.of("Abrechnung " + numbers.get(numbers.size() - 1) + " wurde gespeichert."), list.texts("p.info"));
        assertEquals(List.of(), anna.get("/claims.do").texts("p.info"));
        assertEquals(List.of(), newClaim(anna).texts("p.info"));
    }

    @Test
    void c19_speichern_pressed_twice_stores_one_claim() {
        Browser anna = new Browser(ANNA);
        int before = count(anna);
        Page confirm = step2(step1(anna, "Doppelklick", "4100", "P-2301", "10.12.2026", false), "13,00", "0");
        Browser.Form form = confirm.form("Speichern");
        form.submit("Speichern");
        Page second = form.submit("Speichern");
        assertEquals(before + 1, count(anna), "claims after two clicks");
        assertEquals(List.of("Diese Abrechnung wurde bereits gespeichert."), second.errors());
    }

    // ---- receipts

    @Test
    void c20_a_receipt_comes_back_byte_for_byte() {
        Browser anna = new Browser(ANNA);
        byte[] scan = bytes(40_000);
        Page step2 = step1(anna, "Taxi zum Flughafen", "4100", "P-2301", "11.12.2026", false);
        Page confirm = step2.form("Weiter").type("amount", "48,00").type("km", "0")
                .choose("receipt", "taxi quittung.pdf", "application/pdf", scan).submit("Weiter");
        assertEquals("taxi quittung.pdf", confirm.field("receipt"));
        Page receipt = lastClaim(save(confirm)).click("Beleg");
        assertEquals(200, receipt.status());
        assertArrayEquals(scan, receipt.bytes());
        assertTrue(receipt.header("Content-Type").startsWith("application/pdf"), receipt.header("Content-Type"));
        assertTrue(receipt.header("Content-Disposition").contains("taxi quittung.pdf"), receipt.header("Content-Disposition"));
    }

    @Test
    void c21_a_scan_of_three_megabytes_is_accepted() {
        Browser anna = new Browser(ANNA);
        byte[] scan = bytes(3 * 1024 * 1024);
        Page step2 = step1(anna, "Hotelrechnung, gescannt", "4100", "P-2301", "12.12.2026", true);
        Page confirm = step2.form("Weiter").type("amount", "310,00").type("km", "0")
                .choose("receipt", "hotel.tif", "image/tiff", scan).submit("Weiter");
        assertEquals(200, confirm.status());
        assertTrue(confirm.heading().contains("Schritt 3"), confirm.heading() + " " + confirm.errors());
        assertArrayEquals(scan, lastClaim(save(confirm)).click("Beleg").bytes());
    }

    // ---- approval

    @Test
    void c22_an_approver_approves_a_claim() {
        Browser carla = new Browser(CARLA);
        Page claim = carla.get("/claims.do").click("RK-0004");
        assertEquals("offen", claim.field("status"));
        Page approved = claim.form("Genehmigen").submit("Genehmigen");
        assertEquals("Abrechnung RK-0004", approved.heading());
        assertEquals("genehmigt", approved.field("status"));
        assertEquals("carla", approved.field("approvedBy"));
        assertFalse(approved.hasButton("Genehmigen"));
    }

    @Test
    void c23_an_employee_cannot_approve_not_even_with_a_request_written_by_hand() {
        Browser anna = new Browser(ANNA);
        Page claim = anna.get("/claims.do").click("RK-0003");
        assertFalse(claim.hasButton("Genehmigen"));
        Page forged = anna.forge("/approve.do", newClaim(anna), Map.of("id", "3"));
        assertEquals("offen", new Browser(CARLA).get("/claims.do").click("RK-0003").field("status"));
        // Struts 1.3 answers 500 here (UnauthorizedActionException), a newer stack 403. Refused is refused.
        assertTrue(forged.status() == 403 || forged.status() == 500, "status " + forged.status());
    }

    // ---- addresses and errors

    @Test
    void c24_the_address_from_an_old_mail_opens_the_claim() {
        // The reminder mails of the last years link to /claim.do?id=5, without "method".
        Page claim = new Browser(ANNA).get("/claim.do?id=5");
        assertEquals(200, claim.status());
        assertEquals("Abrechnung RK-0005", claim.heading());
        assertEquals("1.234,50", claim.field("total"));
    }

    @Test
    void c25_a_claim_of_somebody_else_is_not_found() {
        Browser anna = new Browser(ANNA);
        assertEquals(List.of("Abrechnung nicht gefunden."), anna.get("/claim.do?method=show&id=2").errors());
        assertEquals(List.of("Abrechnung nicht gefunden."), anna.get("/claim.do?method=show&id=999").errors());
        assertEquals(List.of("Abrechnung nicht gefunden."), anna.get("/claim.do?method=receipt&id=2").errors());
    }

    @Test
    void c26_an_english_browser_types_and_reads_english_amounts() {
        Browser anna = new Browser(ANNA, "en-US");
        Page claim = lastClaim(save(step2(step1(anna, "Trade fair Birmingham", "4100", "P-2301", "13.12.2026", true),
                "1,050.75", "0")));
        assertEquals("1,050.75", claim.field("amount"));
        assertEquals("1.050,75", new Browser(ANNA).get("/claims.do").click(claim.heading().substring(11)).field("amount"));
    }

    static byte[] bytes(int length) {
        byte[] bytes = new byte[length];
        new Random(length).nextBytes(bytes);
        return bytes;
    }
}
