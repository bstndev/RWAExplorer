#!/usr/bin/env bash
# One-time (and idempotent) server setup for RWA Explorer on Ubuntu 24.04 with Nginx and certbot.
# Run as root from the folder holding this script: bash setup-server.sh
# Safe to run again: existing secrets and certificates are kept, unit and site files are refreshed.
set -euo pipefail

DOMAIN=rwaexplorer.online
HERE="$(cd "$(dirname "$0")" && pwd)"
ENV_FILE=/etc/rwaexplorer/rwaexplorer.env
SITE=/etc/nginx/sites-available/rwaexplorer.conf

echo "== packages"
export DEBIAN_FRONTEND=noninteractive
apt-get install -y -qq aspnetcore-runtime-10.0 sqlite3 >/dev/null

echo "== user and folders"
id rwaexplorer >/dev/null 2>&1 || \
    useradd --system --home-dir /var/lib/rwaexplorer --no-create-home --shell /usr/sbin/nologin rwaexplorer
install -d -o rwaexplorer -g rwaexplorer -m 750 /var/lib/rwaexplorer /var/backups/rwaexplorer
install -d -m 755 /opt/rwaexplorer /opt/rwaexplorer/releases
install -d -m 700 /etc/rwaexplorer

echo "== secrets"
if [ ! -f "$ENV_FILE" ]; then
    umask 077
    cat > "$ENV_FILE" <<EOF
# RWA Explorer secrets (root only). Restart after a change: systemctl restart rwaexplorer
COINGECKO_HACKATHON_API_KEY=
COINGECKO_HACKATHON_PLAN=Pro
Sync__Enabled=true
Admin__Token=$(openssl rand -hex 32)
EOF
    echo "created $ENV_FILE: fill in COINGECKO_HACKATHON_API_KEY"
fi
chmod 600 "$ENV_FILE"

echo "== systemd"
install -m 644 "$HERE/rwaexplorer.service" /etc/systemd/system/rwaexplorer.service
systemctl daemon-reload
systemctl enable rwaexplorer >/dev/null 2>&1

echo "== daily backup (03:15, 14 days kept)"
cat > /etc/cron.d/rwaexplorer-backup <<'EOF'
15 3 * * * rwaexplorer f=/var/backups/rwaexplorer/rwaexplorer-$(date +\%F).db; sqlite3 /var/lib/rwaexplorer/rwaexplorer.db ".backup $f" && gzip -f "$f"; find /var/backups/rwaexplorer -name 'rwaexplorer-*.db.gz' -mtime +14 -delete
EOF
chmod 644 /etc/cron.d/rwaexplorer-backup

echo "== nginx and TLS"
install -d -m 755 /var/www/certbot
if [ ! -d "/etc/letsencrypt/live/$DOMAIN" ]; then
    # Temporary HTTP-only site to answer the ACME challenge.
    cat > "$SITE" <<EOF
server {
    listen 80;
    listen [::]:80;
    server_name $DOMAIN www.$DOMAIN;
    location /.well-known/acme-challenge/ { root /var/www/certbot; }
    location / { return 404; }
}
EOF
    ln -sfn "$SITE" /etc/nginx/sites-enabled/rwaexplorer.conf
    nginx -t && systemctl reload nginx
    certbot certonly --webroot -w /var/www/certbot -d "$DOMAIN" -d "www.$DOMAIN" \
        --non-interactive --agree-tos --keep-until-expiring
fi
install -m 644 "$HERE/nginx/rwaexplorer.conf" "$SITE"
ln -sfn "$SITE" /etc/nginx/sites-enabled/rwaexplorer.conf
nginx -t && systemctl reload nginx

echo "== done. Deploy a release with deploy.ps1, then: curl https://$DOMAIN/health"
