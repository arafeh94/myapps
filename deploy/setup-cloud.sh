#!/bin/bash
# Puts accounts and sync online. Run on ocivm0, in a real terminal:  ~/apps/myapps/setup-cloud.sh
# Running it again is safe: it renews the database login and the Google secret, keeps the master key,
# and asks again who may use Files (Enter leaves that as it is). Those addresses are only in the cluster's secret "cloud".
set -euo pipefail
cd "$(dirname "$0")"
K="sudo k3s kubectl -n myapps"; PUBLIC=https://apps.ngrol.de
[ -t 0 ] || { echo "Run this in a terminal."; exit 1; }
[ -f /srv/myapps/cloud/server.js ] || { echo "The server's files are missing: run deploy/cloud.sh on the PC first."; exit 1; }
DB_HOST=$($K get secret db -o jsonpath='{.data.DB_HOST}' | base64 -d); DB_NAME=$($K get secret db -o jsonpath='{.data.DB_NAME}' | base64 -d)
[[ "$DB_HOST" =~ ^[A-Za-z0-9.-]+$ && "$DB_NAME" =~ ^[A-Za-z0-9_]+$ ]] || { echo "The store's database settings are missing."; exit 1; }
CLIENT=$(sed -n 's/.*name: GOOGLE_WINDOWS, value: "\([^"]*\)".*/\1/p' cloud.yaml)
umask 077; out=$(mktemp); old=$(mktemp)
trap 'rm -f "$out" "$old"; $K delete pod setup-cloud --ignore-not-found --wait=false >/dev/null 2>&1 || true' EXIT
$K get secret cloud --ignore-not-found -o json > "$old"
HAS=$(python3 -c 'import json,sys; t=open(sys.argv[1]).read(); print("yes" if t.strip() and json.loads(t)["data"].get("MASTER_KEY") else "")' "$old")

NOW=$(python3 - "$old" <<'PY'
import base64,json,re,sys
t=open(sys.argv[1]).read(); a=[x for x in re.split(r"[\s,;]+",base64.b64decode(json.loads(t)["data"].get("FILES_PEOPLE","")).decode()) if x] if t.strip() else []
print("everybody" if "*" in a else f"{len(a)} account(s)" if a else "nobody")
PY
)

$K delete pod setup-cloud --ignore-not-found >/dev/null 2>&1
$K apply -f - >/dev/null <<POD
{"apiVersion":"v1","kind":"Pod","metadata":{"name":"setup-cloud"},"spec":{"restartPolicy":"Never","automountServiceAccountToken":false,
 "containers":[{"name":"setup","image":"node:24-alpine","command":["sleep","3600"],
  "env":[{"name":"DB_HOST","value":"$DB_HOST"},{"name":"DB_NAME","value":"$DB_NAME"},{"name":"GOOGLE_WINDOWS","value":"$CLIENT"},{"name":"HAS_KEY","value":"$HAS"},{"name":"FILES_NOW","value":"$NOW"}],
  "volumeMounts":[{"name":"app","mountPath":"/app","readOnly":true},{"name":"me","mountPath":"/setup","readOnly":true}]}],
 "volumes":[{"name":"app","hostPath":{"path":"/srv/myapps/cloud"}},{"name":"me","hostPath":{"path":"/srv/myapps/setup"}}]}}
POD
$K wait --for=condition=Ready pod/setup-cloud --timeout=90s >/dev/null
$K exec -it setup-cloud -- sh -c 'umask 077; node /setup/setup-cloud.mjs > /tmp/out'
$K exec setup-cloud -- cat /tmp/out > "$out"
python3 - "$out" "$old" <<'PY' | $K apply --server-side --force-conflicts -f - >/dev/null
import base64,json,sys
new=json.loads(open(sys.argv[1]).read().strip().splitlines()[-1]); t=open(sys.argv[2]).read()
data={k:base64.b64encode(v.encode()).decode() for k,v in new.items()}
if t.strip(): data={**json.loads(t)["data"],**data}
if "MASTER_KEY" not in data: sys.exit("The master key is missing.")
print(json.dumps({"apiVersion":"v1","kind":"Secret","metadata":{"name":"cloud","namespace":"myapps"},"data":data}))
PY
echo "Starting the server..."
$K apply -f cloud.yaml >/dev/null
$K rollout restart deploy/cloud >/dev/null
$K rollout status deploy/cloud --timeout=120s >/dev/null || { $K logs deploy/cloud --tail=15; exit 1; }
$K rollout restart deploy/myapps >/dev/null; $K rollout status deploy/myapps --timeout=120s >/dev/null
# the older address, for apps that still use it
sudo tailscale funnel --bg --https=10000 --set-path=/v1 http://127.0.0.1:8084/v1 >/dev/null
for i in 1 2 3 4 5 6; do
  a=$(curl -s -o /dev/null -w '%{http_code}' "$PUBLIC/v1/account" || true); b=$(curl -s -o /dev/null -w '%{http_code}' "$PUBLIC/api/apps?platform=windows" || true)
  [ "$a$b" = 401200 ] && { echo; echo "Accounts and sync are online, and the store still works. You can close this window."; exit 0; }; sleep 3
done
echo "The server runs, but the public address answers $a for accounts and $b for the store. Tell Claude."; exit 1
