<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="jakarta.tags.core" prefix="c" %>
<%@ taglib uri="jakarta.tags.fmt" prefix="fmt" %>
<%@ taglib uri="http://www.springframework.org/tags" prefix="spring" %>
<%@ taglib uri="http://www.springframework.org/tags/form" prefix="form" %>
<html>
<head><title>Reisekosten</title></head>
<body>
<h1>Reisekostenabrechnungen</h1>
<c:if test="${not empty error}">
  <ul class="errors"><li><c:out value="${error}"/></li></ul>
</c:if>
<c:if test="${not empty info}">
  <p class="info"><c:out value="${info}"/></p>
</c:if>
<p><a href="<c:url value="/new.do"/>">Neue Abrechnung</a></p>
<table>
  <tr><th>Nummer</th><th>Mitarbeiter</th><th>Zweck</th><th>Reisedatum</th><th>Summe</th><th>Status</th></tr>
  <c:forEach items="${claims}" var="claim">
    <tr class="claim">
      <td class="number"><a href="<c:url value="/claim.do"><c:param name="method" value="show"/><c:param name="id" value="${claim.id}"/></c:url>"><c:out value="${claim.number}"/></a></td>
      <td class="owner"><c:out value="${claim.owner}"/></td>
      <td class="purpose"><c:out value="${claim.purpose}"/></td>
      <td class="tripDate"><fmt:formatDate value="${claim.tripDate}" pattern="dd.MM.yyyy"/></td>
      <td class="total"><fmt:formatNumber value="${claim.total}" pattern="#,##0.00"/></td>
      <td class="status"><c:out value="${claim.status}"/></td>
    </tr>
  </c:forEach>
</table>
</body>
</html>
