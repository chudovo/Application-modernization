<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="http://struts.apache.org/tags-html" prefix="html" %>
<%@ taglib uri="http://struts.apache.org/tags-bean" prefix="bean" %>
<%@ taglib uri="http://struts.apache.org/tags-logic" prefix="logic" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 3 von 3: prüfen und speichern</h1>
<dl>
  <dt>Zweck</dt><dd id="purpose"><bean:write name="claimForm" property="purpose"/></dd>
  <dt>Kostenstelle</dt><dd id="costCentre"><bean:write name="claimForm" property="costCentre"/></dd>
  <dt>Projekt</dt><dd id="project"><bean:write name="claimForm" property="project"/></dd>
  <dt>Reisedatum</dt><dd id="tripDate"><bean:write name="claimForm" property="tripDate"/></dd>
  <dt>Übernachtung</dt><dd id="overnight"><logic:equal name="claimForm" property="overnight" value="true">ja</logic:equal><logic:notEqual name="claimForm" property="overnight" value="true">nein</logic:notEqual></dd>
  <dt>Auslagen</dt><dd id="amount"><bean:write name="claimForm" property="amount"/></dd>
  <dt>Kilometer</dt><dd id="km"><bean:write name="claimForm" property="km"/></dd>
  <dt>Beleg</dt><dd id="receipt"><bean:write name="claimForm" property="receiptName"/></dd>
</dl>
<html:form action="/save">
  <p><html:submit>Speichern</html:submit></p>
</html:form>
<p><html:link action="/new">Zurück</html:link></p>
</body>
</html>
