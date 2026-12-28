#!/usr/bin/env bash
# Builds the server the old application runs on: Tomcat 9.0 (Servlet 4, javax) with what an administrator
# once configured by hand: the users and their roles in conf/tomcat-users.xml, and the port.
#   setup.sh <target directory>
# TOMCAT_ZIP may point to a downloaded Tomcat zip; otherwise Maven fetches it from Maven Central.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
version=9.0.125
target="${1:?usage: setup.sh <target directory>}"
tomcat="$target/apache-tomcat-$version"
[ -x "$tomcat/bin/catalina.sh" ] && [ -f "$tomcat/.configured" ] && { echo "$tomcat"; exit 0; }

mkdir -p "$target"
rm -rf "$tomcat"
zip="${TOMCAT_ZIP:-$target/tomcat-$version.zip}"
if [ ! -f "$zip" ]; then
    mvn -q -B dependency:copy -Dartifact=org.apache.tomcat:tomcat:$version:zip -DoutputDirectory="$target" >&2
fi
unzip -q "$zip" -d "$target"
chmod +x "$tomcat"/bin/*.sh
rm -rf "$tomcat"/webapps/*

cp "$here/../../users/tomcat-users.xml" "$tomcat/conf/tomcat-users.xml"
# The HTTP port comes from -Dexpenses.port; no shutdown port.
sed -i 's|<Server port="8005"|<Server port="-1"|; s|<Connector port="8080"|<Connector port="${expenses.port}"|' "$tomcat/conf/server.xml"

touch "$tomcat/.configured"
echo "$tomcat"
