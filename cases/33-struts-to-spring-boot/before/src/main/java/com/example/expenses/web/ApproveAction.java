package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.Action;
import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;
import org.apache.struts.action.ActionRedirect;

import com.example.expenses.ClaimDao;

/** Approves a claim. Who may do that is not written here: see roles="approver" in struts-config.xml. */
public class ApproveAction extends Action {

    public ActionForward execute(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) {
        int id = Integer.parseInt(request.getParameter("id"));
        ClaimDao dao = (ClaimDao) getServlet().getServletContext().getAttribute(StartupPlugIn.DAO);
        dao.approve(id, request.getRemoteUser());
        ActionRedirect redirect = new ActionRedirect(mapping.findForward("approved"));
        redirect.addParameter("id", String.valueOf(id));
        return redirect;
    }
}
