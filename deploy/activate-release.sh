#!/usr/bin/env bash
# Server side of deploy.ps1: unpack a release, switch the "current" symlink, restart, check health.
# On a failed health check, switch back to the previous release.
# Usage (as root): bash activate-release.sh /tmp/rwaexplorer-<name>.tgz <name>
#
# Note: migrations run at startup. A rollback after a migration puts the old build on the new schema;
# the app writes a backup before each migration (/var/lib/rwaexplorer/*.bak.db) if a manual restore is needed.
set -euo pipefail

ARCHIVE="$1"
NAME="$2"
BASE=/opt/rwaexplorer
RELEASE="$BASE/releases/$NAME"
KEEP=5
HEALTH=http://127.0.0.1:5080/health

healthy() {
    for _ in $(seq 1 30); do
        if curl -fsS --max-time 5 "$HEALTH" 2>/dev/null | grep -q '"status":"ok"'; then
            return 0
        fi
        sleep 2
    done
    return 1
}

switch_to() {
    ln -sfn "$1" "$BASE/current.new"
    mv -T "$BASE/current.new" "$BASE/current"
    systemctl restart rwaexplorer
}

mkdir -p "$RELEASE"
tar -xzf "$ARCHIVE" -C "$RELEASE"
rm -f "$ARCHIVE"
chown -R root:root "$RELEASE"
chmod -R u=rwX,go=rX "$RELEASE"

PREVIOUS="$(readlink -f "$BASE/current" 2>/dev/null || true)"

echo "activating $NAME"
switch_to "$RELEASE"

if healthy; then
    echo "healthy: $(curl -fsS "$HEALTH")"
else
    echo "HEALTH CHECK FAILED for $NAME. Last log lines:"
    journalctl -u rwaexplorer -n 30 --no-pager || true
    if [ -n "$PREVIOUS" ] && [ -d "$PREVIOUS" ] && [ "$PREVIOUS" != "$RELEASE" ]; then
        echo "rolling back to $(basename "$PREVIOUS")"
        switch_to "$PREVIOUS"
        healthy && echo "rollback healthy" || echo "ROLLBACK UNHEALTHY: check journalctl -u rwaexplorer"
    fi
    exit 1
fi

# Keep the newest releases only (never the live one).
LIVE="$(readlink -f "$BASE/current")"
ls -1dt "$BASE"/releases/*/ | tail -n +$((KEEP + 1)) | while read -r old; do
    old="${old%/}"
    if [ "$old" != "$LIVE" ]; then
        rm -rf "$old"
    fi
done
