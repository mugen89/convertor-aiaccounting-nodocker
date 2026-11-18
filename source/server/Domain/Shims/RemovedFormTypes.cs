namespace SchetiSalesConvertor
{
    // Types the desktop build declared inside WinForms form files. The forms are
    // replaced by the web UI, but these types are part of the engine's contract
    // (import routing, dynamic-import column picking), so they are lifted out
    // verbatim.

    // From ExcelImportForm.cs.
    //
    // Despite the "Excel" name this is the universal import-source enum (it
    // also covers the Static template path and the CSV/TXT Shterevi importer).
    // Matra / Beikari / Elimar / Notarius are the "Други формати" (exotic,
    // low-volume)
    // parsers — picked from ExcelOthersImportForm, not the main list.
    public enum ExcelImportSource { None, Microinvest, MicroinvestStoragePRO, MicroInvestMain, Facturirane2, BlackSeaSoftware, SkladInvoice, PlusMinus, Static, Dynamic, Shterevi, Matra, Beikari, Elimar, Notarius }

    // From ImportTypeForm.cs.
    public enum ImportFileType { None, Excel, Csv }

    // From DynamicImportForm.cs.
    //
    // Models a single column in the user's chosen Excel file (after Refresh).
    // Used both as the drag-source payload and as the value held on each
    // mapped target row. Exposes Excel-letter for readability ("col E").
    public class SourceColumn
    {
        public string HeaderText { get; set; } = "";
        public int ColumnIndex { get; set; }

        public string Display => $"[{ToExcelLetter(ColumnIndex)}] " +
                                 (string.IsNullOrWhiteSpace(HeaderText) ? "(без заглавие)" : HeaderText);

        public override string ToString() => Display;

        public static string ToExcelLetter(int idx)
        {
            if (idx < 0) return "?";
            int n = idx + 1;
            var s = "";
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                s = (char)('A' + rem) + s;
                n = (n - 1) / 26;
            }
            return s;
        }
    }
}
