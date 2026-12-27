#!/bin/sh
# Puts the accounts and sync server on ocivm0. Run it from the project folder, in Git Bash.
# The first time, run ~/apps/myapps/setup-cloud.sh there afterwards.
set -e
(cd cloud && npm ci --silent && npm test)
tar -C cloud --exclude=test -cf - . | ssh ocivm0 'set -e; umask 022; install -d -m 700 /srv/myapps/files; mkdir -p /srv/myapps/cloud.new; tar --no-same-permissions -C /srv/myapps/cloud.new -xf -; mkdir -p /srv/myapps/cloud; cp -r /srv/myapps/cloud.new/. /srv/myapps/cloud/; rm -r /srv/myapps/cloud.new'
tar -C deploy -cf - cloud.yaml setup-cloud.sh setup-cloud.mjs | ssh ocivm0 'set -e; cd ~/apps/myapps; tar -xf -; mv setup-cloud.mjs /srv/myapps/setup/; chmod 644 /srv/myapps/setup/setup-cloud.mjs; chmod 700 setup-cloud.sh
  K="sudo -n k3s kubectl -n myapps"; if $K get deploy cloud >/dev/null 2>&1; then $K apply -f cloud.yaml; $K rollout restart deploy/cloud; $K rollout status deploy/cloud --timeout=90s; else echo "Now run ~/apps/myapps/setup-cloud.sh there."; fi'
