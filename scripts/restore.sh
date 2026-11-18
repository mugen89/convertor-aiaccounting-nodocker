#!/bin/sh
# Restores a dump made by backup.sh (or `pg_dump -Fc` of another Scheti
# installation, e.g. the office one) — REPLACES everything in this
# installation's database. Run as root.
#
#   sudo /opt/scheti/scripts/restore.sh /var/backups/scheti/scheti_2026-11-18_0215.dump
#
# The dump is checked first; nothing is touched when this PostgreSQL cannot
# read it (e.g. it comes from a NEWER PostgreSQL major version). The service
# is stopped meanwhile; open tabs lose their unsaved work.
set -eu
dump="${1:-}"
[ -n "$dump" ] && [ -f "$dump" ] || { echo "usage: $0 <file.dump>"; exit 1; }
DB="${SCHETI_DB_NAME:-scheti}"
ROLE="${SCHETI_DB_ROLE:-scheti}"
has_systemd() { [ -d /run/systemd/system ]; }

# 1. can this PostgreSQL read the dump at all? (nothing changed yet)
if ! runuser -u postgres -- pg_restore -l < "$dump" > /dev/null; then
  echo "This PostgreSQL cannot read $dump — not a pg_dump -Fc file, or made by a NEWER PostgreSQL"
  echo "major version (see the line above). Nothing was changed."
  exit 1
fi

printf 'Replace ALL data of this installation with %s? Type yes: ' "$dump"
read answer
[ "$answer" = "yes" ] || { echo "cancelled — nothing was changed"; exit 1; }

# 2. replace the database
if has_systemd; then systemctl stop scheti; fi
runuser -u postgres -- dropdb --if-exists "$DB"
runuser -u postgres -- createdb -O "$ROLE" -E UTF8 -T template0 "$DB"
ok=yes
runuser -u postgres -- pg_restore -d "$DB" --no-owner --role="$ROLE" < "$dump" || ok=no
if has_systemd; then systemctl start scheti; else echo "start the app again by hand (no systemd here)"; fi
if [ "$ok" = yes ]; then
  echo "restored $dump"
else
  echo "pg_restore reported errors — read the lines above. Restore an earlier dump if the data is incomplete."
  exit 2
fi
