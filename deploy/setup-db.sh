#!/bin/bash
# Run once on ocivm0, in a real terminal:  ~/apps/myapps/setup-db.sh
set -euo pipefail
cd "$(dirname "$0")"
K="sudo k3s kubectl"
umask 077; out=$(mktemp); trap 'rm -f "$out"' EXIT
$K delete pod setup-db -n myapps --ignore-not-found >/dev/null 2>&1
$K run setup-db -n myapps --image=node:24-alpine --restart=Never --env=DB_HOST=10.0.1.218 --overrides='{"spec":{"containers":[{"name":"setup-db","image":"node:24-alpine","stdin":true,"tty":true,"command":["sleep","900"],"env":[{"name":"DB_HOST","value":"10.0.1.218"}],"volumeMounts":[{"name":"app","mountPath":"/app","readOnly":true},{"name":"me","mountPath":"/setup","readOnly":true}]}],"volumes":[{"name":"app","hostPath":{"path":"/srv/myapps/app"}},{"name":"me","hostPath":{"path":"/srv/myapps/setup"}}]}}' >/dev/null
$K wait -n myapps --for=condition=Ready pod/setup-db --timeout=90s >/dev/null
$K exec -it -n myapps setup-db -- sh -c 'node /setup/setup-db.mjs > /tmp/out'
$K exec -n myapps setup-db -- cat /tmp/out > "$out"
$K delete pod setup-db -n myapps --wait=false >/dev/null
python3 - "$out" <<'PY' | $K apply -f - >/dev/null
import json,sys
print(json.dumps({"apiVersion":"v1","kind":"Secret","metadata":{"name":"db","namespace":"myapps"},"stringData":json.load(open(sys.argv[1]))}))
PY
$K rollout restart -n myapps deploy/myapps >/dev/null
$K rollout status -n myapps deploy/myapps --timeout=120s && echo "The store is connected. You can close this window."
