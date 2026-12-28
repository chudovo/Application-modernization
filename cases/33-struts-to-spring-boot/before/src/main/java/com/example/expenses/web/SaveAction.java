package com.example.expenses.web;

import java.text.SimpleDateFormat;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.Action;
import org.apache.struts.action.ActionErrors;
import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;
import org.apache.struts.action.ActionMessage;
import org.apache.struts.action.ActionMessages;

import com.example.expenses.Claim;
import com.example.expenses.ClaimDao;
import com.example.expenses.Money;
import com.example.expenses.Receipt;

/** Step 3: the user has seen the summary and presses "Speichern". */
public class SaveAction extends Action {

    public ActionForward execute(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) throws Exception {
        if (!isTokenValid(request, true)) {
            ActionErrors errors = new ActionErrors();
            errors.add(ActionMessages.GLOBAL_MESSAGE, new ActionMessage("error.claim.duplicate"));
            saveErrors(request.getSession(), errors);
            return mapping.findForward("saved");
        }
        ClaimForm entered = (ClaimForm) form;
        Claim claim = new Claim();
        claim.setOwner(request.getRemoteUser());
        claim.setPurpose(entered.getPurpose());
        claim.setCostCentre(entered.getCostCentre());
        claim.setProject(entered.getProject().length() == 0 ? null : entered.getProject());
        claim.setTripDate(new SimpleDateFormat("dd.MM.yyyy").parse(entered.getTripDate()));
        claim.setOvernight(entered.isOvernight());
        claim.setAmount(Money.parse(entered.getAmount(), getLocale(request)));
        claim.setKm(entered.getKm());
        Receipt receipt = entered.getReceiptBytes() == null ? null
                : new Receipt(entered.getReceiptName(), entered.getReceiptType(), entered.getReceiptBytes());

        ClaimDao dao = (ClaimDao) getServlet().getServletContext().getAttribute(StartupPlugIn.DAO);
        dao.insert(claim, receipt);

        request.getSession().removeAttribute(mapping.getName());
        ActionMessages messages = new ActionMessages();
        messages.add(ActionMessages.GLOBAL_MESSAGE, new ActionMessage("claim.saved", claim.getNumber()));
        saveMessages(request.getSession(), messages);
        return mapping.findForward("saved");
    }
}
