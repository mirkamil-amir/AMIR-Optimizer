# Running Matrix on a Hetzner server

One Ubuntu server runs the whole stack: Caddy (HTTPS) → web and API → PostgreSQL. Files: `deploy/hetzner/`.

**Before inviting anyone:** Yahoo data is for personal, non-commercial use, and the legal questions in
[launch readiness](launch-readiness.md) are open. Until they are settled, keep the server to yourself: new accounts
see nothing until an administrator approves them.

## 1. Order the server (Hetzner Cloud console)

1. Create a project, add your SSH public key, then **Add server**: Ubuntu 24.04, 8 GB memory (CX33; CAX21 also works),
   an EU location, a public IPv4 address, your SSH key. Check the price shown there.
2. Tick **Backups** (whole-server copies, extra charge): the nightly backups below are on the same disk.
3. Add a **Firewall** that allows incoming TCP 22, 80, 443 and UDP 443 only.

## 2. Point a domain at it

At your domain provider create an **A** record, e.g. `matrix.example.com` → the server's IPv4 address. Do not add an AAAA
(IPv6) record: Docker hides the address of IPv6 visitors, so they would all share one sign-in rate limit.
The record must work before step 3, because the certificate is issued for it.

## 3. Install

The code must be on `main` in GitHub. Sign in with `ssh root@<server address>`, then:

```bash
git clone https://github.com/mirkamil-amir/AMIR-Optimizer.git /opt/matrix
/opt/matrix/deploy/hetzner/setup-server.sh matrix.example.com you@example.com
/opt/matrix/deploy/hetzner/deploy.sh
```

`setup-server.sh` installs Docker, the firewall, security updates, 4 GB swap and the nightly backup, turns off SSH
password sign-in, and writes `/opt/matrix/.env` with random passwords (readable by root only). Add `OPENAI_API_KEY` there
if you want Pilot. `deploy.sh` builds and starts everything.

Open `https://<domain>` and sign in with the `ADMIN_EMAIL` and `ADMIN_PASSWORD` from `/opt/matrix/.env`. Change the password in
Settings → Account, then remove `ADMIN_PASSWORD` from `.env`.

## 4. Bring your existing data (optional)

This replaces everything on the server, including accounts: afterwards you sign in with your local password.
On the Mac, in the repository, with the local stack running:

```bash
umask 077; mkdir -p ../PortfolioOptimizer-backups
podman compose exec -T db sh -c 'exec pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > ../PortfolioOptimizer-backups/move.dump
podman compose exec -T api tar -C /app/artifacts -czf - . > ../PortfolioOptimizer-backups/move.artifacts.tar.gz
scp ../PortfolioOptimizer-backups/move.* root@<server address>:/root/
```

On the server: `/opt/matrix/deploy/hetzner/restore.sh /root/move.dump /root/move.artifacts.tar.gz`, then delete the two files.
The server's code must be at least as new as the local one.

## Operation

| Task | Command on the server (in `/opt/matrix`) |
|---|---|
| Update to the newest `main` | `deploy/hetzner/deploy.sh` (backs up first) |
| Status, logs | `docker compose ps` · `docker compose logs --tail 100 api` |
| Back up now | `deploy/hetzner/backup.sh` |
| Restore | `deploy/hetzner/restore.sh <file.dump> [file.artifacts.tar.gz]` |

Backups run at 03:15 server time into `/var/backups/matrix`, are kept 14 days and log to `/var/log/matrix-backup.log`.
Copy them elsewhere now and then: `scp 'root@<server address>:/var/backups/matrix/*' <private folder>`. They hold e-mail addresses
and password hashes. A restore loads the backup beside the current database and switches over only if that worked.

An uptime monitor can watch `https://<domain>/health/ready` (`Healthy`). The API is limited to 5 GB of memory
(`API_MEMORY_LIMIT`); on a smaller server lower it in `.env`.

## What was tested (2026-12-26)

On a disposable Podman stack with simulated data, in `Production`, with Caddy's own test certificate: redirect to HTTPS, HSTS,
`Secure` cookies, sign-in, Swagger closed, no published API or database port, forged `X-Forwarded-For` ignored, separate
visitors recorded separately, compressed assets, backup, restore (row counts, model files, role rights, a damaged backup refused).
`setup-server.sh` ran in an Ubuntu 24.04 container with the firewall, swap and SSH commands replaced by stand-ins.
**Not tested:** a real Hetzner server, a Let's Encrypt certificate, `deploy.sh`, and a restore of the full-size database.
