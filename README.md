# Scheti — installation without Docker

> **One of two repositories with the same application** (the 2026-11-18 handoff) — two ways to install it:
> **convertor-aiaccounting-docker** (recommended — the app, its own PostgreSQL 17 and the HTTPS front door in one `docker compose` stack) and
> **convertor-aiaccounting-nodocker** (this one; when Docker is not wanted — the ready-built app as a systemd service on Ubuntu 24.04; Windows / IIS notes).
> Both were installed from scratch and checked (§12). The overview and the open decisions: `docs/HANDOFF.md`.

Scheti: online converters that turn Bulgarian accounting exports (the AI
Accounting OCR export, Excel, TXT) into import files for **Счетоводство Плюс**
and **Microinvest Делта Pro**, with accounts, an admin panel, news and
reminders. ASP.NET Core 8 + React, PostgreSQL.

This folder runs it as an ordinary service: the .NET 8 runtime, a PostgreSQL
17, the ready-built app, systemd on Linux (Windows notes in §5), and the
**Cloudflare Tunnel**, **Caddy** or **nginx** as the HTTPS front door. (With
Docker: the `convertor-aiaccounting-docker` repository.)

| In this folder | What it is |
|---|---|
| `app/` | the **ready build** (framework-dependent, runs on Linux and Windows x64 with the ASP.NET Core 8 runtime): `dotnet Scheti.Web.dll`. The website is in `app/wwwroot` |
| `scripts/install-ubuntu.sh` | installs everything on Ubuntu 24.04 (§3) — also how you update |
| `scripts/backup.sh`, `scripts/restore.sh` | database backup and restore (Linux) |
| `config/scheti.env.example` | every setting, explained (→ `/etc/scheti/scheti.env`) |
| `config/scheti.service` | the systemd service |
| `config/Caddyfile`, `config/nginx-scheti.conf` | the reverse proxy, if not the Cloudflare Tunnel |
| `config/web.config` | Windows + IIS (§5) |
| `source/` | the application's source (snapshot of 2026-11-18; the development repository is the master copy) — §9 rebuilds `app/` from it |
| `docs/` | the app's documentation — `HANDOFF.md`, `APP_README.md`, `PROJECT_LOG.md`, `PORTING_GUIDE.md` |

---

## 1. What you need

- A server: **Ubuntu 24.04 LTS x64** recommended (the install script targets it); 2 vCPU, 2–4 GB RAM, 20 GB disk plus backups.
- Root (sudo), outbound internet — among others HTTPS to `www.bnb.bg`: „Валутни курсове“ downloads the exchange rates from БНБ's site.
- To go online through Cloudflare: a Cloudflare account with the domain's DNS on Cloudflare.

