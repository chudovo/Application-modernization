#!/usr/bin/env bash
# Prepares a local PostgreSQL 16: logical decoding switched on, the roles of the case, an empty database.
# Run once. Needs sudo for the postgres account (on the GitHub runner and in most local installations).
set -euo pipefail
PSQL="sudo -u postgres psql -v ON_ERROR_STOP=1 -q"
if [ "$($PSQL -Atc 'show wal_level')" != logical ]; then
    $PSQL -c "alter system set wal_level = logical"
    sudo systemctl restart postgresql 2> /dev/null || sudo service postgresql restart
    until pg_isready -q; do sleep 1; done
fi
$PSQL <<'SQL'
select pg_drop_replication_slot(slot_name) from pg_replication_slots where database = 'shop' and not active;
drop database if exists shop;
drop role if exists shop, shipping, loyalty, mail, cdc, debezium;
-- the application and the three parts that become services
create role shop login password 'shop';
create role shipping login password 'shipping';
create role loyalty login password 'loyalty';
create role mail login password 'mail';
-- what the Debezium tutorial connects as: a superuser
create role debezium login superuser password 'debezium';
-- what the finished version connects as: may replicate, and read one table
create role cdc login replication password 'cdc';
create database shop owner shop;
SQL
echo "PostgreSQL $($PSQL -Atc 'show server_version'), wal_level $($PSQL -Atc 'show wal_level')"
