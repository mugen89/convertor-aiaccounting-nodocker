# Project log — Scheti web edition

The web edition is the main product from now on; the desktop app
(`../SchetiSalesConvertor`) is legacy and kept as the engine's reference. This
log records what was built, the decisions behind it, what was verified, and what
is still open. Newest entries first. Setup and moving the projects:
[`../../SETUP.md`](../../SETUP.md); architecture:
[`PORTING_GUIDE.md`](PORTING_GUIDE.md); the AI Accounting API:
[`AI_ACCOUNTING_API.md`](AI_ACCOUNTING_API.md).

---

## 2026-12-16 — „Сравнение на дневници“: the VAT workbook of Microinvest Делта Pro

Another accounting-side format was asked for: the month's VAT workbook that Microinvest Делта Pro writes. Its purchase
diary is not on the first sheet.

- **The file:** one Excel workbook (BIFF8 `.xls`) with the VAT papers of a month: the VAT return, the purchase diary
  (the second sheet), the sales diary, the VIES declaration. Layout and rules: `DIARY_COMPARE.md`.
- **It was not refused before, it was read wrongly:** the Счетоводство+ reader takes every sheet with a row of column
  numbers, so the sales came in as purchases, the title became the company's name, the period came from the documents'
  dates and „Ф-ра“ was unknown. **A comparison made with such a file before this change should be repeated.**
- **New reader** `Domain/DiaryCompare/Parsing/MicroinvestDiaryParser.cs`, an accounting-side format:
  - the purchase diary is found by its title, whatever the sheet's place or name; the sales diary and VIES are not
    compared, and the import log says so; a workbook with sales only is refused;
  - company, ИН and month from the titles: every document belongs to the „Данъчен период“, also one dated months before;
  - Делта Pro's short type names written as in НАП's report („Ф-ра“ → „01 - Фактура“); an unknown one stays, with a
    warning;
  - **the control sums come from the VAT return in the same workbook** (кл. 30 – 43), because „Общо:“ is all zeros in
    the program's file. In the real file seen they are equal to the cent.
- **Changed beside it** (nothing else reads differently): `SchetiSheetParser` — four helpers opened to the assembly and
  an optional parameter for the type's text; `ImportDiagnostics` — files with the same ЕИК are one company even when the
  name is spelled differently; `DiaryImporter` (registration); the „not a diary“ message, the legend's first line, the
  start screen's step 2, field 2's tooltip, the help (a section, the FAQ), the public guide, the card on the home page.
- **Verified:**
  - old against new version over 179 sample files: 371 answers the same, 9 different — the Microinvest files only;
  - **this package's build** (`docker build ./source`, the same as `app/`): `diary-flows` **102/102** (84 unchanged, 18
    new, on invented files and a real one), `site-flows` 30/30, `ai-flows` 247/247; `compare-ai` 118,
    `compare-purchases` 8, `-sales`, `-protocols`, `-foreign`, `-aiprot-micro`, all byte-identical (the converters do not
    use this code); in the browser `diary-compare.mjs` **61/61** (7 new), `site.mjs` 40, `hub.mjs` 53.
- **Open:**
  - only „Ф-ра“ was seen in a real file; the other short names are from Делта Pro's own list of document types. A month
    with credit notes, customs documents or protocols would confirm them;
  - no НАП report of that company was at hand: the comparison itself was seen on an invented pair only.

**In this package** since 2026-12-16 (`main`). Nothing to set up on a server: no new URL, no database change, no C# newer
than 12. It runs on the office installation since the same day.

---

## 2026-12-15 — Разходи: „Вид Доставчик“ as on „Чуждестранни разходи“; documents in another currency booked in euro (OUTPUT CHANGE for such documents)

The quantities and the currencies of „Чуждестранни разходи“ were asked for on the ordinary purchases lane too
(`/ai/purchases`, `/api/ai-purchases/ordinary`).

- **What was wrong without it.** The foreign export has both amounts of a document (col Z in its currency, col AI
  „Обща сума евро“). The ordinary one has only the first: V / X / Y and the VAT credit's AB–AF are in the currency of
  col T. The lane wrote them as they are, so an invoice for 1 234,56 dollars was booked as 1 234,56 euro. **Files
  imported before this change with such an invoice have it at the dollar number.**
- **Now:**
  - **„Вид Доставчик“** in place of «Количествени сметки» (on by default, as that was), with the foreign lane's two
    choices, code boxes, hover and ⓘ. A document in euro keeps PN and an empty slot, always.

    | „Вид Доставчик“ | Дт accounts | Кт of a document in another currency |
    |---|---|---|
    | on, „Доставчик - количество“ (default) | article quantities (S) | code **PV**, Σ Y in its currency |
    | on, „Доставчик неколичествен - валута“ | no quantities | code **PN**, Σ Y in its currency |
    | off | no quantities | PN, nothing |

  - **The amounts of a document in another currency go in euro in all three rows**: ÷ the „за 1 евро“ rate of the
    document date from „Валутни курсове“ (a made-up 1 234,56 USD of 15.06.2026 → `K401|PV|$|1063,63|1234,56|`). On the
    foreign lane the amounts are euro whatever the switch says, so they are here: a switch about quantities does not
    decide what an amount means. A file with euro documents only is byte for byte what it was.
  - **Leva:** posted from 01.01.2026 → by the fixed 1,95583, the leva beside it; posted before → as in the file (the
    books were in leva). Posted = the accounting date: from the tax period, or the document date with „Сч. дата =
    дата на документа“. A third currency posted before 2026 is a problem that says why.
  - **Cents:** the total and the VAT are rounded on their own (half away from zero); the accounts and the diary's
    amounts get the left-over cents, at most one each, so the statement balances and the diary says the same. A gap
    that is in the export stays visible.
  - **«Провери»** finds: two currencies in one document (a line with an amount and no currency is in euro; one without
    amounts does not count), a code that is no currency (T painted), no document date, no rate for the day, and a
    diary document whose AB–AF do not add up to Y (they may be in another currency than the rest).
  - **«Курс към дата…»**, the four columns (Валута / Курс към / Курс за 1 € / Във валута) and the tile „Във валута“,
    as on „Приходи“, whenever the file has such a document. „Основа“, „ДДС“, „Общо“ and „Операции (имена)“ are in euro;
    „Редове на документа“ shows the file's own amounts with their currency and says so.
  - **The editor** has `[T] Валута` after `[S]`, always. A currency typed there turns the document's amounts into euro
    and brings the columns at once (the reply carries them).
  - The switch, the choice and the codes do not re-lock a finished check here (it is the same under each; the summary
    line follows). On the foreign lane they do, as before. The choice goes back to the first with each new file, the
    codes stay for the tab. A code is asked for only when a document in another currency is there to carry it.
  - „Сч. дата = дата на документа“ is above „Вид Доставчик“ on this page, so that it stays in sight on a low window.
- **Not changed:** the cash statement (Дт 401 PN / Кт 501) — in euro, without the amount in the currency, as on
  „Приходи“; the foreign lane; the sales lane's output (its rate code moved to a shared place, below).
- **Code.** New: `Domain/AiAccounting/Purchases/AiPurchaseEuroDocument.cs` (the document in euro, as the shared
  writer's `IPurchaseEmitDocument` — `PurchaseFileEmitter`'s code is unchanged), `Web/AiPurchases/AiPurchasesCurrency.cs`
  (which documents, by which rate, what is a problem; runs after every `Validate`), `Web/AiCommon/AiCurrencyRates.cs`
  (the rate, its messages and columns — taken out of `AiSalesCurrency`, shared by the two lanes). `AiPurchaseParser`
  reads col T. `AiPurchaseOutput.Generate` with two arguments is still the desktop's file, which `/dev/generate` and
  `compare-ai` use. No database change. Visitors without an account have all of it (the rates are read from memory).
- **Verified** (old build against new):
  - 13 real ordinary exports, both date rules, both quantity modes: every file identical except the ones with a
    document in dollars or in leva of 2026, which differ in that document only; the raw files (`/dev/generate`) all
    identical, and on screen nothing else moved;
  - a real export of 367 documents, four of them in dollars: under each of the three settings exactly those four
    differ, and every statement balances;
  - 1500 random documents in nine currencies, with discounts, credit notes and mixed VAT credit, under the three
    settings: every statement balances, every diary equals its statement, no account is a cent away from its own amount.
  - **This package's build** (`docker build ./source`, the same as `app/`): `compare-ai` 118, `compare-purchases`,
    `-foreign`, `-sales`, `-protocols`, `-aiprot-micro`, all byte-identical; `ai-flows` **247/247** (73 new, on two
    invented samples — the euro amounts worked out apart, in whole numbers, from the rates the page „Валутни курсове“
    shows), `site-flows` 30/30, `conversions-flows`; in the browser the new `purchases-currency.mjs` **49**,
    `foreign-currency.mjs` 47, `sales-currency.mjs` 61, `site.mjs` 40, `ai.mjs`; no browser errors.
- **Open:**
  - no real document in another currency that goes into the diary was seen: the five real ones are all „без дневник“.
    The rule for AB–AF comes from the layout, and the check above stops it if the export does otherwise;
  - the cash statement of a document in another currency closes the payable in euro only;
  - a credit note goes by the rate of its own date, so it may not clear its invoice to the cent in euro. «Курс към
    дата…» puts it on the invoice's date; whether that should be the rule is for the accountants.

**In this package** since 2026-12-16 (`main`). On the live server (`ai-acc-version`: .NET 8, the sub-path) it adds one
**new URL**, `POST /api/ai-purchases/ordinary/rate-date`, and nothing for the database; no C# newer than 12. **It needs the
exchange rates there** („Валутни курсове“: outbound HTTPS to `www.bnb.bg`): without them a document in another
currency on „Разходи“ stays a problem in «Провери», where until now it went through at the wrong amount. It runs on the
office installation since 2026-12-15.

---

## 2026-12-07 (7) — „Валутни курсове“: the days before the euro in leva, as БНБ published them; every date field dd.mm.yyyy

Two requests from the users of the rates page: Bulgaria took the euro on 01.01.2026, so the days before it are
against the lev and should be shown so — the page showed them for one euro, which read as a strange conversion;
and every date should be entered and shown as dd.mm.yyyy, the format the users know — the date boxes showed the
browser's own format (mm/dd/yyyy in an English browser).

- **The days before the euro.** BNB's tables before 01.01.2026 are the lev's: „Лева (BGN)“ is leva for the units
  („За единица валута“, 1 … 100000), „Обратен курс: за един лев“ the units for one lev. From 2026 they are
  „Чуждестранна валута за едно евро“ and „Евро за единица чуждестранна валута“, so the rate column turns round at
  the change. The store keeps every table as published — e.g. USD on 30.12.2025 1.66355 / 0.601124 — but the page
  and the Excel export showed every day for one euro, a leva day worked out through 1.95583 (USD 1.175697 per
  euro, a number BNB never published). Now a day before 2026 is shown in leva: „Единици | Лева (BGN) | За 1 лев“
  with BNB's own numbers, as written (six significant digits, no zeros added); a day of 2026 keeps „За 1 евро |
  Евро за единица“ unchanged. A period across 01.01.2026 (one currency, every day) has both pairs, each row filling
  its own. The note under the heading says „До 31.12.2025 курсовете са в лева (BGN), както ги е обявила БНБ.“; the
  export has the columns of the eras it holds, explains each pair, and its source line is „Източник: БНБ (bnb.bg) —
  до 31.12.2025 курсовете на лева, от 2026 г. референтните курсове на ЕЦБ.“
  - Code: `RateLine` (`server/Web/Rates/RateStore.cs`) carries the table's base, units, rate and BNB's reverse
    instead of a rate per euro; `RatesEndpoints.cs` (each line of `/api/rates/view`: `base`; `perEuro` / `euroPer`
    for a day in euro, `units` / `leva` / `perLev` for a day in leva, the other pair null; the notes);
    `RatesWorkbook.cs` (the columns of the eras present; the leva numbers in General, so a cell shows what BNB
    wrote); `client/src/pages/Rates.tsx` (the columns per era, the lead text); the admin tab's text. No database
    change.
  - **The conversions are unchanged.** „Вид Клиент“, the only converter that uses the rates, takes
    `ExchangeRate` (`RateStore.Find` → units per euro). The export's amounts are in euro, so euro × units per euro
    is the right sum on a day of 2025 too: the leva rate through 1.95583 gives what the leva rate gives on the
    sum in leva.
- **Dates dd.mm.yyyy.** An `<input type="date">` shows the browser's own format (12/07/2026 in an English
  Chrome), an `<input type="time">` 05:00 AM. New `client/src/components/DateInput.tsx` (a new shared component;
  its styles are added to `client/src/styles/components.css`, nothing existing changed):
  - `DateInput` — a text box in dd.mm.yyyy (it also reads 7.12.2026, 07/12/2026, 07122026 and 2026-12-07) with
    a calendar of its own: Monday first, Bulgarian months, month and year lists, „Днес“, at page level like the
    other popups. The value stays ISO (`''` for none), so no caller's logic and no API changed. A whole valid date
    is passed on as it is typed; a wrong one is framed red, and the box shows the value again when it is left.
    Escape closes the calendar first, wherever the focus is, and a dialog only after it.
  - `TimeInput` — HH:mm, 24 hours.
  - Used by every date field of the app: „Валутни курсове“ (the date) and the admin's tab (the starting date and
    the hour); Активност (от / до); the user's card (активен от / до); Новини (the publish date and hour — was a
    `datetime-local`); the converters' setters — Разходи (Сч. дата), Протоколи (дата на протокола, счетоводна
    дата), Чуждестранни документи (Сч. дата пок. / прот.), Приходи (Дата на осчетоводяване…), „Счетоводство Плюс -
    Протоколи“ (счетоводна дата) and „Курс към дата…“. No native date or time box is left. A rule for the
    future in `PORTING_GUIDE.md` §6.
