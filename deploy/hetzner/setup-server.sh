#!/usr/bin/env bash
# Prepares a fresh Ubuntu 24.04 server once (docs/hetzner.md). Run as root from the cloned repository:
#   /opt/matrix/deploy/hetzner/setup-server.sh <domain> <administrator e-mail>
# Installs Docker, a firewall, automatic security updates and a nightly backup, and writes .env with random passwords.
# Safe to run again: an existing .env is never changed.
set -euo pipefail
[ $# -eq 2 ] || { echo "Usage: $0 <domain> <administrator e-mail>" >&2; exit 2; }
domain="$1"; email="$2"
[[ "$domain" =~ ^[a-z0-9.-]+\.[a-z]{2,}$ ]] || { echo "Not a domain name (lowercase, without https://): $domain" >&2; exit 2; }
[[ "$email" =~ ^[^@[:space:]]+@[^@[:space:]]+\.[^@[:space:]]+$ ]] || { echo "Not an e-mail address: $email" >&2; exit 2; }
[ "$(id -u)" = 0 ] || { echo "Run as root." >&2; exit 1; }
. /etc/os-release
[ "$ID" = ubuntu ] || { echo "Written for Ubuntu 24.04; this is $PRETTY_NAME." >&2; exit 1; }
root="$(cd "$(dirname "$0")/../.." && pwd)"

export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -yq ca-certificates curl git openssl ufw cron unattended-upgrades
install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $VERSION_CODENAME stable" \
  > /etc/apt/sources.list.d/docker.list
apt-get update -q
apt-get install -yq docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin

printf 'APT::Periodic::Update-Package-Lists "1";\nAPT::Periodic::Unattended-Upgrade "1";\n' > /etc/apt/apt.conf.d/20auto-upgrades

if [ ! -f "$root/.env" ]; then
  (umask 077; cat > "$root/.env" <<ENV
COMPOSE_FILE=docker-compose.yml:deploy/hetzner/compose.yml
DOMAIN=$domain
ACME_EMAIL=$email
ASPNETCORE_ENVIRONMENT=Production
POSTGRES_DB=portfolio
POSTGRES_OWNER_USER=portfolio_owner
POSTGRES_OWNER_PASSWORD=$(openssl rand -hex 24)
APP_DB_USER=portfolio_app
APP_DB_PASSWORD=$(openssl rand -hex 24)
ADMIN_EMAIL=$email
ADMIN_PASSWORD=Mx-$(openssl rand -hex 12)-Aa1
MARKET_DATA_PROVIDER=Yahoo
PILOT_ACCESS=Administrators
OPENAI_API_KEY=
ENV
  )
  echo "Wrote $root/.env (random passwords)."
else
  echo "$root/.env exists and was not changed."
fi

echo "15 3 * * * root $root/deploy/hetzner/backup.sh >> /var/log/matrix-backup.log 2>&1" > /etc/cron.d/matrix-backup
chmod 644 /etc/cron.d/matrix-backup

if [ ! -e /swapfile ]; then   # image builds and ML training have short memory peaks
  fallocate -l 4G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

ufw allow OpenSSH >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443 >/dev/null
ufw --force enable

if [ -s /root/.ssh/authorized_keys ]; then
  printf 'PasswordAuthentication no\nKbdInteractiveAuthentication no\n' > /etc/ssh/sshd_config.d/00-matrix.conf
  sshd -t && systemctl reload ssh
else
  echo "WARNING: no SSH key for root, so password sign-in over SSH stays on. Add a key and run this again." >&2
fi
echo "Server ready. Next: $root/deploy/hetzner/deploy.sh"
