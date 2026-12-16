# Scheti — web edition

**The main Scheti product.** The web version of the Scheti converters (the
WinForms app in `../SchetiSalesConvertor` is legacy now): import Excel/TXT
exports, straighten them out in an Excel-like grid, and generate import files
for **Счетоводство+** (BMScety V3.0, Windows-1251) or **Microinvest Делта Pro**
(.xls).

History and open items: [`docs/PROJECT_LOG.md`](docs/PROJECT_LOG.md) ·
moving to another machine: [`../SETUP.md`](../SETUP.md) · **handing it over /
hosting it for customers: [`docs/HANDOFF.md`](docs/HANDOFF.md)**.

The AI Accounting section is **„Обработка на файлове от AI Accounting“** in the interface (since
2026-11-17 — the files come from AI Accounting and go to Счетоводство Плюс or
Microinvest): its cards name the target — „Счетоводство Плюс - Приходи“ …,
„Microinvest Разходи“ — and the help names AI Accounting as the source. (From
2026-11-16 to 11-17 the interface called AI Accounting itself „Счетоводство
Плюс“; the role label „Счетоводство Плюс потребител“ is from then.) Code,
routes, the API, the admin's integration settings and these docs keep the AI
Accounting name.

| Module | Route | Account | What it produces |
|---|---|---|---|
| AI Accounting (interface: „Обработка на файлове от AI Accounting“ → „Счетоводство Плюс - Приходи“ …) — Приходи / Разходи / Чуждестранни разходи / Протоколи | `/ai/sales`, `/ai/purchases`, `/ai/foreign-purchases`, `/ai/protocols` | **not needed** | BMScety from the AI Accounting OCR export |
| AI Accounting към Microinvest (interface: „Microinvest Разходи“) | `/ai/microinvest` | **not needed** | Делта Pro workbook (.xls) |
| Конвертор за импорт приходи | `/sales` | needed | приходи (BMScety) |
| Конвертор за импорт разходи | `/purchases` | needed | разходи (BMScety) |
| Протоколи за самоначисляване на ДДС | `/protocols` | needed | протоколи (BMScety, V2/V3) |
| Чуждестранни Документи | `/foreign` | needed | разходи + протоколи from one import |
| Сравнение на дневници НАП ⇄ Счетоводство+ | `/diary-compare` | needed — **paid like the converters** since 2026-11-18 (activation or trial; free for any account 11-17 → 11-18, open to visitors before) | Excel reports: what the suppliers declared to НАП vs the purchase diary from Счетоводство+, Microinvest Делта Pro or `ПОКУПКИ.TXT` — [`docs/DIARY_COMPARE.md`](docs/DIARY_COMPARE.md) |

**The public site.** Nobody has to sign in to see the site: the home page (the
hub), the AI Accounting converters and the pages Ръководства (`/guides`),
Въпроси и отговори (`/faq`), За нас (`/about`), Контакти (`/contact`),
Общи условия (`/terms`) and Поверителност (`/privacy` — both still drafts).
Signing in (`/login`, `/register`) unlocks the converters and the diary
comparison (both with the paid access — activation or trial), „Номенклатура
документи", Моите файлове and Моят акаунт. The AI Accounting platform can link
straight to the AI pages.

The home page has three sections: „Счетоводство Плюс“ (AI Accounting, free)
left, „Импорт и осчетоводяване на документи от Excel и TXT към Счетоводство
Плюс“ (the four converters) right — a soft yellow until the account is signed
in and activated, then it fades — and „Проверки“ below (paid too since
2026-11-18: the same yellow and fade, no „Безплатно“ badge). The only Вход /
Регистрация buttons are in the top bar.

