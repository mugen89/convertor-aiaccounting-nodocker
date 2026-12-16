# „Сравнение на дневници" (НАП ⇄ Счетоводство+) — the comparison tool

Route **`/diary-compare`** · API **`/api/diary-compare/…`** · module key **`diary-compare`** ·
**part of the paid access since 2026-11-18, like the converters**: an activation window or the trial;
otherwise browse only — the page opens, a comparison is refused (403). Before:
free for every signed-in account (2026-11-17 → 11-18), open to visitors (until
2026-11-17). Visitors are sent to sign in, the API answers them 401, and
„Проверки" on the home page has the import section's quiet lock (yellow until
the account is activated, then it fades; no „Безплатно" badge). Home page: section „Проверки", the full-width row
under the two columns (since 2026-11-16; before, the left column).

It compares **NAP's „Справка за обявени продажби от регистрирани по ЗДДС лица
към ЗЛ“** (.xlsx / .xls — what the suppliers declared in their sales diaries as
sales to the company) with the **дневник покупки from Счетоводство+** (the monthly
XLS / XLSX exports or the accumulated pipe-delimited CSV), from **Microinvest Делта
Pro** (its VAT workbook, since 2026-12-16) or from any other program (`ПОКУПКИ.TXT`,
since 2026-11-30), document by document
and column by column; explains every difference in plain Bulgarian (what to
change in the books / what to clarify with the supplier); checks the records and
the files themselves; and writes four kinds of Excel reports. It produces **no
import file**. Sales diaries are detected and refused (as in the original).

**Until 2026-11-17 the two inputs were swapped:** the pipe CSV was read as „the
purchase diary filed with НАП“. The real NAP file is the report (.xlsx),
the CSV is the accumulated Счетоводство+ export (the sample files given for the
standalone app had mixed them up). The original VBA tool
(its `obj_Raw_Nap_Sales_Diary`) had read
the report; its rules are followed below.

## The inputs and the rules for a declaration (since 2026-11-17)

| Side | Format | Reader |
|---|---|---|
| НАП (field 1, „Справка от НАП“) | the report: 11 title rows (company „Име:“, ЕИК „Булстат:“, the months), header in row 12 — `Идент. № на доставчика ВИН · Наименование · Период · № на документ · Тип на документ („01 - Фактура“) · Дата на издаване · Предмет на доставка · 0210: Сума на ДО · 0220: Начислен ДДС`, data from row 16 | `Parsing/NapDeclaredSalesParser.cs` (new) |
| Счетоводство+ (field 2) | the accumulated diary, pipe CSV (`ФИРМА|` / `Дневник Покупки|` / `Год.|Месец|№|…|8a|9…15|`) | `Parsing/SchetiPipeCsvParser.cs` (was `NapPipeCsvParser`, now `TypicalSide = Accounting`) |
| Счетоводство+ (field 2) | the monthly „ДНЕВНИК ПОКУПКИ“ Excel exports | `Parsing/SchetiSheetParser.cs` (unchanged) |
| any accounting program (field 2, since 2026-11-30) | NAP's own file of the purchase diary, **ПОКУПКИ.TXT** (POKUPKI.TXT): fixed width, 274 characters a line, Windows-1251 — see the section below | `Parsing/NapPurchasesTxtParser.cs` (new) |
| Microinvest Делта Pro (field 2, since 2026-12-16) | the month's VAT workbook (.xls): the VAT return, the purchase diary, the sales diary and the VIES declaration, a sheet each — see the section below | `Parsing/MicroinvestDiaryParser.cs` (new) |

A declaration carries a base and a VAT amount only (`DiaryRecord.Declared`):

* **Placement (the VBA rule):** with VAT — base in кол. 10, VAT in кол. 11 (full
  credit); without VAT — the base in кол. 9.
