<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="jakarta.tags.core" prefix="c" %>
<%@ taglib uri="jakarta.tags.fmt" prefix="fmt" %>
<%@ taglib uri="http://www.springframework.org/tags" prefix="spring" %>
<%@ taglib uri="http://www.springframework.org/tags/form" prefix="form" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 2 von 3: die Kosten</h1>
<spring:hasBindErrors name="claimForm">
  <ul class="errors">
    <c:forEach items="${errors.allErrors}" var="error"><li><spring:message message="${error}"/></li></c:forEach>
  </ul>
</spring:hasBindErrors>
<form:form modelAttribute="claimForm" servletRelativeAction="/step2.do" method="post" enctype="multipart/form-data">
  <p><label>Auslagen in Euro <form:input path="amount" size="10"/></label></p>
  <p><label>Kilometer mit dem eigenen Wagen <form:input path="km" size="5"/></label></p>
  <p><label>Beleg <input type="file" name="receipt"/></label></p>
  <p><input type="submit" value="Weiter"/> <input type="submit" name="cancel" value="Abbrechen"/></p>
</form:form>
<p><a href="<c:url value="/new.do"/>">Zurück</a></p>
</body>
</html>
