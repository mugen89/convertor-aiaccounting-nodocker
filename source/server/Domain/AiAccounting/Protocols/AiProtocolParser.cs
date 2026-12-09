using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting.Protocols
{
    // Reads the AI Accounting протоколи export. Finds the header row by looking
    // for the two „Клетки в дневник …" captions, maps every column by its
    // header text, then reads one AiProtocolRow per data row.
    internal static class AiProtocolParser
    {
        private const int HeaderSearchRows = 15;

        public static AiProtocolBatch Parse(string filePath)
        {
            var batch = new AiProtocolBatch { SourcePath = filePath };

            using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();

                // First sheet that carries the header — the export may sit
                // behind a cover sheet.
                foreach (DataTable table in ds.Tables)
                {
                    var layout = DetectLayout(table);
                    if (layout == null) continue;

                    batch.Layout = layout;
                    batch.SheetName = table.TableName;
                    ReadClient(batch, table, layout.HeaderRowIndex);
                    ReadRows(batch, table);
                    return batch;
                }
            }

            throw new InvalidDataException(
                "Не е открит заглавен ред с колони „Клетки в дневник покупки“ и „Клетки в дневник продажби“.\n" +
                "Файлът не изглежда като експорт на протоколи от AI Accounting.");
        }

        // ===== header detection =====

        private static AiProtocolLayout DetectLayout(DataTable table)
        {
            int limit = Math.Min(HeaderSearchRows, table.Rows.Count);
            for (int r = 0; r < limit; r++)
            {
                var row = table.Rows[r];
                int pok = -1, prod = -1;
                for (int c = 0; c < table.Columns.Count; c++)
                {
                    string h = Header(row, c);
                    if (h.Contains("клетки в дневник покупки")) pok = c;
                    else if (h.Contains("клетки в дневник продажби")) prod = c;
                }
                if (pok >= 0 && prod >= 0) return MapHeader(row, table.Columns.Count, r, pok, prod);
            }
            return null;
        }

        private static AiProtocolLayout MapHeader(DataRow row, int colCount, int headerRow, int pokCells, int prodCells)
        {
            var L = new AiProtocolLayout
            {
                HeaderRowIndex = headerRow,
                ColPokCells = pokCells,
                ColProdCells = prodCells,
            };

            for (int c = 0; c < colCount; c++)
            {
                if (c == pokCells || c == prodCells) continue;
                string h = Header(row, c);
                if (h.Length == 0) continue;

                bool protocolWord = h.Contains("протокол") || h.Contains("портокол"); // the template's typo

                if (h == "id" || h == "№") SetOnce(ref L.ColId, c);
                else if (h == "дата") SetOnce(ref L.ColAccDate, c);
                else if (protocolWord && h.Contains("дата")) SetOnce(ref L.ColProtocolDate, c);
                else if (protocolWord && (h.Contains("номер") || h.Contains("№"))) SetOnce(ref L.ColProtocolNo, c);
                else if (protocolWord && h.Contains("вид")) SetOnce(ref L.ColKind, c);
                else if (h.Contains("инвойс") || h.Contains("фактура"))
                {
                    if (h.StartsWith("дата")) SetOnce(ref L.ColInvoiceDate, c);
                    else SetOnce(ref L.ColInvoiceNo, c);
                }
                else if (h.StartsWith("документ") || h.Contains("номер на документ")) SetOnce(ref L.ColDocCode, c);
                else if (h.Contains("данъчна") && h.Contains("основа")) SetOnce(ref L.ColBuyerBase, c);
                else if (h.StartsWith("вид на ддс"))
                {
                    if (c < pokCells) SetOnce(ref L.ColPokKind, c);
                    else if (c < prodCells) SetOnce(ref L.ColProdKind, c);
                }
                else if (h.Contains("без ддс дневник")) SetOnce(ref L.ColNoDiary, c);
                else if (h.Contains("еик") || h.Contains("eik") || h.Contains("булстат")) SetOnce(ref L.ColEik, c);
                else if (h.Contains("vat") || h == "ддс №" || h == "ддс номер" || h.Contains("номер по ддс")) SetOnce(ref L.ColVat, c);
                else if (h.Contains("контрагент") || h.Contains("доставчик")) SetOnce(ref L.ColName, c);
            }

            // Amount blocks: the run of value columns straight after each
            // „Клетки …" column. Покупки headers say „Клетка N …" or „ДДС …";
            // продажби headers say „ДО при …" or „ДДС при …".
            for (int c = pokCells + 1; c < colCount; c++)
            {
                string h = Header(row, c);
                if (!(h.Contains("клетка") || h.StartsWith("ддс"))) break;
                L.PokAmounts.Add(Amount(c, h, DisplayHeader(row, c)));
            }
            for (int c = prodCells + 1; c < colCount; c++)
            {
                string h = Header(row, c);
                if (!(h.StartsWith("до ") || h.StartsWith("ддс"))) break;
                L.ProdAmounts.Add(Amount(c, h, DisplayHeader(row, c)));
            }

            return L;
        }

        private static readonly Regex CellInHeader = new Regex(@"клетка\s*(\d{1,2})", RegexOptions.Compiled);

        private static AiProtocolAmountColumn Amount(int c, string h, string display)
        {
            var m = CellInHeader.Match(h);
            return new AiProtocolAmountColumn
            {
                Index = c,
                Header = display,
                IsTax = h.StartsWith("ддс"),
                Cell = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
            };
        }

        private static void SetOnce(ref int slot, int c)
        {
            if (slot < 0) slot = c;
        }

        // As written, whitespace runs collapsed — for display.
        private static string DisplayHeader(DataRow row, int c)
        {
            string s = Text(row, c);
            return s == null ? "" : Regex.Replace(s, @"\s+", " ").Trim();
        }

        // Lower-case, every whitespace run (the headers carry line breaks)
        // collapsed to one space.
        private static string Header(DataRow row, int c)
        {
            string s = Text(row, c);
            if (s == null) return "";
            return Regex.Replace(s, @"\s+", " ").Trim().ToLowerInvariant();
        }

        // ===== client (rows above the header) =====

        private static readonly Regex TrailingDate = new Regex(@"[\s,;-]*\d{1,2}[./]\d{1,2}[./]\d{2,4}\s*$", RegexOptions.Compiled);

        // The export opens with „NAME dd.MM.yyyy" | ЕИК above the header. Found by
        // shape, not position: the first cell above the header that is a bare
        // 9 / 13-digit number is the ЕИК, the text cell left of it is the name.
        private static void ReadClient(AiProtocolBatch batch, DataTable table, int headerRow)
        {
            for (int r = 0; r < headerRow && r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                for (int c = 0; c < table.Columns.Count; c++)
                {
                    string t = AiAccParse.Norm(Text(row, c));
                    if (t == null) continue;
                    string digits = t.StartsWith("BG", StringComparison.OrdinalIgnoreCase) ? t.Substring(2).Trim() : t;
                    if (!Regex.IsMatch(digits, @"^\d+$") || (digits.Length != 9 && digits.Length != 13)) continue;

                    batch.ClientEik = digits;
                    string name = c > 0 ? AiAccParse.Norm(Text(row, c - 1)) : null;
                    if (name != null)
                    {
                        name = TrailingDate.Replace(name, "").Trim();
                        if (name.Length > 0) batch.ClientName = name;
                    }
                    return;
                }
            }
        }

        // ===== rows =====

        private static void ReadRows(AiProtocolBatch batch, DataTable table)
        {
            var L = batch.Layout;
            for (int r = L.HeaderRowIndex + 1; r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                var p = new AiProtocolRow
                {
                    SourceRow = r + 1,
                    Id = Text(row, L.ColId),
                    DocCode = Text(row, L.ColDocCode),
                    ProtocolNo = Text(row, L.ColProtocolNo),
                    RawProtocolDate = Text(row, L.ColProtocolDate),
                    InvoiceNo = Text(row, L.ColInvoiceNo),
                    RawInvoiceDate = Text(row, L.ColInvoiceDate),
                    RawAccDate = Text(row, L.ColAccDate),
                    BuyerBase = Text(row, L.ColBuyerBase),
                    Kind = Text(row, L.ColKind),
                    PokKind = Text(row, L.ColPokKind),
                    PokCells = Text(row, L.ColPokCells),
                    ProdKind = Text(row, L.ColProdKind),
                    ProdCells = Text(row, L.ColProdCells),
                    Vat = Text(row, L.ColVat),
                    Eik = Text(row, L.ColEik),
                    Name = Text(row, L.ColName),
                    NoDiary = Text(row, L.ColNoDiary),
                    PokRaw = new string[L.PokAmounts.Count],
                    ProdRaw = new string[L.ProdAmounts.Count],
                };
                for (int i = 0; i < L.PokAmounts.Count; i++) p.PokRaw[i] = Text(row, L.PokAmounts[i].Index);
                for (int i = 0; i < L.ProdAmounts.Count; i++) p.ProdRaw[i] = Text(row, L.ProdAmounts[i].Index);
                // Greek letters in the two numbers in Latin (web, 2026-12-03).
                p.ProtocolNo = GreekLetters.ToLatin(p.ProtocolNo, out p.ProtocolNoGreek);
                p.InvoiceNo = GreekLetters.ToLatin(p.InvoiceNo, out p.InvoiceNoGreek);

                if (IsBlank(p)) continue;
                batch.Rows.Add(p);
            }
        }

        // The template pre-numbers its ID column far past the data, so ID alone
        // does not make a row.
        private static bool IsBlank(AiProtocolRow p)
        {
            if (AiAccParse.Norm(p.ProtocolNo) != null || AiAccParse.Norm(p.InvoiceNo) != null
                || AiAccParse.Norm(p.Name) != null || AiAccParse.Norm(p.PokCells) != null
                || AiAccParse.Norm(p.ProdCells) != null || AiAccParse.Norm(p.RawProtocolDate) != null)
                return false;
            foreach (var v in p.PokRaw) if (AiAccParse.Norm(v) != null) return false;
            foreach (var v in p.ProdRaw) if (AiAccParse.Norm(v) != null) return false;
            return true;
        }

        // Cell → text, independent of the machine's locale: a number comes
        // back with a '.' separator, a date as dd.MM.yyyy.
        //
        // That matters for L / S: Excel stores „13,15" typed in a cell as the
        // NUMBER 13.15 — AiProtocolValidator.ParseCells reads it back.
        internal static string Text(DataRow row, int c)
        {
            if (row == null || c < 0 || c >= row.ItemArray.Length) return null;
            object o = row[c];
            if (o == null || o == DBNull.Value) return null;
            if (o is double d) return d.ToString("0.##########", CultureInfo.InvariantCulture);
            if (o is DateTime dt) return dt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return CellText.Of(o);
        }
    }
}
