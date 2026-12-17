#!/usr/bin/env bash
# What was typed on the server after the wiki page was written. None of it reached the wiki.
# Each block is one incident; the dates and reasons are what the shell history and the ticket
# system would show. After this script the server is in the state the case calls "built by hand".
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh

sql() { docker exec -i shop-db psql -v ON_ERROR_STOP=1 -U postgres "$@"; }
wait_for_db() { for _ in $(seq 60); do docker exec shop-db pg_isready -q -h 127.0.0.1 -U postgres && return; sleep 1; done; exit 1; }

# 2022-03  Scanned delivery notes are rejected with 413. Edited the file on the server, reloaded nginx.
sed -i 's|listen 80;|listen 80;\n    client_max_body_size 20m;|' "$SHOP_SRV/nginx.conf"
docker restart shop-proxy >/dev/null   # in 2022 this was "nginx -s reload"; a bind-mounted file edited by sed needs the restart

# 2022-09  The application died at night and stayed down until the morning.
docker update --restart unless-stopped shop-db shop-app shop-proxy >/dev/null

# 2023-01  Disk full: container logs. Log options cannot be changed on a running container,
#          so the application container was removed and started again with two more flags.
docker rm -f shop-app >/dev/null
docker run -d --name shop-app --network shop --restart unless-stopped \
  --log-opt max-size=10m --log-opt max-file=3 \
  -e DB_HOST=shop-db -e DB_PASSWORD="$SHOP_APP_PASSWORD" "$SHOP_APP_IMAGE" >/dev/null
#          Then every page answered 502: nginx looks the name shop-app up once, when it starts, and the
#          new container had another address. Restarting the proxy fixed it. Nobody wrote that down either.
docker restart shop-proxy >/dev/null

# 2023-06  Release 1.3 brought search that tolerates typing mistakes. The DBA created the extension.
sql -d shop -c "CREATE EXTENSION pg_trgm"

# 2024-02  Security audit, two findings: the database port is open to the office network,
#          and the reporting login can change orders.
docker rm -f shop-db >/dev/null
docker run -d --name shop-db --network shop --restart unless-stopped -p "127.0.0.1:$SHOP_DB_PORT:5432" \
  -v shop-pgdata:/var/lib/postgresql/data -e POSTGRES_PASSWORD="$SHOP_SUPER_PASSWORD" postgres:17 >/dev/null
wait_for_db
docker restart shop-app shop-proxy >/dev/null   # the lesson of 2023: after replacing a container, restart what talks to it
for _ in $(seq 60); do docker logs --since 5s shop-app 2>&1 | grep -q listening && break; sleep 1; done
sql -d shop <<SQL
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM shop_report;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO shop_report;
ALTER DEFAULT PRIVILEGES FOR ROLE shop_app IN SCHEMA public GRANT SELECT ON TABLES TO shop_report;
SQL

# 2024-11  A report ran for forty minutes and held a lock the order entry was waiting for.
sql -c "ALTER ROLE shop_report SET statement_timeout = '30s'"

# 2025-05  The application grew until the kernel killed a process, and it chose PostgreSQL.
docker update --memory 256m --memory-swap 256m shop-app >/dev/null

# 2025-10  The daily report cut the day at one or two in the morning, depending on the season.
sql -c "ALTER DATABASE shop SET timezone = 'Europe/Berlin'"
