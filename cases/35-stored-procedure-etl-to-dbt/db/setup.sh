#!/usr/bin/env bash
# Creates the two roles and the database of the case on a local PostgreSQL 16. Run it as a user who may sudo to
# postgres, or as postgres. Safe to run again.
set -euo pipefail
as_postgres() { if [ "$(id -un)" = postgres ]; then "$@"; elif [ "$(id -u)" = 0 ]; then su postgres -c "$(printf '%q ' "$@")"; else sudo -u postgres "$@"; fi; }
as_postgres psql -v ON_ERROR_STOP=1 -q <<'SQL'
DO $$ BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'etl') THEN CREATE ROLE etl LOGIN PASSWORD 'etl'; END IF;
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'reporting') THEN CREATE ROLE reporting LOGIN PASSWORD 'reporting'; END IF;
END $$;
SELECT 'CREATE DATABASE warehouse OWNER etl' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'warehouse') \gexec
SQL
