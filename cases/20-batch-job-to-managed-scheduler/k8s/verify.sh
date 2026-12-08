#!/usr/bin/env bash
# Runs after/k8s/cronjob.yaml on a real Kubernetes API (a kind cluster) and checks what the scheduler does with it.
# Expects: kubectl pointing at the cluster, the image billing:after loaded into it.
# The clock is the real one here: orders are delivered "yesterday at noon in Germany", whenever this runs.
set -euo pipefail
cd "$(dirname "$0")/.."

sql() { kubectl exec -i deploy/postgres -- psql -U billing -d billing -v ON_ERROR_STOP=1 -qAt "$@"; }
say() { echo; echo "== $*"; }
fail() { echo "FAILED: $*"; kubectl get jobs,pods; exit 1; }

# An empty database with the old tables, the migration, and $1 orders delivered yesterday.
reset() {
  kubectl delete jobs --all --wait=true >/dev/null
  sql -c "SET client_min_messages = warning; DROP SCHEMA public CASCADE; CREATE SCHEMA public;" < /dev/null
  sql < db/schema.sql
  sql < after/db/migrate.sql
  sql -v n="$1" <<'SQL'
INSERT INTO customers (id, name) VALUES (1, 'Müller & Söhne GmbH');
INSERT INTO orders (id, customer_id, status, delivered_at)
SELECT n, 1, 'delivered',
       (date_trunc('day', now() AT TIME ZONE 'Europe/Berlin') - interval '12 hours' + n * interval '1 minute') AT TIME ZONE 'Europe/Berlin'
FROM generate_series(1, :n) AS n;
INSERT INTO order_lines (order_id, position, sku, quantity, unit_price)
SELECT n, 1, 'A-100', 1, 10 * n FROM generate_series(1, :n) AS n;
SQL
}

# invoices | orders with an invoice | delivered orders without one
billed() { sql -c "SELECT count(*) || '|' || count(DISTINCT order_id) || '|' || (SELECT count(*) FROM orders WHERE status = 'delivered' AND invoice_id IS NULL) FROM invoices" < /dev/null; }
expect_billed() { local got; got=$(billed); echo "invoices|orders billed|orders left: $got"; [ "$got" = "$1|$1|0" ] || fail "expected $1|$1|0"; }
work_per_order() { kubectl set env cronjob/billing-nightly BILLING_ORDER_DELAY_MS="$1" >/dev/null; }

say "Setup"
kubectl apply -f k8s/postgres.yaml
kubectl rollout status deploy/postgres --timeout=180s
kubectl create secret generic billing-db --from-literal=connection="Host=postgres;Database=billing;Username=billing;Password=billing" --dry-run=client -o yaml | kubectl apply -f -
kubectl apply -f after/k8s/cronjob.yaml
kubectl get cronjob billing-nightly -o jsonpath='schedule {.spec.schedule} in {.spec.timeZone}, concurrencyPolicy {.spec.concurrencyPolicy}{"\n"}'

say "K1 A Job made from the CronJob bills yesterday and completes"
reset 20
kubectl create job k1 --from=cronjob/billing-nightly
kubectl wait --for=condition=complete job/k1 --timeout=180s
kubectl logs job/k1
expect_billed 20
kubectl logs job/k1 | grep -q '"invoices":20' || fail "no log line with 20 invoices"

say "K2 Two Jobs at the same moment: both complete, every order is billed once"
reset 40
work_per_order 250
kubectl create job k2a --from=cronjob/billing-nightly
kubectl create job k2b --from=cronjob/billing-nightly
kubectl wait --for=condition=complete job/k2a job/k2b --timeout=240s
expect_billed 40
kubectl logs job/k2a; kubectl logs job/k2b
(kubectl logs job/k2a; kubectl logs job/k2b) | grep -q 'Another run holds the lock' || fail "neither run reported the lock"

