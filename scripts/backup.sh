#!/bin/sh
# A full backup of the Scheti database (accounts, every account's data and
# generated files, settings, news, the activity log). Run as root.
#
#   sudo /opt/scheti/scripts/backup.sh
#   KEEP_DAYS=60 BACKUP_DIR=/srv/backups sudo -E /opt/scheti/scripts/backup.sh
#
# install-ubuntu.sh schedules it nightly at 02:15 (/etc/cron.d/scheti-backup).
# Copy the dumps somewhere else too — a backup on the same disk does not
# survive the disk.
set -eu
DIR="${BACKUP_DIR:-/var/backups/scheti}"
DB="${SCHETI_DB_NAME:-scheti}"
mkdir -p "$DIR"
stamp=$(date +%Y-%m-%d_%H%M)
out="$DIR/scheti_${stamp}.dump"
runuser -u postgres -- pg_dump -Fc "$DB" > "$out.part"
mv "$out.part" "$out"
find "$DIR" -name 'scheti_*.dump' -mtime +"${KEEP_DAYS:-30}" -delete
echo "$(date '+%Y-%m-%d %H:%M:%S') backup ok: $out ($(du -h "$out" | cut -f1))"
