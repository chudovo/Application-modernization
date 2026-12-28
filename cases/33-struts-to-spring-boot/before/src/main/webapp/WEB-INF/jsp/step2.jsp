<%@ page contentType="text/html; charset=UTF-8" pageEncoding="UTF-8" %>
<%@ taglib uri="http://struts.apache.org/tags-html" prefix="html" %>
<%@ taglib uri="http://struts.apache.org/tags-bean" prefix="bean" %>
<%@ taglib uri="http://struts.apache.org/tags-logic" prefix="logic" %>
<html>
<head><title>Neue Abrechnung</title></head>
<body>
<h1>Neue Abrechnung, Schritt 2 von 3: die Kosten</h1>
<html:errors/>
<html:form action="/step2" enctype="multipart/form-data">
  <html:hidden property="page" value="2"/>
  <p><label>Auslagen in Euro <html:text property="amount" size="10"/></label></p>
  <p><label>Kilometer mit dem eigenen Wagen <html:text property="km" size="5"/></label></p>
  <p><label>Beleg <html:file property="receipt"/></label></p>
  <p><html:submit>Weiter</html:submit> <html:cancel>Abbrechen</html:cancel></p>
</html:form>
<p><html:link action="/new">Zurück</html:link></p>
</body>
</html>
