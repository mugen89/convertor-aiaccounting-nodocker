#!/bin/bash
# Installs Scheti on Ubuntu 24.04 LTS (x64) — the same steps as README §3, in
# one go. Run as root from the package folder:
#
#   sudo bash scripts/install-ubuntu.sh
#
# It installs: the .NET 8 ASP.NET Core runtime (Ubuntu's dotnet backports PPA),
# PostgreSQL 17 (the PostgreSQL project's apt repository — same major version
# as the office installation, so its dumps restore), fonts and the time zone;
# creates the system user "scheti", the database "scheti" with its own role
# (random password), /etc/scheti/scheti.env (kept if it exists), the app in
# /opt/scheti/app (replaced — this is also how you update), the systemd service
# "scheti" and a nightly backup. It does NOT put the app online — README §4.
#
# Run it again after copying a newer app/ folder: it only replaces the app and
# restarts the service (the database and scheti.env stay).
set -euo pipefail

PKG="$(cd "$(dirname "$0")/.." && pwd)"
[ "$(id -u)" = 0 ] || { echo "Run as root: sudo bash $0"; exit 1; }
[ -f "$PKG/app/Scheti.Web.dll" ] || { echo "No app/Scheti.Web.dll next to scripts/ — run it from the package folder."; exit 1; }
. /etc/os-release
[ "${ID:-}" = "ubuntu" ] || echo "Warning: written and tested for Ubuntu 24.04 — this is ${PRETTY_NAME:-unknown}."

say() { printf '\n==> %s\n' "$*"; }
has_systemd() { [ -d /run/systemd/system ]; }
# N random letters and digits (finite pipes only — `tr </dev/urandom | head`
# dies of SIGPIPE under pipefail)
random_pw() { head -c 96 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | cut -c1-"$1"; }
export DEBIAN_FRONTEND=noninteractive

say "Base packages, fonts (the Excel exports need one), time zone"
apt-get update -q
apt-get install -y -q ca-certificates curl gnupg software-properties-common tzdata fonts-liberation
ln -sf /usr/share/zoneinfo/Europe/Sofia /etc/localtime
echo "Europe/Sofia" > /etc/timezone

say ".NET 8 — ASP.NET Core runtime"
if dotnet --list-runtimes 2>/dev/null | grep -q '^Microsoft.AspNetCore.App 8\.'; then
  echo "already installed: $(dotnet --list-runtimes | grep '^Microsoft.AspNetCore.App 8\.' | tail -1)"
else
  add-apt-repository -y ppa:dotnet/backports
  apt-get update -q
  apt-get install -y -q aspnetcore-runtime-8.0
fi

say "PostgreSQL 17"
if [ ! -x /usr/lib/postgresql/17/bin/postgres ]; then
  install -d /usr/share/postgresql-common/pgdg
  curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc https://www.postgresql.org/media/keys/ACCC4CF8.asc
  echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" \
    > /etc/apt/sources.list.d/pgdg.list
  apt-get update -q
  apt-get install -y -q postgresql-17
fi
if has_systemd; then systemctl enable --now postgresql; else pg_ctlcluster 17 main start 2>/dev/null || true; fi

say "User and folders"
id scheti >/dev/null 2>&1 || useradd --system --home-dir /var/lib/scheti --create-home --shell /usr/sbin/nologin scheti
install -d -o root -g root -m 755 /opt/scheti /opt/scheti/scripts
install -d -o root -g scheti -m 750 /etc/scheti
install -d -o root -g root -m 700 /var/backups/scheti
install -m 755 "$PKG/scripts/backup.sh" "$PKG/scripts/restore.sh" /opt/scheti/scripts/

say "Database and settings"
NEW_ADMIN=""
if [ ! -f /etc/scheti/scheti.env ]; then
  DBPW=$(random_pw 32)
  NEW_ADMIN=$(random_pw 20)
  sed -e "s/__DB_PASSWORD__/$DBPW/" -e "s/__ADMIN_PASSWORD__/$NEW_ADMIN/" "$PKG/config/scheti.env.example" > /etc/scheti/scheti.env
  chown root:scheti /etc/scheti/scheti.env
  chmod 640 /etc/scheti/scheti.env
  if runuser -u postgres -- psql -tAc "SELECT 1 FROM pg_roles WHERE rolname = 'scheti'" | grep -q 1; then
    runuser -u postgres -- psql -v ON_ERROR_STOP=1 -qc "ALTER ROLE scheti LOGIN PASSWORD '$DBPW';"
  else
    runuser -u postgres -- psql -v ON_ERROR_STOP=1 -qc "CREATE ROLE scheti LOGIN PASSWORD '$DBPW';"
  fi
  runuser -u postgres -- psql -tAc "SELECT 1 FROM pg_database WHERE datname = 'scheti'" | grep -q 1 \
    || runuser -u postgres -- createdb -O scheti -E UTF8 -T template0 scheti
  echo "/etc/scheti/scheti.env written (database password generated)."
else
  echo "/etc/scheti/scheti.env exists — kept as it is."
fi

say "The app (/opt/scheti/app)"
if has_systemd && systemctl is-active --quiet scheti; then systemctl stop scheti; fi
rm -rf /opt/scheti/app.new
cp -r "$PKG/app" /opt/scheti/app.new
rm -rf /opt/scheti/app.old
[ -d /opt/scheti/app ] && mv /opt/scheti/app /opt/scheti/app.old
mv /opt/scheti/app.new /opt/scheti/app
chown -R root:root /opt/scheti/app
echo "installed; the previous version (if any) is in /opt/scheti/app.old"

say "Service and nightly backup"
install -m 644 "$PKG/config/scheti.service" /etc/systemd/system/scheti.service
echo "15 2 * * * root /opt/scheti/scripts/backup.sh >> /var/log/scheti-backup.log 2>&1" > /etc/cron.d/scheti-backup
chmod 644 /etc/cron.d/scheti-backup
if has_systemd; then
  systemctl daemon-reload
  systemctl enable --now scheti
  for i in $(seq 1 30); do
    if curl -fsS http://127.0.0.1:8080/api/health >/dev/null 2>&1; then break; fi
    sleep 2
  done
  if curl -fsS http://127.0.0.1:8080/api/health >/dev/null 2>&1; then
    echo "Scheti is running on http://127.0.0.1:8080 (this machine only)."
  else
    echo "Scheti did not answer yet — look at: journalctl -u scheti -n 50"
  fi
else
  echo "No systemd here (a container?) — start it by hand:"
  echo "  runuser -u scheti -- bash -c 'set -a; . /etc/scheti/scheti.env; set +a; cd /opt/scheti/app; exec dotnet Scheti.Web.dll'"
fi

if [ -n "$NEW_ADMIN" ]; then
  say "First administrator"
  echo "  user: admin   password: $NEW_ADMIN"
  echo "  (also in /etc/scheti/scheti.env) — sign in and change it: Моят акаунт → Парола."
fi
say "Next: put it online (README §4), set SCHETI_PUBLIC_URL / SCHETI_PROXY / e-mail in /etc/scheti/scheti.env, then: sudo systemctl restart scheti"
