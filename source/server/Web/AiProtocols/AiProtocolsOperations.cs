using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    public sealed class OperationsSaveRequest
    {
        public AiProtocolSettingsDto Settings { get; set; }
        public List<AiProtocolRuleDto> Rules { get; set; }
    }

    // „Операции по дневници" (desktop AiProtocolOperationsForm). The editor
    // works on a COPY in the browser; ОК sends it here, where btnOk_Click's
    // checks run again, the list replaces the settings' rules, the settings are
    // saved (btnOperations_Click → AiProtocolSettingsStore.Save) and a tested
    // batch is re-validated.
    internal static class AiProtocolsOperations
    {
        public const string Caption = "Операции по дневници — Счетоводство Плюс Протоколи";
        public const string NoPok = "— (без дн. покупки)";
        public const int CodeMaxLength = 10;

        // UsedPairs — how many протоколи of the open file use each (L, S) pair.
        // Only when the launcher would have handed the editor its batch
        // (`_tested ? _batch : null`); null hides the column and the
        // „Добави липсващите" button, as on the desktop.
        public static object Usage(Workspace ws)
        {
            var w = AiProtocolWork.Of(ws);
            Dictionary<string, int> used = null;
            if (w.Tested && w.Batch != null)
            {
                used = new Dictionary<string, int>();
                foreach (var r in w.Batch.Rows)
                {
                    if (!r.Included || !r.Prod.Present) continue;
                    string key = AiProtocolOperationRule.KeyOf(r.Pok.Present ? r.Pok.CellsText : "", r.Prod.CellsText);
                    int n;
                    used.TryGetValue(key, out n);
                    used[key] = n + 1;
                }
            }
            return new
            {
                used,
                noPok = NoPok,
                pokCells = AiProtocolValidator.PokCellKeys.ToList(),
                prodCells = AiProtocolValidator.ProdCellKeys.ToList(),
                nameMaxLength = AiProtocolOperationRule.NameMaxLength,
                codeMaxLength = CodeMaxLength,
            };
        }

        public static object Save(Workspace ws, AiProtocolSettingsDto dto, List<AiProtocolRuleDto> rules)
        {
            if (dto == null) throw new ApiException("Липсват настройките на изходния файл.");

            // btnOk_Click
            var keys = new HashSet<string>();
            var result = new List<AiProtocolRuleDto>();
            var list = rules ?? new List<AiProtocolRuleDto>();
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i] ?? new AiProtocolRuleDto();
                string pok = Cell(r.PokCells, true);
                string prod = Cell(r.ProdCells, false);
                if (prod.Length == 0)
                    throw new ApiException("Ред " + (i + 1) + ": изберете клетки в дневник продажби.", Caption);
                if (!keys.Add(AiProtocolOperationRule.KeyOf(pok, prod)))
                    throw new ApiException("Ред " + (i + 1) + ": комбинацията покупки „" + (pok.Length == 0 ? "—" : pok)
                        + "“ / продажби „" + prod + "“ вече е в таблицата.", Caption);
                result.Add(new AiProtocolRuleDto
                {
                    PokCells = pok,
                    ProdCells = prod,
                    OperationCode = Cap(Cell(r.OperationCode, false), CodeMaxLength),
                    NameSales = Cap(Cell(r.NameSales, false), AiProtocolOperationRule.NameMaxLength),
                    NamePurchases = Cap(Cell(r.NamePurchases, false), AiProtocolOperationRule.NameMaxLength),
                });
            }

            dto.OperationRules = result;
            var s = AiProtocolSettingsMap.Read(dto);
            AiProtocolSettingsSource.Save(ws.GuestId, s);

            var w = AiProtocolWork.Of(ws);
            if (w.Tested && w.Batch != null)
            {
                AiProtocolValidator.Validate(w.Batch, s);
                w.Status = AiProtocolsLauncher.BuildSummary(w.Batch, s);
            }
            return new { rules = result, work = AiProtocolsLauncher.Work(w) };
        }

        // Cell(row, col) — the „—" choice is no POK row; pipes cannot reach the file.
        private static string Cell(string v, bool pok)
        {
            v = v ?? "";
            if (pok && v == NoPok) return "";
            return v.Replace("|", "").Trim();
        }

        // The grid's MaxInputLength — a value never got longer than this.
        private static string Cap(string v, int max) => v.Length > max ? v.Substring(0, max) : v;
    }
}
