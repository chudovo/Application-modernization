#!/usr/bin/env bash
# Removes everything any environment of the case may have left on this machine, data included.
cd "$(dirname "$0")/.."; . scripts/env.sh
for name in shop staging; do
  docker rm -f "$name-proxy" "$name-app" "$name-db" >/dev/null 2>&1
  docker volume rm "$name-pgdata" >/dev/null 2>&1
  docker network rm "$name" >/dev/null 2>&1
done
rm -rf "$SHOP_SRV" first-port/terraform.tfstate* first-port/*.auto.tfvars after/terraform.tfstate* after/*.auto.tfvars after/staging.tfstate* after/secrets
true