- **Verified** on the office build, on a test copy with its own database (the rate tables copied, so nothing was
  downloaded): `tools/rates-flows.mjs` **75/75** (11 new: 30.12.2025 has all 29 currencies in leva, USD 1 =
  1.66355 лв. / 0.601124 за 1 лев, JPY for 100 units, leva × „за 1 лев“ ÷ units ≈ 1 on every line; USD over every
  day: the days in leva, then those in euro; the exports' columns); the browser check of the rates pages as an
  admin **37/37** (the date as dd.mm.yyyy; a typed 30.12.2025 → the leva columns and the note; 31.02.2026 framed
  and put back; the calendar — Пн … Нд, the day in the box, Escape, „Днес“; the admin's starting date and hour);
  „Курс към дата“ in the sales lane (61), and the service, admin, protocols, purchases, foreign, sales-dialogs, AI
  and AI-protocols browser checks — all pass, no browser errors; the client typecheck. **This package's build**
  (`docker build ./source`, the same as `app/`), on such a test copy: `tools/rates-flows.mjs` **75/75** and the
  rates browser check **37/37**; its server also builds as C# 12.
- **What an installation does:** nothing — the tables already downloaded are shown in their own terms.

**In this package** since 2026-12-07 (`main`). On the live server (`ai-acc-version`): no new URLs, nothing for the
database; `/api/rates/view` answers with the new fields (only the rates page reads it). No C# newer than 12. It runs
on the office installation since the same day.

---

## 2026-12-07 (6) — „Валутни курсове“ from БНБ's own site (bnb.bg)

The exchange rates are now taken from the official source, БНБ's own site. Nothing else changes: the calendar,
the updater, the store, its tables, and what the pages, the export and „Вид Клиент“ get from them.

- **What BNB offers.** The page „Валутни курсове на чуждестранни валути“
  (`https://www.bnb.bg/Statistics/StExternalSector/StExchangeRates/StERForeignCurrencies/index.htm`) has a search
  by date; its own download (`?downloadOper=true&group1=first&firstDays=DD&firstMonths=MM&firstYear=YYYY&search=true&showChart=false&showChartButton=false&type=XML`)
  is one small file per day (~9 KB, UTF-8 with a BOM): `ROWSET` of `ROW` — the first (`GOLD` 0) is the header
  (`TITLE` with the date, the words over the columns), every currency a `ROW` with `GOLD` 1 (`CODE`, `NAME_`,
  `RATE`, `REVERSERATE`, `CURR_DATE`), the gold `GOLD` 2. Since 01.01.2026 the ECB's rates — units for one euro,
  no units column; before that the lev's — leva for `RATIO` units (1 … 100000), back to 2000 and earlier (the
  rouble is „n/a“ since 2022). A day without a table — a weekend, a Bulgarian holiday, a day not out yet — gets
  BNB's page „Няма данни по избраните критерии“ (HTTP 200). The period search is no use here: three months at
  most, not across 31.12.2025, one currency.
- **What changed:** `server/Web/Rates/BnbSource.cs` (new: `BnbSource` — the requests, `BnbFile` — the reading) in
  place of the previous source's page reader (removed); `RatesService.Source`; the page's „Източник:“
  (`Source.Name` = „БНБ (bnb.bg)“) and the export's line („Източник: БНБ (bnb.bg), от 2026 г. референтните курсове
  на ЕЦБ. Записано на …“); comments in `RateModel.cs` / `RateStore.cs` (in the schema only its SQL comment).
  Docs: `APP_README.md`, `HANDOFF.md` §7 and this package's README §1 (outbound HTTPS to `www.bnb.bg`). No
  database change.
  - **The table in force.** The engine wants, for every day, the table in force that day (a Sunday has Friday's,
    a holiday the last one before it). BNB answers only for the day of a table, so `BnbSource` asks the day
    before on „Няма данни“, back to 14 days (Christmas with a weekend and a moved holiday is six).
  - **Strict, as before:** the file must be of the asked day (every row's `CURR_DATE` too); leva or euro by the
    header's own words („Лева (BGN)“ / „Чуждестранна валута за едно евро“), and they must agree with the date
    (euro from 01.01.2026); the reverse rate must fit the rate; the sanity ranges (DKK, CZK, HUF, JPY) — for a
    leva table through 1.95583, because BNB's leva tables have no row for the euro. The XML is read with DTDs
    prohibited and no resolver.
  - **Paced.** BNB's site protects itself against bursts: a test copy that asked four at a time (~13 requests a
    second) got ~270 files in ~20 s, then the whole site refused that machine for about four minutes („This page
    can't be displayed … The incident ID is …“, HTTP 200). So `BnbSource` sends one request at a time, one second
    after the previous answer — a year is ~260 requests, some five minutes; the daily update is a handful. The
    refusal page is recognised: the admin reads „Сайтът на БНБ (bnb.bg) временно отказва заявките на този
    сървър…“, and for 20 minutes no request goes out (the running download's remaining pages fail at once; the
    daily update tries again at its next check).
- **Verified:**
  - BNB against the 233 tables of 01.01–06.12.2026 the office installation had taken before: every date, currency,
    unit and rate the same — 6,757 of 6,757. The stored reverse rates differ only for IDR and KRW (rounded to six
    decimals before); nothing shows them — the pages compute 1 ÷ rate. No table on any of the 98 weekend days nor
    on the nine weekday holidays (02.01, 03.03, 10.04, 13.04, 01.05, 06.05, 25.05, 07.09, 22.09) — exactly the
    days the installation maps to an earlier table.
  - The reader compiled outside the app — C# 12 on .NET 9 (Windows) and on .NET 8 (`sdk:8.0`, Linux) — on the 340
    saved files: the 233 tables, 107 „no data“, none refused; the leva files of 2000, 2010, 2020 and 2025 read as
    leva tables (DKK 7.4429 per euro in 2000). Live, the step back: a Monday before the day's publication → the
    Friday in 4 requests, a Sunday → Friday (3), 02.01.2026 → 01.01 (2), Easter Monday 13.04.2026 → 09.04 (5),
    28.12.2025 → 23.12.2025 in leva (6), 01.01.2000 → 30.12.1999 (3; USD 1.0046 per euro, the ECB's rate at the
    end of 1999). Against a fake site serving the saved files: four asked at once go one at a time ~1.05 s
    apart; after the refusal page the next days fail without a request.
  - The app on a test copy with its own empty database: its first update took all of 2026 — 233 tables, 340
    days — the same as the office installation's in every table, rate and the table of every day. Then an
    earlier starting date and „Пълно изтегляне“ (through the admin's API): from 01.10.2025, 92 days in 91 s,
    nothing refused; 15.12.2025 shows USD 1.1753 / JPY 182.32 per euro from the leva table, 24.12 and 28.12.2025
    „Важи курсът от 23.12.2025.“, 31.12.2025 → 30.12.2025, 02.01.2026 → 01.01.2026. `tools/rates-flows.mjs`
    **64/64** and the browser check of the rates pages (as an admin) passed against it.
- **The tables already downloaded stay** (the same numbers); nothing to do on an installation that has them.

**In this package** since 2026-12-07 (`main`). On the live server (`ai-acc-version`) the exchange rates need
**outbound HTTPS to `www.bnb.bg`** — nothing else: no new URLs, no database change. No C# newer than 12. It runs on the office installation since the same day.

---

## 2026-12-07 (5) — This package brought up to date (`main`): the six entries below

- **`source/`** — the changes of 2026-12-06 („Валутни курсове“; Чуждестранни разходи: a code only with a
  currency), 2026-12-06 (2) („Клиент във валута“), 2026-12-07 («Количествени сметки» off by default in Приходи),
  2026-12-07 (2) (Разходи refuses the foreign export) and 2026-12-07 (3) + (4) (Приходи: „Вид Клиент“, the sticky
  «Действия»; Протоколи: the hidden ЕИК, the folder warning): 43 files, 12 of them new, each as it runs on the
  office installation. The e-mail notice of new registrations (`SCHETI_OFFICE_EMAIL`) stays as it is — none of
  these touches its files. Still .NET 9, as this branch was; nothing newer than C# 12.
- **`app/`** rebuilt from this `source/` (the Docker build's `/app`, as README §9): `Scheti.Web.dll` / `.pdb`,
  `wwwroot/index.html` and the page bundles change, two bundles are new (the rates page, an icon); every other file
  is byte-identical to the 2026-12-04 build.
- **`docs/`** — `APP_README.md` and this log, cleaned as before (no client names).
- **What the server needs now:** **outbound HTTPS to `www.bnb.bg`** for the exchange rates (since 2026-12-07 (6); one file per day;
  the requests carry the date and a generic user agent only). The daily update runs at 05:00 Bulgarian time by
  default (Администрация → Валутни курсове) in every running copy of the app — a test copy on the same database
  downloads too, so stop it after the test. The four rate tables appear by themselves in `core`
  (`CREATE TABLE IF NOT EXISTS`). **New URLs:** the page `/rates`; `/api/rates/{info,view,export}` (every
  signed-in account), `/api/admin/rates` (+ `/pull`, `/stop`), `POST /api/ai-sales/rate-date`.
- **Verified** on that very build, run beside the office installation on its database (Production on 8118, a
  Development copy on 8119): `ai-flows` **174/174**, `diary-flows` **84/84**, `site-flows` **30/30**,
  `rates-flows` **64/64**; byte identity with the desktop — `compare-ai` **118/118**, `compare-sales` (18),
  `compare-purchases` (8), `compare-protocols` (5), `compare-foreign`, `compare-aiprot-micro` (12) all identical;
  in the browser `sales-currency.mjs` **59/59**, `aiprot-micro.mjs` **39/39**, `foreign-currency.mjs` **47/47**,
  `rates.mjs` **23/23**, `greek-numbers.mjs` **24/24**, `site.mjs` **40/40**, `hub.mjs` **53/53**,
  `diary-compare.mjs` **54/54**, `ai.mjs` no errors. (The tests live in the development repository, not here.)
- **For `ai-acc-version`** (the live server: .NET 8, the sub-path): a trial merge of this `main` into it, made
  locally and not pushed — one conflict, in this log (both sides add entries at the top: keep both, `main`'s
  entries above „2026-11-27 — .NET 8“); the code merges by itself (`AiProtocolsPage.tsx` keeps `withBase` and gets
  the hidden ЕИК and the folder warning; `Program.cs` maps the rates' endpoints after its `UsePathBase`, so they
  answer under the sub-path). The new pages reach the server only through the API helpers and the router, which
  `withBase` and the router's `basename` already cover. The merge builds with the .NET 8 SDK and passes the same
  checks on ASP.NET Core 8.0.34 with the same numbers, byte identity included; under the sub-path
  (`SCHETI_BASE_PATH=/app/convertor`) `ai-flows` **174/174**, `rates-flows` **64/64**, `site-flows` **30/30**, and
  in the browser `rates.mjs` **23/23**, `sales-currency.mjs` **59/59**, `aiprot-micro.mjs` **39/39**, `ai.mjs` no
  errors. So the other programmer can merge `main` into `ai-acc-version` as it is; the live server then needs the
  outbound HTTPS above.

---

## 2026-12-07 (4) — Протоколи: „ЕИК на клиента“ hidden, „Сч. папка“ warns before «Конвертирай»

**Asked for**, with a screenshot of the протоколи page: hide „ЕИК на клиента“ — it was needed while the export was
in development and now only confuses — and make „Сч. папка“ stand out, because users forget to fill it in: when it
is empty or 0, «Конвертирай» warns (a warning, not a refusal).

### What changed (the browser only)

- **„ЕИК на клиента“ hidden.** The current export names its client above the header („ИМЕ dd.MM.yyyy“ | ЕИК) and
  «Провери» takes the ЕИК from there (`ApplyClientFromFile`, unchanged). The field shows only when it is needed: a
  file without its client's ЕИК — every sample in the repository is such an older file — or a «Конвертирай» that
  asked for it (the server's refusal is unchanged). Hiding it always would have left such a file impossible to
  convert. A new file hides it again.
- The line under the group says where the client comes from: „Клиентът се чете от файла при «Провери».“ before the
  check, „Клиент от файла: <name>“ (green), or „⚠ Файлът не съдържа ЕИК на клиента — въведете го (9 или 13 цифри).“
  (yellow) with the field.
- **„Сч. папка“** has its own frame, with the label and the value in bold. While it is empty or „0“ the frame is
  yellow (the theme's warning colours, a bar on the left) with „⚠ Попълнете папката“. The ribbon group is now
  „Клиент и папка“.
- **«Конвертирай» with the folder empty or 0 asks first** — a warning, not a refusal: „„Сч. папка“ не е попълнена
  (празна или „0“) — протоколите ще се запишат с папка 0. / Попълнете папката или конвертирайте въпреки това.“
  „Отказ“ is the default and goes back to the field with the 0 selected; „Конвертирай“ goes on as before (the file
  with папка 0).
- Guide („Файл, клиент и папка“, the issue about «Конвертирай»), README.

### Where

`client/src/modules/ai/AiProtocolsPage.tsx`, `protocolsMicro.css`; `client/src/site/guides.ts`, `README.md`;
`tools/ui-check/aiprot-micro.mjs`.

### Verified

- `tools/ui-check/aiprot-micro.mjs`: 39 checks. It had not run since the page moved from `ail-` to `apm-` class
  names (it stopped at the first `.ail-file`), so its selectors are brought up to date. New checks:
  - the folder's yellow frame and „Попълнете папката“;
  - the hidden field and its line before «Провери»;
  - the field with the warning for a file without the ЕИК;
  - the warning on «Конвертирай»: Конвертирай / Отказ, „Отказ“ the default, nothing written, back in the field;
  - „Конвертирай“ on the warning → on to the ЕИК refusal as before;
  - a folder → no frame, no question;
  - a copy of the sample with a client row (kept outside the repository, mounted as `/client`) → no field, „Клиент от файла:
    ТЕСТ КЛИЕНТ ЕООД“, and `BULSTAT=111111111` in the file.
- `compare-protocols`, `compare-aiprot-micro`: byte-identical (no server change).

Deployed with (3), below. **In this package** since 2026-12-07 (`main`).

---

## 2026-12-07 (3) — Приходи: „Вид Клиент“ with two choices, the options in three sections (the accountant's „Настройки клиенти“)

**Asked for**, after the accountants had tested the cases (everything worked) and drawn the settings as they want
them („Настройки доставчици“, „Настройки клиенти“): a visual change in the sales lane — the currency checks as
radio buttons under one check that turns them on, the main check again off by default.

### 1. What changed

- **Three numbered sections** under the file card, as in „Настройки клиенти“:
  1. „Настройки на сметки в дебит“ (клиент · Дт сметка);
  2. „Настройки на сметки в кредит“ (приходни сметки · Кт);
  3. „Други настройки“.
- **1 — „Вид Клиент“** (until now „Клиент във валута“) is in the yellow box with the ⓘ and „с внимание“. It is off by
  default and again with every new file. On, it opens two choices, each with its code box:
  - „Клиент - количество (AV)“ — what „Клиент във валута“ did: a document in another currency than EUR gets AV
    and its amount in that currency on the receivable;
  - „Клиент неколичествен - валута (AN)“ — **new**: the same amount, under AN. It is the twin of the foreign lane's
    PN, which the accountant tested. Both codes are on the „Дефиниране на подсметка“ list.

  A EUR document keeps AN and an empty slot under either choice. Off, the file is what it was.
- **2 — «Количествени сметки»** is now the revenue accounts' switch alone (off by default since 2026-12-07).
  Until now „Клиент във валута“ sat under it and worked only with it on. „Вид Клиент“ works on its own, and
  changing «Количествени сметки» no longer re-locks a finished check.
- **3 — „Сч. дата = дата на документа“**, unchanged.
- **Texts:** the accountant's, minus two phrases that contradict the separate section 2: the main hint's „количествата
  и“, and that AV „гледа колоната с количество“. The receivable's choice does not touch the quantities.
- **Re-locks:** switching „Вид Клиент“ on or off, and „Сч. дата“. The choice, the codes and «Количествени сметки» are
  read at «Конвертирай» (the amounts are the same under both choices). The refusals name the choice: „При „Клиент
  неколичествен - валута“ въведете кода за Дт сметката — обикновено AN.“, „Кодът „XY“ при „Клиент - количество“ не е
  от списъка „Дефиниране на подсметка“ (ⓘ до „Вид Клиент“) — например AV.“
- **Fixed on the way:** since 2026-12-06 the ordinary „Разходи“ page showed the sales-only „Клиент във валута“ box (the
  server ignored it), and its gate text named it. Both are gone.
- **«Действия» sticks** to the side panel's bottom edge on every AI lane when the options above do not fit; they
  scroll under it. The three sections made the sales panel 970–1007 px tall, with 738 px visible at 1500×900 and 918
  at 1920×1080. Nothing changes when everything fits.

### 2. Not done

- The suppliers PDF („Настройки доставчици“) implies the same split for „Чуждестранни разходи“: a «Количествени
  сметки» for the expense accounts, separate from „Вид Доставчик“ (today PV / PN also decide the quantities). It was
  not asked for and is not done.
- Still open from 12-06: an AV vs PV test import; the cash statement is unchanged.

### 3. Where

| Part | Files |
|------|-------|
| The lane | `server/Web/AiSales/AiSalesLane.cs` (`CurrencyOn` = `CurrencyMode` alone; `NonQuantityMode` / `NonQuantityMarker`; `RequireCode(code, choice, usual)`), `AiSalesCurrency.cs` (`NonQuantityCode` = "AN"), `server/Web/AiCommon/AiLaneSupport.cs` (options / convert / session fields, the re-lock text) |
| The writer | `server/Domain/AiAccounting/AiAccountingOutput.cs`, `AiAccountingBatch.cs` — comments only: the writer already wrote whatever code it was given |
| The page | `client/src/modules/ai/lanes/LanePage.tsx` (`OptionsSection`, `ClientKind`, the sticky card), `laneApi.ts`, `lanes.css`; `AccountCodes.tsx`, `RateDateDialog.tsx` (comments) |
| Texts | `client/src/site/guides.ts`, `README.md` |
| Checks | `tools/ai-flows.mjs`, `tools/ui-check/sales-currency.mjs` (rewritten) |

### Verified

On side containers (`scheti-web:next`; 8118 Production, 8119 Development, the same database) before the swap:

- `tools/ai-flows.mjs`: all 174 checks. New:
  - „Вид Клиент“ works on its own and only it re-locks;
  - the choice, the codes and «Количествени сметки» change without a new check;
  - AN codes are cleaned and refused like AV ones;
  - on a real file in pounds (kept outside the repository): AV + pounds on the 5 receivables; the same file with AN, or with a typed AH,
    under the second choice; «Количествени сметки» off → the receivables unchanged; „Вид Клиент“ off → the file
    without it.
- `tools/ui-check/sales-currency.mjs`: 59 checks — the sections, the defaults, yellow in both themes, the choices
  locked while off, the ⓘ, the code boxes, the re-lock, «Курс към дата…», the downloads, the narrow window, a new file,
  the ordinary „Разходи“ without the box, «Провери» / «Конвертирай» in view at 1500×900.
- `foreign-currency.mjs` 47, `site.mjs` 40, the `ai.mjs` walk-through without browser errors.
- The engine: `compare-ai` (118 cases), `-purchases`, `-foreign`, `-sales`, `-protocols`, `-aiprot-micro` — all
  byte-identical.

**Deploy:** the office installation (8108) at 12:36, with (4) — the tested image itself; the previous one kept for
a rollback. 8108 was idle (10 minutes with only health checks and idle tabs polling). After: the start log clean,
the bundle with the new texts.

**In this package** since 2026-12-07 (`main`), with (4).

## 2026-12-07 (2) — Разходи refuses the foreign export (it read it with every column from K shifted)

**Reported**, with a real foreign export (5 documents, 2 of them in USD): reading it, the accounting folder in col AR
was not taken, and a cash account was asked for that is not needed.

### 1. What it was

- The file is the **foreign** export (sheet „Експорт Чуждестранни“, 45 columns: J ЕИК / K VAT, AI „Обща сума евро“,
  the folder in AR). „Чуждестранни разходи“ reads it right — on 8108, before any change: 5 documents, 0 problems,
  the folder from AR on every Row 1, no cash statement (the payments are „По сметка - банкова“ / „С карта -
  банкова“), converted.
- The two problems are what **„Разходи“** says about it: „Липсва счетоводна папка (кол. AP)“ — the ordinary export
  has the folder in AP, this file has „Наименование на счетоводна операция за плащане в брой“ there — and „Липсва
  име на операция (кол. AL)“ — AL here is „Номер на счетоводна сметка за плащане в брой“, hence "cash account".
- Worse, and not shown: „Разходи“ reads by position, so everything from K on was one or two columns off without an
  error — Дт сметка = the VAT №, Кт сметка = the EUR amount, Плащане = „ДА“ (the без ДДС дневник flag), code of
  operation = the payable 40111, amounts 0. With the two "missing" cells filled in it would have converted a wrong
  file. „Чуждестранни разходи“ has refused an ordinary export from the start (`CheckLayout`); „Разходи“ had no
  check the other way.

### 2. What changed

- **„Разходи“ refuses the foreign export** at «Провери», so «Поправи», «Раздели файла» and «Конвертирай» stay
  locked: „Файлът не можа да бъде прочетен: / Файлът е експорт на чуждестранни разходи. / В ред 3 има „VAT Номер на
  Доставчик“ в кол. K и „Обща сума евро“ в кол. AI. / За чуждестранни разходи използвайте „Счетоводство Плюс -
  Чуждестранни разходи“.“
- **One test for both lanes:** `AiForeignPurchaseParser.IsForeignLayout` (row 3: „VAT“ in K, „евро“ / „EUR“ in AI) —
  the foreign lane's own check moved out unchanged; the ordinary parser refuses exactly what it accepts. Run over
  every sample on this machine it picks out the four foreign exports and nothing else (no ordinary purchases
  export, sales export or protocols file).
- **Texts:** the „Разходи“ guide's question about the foreign export now quotes the message and says that
  „Чуждестранни разходи“ reads the folder from AR and asks for no cash account; README.

### 3. Where

| Part | Files |
|------|-------|
| The guard | `server/Domain/AiAccounting/Purchases/AiPurchaseParser.cs` (`RefuseForeignLayout`), `AiForeignPurchaseParser.cs` (`IsForeignLayout`; `CheckLayout` uses it) |
| Texts | `client/src/site/guides.ts`, `README.md` |
| Checks | `tools/ai-flows.mjs` (+1) |

### Verified

On side containers (`scheti-web:next` on 8118 Production, then 8119 Development, the same database) before the swap:

- the reported file: „Разходи“ → „Проверката не успя.“ with the message, every action locked; „Чуждестранни разходи“ →
  5 documents, 0 problems, the same file as on 8108 before (the folder; the 2 USD documents PV + Σ Z, the 3 EUR PN);
- `ai-flows` **166/166** — 1 new: the foreign sample in „Разходи“ is refused and the message names the foreign lane;
- `site` **40/40**, `foreign-currency` **47/47**, `ai` no browser errors;
- byte identity — `compare-ai` **118/118**, `compare-purchases` (8), `compare-foreign` all identical (the harness
  compiles the desktop's sources: the desktop, legacy, has no such check and is unchanged);
- the client typecheck. No new C# syntax.

**Deploy:** the office installation (8108) at 11:14 — the tested image itself; the previous one kept for a rollback.
8108 was in use at 11:07, so the swap waited for five minutes with no request but the health probe and „Новини“.
After: healthy, 0 restarts, nothing in the log; on 8108 `ai-flows` **166/166**, the reported file in both lanes as
on the side copy, `foreign-currency` **47/47**.

### Not done

- „Microinvest Разходи“ also reads the ordinary export by position and has no such check — it stays as it is until
  the spin-off's engine comes in.

**In this package** since 2026-12-07 (`main`).

---

## 2026-12-07 — Приходи: «Количествени сметки» off by default (OUTPUT CHANGE for the default); „Клиент във валута“ in yellow, „с внимание“

**Asked for**, with a screenshot of the sales launcher: «Количествени сметки» off by default in the sales lane, and
„Клиент във валута“ marked in yellow, for use with caution. An info table was asked for too — the ⓘ with
„Дефиниране на подсметка“ already stands beside „Клиент във валута“, so nothing more was needed. This settles
2026-12-06 (2) „Open“ item 2.

Earlier the same morning, about Чуждестранни разходи: under „Доставчик неколичествен - валута“ (PN) a document in
another currency should carry its original amount on the credit side — it already does; checked on 8108, recorded
under 2026-12-06 „Open“ item 1. No change.

### 1. What changed

- **«Количествени сметки» starts off on the sales lane** („Счетоводство Плюс - Приходи“, signed in or a visitor).
  A user who does not touch it now gets the file without the quantities on the revenue accounts — what the switch
  off gave before. The two purchases lanes and the desktop keep it on. Once changed it is kept for the tab; a new
  file does not reset it (only „Клиент във валута“ goes off with every new file). „Клиент във валута“ is locked until
  «Количествени сметки» is on, as before.
- **„Клиент във валута“ in yellow, on or off:** its block on the theme's warning colours (background `--warn-soft`,
  left bar `--warn-strong`, border `--warn-border` — every theme, dark included) with a tag „⚠ с внимание“; hovering
  the tag: „Използвайте с внимание — проверете кода, курса и сумите във валута, преди да импортирате файла в
  Счетоводство Плюс.“ What the option does is unchanged.
- **Texts:** the sales guide's step „Задайте отметките“ (off by default; the yellow option, with caution); README.

### 2. Where

| Part | Files |
|------|-------|
| The default | `server/Web/AiSales/AiSalesLane.cs` (`Session`: `Quantities = false`); a comment in `server/Web/AiCommon/AiLaneSupport.cs` |
| The page | `client/src/modules/ai/lanes/LanePage.tsx` (the start before the server answers, `ClientCurrency`), `lanes.css` (`.ail-caution`, `.ail-caution-tag`) |
| Texts | `client/src/site/guides.ts`, `README.md` |
| Checks | `tools/ai-flows.mjs` (+7), `tools/ui-check/sales-currency.mjs` (+5; `shots/sc-00-*.png`) |

### Verified

On side containers (`scheti-web:next` on 8118 Production and 8119 Development, the same database) before the swap:

- `ai-flows` **165/165** — 7 new: the sales lane starts off and the ordinary purchases lane on; «Конвертирай»
  without the switch = the file with it off, on → the quantities (a longer file); „Клиент във валута“ switched on
  while «Количествени сметки» is off is not in effect (the test stands), the main switch on re-locks it; a new file
  keeps the main switch;
- `ui-check/sales-currency.mjs` **42/42** — the start (both off, „Клиент във валута“ locked, no code box); the yellow
  block and its tag locked, on, and in the dark theme (the computed colours = the theme's warning colours); the rest
  as on 2026-12-06 after switching the main switch on;
- `foreign-currency` **47/47**, `site` **40/40**, `hub` **53/53**, `ai` no browser errors;
- byte identity — `compare-ai` **118/118** (it sends the switch, so the default does not reach it), `compare-sales`,
  `compare-purchases` (8), `compare-protocols`, `compare-foreign`, `compare-aiprot-micro` all identical;
- the client typecheck. No new C# syntax (an object initializer).

**Deploy:** the office installation (8108) at 09:44 — the tested image itself; the previous one kept for a rollback.
8108 was idle (two minutes with no request but the health probe and „Новини“). After: healthy, 0 restarts, no
errors; on 8108 `ai-flows` **165/165**, `ui-check/sales-currency.mjs` **42/42**, `foreign-currency` **47/47**.

**In this package** since 2026-12-07 (`main`).

---

## 2026-12-06 (2) — Приходи: „Клиент във валута“ — the receivable in the invoice's currency (an option; off = the file as before)

**The answers** to the four questions of 2026-12-06 §4: (a) the code — not certain, perhaps PV; AN is what is used
when the file carries no quantities; (b) the document date, with an option for the user to change it; (c) a small
mismatch is fine — the converted amount goes in beside the euro one and Счетоводство Плюс divides the two to get the
rate, so rounding does not matter; (d) not known — leave the cash statement as it is. Also: the foreign lane does
not use the gathered rates, only the AI sales lane will; the user must switch the currency part on explicitly, the
grid shows the currency only then, and otherwise everything stays as it is.

### 1. What it does

Under «Количествени сметки» the sales lane („Счетоводство Плюс - Приходи“) has a new check, „Клиент във валута“:

- **Off by default, and off again with every new file**; locked, and not in effect, while «Количествени сметки» is
  off. **Off = the grid and the file exactly as before.**
- **On:** a document whose currency (col T) is not EUR gets, in Row 2's receivable block, the code from the box
  („Код към Дт сметката“, **AV** by default) instead of AN, and in the quantity slot its amount in that currency —
  Σ col Y (the document's euro total) × „за 1 евро“ of the rate's day, to the cent, half away from zero, negative on
  a credit note like the euro. A EUR document keeps AN and an empty slot.

```
Row 2, the receivable (a made-up document: 1 000,00 € in GBP at 0,86343 GBP for 1 €):
off, or a EUR document   …|D4111|AN|$|1000||K…
on, a GBP invoice        …|D4111|AV|$|1000|863,43|K…
on, a GBP credit note    …|D4111|AV|$|-1000|-863,43|K…
```

- **The rate:** „Валутни курсове“ (the installation's, 2026-12-06 §2) of the document date (col E); a weekend or a
  holiday takes the last table before it (the cell's tooltip says which). BGN (any of its spellings) → the fixed
  1,95583. «Курс към дата…» (above the grid, only when there are documents in a currency) moves the day for the
  documents selected in the grid or for all of them (✎ in the cell, the document date in its tooltip), or puts them
  back on their own dates; a future day is refused. The day survives a re-check and the editor; a new file drops it.
- **The grid** (only with the option on and a document in a currency): Валута / Курс към / Курс за 1 € / Във
  валута after „Общо“ (a EUR document shows EUR and nothing else), a tile „Във валута · GBP“, and a line in the
  result: „Клиент във валута: 5 документа в GBP — към Дт сметката се записва и сумата във валута по курса към датата
  на документа (или към избраната с «Курс към дата…»).“
- **Problems in «Провери»** (only with the option on): no rate for the day — „Няма курс на GBP към 03.01.2000
  (изтеглените курсове започват от 01.01.2026) — изберете друга дата с «Курс към дата…».“; the reason names what is
  missing (nothing downloaded, before the first day, after the last day, a day not downloaded, the currency not in
  that day's table, a currency the tables never had); an unknown code in col T; two currencies in one document; no
  document date. The fix editor then shows [T] Валута, painted where it is wrong.
- **«Конвертирай»** refuses an empty or unknown code (the foreign lane's list — the ⓘ beside „Клиент във валута“,
  the client's side) and a change of «Количествени сметки» since the check while the option is on.
- **Switching** „Клиент във валута“, or «Количествени сметки» while it is on, re-locks «Провери» (the gate says so).
- **Unchanged:** the cash statement (Дт 501 / Кт 411 — answer (d)); the foreign lane, which never uses the
  rates; the main switch's default (on).

### 2. Decisions

1. **AV, not PV, by default.** In „Дефиниране на подсметка“ the first letter is the account's side: 411 is active,
   so its code starts with A — the same reason a EUR receivable is AN where a EUR payable is PN. AV (активна,
   количествена, партидна, преоценка към дата) is the active twin of the PV the foreign lane writes on 401. The box
   takes any code on the list, PV included. **To confirm with a test import.**
2. **An option of its own, not «Количествени сметки».** The answers took «Количествени сметки» to be off by
   default in the sales lane, but it is **on** by default there (as on the desktop — the article quantities on the
   revenue accounts). Starting it off would change every sales file, which the answers ruled out. So the currency
   part is a check under it, off by default and with every new file: the user switches it on explicitly.
3. **The rate's day** — the document date, changeable per document or for all (answer (b)); per file, not stored.
4. **Rounding** — Σ Y × rate to the cent (answer (c): Счетоводство Плюс divides the two amounts).
5. **The engine stays the desktop's:** the rates and the checks are in the web layer (`AiSalesCurrency`); the engine
   writes only what it is given (`AiAccountingDocument.Currency`, `AiAccountingOutput.Generate(batch, quantities,
   code)`). `/dev/generate` and every existing path pass no code — the desktop's file.

### 3. Where

| Part | Files |
|------|-------|
| Engine: the receivable's code and amount when given; the problem kind | `server/Domain/AiAccounting/{AiAccountingOutput.cs,AiAccountingDocument.cs,AiAccountingBatch.cs,AiAccountingIssue.cs}`, new `AiAccountingCurrency.cs` |
| The rates, the checks, the grid, «Курс към дата…» (`POST /api/ai-sales/rate-date`) | new `server/Web/AiSales/AiSalesCurrency.cs`, `AiSalesLane.cs`, `AiSalesModule.cs` |
| The code list shared with the foreign lane (`AiAccountCodes`), the request, the re-lock text | `server/Web/AiCommon/AiLaneSupport.cs`, `server/Web/AiPurchases/AiPurchasesLane.cs` |
| The option, the box, the ⓘ for the client's side, the button and the dialog | `client/src/modules/ai/lanes/{LanePage.tsx,AccountCodes.tsx,laneApi.ts,lanes.css}`, new `RateDateDialog.tsx` |
| The guide (four texts, a question) | `client/src/site/guides.ts` |
| Checks | `tools/ai-flows.mjs` (+33), new `tools/ui-check/sales-currency.mjs` (37) |

Found on the way: the code box's hover named „Вид Доставчик“ on every lane — now each lane's own switch (`CodeBox`
`option`).

### Verified

On side containers (`scheti-web:next` on 8118 Production and 8119 Development, the same database) before the swap:

- `ai-flows` **158/158** — 33 new: off = no columns, tile, line or [T]; the re-locks; col T typed wrong, unknown,
  mixed and back; a day before the rates and back; on a real file in pounds — 5 documents, each amount = Σ Y × the
  rate of its date computed exactly from `/api/rates/view`, a Saturday on Friday's table, **the file = the one
  without the option except the 5 receivables**, credit notes negative, «Курс към дата…» for one / all / a future
  day, the code empty / unknown / typed, the main switch off;
- byte identity — `compare-ai` **118/118**, `compare-aiprot-micro`, `compare-foreign`, `compare-purchases` (8),
  `compare-protocols`, `compare-sales` all identical;
- `rates-flows` **64/64**; UI — `sales-currency` **37/37** (`shots/sc-*.png`), `foreign-currency` **47/47**,
  `greek-numbers` **24/24**, `hub` **53/53**, `site` **40/40**, `rates` **23/23**, `ai` no browser errors;
- the client typecheck; the server built with `LangVersion=12` too (the live server's .NET 8).

The file in pounds is a real export (kept outside the repository, never copied into it).
It has one document of its own to repair first (AO / AP empty, an amount in col AI); the checks repair it as a user
would.

**Deploy:** the office installation (8108) at 19:56 — the tested image itself; the previous one kept for a rollback.
8108 was idle (for an hour only the health probe and „Новини“ from one open tab). After: healthy, 0 restarts, no
errors; on 8108 `ai-flows` **158/158**, `ui-check/sales-currency.mjs` **37/37**, `foreign-currency` **47/47**.

### Open

1. **AV** on the receivable — a test import of a file with a GBP document into Счетоводство Плюс: 411 accepted with
   AV, and the rate it derives equal to the grid's.
2. In the sales lane «Количествени сметки» starts **on**. Starting it off would drop the
   quantities from every sales file — not done; to decide. **Decided 2026-12-07:** off by default — see 2026-12-07.
3. The cash statement of such a document (Дт 501 / Кт 411) stays without a code or an amount in currency
   (answer (d)) — to look at once the receivable is confirmed.

**In this package** since 2026-12-07 (`main`). On the sub-path (`ai-acc-version`) it adds one **new URL**,
`POST /api/ai-sales/rate-date`; nothing for the database; no C# newer than 12.

---

## 2026-12-06 — „Валутни курсове“ (rates for the installation, an admin tab, a page with an Excel export); Чуждестранни разходи: a code only with a currency (OUTPUT CHANGE)

**Asked for**, in two parts. (1) Чуждестранни разходи: Счетоводство Плюс accepts a code other than PN only together
with a currency amount. So a document in another currency than EUR keeps the chosen code (PV, or the user's) and
gets its original amount in the quantity slot of the credit side — the program then works out the exchange; a EUR
document gets PN and an empty slot (otherwise the program changes the account's type). (2) Exchange rates gathered
and stored in the installation, as the Microinvest spin-off does: an admin panel with a starting date (01.01.2026 by
default), a button for a full download (after moving the date earlier), a daily update (05:00 by default) with a
flag for whether today's update has run, checked every 30 minutes — the flag is there to save resources; and an
export of the rates for the users. The rates are for the AI sales lane: its file has the amounts already in euro and
lacks the original ones, and it is to get options like the foreign lane's.

### 1. Чуждестранни разходи — a code goes with a currency only (OUTPUT CHANGE)

Under „Вид Доставчик“ **both** choices now do what „Доставчик неколичествен - валута“ has done since 2026-11-16 (2):
a document whose currency (col U) is not EUR gets the choice's code on the payable (Кт) **and** its amount in that
currency (Σ col Z) in the payable's quantity slot — Счетоводство Плюс works out the exchange; a document in EUR gets
**PN** and an empty slot, whatever code is typed (a code without an amount would change the account's kind).
„Доставчик - количество“ still puts the quantities (col T) on the expense debits; it no longer writes PV on EUR
documents (2026-12-03 wrote PV on every payable). „Вид Доставчик“ off: unchanged (PN, no quantities, no amounts).

```
Row 2, a foreign document, „Доставчик - количество“ (made-up amounts):
in USD  2026-12-03  …|D602|2||100|1|K4011|PV|$|100||
        2026-12-06  …|D602|2||100|1|K4011|PV|$|100|116,5|
in EUR  2026-12-03  …|D602|1||-50|-1|K4011|PV|$|-50||
        2026-12-06  …|D602|1||-50|-1|K4011|PN|$|-50||
```

| # | Change | Where |
|---|--------|-------|
| 1 | **The rule:** either choice turns on the emitter's currency amounts with the choice's code (`CurrencyOperations`, `CurrencyCreditMarker`); `CreditMarker` is no longer set, so a EUR payable is PN. The 2-/4-argument overloads (`/dev/generate`) pass no code — the desktop's file | `server/Domain/AiAccounting/Purchases/AiPurchaseOutput.cs`; comments in `server/Domain/Purchases/{PurchaseFileEmitter.cs,IPurchaseEmitDocument.cs}`, `AiPurchaseBatch.cs`, `AiPurchaseDocument.cs`, `AiPurchaseValidator.cs` |
| 2 | **Checks under both choices:** a currency document needs one currency and Σ Z (the foreign fixture: 0 problems with „Вид Доставчик“ off, 3 under either choice). Switching „Вид Доставчик“ on / off or between the choices re-locks «Провери»; «Конвертирай» refuses a changed „Вид Доставчик“ | `server/Web/AiPurchases/AiPurchasesLane.cs` (`CurrencyAmountsOn`, `CurrencyKey`, `BuildSummary`), `server/Web/AiCommon/AiLaneSupport.cs` |
| 3 | **Texts:** the summary („Доставчик - количество: 8 документа във валута (USD) — към Кт сметката се записват сумата във валута (кол. Z) и кодът на избора; курсът се изчислява в Счетоводство Плюс. Документите в евро — с код PN и без сума във валута.“), the choice's hint and the main hint; the ⓘ's head „PV — документ във валута, различна от евро · PN — документ в евро“; the foreign guide (four texts); README | `AiPurchasesLane.cs`, `client/src/modules/ai/lanes/{LanePage.tsx,AccountCodes.tsx}`, `client/src/site/guides.ts`, `README.md` |
| 4 | **Tests:** `ai-flows.mjs` (125: the rule on all 16 payables under both choices, typed codes, the re-lock); `compare-ai.mjs` (the foreign lane with quantities through `/dev/generate`, without through the real «Конвертирай», so it stays like for like with the desktop); `ui-check/foreign-currency.mjs` (47) | `tools/` |

### 2. „Валутни курсове“

The exchange rates — БНБ's, since 2026 the ECB's euro reference rates — kept once for the whole installation, an
admin tab to look after them, and a page with an Excel export for every account. The README has the summary.

- **The engine is the spin-off's** (`Microinvest SpinOff`, 1.2.x), ported (the tables: БНБ's own site since 2026-12-07 (6)): the date in the table's
  title decides; a weekend takes Friday's table, a holiday the last one before it, settled once a later table
  exists; the newest day is asked first; 4 pages at a time, 3 attempts each, given up after 4 failures in a row; a
  table dated after the asked day is refused; the spin-off's sanity ranges (DKK, CZK, HUF, JPY; a BGN table must
  have EUR = 1.95583); a BGN table (before 2026) gives „за 1 евро“ through 1.95583. Changed only where the platform
  needs it: .NET 8 / C# 12 (a compiled `Regex`, an `object` lock), PostgreSQL instead of SQLite — the same four
  tables (`rate_tables`, `rates`, `rate_days`, `rate_currencies`) in `core`, created with the account tables
  (`CREATE TABLE IF NOT EXISTS`, additive). The requests carry the date and a generic user agent only.
- **The daily update and its flag:** the settings `rates_from` (01.01.2026), `rates_auto` (on), `rates_time`
  (05:00, Bulgarian time — `Europe/Sofia` whatever the server's zone); `rates_daily_done` holds the day the daily
  update succeeded for — a date rather than true / false, so it is "not done" again at midnight by itself. The
  server checks every 30 minutes (the first time a minute after it starts): auto on, the hour passed, today not
  done → the update (every missing day from the starting date until today). When done, a check reads one cached
  setting and stops — no page, no query. A failed update (the site down) leaves the day not done, so the next check
  tries again; „Пълно изтегляне“ does not mark it. At 05:00 today's table is not out (the ECB publishes in the
  afternoon): the morning update brings the rates up to yesterday, today's come the next morning or with the button.
  Also kept: `rates_daily_at`, `rates_last` (when, which kind, what came of it).
- **One download at a time** in the process, outside the API's one-request gate (a full year is ~250 pages, under a
  minute here); the admin tab asks for the progress every 1.5 s. „Спри“ keeps what was taken; what is taken is saved
  every 12 tables, so a failure loses nothing taken before it.
- **Admin (Администрация → Валутни курсове):** the starting date, the daily update and its hour, «Запиши»;
  „Пълно изтегляне“ (only with nothing unsaved; a second one while one runs is refused), „Спри“, a progress bar;
  the state — the days there are, the last table, today's update („направено — 06.12.2026 18:40“ / „още не — при
  първата проверка след 05:00“), the last check, the last download, and a warning with the number of days missing
  from the starting date. `/api/admin/rates` (GET, PUT), `/pull`, `/stop`; each logged in Активност („валутни курсове
  — настройки / пълно изтегляне / спряно изтегляне“).
- **The page (`/rates`, „Курсове“ in the top bar and the account menu):** the spin-off's four views („Всички валути
  за дата“ with ‹ ›, „Избрана валута – всички дни / 3 месеца назад / 3 календарни месеца“; the choice remembered in
  the browser); За 1 евро, Евро за единица, Курс от (grey when the day takes an earlier table, with a note);
  „Експорт в Excel“ — the spin-off's workbook (sheet „Курсове“, real dates and numbers, title, period, source, frozen
  header, filter). `/api/rates/{info,view,export}` for every signed-in account; a visitor gets 401.

| Part | Where |
|------|-------|
| Model, calendar, the source and its page reader, the downloader | `server/Web/Rates/{RateModel.cs,RateUpdater.cs}` (new; the source: `BnbSource.cs` since 2026-12-07 (6)) |
| The store; its tables in `CoreDb.Initialize` | `server/Web/Rates/RateStore.cs` (new), `server/Web/Auth/CoreDb.cs` |
| The settings, the 30-minute check, „Пълно изтегляне“, the state | `server/Web/Rates/RatesService.cs` (new), `server/Program.cs` |
| The endpoints, the workbook | `server/Web/Rates/{RatesEndpoints.cs,RatesWorkbook.cs}` (new) |
| The admin tab, the page, the top bar, the routes, styles | `client/src/pages/admin/{RatesTab.tsx (new),AdminPage.tsx}`, `client/src/pages/Rates.tsx` (new), `client/src/site/SiteHeader.tsx`, `client/src/App.tsx`, `client/src/styles/{layout.css,service.css}` |
| Checks | `tools/rates-flows.mjs` (new, 64), `tools/ui-check/rates.mjs` (new, 23), `tools/ui-check/hub.mjs` (the top bar has two tools now) |

### 3. Found on the way: the settings cache (every installation)

`CoreSettings` cached every setting; a save cleared the cache, but a read that had begun just before the save could
put the old values back after it — stale until the next save, so an admin's change (trial days, registration…)
could seem undone. Harmless while every save came from a request (one at a time); the daily rate update saves from
the background. Found by `rates-flows` (after „Пълно изтегляне“ the tab still showed the previous download). Now a
read is kept only when no save came in meanwhile (a version counter); it also covers the reminders job, which reads
the settings in the background. `server/Web/Auth/CoreSettings.cs`. Also: a download's result and today's mark are
written before it counts as ended (else the tab could see it ended with the old result and stop asking).

### Verified

On side containers (`scheti-web:next` on 8118 Production and 8119 Development, the same database) before the swap:

- the first daily update a minute after the start: 340 days (01.01.–06.12.2026) in under a minute; restarted, the
  first check found today done — no page, no log line;
- **against the spin-off:** all **9,715** rates of 29 currencies over 335 days (01.01.–01.12.2026, the spin-off's
  own download) identical, the table each day takes them from included;
- `rates-flows` **64/64**; `ui-check/rates.mjs` **23/23** (`shots/rates-*.png`);
- `ai-flows` **125/125**; byte identity — `compare-ai` **118/118**, `compare-aiprot-micro`, `compare-foreign`,
  `compare-purchases` (8), `compare-protocols`, `compare-sales` all identical; UI — `foreign-currency` **47/47**,
  `ai` no browser errors, `site` **40/40**, `hub` **53/53**, `greek-numbers` **24/24**;
- the client typecheck; the server built with `LangVersion=12` too (the live server's .NET 8).

**Deploy:** the office installation (8108) at 18:51 — the tested image itself; the previous one kept for a rollback
(going back leaves the rate tables in place, unused). 8108 was idle (for an hour only „Новини“ polls from one open
tab). After: healthy, 0 restarts, no errors; its first check found today done; on 8108 `rates-flows` **64/64**,
`ai-flows` **125/125**, `ui-check/rates.mjs` **23/23**, `foreign-currency` **47/47**. The test copies were removed
afterwards — a test copy runs the daily update too.

### 4. Next: AI sales in the original currency (the proposal — built the same day as „Клиент във валута“, see 2026-12-06 (2))

- **The file:** col T „Валута“ is there; the amounts (U, V, X, Y and the diary columns) are in euro. Of the samples,
  only one real export has another currency — 5 GBP documents (one line each, 0 % VAT, Дт
  4111 / Кт 701), their amounts in euro only.
- **Proposal:** a check „Вид Клиент“ in the sales lane beside «Количествени сметки», off by default (the file as now:
  the receivable with AN and an empty slot). On: a document not in EUR gets a code on the receivable (Дт 411…) —
  **AV** by default (активна, количествена, партидна, към дата: the receivable's PV) — and its amount in that
  currency in the quantity slot: Σ total (Y) × „за 1 евро“ of the document date from „Валутни курсове“, to the cent;
  a EUR document keeps AN and an empty slot. No rate for the day (before the starting date, not downloaded yet) is a
  problem in «Провери», like a missing Σ Z in the foreign lane; the grid shows the currency, the rate and the amount.
- **To decide:** (a) the code — AV? (b) the day of the rate — the document's date (col E), or the tax event's?
  (c) back from euro an amount can miss the invoice by a cent (GBP) or by a few units (JPY, HUF) — editable per
  document? (d) a cash payment (the second statement, Дт 501 / Кт 411) of such a document — the same code and amount
  on its 411?

### Open

1. Under „Доставчик неколичествен - валута“ the default code stays **PN** (its 2026-12-03 name), so a USD document
   gets PN with its USD amount. If the same limit applies to PN, that choice wants another default code.
   **2026-12-07:** this is what is wanted — under PN a document in another currency carries its original amount on
   the credit side. Checked the same day on 8108 (as a visitor, nothing changed) on two foreign exports: all 10 USD
   payables `K4011|PN|$|<€>|<Σ Z>|`, all 8 EUR payables `K4011|PN|$|<€>||`. A test import with PN and a currency
   amount is still to be done.
2. The rates as Счетоводство Плюс expects them: БНБ's / the ECB's of the day (a weekend: Friday's).

**In this package** since 2026-12-07 (`main`). On the live server (`ai-acc-version`: .NET 8, the sub-path) it
needs **new URLs** under the sub-path — the page `/rates`, `/api/rates/{info,view,export}`, `/api/admin/rates`
(+ `/pull`, `/stop`) — and **outbound HTTPS** from that server to `www.bnb.bg` (since 2026-12-07 (6)); nothing for the database (the
tables appear by themselves). No C# newer than 12.

---

## 2026-12-04 — This package brought up to date (`main`): the three changes below

- **`source/`** — the changes of 2026-11-30 (ПОКУПКИ.TXT in „Сравнение на дневници“), 2026-12-03 („Вид
  Доставчик“ in Чуждестранни разходи) and 2026-12-03 (2) (Greek letters in a document № → Latin, the AI lanes):
  43 files, 5 of them new, each as it runs on the office installation. The e-mail notice of new registrations
  (2026-12-02, `SCHETI_OFFICE_EMAIL`) stays as it is — none of the three touches its files. Still .NET 9, as
  this branch was; the three add no URL and nothing newer than C# 12, so the same files suit the .NET 8 build
  with the sub-path (`ai-acc-version`) too.
- **`app/`** rebuilt from this `source/` (the Docker build's `/app`, as README §9): `Scheti.Web.dll` / `.pdb`,
  `wwwroot/index.html` and the page bundles change; every other file is byte-identical to the 2026-11-18 build.
  The build now has the e-mail notice of 2026-12-02 too (it was in `source/` only).
- **`docs/`** — `APP_README.md`, `DIARY_COMPARE.md` and this log, cleaned as before (no client names).
- **Verified** on that very build, run beside the office installation on its database (Production on 8118,
  a Development copy on 8119): `ai-flows` **118/118**, `diary-flows` **84/84**, `site-flows` **30/30**; byte
  identity with the desktop — `compare-ai` **118/118**, `compare-sales` (18), `compare-purchases` (8),
  `compare-protocols` (5), `compare-foreign`, `compare-aiprot-micro` (12) all identical; in the browser
  `ui-check/greek-numbers.mjs` **24/24**, `foreign-currency.mjs` **46/46**, `diary-compare.mjs` **54/54**,
  `site.mjs` **40/40**, `ai.mjs` no errors. (The tests live in the development repository, not here.)
- **For `ai-acc-version`** (the live server: .NET 8, the sub-path): a trial merge of this `main` into it, made
  locally and not pushed — one conflict, in this log (both sides add entries at the top: keep both, the four
  entries of `main` above „2026-11-27 — .NET 8“); the code merges by itself (`AiProtocolsPage.tsx`, changed on
  both sides, keeps `withBase` and gets the Greek marking). The merge builds with the .NET 8 SDK and passes the
  same checks on ASP.NET Core 8.0.34 with the same numbers, byte identity included, and `ai-flows` **118/118**
  through the sub-path (`SCHETI_BASE_PATH=/app/convertor`).

---

## 2026-12-03 (2) — Гръцки букви в № на документа → латински (the AI lanes; OUTPUT CHANGE for such files)

**Asked for:** documents with Greek letters in their number (invoices of Greek suppliers) — the program could not
write them. The letters are replaced by a fixed table (the keys of the Greek keyboard, below); the interface says so
once for the whole file, not per document, and marks the changed fields. Only the document numbers — their letters
are what tells such numbers apart; names stay as they are.

**Why:** the import file is Windows-1251, which has no Greek. The web (.NET 9, `Formats.Cp1251`) and the desktop
(.NET Framework, best-fit fallback — checked) both write every Greek letter as `?` (0x3F): „ΤΔΑ 100“ and „ΤΠΥ 100“
became „??? 100“ twice — two documents with one number.

```
Α→A  Β→B  Γ→G  Δ→D  Ε→E  Ζ→Z  Η→H  Θ→U  Ι→I  Κ→K  Λ→L  Μ→M
Ν→N  Ξ→J  Ο→O  Π→P  Ρ→R  Σ→S  ς→S  Τ→T  Υ→Y  Φ→F  Χ→X  Ψ→C  Ω→V      (lower case → the same upper case Latin)
```

| # | Change | Where |
|---|--------|-------|
| 1 | **The table** (`GreekLetters.ToLatin`): the table; a lower-case letter → the upper-case Latin one; **not in the table:** an accented letter → its letter (Ά→A, ΐ→I, ΰ→Y, ώ→V), the letter variants (ϐ ϑ ϒ ϕ ϖ ϰ ϱ ϲ ϵ) and the polytonic block (U+1F00–1FFF, by its decomposition) → their letter, a combining accent after a replaced letter dropped. Everything else (Latin, Cyrillic, digits, signs) as it is. | `server/Domain/AiAccounting/GreekLetters.cs` (new) |
| 2 | **Where:** the document № (col D) of Приходи, Разходи and Чуждестранни разходи — as each line is read, so BEFORE the grouping into documents, the duplicate check (вид + № + ЕИК) and the validation: „ΤΔΑ 100“ / „ΤΠΥ 100“ stay two documents (TDA 100 / TPY 100). Протоколи: the protocol № (col E; Π360 → P360 → `P0000000360`) and the invoice № (the STTV comment „ф. …“). The same for a number typed in an editor (`SetRawCell`, the review's `SetRaw`). Names (supplier, article …) are left as they are (the purchases samples have Greek in col R „Артикул“: written as before). | `AiPurchaseLine` / `AiPurchaseDocument` / `AiPurchaseParser`, `AiForeignPurchaseParser`, `AiAccountingLine` / `AiAccountingDocument` / `AiAccountingRowMapper`, `AiProtocolModel` / `AiProtocolParser` |
| 3 | **The one message:** one line in the check's result for the whole file — „Гръцки букви в № на документа: 2 документа — заменени с латински (напр. ΤΔΑ 100 → TDA 100), защото файлът за импорт (Windows-1251) не може да ги съдържа. В таблицата номерата са оцветени в синьо.“ (Протоколи: „… в № на фактура / протокол: N реда … В «Преглед / Поправи» …“). Counted at every check, so it follows the edits. | `AiLaneText.GreekNumbers`, the lanes' `BuildSummary` |
| 4 | **The colour:** the № cell in soft blue (`--info-soft`) with a blue bar on its left edge (as the amber bar of a tax-period cell) — the documents grid, the fix editor (documents and the lines' [D]), the names editor, the protocols page's grid and its review; the tooltip gives both forms („Гръцките букви са заменени с латински: ΤΔΑ 100 → TDA 100“); the editor's legend „гръцки букви → латински“. A red (missing) cell stays red. The server sends `cellTint[key] = 'greek'` and the original in `x.greek[key]`. | `AiGrid.MarkGreek`; `client/src/modules/ai/greek.ts`, `greek.css` (new), `DataGrid` (new prop `cellTitle`), `LanePage`, `FixEditor`, `OpsEditor`, `AiProtocolsPage`, `ReviewDialog`, `lanes.css` |
| 5 | **Typed in an editor:** the status bar says „Гръцките букви в № на документа са заменени с латински: ΣΤ 7 → ST 7.“; in the protocols review the row's details: „ℹ № на фактурата: гръцките букви са заменени с латински — X → Y.“ The same number typed again keeps the mark; a Latin number clears it. | the lanes' `Cells`, `AiProtocolsReview` |
| 6 | **Help:** FAQ „Номерът на документа е с гръцки букви. Какво става с него?“ (with the table); „Дава ли уеб версията същия файл като desktop програмата?“ said „Единствената разлика е кодът на вида документ“ — not true since 2026-11-16 either (the foreign lane's code and currency amount): now „Разлики има само там, където уеб версията прави повече: …“ with the three; a tip in each of the four guides; the README. | `client/src/site/faq.ts`, `guides.ts`, `README.md` |
| 7 | **Tests:** `ai-flows.mjs` +23 (**118** checks) on four fixtures = the repository's samples with Greek numbers: `tools/fixtures/greek-sales.xlsx` (two numbers in Greek, one in lower case), `greek-purchases.xlsx` (ΤΔΑ 100 / ΤΠΥ 100), `greek-foreign.xlsx` (ΤΔΑ Α 0012, Τιμολόγιο 55 → TIMOLOGIO 55), `greek-protocols.xlsx` (invoice ΤΔΑ Α 0012, protocol Π360); `ui-check/greek-numbers.mjs` (**24**: the one line, only those cells blue and with the bar, the tooltip, both editor grids, the legend, the dark theme — readable, typing in the editor, the protocols page and review). | `tools/` |

**Not included:** the Excel / TXT converters (Продажби, Покупки, Протоколи, Чуждестранни Документи — their files come
from the clients' own programs) — the same could go there if wanted; „Microinvest Разходи“ (writes .xls, not
Windows-1251, and stays as it is until the spin-off).

**Output:** a file without Greek letters in a № gives the same bytes as before (the gates below). A file with them
now differs from the desktop's: Latin where the desktop wrote `?`.

**Open:**

1. The accented letters and variants (not in the table) → their letter (ώ → V, ΐ → I …).
2. The Excel / TXT converters: add the same?
3. A test import of a file with a Greek №.

**Verified** on a side container (`scheti-web:next` on 8118, a Development copy on 8119, the same database) — the
image that was deployed: `ai-flows` **118/118**; `site-flows` **30/30**; byte identity — `compare-ai` **118/118**,
`compare-sales` (18), `compare-purchases` (8), `compare-protocols` (5), `compare-foreign`, `compare-aiprot-micro`
(12) all identical (the samples have no Greek in a №); `ui-check/greek-numbers.mjs` **24/24**,
`foreign-currency.mjs` **46/46**, `site.mjs` **40/40**, `ai.mjs` no browser errors; the table on its own (net8.0,
C# 12): all 69 letters and the edge cases. Found on the way: the soft blue alone was too pale (the legend's swatch
looked empty) → the bar; in the dark themes the text on a tinted cell is near-black (`--grid-tinted-text`, made for
the users' bright diary colours), unreadable on the dark blue → the theme's text on the Greek cells. **Seen, not
changed:** in the dark themes the red rows of problem documents (`--danger-soft`) have the same near-black text and
are hard to read (as before this change). `ui-check/aiprot-micro.mjs` still uses the protocols page's old `.ail-*`
elements (open, below).

**Deploy:** the office installation (8108) at 17:34 — the tested image itself; the previous one kept for a
rollback. 8108 was idle (for 90 minutes no request but an open tab's bell). After: healthy, 0 restarts, no errors
logged; on 8108 `ai-flows` **118/118**, `ui-check/greek-numbers.mjs` **24/24**, `foreign-currency.mjs` **46/46**.

**In this package** since 2026-12-04 (`main`).

---

## 2026-12-03 — Чуждестранни разходи: „Вид Доставчик“ — the accountants' names, a code for each choice, the ⓘ list of codes (OUTPUT CHANGE)

**Asked for** (the accountants): in AI Accounting → Чуждестранни разходи, «Количествени сметки» becomes
**„Вид Доставчик“**, «Количество» → **„Доставчик - количество (PV)“** (it reads the quantity column) and
«Валутни операции» → **„Доставчик неколичествен - валута (PN)“** (it reads the original currency); the code in the
file changes with the choice, the first choice gets a code box too, a small ⓘ lists every code, and hovering a code
shows what it means. The meanings: the „Дефиниране на подсметка“ table (below). Each choice keeps what it does and
gets the new name and code (by position).

| # | Change | Where |
|---|--------|-------|
| 1 | **Names:** „Вид Доставчик“ (main check) with „Доставчик - количество (PV)“ (default) / „Доставчик неколичествен - валута (PN)“; their hints say which column each reads (кол. T / the original currency, Σ кол. Z). The sales and ordinary purchases lanes keep „Количествени сметки“ | `client/src/modules/ai/lanes/LanePage.tsx` |
| 2 | **File (OUTPUT CHANGE):** „Доставчик - количество“ writes its code on the payable of **every** document — **PV** by default, where it was PN. „Доставчик неколичествен - валута“ unchanged (its code, PN by default, on the currency documents; EUR documents PN, empty slot); „Вид Доставчик“ off unchanged (PN, no quantities). Engine: `PurchaseEmitOptions.CreditMarker` (blank = PN), so every other caller — the licensed modules, the ordinary AI lane, `/dev/generate` — writes PN as before | `server/Domain/Purchases/{IPurchaseEmitDocument.cs,PurchaseFileEmitter.cs}` (`MarkerOrPn`), `server/Domain/AiAccounting/Purchases/AiPurchaseOutput.cs` (5-argument `Generate`; the 2-/4-argument overloads pass no code) |
| 3 | **The codes:** one box per choice, under the picked one; two characters, upper case, spaces and `\|` dropped (a paste cleaned before the 2-character limit); kept for the tab (a new file keeps them, leaving the page resets them to PV / PN); changing one does not re-lock Провери. At «Конвертирай» an empty code, or one not in the list (A or P + a letter A–Z, `*A`, `*B`), is refused naming the choice: „Кодът „XY“ при „Доставчик - количество“ не е от списъка „Дефиниране на подсметка“ (ⓘ до „Вид Доставчик“) — например PV.“ | `server/Web/AiPurchases/AiPurchasesLane.cs` (`QuantityCodeOn`, `IsKnownCode`, `RequireCode`, `CleanMarker` upper-cases), `server/Web/AiCommon/AiLaneSupport.cs` (`QuantityMarker`, `DefaultQuantityMarker` = PV, `QuantityMarker` on both requests), `client/src/modules/ai/lanes/laneApi.ts` |
| 4 | **The ⓘ** beside „Вид Доставчик“: hover opens it, a click keeps it open, Escape or a click elsewhere closes it; a page-level (portal) list of every code — 26 rows „AV · PV“ with Сметка / Вид / Метод / Период за преоценка, then `*A` / `*B` — with the code in effect marked (the picked choice's box; PN with „Вид Доставчик“ off). **The box's hover:** „PV — Пасивна, количествена, партидна, период за преоценка: към дата“; an empty or unknown code says so, and the box is tinted | `client/src/modules/ai/lanes/AccountCodes.tsx` (new), `LanePage.tsx`, `lanes.css` |
| 5 | **Texts:** the gate, the re-lock status („Изборът при „Вид Доставчик“ е променен. Натиснете «Провери» отново.“), the summary, the callout, the main hint („…, а Кт сметката е с код PN“); help — the foreign guide's step, two tips and a problem entry on the code; README | `server/Web/AiCommon/AiLaneSupport.cs`, `AiPurchasesLane.cs`, `client/src/site/guides.ts`, `README.md` |
| 6 | **Tests:** `ai-flows.mjs` (the PV default on all 16 payables, typed / `*B` / refused codes — empty, XY, P1, *C, PVX — the main switch off without a code check, the codes per choice, reset to PV / PN; 95 checks); `ui-check/foreign-currency.mjs` rewritten (46 checks: names, the ⓘ in every state, the box's hover, typing and pasting, the refusal, the files, narrow, dark, leaving and reload); `compare-ai.mjs` sends PN on the foreign lane's «Конвертирай» — the desktop's file, so the comparison stays like for like | `tools/` |

„Дефиниране на подсметка“ as the accountants gave it — first character: A активна, P пасивна, `*` активно-пасивна;
the second letter means the same after A and P:

```
2nd letter      сметка          вид        метод        период за преоценка
A               стойностна      крайна
B C D           количествена    крайна     без метод    няма / към дата / годишно
E F G           количествена    крайна     СПЦ          няма / към дата / годишно
H I J           количествена    крайна     валута       няма / към дата / годишно
K L M           количествена    крайна     FIFO         няма / към дата / годишно
N               стойностна      партидна
O P Q … X Y Z   количествена    партидна   (not given)  няма / към дата / годишно, in threes
*A / *B         активно-пасивна, стойностна, крайна / партидна
```

Row 2 of a document of the foreign sample:

```
before (= the desktop)          7|1|602|D602|2||24,91|1|K4011|PN|$|24,91||
„Доставчик - количество“        7|1|602|D602|2||24,91|1|K4011|PV|$|24,91||
„… неколичествен - валута“      7|1|602|D602|2||24,91||K4011|PN|$|24,91|29|     (unchanged)
```

**Open (to confirm with the accountants):**

1. The names are written with a spaced hyphen („Доставчик - количество (PV)“); the mail had „Доставчик
   -количество“ / „Доставчик- количество“.
2. The партидна codes O–Z come without a method, so O / R / U / X read alike (and P / S / V / Y, Q / T / W / Z).
   By the крайна pattern they would be без метод / СПЦ / валута / FIFO — left blank until confirmed.
3. A code outside the list is refused. If Счетоводство Плюс takes others, relax `IsKnownCode` (server) and
   `isKnownCode` (client) together.
4. Under „Доставчик неколичествен - валута“ EUR documents keep PN whatever code is typed (as since
   2026-11-16 (2)).
5. A test import with PV.

**Verified** on a side container (`scheti-web:next` on 8118, a Development copy on 8119, the same database)
before the swap: `ai-flows` **95/95**; `ui-check/foreign-currency.mjs` **46/46** (`shots/fx-*.png`; its one
expected 400 — the refusal it asks for — is the only one allowed); `ui-check/ai.mjs` no browser errors (the sales
and ordinary lanes share the launcher); byte identity — `compare-ai` **118/118** (with PN sent, see 6),
`compare-sales`, `compare-purchases` (8), `compare-protocols`, `compare-foreign` all identical. Found on the way:
a code pasted with a space or `|` lost its second letter to the 2-character limit — the box cleans a paste first.

**Deploy:** the office installation (8108) at 16:01 — the tested image itself; the previous one kept for a
rollback. 8108 was idle (no traffic over two minutes before the swap). After: healthy, 0 restarts, no errors logged;
on 8108 `ai-flows` **95/95**, `ui-check/foreign-currency.mjs` **46/46**, `ui-check/ai.mjs` no browser errors.

**In this package** since 2026-12-04 (`main`).

---

## 2026-11-30 — „Сравнение на дневници": ПОКУПКИ.TXT (NAP's file format) in the accounting field

**Asked for:** a new format for the diary comparison — NAP's purchase-diary file (`pokupki*.txt`), working together
with the other formats (the Счетоводство+ CSV): for a client taken over during the year the first months come from
another program in this format and the rest from Счетоводство+, and all of them are compared against NAP's report to
see the issues. Tried on the office installation after the deploy: works as intended.

- **The format** is NAP's own file of the purchase diary, `ПОКУПКИ.TXT` (POKUPKI.TXT) — what every accounting
  program writes for the VAT return: fixed width, 274 characters a line, Windows-1251, one document a line
  (the company's ИН, period ГГГГММ, branch, №, type code, number, date, the counterparty's ИН / name (50) /
  goods (30), кол. 9 – 15, the чл. 163а / 167а code = кол. 8а). The layout: `DIARY_COMPARE.md`.
- **New reader** `Domain/DiaryCompare/Parsing/NapPurchasesTxtParser.cs` (registered after the three others),
  an accounting-side format: recognised by content; the type code written as NAP's report writes it
  („01 - Фактура“), so the types read alike across the formats; the period from each row; a line cut short
  is warned about and skipped; lines without trailing spaces, LF ends, a Ctrl+Z end mark are fine;
  **ПРОДАЖБИ.TXT** (same first fields, more amounts) is recognised and refused as a sales diary. Its records
  join the Счетоводство+ ones — a side's files are one diary, so 01 – 04 from the TXT and 05 – 09 from the CSV
  compare together; a month in two files and a document booked by both programs are flagged as before.
- **The company check by ИН:** the file has no company name. `ImportResult.CompanyId` (new) — NAP's report
  now keeps its „Булстат:“, ПОКУПКИ.TXT its field 1 — and `ImportDiagnostics.CheckOverlaps` compares them
  („BG123456789“ = „123456789“): another company → „Файловете са на различни фирми: ЕИК … (…); ЕИК … (…)“.
  The file's tooltip and the import log name such a file's company „ИН по ЗДДС BG…“.
- **Names cut at 50:** `DiaryRecord.NameCut` (the name fills its field) + `DiffEngine.SameName` — a full name
  that begins with the cut one is the same name. Only ПОКУПКИ.TXT records are marked; the other formats
  compare names exactly as before.
- **Texts:** the „not a diary“ message, the legend's first line, the start screen's step 2, field 2's tooltip,
  the help („Файловете“: ПОКУПКИ.TXT and a client taken over mid-year; the FAQ on different companies), the
  public guide („Сравнение на дневници“: input, step 2, a tip), README.
- **Client C's set** (report 1311; ПОКУПКИ.TXT 03.2026 436 + 04.2026 530; CSV 05 – 09.2026 3043): one company,
  common period 03 – 09.2026; 603 match, 110 „Само период“, 51 differ, 15 probable, 275 only in NAP, 3220 only
  in the books — nearly all self-charge protocols of foreign suppliers: **with „Не се очакват в НАП“ on,
  3158 are set apart and 404 remain to review.** From the former program's months: 8 invoices of 3 suppliers
  booked under another ИН than declared, a number with a wrong digit, a credit note with another date.
- **Verified** on a side container (`scheti-web:next`, 8118, the same database) before the swap:
  `diary-flows` **84/84** (68 unchanged + 16 for this set, from client C's files when
  present; synthetic ПРОДАЖБИ.TXT / another company / cut lines built in memory), `ui-check/diary-compare`
  **54/54** (new: the set through the file chooser, `shots/dc-13-takeover.png`), `compare-sales`, `-purchases`
  (8), `-protocols`, `-foreign` **byte-identical**, `site-flows` 30/30, `ai-flows` 82/82; and a scratch harness
  over the engine's sources (edge cases, the cut-name rule, no other .txt taken for ПОКУПКИ.TXT). Not run:
  `auth-flows` / `service-flows` (they change the admin's settings and news on the shared database).
  `diary-flows` runs **without** `auth-preload.mjs` (it has its own accounts; with it the „visitor“ is signed
  in); `ai-flows` needs it.
- **Deploy:** the office installation (8108) at 12:05 — the tested image itself; the previous one kept for a
  rollback. 8108 was idle. After: healthy, 0 restarts, no errors logged; on 8108 `diary-flows` **84/84** and
  `site-flows` 30/30.
- **Open:** client C's ПОКУПКИ.TXT for 01 and 02.2026 (expected; they join as they are — the counts in
  `diary-flows` are pinned to the three files by name); whether the tool should suggest „Не се очакват в НАП“
  when the books hold many self-charge protocols; a ПОКУПКИ.TXT on the НАП side (what was filed, against the
  books) works only as a diary, not as a declaration — not asked for.
- **In this package** since 2026-12-04 (`main`).

---

## 2026-11-18 (3) — Live on 8108; `SCHETI_PROXY`; two handoff packages (Docker / without Docker)

**Goal:** run the current version on the office installation (8108), and prepare two
self-contained install packages for a production server — with Docker and without —
that can go online, most likely through Cloudflare.

- **Deploy:** 8108 at 12:39 (`docker compose up -d --build`) with the two entries below —
  2 people had been active in the 15 minutes before (counts only); their open work went
  with the restart. On 8108 afterwards: `site-flows` 30, `diary-flows` 68,
  `ai-flows` 82, browser `hub` (Проверки paid) and `site` — all pass; healthy, 0 restarts, 0
  errors logged, 0 leftover test accounts; the test copy and its image removed. The news /
  price checks were NOT run on 8108: on a database real people use, a signed-in colleague
  could glimpse a test news item (`service-flows.mjs` now says so in its header).
- **`SCHETI_PROXY`** (`Program.cs`, `AuthSessions.ClientIp`, `Guests.RateKey`): unset → the
  connection's address, forwarded headers ignored (before, `X-Forwarded-For` was believed
  from anyone — 8108 never gets one: all its traffic arrives from Docker's gateway
  172.22.0.x); `1` → ASP.NET forwarded headers (the last `X-Forwarded-For` value, https →
  `Secure` cookies); `cloudflare` → the same plus `CF-Connecting-IP`. Closes HANDOFF §8's
  first two gaps. New `tools/proxy-flows.mjs` (none / proxy / cloudflare). 8108 runs without
  it (no change there; it ships with the next deploy).
- **`Handoff/`** (next to `SchetiWeb`, outside the repository; each package is its own git
  repository):
  - **`convertor-aiaccounting-docker`** — `docker-compose.yml` (PostgreSQL **17**, the app built from
    `source/`, image `scheti-app` so it never clobbers the office's `scheti-web`; profiles
    `tunnel` = cloudflared, `caddy` = Caddy with Let's Encrypt; `COMPOSE_PROFILES` in `.env`),
    `.env.example`, `Caddyfile`, `scripts/backup.sh` / `restore.sh`, `source/`, `docs/`,
    README (install, Cloudflare Tunnel / Caddy / orange cloud, settings, e-mail, backups,
    the office data, updating, operations, troubleshooting, what was tested).
  - **`convertor-aiaccounting-nodocker`** — `app/` (the build taken out of the image: framework-dependent,
    runs on Linux and Windows), `scripts/install-ubuntu.sh` (Ubuntu 24.04: .NET 9 from
    `ppa:dotnet/backports`, PostgreSQL 17 from PGDG, fonts, time zone, user, database with a
    random password, `/etc/scheti/scheti.env`, systemd, nightly backup; re-run = update),
    `backup.sh` / `restore.sh`, `config/` (env, systemd unit, Caddyfile, nginx, IIS
    `web.config`), `source/`, `docs/`, README (+ Windows: IIS out-of-process or NSSM —
    untested).
- **Found while testing:** the office PostgreSQL is **17.9** (SETUP.md said 15 — fixed): a
  dump from it does not restore into 16 (`unsupported version (1.16) in file header`), so both
  packages use 17. The first `restore.sh` dropped the database BEFORE knowing the dump was
  readable, then said "restored" — now it checks with `pg_restore -l` first, changes nothing
  on an unreadable file and reports a failed restore. The installer died of SIGPIPE
  (`tr </dev/urandom | head` under pipefail) — passwords now from finite pipes.
- **Verified:** Docker package, fresh database: builds, first admin, commercial by default;
  `service-flows` 98/98 (here with its own database — news included), `auth-flows` 44,
  `site-flows` 30, `proxy-flows` none / proxy / cloudflare; Caddy profile (HTTPS, Secure
  cookie, a faked `X-Forwarded-For` dropped, HSTS / nosniff); e-mail via mailpit (test mail,
  reminder, forgot → reset); backup → restore round trip; a bad file refused; the office dump
  restored (6 accounts, 6 schemas) and working; `compare-sales` / `-purchases` byte-identical
  on the package's build. NoDocker on a clean Ubuntu 24.04 container: the installer, then
  `service-flows` 98/98, `auth-flows` 44, `site-flows` 30, `ai-flows` 82, `compare-sales`,
  `-purchases` 8/8, `-protocols`, `-foreign` **byte-identical** (Ubuntu's ICU changes nothing),
  backup / restore; the same `app/` on Windows (`dotnet Scheti.Web.dll`): `site-flows`,
  `ai-flows`, `compare-sales`, `-purchases` identical. Every test container, database, role and
  volume removed afterwards.
- **Open:** a real Cloudflare tunnel and a real mail provider (configured and documented,
  not connected here); systemd / IIS / NSSM wiring not exercised; the hosting decision.

---

## 2026-11-18 (2) — File limits get an off switch; the home page's strings; the diary comparison is paid

**Goal:** an off switch for the file limits; text fixes on the home page; the diary
comparison becomes part of the paid access.

- **„Моите файлове“ limits — on / off** (`files_limit_enabled`): Настройки → the card's
  switch „Ограничавай „Моите файлове““; off = no account has a limit, its own one
  included (`ConversionArchive.LimitsFor` → source `off`); the numbers are kept. Not saved
  yet → on only when a general number is set (8108: off). The user card's two number boxes
  („празно = общият, 0 = без лимит“) became a choice: **Общият (…) / Свой лимит / Без
  лимит**, with a line when the switch is off.
- **Strings (home page cards, `modules/index.ts`, `pages/Hub.tsx`):** the intro loses
  „Всеки раздел на браузъра работи отделно.“; „Счетоводство Плюс - Разходи“ → „OCR
  експорт на разходи → файл за импорт на разходи.“; „Счетоводство Плюс - Чуждестранни
  разходи“ → „Разходи от чужд доставчик.“; „Конвертор за импорт разходи“ → „… файл за
  импорт на разходи, с ДДС третиране.“; „Проверки“ loses its „Безплатно“ badge.
- **„Сравнение на дневници“ is part of the paid access** — like the converters:
  activation or the trial; otherwise browse only (the page opens, a comparison is refused
  with 403 „само за преглед“). Server: `ModuleGroups.IsPaid` (converters + tools),
  `IsFree` = AI Accounting only, `Access.CanUse`; the „ai“ role's refusal names the module.
  Client: `canUseModule` gives it the converters' rule (browse-only strip). Home page:
  „Проверки“ has the import section's yellow and fade, „Само преглед“ / „Пробен период“ /
  „С акаунт“ badges, one line („Част от абонамента, заедно с импорта от Excel и TXT …“).
  Texts: FAQ („Трябва ли ми акаунт?“, „Колко струва?“ and its price answer, the expiry
  answer), the sign-in page's list, „За нас“, the guide and the guides index, the terms
  draft §3, Моят акаунт → Абонамент, the expiry strip and e-mail, the admin's role hints.
  Docs: README, DIARY_COMPARE, PORTING_GUIDE, HANDOFF, CLAUDE.md.
- **Tests:** `service-flows.mjs` 98/98 without the e-mail copy (the switch on → the own limit
  works; off → it does not, nothing removed; „Без лимит“ on the account); `diary-flows.mjs`
  68 — an account without activation: the page opens, an upload is refused (403); the
  trial account runs everything; `ui-check/hub.mjs` (Проверки yellow for a visitor and a
  not-activated account, open without a badge when activated; the intro; the browse-only
  strip on /diary-compare), `service.mjs` (the switch, the card's choice), `diary-compare.mjs`
  49/49, `site.mjs`; `auth-flows` 44, `site-flows` 30, `conversions-flows` 15, `ai-flows` 82 —
  all pass on 8118; 0 leftover test accounts; 8108's settings as they were.
- **Deploy:** 8108 at 12:39 together with the entry below — see (3).

---

## 2026-11-18 — The service side: reminders, „Новини“, password recovery, profile, limits, keys.db import, handoff notes

**Goal:** prepare the web edition to run as a commercial service and to be handed to a
developer (hosting to be decided). Payment stays outside the app — invoices are issued
elsewhere and the admin sets the access dates. Scope: an expiry reminder for paying
accounts; an admin „Разни“ tab with the price text (shown in the FAQ); a news feed for
signed-in users (a bell in the top bar, unread items, an item leaves the bell once read);
password recovery; optional names and phone at sign-up; better user management; limits
on the accounts' stored files; a switch between internal mode (new accounts get full
access) and commercial mode; an admin-only import of the desktop key generator's
database. Decisions: password recovery = a one-time link from the admin now, by e-mail
once a mail server is configured; keys.db = a preview with a choice per key; a full file
limit removes the oldest files not marked „Запазен“; a checkpoint commit first (`bfdf4b4`).

| # | What | Where |
|---|------|-------|
| 1 | **Вътрешен / търговски режим** — the 12-month rule became an explicit switch + months (`new_account_access_enabled`); 8108 has 12 stored → stays internal; a **fresh database starts commercial** unless `SCHETI_NEW_ACCOUNT_MONTHS`. Older callers that send only the months keep the old meaning. The dashboard's first line names the mode | `Auth/CoreSettings.cs`, `AdminEndpoints` `/settings`, `SettingsTab.tsx`, `Dashboard.tsx` |
| 2 | **Expiry reminder** — N days before „Активен до“ (Разни, default 7; 0 = off): a quiet one-line strip (the hub's paid tint) with the date, the price, the support address; closes for the day. 30 days after the end „Абонаментът изтече“; a trial's last day. **E-mail once per end date** when SMTP is configured (every 30 min + „Изпрати дължимите напомняния сега“) | `Auth/Reminders.cs`, `Me.reminder`, `components/ReminderStrip.tsx`, `Program.cs` |
| 3 | **„Разни“** — the price text (≤ 200; FAQ „Колко струва?“, the reminder, Моят акаунт → Абонамент; `/api/site/info` `price`) and the reminder settings | `AdminEndpoints` `/misc`, `MiscTab.tsx`, `site/faq.ts` `priceAnswer` |
| 4 | **„Новини“** — `core.news` + `core.news_reads`; kinds (Нова функционалност, Промяна в конвертирането, Поддръжка, Важно), audience (всички / с активен абонамент / без), now or scheduled, edit, delete, „прочетена N от M“. Users: the bell (unread badge; drops down once per sign-in; an opened item is read), `/news` (history; what is new is read when shown). An item published before the account existed is history, never "new". Signed-in only | `Web/Newsfeed/NewsEndpoints.cs`, `NewsTab.tsx`, `components/NewsBell.tsx`, `pages/News.tsx`, `lib/news.ts` |
| 5 | **Password recovery** — `core.password_links` (hashed, one live link per account, one use). Admin: „Връзка за нова парола“ (72 h; „Покана“ for an account without a password, 7 days), copy or open a pre-filled e-mail, or „Изпрати по имейл“ with SMTP. User: „Забравена парола?“ → with SMTP a link by e-mail (2 h), without it the request waits on the dashboard („Изисква внимание“, a chip in Потребители); same answer whether the account exists; throttled (5 per address, 3 per login / 15 min). `/reset-password?token=` sets the password (a weak one does not use the link), ends the other sessions, signs in | `Auth/PasswordLinks.cs`, `AuthEndpoints` `/forgot`, `/reset`, `pages/ResetPassword.tsx`, `pages/Login.tsx` |
| 6 | **E-mail** — `Infrastructure/Mailer.cs`: `SCHETI_SMTP_*`, off until configured, sent off the request (the pipeline serves one request at a time), failures → Активност „Грешка“, Reply-To = the support address; the admin's test e-mail. STARTTLS / 587 only (System.Net.Mail) — HANDOFF says how to move to MailKit | |
| 7 | **Profile** — optional име, фамилия, телефон, фирма, ЕИК (9/10/13 digits; „BG…“ accepted) on the sign-up form, Моят акаунт → Профил, the user card, the grid, the Excel export | `Auth/Users.cs`, `AuthEndpoints` `/profile`, `Account.tsx` |
| 8 | **Users** — filter chips with counts, the new columns (име, телефон, фирма, ЕИК, изтича след, Моите файлове), the bulk bar on the selected rows (удължи +1/+3/+6 мес. / +1 г. — a running window continues from its end, an ended one starts today; до дата; блокирай / отблокирай — skips with reasons), Excel export; an account can be created without a password (then „Покана“) | `UsersTab.tsx`, `UserDialog.tsx`, `AdminEndpoints` `/users/bulk`, `/users/export` |
| 9 | **„Моите файлове“ limits** — general (Настройки) + per account (null = general, 0 = none); the oldest not-kept files go; kept never; a file that does not fit is not stored (the download unaffected) and the page says so until a file is stored again; usage in the admin grid (one UNION over the account schemas) | `Account/ConversionArchive.cs`, `ApiPipeline` → `LimitsFor`, `Conversions.tsx` |
| 10 | **Импорт от keys.db** — reads the generator's `IssuedKeys` (Excel serials → dates); preview per key (state, older key of the same label, already imported → whom); per key: new account (username from the label, e-mail optional, role Потребител, the key's window, no password → an invitation link), onto an existing account, skip; all-or-nothing validation; `core.desktop_keys` remembers what came in (deleting the account forgets it). The real keys.db (7 keys, 3 without a label) previews fine — **nothing was imported from it** | `Auth/DesktopKeys.cs`, `DesktopKeysDialog.tsx` |
| 11 | **Moят акаунт → Абонамент** — today's access, the window and days left, the price, a renewal mail link | `Account.tsx` |
| 12 | **Texts** — FAQ: „Забравих паролата си“ (the new flow), „Как ще разбера, че абонаментът ми изтича?“, „Къде виждам новостите?“, the price answer; the privacy draft lists the optional profile, the password links, the read marks | `site/faq.ts`, `site/LegalPages.tsx` |
| 13 | **Handoff** — `docs/HANDOFF.md`: stack, the two installations, every variable, hosting requirements (one instance, PostgreSQL, HTTPS proxy, body size), SMTP step by step (SPF/DKIM/DMARC, test), backups, the go-live checklist, **known gaps** (forwarded headers → the cookie is not `Secure` behind a TLS proxy; `ClientIp` trusts `X-Forwarded-For`; no CAPTCHA / 2FA / security headers), the meeting's decisions | |

**Database:** additive only (`ALTER TABLE users ADD COLUMN IF NOT EXISTS …` ×9,
`password_links`, `news`, `news_reads`, `desktop_keys`) — the running 8108 build
ignores them. The checks wrote the new settings keys with the values it had
(internal, 12 months, trial 3, registration on; reminder 7, limits 0).

**Verified** (test copies `scheti-web:next`: 8118 without e-mail, 8119 with
e-mail to a mailpit container): new `tools/service-flows.mjs` **102/102** (the
modes, sign-up profile and refusals, the profile, forgot → admin, the link —
weak password, other sessions, one use —, the invitation, news — audiences,
scheduled, read marks, later accounts, edit, delete —, the price, the reminder
— 5 days, last day, ended, 20 days, 30 / 0 days, trial —, bulk extend / until /
block, the Excel export, the file limit with kept files, keys.db — refusals,
older keys, no label, future, all-or-nothing, import, invitation sign-in,
re-import recognised, the real keys.db previewed —, the throttle, and with
e-mail: forgot by e-mail with Reply-To, „Изпрати по имейл“, the test e-mail, the
reminder e-mail with the price, once per end date); new
`tools/ui-check/service.mjs` **24/24** (screenshots `shots/service-*.png`, dark
theme, no browser errors). Regression on 8118: `auth-flows`, `site-flows`,
`conversions-flows`, `doctypes-flows`, `ai-flows` 82/82, `diary-flows`;
`compare-sales`, `-purchases` 8/8, `-protocols`, `-foreign` **byte-identical**;
browser `hub`, `site`, `site-admin`, `auth`, `conversions` — all pass; 0 leftover
test accounts, news or keys. A bug the checks caught before any deploy: the
limit status parsed its time with an invalid style combination and took „Моите
файлове“ down with a 500 — fixed, and the status line is now fail-soft.

**Deploy:** 8108 at 12:39 — see (3).

**Open:** the hosting meeting (HANDOFF §10); the §8 gaps before anything faces
the internet; the legal drafts; a mail provider; whether the office keys.db
customers become accounts on 8108 or only on production; suggested, not built:
e-mail confirmation at sign-up, self-service account deletion / data export
(GDPR), a subscription history with the invoice number, CAPTCHA, admin 2FA,
"sign in as this user" for support.

---

## 2026-11-17 (6) — „Сравнение на дневници": the booking month, „Различно ДДС третиране", „Не се очакват" optional, results that follow the period

**Goals:**
1. The booking month: a document may be booked up to some months after its date; a booking
   before the document's date is a real issue — an adjustable allowed delay, and a status
   for documents that differ only in the period, which can be filtered out of the main issues.
2. Documents with a different VAT treatment (e.g. „Фактура – касова отчетност“) are kept as
   matching, and listed in a separate section and sheet „Различно ДДС третиране“.
3. The „Не се очакват“ classification is optional and off by default.
4. The results follow the selected period (with a switch to turn that off), and the period
   is shown more prominently.

- **1 — the month** (`DiffEngine.DeclaredPeriod`, `ComparisonOptions.PeriodDelayMonths`, sidebar
  „Допустимо закъснение в месеци" 0–24, default 12 — чл. 72 ЗДДС): counted from the document's
  date; within → information, and when it is the only difference the new status **„Само период"**
  (`ResultCategory.PeriodOnly`, not an issue, lime, its own chip, named on the match tile); beyond →
  warning; **before the document's date → critical**; `Difference.Note` carries the reason into the
  notes, the detail and the advice; the month cell is red only when it matters. Real pair: 260 of
  the 316 former matches differ only in the month → 56 „Съвпадат" + 260 „Само период"; nothing is
  booked before its date.
- **2 — „Различно ДДС третиране"** — both kinds of a different VAT treatment of the same
  document:
  declared with VAT, booked without credit (кол. 9) or partial credit (кол. 12 / 13); and a
  cash-accounting type on one side only (11–13 against 01–03 — **was „Разлики", now information**).
  A flag, the status stays; a cross-cutting chip, a detail line with what to check (чл. 70 / 73 /
  151а ЗДДС), and the full report's third sheet. Client A 1, client B 4.
- **3 — „Не се очакват"**: `ComparisonOptions.SetApartNotInReport`, a checkbox in „Още настройки",
  **off by default** — the documents are then compared like the rest (client A „Само в счет."
  18 → 29); its tile and chip show only when it is on. Memory: re-classifications that hide
  documents from the issues / totals are opt-in.
- **4 — the period**: once compared, any change of the months recompares at once (350 ms debounce,
  the tab stays); „Обновявай резултатите веднага" above the strip turns it off (per browser). The
  selected period: a pill by the strip's title, the selected months' labels filled, a stronger
  frame; the strip's title no longer wraps; the match tile a little wider for its second line.
- **Legend** follows all of it (it now takes the result: the delay, whether „Не се очакват" is on):
  „Само период", three period rows, a „Различно ДДС третиране" section; the summary sheet lists the
  delay and the option. Help topics (Периодът, Резултати, Настройки, Отчети) say the same.
- **Tests:** `diary-flows.mjs` → **66/66** (defaults, delay 3 / 0, the option, client B both ways,
  and two altered copies of the books — a month moved before its document's date → critical; a
  type changed to „Фактура касова отчетност" → OK + „Различно ДДС третиране"); `ui-check/diary-
  compare.mjs` → **49/49** (the new chips and detail, the delay setting, the option, a month click
  recompares, the checkbox off → banner); `hub.mjs`, `site-flows` 30/30 — on the test copy (8118).
- **Deploy:** 8108 at 14:34 (a restart clears open comparisons). Live: `diary-flows` 66/66,
  `ui-check/diary-compare.mjs` 49/49, healthy, 0 restarts, no errors logged, 0 leftover autotest
  accounts; test copy and image removed.
- **Open:** acceptance tests on 8108. To confirm: whether „Различно ДДС третиране" covers
  both kinds or only the cash-accounting one. Zero-amount declarations: see (4).

---

## 2026-11-17 (5) — „Сравнение на дневници": a legend in every report, a folding left column

**Goal:** a legend sheet in every Excel report explaining the statuses and the likely causes
of each difference; a way to fold the page's left column.

- **„Легенда“** (`Export/LegendSheet.cs`, web only) — the last sheet of the full
  report, both correction lists and „Само показаните редове“: the seven statuses (what
  each means, what to do), how to read „Разлики / бележки“, „Как е свързан“ (with how
  certain each link is), the differences with their likely causes in the results
  sheet's colours, the colours, the data checks. Each workbook gets only its own parts
  (`LegendFor`); worded for NAP's report (no 8а / branch / „BG“ rows). Each first
  sheet has a linked pointer line. The texts were checked against the engine: which
  differences a declaration can have, their severities, the checks' severities.
- **The left column folds into a rail** — the header button left of the logo; the rail
  keeps the step markers (✓) and Сравни / Отчети as icon buttons (Ctrl+E's menu opens
  there); remembered in the browser; the sidebar stays mounted.
- **Help:** „Отчети в Excel“ names the legend; „Как се работи“ the fold button.
- **Tests:** new `tools/lib/xlsx-lite.mjs` (a dependency-free .xlsx reader for the
  checks); `diary-flows.mjs` +7 → **47/47**; `ui-check/diary-compare.mjs` +5 →
  **37/37**. The „Всички записи“ tab check now waits for its rows instead of a fixed
  1.5 s — it failed once on a freshly started container (the screenshot showed
  „Зареждане…“), a test timing issue, not the page.
- **Verified** on the test copy (8118): the above, `hub.mjs`, `site-flows` 30/30. **On
  8108 after the deploy (13:22):** `diary-flows` 47/47, `ui-check/diary-compare.mjs`
  37/37, container healthy with 0 restarts and no errors logged, 0 leftover autotest
  accounts; test copy and image removed.

---

## 2026-11-17 (4) — „Сравнение на дневници": the real NAP file is NAP's report (web only)

**Goal:** read the real NAP file. NAP also exports .xls / .xlsx, and the real formats are
NAP's report (`Real Nap Diary.xlsx`) and the accumulated Счетоводство+ diary
(`Real Scheti Diary.CSV`). Decisions: **web only** (the standalone app is left as it is);
for NAP-side problems the advice is to **clarify with the supplier**; self-charge protocols
belong in the diary (the protocol is the diary document) but can never be in NAP's report.

- **The inputs were swapped:** the pipe CSV (`ФИРМА|` / `Дневник Покупки|` /
  `Год.|Месец|…`) had been read as „the diary filed with НАП“; it is the accumulated
  Счетоводство+ export. The NAP file is „Справка за обявени продажби от регистрирани
  по ЗДДС лица към ЗЛ“ — what the suppliers declared as sales to the company — which
  the original VBA tool had read (`obj_Raw_Nap_Sales_Diary`).
- **Engine (web only, `server/Domain/DiaryCompare`):** new `NapDeclaredSalesParser`
  (header by text, company and ЕИК from the title block, period `202601`, type
  „01 - Фактура“); `NapPipeCsvParser` → `SchetiPipeCsvParser` (accounting side);
  `DiaryRecord.Declared`; the VBA's placement (with VAT → кол. 10/11, without → кол. 9);
  for a declaration: credit booked as кол. 9 or 12/13 with the same amounts, a booking
  up to 12 periods later, and no 8а / branch / „BG“ are information, not issues; new
  category **„Не се очакват в НАП“** (`NotInReport`) — self-charge protocols, customs,
  foreign suppliers, and unmatched documents dated outside the report's months (the
  VBA's `extract_Out_of_Bounds`) — not issues and out of the totals; supplier wording
  in the advice, the detail, the overview and the second list („Списък за изясняване с
  доставчиците“); the company check ignores the legal form. Every engine file's header
  says the copy rule ended; `tools/DiaryCompareVerify` is marked retired.
- **Page and help:** field 1 „Справка от НАП“ (tip: the report, .xlsx / .xls), field 2
  monthly Excel or the CSV; the „Не се очакват“ chip, tile (count + VAT), slate colour,
  the help's categories; „Ако е грешно при доставчика:“; the help topics, the guide, the
  home card and the „Проверки“ section describe the report.
- **The sample files:** client A (01–10.2026): 494 declarations vs 404 diary rows —
  316 match, 54 with differences (30 at tolerance 0,01), 4 probable, 120 only in НАП
  (9 of them zero-amount), 18 only in the books, 11 not expected (4 protocols from foreign
  suppliers, and 7 invoices from 11–12.2025). Client B (02.2026) with
  `Тестов дневник.XLS`: 116 match, 38 set apart (20 customs, 1 protocol, 17 Bulgarian
  invoices from 12.2025 / 01.2026), control sums of the XLS match.
- **Verified** on the test copy (8118): `diary-flows.mjs` rewritten — 40/40;
  `ui-check/diary-compare.mjs` on the real pair — 32/32, no page errors; `hub.mjs`,
  `site.mjs`, `site-flows` 30/30; 0 leftover autotest accounts.
- **Deploy:** 8108 at 13:22, together with (5).
- **Open:** zero-amount declarations stay „Само в НАП“; the standalone app still has
  the swapped inputs.

---

## 2026-11-17 (3) — „Обработка на файлове от AI Accounting", „Microinvest Разходи", the support address

**Goal:** (1) the left section of the home page is called „Обработка на файлове от AI
Accounting" — the files come FROM AI Accounting and are converted for other programs;
(2) „Счетоводство Плюс към Microinvest" becomes „Microinvest Разходи"; (3) the support
address is **support@bulmaroffice.com** (the one set on 11-16, `suport@bulmar.com`, was
wrong).

- **The section** is „Обработка на файлове от AI Accounting" on the home page,
  in the guides' group, the FAQ group, „За нас", the sign-in page, the legal
  drafts and the nomenclature dialog's note; the footer column is „От AI
  Accounting". The cards keep „Счетоводство Плюс - Приходи" … — they now read
  as the target.
- **The source is AI Accounting again** wherever a text named it „Счетоводство
  Плюс" since 11-16: „OCR експорт от …" (page subtitles, guides), „разпознатите
  в …" (home, FAQ, За нас), the platform that creates accounts and sign-in links
  (legal drafts, the expired-link message), the Microinvest file chooser's
  hint, the AI протоколи parser's "not a protocols export" message. Where
  Счетоводство Плюс is the target (import files, BMScety, the diary export) it
  stays.
- **Microinvest Разходи:** card / page / guide titles, the footer link, the
  server's dialog caption (`MicroinvestLauncher.Caption`).
- **The support address:** `SUPPORT_EMAIL` (client) and `SiteInfo.SupportEmail`
  (server) — every mail link, refusal and the Контакти page follow; the checks
  expect the new one. The 11-16 entry below keeps the old address as history.
- **Not changed:** the role label „Счетоводство Плюс потребител" and its
  summaries / refusal (accounts, not file processing — open);
  `/api/…`, routes and keys.
- **Live** since 11:20 (`docker compose up -d --build`). On 8108: `site-flows` 30/30,
  `ai-flows` 82/82; browser `hub`, `site`, `site-admin` (admin), `ai` — all
  pass, no browser errors; `/api/site/info` gives the new address; 0 leftover
  autotest accounts.

---

## 2026-11-17 (2) — „Сравнение на дневници" for signed-in users only

**Goal:** „Сравнение на дневници" for signed-in users only; „Номенклатура документи" is
revealed only on login.

- **Номенклатура документи** was already account-only: the top-bar button and
  the account-menu item render only with a session, `/api/account/doc-types`
  answers a visitor 401. Now covered by the checks (`hub.mjs`: no button for a
  visitor, one when signed in; `doctypes-flows.mjs`: the 401).
- **Server:** `ModuleGroups.OpenToVisitors` is AI Accounting only — a visitor's
  `/api/diary-compare/…` is a 401. For an account nothing changes: any account
  that is not blocked may use it, activated or not (`ModuleGroups.IsFree` →
  `Access.CanUse`); the admin dashboard keeps it with the free modules.
- **Client:** `/diary-compare` is wrapped in `RequireAccount` (→
  `/login?next=/diary-compare`); `lib/auth.ts` separates `isOpenToVisitors`
  (AI) from `isFreeModule` (AI + tools), so the visitor strip does not show
  there and a not-activated account is not „Само преглед". Home page: for a
  visitor „Проверки" takes the import section's quiet lock (soft tint, one
  line, badge „С акаунт"); signed in it says „Безплатно".
- **Texts:** FAQ („Трябва ли ми акаунт?", „Колко струва?"), the guides index
  and the comparison's guide (`needsAccount: true`, „Вход и към проверката"),
  the sign-in page's list, „За нас", the draft terms §2.
- **Tests:** `diary-flows.mjs` — the visitor is refused, a free not-activated
  account runs the scenario (the reports for `run-verify.ps1` too), a second
  account checks the isolation (42/42); `ui-check/diary-compare.mjs` runs
  signed in and checks the visitor's redirect and 401 (28/28; no more
  `-NoAuth`); `ui-check/hub.mjs` the visitor's locked „Проверки".
- **Verified** on the test copy and again on 8108 after the deploy (see the
  entry below). Live since 10:55.

---

## 2026-11-17 — „Номенклатура документи" (document types per account)

**Goal:** every Scheti file gets a code for the document type; the converters covered the
3 most important ones, but there are more. List the current checks, add more, let the user
add more; a setting „Номенклатура документи" at the top right, reachable from the Excel
converters' settings too. The list: Счетоводство Плюс's „Номенклатури. Вид документ"
(codes 1 … 260 in the reference).

| # | Change | Where |
|---|--------|-------|
| 1 | **One list per account**, shared by the four Excel / TXT converters: types (code 1–9999, name, „Отрицателни суми") and checks. Resolution: „е точно" (whole text, ignoring case / spaces / punctuation) → rule 2: the text is a code („3", „03") or a type's name (two switches, on by default) → „съдържа", top to bottom. Nothing matched = no code, as before | `Domain/Sales/DocTypeNomenclature.cs` (`DocTypes.Current`, `DocTypeMemo`) |
| 2 | **Defaults:** the reference list's 31 types (81 / 82: „прожажби" → „продажби"); minus for 3, 13, 23; the checks the converters had, in their order — `КИ`/`ДИ`/`Ф`/`ФК`/`ФА` whole value, then `кредит`, `cred`, `дебит`, `debit`, `фактура`, `inv`, `aggr`. 1, 2, 3 cannot be deleted or re-signed | same |
| 3 | **Wiring:** the sales, purchases and protocols rows (and „Чуждестранни Документи", which holds one of each) resolve through the list; the sales sign and the protocol sign use the type's `Negative` instead of `code == 3`; the diary previews' „Кредитни известия: N" counts every minus type. `DocumentTypeDefinitions` / `PurchaseDocumentTypeTranslator` are pass-throughs now | `SourceContainer.cs`, `PurchaseRow.cs`, `ProtocolRow.cs`, `OutputGenerator.cs`, `Class1.cs`, `Web/*/…Dialogs.cs`, `Web/Foreign/ForeignLedger.cs` |
| 4 | **Storage:** `DocTypeNomenclature` (one JSON row) in the account's schema, created on first use; no row = the defaults; saving a list equal to the defaults deletes the row. Kept in `TenantScope.DocTypes`; a save replaces the object, which is what re-resolves loaded rows. Not fail-soft: an unreadable list is an error, never silently the defaults | `Domain/DB/DocTypeStore.cs`, `Web/Infrastructure/Tenants.cs` |
| 5 | **API:** `GET/PUT /api/account/doc-types` (a refused list says why, nothing is stored; a save is a „settings" activity line), `POST /api/account/doc-types/test` („Проба" on the unsaved list) | `Web/Account/DocTypesEndpoints.cs` |
| 6 | **UI:** „Номенклатура" in the top bar (right, signed in; icon only below 1440 px) and in the account menu; a „Номенклатура документи" button in the footer of each converter's „Настройки", opening the dialog on top. The dialog: types left, checks right (three groups in the order they apply, ↑ ↓ for „съдържа", a new „съдържа" check goes first), „Проба", „Възстанови стандартните", Стандартна / Собствена, a question before closing with unsaved changes. A converter page reloads its grid when the list is saved | `components/DocTypesDialog.tsx`, `lib/docTypes.ts`, `site/SiteHeader.tsx`, the four settings dialogs and pages, `styles/{components,layout}.css` |
| 7 | **Escape closes only the top dialog** (it used to reach every open one — a confirmation over a dialog closed both) | `components/ui.tsx` `Modal` |
| 8 | **Help:** an FAQ entry; „Дава ли уеб версията същия файл…" now names the one difference; the four converter guides | `site/{faq,guides}.ts` |

**What changes in the files** (by design, with the defaults): a text that
resolved before resolves to the same code, except a text that is exactly the
name of one of the new types — „Фактура - касова отчетност" is 11 (was 1),
„Кредитно известие – касова отчетност" 13 (was 3, still a minus),
„Кредитно известие по чл. 126б…" 23. Texts that resolved to nothing may now
resolve: a bare code, a new type's name, and on the sales converter the
abbreviations КИ / ДИ / Ф that only purchases knew.

**The byte-identity gates:** with the defaults `compare-purchases` differed in
8 cases by one byte each — the OCR samples' column-number row has „2" in
„Тип документ" and now gets code 2 (the desktop left it empty). The gates now
put their throwaway account on the list that resolves as the desktop did
(`tools/lib/legacy-doctypes.mjs`: rule 2 off; sales without the „е точно"
checks) and compare the emitters like for like: `compare-sales`,
`compare-purchases` 8/8, `compare-protocols`, `compare-foreign` all identical;
`compare-ai` 118/118 (the AI lanes do not use the list).

**Verified** (test copy `scheti-web:next` on 8118, Development copy on 8119):
new `tools/doctypes-flows.mjs` 40/40 (defaults, 34 texts, the rules named,
9 refusals, an own list, a real sales file — Row 1 code 300 / 13 / 11, the
minus, loaded rows re-resolved after a save, the code switch, back to the
defaults); new `tools/ui-check/doc-types.mjs` 27/27 (top bar, dialog, „Проба",
adding, Escape on the question, the account menu, over the sales settings,
the grid updated without a reload, the defaults back, 860 px, dark).
Regression: `ai-flows` 82/82, `auth-flows` 43/43, `sales-flows` 27/27,
`conversions-flows` 14/14, `site-flows` 30/30; browser checks `sales-dialogs`
(every sales dialog opens and closes — the Escape change), `sales`,
`purchases`, `protocols`, `foreign`, `foreign-currency`, `ai`, `conversions`,
`themes`, `auth` (admin), `site` 40/40 — all pass, no browser errors; 0
leftover autotest accounts.

**Deploy:** live on 8108 since 10:55, in one restart with 2026-11-16 (3) and
2026-11-17 (2). 2 people were online, the last action 2 minutes earlier
(counts only, as a throwaway admin) — their unsaved working sets went with the
restart. On 8108 afterwards: `doctypes-flows` 41/41, `diary-flows` 42/42,
`ai-flows` 82/82, `site-flows` 30/30; browser `doc-types`, `hub`,
`diary-compare` 28/28, `foreign-currency`, `site` — all pass, no browser
errors; 0 leftover autotest accounts; the test containers and the
`scheti-web:next` image removed.

**Per account:** each account has its own list (its own schema) — a
colleague's changes do not reach the others; a new account starts on the
defaults.

**Open:** the reference list ends at 260 — further
types can be added in the dialog; whether КИ / ДИ / Ф on the sales converter
and the bare-code rule suit their files; the AI lanes still sign only code 3
(their code comes from col C).

---

## 2026-11-16 (3) — Чуждестранни разходи keeps nothing between visits

**Goal:** the page remembered «Валутни операции» after leaving it and coming back — a risk
of booking in the wrong mode; better still, the foreign lane should not keep the imported
data while the user moves around the app.

- **What:** the page empties the tab's working set when it opens (a reload too)
  and again when it is left — no file, no check, «Количество», PN, the default
  switches. The fix editor and the positions are views of the same page, so
  using them is not leaving. Signing in from the page also starts it empty
  (the other AI lanes still carry a visitor's file over a sign-in —
  `docs/AI_ACCOUNTING_API.md` says so).
- **Server:** `POST /api/ai-purchases/foreign/reset` (`AiPurchasesLane.Reset`):
  deletes the uploaded copy and anything written next to it
  (`Uploads.Discard` — also the OK_ / Issues_ halves), replaces the session,
  keeps `Seq` counting. Choosing another file on this lane deletes the copy it
  replaces. Not mapped for the ordinary lane; not an activity-log line.
- **Client:** `LanePage` calls reset instead of `/state` on mount and
  (silently) on unmount for `kind === 'foreign'`; the lane's info box and the
  guide say the page keeps nothing.
- **Verified** (test copy 8118 / Development 8119): `ai-flows.mjs` 82/82 (6 new:
  everything back to the defaults, seq, editor / convert / Провери refused, the
  ordinary lane keeps its file); `ui-check/foreign-currency.mjs` 19/19 (3 new:
  out through the top bar and back through the home page, a reload);
  `ui-check/ai.mjs` no browser errors; `compare-ai` 118/118; on the container's
  disk the replaced and the reset uploads are gone.
- **Deploy:** live on 8108 since 2026-11-17 10:55, together with the
  2026-11-17 entries.

---

## 2026-11-16 (2) — Чуждестранни разходи: «Количество» / «Валутни операции» (OUTPUT CHANGE, opt-in)

**Goal:** in AI Accounting — Чуждестранни разходи the
quantities check becomes the main check and, when on, opens two radio buttons:
**«Количество»** (works as now, always selected by default to avoid confusion)
and **«Валутни операции»**, which opens a field filled with **PN** (the field
where „AN" goes on the sales side; editable). If the currency is not EUR the
quantity is **the sum of column Z** and the software (Счетоводство Плюс)
calculates the exchange rate. The user must always switch to currency booking
explicitly. Sample: a foreign export with 2 USD invoices.

| # | Change | Where |
|---|--------|-------|
| 1 | **Launcher:** under «Количествени сметки» a radio pair — «Количество» (default) / «Валутни операции»; both locked while the main check is off; «Валутни операции» shows „Код към Кт сметката" (PN, ≤ 20 characters, `\|` dropped). The choice goes back to «Количество» with every new file; the code is kept for the tab. Switching (or turning the main check on/off while «Валутни операции» is picked) re-locks a finished Провери, like „Сч. дата". A „Във валута · USD" tile; the documents grid and the positions get „Валута" / „Във валута"; the summary says how many documents are not in EUR and whether their amounts will be written | `modules/ai/lanes/{LanePage.tsx,laneApi.ts,lanes.css}`, `Web/AiPurchases/AiPurchasesLane.cs`, `Web/AiCommon/AiLaneSupport.cs` |
| 2 | **File (opt-in):** with «Валутни операции» a document whose currency (col U) is not EUR writes Σ col Z in the payable's quantity slot, under the typed code instead of `PN`; the expense debits carry no quantities; EUR documents are written as with the main check off (`PN`, empty slots). Main check off = nothing in any slot, as before. «Количество» = byte-for-byte the old file | `Domain/Purchases/{PurchaseFileEmitter.cs,IPurchaseEmitDocument.cs}` (`CurrencyOperations`, `CurrencyCreditMarker`, `CurrencyAmount` — a default interface member, null for every other producer), `Domain/AiAccounting/Purchases/AiPurchaseOutput.cs` |
| 3 | **Model:** the foreign parser keeps U and the untouched Z on the line (`Currency`, `RawCurrencyTotal`); the document resolves its currency, `MixedCurrency` and Σ Z after the parse and after every edit; Z is the editor's pseudo column `AiPurchaseColumns.CurrencyTotal` (64 → letter Z) | `AiForeignPurchaseParser.cs`, `AiForeignPurchaseColumns.cs`, `AiPurchaseColumns.cs`, `AiPurchaseLine.cs`, `AiPurchaseDocument.cs`, `AiPurchaseBatch.cs` |
| 4 | **Checks under «Валутни операции» only** (a non-EUR document): one currency on all lines (U tinted otherwise), Z on every line (red cell), Σ Z ≠ 0, Σ Z with the EUR total's sign. The fix editor shows `[U] Валута` and `[Z] Общо във валута` after the EUR total | `AiPurchaseValidator.cs` |
| 5 | **Help:** the foreign guide's steps, a tip (never automatic) and a problem entry | `site/guides.ts` |
| 6 | **Tests:** `ai-flows.mjs` +33 checks (output in both modes, the code, the main switch, re-locks, a new file, the four checks, the editor, positions); new `tools/ui-check/foreign-currency.mjs`; new fixture `tools/fixtures/foreign-currency.xlsx` (the repo's foreign sample with a mixed-currency document, a missing Z, a Z of the wrong sign and a GBP document) | `tools/` |

The sample, before and after (Row 2):

```
«Количество»       1|1|602|D602|1||9,49|1|K4011|PN|$|9,49||      (= the previous file)
«Валутни операции» 1|1|602|D602|1||9,49||K4011|PN|$|9,49|11|     (11 USD → 9,49 EUR)
```

**Decisions taken here — to confirm after a test import:**

1. The currency amount goes into the **payable (Кт 4011) block's 5th field** —
   the slot that carries quantities on the debit blocks. The block layout
   (`account|sub|pnomer|amount|quantity`) has no other place, and the currency
   is the supplier account's.
2. The typed code replaces `PN` on the **currency documents only**; EUR
   documents in the same file keep `PN`. (The repo sample has EUR and USD
   documents on the same 4011.) The VBA names this field
   `Acc_Active_Passive_Param` („AN", „PN" — `VBA Purchases/OBJ_Scheti_Acumulator.txt`):
   the active / passive marker of the counterparty account (sales: `D411|AN|$`).
3. Under «Валутни операции» the expense debits get **no** quantities — the two
   choices are exclusive.
4. The currency amount is money: 2 decimals, the source sign (a credit note is
   negative in both Z and AI).

**Verified** (test copy `scheti-web:next` on 8118, Development copy on 8119):
`ai-flows.mjs` 76/76 (33 new); `ui-check/foreign-currency.mjs` 16/16 (light,
dark, 1000 px); byte identity unchanged — `compare-ai` 118/118,
`compare-purchases` 8/8, `compare-foreign` all scenarios; the sample file —
«Количество» equals the previous file, «Валутни операции» gives `…|9,49|11|` and
`…|43,13|50|`.

Also `ui-check/ai.mjs` (the AI lanes' walk-through, no browser errors) and
`ui-check/site.mjs` 40/40 — it failed once on „registration: terms consent box",
a read straight after the URL change; it now waits for the form.

**Deploy:** live on 8108 since 17:14. Before that the live usage was checked (counts
only): accounts had worked in the last two hours, and a restart drops unsaved working
sets, so the deploy was timed accordingly. On 8108 after the deploy: `ai-flows.mjs` 76/76,
`ui-check/foreign-currency.mjs` 16/16, `ui-check/ai.mjs` no browser errors,
`ui-check/site.mjs` 40/40, the sample file as above; 0 leftover autotest
accounts; the test container and the `scheti-web:next` image removed.

**Open:** a test import into Счетоводство Плюс to confirm decisions 1–3; the
desktop app (legacy) does not have the option.

---

## 2026-11-16 — Interface: „Счетоводство Плюс“, a tidier home page, no message forms

**Goal:** improve the interface: (1) the AI Accounting items
are called **„Счетоводство Плюс“** in the interface (code, API and docs keep „AI
Accounting“ — an interface change only); (2) the paid side reads **„Импорт и
осчетоводяване на документи от Excel и TXT към Счетоводство Плюс“**; (3) the
support account is **suport@bulmar.com** — remove the bug form and the message
form, leave a suggestion to write to support; (4) too many sign-in buttons —
the right part gets a non-intrusive yellowish background that fades away once
signed in and paid-activated; (5) aligned buttons, a tidier look, distinct
sections. No converter, output or database change.

| # | Change | Where |
|---|--------|-------|
| 1 | **Home page:** three sections — „Счетоводство Плюс“ (left), the paid import (right), „Проверки“ (below both; on a narrow screen the free ones come first). One card layout everywhere (the half-width pair is gone), equal card heights per section, both columns end on one line, each section's icon in its own colour. The paid section is a soft yellow while locked (visitor, or an account without paid access) with **one quiet line** instead of the sign-in panel and the per-card „Изисква вход“ badges; it fades out (0.9 s) the first time the tab shows it activated after showing it locked (`sessionStorage scheti.hub.paidLocked`). The account strip above the columns became that section's badge / line. The hero's Регистрация / Как работи buttons are gone — the top bar keeps the only Вход / Регистрация | `pages/Hub.tsx`, `styles/layout.css`, `styles/site.css`, `styles/theme.css` (`--paid-bg`, `--paid-border`, `--paid-text` in the four themes) |
| 2 | **Rename in the interface:** module titles, page headers, dialog titles, FAQ, guides, За нас, footer, sign-in page, legal drafts, `<title>` / meta, the role label „Счетоводство Плюс потребител“; server titles, captions and messages; the two engine messages that name a lane | `modules/index.ts`, `modules/ai/**`, `site/**`, `pages/Login.tsx`, `index.html`, `pages/admin/{types.ts,UserDialog.tsx}`, `server/Web/{AiSales,AiPurchases,AiProtocols,AiMicroinvest}/*`, `Web/Auth/Access.cs`, `Domain/AiAccounting/Purchases/AiForeignPurchaseParser.cs`, `Domain/AiAccounting/Protocols/AiProtocolParser.cs` (text only) |
| 3 | **No message forms:** Контакти shows the support address with what to attach and how to ask for access; `/report` leads to `/contact`; the top-bar bug icon and the footer link are gone; FAQ / guide / Не намерихте отговор? buttons are mailto: links; browse-only strip, blocked / registration-off / browse-only refusals name the address. Server: `POST /api/site/feedback` and the admin inbox `/api/admin/feedback*` removed, `/api/site/info` gives `supportEmail` instead of the form choices; admin „Съобщения“ tab and its dashboard item removed. `core.feedback` stays (it was empty on the live server) | `site/ContactPage.tsx` (`FeedbackForm.tsx` deleted), `App.tsx`, `site/{SiteHeader,SiteFooter,FaqPage,GuidesPage,faq}.tsx/ts`, `lib/site.ts` (`SUPPORT_EMAIL`), `pages/admin/{AdminPage,Dashboard,SettingsTab}.tsx` (`FeedbackTab.tsx` deleted), `server/Web/Site/SiteEndpoints.cs` (`SiteInfo.SupportEmail`), `Web/Auth/{AdminEndpoints,AuthEndpoints,CoreDb}.cs`, `Web/Infrastructure/ApiPipeline.cs` |
| 4 | **Checks:** `hub.mjs` rewritten (a visitor; the activated throwaway account — the fade, recorded with a MutationObserver; a second, not activated account; alignment; four widths; four themes), `site.mjs`, `site-admin.mjs`, `ai.mjs`, `aiprot-micro.mjs`, `site-flows.mjs` (also the Sofia date instead of UTC) | `tools/ui-check/`, `tools/site-flows.mjs` |

**Decisions**

* **"Paid-activated" = state `admin` or `active`.** A trial account stays yellow:
  its converters work, but it has not been activated — the line says so.
* **What keeps "AI Accounting":** code, routes, the API and its doc, these docs,
  and the admin texts that name the external platform (API key, „връзка от AI
  Accounting", activity kinds). The role label changed, because users see it in
  their account menu; the admin's role hint names both. The short module labels
  „AI Приходи“ … (Моите файлове, the admin's activity log) are unchanged.
* **Spelling:** the texts touched say „Счетоводство Плюс“; module pages elsewhere and the diary comparison (the original app's
  texts) keep „Счетоводство+“.
* **The support address is used exactly as given — `suport@bulmar.com`** (one
  "p"). It lives in two constants (client `SUPPORT_EMAIL`, server
  `SiteInfo.SupportEmail`).
* **The inbox went with the forms**, because nothing can arrive any more; the
  table stays so no database loses rows.

**Verified.** Server build 0 warnings / 0 errors; client typecheck clean.
On the test container `scheti-web-next` (8118): `hub.mjs` 42/42, `site.mjs`
40/40 (also the five pages' new names and the card → page), `site-admin.mjs`
6/6, `auth.mjs` 8/8, `ai.mjs` and `diary-compare.mjs` (26/26) pass;
`site-flows` 30/30, `auth-flows` 44/44, `ai-flows` 43/43, `diary-flows`
40/40; `compare-aiprot-micro` all cases identical; `compare-ai` 118/118 byte
for byte (a second copy in Development mode, bound to 127.0.0.1 only). Live
(`docker compose up -d --build` at 13:02 — no real session in the 4 hours
before, no visitor work in memory): `hub.mjs` 42/42, `site.mjs` 40/40,
`site-admin.mjs` 6/6, `site-flows` 30/30; no test account left behind.

Two older walk-throughs were already stale before this change (both pages were
reworked in earlier, uncommitted sessions): `auth.mjs` expected sign-out to
land on the sign-in page (it lands home) — fixed; `aiprot-micro.mjs` uses the
AI Протоколи page's old `.ail-*` elements (now `apm-*` / the ribbon) — not run,
needs a rewrite; the lane itself is covered by `ai-flows` and
`compare-aiprot-micro`.

**Open**

* Confirm the support address's spelling (`suport@` vs `support@`).
* The legal drafts now say „Счетоводство Плюс“ where they named the AI
  Accounting platform, and the privacy text describes e-mails to support
  instead of forms — check both at the legal review.
* `tools/ui-check/aiprot-micro.mjs` needs rewriting for the current AI
  Протоколи / Microinvest pages (see above).
* `tools/auth-flows.mjs` still takes "today" in UTC (its activity checks fail
  00:00–02:00 local); `site-flows.mjs` was fixed.
* Nothing was committed.

---

## 2026-11-15 — „Сравнение на дневници" (НАП ⇄ Счетоводство+): a new free tool

**Goal:** bring the standalone app „Сравнение на дневници"
into the web app as a new section, free for now — same logic, similar look. It
compares the purchase diary filed with НАП with the Счетоводство+ export. No change to any
converter, no output change, no database change. Full module doc:
[`DIARY_COMPARE.md`](DIARY_COMPARE.md).

> A first copy was built into the **legacy desktop app**; that copy is separate and not
> part of this repository.

| # | Change | Where |
|---|--------|-------|
| 1 | The standalone app's engine, copied unchanged (28 files + a usings/nullable header); ClosedXML 0.104.2 | `server/Domain/DiaryCompare/`, `Scheti.Web.csproj`, `tools/DiaryCompareVerify/sync-engine.ps1` |
| 2 | Web layer: the tab's working set (files, period, last comparison) in the workspace bag, 13 endpoints | `server/Web/DiaryCompare/` |
| 3 | Free like AI Accounting: `ModuleGroups.Tools` + `OpenToVisitors` (pipeline serves visitors; `CanUse` = AI rule); admin filter / dashboard group | `Web/Auth/Access.cs`, `Web/Infrastructure/ApiPipeline.cs`, `Web/Auth/AdminEndpoints.cs`, `Web/ModuleRegistry.cs` |
| 4 | The page — the original's window: navy header, sidebar ① ② ③ ④, coverage strip, KPI tiles, six tabs, chips, pills, side-by-side detail, help panel, „Още настройки", the four Excel reports | `client/src/modules/diary-compare/` |
| 5 | Route `/diary-compare`, free-module helpers (`isFreeModule`), home page: new section „Проверки" under AI Accounting (left = no account), module colour `--mod-diary` | `App.tsx`, `lib/auth.ts`, `modules/index.ts`, `pages/Hub.tsx`, `styles/layout.css`, `styles/theme.css` |
| 6 | Public pages kept true: FAQ (account / price), За нас, Ръководства (group „Проверки" + a guide) | `site/faq.ts`, `site/AboutPage.tsx`, `site/GuidesPage.tsx`, `site/guides.ts` |
| 7 | Checks: `tools/diary-flows.mjs`, `tools/ui-check/diary-compare.mjs`, `tools/DiaryCompareVerify/` (+ `-Mount` in `tools/ui-check/run.ps1`) | `tools/` |

**Decisions**

* **Copy, not port.** The web server is .NET 9 like the original, so its engine
  runs here unchanged — every rule and text stays the original's; the gate below
  proves it on Linux. The web layer reproduces the original MainForm's behaviour
  method by method.
* **Free = like AI Accounting**: visitors and every account; nothing stored —
  options in the browser (`localStorage`), reports not kept in „Моите файлове"
  (not conversions). Uploads / reports logged as import / output.
* **Looks like the original**, inside the app: its palette as module tokens with
  dark / contrast variants; „Вероятни" teal instead of purple (house rule).
* Deviations a browser forces are listed in [`DIARY_COMPARE.md`](DIARY_COMPARE.md)
  (Alt+1…6 for tabs, settings in the browser, downloads, help as a panel).

**Verified** (test container `scheti-web-next` on 8118, then live)

* `tools/DiaryCompareVerify/run-verify.ps1`: the ORIGINAL engine on Windows vs the
  web's copy on Linux — **19/19 dumps byte-identical** (23.5 MB), **28/28 reports**
  identical values (strict — row order and space characters too), 0 schema errors,
  identical formatting. ExcelDataReader 3.8.0 (web) vs 3.7.0 (original): no
  difference on any sample.
* `tools/diary-flows.mjs` **40/40** (visitor + throwaway account, the original's
  real files incl. the BIFF8 `.XLS`); its 8 downloaded reports are identical to the
  original's in values and formatting. Run again on 8108 after the swap: 40/40.
* `tools/ui-check/diary-compare.mjs` **26/26**, no page errors (fixed on the way:
  the export menu now opens upward when there is no room below; Ctrl+F focuses
  the search box at once; the file list's period column was too narrow).
* Regression: `ui-check/site.mjs`, `ui-check/hub.mjs` pass; `auth-flows` and
  `site-flows` pass — but see below.
* Live on 8108 since 2026-11-16 ~00:05 (no module traffic in the 2 hours
  before); smoke test: health, `/diary-compare` 200, diary-flows 40/40.

**Found, not changed:** `tools/auth-flows.mjs` and `tools/site-flows.mjs` take
„today" from `toISOString()` (UTC) while the server files activity under the
Sofia date — from 00:00 to 02:00 (03:00 in summer) local time their four
activity-log checks fail whatever the build. Confirmed by re-running them with
the Sofia date: all pass. One-line fix each if wanted.

**Open**

* Sales diaries are not compared (as in the original).
* Not yet used on real client files here — the card says „✓ Тествано — но
  проверявайте резултатите".
* A tab's files and comparison stay in server memory until the workspace goes —
  a cap may be needed before a public launch (as for the AI lanes).
* Legal drafts (§2 „Ползване без акаунт") name only AI Accounting — add the
  comparison at the review.
* Nothing was committed — on top of the uncommitted session 2–4 work.

---

## 2026-11-11 — AI Разходи: „без ДДС дневник" drops STTV too (OUTPUT CHANGE)

- **What:** in the AI Accounting „Разходи/ Покупки" lane a document with col AG
  „без ДДС дневник" = „Да" now writes Row 1 + Row 2 (+ cash) only — no POK and
  **no STTV** (before: STTV was still written, per the VBA). User request of
  10.11.2026.
- **How:** `IPurchaseEmitDocument.EmitSttv` (default interface member, `true`);
  `AiPurchaseDocument.EmitSttv => EmitRow3`; `PurchaseFileEmitter` gates STTV on
  it. The licensed Покупки and „Чуждестранни Документи" lanes keep STTV for
  out-of-diary documents (unchanged).
- **Verified:** `compare-ai.mjs` 118/118 byte-identical (no sample has AG = „Да",
  so the RefHarness — desktop code, still emitting STTV — is not contradicted);
  the user's file: 0 POK, 0 STTV rows. Container 8108 rebuilt.
- **Open:** a reference sample with AG = „Да" would make this diverge from the
  desktop harness by design — add it to the compare as an expected difference.

---

## 2026-11-09 — session 4 (a public site: AI Accounting without an account, help / contact / legal pages)

**Goal:** start preparing the app to be offered as a service.
The AI Accounting part must work **without signing in**, so the AI Accounting
platform can simply link to each converter; the home page (the hub) is the
first page for everybody and **signing in unlocks the right part** (the
converters); the site must look like a legitimate site — contacts, bug
reports, about us, guides, FAQ and the like. The users already on the
container must not be affected.

| # | Change | Where |
|---|--------|-------|
| 1 | AI Accounting lanes open to visitors without an account (own cookie, own workspaces, limits, no data schema, no archive) | `Web/Infrastructure/Guests.cs`, `ApiPipeline.cs`, `Workspaces.cs` |
| 2 | AI Accounting free for every account (access rules are about the converters only) | `Web/Auth/Access.cs` |
| 3 | AI Протоколи settings: accounts as before (own table), visitors in memory | `Web/AiProtocols/AiProtocolSettingsSource.cs` |
| 4 | Signing in carries a visitor's open AI tabs over to the account | `Workspaces.AdoptGuest`, `AuthEndpoints` |
| 5 | Home page for everybody; converters locked until sign-in; `/login`, `/register` with return to the page | `App.tsx`, `pages/Hub.tsx`, `pages/Login.tsx`, `site/SiteHeader.tsx` |
| 6 | Public pages: Ръководства (9 guides), Въпроси и отговори, За нас, Контакти, Докладвай проблем, Общи условия, Поверителност, 404; site header + footer | `client/src/site/*`, `styles/site.css` |
| 7 | Contact form and bug reports (optional file) → admin inbox „Съобщения“; contact details edited by the admin | `Web/Site/SiteEndpoints.cs`, `pages/admin/FeedbackTab.tsx`, `SettingsTab.tsx` |
| 8 | Dashboard: visitors today / per module, new messages under „Изисква внимание“ | `AdminEndpoints.Overview`, `Activity.cs`, `Dashboard.tsx` |

### 1. Visitors without an account

* **What a visitor may do:** the five AI Accounting pages (`/ai/sales`,
  `/ai/purchases`, `/ai/foreign-purchases`, `/ai/protocols`, `/ai/microinvest`)
  and every public page. The converters, „Моите файлове“, „Моят акаунт“ and the
  admin panel still need an account — the API answers 401, the browser goes to
  `/login?next=<page>`.
* **Identity:** `scheti_guest` cookie (random, HttpOnly, 30 days), set by
  `GET /api/auth/session` before any module call (so a page's first requests
  share one id) or by the pipeline. Only its SHA-256 is used.
* **Pipeline** (`ApiPipeline`): a request to an AI module without a session is
  served as a visitor — no `Tenants.Enter` (`Db.Open()` fails closed, so nothing
  of a visitor's reaches the database), workspace keyed `g:<visitor>:<module>:<tab>`
  (`Workspaces.GetGuest`), no „Моите конвертирания“ copy, activity logged with
  `user_id` NULL and username `гост <6 hex>`. Limits per address (in memory):
  900 requests / 10 min, 30 uploads / 10 min, 120 new tabs / hour; at most 300
  visitor workspaces (least recently used make room), dropped after 8 h idle
  (accounts: 36 h). `X-Forwarded-For` is believed only from a private / local
  peer (a future reverse proxy).
* **`X-Expect-Session: 1`** — sent by the browser while it shows an account
  (`lib/api.ts`). Without it an ended session would silently fall back to an
  empty visitor workspace on the AI pages; with it the server answers 401 and
  the page says the session ended.
* **Access rules:** if a visitor may use AI Accounting, every account may —
  `AccessInfo.Ai` is true for every account that is not blocked; the role
  rules (trial, activation window) are about the converters. The browse-only
  summaries now say „конверторите са само за преглед“. Admin overview: „с
  достъп / само преглед“ counts the converters.
* **AI Протоколи settings:** accounts keep them in their own
  `AiProtocolSettings` table exactly as before; a visitor's live in a small
  in-memory bag (`Guests.Get/Set`, per visitor, across tabs, 8 h idle) —
  `AiProtocolSettingsSource` picks one. (Without it the store would fail soft and
  hand a visitor bare defaults.)
* **Signing in mid-conversion:** `/login`, `/register` and the AI Accounting
  sign-in link call `Workspaces.AdoptGuest` — the visitor's open AI tabs move to
  the account (same tab ids), so the uploaded file and the test survive. Signing
  out leaves them with the account.

### 2. Home page and sign-in

* `App.tsx` renders one shell for everybody. `/` is the hub: AI Accounting on
  the left („Без акаунт“), the converters on the right — for a visitor locked
  („Изисква вход“, a panel „Влезте, за да отключите конверторите“), each card
  going to `/login?next=/sales` etc. Below, for visitors only: „Как работи“ (3
  steps) and three trust points; then the footer.
* `/login` and `/register` are routes inside the site (top bar and footer);
  after sign-in the browser returns to `next` (only an in-app path) or `/`.
  Registration requires „Приемам Общите условия и Политиката за поверителност“
  (stored as `users.terms_accepted_at`; the API does not require it, older
  callers keep working). „Забравена парола?“ → Контакти (no e-mail sending).
  Signing out lands on `/`.
* The AI Accounting sign-in link now lands on `/login?link=invalid|blocked`
  when it is used up / the account is blocked (was `/?link=…`; the hub forwards
  old ones).
* A visitor on an AI page sees a closable note: download the file right away —
  it is not kept in „Моите файлове“; uploads are deleted automatically.
* The theme menu works for visitors too (kept in the browser only).
* Page titles per route; `index.html` has a description; `robots.txt` keeps
  crawlers out of `/api`, `/admin`, `/account`, `/conversions`.

### 3. Public pages (`client/src/site`)

| Page | Route | Content |
|---|---|---|
| Ръководства | `/guides`, `/guides/<slug>` | „Първи стъпки“ + one guide per converter (input, output, steps, tips, common problems) — `site/guides.ts`, drafted from the pages' code and the desktop docs, then checked |
| Въпроси и отговори | `/faq` | 5 groups, search — `site/faq.ts` |
| За нас | `/about` | what the product does, how it is made, principles; the company line once the admin enters it |
| Контакти | `/contact` | the admin's contact details (only filled-in ones show) + contact form |
| Докладвай проблем | `/report` | bug form: kind, converter (preselected from the page it was opened from — the bug icon in the top bar passes `?from=`), description, optional file (≤ 10 MB: xlsx/xls/xlsm/csv/txt/xml/pdf/png/jpg/zip) |
| Общи условия, Поверителност и бисквитки | `/terms`, `/privacy` | **drafts** (a visible „Проект“ note — `DRAFT` in `site/LegalPages.tsx`), written from what the app really does: cookies `scheti_session` / `scheti_guest`, the activity log, retention of uploads / workspaces / archive |
| 404 | any unknown path | was the hub before |

The header carries Начало · Ръководства · Въпроси · За нас · Контакти (+ Моите
файлове / Администрация for accounts), the bug icon, the theme, Вход /
Регистрация or the account menu; below 1180 px the links fold into a menu
button. The footer (dark, every public page and the account page — not the
grid pages) has the AI converters, help, information and contact columns.

### 4. Messages and contact details (admin)

* `POST /api/site/feedback` (public, multipart): kind `contact` | `bug`, category,
  converter, subject, message (10–8000), name, e-mail / phone (a visitor must
  leave one; plain addresses only — no `?`, `&`, `=`, which would reach the
  admin's `mailto:` link), page, consent (required), optional file; a hidden
  field catches bots (answered, not stored). 6 per hour per address for visitors, 20 per hour
  per account. Stored in **`core.feedback`** (with the file as `bytea`), logged
  as activity kind `feedback`.
* Администрация → **„Съобщения“** (counter of new ones on the tab): list with
  status / kind filters, the message, sender, page, browser, IP, the file to
  download, a note, status Ново → В работа (on opening) → Приключено,
  „Отговори по имейл“ (mailto), delete.
* Администрация → Настройки и API → **„Сайт и контакти“**: фирма, ЕИК, имейл,
  телефон, адрес, работно време (`core.settings` keys `site_*`); `GET
  /api/site/info` serves them with the form's choices. Empty = not shown.
* Dashboard: „Посетители днес“ (distinct visitors in the AI lanes), a „Гости“
  column per module, open visitor tabs under „Онлайн сега“, new messages under
  „Изисква внимание“.

### 5. Database — additive only

`core.feedback` (new table), `users.terms_accepted_at` (new nullable column),
`core.settings` keys `site_*` — all `CREATE … IF NOT EXISTS` / `ADD COLUMN IF NOT
EXISTS` in `CoreDb.Initialize`. No user schema is touched; existing accounts,
sessions, AI Протоколи settings and archives are unchanged.

### Verified

On a **second container** of the new image (`scheti-web-next`, port 8118, the
same database) before the live one on 8108 was replaced:

* `auth-flows` 45/45 (new: an AI module without a session is served as a
  visitor; 401 with `X-Expect-Session`), new **`tools/site-flows.mjs` 45/45**
  (visitor flow, two visitors isolated, AI Протоколи settings per visitor,
  carry-over at sign-in, inbox with file / status / delete, contact details,
  validation, honeypot), `ai-flows` 43/43, `conversions-flows` 15/15,
  `sales-flows` 28/28.
* Byte identity unchanged: `compare-sales`, `compare-purchases` (8/8),
  `compare-protocols`, `compare-foreign`, `compare-aiprot-micro` — all identical.
  (No engine file was changed; `compare-ai` needs dev mode and was not run.)
* Browser: new **`tools/ui-check/site.mjs`** (`-NoAuth`) 31/31 — locked cards →
  sign-in with return, the converters' URLs → sign-in, an AI page as a visitor,
  every public page without horizontal overflow, report preselects the
  converter, FAQ search, phone menu, dark theme for a visitor, sign-in through
  the form back to `/sales`, sign-out home; **`site-admin.mjs`** (`-Role admin`)
  10/10 — dashboard tile and notice, tab counter, inbox, settings card. Screens
  `shots/site-*.png`.
* The checks now sign the administrator's session out when they finish
  (`test-account.mjs`, `auth-flows`, `site-flows`) — every earlier run had left
  one more admin session behind. The ones this session's first runs left (17,
  2026-11-09 14:19–14:23) and older ones are still listed under Администрация →
  Сесии; they expire by themselves (14 days) or can be ended there.
* Live on 8108 since 2026-11-09 ~14:32, swapped while no real account had been
  active for 40+ minutes; smoke test as a visitor afterwards (health, session,
  AI page 200, converter 401, the public pages 200).

**Open / for the meeting with the contractor**

* **Legal texts are drafts** — have them reviewed; then set `DRAFT = false` in
  `site/LegalPages.tsx` and update `UPDATED`.
* **Contact details are empty** until the admin fills in „Сайт и контакти“
  (footer, Контакти, За нас and the legal pages pick them up).
* No e-mail sending: no notification of new messages (dashboard + tab counter
  only), no „забравена парола“ by e-mail, no e-mail verification.
* No pricing page — prices are not decided; the FAQ says „свържете се с нас“.
* Before going public: HTTPS behind a reverse proxy (`SCHETI_PUBLIC_URL`; the
  cookies get `Secure` on HTTPS); the rate limits are per process and in
  memory — a proxy-level limit is advisable; a visitor's upload may be up to
  60 MB (the global limit).
* A visitor's uploads stay on disk up to 36 h (`Uploads.Keep`, as for accounts) —
  the privacy text says so.
* Found while writing the guides (not changed): the AI Протоколи hub card says
  „✓ Тествано“ while the page itself says „В процес на тестване“; the AI
  разходи download names still end in `_pokupki.txt` / `_chuzhdi_pokupki.txt`;
  the sales import button reads „Микоинвест-Инвойс ПРО“ (missing „р“); on AI
  Протоколи the hint „(изключено = № от файла, кол. E)“ sits next to „по дата на
  протокола“ but describes „Последователна номерация“; the guide for AI Приходи
  describes the „к.9 / к.10 без к.22–24“ button, which the desktop log says was
  verified only on old-layout files.
* The development access rule (every new account: 12 months full access) is
  still on.
* Nothing was committed — on top of the uncommitted session 2 and 3 work.

**Next session (2026-11-10):** refining the visuals of the site, plus whatever
the contractor meeting adds.

---

## 2026-11-02 — session 3 (UI pass: Приходи / Разходи, toolbar, Ctrl+Q, „ДДС %", themes)

A user-friendliness pass driven by review screenshots, all on the docker
container (port 8108, rebuilt after every change). No conversion output changed
— the one engine touch (`SourceContainer.VatRate`) is display-only, and
`compare-sales` / `compare-purchases` / `compare-foreign` stayed byte-identical.

| # | Change | Where |
|---|--------|-------|
| 1 | „Продажби" → „Приходи", „Покупки" → „Разходи" in the UI and the downloaded file names | client + `server/Web`, a few `Domain` labels |
| 2 | Приходи toolbar regrouped (Клиент · Импорт · Редакция · Данни · Изход · Масови промени) | `modules/sales/SalesPage.tsx`, `sales.css` |
| 3 | Ctrl+Q opens / closes each page's extra panel (next to Ctrl+F1) | the 4 converter pages + AI Протоколи |
| 4 | Приходи: calculated column „ДДС %" with per-rate colours and a mixed-rate banner | `SourceContainer`, `GridColumnCatalog`, grid `calc` flag |
| 5 | Разходи client settings: „Клиент" + „Начини на плащане" merged, near-full-screen window, „Запази" on the left | `modules/purchases/ClientSettingsDialog.tsx` |
| 6 | Themes: Светла (default) / Тъмна / Контрастна светла / Контрастна тъмна, per account; a border on every modal | `styles/theme.css`, `lib/theme.ts`, `users.theme`, `PUT /api/auth/theme` |

**Reviewed and settled with no change:**

* Whether the first hub card should be Разходи — no: the first card (`sales`) books
  outgoing invoices into дневник продажби; the current naming is right.
* A dynamic import where payment is not mandatory — it already is:
  in both Приходи and Разходи the payment field is `OptionalSetLater` („!"),
  rows import with it empty, a notice says so, and the toolbar setter fills it.

**New checks** (all in `tools/ui-check`, run with `run.ps1 <script>`):
`ctrlq.mjs`, `vatrate.mjs` (+ `fixtures/vatrates.xlsx`), `themes.mjs`. Updated
for the new wording: `sales.mjs`, `purchases.mjs`, `foreign.mjs`, `ai.mjs`,
`../ai-flows.mjs`, `../api-check-purchases.mjs`, `../compare-foreign.mjs` (file
name now expected as `Разходи_…`).

**Open / not done**

* The admin, account, Протоколи, Чуждестранни and AI pages were not looked at in
  the dark / contrast themes — they use the same tokens, but a few spots may
  still need a token (e.g. status dots and chart series colours are still fixed).
* „ДДС %": possibly every row that matches a standard rate within one
  cent (20,04%, 20,11%…) to SHOW 20,00% / 9,00% too — today only ±0,01 snaps.
  One-line change in `SourceContainer.VatRate`.
* The browser „Back" button still leaves the page with a dialog open (unsaved
  dialog edits are lost). Offered: make Back close the open dialog app-wide.
* Mixed-rate documents (red „ДДС %") are flagged but the output still cannot
  express them.
* `compare-ai`'s raw-sample gate needs `/dev/generate`, which exists only under
  `dev-run.ps1` — run it against a dev-run server, not the container.
* `client-tool.ps1 typecheck` fails on this machine (npx resolves the wrong
  `tsc` package); the docker build compiles the client and was clean.
* Nothing was committed — the working tree holds this session's changes on top
  of the earlier uncommitted session-2 edits.

**Next session:** the AI Accounting lanes (Приходи / Разходи / Чуждестранни
разходи / Протоколи / Microinvest) — waiting for new test files.

### 1. Wording: Продажби → Приходи, Покупки → Разходи

**Goal:** make the actions easier to tell apart: every
„Продажби" becomes „Приходи" and every „Покупки" becomes „Разходи".

**What was renamed:** module/lane names (hub cards, page headers, AI lane titles
— „AI Accounting - Приходи / Разходи / Чуждестранни разходи", the short names,
access labels in `Access.Label`, the desktop-import module groups), dialog
titles („Нов клиент (Разходи)", „ДДС № Речник (Разходи)"…), the foreign
module's settings tabs („Разходи · Плащания"…), grid headers („→ Разходи",
„Сч. дата (разход)", „Коментар (разходи)"), notices and status lines, and the
**downloaded file names**: `Разходи_<клиент>.txt` (purchases + foreign module),
`ДДС речник (разходи) - ….xlsx`. File **contents** are unchanged.

**Deliberately NOT renamed:**

* „Дневник продажби" / „Дневник покупки" and their short forms („дн. продажби",
  the протоколи L/S cells, ledger previews) — these are the statutory ДДС ledger
  names (ЗДДС, Приложение № 10 / 11). The AI протоколи ledger buttons now read
  „Дн. продажби" / „Дн. покупки" instead of bare „Продажби" / „Покупки".
* Strings matched against INPUT files (`AiProtocolParser` headers, the
  „Не влиза в дневник покупки" treatment label that `MicroEnums` parses).
* `CheckpointStore.ModuleSales` / `ModulePurchases` — they are stored keys in
  saved checkpoints; only the label shown („Модул: Приходи") changed.
* Code comments and the seeded demo client name.

**Verified (container on 8108):** `compare-foreign` all scenarios byte-identical
(the check now expects the desktop's `Покупки_` prefix as `Разходи_`);
`compare-purchases` 8/8 byte-identical; `ai-flows` 43/43. `compare-ai`: the 62
flow cases are identical; its raw-sample gate needs `/dev/generate`, which only
exists under `dev-run.ps1` (404 in the container) — pre-existing, not caused by
this change. The UI checks (`tools/ui-check`) were updated for the new captions
but not run.

### 2. Приходи toolbar regrouped

The agreed layout, left to right
Клиент · Импорт (Импорт, Refresh, Колони, Редове без ЕИК) · Редакция (search,
scope, padlocks … undo + delete on its right end) · Данни (ДДС № Речник,
запазени състояния) · Изход (Без дневник, Строга, преглед, Генерирай файл) ·
Масови промени. Below 2150 px the Редакция group takes its own full-width second
row (`modules/sales/sales.css`). Layout only — no handler changed. `ui-check/sales.mjs`
passes (it still looked for the old „импорт продажби" title — fixed).

### 3. Ctrl+Q

Folds / unfolds each page's extra panel, next to the
existing Ctrl+F1: Масови промени (Приходи, Разходи), масови настройки
(Протоколи), бързи настройки (Чуждестранни документи), and the settings frame
on AI Протоколи (which had no shortcut before). Matched on `e.code === 'KeyQ'`
so it works on the Bulgarian layout. Shortcut dialogs and tooltips say so.
`tools/ui-check/ctrlq.mjs` checks all five pages, both keys, and a focused
search box.

### 4. Приходи: calculated column „ДДС %"

Between „Общо" and „ДДС
дневник" (catalog + `EnsureVatRateAfterTotal` for every import preset, the
dynamic preset, and stored client profiles from before the column existed).
`SourceContainer.VatRate` = ДДС / Без ДДС × 100, rounded to 2 (zero base → 0%
if no ДДС, else empty); within ±0,01 of 20 or 9 it shows exactly 20,00% / 9,00%
(the rule: 19,99 / 20,01 / 8,99 / 9,01 snap, 20,02 does not). Display only — the output is untouched
(`compare-sales`: all cases byte-identical).

* **Colour** comes from `SourceContainer.VatRateStandard`, NOT from the shown
  percentage: a row is 20 / 9 / 0 when ДДС is within 1 cent of base × rate.
  Real Нотариус invoices read 20,11% (3,58 / 0,72), 20,04%, 19,99% — judging by
  the percentage would have flagged them as mixed. 20 green, 9 blue, 0 grey,
  anything else red + a banner counting them („смесен документ", which the
  output cannot express yet).
* **Calculated look** is generic: `ColumnSpec.Calculated` → `GridColumnDto.Calc`
  → `GridColumn.calc` paints italic values and an ƒ in the header — reusable
  for any future computed column.
* Check: `tools/ui-check/vatrate.mjs` (position, shades on Нотариус, and
  `fixtures/vatrates.xlsx` with one row per case).

### 5. Разходи client settings

The „Клиент" and „Начини на плащане"
tabs are one tab, „Клиент и плащания" (name / ЕИК / папка + the locked
delete-client box on top, then the payments table — as on the sales settings),
and the dialog is almost full screen (100vw/100vh − 48px) so every payments
column fits — deliberately still a window over the page: a true full-screen
version read as a page and invited the browser's „Back" (found in testing).
„Запази" is bottom-left, „Отказ" bottom-right. `ui-check/purchases.mjs` passes.

### 6. Themes

Светла (default) / Тъмна / Контрастна светла / Контрастна тъмна, picked from an
icon-only menu left of the account menu (`ThemeMenu` in `App.tsx`).

* **Stored per account**: `users.theme` (core schema, `ALTER TABLE … ADD COLUMN IF
  NOT EXISTS`, default `light`), returned in `/api/auth/me` → `user.theme`,
  saved by `PUT /api/auth/theme` (validated against `Themes.All`). Not under a
  module path, so browse-only accounts can change it too. localStorage keeps
  the last one only for the first paint (inline script in `index.html`) and
  the sign-in page; the account's value wins once `/me` answers.
* **Palettes**: `styles/theme.css` — the light block got every colour that used
  to be hard-coded (~180 literals in CSS and inline styles moved to tokens,
  light values unchanged), and `:root[data-theme=…]` blocks override them. The
  top bar, sign-in panel and code blocks stay dark in every theme (only their
  background is a token). User-chosen colours (diary band, treatment tints,
  folder 0, ДДС № fallback) stay pastel; dark themes put dark text on them
  (`--grid-tinted-text`).
* Every modal now has a 1px border (`--modal-border`) — first for the Разходи
  settings window, then all of them, so dialogs look alike.
* Check: `tools/ui-check/themes.mjs` — new account starts light; each theme via
  the menu is applied AND saved; survives a reload with localStorage cleared;
  an unknown theme is refused (400). Screenshots `shots/theme-*.png`.

---

## 2026-10-28 — session 2 (LAN deployment: port 8108, the shared pgstack database)

**Goal:** run the web app on the local network, in docker on
port **8108**, on the PostgreSQL that is already running on this machine, in a
new database with a descriptive name.

**What was found**

* The database server on this machine is the shared **pgstack** stack
  (a compose project of its own): container `pgstack-postgres` (PostgreSQL, port 5432)
  plus pgAdmin on 8091, network **`pgstack_net`**. Every docker project joins it;
  none ships its own Postgres service.
* The compose file still pointed at network `n8n_net` and `.env` at database
  `scheti_convertor_db` / role `scheti_user`. Neither the network nor the database
  nor the role exists on this machine any more, so the app had no working
  database here (the session 1 setup lived on a container that is gone).

**What was done**

* **New database `scheti_sales_convertor_web`**, owned by a new login role of the
  same name (no superuser / createdb / createrole). Random password, stored only
  in `SchetiWeb/.env` (`SCHETI_DB`) — not in the pgstack `.env`. No extensions
  needed (the app uses none).
* **`docker-compose.yml`:** port `8108:8080` (all interfaces, so the LAN reaches
  it); network `pgstack_net` (external) in place of `n8n_net`. The DB host stays
  `postgres` — the pgstack container's name on that network.
* **Docs and tool defaults** updated to the new port / database / role / network
  (8113 → 8108, `scheti_convertor_db` / `scheti_user` → `scheti_sales_convertor_web`,
  `n8n_net` → `pgstack_net`): root `CLAUDE.md`, `SETUP.md`, `README.md`,
  `PORTING_GUIDE.md`, `dev-run.ps1`, a comment in `Db.cs`, the default base URL of
  `tools/*.mjs` + `tools/lib/auth-preload.mjs`, and `tools/ui-check/run.ps1`
  (now `--network pgstack_net`). Session 1 below is history and keeps the old names.

**Verified**

* The new role logs in to its own database.
* `docker compose up -d --build` — container `scheti-web` healthy;
  `GET /api/health` → `{"ok":true}` on `http://localhost:8108` and on the LAN
  address `http://192.168.1.238:8108` (from this host).
* On first start the app created its tables in the new database (schema `core`).

**Open**

* **Windows Firewall:** no inbound rule for 8108 was found. If other machines
  cannot connect, add one (admin PowerShell):
  `New-NetFirewallRule -DisplayName "Scheti Web 8108" -Direction Inbound -Protocol TCP -LocalPort 8108 -Action Allow -Profile Private`.
  Not yet tested from another machine.
* The database is empty: the first admin is created on first sign-in from
  `SCHETI_ADMIN_USER` / `SCHETI_ADMIN_PASSWORD` in `.env`. No data was migrated
  from the old `scheti_convertor_db` (it is not on this machine).
* The byte-identity checks (`tools/compare-*.mjs`) were **not** re-run this
  session — no engine code changed, only deployment config.
* Next: acceptance testing of the build; upgrades to be planned after that.

---

## 2026-10-28 — session 1 (the whole web edition so far)

All of it on one day, in this order. Commits: `git log` in `SchetiWeb` (26 so far).

### 1. Foundation: the engine, the database, the sales module

**Goal:** turn the desktop app into a web app — clean,
professional, no purple / magenta / indigo; PostgreSQL; docker on port 8113;
"Excel feel" where there are tables; the conversions and interactions must stay
correct.

**Decisions**

* **The engine is not rewritten.** The desktop sources (importers, parsers,
  translators, writers, repositories) are copied into `server/Domain` and changed
  only where the web forces it. Everything a desktop user knew is still the rule
  for the engine: `CoreParser` for dates and numbers, the shared writers and their
  regression gates (see the root `CLAUDE.md`).
* Static engine state ("spines": `AppState`, `PurchaseAppState`, …) now resolves
  per **workspace** — one per browser tab and module (`X-Workspace` header,
  `SessionContext`). `MessageBox` became a request-scoped notice list; every API
  answer is `{ data, notices }`.
* All API requests run under **one lock** — the engine is single-threaded by
  design. Fine for an office tool; heavy parallel use would queue.
* **Byte identity** with the desktop needed four fixes: Excel cells read as text
  the .NET Framework way (`CellText`, "G15"), CRLF line ends on Linux
  (`AppendCrlf` in the five writers), the bg-BG culture pinned to the Windows
  date patterns (Linux ICU puts a narrow no-break space before „г.", which made
  `CoreParser` drop every row of a Microinvest import), and CP1251 through
  `CodePagesEncodingProvider`.
* **PostgreSQL**: database `scheti_convertor_db`, role `scheti_user`, on the
  existing `postgres` container (network `n8n_net`). The SQLite SQL was translated
  mechanically (parameters, identity columns, `ADD COLUMN IF NOT EXISTS`, upserts).
* **Client**: React 18 + TypeScript + Vite; an own virtualised Excel-like grid
  (range selection, TSV copy/paste with Excel's fill and tiling rules, Ctrl+D/R,
  Delete, F2 and type-to-edit, per-column funnel filters with „(празни)", sorting,
  resizable columns). npm cannot reach the registry from this Windows host (TLS
  interception), so all client tooling runs in docker.
* **Reference harness** (`tools/RefHarness`): the ORIGINAL desktop sources built on
  .NET Framework 4.7.2; `tools/compare-*.mjs` run the same inputs through it and
  through the web build and compare the files byte for byte. This machine's
  Windows bg-BG has "." as decimal symbol (a user override), so the harness side
  is normalised to "," — what every stock bg-BG machine, the repo's real outputs
  and the Linux container write.

### 2. The other modules, in parallel

Five agents, one per module, each in its own git worktree, each with its own
harness lane and comparison script: Покупки, Протоколи, Чуждестранни документи,
AI Продажби + Покупки (+ Чуждестранни покупки), AI Протоколи + Microinvest.
Merged into `main`.

| Module | Byte identity vs the desktop engine | Browser walk-through |
|---|---|---|
| Продажби | 20 cases (every importer, both payment forms, credit notes, no-diary) | grid editing 13 checks, all dialogs |
| Покупки | 11 cases | 17 checks |
| Протоколи | 5 cases (V2 + V3, edits, delete, временна таблица, dates, renumbering) | 28 checks |
| Чуждестранни документи | 5 scenarios, both files + archive re-download | 16 checks |
| AI Продажби / Покупки / Чуждестранни покупки | 134 cases (incl. the 5 `VBA Purchases` files × quantity × accounting-date modes) | 43 API checks + walk-through |
| AI Протоколи + Microinvest | 8 cases; the Microinvest workbook cell for cell, also against the expected `.xls` | 26 checks |

All re-run against the Linux container (the AI cases in a Development copy of the
image — they use a dev-only raw-output endpoint).

**Deviations from the desktop, on purpose**

* Протоколи: an unclassified row blocks „Генерирай"; the покупки-ledger control
  value is computed correctly (the desktop's always failed); a маркер set by paste
  or undo re-classifies the row; setters act on the shown rows while a filter is
  on; a „delete client" action exists.
* Покупки: the padlocks also guard typing in the grid cells (ЕИК / ДДС №,
  плащане, ДДС третиране); typing a payment re-seeds that row's accounts; the pink
  163а row colour is pale lime (no purple/magenta rule).
* AI lanes: the `.txt` files saved next to the samples in `AI Accounting/` come
  from the pre-July file layout and differ from the current output — web and
  desktop agree with each other.
* Microinvest on Linux needs a font for NPOI's text measuring:
  `fonts-liberation` is installed in the image.

### 3. Home page, accounts, admin panel, per-user data

* Home page: AI Accounting on the left, the converters on the right (as the
  desktop hub had its free and licensed frames).
* **Accounts** (`server/Web/Auth`, schema `core`): sign-in by username or e-mail;
  registration (username, e-mail, password) creates a free user; sessions are a
  random cookie token stored hashed, 14 days, sliding; brute-force brake.
  The first administrator comes from `.env` once.
* **Roles** — admin: everything + admin panel; normal: everything inside the
  activation window (from – to, set by the admin); free: everything during the
  trial (the admin's number of days, default 3 — as the desktop trial) or an
  activation window, otherwise browse only; AI Accounting user: the AI Accounting
  conversions always and free, the converters only inside an activation window.
  „Само преглед" is enforced on the server: GETs answer, everything that
  imports, produces or saves is refused with 403.
* **Every account has its own data** — one PostgreSQL schema per user
  (`t_<id>`); `Db.Open()` sets the `search_path`. The client lists of the spines
  are per user (`Tenants`).
* **Admin panel**: dashboard (online, imports / generated files per day, trials
  and activations about to end, refused attempts, per-module and per-user
  numbers, recent events), users (create, activate from–to, block, new password,
  new trial, end sessions, delete with all data), activity log (filters, Excel
  export), sessions, settings (trial days, registration, API key).
* **AI Accounting API** (`/api/integration/ai-accounting`): create / update users
  by `externalId`, block, one-time sign-in links (10 minutes). Key generated in
  the admin panel, stored hashed.
* **Моят акаунт**: password change, what the account holds, and **import of the
  desktop `DB\scheti.db`** — every module's tables are copied generically (ids
  kept, identity counters moved, orphan rows skipped, AI протоколи settings
  re-keyed to the web user). Tested on the three desktop databases on this
  machine: 46 of 47 tables, all but the licence table.
* QoL: every file choice is a dialog with a drop zone + browse; the дневник
  previews open full-window.

### 4. Test feedback and follow-up changes

* **Bug — the „ДДС дневник" dropdown in the sales grid did not open.** The list
  and the column-filter popup were rendered inside the grid's scroll box; focusing
  the list's search field made the browser scroll the grid, the scroll closed the
  list in the same instant, and a click on an item threw the grid back to its left
  edge. Only visible with the grid scrolled sideways — which the diary column
  always needs. Fixed by rendering both popups at page level (portal), plus
  Excel's ways in: one click on ▾, Alt+↓, Enter, double-click, typing filters.
  Regression check: `tools/ui-check/grid-combo.mjs`.
* **„Моите конвертирания"** (`/conversions`, top bar „Моите файлове"): every
  file a user generates — any module's BMScety `.txt`, the Microinvest `.xls`, the
  OK_/Issues_ halves of a split — is stored in the user's schema with module,
  action, client and the imported file. The user marks files „Запазен", adds notes,
  downloads one file or a `.zip`, deletes selected or all not-kept files, and may
  switch on automatic removal of not-kept files after 7 / 30 / 90 / 365 days (off by
  default). Captured by the API pipeline, so modules need no code.
* `SETUP.md` for moving the projects; the root `CLAUDE.md` now treats the web
  edition as the main project; the helper scripts no longer contain absolute paths.

### 5. Development access rule (until revised)

While the product is in development **every new account gets full access —
everything except the admin panel — for one year from the day it is created.**
Implemented as an admin setting, *Настройки и API → „Нов акаунт: пълен достъп
(месеци)"*, default **12**:

* registration creates a **Потребител** (normal) with „Активен от" = the day of
  registration and „Активен до" = one year later minus a day
  (28.10.2026 → 27.10.2027);
* an account created by the AI Accounting platform keeps its role but gets the
  same window, so the converters open for it too;
* the admin's „Нов потребител" dialog proposes the same window;
* **0** switches back to the role rules (free → trial, AI Accounting → AI modules
  only). Existing accounts are not touched by changing the setting.

Only the admin account existed when this was introduced, so nothing was migrated.
Checked by `tools/auth-flows.mjs` (43 checks).

### Bugs found by the checks along the way

| Bug | Fix |
|---|---|
| Sales page re-fetched its state after every render (hook objects in dependency lists) | depend on the hooks' stable functions |
| The repositories' "tables created" flag was per process — with one schema per user, every account after the first missed its tables (a fresh account's saved state failed) | per-schema flags (`Db.IsReady` / `Db.MarkReady`) |
| Microinvest `.xls` failed in the container ("No fonts found") | `fonts-liberation` in the image |
| A UI test had saved accounts into the shared test client's „В брой" payment, so later comparisons differed | tests now run in throwaway accounts that are deleted afterwards |

### Verification — how to re-run

See `SETUP.md` → "Check that the move worked". Node checks: `tools/auth-flows.mjs`
(39 checks), `tools/conversions-flows.mjs` (15), `tools/sales-flows.mjs`,
`tools/desktop-import-check.mjs`, `tools/compare-*.mjs`. Browser checks:
`tools/ui-check/*.mjs` via `run.ps1` (`auth.mjs -Role admin`, `grid-combo.mjs`,
`conversions.mjs`, `sales-grid.mjs`, `sales-dialogs.mjs`, `purchases.mjs`,
`protocols.mjs`, `foreign.mjs`, `ai.mjs`, `aiprot-micro.mjs`, `hub.mjs`).

### Open items

* **Revise the development access rule** (§5) before real customers sign up —
  set „Нов акаунт: пълен достъп" to 0 (or a short period) in the admin panel.
* The activity log still holds the sign-ins and settings changes of the automated
  checks run as the admin on 2026-10-28 (the throwaway accounts' own entries were
  removed).

* No e-mail sending: no "forgot password" (the admin sets a new one) and no
  e-mail verification on registration.
* A tab's imported rows live in server memory — a container restart drops them
  (saved states in the sales module, and every generated file, are in the database).
* The activity log and the conversion archives grow without a global limit (users
  can switch on their own auto-removal); an admin retention setting may be needed.
* The container speaks plain HTTP; a reverse proxy with HTTPS is needed before
  exposing it to the internet (`SCHETI_PUBLIC_URL` for the sign-in links).
* Foreign documents: the column dialog has no „Всички / Нито една".
* The grid pages are made for desktop screens; phones get the home, sign-in and
  account pages in a usable form, not the grids.
* `public` schema: data from before accounts (test clients) — unused, can be
  dropped once nobody needs it.
