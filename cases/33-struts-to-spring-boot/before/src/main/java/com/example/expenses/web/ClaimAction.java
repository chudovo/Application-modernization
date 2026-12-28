package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;
import org.apache.struts.actions.DispatchAction;

import com.example.expenses.Claim;
import com.example.expenses.ClaimDao;
import com.example.expenses.ClaimNotFoundException;
import com.example.expenses.Receipt;

/** /claim.do?method=show&id=5 and /claim.do?method=receipt&id=5. */
public class ClaimAction extends DispatchAction {

    /** Called when the request has no "method" parameter. */
    protected ActionForward unspecified(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                        HttpServletResponse response) throws Exception {
        return show(mapping, form, request, response);
    }

    public ActionForward show(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                              HttpServletResponse response) throws Exception {
        request.setAttribute("claim", find(request));
        return mapping.findForward("show");
    }

    public ActionForward receipt(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) throws Exception {
        Claim claim = find(request);
        Receipt receipt = dao().receipt(claim.getId());
        if (receipt == null) {
            throw new ClaimNotFoundException(request.getParameter("id"));
        }
        response.setContentType(receipt.type);
        response.setContentLength(receipt.bytes.length);
        response.setHeader("Content-Disposition", "attachment; filename=\"" + receipt.name + "\"");
        response.getOutputStream().write(receipt.bytes);
        return null;
    }

    private Claim find(HttpServletRequest request) throws ClaimNotFoundException {
        String id = request.getParameter("id");
        Claim claim;
        try {
            claim = dao().find(Integer.parseInt(id));
        } catch (NumberFormatException e) {
            claim = null;
        }
        if (claim == null || !(request.isUserInRole("approver") || claim.getOwner().equals(request.getRemoteUser()))) {
            throw new ClaimNotFoundException(id);
        }
        return claim;
    }

    private ClaimDao dao() {
        return (ClaimDao) getServlet().getServletContext().getAttribute(StartupPlugIn.DAO);
    }
}