* **„Различно ДДС третиране“** (a flag, not a status — `Difference.VatTreatment`,
  `ResultItem.DifferentVatTreatment`; since 2026-11-17 — kept as a match, listed
  apart because most such cases are fine but worth a look): the same amounts booked all without credit (кол. 9) or as partial credit
  (кол. 12 / 13) — an information difference („различно ДДС третиране: кол. 9 – без
  право на данъчен кредит“) — and a cash-accounting type on one side only (11 / 12 / 13
  against 01 / 02 / 03, `DocKinds.CashCounterparts`; a type difference that is
  information, no longer „Разлики“). The status stays; the chip „Различно ДДС
  третиране“ (cross-cutting, as „Дублирани“), the detail line „Различно ДДС третиране:“
  with what to check (`CorrectionAdvisor.VatTreatmentCheck`: чл. 70 / чл. 73 / чл. 151а
  ЗДДС), and the full report's third sheet „Различно ДДС третиране“ collect them. Real
  files: client A 1, client B 4 (all кол. 9).
* **The booking month — an allowed delay** (since 2026-11-17: a document may be booked
  some months after its date; a booking before the document's date is the real issue). Counted from the document's date (the earlier
  of the two sides'; else the declared period), `ComparisonOptions.PeriodDelayMonths`
  (sidebar „Допустимо закъснение в месеци“, 0 … 24, default 12 — чл. 72 ЗДДС):
  within it → information, and when it is the only difference the new status
  **„Само период“** (`ResultCategory.PeriodOnly`, lime, value 7 — not an issue, out of
  „За преглед“, its own chip; the match tile's second line counts it); later → warning;
  a month **before the document's date → critical**. The note says it: „+2 мес. след
  датата на документа, допустимо до 12“ / „преди датата на документа 15.02.2026“; the
  month cell is red only for warning/critical (else the soft colour). A matched
  document outside the selected months whose month is within the delay is „Само
  период“ too; „Друг период“ keeps the rest. The supplier advice leaves the month out
  (it is the company's). Real pair: 260 of the former 316 matches differ only in the
  month (delay 3 → 24 of them become differences; 0 → all 260).
* **No 8а, branch or „BG“:** the report has none, so those are not compared (the
  report writes the ИН without „BG“).
* **„Не се очакват в НАП“** (`ResultCategory.NotInReport`, slate) — **an option, off by
  default** (`ComparisonOptions.SetApartNotInReport`, „Още настройки“). Off: these documents are
  compared like the rest (usually „Само в счет.“; client A 18 → 29). On: accounting
  documents the report cannot hold — self-charge protocols and customs documents
  (`DocKinds.IsSelfAssessed`), foreign suppliers, and (after matching, as the VBA's
  `extract_Out_of_Bounds`) unmatched documents dated outside the months of the loaded
  report — are listed with the reason, not issues, **not in the totals**; their tile and
  chip appear only then.
* **The results follow the period** (since 2026-11-17): once compared, a
  change of the months (the coverage strip, the spinners, the presets) recompares at
  once (after 350 ms, so the spinners settle; the tab stays). „Обновявай резултатите
  веднага“ above the strip turns it off (per browser, `scheti.diarycompare.autoPeriod`)
  — then the banner asks for „Сравни“ as before. The selected period is pronounced: a
  pill „04.2026 · 1 месец“ by the strip's title, the selected months' labels filled, a
  stronger frame.
* **Wording:** the НАП side is „обявено от доставчика“; the advice for that side is
  to **clarify with the supplier**, and the second correction
  list is „Списък за изясняване с доставчиците“ (`/export/corrections` target `nap`).
* **The company check** ignores the legal form („Примерна Фирма“ = „ПРИМЕРНА ФИРМА ЕООД“).

## ПОКУПКИ.TXT — the months from another program (since 2026-11-30)

**Why:** a client taken over during the year brings its first months from its former program as NAP's
`ПОКУПКИ.TXT` files (one per month) and the following months from Счетоводство+ (the accumulated CSV); all of
them are compared together against NAP's report to see the issues. More months' files are expected.

The record (positions 1-based; `NapPurchasesTxtParser` keeps them as constants):

| pos. | width | field | read as |
|---|---|---|---|
| 1 | 15 | the company's ИН по ЗДДС | `ImportResult.CompanyId` (the most common one; several → a warning) |
| 16 | 6 | the tax period ГГГГММ | the row's period (`PeriodSource.Row`) — a line without a valid one is skipped with a warning |
| 22 | 4 | branch | `Branch` |
| 26 | 15 | № in the diary | `LineNo` (the numbering check runs per period, as for the other formats) |
| 41 | 2 | document type code | written as NAP's report writes it: „01 - Фактура“, „09 - Протокол / друг документ“ (an unknown code stays as it is) |
| 43 | 20 | document number | `DocNo` |
| 63 | 10 | document date дд/мм/гггг | `DocDate` |
| 73 | 15 | the counterparty's ИН | `CounterpartyId` |
| 88 | 50 | the counterparty's name | `CounterpartyName`; **`NameCut`** when it fills the field (see below) |
| 138 | 30 | goods / services | `Description` (cut at 30 by the format; descriptions are compared only on request) |
| 168 | 7 × 15 | кол. 9 … 15, right-aligned, „.“ decimal | `Amounts` |
| 273 | 2 | supply under чл. 163а / import under чл. 167а ЗДДС | `Col8a` (кол. 8а) |

* **Recognised by its content**, not its name: most of the first 50 lines must be records (a valid period
  and seven amounts where they belong). A line cut short of 272 characters is skipped with a warning; lines
  whose trailing spaces an editor removed, LF line ends and a DOS end-of-file mark (Ctrl+Z) are fine.
* **An accounting-side format** (`TypicalSide = Accounting`): put into the НАП list, the move is offered, as
  for the Счетоводство+ exports. On the accounting side it simply joins the other files — the records of all
  the files of a side are compared together, so ПОКУПКИ.TXT for 01 – 04 and the CSV for 05 – 09 make one
  diary. The checks that matter for such a set keep working: a month in two files is „възможно двойно
  отчитане“; a document booked by both programs is one group with two lines — „Дублиран документ“ /
  „Дублирани“ (when both months are in the selected period).
* **The company check by ИН:** the file has the company's ИН but no name. `ImportDiagnostics.CheckOverlaps`
  now also compares `CompanyId` — NAP's report („Булстат:“, kept since this change) and every ПОКУПКИ.TXT —
  „BG123456789“ = „123456789“; a different one → „Файловете са на различни фирми: ЕИК … (…); ЕИК … (…)“
  (the same notice banner as for names). The file's tooltip and the import log name such a file's company
  „ИН по ЗДДС BG…“.
* **Names cut at 50:** the format cuts the counterparty's name at 50 characters. A name that fills the field
  is marked (`DiaryRecord.NameCut`); `DiffEngine.SameName` takes a full name on the other side that begins
  with it as the same name (no „Контрагент“ note). Only those records are marked — the other formats compare
  names exactly as before.
* **ПРОДАЖБИ.TXT** (the sales diary of the same family: the same first fields, more amount columns after
  position 272) is recognised and refused: „Файлът е дневник за продажбите във формата за НАП (ПРОДАЖБИ.TXT) –
  поддържат се само дневници за покупките.“ Any other text file is still „не прилича нито на справка от НАП,
  нито на дневник за покупките“ (the message now names ПОКУПКИ.TXT too).
* Texts: the second field's tooltip, the start screen's step 2, the help („Файловете“: a section on
  ПОКУПКИ.TXT and on a client taken over mid-year; the FAQ on different companies), the public guide and the
  legend's first line („…дневникът за покупките на фирмата (от Счетоводство+ или файловете ПОКУПКИ.TXT за НАП)“).

**A real set** (client C, taken over during the year: the report 01 – 09.2026, 1311 declarations; ПОКУПКИ.TXT
03.2026 — 436 lines, 04.2026 — 530; the Счетоводство+ CSV 05 – 09.2026 — 3043): one company, no month twice,
common period 03 – 09.2026. Defaults: 603 match, 110 „Само период“, 51 differ, 15 probable, 1 other period,
275 only in NAP, 3220 only in the books — almost all of them self-charge protocols of foreign suppliers
(the TXT files hold 689 of them). **For such a client turn on „Не се очакват в НАП“**: then 3158 are set apart
and 404 documents are left to review (62 only in the books). Among the former program's documents (9 probable
pairs, 1 in another period): 8 invoices of 3 suppliers booked under another ИН than the one they declare
(paired by number, date and amount), a number with a wrong digit, a credit note with another date.

On the office installation since 2026-11-30; in this package since 2026-12-04.

## The VAT workbook of Microinvest Делта Pro (since 2026-12-16)

**Why:** the purchase diary of a company kept in Microinvest is to be checked against NAP's report too, and the
program writes it inside a workbook, not on its first sheet. Делта Pro puts the VAT papers of a month into one Excel
file (BIFF8 `.xls`), a sheet each:

| Sheet | Holds | Used for |
|---|---|---|
| `VATDeclaration` (the first) | „Справка-декларация …“: each value, then the number of its cell on the same row | the control sums (below) |
| `PurchaseDiaryReport` | „Дневник на покупките на ФИРМА“, „ИН по ЗДДС BG…“, „Данъчен период 10.2026“; the captions; the row of column numbers 1 … 15; the documents; „Общо:“; the signatures | **the records** |
| `SaleDiaryReport` | „Дневник на продажбите на ФИРМА“, the same build | not compared |
| `VIESReport` | the VIES declaration | not compared |

* **A sheet is found by its title** (in its first 10 rows), not by its place or name — a file reordered, renamed or
  saved again in Excel, or the diary's sheet alone (also as CSV), reads the same. Several purchase diaries in one
  workbook are all read. The import log says which sheet was read and which were not.
* **The rows** go through the Счетоводство+ row reader (`SchetiSheetParser.TryParseRow`, opened to the assembly for
  this): the columns are found by the row of numbers. No such row → the file is refused.
* **Company, ИН and month come from the titles.** Every document belongs to the „Данъчен период“, also when its date is
  months earlier. An unreadable month → a warning, and the documents' dates are used.
* **The document types** are Делта Pro's short names, written as NAP's report writes them („Ф-ра“ → „01 - Фактура“).
  The list is the program's own „Тип документ“; only „Ф-ра“ has been seen in a real diary:

  | In the file | Read as | | In the file | Read as |
  |---|---|---|---|---|
  | Ф-ра | 01 | | Ф-ра(КО) / ДИ(КО) / КИ(КО) | 11 / 12 / 13 |
  | ДИ | 02 | | Прот(КО) / Прот(КОдк) | 91 / 92 |
  | КИ | 03 | | ПротИДнрл / ПротИДрл | 93 / 94 |
  | МД | 07 | | ПХрС | 95 |
  | Прот, ПЗДДС | 09 | | КИ126б / Прот126б | their full names |

  Any other name stays as it is in the file, with a warning that names it.
* **„Общо:“ is all zeros in the program's file** (typed zeros, not formulas), so it proves nothing. The **VAT return in
  the same workbook** is the control instead: кл. 30 / 31 / 41 / 32 / 42 / 43 against the sums of кол. 9 / 10 / 11 /
  12 / 13 / 14 read for its month → „Контролни суми: съвпадат със справката-декларация …“ or a warning with each column
  that differs. „Общо:“ is checked too when it is not zero. With neither, the log says that nothing confirms the rows.
* **Refused:** a workbook with the sales diary only („… има само дневник за продажбите …“).
* **One company by its ИН** (`ImportDiagnostics.SameCompany`): files with the same ЕИК are one company even when the
  name is spelled differently. Names alone are compared as before.
* **Before this** such a file was not refused: the Счетоводство+ reader took **every** sheet with a row of numbers — the
  sales were read as purchases, the title became the company's name, the period came from the documents' dates and
  „Ф-ра“ was unknown. A comparison made that way should be repeated.

## Origin — the standalone app; the web engine is on its own since 2026-11-17

The tool started as the user's standalone .NET 9 app „Сравнение на дневници" v1.0.0. Its engine —
`src/DiaryCompare.Core`, 28 files: parsers, the 7-stage matching, the differences,
the correction texts, the record checks, the ClosedXML report writers — was copied
unchanged into `server/Domain/DiaryCompare/` (namespaces `DiaryCompare.Core.*`) and
kept identical until 2026-11-17.

* **Since 2026-11-17 the engine is developed here only** —
  the inputs above changed in the web edition, not in the standalone app, which
  still treats the CSV as NAP's. `tools/DiaryCompareVerify` (`sync-engine.ps1`,
  `run-verify.ps1`) no longer applies: syncing would undo the rework. Every engine
  file's header says so.
* ClosedXML **0.104.2** (as the original) was added to `Scheti.Web.csproj`.
  ExcelDataReader is the web's **3.8.0** (the original has 3.7.0) — the checks
  below show no difference on any sample.
* Reading stays ExcelDataReader, as everywhere; NPOI is not used here.

## Server — `server/Web/DiaryCompare/` (namespace `SchetiSalesConvertor.Web.Diaries`)

| File | What |
|---|---|
| `DiaryCompareModule.cs` | registration (`ModuleCatalog.RegisterDiaryCompare`) |
| `DiaryCompareSession.cs` | `DcSession` — the tab's working set (the original MainForm's state): the two file lists, the period window, the last comparison. Ported method by method (`AddFilesAsync`, `OfferToMoveMisplacedAsync`, `SortFiles`, `OnFilesChanged`, `CommonRange`/`FullRange`, `SetWindow`, `OnPickerChanged`, `RunCompareAsync`, `NewCheck`, `WindowFileLabel`, `ClientCompanyName`) |
| `DiaryCompareView.cs` | what the browser shows: state, file rows + tooltips, coverage, import log, the notice banner, the start screen's steps, KPI tiles, chips, the rows of every tab, `DetailView.BuildRows`. Texts were the original's, character for character; the НАП-side wording changed 2026-11-17 |
| `DiaryCompareEndpoints.cs` | `GET /state` (a reload of the tab gets files and results back), `POST /file` (multipart `side` = nap/acc + files), `/move`, `/remove`, `/sort`, `/window` (preset common/all, or from/to + which picker moved, or a range from the coverage strip), `/compare` (options), `GET /item/{id}` (detail), `GET /records` („Всички записи"), `POST /export/full`, `/export/corrections` (target acc/nap), `/export/shown` (ids in shown order + description), `/reset` |

* **Nothing reaches the database.** `DcSession` lives in the workspace bag —
  gone with the workspace (36 h idle) or a restart. Uploads are the usual temp copies (`Uploads`, 36 h).
* The writers take a path, so a report is written into a private temp file,
  read back as `{ fileName, mime, base64 }` and deleted.
* **„Легенда“ — the last sheet of every report** (since 2026-11-17: what the statuses
  and differences mean and what likely caused them). `Export/LegendSheet.cs` (web only): the seven statuses (what each
  means, what to do), how to read „Разлики / бележки“ (`А → Б`, `∅`, `Общо Δ`, the
  „номер … има“ hint), „Как е свързан“ (with how certain each link is), the
  differences (what they usually point to, in the colour the results sheet uses), the
  colours, and the data checks. Each workbook gets only what it has (`LegendFor`: the
  shown-rows export has no checks sheet, the correction lists no results columns);
  worded for NAP's report when the НАП side is one (`LegendSheet.Declared`: no 8а /
  branch / „BG“ rows then). The first sheet carries a pointer line linked to it
  (`LegendSheet.Point`). Texts follow `DiffEngine` / `DiaryComparer` / `RecordChecks`
  — change a rule there, check the legend.
* Activity log: `/file` is an import, `/export/…` a produced file, opening the
  page a module opening — under „Сравнение на дневници". The reports are **not**
  kept in „Моите файлове" (they are not conversions; the pipeline archives only
  `…/generate`, `…/convert`, `…/split`).
