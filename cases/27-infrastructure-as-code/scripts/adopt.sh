#!/usr/bin/env bash
# Puts the server that was built by hand under the configuration in after/, without rebuilding it.
#   scripts/adopt.sh            plan, show the summary, apply
#   scripts/adopt.sh --as-is    only the plan, without the preparation step (it fails; see the README)
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh

scripts/secrets.sh

# What Terraform has to take over: the IDs Docker gave to the objects typed by hand.
cp after/adoption/import.tf after/import.tf
cat > after/adopt.auto.tfvars <<TFVARS
existing = {
  network = "$(docker network inspect -f '{{.Id}}' shop)"
  db      = "$(docker inspect -f '{{.Id}}' shop-db)"
  app     = "$(docker inspect -f '{{.Id}}' shop-app)"
  proxy   = "$(docker inspect -f '{{.Id}}' shop-proxy)"
}
TFVARS
trap 'rm -f after/import.tf after/adopt.auto.tfvars after/adopt.tfplan' EXIT

if [ "${1:-}" != "--as-is" ]; then
  # The DBA typed '30s'. PostgreSQL stores it as typed, and the provider reads this setting as a
  # number of milliseconds: the import stops with a parse error. Same value, written as the provider writes it.
  docker exec shop-db psql -q -U postgres -c "ALTER ROLE shop_report SET statement_timeout = 30000"
fi

scripts/tf.sh after plan -no-color -out=adopt.tfplan > after/adopt.plan.txt 2>&1 || { grep -A3 '^Error' after/adopt.plan.txt; exit 1; }
grep -E '^  # .* (will be|must be) ' after/adopt.plan.txt
grep '^Plan:' after/adopt.plan.txt
[ "${1:-}" = "--as-is" ] && exit 0

docker volume inspect -f '{{.CreatedAt}}' shop-pgdata > after/volume-before.txt
python3 tests/outage.py 45 > after/outage.txt &
sleep 2
scripts/tf.sh after apply -no-color adopt.tfplan | grep -E '^Apply complete|^Error' 
wait
cat after/outage.txt
