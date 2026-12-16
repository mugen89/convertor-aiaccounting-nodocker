# Handoff — Scheti web edition

For the programmer taking the web edition over. Hosting is not decided yet;
this document says what any hosting must provide, how to configure the app,
what to check before the first customer, and what is known to be missing.

**Ready-made install packages** (2026-11-18), each its own git repository (and a
folder in `Handoff/` next to the development repository):
**`convertor-aiaccounting-docker`** (docker compose: the app + PostgreSQL 17 +
the Cloudflare Tunnel or Caddy) and **`convertor-aiaccounting-nodocker`** (the
built app, an Ubuntu 24.04 install script, systemd, Caddy / nginx / IIS configs).
Each has a step-by-step README; both were installed and checked from scratch.

Read next: [`../README.md`](../README.md) (modules, roles, how to run, the
checks), [`PORTING_GUIDE.md`](PORTING_GUIDE.md) (architecture), and
[`PROJECT_LOG.md`](PROJECT_LOG.md) (what was built and why — newest first).
Moving a machine: [`../../SETUP.md`](../../SETUP.md).

---

## 1. What it is

Converters that turn Bulgarian accounting exports (Excel, TXT, the AI
Accounting OCR export) into import files for **Счетоводство Плюс** (BMScety
V3.0, Windows-1251) and **Microinvest Делта Pro** (.xls), plus the
„Сравнение на дневници“ tool. Accounts, roles, per-account data, an admin
panel. Free: the AI Accounting lanes (even without an account). Paid
(activation or trial): the four Excel / TXT converters and the diary comparison.