say "K3 The pod is deleted in the middle of the run: the Job starts another pod, every order is billed once"
reset 40
kubectl create job k3 --from=cronjob/billing-nightly
for _ in $(seq 1 120); do [ "$(sql -c 'SELECT count(*) FROM invoices' < /dev/null)" -ge 8 ] && break; sleep 0.5; done
first=$(kubectl get pods -l job-name=k3 -o jsonpath='{.items[0].metadata.name}')
echo "deleting $first with $(sql -c 'SELECT count(*) FROM invoices' < /dev/null) of 40 orders billed"
kubectl delete pod "$first" --wait=true
echo "billed when the pod was gone: $(sql -c 'SELECT count(*) FROM invoices' < /dev/null) of 40"
kubectl wait --for=condition=complete job/k3 --timeout=240s
kubectl get pods -l job-name=k3
second=$(kubectl get pods -l job-name=k3 --field-selector=status.phase=Succeeded -o jsonpath='{.items[0].metadata.name}')
[ -n "$second" ] && [ "$second" != "$first" ] || fail "the Job did not finish in a second pod"
kubectl logs "$second"
expect_billed 40

say "K4 The schedule starts a run by itself, holds the next one back while it is running, and starts it afterwards"
reset 30
work_per_order 3000       # the run takes about 90 seconds, so at least one more scheduled minute passes during it
kubectl patch cronjob billing-nightly --type merge -p '{"spec":{"schedule":"* * * * *"}}' >/dev/null
scheduled=""
for _ in $(seq 1 90); do
  scheduled=$(kubectl get jobs -o jsonpath='{range .items[?(@.metadata.ownerReferences[0].kind=="CronJob")]}{.metadata.name}{"\n"}{end}' | head -1)
  [ -n "$scheduled" ] && break; sleep 1
done
[ -n "$scheduled" ] || fail "the schedule did not start a Job within 90 seconds"
echo "started by the schedule: $scheduled at $(date -u +%H:%M:%S) UTC"
while [ "$(kubectl get job "$scheduled" -o jsonpath='{.status.succeeded}')" != "1" ]; do
  [ -z "$(kubectl get job "$scheduled" -o jsonpath='{.status.conditions[?(@.type=="Failed")].status}')" ] || fail "the scheduled Job failed"
  sleep 2
done
kubectl patch cronjob billing-nightly --type merge -p '{"spec":{"suspend":true}}' >/dev/null
sleep 5
kubectl wait --for=condition=complete jobs --all --timeout=120s >/dev/null
started=$(kubectl get job "$scheduled" -o jsonpath='{.status.startTime}')
finished=$(kubectl get job "$scheduled" -o jsonpath='{.status.completionTime}')
echo "ran from $started to $finished"
# The minute that passed during the run: the controller must have refused it, and may start it late afterwards.
kubectl get events --field-selector reason=JobAlreadyActive -o jsonpath='{range .items[*]}{.reason}: {.message}{"\n"}{end}' | sort -u
[ -n "$(kubectl get events --field-selector reason=JobAlreadyActive -o name)" ] || fail "no JobAlreadyActive event: the controller never had to hold a run back"
for other in $(kubectl get jobs -o jsonpath='{range .items[*]}{.metadata.name}{"\n"}{end}' | grep -v "^$scheduled$"); do
  other_started=$(kubectl get job "$other" -o jsonpath='{.status.startTime}')
  echo "next run $other started at $other_started"
  [[ "$other_started" > "$finished" || "$other_started" == "$finished" ]] || fail "$other was started while $scheduled was running"
  kubectl logs "job/$other"
done
expect_billed 30
kubectl patch cronjob billing-nightly --type merge -p '{"spec":{"schedule":"30 0 * * *","suspend":false}}' >/dev/null

say "K5 A run that cannot reach the database: the Job is marked Failed after its retries"
reset 5
work_per_order 0
kubectl create secret generic billing-db --from-literal=connection="Host=no-such-host;Database=billing;Username=billing;Password=billing;Timeout=3" --dry-run=client -o yaml | kubectl apply -f - >/dev/null
kubectl create job k5 --from=cronjob/billing-nightly
kubectl wait --for=condition=failed job/k5 --timeout=300s
kubectl get pods -l job-name=k5
echo "pods failed: $(kubectl get job k5 -o jsonpath='{.status.failed}'), reason: $(kubectl get job k5 -o jsonpath='{.status.conditions[?(@.type=="Failed")].reason}')"
kubectl logs "$(kubectl get pods -l job-name=k5 -o jsonpath='{.items[0].metadata.name}')" | cut -c1-160
[ "$(billed)" = "0|0|5" ] || fail "something was billed"

echo; echo "All Kubernetes checks passed."
