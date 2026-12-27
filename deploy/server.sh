#!/bin/sh
# Puts the server and the web version on ocivm0. Run it from the project folder, in Git Bash.
set -e
(cd server && npm test)
tar -C server --exclude=node_modules --exclude=test -cf - . | ssh ocivm0 'set -e; cd /srv/myapps/app; tar -xf -
  K="sudo -n k3s kubectl -n myapps"; $K rollout restart deploy/myapps; $K rollout status deploy/myapps --timeout=90s'
