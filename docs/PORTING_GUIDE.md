# Scheti Web — architecture & module porting guide

This is the web port of the WinForms app in `../SchetiSalesConvertor/SchetiSalesConvertor`
(the "desktop"). Read this before touching any module. The **sales module is the
reference implementation** — every other module follows the same shape.

```
SchetiWeb/
  server/                 ASP.NET Core 9 (C#) — engine + HTTP API
    Domain/               the desktop's NON-UI code, copied verbatim (namespaces unchanged)
      Sales/ Purchases/ Protocols/ Foreign/ AiAccounting/** DB/ Shims/
    Web/
      Infrastructure/     workspaces, request pipeline, notices, uploads, formats
      Grid/               shared DTOs: grid rows/columns, ledger view, dynamic import, xlsx
      Sales/              ★ reference module: SalesGrid, SalesImport, SalesEdit, SalesDialogs, SalesVat, SalesEndpoints
      ModuleRegistry.cs   module registration (partial methods, one per module)
    Program.cs            culture, CP1251, DB init, pipeline
  client/                 React 18 + TypeScript + Vite
    src/components/       ui.tsx (Modal, LockToggle, Callout, Field, Tabs, pickFiles…), grid/ (DataGrid)
    src/lib/              api.ts (moduleApi, downloadFile), ui.ts (notices/confirm/prompt/busy/toast)
    src/modules/shared/   useGrid (row store + view), LedgerDialog, DynamicImportDialog, ShortcutsDialog
    src/modules/sales/    ★ reference module page + dialogs
  tools/RefHarness/       the ORIGINAL engine compiled on .NET Framework 4.7.2 (byte-identity oracle)
  tools/compare-sales.mjs web-vs-desktop output comparison (pattern for other lanes)
  tools/ui-check/         headless Chromium (Playwright in docker) walk-throughs + screenshots
  Dockerfile, docker-compose.yml (port 8108), .env (SCHETI_DB connection string — never print it)
```

## 1. The engine is NOT rewritten

`server/Domain/**` is the desktop code, copied verbatim. Only these changes were made
(and must stay the ONLY kind of change):

| Change | Why |
|---|---|
| `AppState`, `PurchaseAppState`, `ProtocolAppState`, `ForeignAppState`: per-run fields now read/write `SessionContext.Current` (one `SessionSet` per workspace). Client lists belong to the signed-in user (`Tenants.Current`, see §2a). `EnsureLoaded()` re-resolves the workspace's active client. | many tabs, many users, one process |
| `MessageBox.Show` → `Domain/Shims/WinFormsShim.cs` turns each box into a **notice** returned with the HTTP response. Only OK boxes are allowed — a Yes/No needs an API round trip. | importers report through message boxes |
| Excel cell → text goes through `CellText.Of` ("G15" for doubles = .NET Framework formatting). | .NET Core prints doubles differently |
| The 5 BMScety writers use `AppendCrlf` instead of `AppendLine`. | Linux newline is `\n` |
| Repositories (`Domain/DB/*`) talk to PostgreSQL via `Db.Open()` (Npgsql). Same tables, `@param` markers, `RETURNING Id`, identity columns. | user requirement: Postgres |
| `CheckpointStore` stores the same text blob in table `SalesCheckpoints`. | no per-user disk |
| Grid column catalogs: `ColumnSpec` now carries `Kind` (Text/Check/Combo), `Format`, `Width`, `Options()` instead of a WinForms factory. | browser renders the grid |
| Types the desktop declared inside form files (`ExcelImportSource`, `SourceColumn`, …) live in `Domain/Shims/RemovedFormTypes.cs`. | forms are gone |

**Output must be byte-identical to the desktop.** Never re-implement a writer, never
format amounts yourself for the file, never "clean up" engine code. If a form contained
logic that decides what reaches the file (a numbering pass, a classification, a skip
rule), port that logic to `Web/<Module>/` *verbatim* (same order, same conditions,
same messages) — and say in a comment which form method it came from.