What runs on the server: the **ASP.NET Core 8 runtime**, **PostgreSQL 17**
(the office installation's version — its dumps restore only into 17 or newer),
the font **Liberation** (the Excel exports need a font), time zone
**Europe/Sofia** (activation dates are local calendar days).

## 2. The layout on the server

| Path | |
|---|---|
| `/opt/scheti/app` | the app (owned by root, read-only for the service) |
| `/etc/scheti/scheti.env` | the settings — passwords inside (`640 root:scheti`) |
| `/var/lib/scheti` | the service user's home |
| `/var/backups/scheti` | nightly dumps (`/etc/cron.d/scheti-backup`) |
| service `scheti` | `systemctl status scheti`, log: `journalctl -u scheti -f` |
| `127.0.0.1:8080` | where the app listens — this machine only |

## 3. Install (Ubuntu 24.04)

Copy this folder to the server (e.g. `~/scheti-install`), then:

```bash
cd ~/scheti-install
sudo bash scripts/install-ubuntu.sh
```

It installs the runtime (Ubuntu's `ppa:dotnet/backports`), PostgreSQL 17 (the
PostgreSQL project's apt repository), the font and time zone; creates the
`scheti` user, the database `scheti` with its own role and a random password,
`/etc/scheti/scheti.env`, the app, the service and the nightly backup — and
prints the **first administrator's** password (also in `scheti.env`). Then:
`curl -s http://127.0.0.1:8080/api/health` → `{"ok":true}`.

<details>
<summary>The same by hand</summary>

```bash
sudo apt-get update
sudo apt-get install -y ca-certificates curl gnupg software-properties-common tzdata fonts-liberation
sudo timedatectl set-timezone Europe/Sofia
# .NET 8 — ASP.NET Core runtime
sudo add-apt-repository -y ppa:dotnet/backports && sudo apt-get install -y aspnetcore-runtime-8.0
# PostgreSQL 17
sudo install -d /usr/share/postgresql-common/pgdg
sudo curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc https://www.postgresql.org/media/keys/ACCC4CF8.asc
. /etc/os-release
echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" | sudo tee /etc/apt/sources.list.d/pgdg.list
sudo apt-get update && sudo apt-get install -y postgresql-17
# database
sudo -u postgres psql -c "CREATE ROLE scheti LOGIN PASSWORD '<a long password, letters and digits>';"
sudo -u postgres createdb -O scheti -E UTF8 -T template0 scheti
# user, app, settings
sudo useradd --system --home-dir /var/lib/scheti --create-home --shell /usr/sbin/nologin scheti
sudo mkdir -p /opt/scheti /etc/scheti && sudo cp -r app /opt/scheti/app
sudo cp config/scheti.env.example /etc/scheti/scheti.env    # fill in the two __…__ values and the rest
sudo chown root:scheti /etc/scheti/scheti.env && sudo chmod 640 /etc/scheti/scheti.env
# service
sudo cp config/scheti.service /etc/systemd/system/ && sudo systemctl daemon-reload && sudo systemctl enable --now scheti
```
</details>

On the first start the app creates its tables and the first administrator
(`SCHETI_ADMIN_USER` / `SCHETI_ADMIN_PASSWORD`, only when no account exists).

A first look before it is online — an SSH tunnel from your computer:
`ssh -L 8080:127.0.0.1:8080 you@server`, then <http://localhost:8080>, „Вход“.

### First start — in the app

- [ ] Sign in as the admin; **Моят акаунт → Парола**.
- [ ] **Администрация → Табло**: the first line says **„Търговски режим“** — a new account is a free user on the trial, the admin activates it after payment (invoices are issued outside the app). The office's own installation runs „Вътрешен режим“ instead (Настройки и API → „Достъп на новите акаунти“).
- [ ] **Настройки и API**: trial days, registration on / off, „Моите файлове“ limits, „Сайт и контакти“.
- [ ] **Разни**: the price text and the expiry reminder.
- [ ] **Настройки и API → Имейли → Изпрати пробен имейл** (once e-mail is set, §6).
- [ ] Customers: **Потребители → Импорт от keys.db**, by hand, or the office data (§7).
- [ ] The legal texts `/terms` and `/privacy` are **drafts** — replace them before going public (`source/client/src/site/LegalPages.tsx`, then §9).

## 4. Putting it online

The app listens on `127.0.0.1:8080` only; the internet reaches it through ONE
front door. `SCHETI_PROXY` in `/etc/scheti/scheti.env` tells the app to trust
that door's forwarded headers (the visitor's address, https → `Secure`
session cookie). After changing `scheti.env`: `sudo systemctl restart scheti`.

### A. Cloudflare Tunnel — recommended

No open ports, no certificates.

1. Cloudflare dashboard → **Zero Trust → Networks → Tunnels → Create a tunnel** → *Cloudflared* → name `scheti`. The dashboard shows the commands for the server's OS: **install cloudflared** and **`sudo cloudflared service install <token>`** — run both on the server.
2. In the tunnel → **Public Hostname → Add**: subdomain `scheti`, domain `yourdomain.bg`, service **HTTP**, URL **`localhost:8080`**.
3. `/etc/scheti/scheti.env`: `SCHETI_PROXY=cloudflare`, `SCHETI_PUBLIC_URL=https://scheti.yourdomain.bg` → `sudo systemctl restart scheti`.
4. Cloudflare → **SSL/TLS → Edge Certificates**: *Always Use HTTPS* on.
5. The firewall can block all inbound traffic except SSH (`sudo ufw allow OpenSSH && sudo ufw enable`).

### B. Without Cloudflare — Caddy (automatic Let's Encrypt) or nginx

- DNS: `scheti.yourdomain.bg` → the server; ports **80, 443** open.
- **Caddy**: install it (<https://caddyserver.com/docs/install#debian-ubuntu-raspbian>), copy `config/Caddyfile` to `/etc/caddy/Caddyfile`, replace the domain, `sudo systemctl reload caddy`.
- or **nginx**: `config/nginx-scheti.conf` → `/etc/nginx/sites-available/scheti` (+ certbot for the certificate, as written in the file).
- `scheti.env`: `SCHETI_PROXY=1`, `SCHETI_PUBLIC_URL=https://scheti.yourdomain.bg` → restart.

### C. Cloudflare's orange cloud in front of Caddy / nginx

Only if the tunnel is not wanted: SSL/TLS mode **Full (strict)**, a Cloudflare
**Origin Certificate** on the server (SSL/TLS → Origin Server; how to plug it
in is in `config/Caddyfile` / `config/nginx-scheti.conf`),
`SCHETI_PROXY=cloudflare`, and the firewall allows 443 **only from Cloudflare's
addresses** (<https://www.cloudflare.com/ips/>).

### Cloudflare — good to know

Uploads up to 100 MB pass Cloudflare (Free / Pro; Scheti takes at most 60 MB
per file); Cloudflare waits 100 s for an answer (conversions take seconds);
do **not** turn on *Under Attack Mode* / *Bot Fight Mode* for the whole site
(they break the page's background requests); keep the default caching.

## 5. Windows Server (alternative — not tested here)

The build in `app/` runs on Windows as it is (verified with
`dotnet Scheti.Web.dll` on 2026-11-18); the service wiring below was not tested.

1. Install the **ASP.NET Core 8 Hosting Bundle** (<https://dotnet.microsoft.com/download/dotnet/8.0>) and **PostgreSQL 17** (the EnterpriseDB installer, or a managed database). Create the role and database `scheti` (pgAdmin or `psql`, as in §3).
2. Time zone: *(UTC+02:00) Helsinki, Kyiv, Riga, Sofia, Tallinn, Vilnius* (the `TZ` variable does not apply on Windows).
3. Copy `app\` to `C:\Scheti\app`.
4. **IIS** (recommended on Windows): copy `config\web.config` over `C:\Scheti\app\web.config` and fill in its values (out-of-process hosting, 100 MB request limit); a site with physical path `C:\Scheti\app`, application pool *No Managed Code*. HTTPS: an IIS binding with a certificate, or a `localhost:8080` binding behind the Cloudflare Tunnel (cloudflared for Windows; the public hostname → `localhost:8080`).
   *or* **NSSM** (a service wrapper, <https://nssm.cc>):
   ```powershell
   nssm install Scheti "C:\Program Files\dotnet\dotnet.exe" "C:\Scheti\app\Scheti.Web.dll"
   nssm set Scheti AppDirectory C:\Scheti\app
   nssm set Scheti AppEnvironmentExtra "ASPNETCORE_URLS=http://127.0.0.1:8080" "SCHETI_DB=Host=localhost;Port=5432;Database=scheti;Username=scheti;Password=…" "SCHETI_ADMIN_PASSWORD=…" "SCHETI_PUBLIC_URL=https://…" "SCHETI_PROXY=cloudflare"
   nssm start Scheti
   ```
5. Backups: a scheduled task running
   `"C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -Fc -h localhost -U scheti -d scheti -f D:\Backups\scheti.dump`
   (the password in `%APPDATA%\postgresql\pgpass.conf` of the account the task runs as).

## 6. E-mail

Without e-mail the app works: „Забравена парола?“ appears as a request on the
admin's dashboard and the admin sends a one-time link from the user's card;
the expiry reminder shows in the site only. With e-mail both go out by themselves.

1. A sender: the company's mail server, Microsoft 365 / Google Workspace, or a transactional service (Brevo, Mailgun, SendGrid, Amazon SES — SMTP).
2. The address (`no-reply@yourdomain.bg`) with **SPF, DKIM and DMARC** records.
3. `scheti.env`: `SCHETI_SMTP_HOST`, `SCHETI_SMTP_FROM="Scheti <no-reply@yourdomain.bg>"`, `SCHETI_SMTP_USER` / `SCHETI_SMTP_PASSWORD`; port **587 / STARTTLS** (465 is not supported — `Infrastructure/Mailer.cs` uses .NET's SmtpClient; MailKit would be a small change there). `sudo systemctl restart scheti`; `journalctl -u scheti | grep E-mail`.
4. Администрация → Настройки и API → Имейли → **Изпрати пробен имейл**.

## 7. Backups, restore, the office data

```bash
sudo /opt/scheti/scripts/backup.sh          # → /var/backups/scheti/scheti_YYYY-MM-DD_HHMM.dump (keeps 30 days; nightly via cron)
sudo /opt/scheti/scripts/restore.sh /var/backups/scheti/scheti_2026-11-18_0215.dump   # replaces ALL data (asks first)
```

The dump holds everything — accounts, every account's data and generated
files, settings, news, the activity log. **Copy the dumps off the server** and
test a restore once. The restore checks the file first and changes nothing if
this PostgreSQL cannot read it.

**The office installation's data** (optional): on the office machine
`docker exec pgstack-postgres pg_dump -U <superuser> -Fc scheti_sales_convertor_web > office.dump`,
copy it to the server, `sudo /opt/scheti/scripts/restore.sh office.dump`
(PostgreSQL 17 on both sides). The office's accounts, settings and admin
password come along — switch the mode to commercial and review the accounts.

## 8. Updating

Copy the new package (or a new `app/` built per §9) to the server, then:

```bash
sudo /opt/scheti/scripts/backup.sh
sudo bash scripts/install-ubuntu.sh       # replaces /opt/scheti/app (the old one → app.old), restarts; the database and scheti.env stay
```

Database changes apply themselves on start (additive). A restart drops what
users have open and not saved — update outside office hours. Keep Ubuntu
updated (`sudo apt upgrade` also brings .NET 8 patch releases).

## 9. Building `app/` from the source

Needs the **.NET 8 SDK** and **Node.js 22** (the same steps as the Docker build):

```bash
cd source/client && npm ci && npx tsc --noEmit -p tsconfig.json && npx vite build
cd ../server && dotnet publish Scheti.Web.csproj -c Release -o ../../app-new /p:UseAppHost=false
cp -r ../client/dist ../../app-new/wwwroot
```

`app-new/` then replaces `app/`. The checks that prove the converters still
produce byte-identical files are in the development repository (`tools/`, README → Fidelity).

## 10. Troubleshooting

| Symptom | Look at |
|---|---|
| the service does not start | `journalctl -u scheti -n 80`; `SCHETI_DB` in `scheti.env` (quoted, the right password) |
| *Database not ready* | `systemctl status postgresql`; the role / database exist (§3) |
| signed out right away, links say `http://` | `SCHETI_PROXY` and `SCHETI_PUBLIC_URL` (§4) |
| Cloudflare *502 / 1033* | `systemctl status cloudflared`; the public hostname → `localhost:8080` |
| *413* on upload | the proxy's body limit (the configs set 100 MB) |
| the Microinvest export fails | `fonts-liberation` installed? |
| no e-mail | `journalctl -u scheti`; Администрация → Активност (kind „Грешка“); port 587 outbound |

## 11. Security notes

- The app listens on `127.0.0.1` only; keep it that way — `SCHETI_PROXY` trusts the front door's headers.
- `scheti.env` is `640 root:scheti`; nobody else needs it.
- Not built yet (`docs/HANDOFF.md` §8): CAPTCHA on registration / „Забравена парола?“ (both throttled per address), two-factor sign-in for admins. Cloudflare's WAF can rate-limit `/api/auth/*`.

## 12. What was tested (2026-11-18)

`scripts/install-ubuntu.sh` on a clean **Ubuntu 24.04** (a container standing
in for a server, so the app was started by hand with the service's settings —
systemd itself was not exercised): installs, creates the database, settings and
first admin; the app on the Ubuntu runtime passes the app's checks —
`service-flows` 98/98, `auth-flows` 44, `site-flows` 30, `ai-flows` 82 (incl. the
Microinvest Excel export), and the Счетоводство Плюс output of sales,
purchases, протоколи and Чуждестранни документи is **byte-identical** to the
reference desktop engine; `backup.sh` / `restore.sh` round trip and a refused
bad file. The same `app/` on **Windows** (`dotnet Scheti.Web.dll`): site, AI
lanes, sales and purchases byte-identical. Not tested here: systemd itself,
IIS / NSSM, a real Cloudflare account, a real mail provider (the e-mail and
proxy code paths were tested in the Docker package's run).
