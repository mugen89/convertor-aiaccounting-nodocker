using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExcelDataReader;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    public sealed class VatLookupInput
    {
        public string OriginalVat { get; set; }
        public string FinalVat { get; set; }
        public bool Manually { get; set; }
        public string CounterpartyName { get; set; }
    }

    public sealed class VatEntryDto
    {
        public long Id { get; set; }
        public string VatSearch { get; set; }
        public string VatSubstitute { get; set; }
        public string CounterpartyName { get; set; }
    }

    // VatManagementForm — the per-client „ДДС № Речник".
    //   Tab 1 „Приложи": the current grid's distinct ДДС numbers, each with the
    //         dictionary's proposed substitute; the user can override the final
    //         value, then apply it to every row carrying the original.
    //   Tab 2 „Речник": the dictionary itself — add / delete / save / import /
    //         export / blank template.
    //   Tab 3 „Прехвърляне": upsert another client's dictionary into this one.
    public static class SalesVat
    {
        private static readonly string[] Headers = { "ДДС № за търсене", "ДДС № заместител", "Контрагент (опц.)" };

        private static Dictionary<string, string> LookupDictionary(Client client)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var subs = client?.VatSubstitutions;
            if (subs == null) return map;
            foreach (var s in subs)
            {
                string k = (s.VatSearch ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(k)) continue;
                map[k] = (s.VatSubstitute ?? string.Empty).Trim();
            }
            return map;
        }

        public static List<object> LookupRows()
        {
            var result = new List<object>();
            if (AppState.CurrentData == null) return result;

            var dict = LookupDictionary(AppState.ActiveClient);
            var order = new List<string>();
            var groups = new Dictionary<string, (string name, int count, string proposed, bool matched)>(StringComparer.OrdinalIgnoreCase);

            foreach (var sc in AppState.CurrentData.Items)
            {
                string key = (sc.CounterpartyVAT ?? string.Empty).Trim();
                if (!groups.TryGetValue(key, out var g))
                {
                    string substitute;
                    bool matched = dict.TryGetValue(key, out substitute);
                    g = (sc.CounterpartyName, 0, matched ? substitute : string.Empty, matched);
                    order.Add(key);
                }
                g.count++;
                groups[key] = g;
            }

            foreach (var key in order)
            {
                var g = groups[key];
                result.Add(new
                {
                    originalVat = key,
                    rowCount = g.count,
                    counterpartyName = g.name ?? "",
                    proposedVat = g.proposed,
                    finalVat = g.matched ? g.proposed : key,
                    matchedFromDictionary = g.matched,
                });
            }
            return result;
        }

        private static List<VatEntryDto> Entries(Client c)
        {
            return (c?.VatSubstitutions ?? new System.ComponentModel.BindingList<VatSubstitution>())
                .Select(s => new VatEntryDto { Id = s.Id, VatSearch = s.VatSearch, VatSubstitute = s.VatSubstitute, CounterpartyName = s.CounterpartyName })
                .ToList();
        }

        public static object State()
        {
            var active = AppState.ActiveClient;
            return new
            {
                client = active?.Name,
                lookup = LookupRows(),
                dictionary = Entries(active),
                sources = AppState.Clients.Where(c => active == null || c.Id != active.Id)
                                          .Select(c => new { id = c.Id, name = c.Name, count = c.VatSubstitutions?.Count ?? 0 })
                                          .ToList(),
            };
        }

        // Tab 1 „Приложи към таблицата".
        public static object Apply(Workspace ws, List<VatLookupInput> rows)
        {
            if (AppState.CurrentData == null)
                throw new ApiException("Няма заредени данни.", "ДДС № Речник");

            int rowsWritten = 0, distinct = 0;
            var touched = new List<SourceContainer>();
            foreach (var lr in rows ?? new List<VatLookupInput>())
            {
                string original = (lr.OriginalVat ?? string.Empty).Trim();
                string newVat = (lr.FinalVat ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(newVat) && !string.IsNullOrEmpty(original)) continue;
                if (string.Equals(newVat, original, StringComparison.Ordinal)) continue;

                var hits = AppState.CurrentData.Items
                    .Where(sc => string.Equals((sc.CounterpartyVAT ?? string.Empty).Trim(), original, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (hits.Count == 0) continue;

                distinct++;
                foreach (var sc in hits)
                {
                    sc.CounterpartyVAT = newVat;
                    rowsWritten++;
                    touched.Add(sc);
                }
            }

            if (rowsWritten == 0)
            {
                RequestNotices.Info("ДДС № Речник", "Няма промени за прилагане.");
                return new { applied = 0, state = State() };
            }

            RequestNotices.Info("VAT Речник",
                $"Приложени {distinct} уникални ДДС номера към {rowsWritten} ред(а) в таблицата.");
            var reply = SalesEdit.RowsReply(ws, touched);
            return new { applied = rowsWritten, rows = reply["rows"], summary = reply["summary"], state = State() };
        }

        // Tab 1 „Добави ръчните в речника" — upsert by ДДС № за търсене.
        public static object AddManual(List<VatLookupInput> rows)
        {
            var client = AppState.ActiveClient;
            if (client == null) throw new ApiException("Няма избран клиент.");

            var manualRows = (rows ?? new List<VatLookupInput>())
                .Where(r => r.Manually && !string.IsNullOrWhiteSpace(r.OriginalVat) && !string.IsNullOrWhiteSpace(r.FinalVat))
                .ToList();
            if (manualRows.Count == 0)
                throw new ApiException("Няма ръчно редактирани редове за добавяне в речника.", "ДДС № Речник");

            int added = 0, updated = 0;
            foreach (var lr in manualRows)
            {
                string search = lr.OriginalVat.Trim();
                string substitute = lr.FinalVat.Trim();
                string name = (lr.CounterpartyName ?? string.Empty).Trim();
                var existing = client.VatSubstitutions.FirstOrDefault(s =>
                    string.Equals((s.VatSearch ?? string.Empty).Trim(), search, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.VatSubstitute = substitute;
                    if (!string.IsNullOrEmpty(name)) existing.CounterpartyName = name;
                    updated++;
                }
                else
                {
                    client.VatSubstitutions.Add(new VatSubstitution(search, substitute, name));
                    added++;
                }
            }

            ClientRepository.Save(client);
            RequestNotices.Info("Добавяне в речника", $"Добавени: {added}\nОбновени: {updated}\n\nЗаписани в базата.");
            return State();
        }

        // Tab 2 „Запази". Duplicate search keys are collapsed (last one wins)
        // only after the browser has asked — that confirmation is dedupe=true.
        public static object SaveDictionary(List<VatEntryDto> entries, bool dedupe)
        {
            var client = AppState.ActiveClient;
            if (client == null) throw new ApiException("Няма избран клиент.");

            var list = (entries ?? new List<VatEntryDto>())
                .Select(e => new VatSubstitution(e.VatSearch ?? "", e.VatSubstitute ?? "", e.CounterpartyName ?? "") { Id = e.Id })
                .ToList();

            var dupeGroups = list
                .Where(s => !string.IsNullOrWhiteSpace(s.VatSearch))
                .GroupBy(s => s.VatSearch.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToList();
            if (dupeGroups.Count > 0)
            {
                if (!dedupe)
                    return new
                    {
                        needsConfirm = true,
                        message = "Открити дубликати в „ДДС № за търсене“: " + string.Join(", ", dupeGroups.Select(g => g.Key)) +
                                  "\n\nДа запазя с upsert по ключ? Последната стойност печели."
                    };
                foreach (var g in dupeGroups)
                {
                    var members = g.ToList();
                    for (int i = 0; i < members.Count - 1; i++) list.Remove(members[i]);
                }
            }

            client.VatSubstitutions.RaiseListChangedEvents = false;
            client.VatSubstitutions.Clear();
            foreach (var s in list) client.VatSubstitutions.Add(s);
            client.VatSubstitutions.RaiseListChangedEvents = true;

            try { ClientRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис в базата: " + ex.Message, "Грешка"); }

            RequestNotices.Info("VAT Речник", "Речникът е записан.");
            return State();
        }

        // Tab 2 „Импорт от Excel" — row 1 is the header, A/B/C = търсене /
        // заместител / контрагент; upsert by search key, then auto-save.
        public static object ImportDictionary(UploadedFile file)
        {
            var client = AppState.ActiveClient;
            if (client == null) throw new ApiException("Няма избран клиент.");

            int added = 0, updated = 0, skipped = 0;
            try
            {
                using (var stream = File.Open(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var table = reader.AsDataSet().Tables[0];
                    for (int i = 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        string search = (row.ItemArray.Length > 0 ? CellText.Of(row[0]) : null)?.Trim();
                        string substitute = (row.ItemArray.Length > 1 ? CellText.Of(row[1]) : null)?.Trim();
                        string name = (row.ItemArray.Length > 2 ? CellText.Of(row[2]) : null)?.Trim() ?? "";

                        if (string.IsNullOrEmpty(search) || string.IsNullOrEmpty(substitute)) { skipped++; continue; }

                        var existing = client.VatSubstitutions.FirstOrDefault(s =>
                            string.Equals((s.VatSearch ?? "").Trim(), search, StringComparison.OrdinalIgnoreCase));
                        if (existing != null)
                        {
                            existing.VatSubstitute = substitute;
                            if (!string.IsNullOrEmpty(name)) existing.CounterpartyName = name;
                            updated++;
                        }
                        else
                        {
                            client.VatSubstitutions.Add(new VatSubstitution(search, substitute, name));
                            added++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new ApiException("Грешка при четене: " + ex.Message, "Грешка");
            }

            string tail = "Няма промени за запис.";
            if (added > 0 || updated > 0)
            {
                try { ClientRepository.Save(client); tail = "Записани в базата."; }
                catch (Exception ex) { tail = "Грешка при запис в базата: " + ex.Message + "\nНатисни „Запази“ за повторен опит."; }
            }
            RequestNotices.Info("Импорт", $"Добавени: {added}\nОбновени: {updated}\nПропуснати: {skipped}\n\n{tail}");
            return State();
        }

        public static object Transfer(long sourceId)
        {
            var src = AppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            var dst = AppState.ActiveClient;
            if (src == null || dst == null) throw new ApiException("Клиентът не е намерен.");
            if (src.VatSubstitutions == null || src.VatSubstitutions.Count == 0)
                throw new ApiException("Източникът няма записи.", "Прехвърляне");

            int added = 0, updated = 0, skipped = 0;
            foreach (var s in src.VatSubstitutions)
            {
                string search = (s.VatSearch ?? "").Trim();
                string substitute = (s.VatSubstitute ?? "").Trim();
                if (string.IsNullOrEmpty(search) || string.IsNullOrEmpty(substitute)) { skipped++; continue; }

                var existing = dst.VatSubstitutions.FirstOrDefault(d =>
                    string.Equals((d.VatSearch ?? "").Trim(), search, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.VatSubstitute = substitute;
                    if (!string.IsNullOrEmpty(s.CounterpartyName)) existing.CounterpartyName = s.CounterpartyName;
                    updated++;
                }
                else
                {
                    dst.VatSubstitutions.Add(new VatSubstitution(search, substitute, s.CounterpartyName ?? ""));
                    added++;
                }
            }

            try { ClientRepository.Save(dst); }
            catch (Exception ex) { throw new ApiException("Грешка при запис в базата: " + ex.Message, "Грешка"); }

            RequestNotices.Info("Прехвърляне",
                $"Прехвърлени от „{src.Name}“:\nДобавени: {added}\nОбновени: {updated}\nПропуснати: {skipped}\n\nЗаписани в базата.");
            return State();
        }

        public static object SourcePreview(long sourceId)
        {
            var src = AppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            return new { entries = Entries(src) };
        }

        // ===== the Excel buttons =====

        public static object ExportDictionary()
        {
            var client = AppState.ActiveClient;
            if (client?.VatSubstitutions == null || client.VatSubstitutions.Count == 0)
                throw new ApiException("Речникът е празен — няма какво да се експортира.", "ДДС № Речник");
            var rows = client.VatSubstitutions.Select(s => (IList<string>)new[] { s.VatSearch ?? "", s.VatSubstitute ?? "", s.CounterpartyName ?? "" });
            return FileReply("ДДС речник - " + client.Name + ".xlsx", XlsxWriter.Sheet("Речник", Headers, rows));
        }

        public static object Template()
        {
            return FileReply("ДДС речник - шаблон.xlsx", XlsxWriter.Sheet("Речник", Headers, null));
        }

        public static object ExportMissing(List<VatLookupInput> rows)
        {
            var missing = LookupRows().Cast<dynamic>().ToList();
            var list = new List<IList<string>>();
            foreach (var r in missing)
            {
                if ((bool)r.matchedFromDictionary) continue;
                string vat = (string)r.originalVat;
                if (string.IsNullOrWhiteSpace(vat)) continue;
                list.Add(new[] { vat, "", (string)r.counterpartyName ?? "" });
            }
            if (list.Count == 0)
                throw new ApiException("Няма липсващи ДДС номера — всички текущи стойности вече са в речника.", "ДДС № Речник");
            return FileReply("ДДС речник - липсващи.xlsx", XlsxWriter.Sheet("Липсващи", Headers, list));
        }

        private static object FileReply(string name, byte[] bytes)
        {
            return new { fileName = name, mime = XlsxWriter.Mime, base64 = Convert.ToBase64String(bytes) };
        }
    }
}
