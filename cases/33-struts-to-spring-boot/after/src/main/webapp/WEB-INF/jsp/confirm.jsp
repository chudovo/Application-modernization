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
  <dt>Zweck</dt><dd id="purpose"><c:out value="${claimForm.purpose}"/></dd>
  <dt>Kostenstelle</dt><dd id="costCentre"><c:out value="${claimForm.costCentre}"/></dd>
  <dt>Projekt</dt><dd id="project"><c:out value="${claimForm.project}"/></dd>
  <dt>Reisedatum</dt><dd id="tripDate"><c:out value="${claimForm.tripDate}"/></dd>
  <dt>Übernachtung</dt><dd id="overnight">${claimForm.overnight ? 'ja' : 'nein'}</dd>
  <dt>Auslagen</dt><dd id="amount"><c:out value="${claimForm.amount}"/></dd>
  <dt>Kilometer</dt><dd id="km"><c:out value="${claimForm.km}"/></dd>
  <dt>Beleg</dt><dd id="receipt"><c:out value="${claimForm.receiptName}"/></dd>
</dl>
<form:form servletRelativeAction="/save.do" method="post">
  <input type="hidden" name="token" value="${sessionScope.formToken}"/>
  <p><input type="submit" value="Speichern"/></p>
</form:form>
<p><a href="<c:url value="/new.do"/>">Zurück</a></p>
</body>
</html>
