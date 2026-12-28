#!/usr/bin/env bash
# Starts one version of the application with the six claims the old one left behind and runs the checks against it.
#   ./run.sh before|first-port|after [contract|difference]
# JAVA8_HOME and JAVA21_HOME must point to the two JDKs. curl and unzip must be on the PATH.
set -euo pipefail
cd "$(dirname "$0")"

version="${1:?usage: run.sh before|first-port|after [contract|difference]}"
groups="${2:-contract}"
port="${EXPENSES_PORT:-18080}"

mkdir -p "$version/target"
log="$PWD/$version/target/server.log"
if [ "$version" = before ]; then
    export JAVA_HOME="${JAVA8_HOME:?}"
    echo "== before: building with $("$JAVA_HOME/bin/java" -version 2>&1 | grep -i ' version')"
    (cd before && mvn -q -B -DskipTests package)
    tomcat="$(before/server/setup.sh "$PWD/.server")"
    rm -rf "$tomcat"/webapps/* "$tomcat"/work/* "$tomcat"/logs/*
    cp before/target/expenses.war "$tomcat/webapps/"
    # The old server runs in Europe/Berlin with the default locale of its operating system.
    CATALINA_OPTS="-Xmx512m -Dexpenses.port=$port -Duser.timezone=Europe/Berlin" "$tomcat/bin/catalina.sh" run > "$log" 2>&1 &
else
    export JAVA_HOME="${JAVA21_HOME:?}"
    echo "== $version: building with $("$JAVA_HOME/bin/java" -version 2>&1 | grep -i ' version')"
    (cd "$version" && mvn -q -B -DskipTests package)
    "$JAVA_HOME/bin/java" -Xmx512m -Duser.timezone=Europe/Berlin -jar "$version/target/expenses.war" \
        --server.port="$port" --expenses.users="$PWD/users/tomcat-users.xml" > "$log" 2>&1 &
fi
server=$!
trap 'pkill -P $server 2>/dev/null || true; kill $server 2>/dev/null || true' EXIT

started=
for _ in $(seq 1 120); do
    [ "$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$port/expenses/claims.do" || true)" = 401 ] && { started=yes; break; }
    kill -0 $server 2>/dev/null || break
    sleep 1
done
[ -n "$started" ] || { tail -40 "$log"; echo "the application did not start"; exit 1; }
grep -hoE "Server startup in \[[0-9]+\] milliseconds|Started ExpensesApplication in [0-9.]+ seconds" "$log" | sed 's/^/== /' || true

echo "== $version: $groups"
rm -rf contract/target/surefire-reports
status=0
(cd contract && JAVA_HOME="${JAVA21_HOME:?}" EXPENSES_URL="http://localhost:$port/expenses" \
    mvn -q -B test "-Dgroups=$groups") || status=$?
grep -h "Tests run" contract/target/surefire-reports/*.txt || true
exit $status
