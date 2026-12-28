package com.example.expenses.web;

import javax.servlet.http.HttpServletRequest;
import javax.servlet.http.HttpServletResponse;

import org.apache.struts.action.Action;
import org.apache.struts.action.ActionForm;
import org.apache.struts.action.ActionForward;
import org.apache.struts.action.ActionMapping;
import org.apache.struts.upload.FormFile;

/** Step 2 was filled in and is valid. The receipt is kept in the form until the claim is saved. */
public class Step2Action extends Action {

    public ActionForward execute(ActionMapping mapping, ActionForm form, HttpServletRequest request,
                                 HttpServletResponse response) throws Exception {
        if (isCancelled(request)) {
            request.getSession().removeAttribute(mapping.getName());
            return mapping.findForward("cancelled");
        }
        ClaimForm claim = (ClaimForm) form;
        FormFile receipt = claim.getReceipt();
        if (receipt != null && receipt.getFileSize() > 0) {
            claim.setReceiptName(receipt.getFileName());
            claim.setReceiptType(receipt.getContentType());
            claim.setReceiptBytes(receipt.getFileData());
            receipt.destroy();
        }
        claim.setReceipt(null);
        return mapping.findForward("confirm");
    }
}
