#!/usr/bin/env bash
# Installs or updates Matrix on the server: backup, newest code of the checked-out branch, build, migrate, start.
set -euo pipefail
. "$(dirname "$0")/lib.sh"
require_production_stack
if [ -n "$($COMPOSE ps -q --status running db)" ]; then deploy/hetzner/backup.sh; fi
git pull --ff-only
# One image at a time; the running version keeps serving until all are built.
$COMPOSE build api
$COMPOSE build migrate
$COMPOSE build web
$COMPOSE up -d
wait_until_ready
docker image prune -f >/dev/null   # untagged images of earlier versions
$COMPOSE ps
