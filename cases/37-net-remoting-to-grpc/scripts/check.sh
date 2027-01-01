#!/usr/bin/env bash
# Starts the first port or the finished server, runs the checks and the timings against it, stops the server.
#   scripts/check.sh after D1,D2,D3
#   scripts/check.sh first-port N1,... E1,E2      (second list: checks that depend on timing and may fail)
set -u
cd "$(dirname "$0")/.."
target=$1; expect=${2:-}; may_fail=${3:-}
export LEASE_SECONDS=3 SLOW_SECONDS=8
case $target in
  after)      export PORT=5085 CERT_FILE=$PWD/after.cer;      server=after/Warehouse.Grpc ;;
  first-port) export PORT=5086 CERT_FILE=$PWD/first-port.cer; server=first-port/Warehouse.Grpc ;;
  *) echo "remoting needs .NET Framework: use scripts/check.ps1 on Windows"; exit 2 ;;
esac
log=$target.log
dotnet $server/bin/Release/net10.0/Warehouse.Grpc.dll > "$log" 2>&1 &
pid=$!
for i in $(seq 1 120); do grep -q Warehouse "$log" && break; sleep 0.5; done
cat "$log"

arguments=("$target" "https://localhost:$PORT")
[ -n "$expect" ] && arguments+=(--expect-failures "$expect")
[ -n "$may_fail" ] && arguments+=(--may-fail "$may_fail")
dotnet checks/bin/Release/net10.0/Checks.dll "${arguments[@]}"
result=$?
echo
dotnet checks/bin/Release/net10.0/Checks.dll "$target" "https://localhost:$PORT" bench
kill $pid
[ $result -ne 0 ] && tail -60 "$log"
exit $result