| Part | Technology | Where |
|---|---|---|
| Server + conversion engine | ASP.NET Core 9 (C#), one process | `server/` |
| Client | React 18 + TypeScript + Vite (static files served by the server) | `client/` |
| Database | PostgreSQL 17 (the office runs 17.9; a dump restores only into the same or a newer major): schema `core` (accounts, sessions, activity, settings, news, password links) + one schema `t_<user id>` per account (its clients, settings, files) | — |
| Image | `Dockerfile` (multi-stage: node → dotnet sdk → aspnet runtime, Debian) | repo root |
| Office install | `docker-compose.yml` → port 8108, shared `pgstack_net` PostgreSQL | repo root |

**The engine is the old desktop program's code** (`server/Domain`), copied
unchanged; `tools/RefHarness` + `tools/compare-*.mjs` prove the web output is
byte-identical to the desktop's. Never "clean up" the engine without running
those gates (README → Fidelity).

## 2. Two installations, one code base

| | Office (exists) | Production (to be hosted) |
|---|---|---|
| Who | the company's own people | paying customers |
| New accounts | **Вътрешен режим** — full access for 12 months automatically | **Търговски режим** — free account with a trial; the admin activates after payment |
| Payments | — | invoices are issued **outside** the app; the admin sets „Активен от – до“ by hand (or in bulk) |
| E-mail | optional | required for „Забравена парола?“ and reminders |

Both run the same image; the difference is `.env` and the admin's settings
(Администрация → Настройки и API → „Достъп на новите акаунти“). A **fresh
database starts in commercial mode** unless `SCHETI_NEW_ACCOUNT_MONTHS` says
otherwise; the office database has internal mode saved and keeps it.

## 3. Configuration (environment variables)

Everything sensitive is in `.env` next to `docker-compose.yml` (never in git).

| Variable | Required | What |
|---|---|---|
| `SCHETI_DB` | yes | Npgsql connection string, e.g. `Host=db;Port=5432;Database=scheti;Username=scheti;Password=…` |
| `SCHETI_ADMIN_USER` / `SCHETI_ADMIN_PASSWORD` / `SCHETI_ADMIN_EMAIL` | first start | the first administrator, created **once** when the account table is empty; later changes do nothing (change the password in the app) |
| `SCHETI_PUBLIC_URL` | yes behind a proxy | `https://your.domain` — used in password links and the AI Accounting sign-in links |
| `SCHETI_PROXY` | yes behind a proxy | how the app is reached: `cloudflare` (Cloudflare Tunnel, or Cloudflare's orange cloud in front of a proxy — the visitor from `CF-Connecting-IP`), `1` (Caddy / nginx / IIS — the last `X-Forwarded-For` value), unset (no proxy — forwarded headers are ignored). With a value, https and the visitor's address come from the forwarded headers, so the session cookie is `Secure` and the throttles count real addresses. The app must then be reachable ONLY through the proxy (bound to 127.0.0.1 / an internal network) |
| `SCHETI_NEW_ACCOUNT_MONTHS` | no | a NEW installation's mode: unset/0 = commercial, N = internal with N months. Ignored once the admin saved the settings |
| `SCHETI_SMTP_HOST` | for e-mail | SMTP server, e.g. `smtp.office365.com` |
| `SCHETI_SMTP_FROM` | for e-mail | sender, e.g. `Scheti <no-reply@your.domain>` |
| `SCHETI_SMTP_PORT` | no | default `587` |
| `SCHETI_SMTP_USER` / `SCHETI_SMTP_PASSWORD` | if the server wants a login | |
| `SCHETI_SMTP_SECURITY` | no | `starttls` (default) or `none` (a local relay only) |
| `SCHETI_SMTP_REPLY_TO` | no | where answers go; default the support address `support@bulmaroffice.com` |
| `ASPNETCORE_ENVIRONMENT` | no | `Production` (compose sets it) |
| `TZ` | yes | `Europe/Sofia` — activation dates are local calendar days |

E-mail is **optional at runtime**: without `SCHETI_SMTP_HOST` + `SCHETI_SMTP_FROM`
the app runs and routes everything through the admin (see §5).

## 4. What any hosting must provide

1. **One instance of the app.** Open tabs' working sets (imported rows, undo),
   the brute-force/rate limits and some caches live in the process's memory,
   and the API serves one request at a time (`ApiPipeline` holds a single
   lock — the engine is single-threaded by design). Scale **up**, not out.
   Two instances behind a load balancer would split users' work.
   Start with 2 vCPU / 2 GB RAM.
2. **PostgreSQL 17**, UTF-8, a role that **owns** the database (the app
   creates the `core` schema and one schema per account on first use). 17
   because the office runs 17.9 — its dumps do not restore into 16.
3. **HTTPS in front** — the Cloudflare Tunnel (recommended), or Caddy / nginx /
   a load balancer passing `X-Forwarded-For` and `X-Forwarded-Proto` — with
   `SCHETI_PROXY` set (§3), the app reachable only through it, and request
   bodies of **at least 100 MB** allowed (uploads are capped at 60 MB per file
   in the app). The packages in `Handoff/` do all of this.
4. **Docker** (or any host that runs the image). The runtime image needs
   nothing else. It has a built-in healthcheck (`/api/health`).
5. **Backups** of the database (§6). The app container itself is stateless.
6. **Outgoing SMTP** on port 587 (many clouds block 25).

## 5. E-mail — step by step

Without e-mail: „Забравена парола?“ records a request; the admin sees it on
Табло → „Изисква внимание“ and sends the user a one-time link from the user's
card („Връзка за нова парола“ — copy it or open a pre-filled e-mail). That works
today and stays as the fallback.

With e-mail:

1. Pick a sender: the company's mail server, Microsoft 365 / Google Workspace
   (an app password or an SMTP relay), or a transactional service (Brevo,
   Mailgun, SendGrid, Amazon SES — their SMTP endpoints).
2. Create the sender address, e.g. `no-reply@your.domain`, and publish **SPF,
   DKIM and DMARC** records for the domain — without them the messages land
   in spam.
3. Put `SCHETI_SMTP_HOST`, `SCHETI_SMTP_FROM` (and `_PORT`, `_USER`,
   `_PASSWORD` as the provider says) in `.env`; restart the container. The
   log says `E-mail: host:port as from.`
4. Администрация → Настройки и API → Имейли → **Изпрати пробен имейл**.
5. From then on: „Забравена парола?“ e-mails a link (valid 2 h, one use); the
   admin can „Изпрати връзката по имейл“; the expiry reminder goes by e-mail
   once per end date (Администрация → Разни; checked every 30 minutes and on
   „Изпрати дължимите напомняния сега“). Failures are in Активност (kind
   „Грешка“).

**Port 465 (implicit TLS) is not supported** — the app uses .NET's
`System.Net.Mail.SmtpClient`, which speaks STARTTLS on 587 only. If the
provider offers only 465, or for anything beyond plain text, replace the body
of `Mailer.Send` in `server/Web/Infrastructure/Mailer.cs` with MailKit (the
library Microsoft recommends); nothing else calls SMTP.

Local testing: `axllent/mailpit` as the SMTP server (`SCHETI_SMTP_HOST=<container>`,
`_PORT=1025`, `_SECURITY=none`); `tools/service-flows.mjs` reads its API.

## 6. Backups and restore

Everything is in the one database: accounts (passwords hashed), every
account's data and generated files („Моите файлове“ — this is what grows),
the activity log, settings, news.

```bash
pg_dump -Fc -d scheti > scheti-$(date +%F).dump          # nightly, keep e.g. 30 days + monthly
pg_restore --no-owner --role=scheti -d scheti scheti-YYYY-MM-DD.dump
```

`SETUP.md` has the full create-role / create-database / restore sequence.
Test a restore before going live. „Моите файлове“ can be capped per account
(Настройки → „Моите файлове — лимит на акаунт“) to keep the database size
predictable.

## 7. Before the first customer — checklist

- [ ] `.env`: `SCHETI_DB`, a strong `SCHETI_ADMIN_PASSWORD`, `SCHETI_PUBLIC_URL=https://…`, `TZ=Europe/Sofia`, SMTP.
- [ ] `SCHETI_PROXY` set for the front door (§3) — check: after signing in over https the `scheti_session` cookie is `Secure` (`tools/proxy-flows.mjs` checks it).
- [ ] Sign in as the first admin; Моят акаунт → Парола (if the env password was shared).
- [ ] Табло shows **„Търговски режим“**. Настройки: trial days, registration on/off.
- [ ] Разни: the price text („50 € на година“ …) and the reminder days.
- [ ] Настройки → Сайт и контакти: company, ЕИК, address, phone.
- [ ] Настройки → Имейли → test e-mail arrives (not in spam).
- [ ] Настройки → „Моите файлове“ limits.
- [ ] **Legal texts**: `/terms` and `/privacy` are **drafts** (`client/src/site/LegalPages.tsx`, `DRAFT`) — need approved texts.
- [ ] The support address is a constant in two places: `client/src/lib/site.ts` `SUPPORT_EMAIL` and `server/Web/Site/SiteEndpoints.cs` `SiteInfo.SupportEmail`.
- [ ] Customers: Потребители → **Импорт от keys.db** (the desktop key generator's database — preview, then per key: new account with an invitation link / onto an existing account / skip), or create them by hand. Do not copy the office database to production unless you want the office accounts there too.
- [ ] AI Accounting platform: Настройки и API → generate the API key (if the integration is used).
- [ ] Backups scheduled and one restore tested.
- [ ] Outbound HTTPS to `www.bnb.bg`: „Валутни курсове“ downloads the exchange rates from БНБ's site (check from the server: `curl -sI https://www.bnb.bg/` → 200). Without it nothing else breaks, but the rates stay empty: „Вид Клиент“ in „Счетоводство Плюс - Приходи“ finds no rate, and a document in another currency in „Счетоводство Плюс - Разходи“ stays a problem in «Провери» (its amounts cannot be turned into euro).
- [ ] Run the checks against the new install (README → Fidelity; `tools/auth-flows.mjs`, `tools/site-flows.mjs`, `tools/service-flows.mjs`, `tools/ui-check/run.ps1 service.mjs -Role admin -Base …`).

## 8. Known gaps — fix before going on the internet

1. ~~**Forwarded headers / client IP.**~~ **Done 2026-11-18:** `SCHETI_PROXY`
   (§3) turns on ASP.NET's forwarded-headers middleware (`Program.cs`; the
   `cloudflare` mode also reads `CF-Connecting-IP`), and `AuthSessions.ClientIp`
   no longer believes `X-Forwarded-For` by itself — without `SCHETI_PROXY`
   forwarded headers are ignored. What remains: **keep the app reachable only
   through the proxy** (the packages bind it to 127.0.0.1), since the proxy's
   headers are trusted from whoever connects.
2. **No CAPTCHA** on registration / „Забравена парола?“ (both are throttled per
   address). Consider Cloudflare Turnstile or hCaptcha for a public site, or
   turn registration off and create accounts by hand.
3. **No two-factor sign-in** for admins.
4. **Security headers** (CSP, HSTS, X-Frame-Options) are not set by the app —
   the packages' Caddy / nginx configs set HSTS, `nosniff` and a referrer
   policy; with the Cloudflare Tunnel, enable HSTS in Cloudflare (SSL/TLS →
   Edge Certificates). A CSP is still open.
5. A deploy restarts the process: users lose the unsaved rows of open tabs
   (their clients, settings and generated files are in the database). Deploy
   outside office hours.

## 9. What the app does about accounts and payments (2026-11-18)

- Roles: Администратор, Потребител, Безплатен потребител (trial), Счетоводство
  Плюс потребител (created by the AI Accounting platform). Access = the role +
  an activation window „Активен от – до“ (README → Accounts and roles).
- **No payment processing.** The admin issues invoices elsewhere and moves the
  window (user card, or several users at once: „Удължи +1 месец / +1 година /
  До дата…“). The account's optional profile (име, фамилия, телефон, фирма,
  ЕИК) is there for the invoice.
- Reminder: N days before „Активен до“ the user sees a strip with the price and
  the support address (and an e-mail, once per end date); for 30 days after
  the end, „Абонаментът изтече“.
- Password recovery: §5. Links are one-time, stored hashed (`core.password_links`).
- „Новини“: the admin's messages (Администрация → Новини) — the bell in the top
  bar, `/news`; per-account read marks (`core.news_reads`).
- „Моите файлове“ limits: an on / off switch and the general numbers
  (Настройки), and per account (user card: общият / свой / без лимит); the oldest
  files not marked „Запазен“ make room; kept files are never removed. Off = no
  account has a limit.

## 10. Decisions for the meeting

- [ ] Where it runs: a VM (Docker + compose, simplest — mirrors the office
      install) vs a container platform; EU data location (GDPR — accounting data).
- [ ] PostgreSQL: managed (backups and updates included) vs a container on the VM.
- [ ] Domain and TLS (Let's Encrypt via Caddy/Traefik, or the platform's).
- [ ] Mail provider and the sender address (§5); who reads `support@bulmaroffice.com`.
- [ ] Backups: schedule, retention, where the copies live, restore drill.
- [ ] Monitoring: uptime check on `/api/health`, log collection, an alert e-mail.
- [ ] A staging copy for testing changes before production (the office install
      can play that role only if the data may be mixed — it may not).
- [ ] Deployment: from the (new) git repository — build the image in CI,
      deploy by tag; who has access to the secrets.
- [ ] The §8 fixes, CAPTCHA, legal texts — who and when.
- [ ] How customers come in: keys.db import, by hand, or a migration from the office database.
- [ ] Later: online payment / invoicing integration (today it is manual by design).

## 11. Working on the code

```powershell
docker compose up -d --build                 # the office install (http://localhost:8108)
.\dev-run.ps1 -Port 5199                     # server from source against the same DB
.\client-tool.ps1 typecheck                  # client checks inside docker
.\tools\ui-build.ps1                         # client build → server\wwwroot for dev-run
```

On the original machine npm cannot reach the registry (TLS interception), so
client tooling runs in docker; a normal machine can use `npm ci` in `client/`.

Checks (see README): the byte-identity gates `tools/compare-*.mjs` (+
`tools/RefHarness`), `tools/auth-flows.mjs`, `tools/site-flows.mjs`,
`tools/service-flows.mjs` (accounts, password links, news, reminders, limits,
keys.db, e-mail), `tools/*-flows.mjs` per module, and the browser walk-throughs
in `tools/ui-check/` (Playwright in docker). The checks create and delete
their own throwaway accounts — never point them at real users. Test a new
build on a second port first (README → Develop), then deploy.