The host pins `CultureInfo.CurrentCulture` to bg-BG with Windows-equivalent date
patterns (see `Program.cs`); amounts in the file come out with a decimal **comma** — the
documented BMScety format. On THIS dev machine the Windows bg-BG culture has a user
override (".") so the net472 harness prints dots; `tools/compare-sales.mjs` normalises
that (purely numeric fields only). The Linux container is the reference.

## 2. Request pipeline (Web/Infrastructure)

* Every `/api/{module}/…` request runs under ONE global lock (`ApiPipeline`) — the engine
  is single-threaded by design. Don't add your own locking.
* Header `X-Workspace: <id>` (the browser keeps one id per tab per module in
  sessionStorage) → `Workspaces.Get(id, module)` → `SessionContext.Enter(ws.Sessions)` →
  `ModuleRegistry.Enter(module)` (your module's "enter" hook) → endpoint.
* `ctx.Workspace()` gives the `Workspace`: `Sessions`, `Rows` (stable int ids for row
  objects: `IdOf(row)`, `Find<T>(id)`, `FindMany<T>(ids)`, `Retain(live)`), `Undo`
  (`GridUndoStack`), and a bag (`Get/GetOrAdd/Set`) for module scratch state (e.g. an
  AI batch, an uploaded file token).
* Answer with `Reply.Ok(data)` — the browser receives `{ data, notices }`.
* Refuse with `throw new ApiException(message, title)` — shown as a warning dialog.
  Use the desktop's exact Bulgarian text for its MessageBoxes.
* Informational boxes the desktop showed after an action: `RequestNotices.Info/Warning(title, text)`.
* A desktop Yes/No question becomes either (a) a browser-side `ui.confirm` BEFORE the
  call (when the question needs no server data), or (b) a first call returning
  `{ needsConfirm: true, message }` and a second call with `confirm: true` (see
  `SalesEdit.Generate`, `SalesVat.SaveDictionary`).
* Files in: `Uploads.SaveAsync(IFormFile)` → `UploadedFile { Token, Path, FileName }` —
  importers take `Path`. Two-step flows keep the `Token` (`Uploads.Require(token)`).
* Files out: return `{ fileName, mime, base64 }` and the browser calls `downloadFile`.
  BMScety text: `Formats.Cp1251.GetBytes(content)`. XLSX: `XlsxWriter.Sheet(...)`.
  BIFF8 .xls (Microinvest): the engine's own writer to a MemoryStream.
* `Formats`: `BG` culture, `Date()` dd.MM.yyyy, `IsoDate()/ParseIsoDate()` for
  `<input type=date>`, `Hex(r,g,b)`, `DownloadName(...)`.

## 2a. Accounts and per-user data (added after the module ports)

* The pipeline resolves the signed-in user first (session cookie → `AuthSessions.Resolve`,
  `ctx.CurrentUser()`). No session → 401; `/api/admin` → admins only; a module the
  user may only browse (`Access.CanUse`) → GETs answer, every other method is refused
  with 403 „Само преглед". Modules need no code for any of this.
* **Exception — visitors (since session 4):** the AI Accounting modules (`ai-sales`,
  `ai-purchases`, `ai-protocols`, `microinvest` — `ModuleGroups.OpenToVisitors`)
  also serve a request WITHOUT a session (the tools, `ModuleGroups.Tools` =
  `diary-compare`, did so from 2026-11-15 to 2026-11-17; then any account, free;
  since 2026-11-18 the paid access like the converters — `ModuleGroups.IsPaid`), as a visitor (`Web/Infrastructure/Guests.cs`): `scheti_guest` cookie,
  workspace keyed `g:<visitor>:…` (`ws.IsGuest`, `ws.GuestId`), per-address limits,
  **no `Tenants.Enter`** — so `Db.Open()` throws for a visitor — and no archive copy.
  Rules for AI-lane code:
  * never open the database on a path a visitor can reach — or route it like
    `AiProtocols/AiProtocolSettingsSource.cs` does (account → its table; visitor →
    `Guests.Get/Set`, in memory);
  * keep per-tab state in the workspace bag, as before — it works for both;
  * a browser that shows an account sends `X-Expect-Session: 1`; the pipeline then
    answers 401 instead of falling back to a visitor workspace.
  `Workspaces.AdoptGuest` moves a visitor's tabs to the account at sign-in.
* **Every user has an own PostgreSQL schema** (`t_<user id>`). `Db.Open()` sets the
  connection's `search_path` to the current request's user (`Tenants.Current`), so the
  repositories' unqualified SQL lands in that user's tables. Consequences:
  * never open a connection outside `Db.Open()` / `Db.OpenIn(schema)`;
  * never keep **process-wide** state about data — a `static bool _initialized` meant
    "this user's tables exist" for whoever came first. Use `Db.IsReady(what)` /
    `Db.MarkReady(what)` (per schema) or the user's `TenantScope`;
  * client lists: `XAppState.Clients` already resolves to the user's list; a lazy
    load flag lives on `TenantScope` (`SalesLoaded`, `PurchasesLoaded`, …).
* Workspaces are keyed by user + module + tab id.
* The account tables (`users`, `sessions`, `login_links`, `activity`, `settings`) live in
  schema `core` (`Web/Auth/CoreDb.cs`).
* Activity log: the pipeline writes one line per import / generated file / settings
  change / refusal / module opened in a new tab (`ApiPipeline.Classify`). File names of
  generated files come from the `fileName` properties of what `Reply.Ok` returns.
* „Моите конвертирания": the files of every successful `…/generate`, `…/convert` and
  `…/split` answer (any `{ fileName, mime, base64 }` in what `Reply.Ok` returns) are
  stored in the user's schema with module, active client and the tab's last imported
  file (`Web/Account/ConversionArchive.cs`). Return files in that shape and a new
  module is archived too.
* Tests sign in as throwaway accounts: `node --import ./tools/lib/auth-preload.mjs …` for
  node scripts, `tools/ui-check/auth-preload.mjs` (automatic in `run.ps1`) for Playwright.

## 3. Module registration

Create `server/Web/<Module>/<Module>Module.cs`:

```csharp
namespace SchetiSalesConvertor.Web
{
    public static partial class ModuleCatalog
    {
        static partial void RegisterPurchases()
        {
            ModuleRegistry.Register("purchases", PurchasesGrid.Ensure, app => app.MapPurchases());
        }
    }
}
```

Partial methods available: `RegisterPurchases, RegisterProtocols, RegisterForeign,
RegisterAiSales, RegisterAiPurchases, RegisterAiProtocols, RegisterMicroinvest,
RegisterDiaryCompare`.
URL module keys: `purchases`, `protocols`, `foreign`, `ai-sales`, `ai-purchases`,
`ai-protocols`, `microinvest`, `diary-compare`. A NEW module also needs its key in
`ModuleGroups` (`Web/Auth/Access.cs` — `Converters`, `Ai` or `Tools`, which decides
account / visitor access: `Ai` free and open to visitors, `Converters` and `Tools`
the paid access) and in `client/src/lib/auth.ts` (`apiModuleOfPath`, and
`TOOL_MODULES` for a tool). The client routes already exist in `App.tsx`
(`/purchases`, `/protocols`, `/foreign`, `/ai/sales`, `/ai/purchases`,
`/ai/foreign-purchases`, `/ai/protocols`, `/ai/microinvest`) and lazily import
`src/modules/<module>/<Page>.tsx` — replace the placeholder file, keep its default export.

The "enter" hook = what the desktop did when the window opened: e.g.
`PurchaseAppState.EnsureLoaded()` (lazy schema + client list, and a default active
client for a fresh workspace).

## 4. Grid modules (sales, purchases, protocols, foreign)

Server — mirror `Web/Sales`:
* **State** (`SalesGrid.State`): clients, active client, the toolbar's option lists, the
  visible column list (`ColumnDtos`) and every row (`Rows`), plus a `summary` (row
  count, invalid count, holding-area count, undo count…). Column visibility/order comes
  from the module's catalog exactly as its form's RebuildGridColumns built it.
* **Row DTO** (`GridRowDto`): `v` display values per visible column (strings; booleans
  for check columns), `k` numeric sort keys for typed columns, `s` the search blob
  (`GridValues.SearchBlob` = every string property, lower-cased — the desktop search),
  `inv` invalid column keys (port the form's IsCellInvalid verbatim), `tint` (row band
  colour) and `x` extras.
* **Edits** (`SalesEdit.ApplyCells`): the browser sends `{ op, label, locks, writes:[{id,key,value}] }`.
  For each write: `GridClipboard.ApplyCell(row, key, value, columnReadOnly, result, policy)`
  with the module's `IGridCellWriter` (e.g. `PurchaseCellWriter` if the module has one;
  check the form's EditPolicy) and its padlock predicate. Bulk ops (paste/fill/clear/cut)
  take `AutoCheckpoint` first ONLY in sales (checkpoints are sales-only in the desktop);
  push one undo step; answer with the touched rows + `result.Describe()`.
* **Undo**: `ws.Undo.Pop()` → `GridClipboard.ApplyUndo` (padlocks deliberately not consulted).
  Clear `ws.Undo` whenever the row collection is replaced (import, restore).
* **Mass setters**: scope `all` | `shown` (filter/search active → the visible ids) |
  `selected`. Port each setter's handler body verbatim.
* Filtering, sorting and the search box run in the browser on the row DTOs.

Client — mirror `src/modules/sales/SalesPage.tsx`:
* `useRowStore()` (replace / merge by id / remove) + `useGridView(rows, columns)`
  (debounced search, column filters, sort, `narrowed`, `viewRows`).
* `<DataGrid ref columns rows={gv.viewRows} allRows view onViewChange locks cellBackground onEdit onSelectionChange storageKey widthFor emptyText />`
  — it already does: range selection (drag, shift, ctrl, row header, Ctrl+A), keyboard
  navigation, typing/F2 editing (text input, combo dropdown, checkbox toggle), Delete,
  Ctrl+C/X/V (Excel TSV, tiling, one-value-fills-selection), Ctrl+D/R, header sort,
  funnel filters, column resize (persisted per `storageKey`). `gridRef.current.selectedRowIds()`.
* Page-level keys as in sales: F1 shortcuts, Ctrl+F search, F5 refresh, Ctrl+Shift+L
  clear filters, Ctrl+Z undo (Ctrl+S checkpoints is sales-only).
* Layout: `.ws` → `.ws-head` (title + sub) → `.ribbon` of `.rgroup`s (label under each) →
  optional collapsible `.setters` row of `.setter` frames → `.ws-banner`s → `.ws-grid` →
  `.statusbar`. Dialogs use `Modal`. Confirmations of destructive actions use
  `ui.confirm({ …, danger: true, defaultNo: true })`.
* Read-only previews (ДДС дневник): build a `LedgerViewDto` server-side
  (`Web/Grid/LedgerView.cs`, see `SalesDialogs.DiaryPreview`) and show `LedgerDialog`.
* Dynamic import: implement `/dynamic/fields`, `/dynamic/inspect`, `/dynamic/import`,
  `/templates` (POST save {template, asNew}), `/templates/{id}` (DELETE) for your module
  and reuse `<DynamicImportDialog module="purchases" …/>` unchanged. Templates live in
  each module's own repository (`PurchaseRepository.LoadAllTemplates` …).
* Column profile dialog: `ColumnSettingsDialog` takes a `module` prop; implement
  `/client/columns` (GET), `/client/columns/from/{id}` (GET), `/client/columns` (PUT)
  if the module's form had a column-settings dialog.

## 5. Stateless lanes (AI Accounting, Microinvest)

No DB, no AppState (except the AI протоколи settings store). Keep the parsed batch in
the workspace bag (`ws.Set("aisales.batch", batch)`), mirror the launcher's gating
(Провери unlocks the rest; a new file re-locks), and render the review/fix editors with
`DataGrid` (master grid `rowSelect` + editable detail grid).

## 5a. An engine from another app: „Сравнение на дневници"

`server/Domain/DiaryCompare` is not desktop-converter code: it began as the engine of
the user's standalone .NET 9 app „Сравнение на дневници" (`DiaryCompare.Core`), copied
unchanged under a small header (implicit usings + `#nullable enable`, which this
project's settings lack). **Since 2026-11-17 it is developed here only** (the НАП side
became NAP's „Справка за обявени продажби…“ report; web only): edit it
here; `tools/DiaryCompareVerify` (sync / verify against the original) is retired.
The web layer is `Web/DiaryCompare` (state in the workspace bag, no DB) and
`client/src/modules/diary-compare` (own palette tokens, own virtual table).
Details: [`DIARY_COMPARE.md`](DIARY_COMPARE.md).

## 6. UI rules

* Bulgarian UI text, taken from the desktop's designer files and message boxes.
* Clean, professional; colours from `client/src/styles/theme.css` tokens only.
  **No purple, magenta or indigo** anywhere (module accents: sales blue, purchases green,
  protocols amber, foreign teal, AI slate).
* Desktop tints map to tokens: invalid → `inv`/`--grid-invalid`, ДДС-from-ЕИК → `--grid-vat`,
  folder 0 → `--grid-folder0`, problem rows → `--danger-soft`, duplicates → `--warn-soft`.
* Dates and times in a box: `DateInput` / `TimeInput` (`components/DateInput.tsx`, 2026-12-07) —
  dd.mm.yyyy and 24 hours whatever the browser's language, the value ISO (`yyyy-mm-dd`, `''` for none)
  / `HH:mm`. Never `<input type="date">`, `type="time"` or `datetime-local`: they show the browser's
  format (12/07/2026, 05:00 AM).
* Don't modify shared files (`components/**`, `lib/**`, `modules/shared/**`,
  `Web/Infrastructure/**`, `Web/Grid/**`, `Domain/Shims/**`) unless something there is
  actually broken; if you must, keep the change minimal and backwards compatible and
  report it.

## 7. Build, run, verify

* Server: `cd server; dotnet build` (zero errors). Run: `.\dev-run.ps1 -Port <n>` (reads
  `.env`; falls back to the main checkout's). Pick your own port.
* Client: `.\client-tool.ps1 typecheck` (tsc inside docker — host npm can't reach the
  registry). `.\tools\ui-build.ps1` builds and copies into `server\wwwroot`.
* UI walk-through: write `tools/ui-check/<module>.mjs` (see `sales.mjs`), run
  `.\tools\ui-check\run.ps1 <module>.mjs -Base http://host.docker.internal:<port>`,
  then look at the PNGs in `tools/ui-check/shots/`.
* Byte identity: add `tools/RefHarness/Lanes/<Module>Lane.cs` with
  `public static int? TryRun(string[] args)` (return null when `args[0]` isn't your lane)
  that runs the ORIGINAL engine path for your lane and writes the file; then a
  `tools/compare-<module>.mjs` like `compare-sales.mjs`. Rebuild the harness with
  `cd tools/RefHarness; dotnet build -c Release`. Sample inputs are in the repo root
  folders (`VBA Purchases/`, `AI Accounting/`, `Ai to Microinvest/`, `New template/`,
  `../sales test Files/`…).
* Never print or log the contents of `.env`.
