using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExcelDataReader;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Purchases
{
    public sealed class PurchaseVatLookupInput
    {
        public string OriginalVat { get; set; }
        public string FinalVat { get; set; }
        public bool Manually { get; set; }
        public string CounterpartyName { get; set; }
    }

    public sealed class PurchaseVatEntryDto
    {
        public long Id { get; set; }
        public string VatSearch { get; set; }
        public string VatSubstitute { get; set; }
        public string CounterpartyName { get; set; }
    }

    public sealed class PurchaseVatRowsRequest { public List<PurchaseVatLookupInput> Rows { get; set; } }
    public sealed class PurchaseVatDictRequest { public List<PurchaseVatEntryDto> Entries { get; set; } public bool Dedupe { get; set; } }

    // PurchaseVatManagementForm — the purchases „ДДС № речник" over
    // PurchaseClient.VatSubstitutions (table PurchaseVatSubstitutions):
    //   Tab 1 „Приложи към таблицата"     — vlookup over the loaded rows by
    //                                       distinct ДДС №, editable „Краен ДДС №";
    //   Tab 2 „Управление на речник"      — CRUD + Excel шаблон / импорт / експорт;
    //   Tab 3 „Прехвърляне между клиенти" — upsert another purchases client's
    //                                       entries into this one.
    // Counterparties on this side are SUPPLIERS — „Доставчик", not „Контрагент".
    public static class PurchasesVat
    {
        private const string Title = "ДДС № Речник (Разходи)";

        private static readonly string[] TemplateHeaders =
        {
            "ДДС № за търсене", "ДДС № заместител", "Доставчик (опц.)"
        };

        private static PurchaseClient RequireClient()
        {
            var c = PurchaseAppState.ActiveClient;
            if (c == null) throw new ApiException("Няма избран клиент.");
            return c;
        }

        // Blank keys are filtered out — an empty VatSearch would otherwise match
        // every blank-VAT row in the grid (BuildLookupDictionary).
        private static Dictionary<string, string> LookupDictionary(PurchaseClient client)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (client?.VatSubstitutions == null) return map;
            foreach (var s in client.VatSubstitutions)
            {
                string k = (s.VatSearch ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(k)) continue;
                map[k] = (s.VatSubstitute ?? string.Empty).Trim();
            }
            return map;
        }

        private sealed class LookupRow
        {
            public string OriginalVat;
            public int RowCount;
            public string CounterpartyName;
            public string ProposedVat;
            public string FinalVat;
            public bool Matched;
            public List<PurchaseRow> SourceRows = new List<PurchaseRow>();
        }

        // Group the loaded rows by trimmed ДДС № (case-insensitive) and run the
        // vlookup (BuildLookupRows). Blank-VAT groups are surfaced too.
        private static List<LookupRow> BuildLookupRows()
        {
            var result = new List<LookupRow>();
            var data = PurchaseAppState.CurrentData;
            if (data == null) return result;

            var dict = LookupDictionary(PurchaseAppState.ActiveClient);
            var groups = new Dictionary<string, LookupRow>(StringComparer.OrdinalIgnoreCase);

            foreach (var pr in data.Items)
            {
                string key = (pr.CounterpartyVAT ?? string.Empty).Trim();

                LookupRow row;
                if (!groups.TryGetValue(key, out row))
                {
                    row = new LookupRow { OriginalVat = key, CounterpartyName = pr.CounterpartyName };
                    string substitute;
                    if (dict.TryGetValue(key, out substitute))
                    {
                        // Hit: propose the substitute and start Final from it.
                        row.ProposedVat = substitute;
                        row.Matched = true;
                        row.FinalVat = substitute;
                    }
                    else
                    {
                        // Miss: blank proposal, Final falls back to the original
                        // so Apply preserves what the row already had.
                        row.ProposedVat = string.Empty;
                        row.Matched = false;
                        row.FinalVat = key;
                    }
                    groups[key] = row;
                    result.Add(row);
                }

                row.RowCount++;
                row.SourceRows.Add(pr);
            }
            return result;
        }

        private static List<PurchaseVatEntryDto> Entries(PurchaseClient c)
        {
            return (c?.VatSubstitutions ?? new System.ComponentModel.BindingList<VatSubstitution>())
                .Select(s => new PurchaseVatEntryDto { Id = s.Id, VatSearch = s.VatSearch, VatSubstitute = s.VatSubstitute, CounterpartyName = s.CounterpartyName })
                .ToList();
        }

        public static object State()
        {
            var active = PurchaseAppState.ActiveClient;
            var lookup = BuildLookupRows();
            return new
            {
                client = active?.Name,
                lookup = lookup.Select(r => new
                {
                    originalVat = r.OriginalVat,
                    rowCount = r.RowCount,
                    counterpartyName = r.CounterpartyName ?? "",
                    proposedVat = r.ProposedVat,
                    finalVat = r.FinalVat,
                    matchedFromDictionary = r.Matched,
                }).ToList(),
                dictionary = Entries(active),
                // Sources are the other PURCHASES clients.
                sources = PurchaseAppState.Clients.Where(c => active == null || c.Id != active.Id)
                                                  .Select(c => new { id = c.Id, name = c.Name, count = c.VatSubstitutions?.Count ?? 0 })
                                                  .ToList(),
            };
        }

        // Upsert by trimmed, case-insensitive VatSearch. True when appended.
        private static bool Upsert(PurchaseClient client, string search, string substitute, string counterparty)
        {
            foreach (var s in client.VatSubstitutions)
            {
                if (string.Equals((s.VatSearch ?? "").Trim(), search, StringComparison.OrdinalIgnoreCase))
                {
                    s.VatSubstitute = substitute;
                    if (!string.IsNullOrWhiteSpace(counterparty)) s.CounterpartyName = counterparty;
                    return false;
                }
            }
            client.VatSubstitutions.Add(new VatSubstitution(search, substitute, counterparty ?? ""));
            return true;
        }

        private static void SaveClient(PurchaseClient client)
        {
            try { PurchaseRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }
        }

        // ===== Tab 1 =====

        // „Приложи" (btnApplyToGrid_Click). The browser sends each group's
        // final value; the groups are rebuilt here from the live rows.
        public static object Apply(Workspace ws, List<PurchaseVatLookupInput> inputs)
        {
            var finals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in inputs ?? new List<PurchaseVatLookupInput>())
            {
                string k = (i.OriginalVat ?? "").Trim();
                if (!finals.ContainsKey(k)) finals[k] = i.FinalVat;
            }

            int rowsWritten = 0, distinctTouched = 0;
            var touched = new List<PurchaseRow>();

            foreach (var lr in BuildLookupRows())
            {
                string final;
                if (!finals.TryGetValue(lr.OriginalVat, out final)) continue;
                string newVat = (final ?? string.Empty).Trim();

                // The dictionary may only enrich or correct a ДДС №, never
                // destroy one: a blank Final over a non-blank original is skipped.
                if (string.IsNullOrEmpty(newVat) && !string.IsNullOrEmpty(lr.OriginalVat)) continue;
                if (string.Equals(newVat, lr.OriginalVat, StringComparison.Ordinal)) continue;

                distinctTouched++;
                foreach (var pr in lr.SourceRows)
                {
                    pr.CounterpartyVAT = newVat;
                    rowsWritten++;
                    touched.Add(pr);
                }
            }

            if (rowsWritten == 0)
            {
                RequestNotices.Info(Title, "Няма промени за прилагане.");
                return new { applied = 0, state = State() };
            }

            RequestNotices.Info(Title,
                "Приложени " + distinctTouched + " уникални ДДС номера към " + rowsWritten + " ред(а) в таблицата.");
            var reply = PurchasesEdit.RowsReply(ws, touched);
            return new { applied = rowsWritten, rows = reply["rows"], summary = reply["summary"], state = State() };
        }

        // „Запиши ръчните в речника" (btnAddManualToDict_Click) — to be clicked
        // BEFORE „Приложи": afterwards the key the user meant is gone.
        public static object AddManual(List<PurchaseVatLookupInput> rows)
        {
            var client = RequireClient();
            int added = 0, updated = 0;

            foreach (var lr in rows ?? new List<PurchaseVatLookupInput>())
            {
                if (!lr.Manually) continue;
                string key = (lr.OriginalVat ?? "").Trim();
                string val = (lr.FinalVat ?? "").Trim();
                if (key.Length == 0 || val.Length == 0) continue;

                if (Upsert(client, key, val, lr.CounterpartyName)) added++;
                else updated++;
            }

            if (added + updated == 0)
            {
                RequestNotices.Info(Title, "Няма ръчно редактирани редове за записване.");
                return State();
            }

            SaveClient(client);
            RequestNotices.Info(Title, "Добавени: " + added + " / Обновени: " + updated + " / Записани в базата.");
            return State();
        }

        // ===== Tab 2 =====

        // „Запази" (btnSaveDict_Click) with the pre-flight duplicate scan: the
        // table has UNIQUE (ClientId, VatSearch). dedupe = the user said Yes.
        public static object SaveDictionary(List<PurchaseVatEntryDto> entries, bool dedupe)
        {
            var client = RequireClient();
            var list = (entries ?? new List<PurchaseVatEntryDto>())
                .Select(e => new VatSubstitution(e.VatSearch ?? "", e.VatSubstitute ?? "", e.CounterpartyName ?? "") { Id = e.Id })
                .ToList();

            var byKey = new Dictionary<string, List<VatSubstitution>>(StringComparer.OrdinalIgnoreCase);
            var keyOrder = new List<string>();
            foreach (var s in list)
            {
                string k = (s.VatSearch ?? "").Trim();
                if (k.Length == 0) continue;
                List<VatSubstitution> bucket;
                if (!byKey.TryGetValue(k, out bucket)) { bucket = new List<VatSubstitution>(); byKey[k] = bucket; keyOrder.Add(k); }
                bucket.Add(s);
            }

            var dupes = keyOrder.Where(k => byKey[k].Count > 1).ToList();
            if (dupes.Count > 0)
            {
                if (!dedupe)
                    return new
                    {
                        needsConfirm = true,
                        title = "Дубликати",
                        message = "Открити дубликати: " + string.Join(", ", dupes) + ".\n\n" +
                                  "Да запазя с upsert по ключ? Последната стойност печели.",
                    };

                // Collapse each duplicate group to its LAST occurrence.
                foreach (var key in dupes)
                {
                    var bucket = byKey[key];
                    for (int i = 0; i < bucket.Count - 1; i++) list.Remove(bucket[i]);
                }
            }

            var subs = client.VatSubstitutions;
            subs.RaiseListChangedEvents = false;
            try
            {
                subs.Clear();
                foreach (var s in list) subs.Add(s);
            }
            finally
            {
                subs.RaiseListChangedEvents = true;
                subs.ResetBindings();
            }

            SaveClient(client);
            RequestNotices.Info(Title, "Речникът е записан.");
            return State();
        }

        private static string Cell(System.Data.DataRow r, int idx)
        {
            if (idx < 0 || idx >= r.ItemArray.Length) return "";
            var v = CellText.Of(r[idx]);
            return v == null ? "" : v.Trim();
        }

        // „Импорт" (btnImport_Click) — header on row 1, A/B/C = търсене /
        // заместител / доставчик; upsert, then auto-persist.
        public static object ImportDictionary(UploadedFile file)
        {
            var client = RequireClient();
            int added = 0, updated = 0, skipped = 0;

            try
            {
                using (var stream = File.Open(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var table = reader.AsDataSet().Tables[0];
                    for (int i = 1; i < table.Rows.Count; i++)
                    {
                        var r = table.Rows[i];
                        string search = Cell(r, 0);
                        string substitute = Cell(r, 1);
                        string name = Cell(r, 2);

                        if (search.Length == 0 || substitute.Length == 0) { skipped++; continue; }

                        if (Upsert(client, search, substitute, name)) added++;
                        else updated++;
                    }
                }
            }
            catch (IOException)
            {
                throw new ApiException("Файлът е отворен в друго приложение. Затворете го и опитайте отново.",
                                       "Грешка при достъп до файла");
            }
            catch (ApiException) { throw; }
            catch (Exception ex)
            {
                throw new ApiException("Неуспешно четене: " + ex.Message, "Грешка");
            }

            SaveClient(client);
            RequestNotices.Info("Импорт",
                "Добавени: " + added + " / Обновени: " + updated + " / Пропуснати: " + skipped + " / Записани в базата.");
            return State();
        }

        // The desktop opened an unsaved Excel workbook (text-formatted columns,
        // bold light-blue header). The web build hands over the same sheet.
        public static object Template()
        {
            return FileReply("ДДС речник (разходи) - шаблон.xlsx", XlsxWriter.Sheet("Речник", TemplateHeaders, null));
        }

        public static object ExportDictionary()
        {
            var client = RequireClient();
            if (client.VatSubstitutions.Count == 0)
                throw new ApiException("Речникът е празен.", "Експорт");

            var rows = client.VatSubstitutions
                .Select(s => (IList<string>)new[] { s.VatSearch ?? "", s.VatSubstitute ?? "", s.CounterpartyName ?? "" });
            return FileReply("ДДС речник (разходи) - " + client.Name + ".xlsx", XlsxWriter.Sheet("Речник", TemplateHeaders, rows));
        }

        // „Експорт на липсващи" — every group the dictionary missed, column B
        // blank for the user to fill offline and feed back through Импорт.
        public static object ExportMissing()
        {
            var rows = new List<IList<string>>();
            foreach (var lr in BuildLookupRows())
            {
                if (lr.Matched) continue;
                if (string.IsNullOrWhiteSpace(lr.OriginalVat)) continue;
                rows.Add(new[] { lr.OriginalVat, "", lr.CounterpartyName ?? "" });
            }

            if (rows.Count == 0)
                throw new ApiException("Няма липсващи ДДС номера.", "Експорт на липсващи");

            return FileReply("ДДС речник (разходи) - липсващи.xlsx", XlsxWriter.Sheet("Липсващи", TemplateHeaders, rows));
        }

        private static object FileReply(string name, byte[] bytes)
        {
            return new { fileName = name, mime = XlsxWriter.Mime, base64 = Convert.ToBase64String(bytes) };
        }

        // ===== Tab 3 =====

        public static object SourcePreview(long sourceId)
        {
            var src = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            return new { entries = Entries(src) };
        }

        // „Прехвърли" (btnTransfer_Click) — the browser has confirmed.
        public static object Transfer(long sourceId)
        {
            var dst = RequireClient();
            var src = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null || src.VatSubstitutions.Count == 0)
                throw new ApiException("Източникът няма записи.", "Прехвърляне");

            int added = 0, updated = 0, skipped = 0;
            foreach (var s in src.VatSubstitutions.ToList())
            {
                string key = (s.VatSearch ?? "").Trim();
                string val = (s.VatSubstitute ?? "").Trim();
                if (key.Length == 0 || val.Length == 0) { skipped++; continue; }

                if (Upsert(dst, key, val, s.CounterpartyName)) added++;
                else updated++;
            }

            SaveClient(dst);
            RequestNotices.Info("Прехвърляне",
                "Добавени: " + added + " / Обновени: " + updated + " / Пропуснати: " + skipped + " / Записани в базата.");
            return State();
        }
    }
}
