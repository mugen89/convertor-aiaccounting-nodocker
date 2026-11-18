# API for the AI Accounting platform

## The simplest integration: plain links (no account, no API)

The AI Accounting conversions work **without an account**. Link the platform's
users straight to the page they need:

| Page | Address |
|---|---|
| AI Accounting - Приходи | `https://<scheti host>/ai/sales` |
| AI Accounting - Разходи | `https://<scheti host>/ai/purchases` |
| AI Accounting - Чуждестранни разходи | `https://<scheti host>/ai/foreign-purchases` |
| AI Accounting - Протоколи | `https://<scheti host>/ai/protocols` |
| AI Accounting към Microinvest | `https://<scheti host>/ai/microinvest` |

A visitor uploads the export, checks, fixes and downloads the file. Nothing is
kept for them: no „Моите файлове“, and the AI Протоколи settings last only while
they work (up to 8 hours without activity). Signing in from that page keeps the
file they were working on — except on Чуждестранни разходи, which keeps nothing
between visits (since 2026-11-16): leaving the page, signing in or reloading
starts it empty again.

## Accounts through the API

When the platform's users should have an account — „Моите файлове“, saved AI
Протоколи settings, or the converters — the platform creates them in Scheti and
signs them in with one-time links. Those users get the role **AI Accounting
потребител**: the AI Accounting conversions (Приходи, Разходи, Чуждестранни
разходи, Протоколи, → Microinvest) are free for them (as for everybody); the four
converters (Приходи, Разходи, Протоколи, Чуждестранни документи) open for
browsing only, unless the Scheti admin activates the account (Администрация →
Потребители → „Активен от / до").

**For now (development):** a newly created user gets an activation window of 12
months from the day of creation, so the converters are open too — the admin
setting „Нов акаунт: пълен достъп (месеци)"; 0 restores the rule above.

## Authentication

The Scheti admin generates the key in **Администрация → Настройки и API →
Генерирай ключ**. It is shown once; Scheti keeps only its hash. Generating a new
key disables the old one at once.

Send it with every request, either way:

```
X-Api-Key: sk_scheti_…
Authorization: Bearer sk_scheti_…
```

Base URL: `https://<scheti host>/api/integration/ai-accounting` (behind a
reverse proxy set `SCHETI_PUBLIC_URL` so the sign-in links carry the public
address).

Every answer is JSON `{ "data": …, "notices": [] }`; a refusal is
`{ "error": { "title": …, "message": … } }` with HTTP 400 / 401 / 403 / 404 / 409.

## Endpoints

### `POST /users` — create or update

```json
{ "externalId": "12345", "email": "ivan@firma.bg", "name": "Фирма ООД",
  "username": "ivan", "password": "…" }
```

`externalId` (the platform's user id, ≤ 100 chars) and `email` are required.
`username` defaults to the e-mail's local part (made unique); `password` is
optional — without one the user signs in only through links. `name` is shown to
the admin as a note.

Idempotent: the same `externalId` again updates the e-mail / name / password and
answers `"created": false`. An e-mail already used by another account → 409.

```json
{ "data": { "created": true, "id": 7, "externalId": "12345", "username": "ivan",
            "email": "ivan@firma.bg", "role": "ai", "disabled": false, "hasPassword": false,
            "access": { "aiAccounting": true, "converters": false,
                        "summary": "AI Accounting — свободно; конвертори — само преглед" } } }
```

### `GET /users/{externalId}`

The same object, without changes.

### `PATCH /users/{externalId}`

```json
{ "email": "new@firma.bg", "password": "…", "disabled": true }
```

Every field optional. `disabled: true` blocks the account and ends its open
sessions; `false` unblocks it.

### `POST /users/{externalId}/login-link`

```json
{ "target": "/ai/sales" }
```

Answers `{ "url": "https://…/api/auth/link?token=…", "expiresAt": "…" }`. Open
the URL in the user's browser: it signs in once, within 10 minutes, and lands on
`target` (a path of this app — `/`, `/ai/sales`, `/ai/purchases`,
`/ai/foreign-purchases`, `/ai/protocols`, `/ai/microinvest`; anything else falls
back to `/`). A used or expired link lands on the sign-in page
(`/login?link=invalid`, or `/login?link=blocked` for a blocked account).

## Example

```sh
curl -X POST https://scheti.example/api/integration/ai-accounting/users \
  -H "X-Api-Key: $KEY" -H "Content-Type: application/json" \
  -d '{"externalId":"12345","email":"ivan@firma.bg","name":"Фирма ООД"}'

curl -X POST https://scheti.example/api/integration/ai-accounting/users/12345/login-link \
  -H "X-Api-Key: $KEY" -H "Content-Type: application/json" \
  -d '{"target":"/ai/sales"}'
```

Every call is written to the admin's activity log (event „API (AI Accounting)").
