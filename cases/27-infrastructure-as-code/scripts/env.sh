# Values shared by every script and test of the case. Source it: . scripts/env.sh
# The passwords are test values. On a real server they come from a password manager.
export SHOP_PORT="${SHOP_PORT:-8080}"          # the wiki says 80; the example stays off privileged ports
export SHOP_DB_PORT="${SHOP_DB_PORT:-5432}"
export SHOP_APP_IMAGE="${SHOP_APP_IMAGE:-shop-orders:1.4.2}"
export SHOP_SUPER_PASSWORD="${SHOP_SUPER_PASSWORD:-super-Zk4-secret}"
export SHOP_APP_PASSWORD="${SHOP_APP_PASSWORD:-app-Qm7-secret}"
export SHOP_REPORT_PASSWORD="${SHOP_REPORT_PASSWORD:-report-Lx2-secret}"
export SHOP_SRV="${SHOP_SRV:-/tmp/shop-srv}"   # stands in for /srv/shop on the server
