#!/usr/bin/env bash
# Builds the application image. It is the same image in every environment of the case.
set -euo pipefail
cd "$(dirname "$0")/.."; . scripts/env.sh
docker build -q -t "$SHOP_APP_IMAGE" app
