<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="http://struts.apache.org/tags-html" prefix="html" %>
<%@ taglib uri="http://struts.apache.org/tags-bean" prefix="bean" %>
<%@ taglib uri="http://struts.apache.org/tags-logic" prefix="logic" %>
<html>
<head><title>Abrechnung <bean:write name="claim" property="number"/></title></head>
<body>
<h1>Abrechnung <bean:write name="claim" property="number"/></h1>
<dl>
  <dt>Mitarbeiter</dt><dd id="owner"><bean:write name="claim" property="owner"/></dd>
  <dt>Zweck</dt><dd id="purpose"><bean:write name="claim" property="purpose"/></dd>
  <dt>Kostenstelle</dt><dd id="costCentre"><bean:write name="claim" property="costCentre"/></dd>
  <dt>Projekt</dt><dd id="project"><bean:write name="claim" property="project"/></dd>
  <dt>Reisedatum</dt><dd id="tripDate"><bean:write name="claim" property="tripDate" format="dd.MM.yyyy"/></dd>
  <dt>Übernachtung</dt><dd id="overnight"><logic:equal name="claim" property="overnight" value="true">ja</logic:equal><logic:notEqual name="claim" property="overnight" value="true">nein</logic:notEqual></dd>
  <dt>Auslagen</dt><dd id="amount"><bean:write name="claim" property="amount" format="#,##0.00"/></dd>
  <dt>Kilometer</dt><dd id="km"><bean:write name="claim" property="km"/></dd>
  <dt>Summe</dt><dd id="total"><bean:write name="claim" property="total" format="#,##0.00"/></dd>
  <dt>Status</dt><dd id="status"><bean:write name="claim" property="status"/></dd>
  <dt>Genehmigt von</dt><dd id="approvedBy"><bean:write name="claim" property="approvedBy"/></dd>
</dl>
<logic:equal name="claim" property="receiptPresent" value="true">
  <p><html:link action="/claim?method=receipt" paramId="id" paramName="claim" paramProperty="id">Beleg</html:link>
    (<bean:write name="claim" property="receiptName"/>)</p>
</logic:equal>
<logic:present role="approver">
  <logic:equal name="claim" property="open" value="true">
    <bean:define id="claimId" name="claim" property="id" type="java.lang.Integer"/>
    <html:form action="/approve">
      <html:hidden property="id" value="<%= claimId.toString() %>"/>
      <html:submit>Genehmigen</html:submit>
    </html:form>
  </logic:equal>
</logic:present>
<p><html:link action="/claims">Zur Liste</html:link></p>
</body>
</html>
