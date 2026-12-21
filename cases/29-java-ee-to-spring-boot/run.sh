#!/usr/bin/env bash
# Starts one version of the application on a freshly restored database and runs the contract against it.
#   ./run.sh before|first-port|after [contract|scale]
# "scale" starts a second instance of a Spring Boot version on the next port and runs ScaleTest against the two.
# JAVA8_HOME and JAVA21_HOME must point to the two JDKs. psql, curl and unzip must be on the PATH.
set -euo pipefail
cd "$(dirname "$0")"

version="${1:?usage: run.sh before|first-port|after}"
groups="${2:-contract}"
port="${SEMINARS_PORT:-18080}"
db_host="${SEMINARS_DB_HOST:-localhost}"
db_port="${SEMINARS_DB_PORT:-54329}"
export SEMINARS_DB_URL="jdbc:postgresql://$db_host:$db_port/seminars"
export SEMINARS_DB_USER=seminars SEMINARS_DB_PASSWORD="${SEMINARS_DB_PASSWORD:-seminars}"
export PGPASSWORD="$SEMINARS_DB_PASSWORD"

echo "== $version: restoring the database"
psql -q -v ON_ERROR_STOP=1 -h "$db_host" -p "$db_port" -U seminars -d seminars -f db/schema.sql 2>&1 | grep -v NOTICE || true

mkdir -p "$version/target"
log="$PWD/$version/target/server.log"
if [ "$version" = before ]; then
    export JAVA_HOME="${JAVA8_HOME:?}"
    echo "== before: building with $("$JAVA_HOME/bin/java" -version 2>&1 | grep -i version)"
    (cd before && mvn -q -B -DskipTests package)
    wildfly="$(before/server/setup.sh "$PWD/.server")"
    rm -rf "$wildfly"/standalone/deployments/* "$wildfly"/standalone/data "$wildfly"/standalone/tmp
    cp before/target/seminars.war "$wildfly/standalone/deployments/"
    # The old server runs in Europe/Berlin. A hold of two seconds instead of fifteen minutes, for the contract.
    JAVA_OPTS="-Xms64m -Xmx512m -Djava.net.preferIPv4Stack=true -Duser.timezone=Europe/Berlin -Dseminars.hold.seconds=2" \
        "$wildfly/bin/standalone.sh" -Djboss.http.port="$port" -Djboss.management.http.port=19990 > "$log" 2>&1 &
else
    export JAVA_HOME="${JAVA21_HOME:?}"
    echo "== $version: building with $("$JAVA_HOME/bin/java" -version 2>&1 | grep -i version)"
    (cd "$version" && mvn -q -B -DskipTests package)
    "$JAVA_HOME/bin/java" -Duser.timezone=Europe/Berlin -jar "$version/target/seminars.jar" \
        --server.port="$port" --seminars.hold.seconds=2 \
        --seminars.users="$PWD/users/application-users.properties" --seminars.roles="$PWD/users/application-roles.properties" \
        > "$log" 2>&1 &
fi
server=$!
second=
trap 'pkill -P $server 2>/dev/null || true; kill $server $second 2>/dev/null || true' EXIT
if [ "$groups" = scale ]; then
    "$JAVA_HOME/bin/java" -Duser.timezone=Europe/Berlin -jar "$version/target/seminars.jar" \
        --server.port="$((port + 1))" --seminars.hold.seconds=2 \
        --seminars.users="$PWD/users/application-users.properties" --seminars.roles="$PWD/users/application-roles.properties" \
        > "$version/target/server-2.log" 2>&1 &
    second=$!
fi

for _ in $(seq 1 120); do
    curl -fs "http://localhost:$port/api/health" > /dev/null 2>&1 && break
    kill -0 $server 2>/dev/null || { tail -40 "$log"; echo "the application did not start"; exit 1; }
    sleep 1
done
if [ -n "$second" ]; then
    for _ in $(seq 1 120); do
        curl -fs "http://localhost:$((port + 1))/api/health" > /dev/null 2>&1 && break
        sleep 1
    done
fi
grep -hoE "WildFly Full [0-9.]+Final .* started in [0-9]+ms|Started SeminarsApplication in [0-9.]+ seconds" "$log" | sed 's/^/== /' || true

echo "== $version: $groups"
rm -rf contract/target/surefire-reports
status=0
(cd contract && JAVA_HOME="${JAVA21_HOME:?}" SEMINARS_URL="http://localhost:$port" SEMINARS_URL_2="http://localhost:$((port + 1))" \
    mvn -q -B test "-Dgroups=$groups") || status=$?
grep -h "Tests run" contract/target/surefire-reports/*.txt
exit $status
