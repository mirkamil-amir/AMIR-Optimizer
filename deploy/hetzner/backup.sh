#!/usr/bin/env bash
# Backs up the database and the trained model files together. Runs every night on the server (setup-server.sh).
#   BACKUP_DIR (default /var/backups/matrix), BACKUP_KEEP_DAYS (default 14)
# The files contain e-mail addresses and password hashes: readable by the owner only; keep copies private.
set -euo pipefail
. "$(dirname "$0")/lib.sh"
require_production_stack
umask 077
mkdir -p "$BACKUP_DIR"
ts="$(date -u +%Y%m%d-%H%M%S)"
# Fixed temporary names: what an interrupted run leaves behind is overwritten by the next one.
db_tmp="$BACKUP_DIR/database.partial"; files_tmp="$BACKUP_DIR/artifacts.partial"

# Database first: every model file it refers to is then part of the archive taken afterwards.
$COMPOSE exec -T db sh -c 'exec pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "$db_tmp"
$COMPOSE run --rm --no-deps -T --entrypoint tar api -C /app/artifacts -czf - . > "$files_tmp"
# Readable? A truncated file must never look like a backup.
$COMPOSE exec -T db pg_restore --list < "$db_tmp" >/dev/null
gzip -t < "$files_tmp"
mv "$files_tmp" "$BACKUP_DIR/matrix-$ts.artifacts.tar.gz"
mv "$db_tmp" "$BACKUP_DIR/matrix-$ts.dump"

find "$BACKUP_DIR" -maxdepth 1 -type f \( -name 'matrix-*.dump' -o -name 'matrix-*.artifacts.tar.gz' \) \
  -mtime "+${BACKUP_KEEP_DAYS:-14}" -delete
echo "Backup written: $BACKUP_DIR/matrix-$ts.dump and .artifacts.tar.gz"
