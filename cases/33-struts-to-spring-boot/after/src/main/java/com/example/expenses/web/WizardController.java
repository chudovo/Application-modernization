package com.example.expenses.web;

import java.io.IOException;
import java.security.Principal;
import java.sql.Date;
import java.util.Locale;

import jakarta.servlet.http.HttpSession;

import org.springframework.stereotype.Controller;
import org.springframework.validation.BindingResult;
import org.springframework.web.bind.WebDataBinder;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.InitBinder;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.SessionAttributes;
import org.springframework.web.bind.support.SessionStatus;
import org.springframework.web.multipart.MultipartFile;
import org.springframework.web.servlet.mvc.support.RedirectAttributes;

import com.example.expenses.Claim;
import com.example.expenses.ClaimDao;
import com.example.expenses.Money;
import com.example.expenses.Receipt;

/**
 * NewClaimAction, Step1Action, Step2Action and SaveAction of the Struts application.
 * scope="session" of the form bean is @SessionAttributes here.
 */
@Controller
@SessionAttributes("claimForm")
public class WizardController {

    private final ClaimDao dao;

    public WizardController(ClaimDao dao) {
        this.dao = dao;
    }

    /** As Struts did: if the session has no form yet, an empty one is made. */
    @ModelAttribute("claimForm")
    public ClaimForm claimForm() {
        return new ClaimForm();
    }

    /** Only what the pages show as fields comes from the request. The receipt is set by step2(). */
    @InitBinder("claimForm")
    public void fields(WebDataBinder binder) {
        binder.setAllowedFields("purpose", "costCentre", "project", "tripDate", "overnight", "amount", "km");
    }

    /** Opens step 1. If the session still holds a form that was not saved, the user goes on with it. */
    @GetMapping("/new.do")
    public String open(HttpSession session) {
        FormToken.issue(session);
        return "step1";
    }

    /**
     * "Abbrechen" on either step. The form leaves the session through SessionStatus:
     * session.removeAttribute() is undone by Spring, which stores the form again when the method returns.
     */
    @PostMapping(value = {"/step1.do", "/step2.do"}, params = "cancel")
    public String cancel(SessionStatus wizard) {
        wizard.setComplete();
        return "redirect:/claims.do";
    }

    @PostMapping("/step1.do")
    public String step1(@ModelAttribute("claimForm") ClaimForm form, BindingResult result) {
        ClaimRules.step1(form, result);
        return result.hasErrors() ? "step1" : "step2";
    }

    /** The receipt is kept in the form until the claim is saved. */
    @PostMapping("/step2.do")
    public String step2(@ModelAttribute("claimForm") ClaimForm form, BindingResult result,
                        @RequestParam(required = false) MultipartFile receipt, Locale locale) throws IOException {
        ClaimRules.step2(form, result, locale);
        if (result.hasErrors()) {
            return "step2";
        }
        // An int property of a Struts form showed 0 for a field left empty; the summary still does.
        form.setKm(String.valueOf(ClaimRules.km(form.getKm())));
        if (receipt != null && !receipt.isEmpty()) {
            form.setReceiptName(receipt.getOriginalFilename());
            form.setReceiptType(receipt.getContentType());
            form.setReceiptBytes(receipt.getBytes());
        }
        return "confirm";
    }

    /** Step 3: the user has seen the summary and presses "Speichern". */
    @PostMapping("/save.do")
    public String save(@ModelAttribute("claimForm") ClaimForm entered, @RequestParam(required = false) String token,
                       Principal user, Locale locale, HttpSession session, SessionStatus wizard, RedirectAttributes redirect) {
        if (!FormToken.use(session, token)) {
            redirect.addFlashAttribute("error", "Diese Abrechnung wurde bereits gespeichert.");
            return "redirect:/claims.do";
        }
        Claim claim = new Claim();
        claim.setOwner(user.getName());
        claim.setPurpose(entered.getPurpose());
        claim.setCostCentre(entered.getCostCentre());
        claim.setProject(entered.getProject().isEmpty() ? null : entered.getProject());
        claim.setTripDate(Date.valueOf(ClaimRules.date(entered.getTripDate())));
        claim.setOvernight(entered.isOvernight());
        claim.setAmount(Money.parse(entered.getAmount(), locale));
        claim.setKm(ClaimRules.km(entered.getKm()));
        Receipt receipt = entered.getReceiptBytes() == null ? null
                : new Receipt(entered.getReceiptName(), entered.getReceiptType(), entered.getReceiptBytes());

        dao.insert(claim, receipt);

        wizard.setComplete();
        // A flash attribute is shown on the next page and then it is gone, as a Struts message in the session was.
        redirect.addFlashAttribute("info", "Abrechnung " + claim.getNumber() + " wurde gespeichert.");
        return "redirect:/claims.do";
    }
}