**Чуждестранни разходи — „Вид Доставчик“** (since 2026-11-16; renamed and
given a second code on 2026-12-03, from the accountants). Under „Вид Доставчик“
(formerly «Количествени сметки») the foreign lane offers two choices, each with
the payable's (Кт) „Дефиниране на подсметка“ code in a box the user can change:
„Доставчик - количество (PV)“ (formerly «Количество», the default — quantities
from col T on the expense debits) and „Доставчик неколичествен - валута (PN)“
(formerly «Валутни операции», no quantities). Under either choice (since
2026-12-06 — Счетоводство Плюс takes another code than PN only with a currency)
every document whose currency (col U) is not EUR gets its amount in that currency
(Σ col Z) in the payable's quantity slot under the choice's code, and Счетоводство
Плюс derives the rate; EUR documents keep PN and an empty slot (else the program
changes the account's type), and the currency checks (one currency, Z on every
line, Σ Z not zero and of the EUR total's sign) run under both. With „Вид
Доставчик“ off nothing goes in any slot and every payable gets PN. An ⓘ beside „Вид Доставчик“ lists every code
(A… активна, P… пасивна, *A / *B активно-пасивна) with its meaning, hovering a
box says what its code means, and an empty or unknown code is refused at
«Конвертирай». The second choice is never switched on by itself and goes back to
the first with each new file. The page keeps nothing between visits: leaving it,
signing in or reloading starts it empty (the uploaded copy is deleted). The web
edition only — see [`docs/PROJECT_LOG.md`](docs/PROJECT_LOG.md).

**Разходи — „Вид Доставчик“ too, and documents in another currency in euro**
(since 2026-12-15). The same switch, choices, code boxes and ⓘ in place
of «Количествени сметки»; here the quantities are in col S, the currency in col T
and the amount in it is Σ col Y. This export has no euro amounts: V / X / Y and the
VAT credit's AB–AF are in the currency of col T, and until then a dollar invoice was
written as that many euro. Now every amount of such a document is divided by the „за
1 евро“ rate of the document date from „Валутни курсове“, **whatever „Вид Доставчик“
says** — the switch and its choice decide only what goes beside it: PV + the
quantities + Σ Y, or PN + Σ Y, or (off) PN and nothing. Leva posted from 2026 go by
the fixed 1,95583; posted before, when the books were in leva, they stay as in the
file, and a third currency posted then is a problem. The accounts and the diary's
amounts are fitted by at most a cent each, so that the statement balances and the
diary equals it. The grid shows the amounts in euro with Валута / Курс към / Курс за
1 € / Във валута beside them, and «Курс към дата…» as on Приходи. «Провери» finds two
currencies in a document, an unknown code, no document date, no rate for the day, and
a diary document whose AB–AF do not add up to Y; the editor always has [T] Валута.
Unlike the foreign lane, the switch and the choice do not re-lock a finished check
(it is the same under each). The cash statement is in euro only. A file without such
documents gives the same file as before.

**Разходи refuses the foreign export** (since 2026-12-07). The foreign export
(sheet „Експорт Чуждестранни“) has two more columns than the ordinary one (J ЕИК /
K VAT, AI „Обща сума евро“), so each lane, reading by its own positions, would take
the other's columns shifted without an error. Чуждестранни разходи always refused an
ordinary export; Разходи now refuses a foreign one by the same row-3 test
(`AiForeignPurchaseParser.IsForeignLayout`: „VAT“ in K, „евро“ / „EUR“ in AI) and
names the lane to use. Before, it read the VAT № as the debit account and the EUR
total as the payable, and asked only for a folder (col AP) and an operation name
(col AL — the foreign file's cash account).

**Приходи — „Вид Клиент“** (since 2026-12-06 as „Клиент във валута“; laid out and renamed 2026-12-07 after
the accountants' „Настройки клиенти“).
The AI sales file has every amount in euro; col T says the invoice's currency. The
launcher's options are three numbered sections under the file: **1 „Настройки на
сметки в дебит“** (клиент · Дт сметка) — „Вид Клиент“ in a yellow box with
„с внимание“ (use with caution), **off by default and again with every new file**,
which opens two choices, each with its code box: „Клиент - количество (AV)“ and
„Клиент неколичествен - валута (AN)“; **2 „Настройки на сметки в кредит“**
(приходни сметки · Кт) — «Количествени сметки», **off by default since 2026-12-07**
(until then on, as on the desktop), now the revenue accounts' switch
alone; **3 „Други настройки“** — „Сч. дата = дата на документа“. Until 2026-12-07
„Клиент във валута“ sat under «Количествени сметки» and worked only with it on;
„Вид Клиент“ works on its own. Off, the grid and the file are what they were. On, a document whose
currency (col T) is not EUR gets the code of the choice — **AV** by default under
the first (активна, количествена, партидна, към дата: the receivable's twin of the
foreign lane's PV), **AN** under the second (the twin of its PN) — on the receivable
(Дт, col AM), and its amount in that currency in the
receivable's quantity slot: Σ col Y × the „за 1 евро“ rate of the document date
(col E) from „Валутни курсове“, to the cent, half away from zero, negative on a
credit note like its euro. Счетоводство Плюс divides the two to get the rate, so a
cent of rounding is fine. A EUR document keeps AN and an empty slot.
The grid gets Валута / Курс към / Курс за 1 € / Във валута after „Общо“ and a
tile „Във валута · GBP“; «Курс към дата…» above the grid moves the rate's day for
the selected documents in a currency or for all of them (✎ in the cell, the
document date in its tooltip), or puts them back on their own dates. A day without
a rate (before the starting date, not downloaded yet), an unknown code in col T or
two currencies in one document is a problem in «Провери» (the fix editor then shows
[T] Валута); an empty or unknown code is refused at «Конвертирай». Switching „Вид
Клиент“ re-locks a finished check; the choice, the codes and «Количествени сметки»
only shape the file and are read at «Конвертирай» (the amounts are the same under
either choice). The choice and the codes are kept for the tab. The cash
statement (Дт 501 / Кт 411) is unchanged. The three sections make the side panel
taller than a 1080-high window, so on every AI lane the «Действия» card now sticks
to the panel's bottom edge when the options above do not fit (they scroll under
it); when everything fits it stands where it was. Code:
`server/Web/AiSales/AiSalesCurrency.cs`, `AiSalesLane.cs`,
`server/Domain/AiAccounting/AiAccountingOutput.cs` (`Generate(batch, quantities,
code)`), `client/src/modules/ai/lanes/{LanePage.tsx,RateDateDialog.tsx}`.

**Протоколи — „ЕИК на клиента“ hidden, „Сч. папка“ stands out** (since
2026-12-07: the ЕИК field only confused users, and they forgot to fill in the
folder). The export names its client above the header
(„ИМЕ dd.MM.yyyy“ | ЕИК) and «Провери» takes the ЕИК from there, so the field —
needed while the export was in development — is hidden. It shows only for a file
without its client's ЕИК (the older samples) or when «Конвертирай» asks for one, so
such a file can still be converted. The line under the group says where the client
comes from: „Клиентът се чете от файла при «Провери».“, „Клиент от файла: …“ or
„⚠ Файлът не съдържа ЕИК на клиента — въведете го (9 или 13 цифри).“ „Сч. папка“
is in a frame, yellow with „Попълнете папката“ while it is empty or „0“, and then
«Конвертирай» asks first — a warning, not a refusal: „Отказ“ (the default) goes back
to the field with the 0 selected, „Конвертирай“ writes the file with папка 0 as
before. The browser only: the server still requires a 9 / 13-digit ЕИК at
«Конвертирай» and writes what it wrote. Code:
`client/src/modules/ai/AiProtocolsPage.tsx`, `protocolsMicro.css`.

**Greek letters in a document №** (since 2026-12-03, the AI lanes). The import
file is Windows-1251, which has no Greek: the letters were written as `?`, and
„ΤΔΑ 100" / „ΤΠΥ 100" became the same „??? 100" (the desktop does the same).
Приходи, Разходи and Чуждестранни разходи (col D) and Протоколи (the protocol №
and the invoice № of the STTV comment) put them in Latin by a fixed table —
the keys of the Greek keyboard: Α→A Β→B Γ→G Δ→D Ε→E Ζ→Z Η→H Θ→U Ι→I Κ→K Λ→L
Μ→M Ν→N Ξ→J Ο→O Π→P Ρ→R Σ/ς→S Τ→T Υ→Y Φ→F Χ→X Ψ→C Ω→V; lower case → upper case,
an accented letter → its letter. As the file is read (before the grouping and
the duplicate check) and when a number is typed in an editor. One line in the
check's result for the whole file; the cells blue with a blue bar, the tooltip
gives both forms. Names are left as they are. Code:
`server/Domain/AiAccounting/GreekLetters.cs`, `client/src/modules/ai/greek.ts`.

**„Номенклатура документи"** (since 2026-11-17). The Excel / TXT converters
(приходи, разходи, протоколи, Чуждестранни Документи) give each row the
Счетоводство Плюс code of its document type through the account's own list:
the types (code, name, „Отрицателни суми" — 3, 13 and 23 by default) and the
text checks („е точно" → the code or name of a type → „съдържа", top to
bottom). The defaults are the reference list from Счетоводство Плюс (1 … 260) and
the three types and keywords the converters had, in their order. Opened from
the top bar („Номенклатура", signed in) and from each converter's „Настройки";
one list per account (`DocTypeNomenclature` table in the account's schema, no
row = the defaults). The „Счетоводство Плюс" pages do not use it — their file
carries the code. Code: `server/Domain/Sales/DocTypeNomenclature.cs`,
`/api/account/doc-types`, `client/src/components/DocTypesDialog.tsx`.

**„Валутни курсове"** (since 2026-12-06). The exchange rates — БНБ's, since
2026 the ECB's euro reference rates — taken from БНБ's own site (bnb.bg, since
2026-12-07: one small XML file per day, the download of its search by date). A
weekend or holiday gets the last table before it: BNB has none for such a day, so
the day before is asked. BNB's tables before 01.01.2026 are the lev's (leva for
the units of a currency): the page and the export show such a day in leva, as BNB
published it („Единици“, „Лева (BGN)“, „За 1 лев“), a day of 2026 for one euro. The calendar and the updater are the Microinvest
spin-off's engine. Stored once for the whole
installation in the `core` schema (`rate_tables`, `rates`, `rate_days`,
`rate_currencies`). Every signed-in account has the page (`/rates`, „Курсове" in
the top bar and the account menu): all currencies on a date, or one currency
over every day / 3 months back / 3 calendar months, and „Експорт в Excel" (the
spin-off's workbook — real dates and numbers). The admin keeps it in
Администрация → Валутни курсове: the starting date (01.01.2026 by default; every
day from it until today that is missing is downloaded), the daily update (on,
05:00 Bulgarian time by default) and „Пълно изтегляне" (now, in the background,
with progress and „Спри"), plus the state — the days there are, the last table,
whether today's update has run, the last check and the last download. The
server checks every 30 minutes; once the hour has passed and today's update has
not run it runs it, and marks the day done only when it succeeds (the setting
`rates_daily_done`) — the checks after that read one cached setting and stop.
At 05:00 today's table is not out yet (the ECB publishes in the afternoon), so
the morning update brings the rates up to yesterday. The AI Accounting sales
lane's „Вид Клиент“ and the documents in another currency on „Разходи“ (above)
take their rates from here. Code:
`server/Web/Rates/`, `client/src/pages/Rates.tsx`,
`client/src/pages/admin/RatesTab.tsx`.

**No message forms** (removed 2026-11-16): questions, access requests and
problem reports go by e-mail to the support address **support@bulmaroffice.com**
(`client/src/lib/site.ts` `SUPPORT_EMAIL` and `server/Web/Site/SiteEndpoints.cs`
`SiteInfo.SupportEmail`); `/report` now leads to Контакти. The contact details
shown next to it are set in Администрация → Настройки и API → „Сайт и контакти“.

## Run

```powershell
cd SchetiWeb
docker compose up -d --build      # http://localhost:8108
```

* The container joins the existing `pgstack_net` network and uses the existing
  PostgreSQL container (`postgres`), database **`scheti_sales_convertor_web`**, role
  **`scheti_sales_convertor_web`**. Everything sensitive is in `.env` (not in git):
  `SCHETI_DB` (connection string) and `SCHETI_ADMIN_USER` /
  `SCHETI_ADMIN_PASSWORD` — the **first administrator**, created once, when the
  account table is empty. Change that password after the first sign-in
  (Моят акаунт → Парола); later edits of the variables do nothing.
* Optional: `SCHETI_PUBLIC_URL` — the public address behind a reverse proxy
  (used in password links and the AI Accounting sign-in links);
  `SCHETI_SMTP_HOST` / `SCHETI_SMTP_FROM` (+ `_PORT`, `_USER`, `_PASSWORD`,
  `_SECURITY`, `_REPLY_TO`) — outgoing e-mail for „Забравена парола?“ and the
  expiry reminder (without them both go through the admin);
  `SCHETI_NEW_ACCOUNT_MONTHS` — the mode of a NEW installation (unset = commercial);
  `SCHETI_PROXY` — behind Cloudflare (`cloudflare`) or Caddy / nginx (`1`): https
  and the visitor's address from the forwarded headers (unset on 8108 — no proxy).
  All of it: [`docs/HANDOFF.md`](docs/HANDOFF.md) §3; ready install packages
  (Docker / without Docker) in `../Handoff/`.

## Accounts and roles

| Role | Access |
|---|---|
| *(no account — a visitor)* | the AI Accounting conversions only; files are not kept, AI Протоколи settings only while working (8 h idle) |
| **Администратор** | everything + Администрация |
| **Потребител** | AI Accounting always; the converters and the diary comparison while the activation window (Активен от – до, set by the admin) covers today |
| **Безплатен потребител** | AI Accounting always; the converters and the diary comparison during the trial (the admin's „пробен период" in days, from registration) or an activation window; otherwise browse only |
| **Счетоводство Плюс потребител** (role `ai`, accounts the AI Accounting platform creates) | AI Accounting always; the converters only within an activation window |

**Вътрешен / търговски режим** (Администрация → Настройки и API → „Достъп на
новите акаунти“, since 2026-11-18 an explicit switch). *Internal* (the office
install, 8108): every new account — registered or created by AI Accounting —
gets full access (all but the admin panel) for N months (12) from the day it
is created. *Commercial* (a customer-facing install): a new account is a free
user on the trial; the admin activates it after payment (invoices are issued
outside the app). A fresh database starts commercial unless
`SCHETI_NEW_ACCOUNT_MONTHS` says otherwise; the dashboard shows the mode.

**The service side** (2026-11-18):
* *Expiry reminder* — N days before „Активен до“ (Разни, 7 by default) a quiet
  line under the top bar with the date, the admin's price text and the support
  address; „Абонаментът изтече“ for 30 days after; the trial's last day. Also
  by e-mail once per end date when a mail server is configured.
* *„Забравена парола?“* — with a mail server the account's e-mail gets a
  one-time link (2 h); without one the request appears on the dashboard and
  the admin sends a link from the user's card (72 h; an account without a
  password gets an invitation, 7 days). `/reset-password?token=…` sets the
  password and signs in.
* *„Новини“* — the admin writes (Администрация → Новини: kind, audience, now or
  scheduled, read counts); signed-in users get a bell with the unread count in
  the top bar (it drops down once per sign-in) and the page `/news`.
* *Profile* — optional име, фамилия, телефон, фирма, ЕИК at sign-up and in
  Моят акаунт → Профил (the admin sees them; invoices).
* *Моят акаунт → Абонамент* — the window, days left, the price, a renewal mail link.

*Browse only* (the converters): every page opens, but importing, converting,
generating and saving settings are refused by the server. Anyone can register (free user) unless the
admin turns registration off. AI Accounting users are created by the platform
through the API — see [`docs/AI_ACCOUNTING_API.md`](docs/AI_ACCOUNTING_API.md).

**Every account has its own data** — clients, settings, dictionaries, templates,
saved states — in its own PostgreSQL schema (`t_<user id>`); nobody sees another
account's clients. The account tables (users, sessions, activity, settings) are in
the `core` schema. *Моят акаунт → Пренасяне от desktop програмата* imports a
desktop `DB\scheti.db` into the account (all modules' tables, replacing what the
account had).

**Администрация**: dashboard (the installation's mode, who is online, imports and
generated files per day, subscriptions running / ending / ended, trials and
activations about to end, password requests, refused attempts, per-module and
per-user stats); users (filter chips — активни, изтичат до 30 дни, изтекли, без
активация, блокирани, поискали нова парола; profile columns, „Моите файлове“
usage; on the selected rows: удължи +1/+3/+6 месеца / +1 година / до дата,
блокирай / отблокирай; Excel export; create, activate from–to, a password link
or invitation, new password, new trial, end sessions, delete with all data, the
account's own file limits; **„Импорт от keys.db“** — the desktop key generator's
customers: preview, then per key a new account with an invitation / the window
onto an existing account / skip); **Новини**; the full activity log (filters,
Excel export); sessions; settings (the internal / commercial switch, trial days,
registration, „Моите файлове“ limits, e-mail status and a test e-mail, the
site's contact details, the AI Accounting API key); **Валутни курсове** (the
starting date, the daily update and its hour, „Пълно изтегляне", the state —
see above); **Разни** (the price text, the expiry reminder).

**Моите файлове** (`/conversions`): every file a user generates is kept in their
account — download one or a .zip, mark „Запазен", add notes, delete, or let
not-kept files go automatically after 7 / 30 / 90 / 365 days (off by default).
The admin can cap it per account — an on / off switch (off = no account has a
limit; the numbers are kept), N files and/or M MB in general, and per account
„общият / свой / без лимит“: when a new file does not fit, the oldest files not
marked „Запазен“ go first; kept files are never removed — if they alone fill the
limit the new file is not stored (the download is not affected) and the page
says so.

Each browser tab keeps its own working set (imported rows, undo, holding areas)
in memory — dropped after 36 h idle or a container restart; the sales module's
**Запазени състояния** (💾) are persisted.

## Fidelity

The conversion engine is the desktop code itself (`server/Domain`), not a
rewrite. `tools/RefHarness` compiles the **original, unmodified** desktop engine on
.NET Framework 4.7.2 and `tools/compare-*.mjs` diff its files against the web
build's, byte for byte, over the sample files in the repository. The checks sign
in as a throwaway account (created and deleted by `tools/lib/auth-preload.mjs`):

```powershell
cd tools\RefHarness; dotnet build -c Release; cd ..\..
node --import ./tools/lib/auth-preload.mjs tools/compare-sales.mjs http://localhost:8108
node tools/auth-flows.mjs http://localhost:8108          # accounts, roles, API, isolation
node tools/site-flows.mjs http://localhost:8108          # visitors, the public site, no message forms
node --import ./tools/lib/auth-preload.mjs tools/ai-flows.mjs http://localhost:8108   # AI lanes' rules, „Вид Доставчик“, „Вид Клиент“, Greek letters in a №
#   „Вид Клиент“ on a real file in pounds: SCHETI_SALES_GBP=<path> (skipped where missing)
node --import ./tools/lib/auth-preload.mjs tools/doctypes-flows.mjs http://localhost:8108   # „Номенклатура документи"
node tools/rates-flows.mjs http://localhost:8108          # „Валутни курсове": the page, the export, the admin tab (two throwaway accounts; settings put back)
node tools/service-flows.mjs http://localhost:8118 [http://localhost:8119 http://localhost:8125]   # the service side; the 2nd/3rd: a copy with SMTP + its mailpit — best on a copy with its OWN database (it posts news for a moment)
node tools/proxy-flows.mjs http://localhost:8118 none|proxy|cloudflare   # SCHETI_PROXY: the Secure cookie and the visitor's address
```

`compare-ai.mjs` needs the server in Development mode (it uses a dev-only raw
generate endpoint); run it signed in too (the preload), or the visitors' upload
limit stops it half way. `compare-sales` / `-purchases` / `-protocols` /
`-foreign` first put their throwaway account on a „Номенклатура документи" that
resolves document types exactly as the desktop did (`tools/lib/legacy-doctypes.mjs`
— the web resolves more texts by default, e.g. the bare „2" of the OCR exports'
column-number row), so they compare the emitters like for like. Details of what was adapted for the web are in
[`docs/PORTING_GUIDE.md`](docs/PORTING_GUIDE.md).

„Сравнение на дневници" has its own engine in `server/Domain/DiaryCompare` — it
began as the standalone .NET 9 app's, copied unchanged; since 2026-11-17 it is
developed here only: the НАП side is NAP's „Справка за обявени продажби от
регистрирани по ЗДДС лица към ЗЛ“ (.xlsx), the accounting side the Счетоводство+
diary (monthly Excel or the accumulated pipe CSV, which was taken for NAP's before) and,
since 2026-11-30, NAP's own ПОКУПКИ.TXT from any program (months kept elsewhere) and, since
2026-12-16, the VAT workbook of Microinvest Делта Pro (its purchase diary is the second sheet).
`tools/DiaryCompareVerify` is retired ([`docs/DIARY_COMPARE.md`](docs/DIARY_COMPARE.md)):

```powershell
node tools/diary-flows.mjs http://localhost:8108         # a visitor refused; the real sample files, reports
```

Not carried over from the desktop, on purpose: the activation-code licensing
(replaced by accounts and roles), the SQLite backup/restore panel and the
self-updater.

## Develop

* `server/` — ASP.NET Core 9. `.\dev-run.ps1 -Port 5199` runs it against the same
  database (reads `.env`).
* `client/` — React 18 + TypeScript + Vite. npm cannot reach the registry from this
  Windows host (TLS interception), so the tooling runs in docker:
  `.\client-tool.ps1 typecheck`, `.\tools\ui-build.ps1` (build + copy into
  `server\wwwroot` for `dev-run`).
* `tools/ui-check/` — headless Chromium walk-throughs with screenshots, signed in
  as a throwaway account (`-Role admin|normal|free|ai`):
  `.\tools\ui-check\run.ps1 auth.mjs -Role admin`; the public site as a visitor:
  `.\tools\ui-check\run.ps1 site.mjs -NoAuth`, its admin side:
  `.\tools\ui-check\run.ps1 site-admin.mjs -Role admin`; the diary comparison
  (`-Mount` adds the standalone app's sample folder):
  `.\tools\ui-check\run.ps1 diary-compare.mjs -Mount "<sample folder>:/diary"` (signed in; it checks that a visitor is sent to sign in);
  the foreign lane's „Вид Доставчик“ (choices, codes, the ⓘ): `.\tools\ui-check\run.ps1 foreign-currency.mjs`;
  the same on „Разходи“, with its documents in another currency (the rates, «Курс към дата…», the editor): `.\tools\ui-check\run.ps1 purchases-currency.mjs`;
  the sales lane's „Вид Клиент“ (the three sections, the switch, both choices and their codes, the columns, «Курс към дата…», the file — `-Mount` the
  folder with the file in pounds, never copied into the project): `.\tools\ui-check\run.ps1 sales-currency.mjs -Mount "<folder>:/gbp"`;
  Greek letters in a № (the line, the blue cells, the editors, the dark theme): `.\tools\ui-check\run.ps1 greek-numbers.mjs`;
  „Валутни курсове" (the page, the export, the admin tab — nothing saved): `.\tools\ui-check\run.ps1 rates.mjs -Role admin`;
  „Номенклатура документи": `.\tools\ui-check\run.ps1 doc-types.mjs`;
  AI протоколи + Microinvest (the hidden ЕИК, the folder warning, the review, the ledgers, the download; a file that
  names its client is optional — `-Mount "<folder>:/client"` with `client-row.xlsx`, a copy of
  a протоколи export with „ТЕСТ КЛИЕНТ ЕООД 07.12.2026“ | `111111111` in B1 / C1, kept outside the project):
  `.\tools\ui-check\run.ps1 aiprot-micro.mjs -Mount "<folder>:/client"`;
  the service side (admin tabs, the bell, the reminder, sign-up, password
  pages, the keys.db preview): `.\tools\ui-check\run.ps1 service.mjs -Role admin -Base http://scheti-web-next:8080`
  — always with `-Base` on a test copy (it changes the price for a moment).
* Trying a build without touching the live container: `docker build -t
  scheti-web:next .`, run that image on another port with the same `.env` and
  network (`docker run -d --name scheti-web-next --network pgstack_net --env-file
  .env -p 8118:8080 scheti-web:next`), run the checks against it, then
  `docker compose up -d --build` and remove the test container. A test copy runs
  the daily rate update too (a minute after it starts, then every 30 minutes,
  into the same database): remove it once the test is over, so two servers do
  not download at the same hour.
