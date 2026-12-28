<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="http://struts.apache.org/tags-html" prefix="html" %>
<%@ taglib uri="http://struts.apache.org/tags-bean" prefix="bean" %>
<%@ taglib uri="http://struts.apache.org/tags-logic" prefix="logic" %>
<html>
<head><title>Reisekosten</title></head>
<body>
<h1>Reisekostenabrechnungen</h1>
<html:errors/>
<html:messages id="message" message="true">
  <p class="info"><bean:write name="message"/></p>
</html:messages>
<p><html:link action="/new">Neue Abrechnung</html:link></p>
<table>
  <tr><th>Nummer</th><th>Mitarbeiter</th><th>Zweck</th><th>Reisedatum</th><th>Summe</th><th>Status</th></tr>
  <logic:iterate id="claim" name="claims">
    <tr class="claim">
      <td class="number"><html:link action="/claim?method=show" paramId="id" paramName="claim" paramProperty="id"><bean:write name="claim" property="number"/></html:link></td>
      <td class="owner"><bean:write name="claim" property="owner"/></td>
      <td class="purpose"><bean:write name="claim" property="purpose"/></td>
      <td class="tripDate"><bean:write name="claim" property="tripDate" format="dd.MM.yyyy"/></td>
      <td class="total"><bean:write name="claim" property="total" format="#,##0.00"/></td>
      <td class="status"><bean:write name="claim" property="status"/></td>
    </tr>
  </logic:iterate>
</table>
</body>
</html>