* Access: `ModuleGroups.Tools = { "diary-compare" }` (`Web/Auth/Access.cs`) —
  since 2026-11-18 `ModuleGroups.IsPaid` (converters + tools) → `Access.CanUse`
  asks for the paid access (`a.Converters`: admin, activation or trial), like a
  converter; `ModuleGroups.IsFree` is AI Accounting only. It is not in
  `ModuleGroups.OpenToVisitors`, so `ApiPipeline` answers a visitor 401; the client
  wraps the route in `RequireAccount` (→ `/login?next=/diary-compare`), and
  `lib/auth.ts` `canUseModule` gives it the converters' rule (`isFreeModule` = AI
  only), so a non-activated account sees the browse-only strip. The admin's
  activity filter lists it; the dashboard puts it with the paid modules.

## Client — `client/src/modules/diary-compare/`

| File | What |
|---|---|
| `DiaryComparePage.tsx` | the page (MainForm): header, sidebar ① ② ③ ④ + Сравни / Отчети, banners, coverage, KPI tiles, six tabs, status bar, keys |
| `parts.tsx` | SectionHeader, FilePanel (drop zone, list, folder drop), month and number spinners, CoverageStrip, KPI tiles, GettingStarted, DetailView, the help panel, „Още настройки", drop-down menus |
| `DcTable.tsx` | the original's ObjectGrid: virtual, sortable (blanks last), row selection, Ctrl+A / Ctrl+C (TSV with headers, also on the right-click menu), Enter / double click, resizable columns |
| `help.ts` | the original's 11 help topics |
| `format.ts` | numbers as .NET prints "N2"/"N0" for bg-BG (no-break space every 3 digits — Intl's bg rule groups only from 5 digits) |
| `diaryCompare.css` | the original's palette as `--dc-*` tokens, with dark / contrast variants |

**The look** follows the standalone app (navy header, numbered sidebar steps,
tinted НАП / счетоводство columns, coverage strip, KPI tiles with an accent bar,
filter chips, status pills, the side-by-side detail with coloured differences).
One colour differs: **„Вероятни" is teal**, not the original's purple — no
purple / magenta / indigo in this app.

**Different from the desktop, on purpose**

* Tabs switch with **Alt+1 … Alt+6** — Ctrl+1 … 6 belong to the browser. F1, F5
  (no page reload), Ctrl+E, Ctrl+F, Ctrl+C, Delete, Enter work as on the desktop;
  the help topic „Клавишни комбинации" says Alt.
* **Options** (tolerance and „Още настройки") are kept **in the browser**
  (`localStorage` `scheti.diarycompare.options`), not in a settings file; the
  help says so. There are no folders to remember.
* „The same file twice" is the same **name and bytes** (an upload has no path).
* A dropped folder gives its diary files (.csv .txt .xls .xlsx .xlsm, not
  sub-folders), sorted by name — as the desktop.
* Reports **download** (no save dialog, no „Отвори файла"); a toast and the status
  bar say „Изтеглен: …".
* The help is a panel that stays open while you work (as the desktop's
  window) instead of a separate window.
* „За програмата" describes where the web keeps things (this browser; the tab).
* **The left column folds into a rail** (since 2026-11-17, more room for the results): the header button left of the logo, or the rail's own. The rail
  keeps the four step markers (✓ when done; a click unfolds) and „Сравни“ /
  „Отчети в Excel“ as icon buttons — F5 works as before and Ctrl+E's menu opens at
  the rail's button. Remembered in the browser (`localStorage`
  `scheti.diarycompare.sideCollapsed`); the sidebar stays mounted (hidden), so the
  file lists keep their selection. The „Как се работи“ help topic says so.

## Verification

**2026-12-16 (the Microinvest workbook):** `tools/diary-flows.mjs` **102/102** — the 84 before it unchanged, 18 new: the
workbook put into the НАП list (the move is offered), its rows in the title's month, the control sums, the types, an
unknown type reported, one company with the НАП report; the comparison of an invented pair, with and without „Не се
очакват“; the report's legend; the file edited in Excel (sheets renamed and reordered, a second page, a deleted row —
found by the VAT return and by the numbering); the sales-only workbook refused; a real export.
`ui-check/diary-compare.mjs` **61/61** (7 new). **Old against new version:** 179 sample files in 22 folders, each alone
on both sides and the folders together — 371 answers the same, 9 different, all of them Microinvest files.

**2026-11-30 (ПОКУПКИ.TXT):** `tools/diary-flows.mjs` **84/84** (the 68 before it unchanged — client A's pair
still 56 / 260 / 54 / 4 / 120 / 29, client B 116 / 41 / 38 — and 16 for the new set: the report 1311, a TXT put
into the НАП list offered to move, the two TXT and the CSV together 4009 rows in month order, the company by ИН,
no notice, common period 03 – 09.2026, the TXT records' types „01 - Фактура“, the counts above with and without
„Не се очакват“, the 8 pairs under another ИН read from the TXT, the full report's legend; built in memory from
the sample: ПРОДАЖБИ.TXT refused, another company's file → „различни фирми“ by ЕИК, lines without trailing spaces
read in full); `ui-check/diary-compare.mjs` **54/54** (with the takeover set mounted as `/takeover`: field 2 and
the start screen name ПОКУПКИ.TXT, the three files through the file chooser in month order, the tooltip's ИН, no
banner, Сравни 03 – 09.2026). Outside the server, a harness over the engine's sources: the edge cases (a Ctrl+Z
end mark, a line cut short, a plain text file), the cut-name rule both ways, and no other text file taken for
ПОКУПКИ.TXT (the AI Accounting and Счетоводство+ import .txt files, the demo exports, the old CSV still go to
their own readers).

