#!/usr/bin/env bash
# What a team does when "terraform apply" stops with "name already in use" on the old server:
# remove the containers and the network that are in the way, keep the volume with the data, apply again.
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/tf.sh first-port apply -auto-approve -no-color 2>&1 | grep -E '^Error|^Apply' || true
docker rm -f shop-proxy shop-app shop-db >/dev/null
docker network rm shop >/dev/null
scripts/tf.sh first-port apply -auto-approve -no-color | grep -E '^Error|^Apply|pgdata'
