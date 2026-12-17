#!/usr/bin/env bash
# Runs terraform in first-port/ or after/ with the values of scripts/env.sh.
#   scripts/tf.sh first-port apply -auto-approve
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh
directory="$1"; shift
export CHECKPOINT_DISABLE=1 TF_IN_AUTOMATION=1 TF_CLI_ARGS_init="-input=false"
export TF_VAR_app_image="$SHOP_APP_IMAGE" TF_VAR_port="$SHOP_PORT" TF_VAR_db_port="$SHOP_DB_PORT"
if [ "$directory" = first-port ]; then
  export TF_VAR_super_password="$SHOP_SUPER_PASSWORD" TF_VAR_app_password="$SHOP_APP_PASSWORD" TF_VAR_report_password="$SHOP_REPORT_PASSWORD"
fi
if [ "$directory" = after ]; then
  export TF_VAR_secrets_dir="$PWD/after/secrets"
fi
if [ ! -d "$directory/.terraform" ]; then
  terraform -chdir="$directory" init -no-color > "$directory/.init.log" 2>&1 || { cat "$directory/.init.log"; exit 1; }
fi
exec terraform -chdir="$directory" "$@"
