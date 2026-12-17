#!/usr/bin/env bash
# Writes the three passwords into after/secrets/, one file each. On a real server this is the one
# manual step that stays: someone copies them from the password manager. Only the owner can enter
# the directory; the files are mounted into the containers one by one.
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh
umask 077; mkdir -p after/secrets; chmod 700 after/secrets
printf '%s\n' "$SHOP_SUPER_PASSWORD" > after/secrets/postgres
printf '%s\n' "$SHOP_APP_PASSWORD" > after/secrets/shop_app
printf '%s\n' "$SHOP_REPORT_PASSWORD" > after/secrets/shop_report
chmod 644 after/secrets/*
