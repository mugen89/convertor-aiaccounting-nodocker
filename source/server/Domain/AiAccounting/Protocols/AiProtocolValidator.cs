using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SchetiSalesConvertor.AiAccounting.Protocols
{
    // Resolves every row into its two дневник rows and records what is wrong.
    //
    // ===== The rule the whole lane rests on =====
    // Columns L and S are AUTHORITATIVE: they say which ledger cells the row
    // fills. The amount columns only supply the numbers. A diary row holds a
    // base and/or a tax — a pair („10,11") or a single („9", „19") — so it can
    // never take more than TWO values. More than two in one block means the
    // OCR put the row in two treatments at once; that is a problem, not
    // something to guess around.
    //
    // Issues block the export; warnings are shown and do not.
    internal static class AiProtocolValidator
    {
        private static readonly CultureInfo Bg = new CultureInfo("bg-BG");

        // The cell combinations each ledger accepts, as (base cell, tax cell).
        //
        // ПОКУПКИ: к.9 alone is „ДО и данък без право на ДК" — one column for
        // both; к.10/11 пълен ДК; к.12/13 частичен ДК.
        private static readonly Dictionary<string, int[]> PokCombos = new Dictionary<string, int[]>
        {
            { "9",     new[] { 9, 0 } },
            { "10,11", new[] { 10, 11 } },
            { "12,13", new[] { 12, 13 } },
        };

        // ПРОДАЖБИ: the pairs and singles of дневник продажби (V3.0 numbering,
        // the index space OutputGenerator.ProdSlots writes). к.9 / к.10 are not
        // listed — they are the totals, filled by ProdSlots itself (and left
        // blank for к.22..25, which are outside them by law).
        private static readonly Dictionary<string, int[]> ProdCombos = new Dictionary<string, int[]>
        {
            { "11,12", new[] { 11, 12 } },   // 20%
            { "13,15", new[] { 13, 15 } },   // ВОП
            { "14,15", new[] { 14, 15 } },   // чл.82, ал.2-5
            { "16",    new[] { 0, 16 } },    // данък без основа
            { "17,18", new[] { 17, 18 } },   // 9%
            { "19",    new[] { 19, 0 } },
            { "20",    new[] { 20, 0 } },
            { "21",    new[] { 21, 0 } },
            { "22",    new[] { 22, 0 } },
            { "23",    new[] { 23, 0 } },
            { "24",    new[] { 24, 0 } },
            { "25",    new[] { 25, 0 } },
        };

        public static void Validate(AiProtocolBatch batch, AiProtocolSettings s)
        {
            if (batch == null) return;
            s = s ?? new AiProtocolSettings();

            foreach (var row in batch.Rows)
            {
                row.ClearResult();
                if (!row.Included) continue;
                ValidateRow(row, batch.Layout, s);
            }

            // Duplicate protocol numbers — Счетоводство+ keys the document on it.
            // Numbering after „Последен използван №" cannot repeat; col E is unused.
            if (!s.Sequential) FlagDuplicateNumbers(batch);

            AssignNumbers(batch, s);
        }

        // The rows the file will carry, in the order it carries them: included
        // and issue-free (the rest are skipped without burning a seq or a №),
        // by дата протокол when numbering sequentially with NumberByDate.
        public static List<AiProtocolRow> OutputOrder(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var rows = new List<AiProtocolRow>();
            foreach (var r in batch.Rows)
                if (r != null && r.Included && r.Issues.Count == 0) rows.Add(r);

            if (s != null && s.Sequential && s.NumberByDate)
            {
                // List.Sort is not stable — break ties on the file position.
                var pos = new Dictionary<AiProtocolRow, int>();
                for (int i = 0; i < rows.Count; i++) pos[rows[i]] = i;
                rows.Sort((a, b) =>
                {
                    int c = Nullable.Compare(a.ProtocolDate, b.ProtocolDate);
                    return c != 0 ? c : pos[a].CompareTo(pos[b]);
                });
            }
            return rows;
        }

        // Fills OutputNo on every row that will be written.
        private static void AssignNumbers(AiProtocolBatch batch, AiProtocolSettings s)
        {
            if (!s.Sequential)
            {
                foreach (var r in batch.Rows)
                    if (r.Included && r.Issues.Count == 0) r.OutputNo = NormalizedNo(r);
                return;
            }

            long last;
            long.TryParse(CoreParser.ExtractDigits(s.LastProtocolNo), out last);
            int n = 0;
            foreach (var r in OutputOrder(batch, s))
                r.OutputNo = FormatNo(last + (++n));
        }

        public static string FormatNo(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture)
                .PadLeft(SchetiSalesConvertor.Protocols.ProtocolClient.DocumentIdDigits, '0');
        }

        private static void FlagDuplicateNumbers(AiProtocolBatch batch)
        {
            var seen = new Dictionary<string, AiProtocolRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in batch.Rows)
            {
                if (!row.Included) continue;
                string no = NormalizedNo(row);
                if (no.Length == 0) continue;
                AiProtocolRow first;
                if (seen.TryGetValue(no, out first))
                {
                    row.Issue(AiProtocolField.ProtocolNo, "Дублиран № на протокол " + no + " (и на ред " + first.SourceRow + ").");
                    if (!first.BadFields.Contains(AiProtocolField.ProtocolNo))
                        first.Issue(AiProtocolField.ProtocolNo, "Дублиран № на протокол " + no + " (и на ред " + row.SourceRow + ").");
                }
                else seen[no] = row;
            }
        }

        // Row 1 field 3 — the same 10-digit floor the licensed module applies.
        public static string NormalizedNo(AiProtocolRow row)
        {
            return SchetiSalesConvertor.Protocols.ProtocolClient.NormalizeDocumentId(
                AiAccParse.Norm(row.ProtocolNo) ?? "");
        }

        private static void ValidateRow(AiProtocolRow row, AiProtocolLayout L, AiProtocolSettings s)
        {
            // ----- header fields -----
            if (!s.Sequential && AiAccParse.Norm(row.ProtocolNo) == null)
                row.Issue(AiProtocolField.ProtocolNo, "Липсва № на протокола.");

            row.ProtocolDate = AiAccParse.Date(row.RawProtocolDate);
            if (row.ProtocolDate == null)
                row.Issue(AiProtocolField.ProtocolDate, AiAccParse.Norm(row.RawProtocolDate) == null
                    ? "Липсва дата на протокола."
                    : "Невалидна дата на протокола: „" + row.RawProtocolDate + "“.");

            if (AiAccParse.Norm(row.Name) == null)
                row.Issue(AiProtocolField.Name, "Липсва контрагент.");

            if (row.Identifier == null)
            {
                row.Issue(AiProtocolField.Vat, "Липсва ЕИК / ДДС № на контрагента — въведете го в колона „ЕИК“.");
                row.BadFields.Add(AiProtocolField.Eik);
            }

            string code = AiAccParse.Norm(row.DocCode);
            if (code != null && !Regex.IsMatch(code, @"^\d{1,3}$"))
                row.Issue(AiProtocolField.DocCode, "Невалиден код на документ: „" + code + "“ (очаква се число, напр. 9).");
            else if (code == null && AiAccParse.Norm(s.DefaultDocCode) == null)
                row.Issue(AiProtocolField.DocCode, "Липсва код на документ.");

            if (AiAccParse.Norm(row.InvoiceNo) == null)
                row.Warn(AiProtocolField.InvoiceNo, "Липсва № на фактурата — коментарът (STTV) ще е празен.");

            row.InvoiceDate = AiAccParse.Date(row.RawInvoiceDate);
            if (row.InvoiceDate == null && AiAccParse.Norm(row.RawInvoiceDate) != null)
                row.Warn(AiProtocolField.InvoiceDate, "Невалидна дата на фактурата: „" + row.RawInvoiceDate + "“.");

            string noDiary = AiAccParse.Norm(row.NoDiary);
            if (noDiary != null && !IsNo(noDiary))
                row.Issue(AiProtocolField.NoDiary,
                    "Маркиран „без ДДС дневник“ („" + noDiary + "“) — протоколът винаги влиза в дневниците. " +
                    "Изчистете стойността или изключете реда.");

            ResolveAccountingDate(row, s);

            // ----- the two diaries -----
            // An absent diary is only reported on its own when resolving it
            // found nothing else wrong — otherwise the real cause is already listed.
            int before = row.Issues.Count;
            row.Pok = ResolveDiary(row, true, row.PokCells, row.PokRaw, L.PokAmounts, PokCombos,
                                   L.ColPokCells, "покупки");
            if (!row.Pok.Present && row.Issues.Count == before)
                row.Warn(AiProtocolField.PokCells, "Няма ред в дневник покупки — протоколът ще влезе само в дневник продажби.");

            before = row.Issues.Count;
            row.Prod = ResolveDiary(row, false, row.ProdCells, row.ProdRaw, L.ProdAmounts, ProdCombos,
                                    L.ColProdCells, "продажби");
            if (!row.Prod.Present && row.Issues.Count == before)
                row.Issue(AiProtocolField.ProdCells, "Няма ред в дневник продажби — протоколът начислява ДДС, колона "
                    + AiProtocolLayout.ColumnLetter(L.ColProdCells) + " е задължителна.");

            // Comparing the two ledgers only means something once each is sound.
            if (row.Issues.Count == 0)
            {
                CrossCheck(row, s);
                ResolveOperation(row, s);
            }
        }

        // „Операции по дневници" — VLOOKUP on the (L, S) pair. No match, or a
        // matched rule with a blank field, blocks the row: there is no default.
        private static void ResolveOperation(AiProtocolRow row, AiProtocolSettings s)
        {
            string pok = row.Pok.Present ? row.Pok.CellsText : "";
            string prod = row.Prod.CellsText;
            string key = AiProtocolOperationRule.KeyOf(pok, prod);

            AiProtocolOperationRule rule = null;
            if (s.OperationRules != null)
                foreach (var r in s.OperationRules)
                    if (r != null && r.Key == key) { rule = r; break; }

            string pair = "покупки " + (pok.Length == 0 ? "—" : pok) + " / продажби " + prod;
            if (rule == null)
            {
                row.Issue(AiProtocolField.Operation, "Няма операция за дневници " + pair
                    + " — добавете я в «Операции по дневници».");
                row.BadFields.Add(AiProtocolField.PokCells);
                row.BadFields.Add(AiProtocolField.ProdCells);
                return;
            }

            row.OperationCode = AiAccParse.Norm(rule.OperationCode);
            row.NameSales = AiAccParse.Norm(rule.NameSales);
            row.NamePurchases = AiAccParse.Norm(rule.NamePurchases);

            var missing = new List<string>();
            if (row.OperationCode == null) missing.Add("код операция");
            if (row.NameSales == null) missing.Add("име дн. продажби");
            if (row.NamePurchases == null && row.Pok.Present) missing.Add("име дн. покупки");
            if (missing.Count > 0)
                row.Issue(AiProtocolField.Operation, "Операцията за дневници " + pair + " няма "
                    + string.Join(", ", missing) + " — попълнете я в «Операции по дневници».");
        }

        // The cell combinations each ledger accepts — for the rule editor's pickers.
        public static IEnumerable<string> PokCellKeys => PokCombos.Keys;
        public static IEnumerable<string> ProdCellKeys => ProdCombos.Keys;

        private static bool IsNo(string v)
        {
            string t = v.Trim().ToUpperInvariant();
            return t == "НЕ" || t == "NO" || t == "N" || t == "0" || t == "FALSE";
        }

        // Column „ДАТА" wins when filled; otherwise the hub's choice. A protocol
        // cannot be booked before it is issued, so a fixed date earlier than the
        // protocol date is pulled forward to it — and said so.
        private static void ResolveAccountingDate(AiProtocolRow row, AiProtocolSettings s)
        {
            if (AiAccParse.Norm(row.RawAccDate) != null)
            {
                row.AccountingDate = AiAccParse.Date(row.RawAccDate);
                if (row.AccountingDate == null)
                    row.Issue(AiProtocolField.AccDate, "Невалидна счетоводна дата: „" + row.RawAccDate + "“.");
                else if (row.ProtocolDate.HasValue && row.AccountingDate.Value.Date < row.ProtocolDate.Value.Date)
                    row.Warn(AiProtocolField.AccDate, "Счетоводната дата е преди датата на протокола.");
                return;
            }

            if (s.AccDateEqualsProtocolDate || !row.ProtocolDate.HasValue)
            {
                row.AccountingDate = row.ProtocolDate;
                return;
            }

            row.AccountingDate = s.FixedAccDate.Date;
            if (row.AccountingDate.Value < row.ProtocolDate.Value.Date)
            {
                row.AccountingDate = row.ProtocolDate.Value.Date;
                row.Warn(AiProtocolField.AccDate, "Протоколът е след избраната счетоводна дата — осчетоводява се на "
                    + row.AccountingDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) + ".");
            }
        }

        // ===== one diary =====

        private static AiProtocolDiary ResolveDiary(
            AiProtocolRow row, bool purchases, string rawCells, string[] raw,
            List<AiProtocolAmountColumn> cols, Dictionary<string, int[]> combos,
            int cellsCol, string ledger)
        {
            var d = new AiProtocolDiary();
            string cellsField = purchases ? AiProtocolField.PokCells : AiProtocolField.ProdCells;
            string cellsLetter = AiProtocolLayout.ColumnLetter(cellsCol);

            // Values present in this block.
            var values = new List<int>();          // indices into cols
            var amounts = new Dictionary<int, decimal>();
            for (int i = 0; i < cols.Count; i++)
            {
                string field = purchases ? AiProtocolField.Pok(i) : AiProtocolField.Prod(i);
                string v = i < raw.Length ? raw[i] : null;
                if (AiAccParse.Norm(v) == null) continue;

                decimal amt;
                if (!TryAmount(v, out amt))
                {
                    row.Issue(field, "Невалидна сума в [" + cols[i].Letter + "]: „" + v + "“.");
                    continue;
                }
                if (amt == 0m) continue;
                values.Add(i);
                amounts[i] = amt;
            }

            if (values.Count > 2)
            {
                var letters = new List<string>();
                foreach (int i in values)
                {
                    letters.Add(cols[i].Letter);
                    row.BadFields.Add(purchases ? AiProtocolField.Pok(i) : AiProtocolField.Prod(i));
                }
                row.Issues.Add("Повече от 2 стойности в дневник " + ledger + " (" + values.Count + ": "
                    + string.Join(", ", letters) + ") — допустими са най-много 2 (основа и ДДС).");
                return d;
            }

            // Which cells?
            bool bad;
            string key = ParseCells(rawCells, out bad);
            if (bad)
            {
                row.Issue(cellsField, "Неразпознати клетки в " + cellsLetter + ": „" + rawCells + "“.");
                return d;
            }
            if (key.Length == 0)
            {
                if (values.Count > 0)
                    row.Issue(cellsField, "Има стойности в дневник " + ledger + ", но " + cellsLetter
                        + " не посочва клетки.");
                return d;
            }

            int[] combo;
            if (!combos.TryGetValue(key, out combo))
            {
                row.Issue(cellsField, "Клетки „" + key + "“ в " + cellsLetter + " не са допустима комбинация за дневник "
                    + ledger + " (допустими: " + string.Join(" / ", combos.Keys) + ").");
                return d;
            }

            d.Present = true;
            d.BaseCell = combo[0];
            d.TaxCell = combo[1];

            int baseIdx = -1, taxIdx = -1;
            foreach (int i in values)
            {
                var col = cols[i];
                string field = purchases ? AiProtocolField.Pok(i) : AiProtocolField.Prod(i);

                // A покупки header names its own cell — it must be one of L's.
                if (col.Cell > 0 && col.Cell != d.BaseCell && col.Cell != d.TaxCell)
                {
                    row.Issue(field, "Стойност в [" + col.Letter + "] (клетка " + col.Cell + "), а " + cellsLetter
                        + " посочва клетки " + key + ".");
                    continue;
                }

                if (col.IsTax)
                {
                    if (taxIdx >= 0)
                    {
                        row.Issue(field, "Две стойности на ДДС в дневник " + ledger + " ([" + cols[taxIdx].Letter
                            + "] и [" + col.Letter + "]).");
                        row.BadFields.Add(purchases ? AiProtocolField.Pok(taxIdx) : AiProtocolField.Prod(taxIdx));
                        continue;
                    }
                    taxIdx = i;
                }
                else
                {
                    if (baseIdx >= 0)
                    {
                        row.Issue(field, "Две данъчни основи в дневник " + ledger + " ([" + cols[baseIdx].Letter
                            + "] и [" + col.Letter + "]).");
                        row.BadFields.Add(purchases ? AiProtocolField.Pok(baseIdx) : AiProtocolField.Prod(baseIdx));
                        continue;
                    }
                    baseIdx = i;
                }
            }

            if (baseIdx >= 0)
            {
                if (d.BaseCell == 0)
                    row.Issue(purchases ? AiProtocolField.Pok(baseIdx) : AiProtocolField.Prod(baseIdx),
                        "Клетка " + key + " не приема данъчна основа, а [" + cols[baseIdx].Letter + "] има стойност.");
                else d.Base = amounts[baseIdx];
            }
            if (taxIdx >= 0)
            {
                if (d.TaxCell == 0)
                    row.Issue(purchases ? AiProtocolField.Pok(taxIdx) : AiProtocolField.Prod(taxIdx),
                        "Клетка " + key + " не приема ДДС, а [" + cols[taxIdx].Letter + "] има стойност.");
                else d.Tax = amounts[taxIdx];
            }

            if (d.BaseCell > 0 && !d.Base.HasValue)
                row.Issue(cellsField, "Дневник " + ledger + ": " + cellsLetter + " посочва клетка " + d.BaseCell
                    + ", но липсва данъчна основа.");
            if (d.TaxCell > 0 && !d.Tax.HasValue)
            {
                if (d.BaseCell == 0)
                    row.Issue(cellsField, "Дневник " + ledger + ": липсва ДДС за клетка " + d.TaxCell + ".");
                else
                    row.Warn(cellsField, "Дневник " + ledger + ": липсва ДДС за клетка " + d.TaxCell + " — ще остане празна.");
            }

            return d;
        }

        // ===== between the two diaries =====

        private static void CrossCheck(AiProtocolRow row, AiProtocolSettings s)
        {
            if (!row.Prod.Present || !row.Pok.Present) return;

            decimal prodBase = row.Prod.Base ?? 0m;
            decimal prodTax = row.Prod.Tax ?? 0m;

            if (row.NoCredit)
            {
                // к.9 = „ДО И данък" — our purchases rule. The template sometimes
                // supplies the base alone; then the tax is added on top.
                decimal k9 = row.Pok.Base ?? 0m;
                if (prodTax != 0m && k9 == prodBase && s.GrossUpNoCredit)
                {
                    row.Pok.Base = k9 + prodTax;
                    row.Pok9Grossed = true;
                }
                else if (k9 != prodBase + prodTax && k9 != prodBase)
                    row.Warn(AiProtocolField.PokCells, "к.9 (" + Fmt(k9) + ") не съвпада нито с основата ("
                        + Fmt(prodBase) + "), нито с основа + ДДС (" + Fmt(prodBase + prodTax) + ") в дневник продажби.");
                return;
            }

            if ((row.Pok.Base ?? 0m) != prodBase)
                row.Warn(AiProtocolField.PokCells, "Основата в покупки (" + Fmt(row.Pok.Base ?? 0m)
                    + ") ≠ основата в продажби (" + Fmt(prodBase) + ").");
            if ((row.Pok.Tax ?? 0m) != prodTax)
                row.Warn(AiProtocolField.PokCells, "ДДС в покупки (" + Fmt(row.Pok.Tax ?? 0m)
                    + ") ≠ ДДС в продажби (" + Fmt(prodTax) + ").");
        }

        // ===== parsing helpers =====

        // „10,11" / „10, 11" / „10;11" / „10 и 11" → "10,11"; „9" → "9".
        //
        // Excel turns a typed „13,15" into the NUMBER 13.15, which the parser
        // hands over as "13.15". The fractional part is then the second cell,
        // and a trailing zero Excel dropped is restored: 13.1 ← „13,10".
        public static string ParseCells(string raw, out bool bad)
        {
            bad = false;
            string t = AiAccParse.Norm(raw);
            if (t == null) return "";

            bool numeric = Regex.IsMatch(t, @"^\d{1,2}\.\d{1,2}$");
            var parts = Regex.Split(t, @"[^\d]+");
            var cells = new List<int>();
            foreach (var p in parts)
            {
                if (p.Length == 0) continue;
                string q = p;
                if (numeric && cells.Count == 1 && q.Length == 1) q += "0";
                int n;
                if (!int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > 25)
                {
                    bad = true;
                    return "";
                }
                cells.Add(n);
            }
            if (cells.Count == 0 || cells.Count > 2) { bad = true; return ""; }
            cells.Sort();
            return string.Join(",", cells);
        }

        // Strict enough to reject text (so a typo surfaces) — the number itself
        // goes through CoreParser like every other amount in the app.
        public static bool TryAmount(string raw, out decimal value)
        {
            value = 0m;
            string t = AiAccParse.Norm(raw);
            if (t == null) return true;

            string stripped = t.Replace("лв.", "").Replace("лв", "").Replace("EUR", "").Replace("€", "");
            foreach (char ch in stripped)
                if (char.IsLetter(ch)) return false;
            if (!Regex.IsMatch(stripped, @"\d")) return false;

            value = Math.Round(CoreParser.SecureDecimal(stripped), 2, MidpointRounding.AwayFromZero);
            return true;
        }

        public static string Fmt(decimal v) => v.ToString("0.00", Bg);
    }
}