**2026-11-17 (the reworked inputs):**

| Check | Result |
|---|---|
| `tools/diary-flows.mjs` — a visitor refused; a free, not-activated throwaway account runs: the real sample pair („Scheti Full File“: `Real Nap Diary.xlsx` — client A, 01–10.2026, 494 documents; `Real Scheti Diary.CSV` — 404 rows), each recognised on its side, one company, the CSV in the НАП list offered to move; the comparison (316 match, 54 with differences, 4 probable, 120 only in НАП, 18 only in the books, 11 not expected: 4 self-charge protocols + 7 documents from 2025), the supplier wording, the declaration rules; the four reports; a second account's isolation; client B's report for 02.2026 with `Тестов дневник.XLS` (116 match, 38 set apart, 20 of them customs); the demo exports and the old sample CSV still read on the accounting side; since the legend: every report ends with „Легенда“, its first sheet links there, each legend has its workbook's parts (read back with `tools/lib/xlsx-lite.mjs`) | **47/47** |
| `tools/ui-check/diary-compare.mjs` — signed in, the real pair through the file chooser: field „Справка от НАП“, Сравни, chips, KPI, the supplier advice on a „Само в НАП“ row, the „Не се очакват“ tile (11) and its „Не е нужно действие“, every tab, F1, settings, Ctrl+E (four reports, one for the suppliers) + download, stale banner, the column folded (results 1228 → 1542 px, Ctrl+E at the rail, kept over a reload) and unfolded, four themes, 1440 px; a visitor sent to sign in | **37/37** |

