package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.Action;
import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;

import com.example.expenses.ClaimDao;

/** The list: an employee sees the own claims, an approver sees all. */
public class ClaimListAction extends Action {

    public ActionForward execute(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) {
        ClaimDao dao = (ClaimDao) getServlet().getServletContext().getAttribute(StartupPlugIn.DAO);
        request.setAttribute("claims", dao.list(request.isUserInRole("approver") ? null : request.getRemoteUser()));
        return mapping.findForward("list");
    }
}
