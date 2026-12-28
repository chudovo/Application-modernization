<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="http://struts.apache.org/tags-html" prefix="html" %>
<%@ taglib uri="http://struts.apache.org/tags-bean" prefix="bean" %>
<%@ taglib uri="http://struts.apache.org/tags-logic" prefix="logic" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 1 von 3: die Reise</h1>
<html:errors/>
<html:form action="/step1">
  <html:hidden property="page" value="1"/>
  <p><label>Zweck <html:text property="purpose" size="60"/></label></p>
  <p><label>Kostenstelle <html:text property="costCentre" size="4"/></label></p>
  <p><label>Projekt (falls vorhanden) <html:text property="project" size="6"/></label></p>
  <p><label>Reisedatum (TT.MM.JJJJ) <html:text property="tripDate" size="10"/></label></p>
  <p><label><html:checkbox property="overnight"/> mit Übernachtung</label></p>
  <p><html:submit>Weiter</html:submit> <html:cancel>Abbrechen</html:cancel></p>
</html:form>
</body>
</html>