**2026-11-15 (the port, before going live — history):** `run-verify.ps1` 19/19 dumps
byte-identical with the original engine, the 28 reports identical; `diary-flows.mjs`
40/40 and `ui-check/diary-compare.mjs` 26/26 on the then-inputs (the CSV as NAP's).

```powershell
node tools/diary-flows.mjs http://localhost:8108 [reports-folder] [data-root] [second-pair-folder] [takeover-folder]
.\tools\ui-check\run.ps1 diary-compare.mjs -Mount "<sample folder>:/diary","<takeover folder>:/takeover"
```

`diary-flows.mjs` signs in on its own throwaway accounts — run it **without** `auth-preload.mjs` (with it, the
„visitor“ is signed in and its two checks fail).

The checks read the standalone app's sample folder (the real pair in „Scheti Full File“) and, when they are
there, the client B pair and the takeover set (client C) — those files are real client data and are not copied
into this repository.

## Open

* **Microinvest (2026-12-16):** the real workbook seen has invoices only („Ф-ра“). A month with credit notes, customs
  documents or protocols would confirm the other short names. No НАП report of that company was at hand, so a comparison
  of a real pair has not been seen yet, only of the invented one.
* **ПОКУПКИ.TXT (2026-11-30):** client C's files for 01 and 02.2026 are still to come — they join the set as
  they are; the counts in `diary-flows.mjs` are pinned to the three files by name. Only the 274-character
  record has been seen (the format as filed in 2026); older ones without the 163а code (272) read too. A
  ПОКУПКИ.TXT on the НАП side (what the company filed, against the books) is possible — the move is only
  offered — but then the НАП side is not a declaration and the report's rules (`Declared`) are off; not
  asked for.
* **For a company with many self-charge protocols** (client C: ~3 000) the default view is crowded with
  „Само в счет.“ — „Още настройки“ → „Не се очакват в НАП“ is the answer; whether the tool should suggest it
  is open.
* **Sales diaries** are not compared (as in the original) — a new feature, not
  part of this port.
* First real files 2026-11-17 (two client companies); still „✓ Тествано — но
  проверявайте резултатите" on the card.
* Zero-amount declarations (9 of the 120 „Само в НАП“ for client A) stay „Само в
  НАП“ — true, harmless; whether to set them apart is open.
* The standalone app still has the swapped inputs (the changes are web only).
* Memory: a tab's files and last comparison stay in server memory until the
  workspace goes (a large year can be tens of MB per tab). Fine for the office;
  worth a cap before a public launch, as for the AI lanes.
* The draft legal texts (`site/LegalPages.tsx`, §2 „Ползване без акаунт") name only
  the AI Accounting converters — right again since 2026-11-17 (they had named the
  comparison too).
