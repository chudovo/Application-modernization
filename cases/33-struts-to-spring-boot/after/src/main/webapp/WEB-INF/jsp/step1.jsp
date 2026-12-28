<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="jakarta.tags.core" prefix="c" %>
<%@ taglib uri="jakarta.tags.fmt" prefix="fmt" %>
<%@ taglib uri="http://www.springframework.org/tags" prefix="spring" %>
<%@ taglib uri="http://www.springframework.org/tags/form" prefix="form" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 1 von 3: die Reise</h1>
<spring:hasBindErrors name="claimForm">
  <ul class="errors">
    <c:forEach items="${errors.allErrors}" var="error"><li><spring:message message="${error}"/></li></c:forEach>
  </ul>
</spring:hasBindErrors>
<form:form modelAttribute="claimForm" servletRelativeAction="/step1.do" method="post">
  <p><label>Zweck <form:input path="purpose" size="60"/></label></p>
  <p><label>Kostenstelle <form:input path="costCentre" size="4"/></label></p>
  <p><label>Projekt (falls vorhanden) <form:input path="project" size="6"/></label></p>
  <p><label>Reisedatum (TT.MM.JJJJ) <form:input path="tripDate" size="10"/></label></p>
  <p><label><form:checkbox path="overnight"/> mit Übernachtung</label></p>
  <p><input type="submit" value="Weiter"/> <input type="submit" name="cancel" value="Abbrechen"/></p>
</form:form>
</body>
</html>
