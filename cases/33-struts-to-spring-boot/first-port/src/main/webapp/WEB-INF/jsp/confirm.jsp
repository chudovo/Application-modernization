<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="jakarta.tags.core" prefix="c" %>
<%@ taglib uri="jakarta.tags.fmt" prefix="fmt" %>
<%@ taglib uri="http://www.springframework.org/tags" prefix="spring" %>
<%@ taglib uri="http://www.springframework.org/tags/form" prefix="form" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 3 von 3: prüfen und speichern</h1>
<dl>
  <dt>Zweck</dt><dd id="purpose">${claimForm.purpose}</dd>
  <dt>Kostenstelle</dt><dd id="costCentre">${claimForm.costCentre}</dd>
  <dt>Projekt</dt><dd id="project">${claimForm.project}</dd>
  <dt>Reisedatum</dt><dd id="tripDate">${claimForm.tripDate}</dd>
  <dt>Übernachtung</dt><dd id="overnight">${claimForm.overnight ? 'ja' : 'nein'}</dd>
  <dt>Auslagen</dt><dd id="amount">${claimForm.amount}</dd>
  <dt>Kilometer</dt><dd id="km">${claimForm.km}</dd>
  <dt>Beleg</dt><dd id="receipt">${claimForm.receiptName}</dd>
</dl>
<form:form servletRelativeAction="/save.do" method="post">
  <p><input type="submit" value="Speichern"/></p>
</form:form>
<p><a href="<c:url value="/new.do"/>">Zurück</a></p>
</body>
</html>
