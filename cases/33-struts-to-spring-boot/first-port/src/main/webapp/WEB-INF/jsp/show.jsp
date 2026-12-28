<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="jakarta.tags.core" prefix="c" %>
<%@ taglib uri="jakarta.tags.fmt" prefix="fmt" %>
<%@ taglib uri="http://www.springframework.org/tags" prefix="spring" %>
<%@ taglib uri="http://www.springframework.org/tags/form" prefix="form" %>
<html>
<head><title>Abrechnung ${claim.number}</title></head>
<body>
<h1>Abrechnung ${claim.number}</h1>
<dl>
  <dt>Mitarbeiter</dt><dd id="owner">${claim.owner}</dd>
  <dt>Zweck</dt><dd id="purpose">${claim.purpose}</dd>
  <dt>Kostenstelle</dt><dd id="costCentre">${claim.costCentre}</dd>
  <dt>Projekt</dt><dd id="project">${claim.project}</dd>
  <dt>Reisedatum</dt><dd id="tripDate"><fmt:formatDate value="${claim.tripDate}" pattern="dd.MM.yyyy"/></dd>
  <dt>Übernachtung</dt><dd id="overnight">${claim.overnight ? 'ja' : 'nein'}</dd>
  <dt>Auslagen</dt><dd id="amount"><fmt:formatNumber value="${claim.amount}" pattern="#,##0.00"/></dd>
  <dt>Kilometer</dt><dd id="km">${claim.km}</dd>
  <dt>Summe</dt><dd id="total"><fmt:formatNumber value="${claim.total}" pattern="#,##0.00"/></dd>
  <dt>Status</dt><dd id="status">${claim.status}</dd>
  <dt>Genehmigt von</dt><dd id="approvedBy">${claim.approvedBy}</dd>
</dl>
<c:if test="${claim.receiptPresent}">
  <p><a href="<c:url value="/claim.do"><c:param name="method" value="receipt"/><c:param name="id" value="${claim.id}"/></c:url>">Beleg</a>
    (${claim.receiptName})</p>
</c:if>
<c:if test="${pageContext.request.isUserInRole('approver') and claim.open}">
  <form:form servletRelativeAction="/approve.do" method="post">
    <input type="hidden" name="id" value="${claim.id}"/>
    <input type="submit" value="Genehmigen"/>
  </form:form>
</c:if>
<p><a href="<c:url value="/claims.do"/>">Zur Liste</a></p>
</body>
</html>
