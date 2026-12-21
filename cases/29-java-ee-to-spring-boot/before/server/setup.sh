#!/usr/bin/env bash
# Builds the server the old application runs on: WildFly 26.1.3 (Java EE 8) with what an administrator
# once configured by hand: the PostgreSQL driver, the data source, two users and their roles.
#   setup.sh <target directory>
# WILDFLY_ZIP may point to a downloaded wildfly-dist zip; otherwise Maven fetches it from Maven Central.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
target="${1:?usage: setup.sh <target directory>}"
wildfly="$target/wildfly-26.1.3.Final"
[ -x "$wildfly/bin/standalone.sh" ] && [ -f "$wildfly/.configured" ] && { echo "$wildfly"; exit 0; }

mkdir -p "$target"
rm -rf "$wildfly"
zip="${WILDFLY_ZIP:-$target/wildfly-dist-26.1.3.Final.zip}"
if [ ! -f "$zip" ]; then
    mvn -q -B dependency:copy -Dartifact=org.wildfly:wildfly-dist:26.1.3.Final:zip -DoutputDirectory="$target" >&2
fi
unzip -q "$zip" -d "$target"
mvn -q -B dependency:copy -Dartifact=org.postgresql:postgresql:42.7.8 -DoutputDirectory="$target" >&2

sed "s|\${POSTGRESQL_JAR}|$target/postgresql-42.7.8.jar|" "$here/configure.cli" > "$target/configure.cli"
"$wildfly/bin/jboss-cli.sh" --file="$target/configure.cli" >&2

# The passwords are stored as MD5(user:ApplicationRealm:password) in application-users.properties.
"$wildfly/bin/add-user.sh" -a -u clerk -p clerk-pass -g clerk >&2
"$wildfly/bin/add-user.sh" -a -u manager -p manager-pass -g manager >&2

touch "$wildfly/.configured"
echo "$wildfly"
