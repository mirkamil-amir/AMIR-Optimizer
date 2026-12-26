#!/usr/bin/env bash
# Replaces the server's database and model files with a backup.
#   deploy/hetzner/restore.sh <file.dump> [file.artifacts.tar.gz]
# The backup is loaded into a second database first; the current one is replaced only after that worked, and a backup
# of the current state is taken before anything changes.
set -euo pipefail
[ $# -ge 1 ] || { echo "Usage: $0 <file.dump> [file.artifacts.tar.gz]" >&2; exit 2; }
dump="$(realpath "$1")"; artifacts=""
if [ $# -ge 2 ]; then artifacts="$(realpath "$2")"; fi
. "$(dirname "$0")/lib.sh"
require_production_stack
$COMPOSE exec -T db pg_restore --list < "$dump" >/dev/null || { echo "Not a readable database backup: $dump" >&2; exit 1; }
if [ -n "$artifacts" ]; then gzip -t < "$artifacts"; fi

echo "This replaces ALL accounts, portfolios and prices on this server with: $dump"
if [ -n "$artifacts" ]; then echo "and the trained model files with: $artifacts"; else echo "The trained model files stay as they are."; fi
read -r -p "Type 'restore' to continue: " answer
[ "$answer" = restore ] || { echo "Nothing changed."; exit 1; }

deploy/hetzner/backup.sh

# Runs SQL from stdin as the owner; $1 = database (default: the maintenance database).
sql() {
  $COMPOSE exec -T db sh -c 'exec psql -qv ON_ERROR_STOP=1 -v db="$POSTGRES_DB" -v owner="$POSTGRES_USER" -v app="$APP_DB_USER" \
    -U "$POSTGRES_USER" -d "$1"' sh "${1:-postgres}"
}

echo "Loading the backup…"
sql <<'SQL'
DROP DATABASE IF EXISTS matrix_restore WITH (FORCE);
CREATE DATABASE matrix_restore OWNER :"owner";
SQL
$COMPOSE exec -T db sh -c 'exec pg_restore --exit-on-error --no-owner --no-privileges -U "$POSTGRES_USER" -d matrix_restore' < "$dump"
# The rights the init script gives on a new server (deploy/postgres/init/01-app-role.sh).
sql matrix_restore <<'SQL'
REVOKE ALL ON DATABASE matrix_restore FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE matrix_restore TO :"app";
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO :"app";
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO :"app";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO :"app";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO :"app";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO :"app";
ANALYZE;
SQL

echo "Switching over…"
$COMPOSE stop api
sql <<'SQL'
DROP DATABASE :"db" WITH (FORCE);
ALTER DATABASE matrix_restore RENAME TO :"db";
SQL
if [ -n "$artifacts" ]; then
  $COMPOSE run --rm --no-deps -T --entrypoint sh api -c 'find /app/artifacts -mindepth 1 -delete && tar -C /app/artifacts -xzf -' < "$artifacts"
fi
$COMPOSE up -d    # migrate applies migrations newer than the backup, then the API starts
wait_until_ready
echo "Restored. Accounts and passwords are now those of the backup."
