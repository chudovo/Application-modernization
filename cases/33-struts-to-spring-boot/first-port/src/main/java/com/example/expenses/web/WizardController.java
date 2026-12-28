package com.example.expenses.web;

import java.io.IOException;
import java.security.Principal;
import java.sql.Date;
import java.time.LocalDate;
import java.time.format.DateTimeFormatter;
import java.util.Locale;

import jakarta.servlet.http.HttpSession;

import org.springframework.stereotype.Controller;
import org.springframework.validation.BindingResult;
import org.springframework.validation.annotation.Validated;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.ModelAttribute;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.SessionAttributes;
import org.springframework.web.multipart.MultipartFile;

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

    /** Opens step 1. If the session still holds a form that was not saved, the user goes on with it. */
    @GetMapping("/new.do")
    public String open() {
        return "step1";
    }

    @PostMapping(value = "/step1.do", params = "cancel")
    public String cancelStep1(HttpSession session) {
        session.removeAttribute("claimForm");
        return "redirect:/claims.do";
    }

    @PostMapping("/step1.do")
    public String step1(@Validated(ClaimForm.Step1.class) @ModelAttribute("claimForm") ClaimForm form,
                        BindingResult result) {
        return result.hasErrors() ? "step1" : "step2";
    }

    @PostMapping(value = "/step2.do", params = "cancel")
    public String cancelStep2(HttpSession session) {
        session.removeAttribute("claimForm");
        return "redirect:/claims.do";
    }

    /** The receipt is kept in the form until the claim is saved. */
    @PostMapping("/step2.do")
    public String step2(@Validated({ClaimForm.Step1.class, ClaimForm.Step2.class}) @ModelAttribute("claimForm") ClaimForm form,
                        BindingResult result, @RequestParam(required = false) MultipartFile receipt, Locale locale)
            throws IOException {
        if (!form.getAmount().isBlank() && Money.parse(form.getAmount(), locale) == null) {
            result.rejectValue("amount", "errors.number", "Auslagen ist keine Zahl.");
        }
        if (result.hasErrors()) {
            return "step2";
        }
        if (receipt != null && !receipt.isEmpty()) {
            form.setReceiptName(receipt.getOriginalFilename());
            form.setReceiptType(receipt.getContentType());
            form.setReceiptBytes(receipt.getBytes());
        }
        return "confirm";
    }

    /** Step 3: the user has seen the summary and presses "Speichern". */
    @PostMapping("/save.do")
    public String save(@ModelAttribute("claimForm") ClaimForm entered, Principal user, Locale locale, HttpSession session) {
        Claim claim = new Claim();
        claim.setOwner(user.getName());
        claim.setPurpose(entered.getPurpose());
        claim.setCostCentre(entered.getCostCentre());
        claim.setProject(entered.getProject().isEmpty() ? null : entered.getProject());
        claim.setTripDate(Date.valueOf(LocalDate.parse(entered.getTripDate(), DateTimeFormatter.ofPattern("dd.MM.yyyy"))));
        claim.setOvernight(entered.isOvernight());
        claim.setAmount(Money.parse(entered.getAmount(), locale));
        claim.setKm(entered.getKm());
        Receipt receipt = entered.getReceiptBytes() == null ? null
                : new Receipt(entered.getReceiptName(), entered.getReceiptType(), entered.getReceiptBytes());

        dao.insert(claim, receipt);

        session.removeAttribute("claimForm");
        session.setAttribute("info", "Abrechnung " + claim.getNumber() + " wurde gespeichert.");
        return "redirect:/claims.do";
    }
}
