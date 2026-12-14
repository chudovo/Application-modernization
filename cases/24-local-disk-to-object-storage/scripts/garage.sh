#!/usr/bin/env bash
# A second S3-compatible store (Garage 2.1.0) on localhost:3900, for the record: it does not know conditional writes.
# Prints the two lines to export as AWS_ACCESS_KEY_ID and AWS_SECRET_ACCESS_KEY.
set -euo pipefail
config=$(mktemp)
cat > "$config" <<TOML
metadata_dir = "/var/lib/garage/meta"
data_dir = "/var/lib/garage/data"
db_engine = "sqlite"
replication_factor = 1
rpc_bind_addr = "0.0.0.0:3901"
rpc_public_addr = "127.0.0.1:3901"
rpc_secret = "$(openssl rand -hex 32)"
[s3_api]
s3_region = "garage"
api_bind_addr = "0.0.0.0:3900"
TOML
chmod 644 "$config"
docker run -d --name garage -p 3900:3900 -v "$config:/etc/garage.toml" dxflrs/garage:v2.1.0 > /dev/null
for _ in $(seq 1 30); do docker exec garage /garage status > /dev/null 2>&1 && break; sleep 1; done
g() { docker exec garage /garage "$@" 2> /dev/null; }
g layout assign -z dc1 -c 1G "$(g node id -q | cut -c1-16)" > /dev/null
g layout apply --version 1 > /dev/null
g bucket create attachments > /dev/null
g key create tests > /dev/null
g bucket allow --read --write --owner attachments --key tests > /dev/null
g key info --show-secret tests | awk '/Key ID/ {print "AWS_ACCESS_KEY_ID=" $NF} /Secret key/ {print "AWS_SECRET_ACCESS_KEY=" $NF}'
