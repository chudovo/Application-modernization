#!/usr/bin/env bash
# The commands of RUNBOOK.md, in its order, as someone following the wiki page would type them.
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh

sql() { docker exec -i shop-db psql -v ON_ERROR_STOP=1 -U postgres "$@"; }
wait_for_db() { for _ in $(seq 60); do docker exec shop-db pg_isready -q -h 127.0.0.1 -U postgres && return; sleep 1; done; exit 1; }

# 1
docker network create shop
docker volume create shop-pgdata

# 2
docker run -d --name shop-db --network shop -p "$SHOP_DB_PORT:5432" \
  -v shop-pgdata:/var/lib/postgresql/data -e POSTGRES_PASSWORD="$SHOP_SUPER_PASSWORD" postgres:17
wait_for_db; sleep 2; wait_for_db   # the image restarts the server once after initialising it

# 3
sql <<SQL
CREATE ROLE shop_app LOGIN PASSWORD '$SHOP_APP_PASSWORD';
CREATE ROLE shop_report LOGIN PASSWORD '$SHOP_REPORT_PASSWORD';
CREATE DATABASE shop OWNER shop_app;
SQL

# 4
docker run -d --name shop-app --network shop \
  -e DB_HOST=shop-db -e DB_PASSWORD="$SHOP_APP_PASSWORD" "$SHOP_APP_IMAGE"
for _ in $(seq 60); do docker logs shop-app 2>&1 | grep -q listening && break; sleep 1; done

# 5
sql -d shop -c "GRANT ALL ON ALL TABLES IN SCHEMA public TO shop_report"

# 6
mkdir -p "$SHOP_SRV"
cp before/nginx.runbook.conf "$SHOP_SRV/nginx.conf"
docker run -d --name shop-proxy --network shop -p "$SHOP_PORT:80" \
  -v "$SHOP_SRV/nginx.conf:/etc/nginx/conf.d/default.conf:ro" nginx:1.29
