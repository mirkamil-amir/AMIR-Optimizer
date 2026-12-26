# Shared by the scripts in this directory (sourced, not run).
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
COMPOSE="${COMPOSE:-docker compose}"
BACKUP_DIR="${BACKUP_DIR:-/var/backups/matrix}"

# Refuses any stack without the production overlay, so these scripts never touch a development database.
require_production_stack() {
  $COMPOSE config --services 2>/dev/null | grep -x caddy >/dev/null || {
    echo "This is not the production stack: COMPOSE_FILE in .env must include deploy/hetzner/compose.yml (docs/hetzner.md)." >&2
    exit 1
  }
}

wait_until_ready() {
  echo "Waiting for the API…"
  for _ in $(seq 1 90); do
    if $COMPOSE exec -T caddy wget -qO- http://api:8080/health/ready >/dev/null 2>&1; then echo "API is ready."; return 0; fi
    sleep 2
  done
  echo "The API is not ready. Look at: $COMPOSE logs --tail 50 migrate api" >&2
  return 1
}
