#!/usr/bin/env bash
# A second environment from the same files: other name, other ports, a state file of its own.
#   scripts/staging.sh apply -auto-approve
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/secrets.sh
exec scripts/tf.sh after "$@" -state=staging.tfstate -var name=staging -var port=8081 -var db_port=5433
