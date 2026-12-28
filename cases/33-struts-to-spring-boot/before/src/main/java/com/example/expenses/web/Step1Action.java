package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.Action;
import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;

/** Step 1 was filled in and is valid. */
public class Step1Action extends Action {

    public ActionForward execute(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) {
        if (isCancelled(request)) {
            request.getSession().removeAttribute(mapping.getName());
            return mapping.findForward("cancelled");
        }
        return mapping.findForward("step2");
    }
}
