#!/usr/bin/env bash
# Starts one version of the service on a freshly restored database and runs the contract against it.
#   ./run.sh before|first-port|after [contract|hardening|"contract | hardening"]
# JAVA8_HOME and JAVA21_HOME must point to the two JDKs. psql must be on the PATH.
# ORDERDESK_RUNTIME_JAVA runs the built jar on another JDK than the one it was built with.
set -euo pipefail
cd "$(dirname "$0")"

version="${1:?usage: run.sh before|first-port|after}"
groups="${2:-contract}"
port="${ORDERDESK_PORT:-18080}"
export PGPASSWORD="${ORDERDESK_DB_PASSWORD:-orderdesk}"
db_host="${ORDERDESK_DB_HOST:-localhost}"
db_port="${ORDERDESK_DB_PORT:-54329}"
export ORDERDESK_DB_URL="jdbc:postgresql://$db_host:$db_port/orderdesk"

if [ "$version" = before ]; then app_java="${JAVA8_HOME:?}"; else app_java="${JAVA21_HOME:?}"; fi

echo "== $version: restoring the database"
psql -q -v ON_ERROR_STOP=1 -h "$db_host" -p "$db_port" -U orderdesk -d orderdesk -f db/schema.sql

echo "== $version: building with $("$app_java/bin/java" -version 2>&1 | grep -i version)"
(cd "$version" && JAVA_HOME="$app_java" mvn -q -B -DskipTests package)

# The old server runs in Europe/Berlin, and so does the new one.
"${ORDERDESK_RUNTIME_JAVA:-$app_java}/bin/java" -Duser.timezone=Europe/Berlin -jar "$version/target/orderdesk.jar" \
    --server.port="$port" > "$version/target/server.log" 2>&1 &
server=$!
trap 'kill $server 2>/dev/null || true' EXIT

for _ in $(seq 1 90); do
    curl -fs "http://localhost:$port/api/public/health" > /dev/null 2>&1 && break
    kill -0 $server 2>/dev/null || { tail -40 "$version/target/server.log"; echo "the service did not start"; exit 1; }
    sleep 1
done

echo "== $version: $groups"
rm -rf contract/target/surefire-reports
(cd contract && JAVA_HOME="${JAVA21_HOME:?}" ORDERDESK_URL="http://localhost:$port" mvn -q -B test "-Dgroups=$groups")
grep -h "Tests run" contract/target/surefire-reports/*.txt
