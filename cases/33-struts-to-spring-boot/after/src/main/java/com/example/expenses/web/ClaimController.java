package com.example.expenses.web;

import java.io.IOException;
import java.security.Principal;

import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;

import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.ExceptionHandler;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestParam;

import com.example.expenses.Claim;
import com.example.expenses.ClaimDao;
import com.example.expenses.ClaimNotFoundException;
import com.example.expenses.Receipt;

/** ClaimListAction, ClaimAction and ApproveAction of the Struts application. The addresses are the old ones. */
@Controller
public class ClaimController {

    private final ClaimDao dao;

    public ClaimController(ClaimDao dao) {
        this.dao = dao;
    }

    /** The list: an employee sees the own claims, an approver sees all. */
    @GetMapping("/claims.do")
    public String list(HttpServletRequest request, Model model) {
        model.addAttribute("claims", dao.list(request.isUserInRole("approver") ? null : request.getRemoteUser()));
        return "list";
    }

    /**
     * /claim.do?method=show&id=5, and also /claim.do?id=5: the Struts action had a method "unspecified"
     * for a request without "method", and the reminder mails of many years link that way.
     */
    @GetMapping("/claim.do")
    public String show(HttpServletRequest request, Model model) throws ClaimNotFoundException {
        model.addAttribute("claim", find(request));
        return "show";
    }

    @GetMapping(value = "/claim.do", params = "method=receipt")
    public void receipt(HttpServletRequest request, HttpServletResponse response)
            throws ClaimNotFoundException, IOException {
        Claim claim = find(request);
        Receipt receipt = dao.receipt(claim.getId());
        if (receipt == null) {
            throw new ClaimNotFoundException(request.getParameter("id"));
        }
        response.setContentType(receipt.type);
        response.setContentLength(receipt.bytes.length);
        response.setHeader("Content-Disposition", "attachment; filename=\"" + receipt.name + "\"");
        response.getOutputStream().write(receipt.bytes);
    }

    @PostMapping("/approve.do")
    public String approve(@RequestParam int id, Principal user) {
        dao.approve(id, user.getName());
        return "redirect:/claim.do?method=show&id=" + id;
    }

    /** global-exceptions in struts-config.xml */
    @ExceptionHandler(ClaimNotFoundException.class)
    public String notFound() {
        return "error";
    }

    private Claim find(HttpServletRequest request) throws ClaimNotFoundException {
        String id = request.getParameter("id");
        Claim claim;
        try {
            claim = dao.find(Integer.parseInt(id));
        } catch (NumberFormatException e) {
            claim = null;
        }
        if (claim == null || !(request.isUserInRole("approver") || claim.getOwner().equals(request.getRemoteUser()))) {
            throw new ClaimNotFoundException(id);
        }
        return claim;
    }
}
