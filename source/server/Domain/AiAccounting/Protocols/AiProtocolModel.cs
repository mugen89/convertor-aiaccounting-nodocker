using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting.Protocols
{
    // ===== AI Accounting — ПРОТОКОЛИ (free lane) =====
    //
    // The OCR system exports one row per протокол за самоначисляване, already
    // classified: column L names the дневник ПОКУПКИ cells the row fills
    // („10,11", „12,13", „9") and column S the дневник ПРОДАЖБИ cells („14,15",
    // „13,15", „17,18", „19", …). The amount blocks next to them (M..Q and T..Y)
    // carry the values. This lane reads that, checks it, and writes the same
    // BMScety протоколи file the licensed module does — through the same
    // writers (see AiProtocolOutput).
    //
    // Stateless like the other AI lanes as far as DATA goes: nothing here
    // touches AppState or the client tables. The one exception is the user's
    // settings, kept in their own additive table (DB.AiProtocolSettingsStore).
    //
    // Columns are located by HEADER TEXT, not by position. The two samples we
    // have already disagree (Контрагент is AA in one and AB in the other), and
    // the format is expected to grow an ЕИК column.

    // One value column of a diary block (M..Q for покупки, T..Y for продажби).
    internal sealed class AiProtocolAmountColumn
    {
        public int Index;        // 0-based sheet column
        public string Header;    // as in the file, whitespace collapsed (display only)
        public bool IsTax;       // „ДДС …" header → tax; anything else → base
        public int Cell;         // the ledger cell the header itself names
                                 // („Клетка 10 …" → 10); 0 = the header names none

        public string Letter => AiProtocolLayout.ColumnLetter(Index);
    }

    // Where each field lives in this particular file.
    internal sealed class AiProtocolLayout
    {
        public int HeaderRowIndex = -1;  // 0-based

        public int ColId = -1;
        public int ColAccDate = -1;      // „ДАТА" — optional счетоводна дата
        public int ColDocCode = -1;      // „Документ" — 9 = протокол
        public int ColProtocolNo = -1;
        public int ColProtocolDate = -1;
        public int ColInvoiceNo = -1;
        public int ColInvoiceDate = -1;
        public int ColBuyerBase = -1;    // informational only
        public int ColKind = -1;         // „Вид протокол" — informational only
        public int ColPokKind = -1;      // „Вид на ДДС" before L — informational
        public int ColPokCells = -1;     // L
        public int ColProdKind = -1;     // „Вид на ДДС" before S — informational
        public int ColProdCells = -1;    // S
        public int ColVat = -1;
        public int ColEik = -1;          // not in today's samples
        public int ColName = -1;
        public int ColNoDiary = -1;      // „без ДДС Дневник"

        public readonly List<AiProtocolAmountColumn> PokAmounts = new List<AiProtocolAmountColumn>();
        public readonly List<AiProtocolAmountColumn> ProdAmounts = new List<AiProtocolAmountColumn>();

        public static string ColumnLetter(int index)
        {
            if (index < 0) return "";
            string s = "";
            int n = index + 1;
            while (n > 0)
            {
                int m = (n - 1) % 26;
                s = (char)('A' + m) + s;
                n = (n - 1) / 26;
            }
            return s;
        }

        public static string Tag(int index) => index < 0 ? "" : "[" + ColumnLetter(index) + "] ";
    }

    // The resolved shape of one дневник row: which cells, which amounts.
    internal sealed class AiProtocolDiary
    {
        public bool Present;     // false → the protocol emits no row in this ledger
        public int BaseCell;     // 0 = no base cell
        public int TaxCell;      // 0 = no tax cell
        public decimal? Base;
        public decimal? Tax;

        public string CellsText
        {
            get
            {
                if (!Present) return "—";
                if (BaseCell > 0 && TaxCell > 0) return BaseCell + "," + TaxCell;
                return (BaseCell > 0 ? BaseCell : TaxCell).ToString();
            }
        }
    }

    // Field keys — used to tint the offending grid cell and to route an edit
    // back to the right property. Amount columns use "Pok:{i}" / "Prod:{i}".
    internal static class AiProtocolField
    {
        public const string ProtocolNo = "ProtocolNo";
        public const string ProtocolDate = "ProtocolDate";
        public const string InvoiceNo = "InvoiceNo";
        public const string InvoiceDate = "InvoiceDate";
        public const string Name = "Name";
        public const string Vat = "Vat";
        public const string Eik = "Eik";
        public const string DocCode = "DocCode";
        public const string AccDate = "AccDate";
        public const string NoDiary = "NoDiary";
        public const string PokCells = "PokCells";
        public const string ProdCells = "ProdCells";
        public const string Operation = "Operation";   // the rule lookup itself

        public static string Pok(int i) => "Pok:" + i;
        public static string Prod(int i) => "Prod:" + i;
    }

    internal sealed class AiProtocolRow
    {
        public int SourceRow;            // 1-based Excel row

        // ===== raw (editable in the review form) =====
        public string Id;
        public string DocCode;
        public string ProtocolNo;
        public string RawProtocolDate;
        public string InvoiceNo;
        public string RawInvoiceDate;
        public string RawAccDate;
        public string BuyerBase;
        public string Kind;
        public string PokKind;
        public string PokCells;
        public string ProdKind;
        public string ProdCells;
        public string Vat;
        public string Eik;
        public string Name;
        public string NoDiary;
        public string[] PokRaw;          // parallel to Layout.PokAmounts
        public string[] ProdRaw;         // parallel to Layout.ProdAmounts

        // Web, 2026-12-03: the two numbers as the file (or an edit) gave them
        // when they held Greek letters — ProtocolNo / InvoiceNo carry them in
        // Latin (GreekLetters). Null otherwise.
        public string ProtocolNoGreek;
        public string InvoiceNoGreek;

        // Excluded rows are neither validated nor written. The review form's
        // „Вкл." checkbox; the way out for a row that should not be a протокол.
        public bool Included = true;

        // ===== resolved by AiProtocolValidator =====
        public DateTime? ProtocolDate;
        public DateTime? InvoiceDate;
        public DateTime? AccountingDate;  // effective — after settings and clamp
        public AiProtocolDiary Pok = new AiProtocolDiary();
        public AiProtocolDiary Prod = new AiProtocolDiary();

        // к.9 is „ДО И данък без право на ДК". When the file supplied only the
        // base, our purchases rule adds the tax; this records that it did.
        public bool Pok9Grossed;

        // From the matched „Операции по дневници" rule.
        public string OperationCode;
        public string NameSales;
        public string NamePurchases;

        // Row 1 field 3 as written — col E padded, or the next number after
        // „Последен използван №". Null for a row that will not be written.
        // Set by AiProtocolValidator.AssignNumbers.
        public string OutputNo;

        public readonly List<string> Issues = new List<string>();     // block the export
        public readonly List<string> Warnings = new List<string>();   // shown, do not block
        public readonly HashSet<string> BadFields = new HashSet<string>();
        public readonly HashSet<string> WarnFields = new HashSet<string>();

        public bool HasIssues => Included && Issues.Count > 0;
        public bool HasWarnings => Included && Warnings.Count > 0;

        // Row 1 field 5. The format has ONE identifier slot: the ДДС № when
        // there is one, else the ЕИК.
        public string Identifier => AiAccParse.Norm(Vat) ?? AiAccParse.Norm(Eik);

        public bool NoCredit => Pok.Present && Pok.BaseCell == 9;

        public void ClearResult()
        {
            Issues.Clear();
            Warnings.Clear();
            BadFields.Clear();
            WarnFields.Clear();
            Pok = new AiProtocolDiary();
            Prod = new AiProtocolDiary();
            Pok9Grossed = false;
            OperationCode = NameSales = NamePurchases = null;
            OutputNo = null;
            ProtocolDate = null;
            InvoiceDate = null;
            AccountingDate = null;
        }

        public void Issue(string field, string text)
        {
            Issues.Add(text);
            if (field != null) BadFields.Add(field);
        }

        public void Warn(string field, string text)
        {
            Warnings.Add(text);
            if (field != null) WarnFields.Add(field);
        }
    }

    internal sealed class AiProtocolBatch
    {
        public string SourcePath;
        public string SheetName;
        // The client, from the line above the header ("NAME dd.MM.yyyy" | ЕИК).
        public string ClientEik;
        public string ClientName;
        public AiProtocolLayout Layout;
        public readonly List<AiProtocolRow> Rows = new List<AiProtocolRow>();

        public int IncludedCount { get { int n = 0; foreach (var r in Rows) if (r.Included) n++; return n; } }
        public int IssueRowCount { get { int n = 0; foreach (var r in Rows) if (r.HasIssues) n++; return n; } }
        public int WarningRowCount { get { int n = 0; foreach (var r in Rows) if (!r.HasIssues && r.HasWarnings) n++; return n; } }
        public bool HasIssues => IssueRowCount > 0;
    }

    // Everything the file needs that the source does not carry. Saved per
    // Windows user by DB.AiProtocolSettingsStore (all fields except
    // FixedAccDate). The batch itself is never persisted.
    internal sealed class AiProtocolSettings
    {
        public string Bulstat = "";
        public bool V3;                                 // V2.0 = the accepted reference
        public string DefaultDocCode = "9";             // „протокол или друг документ"
        public string TaxDebitAccount = "4531";
        public string TaxCreditAccount = "4532";
        public string NoCreditDebitAccount = "";        // blank → TaxDebitAccount
        // Код операция + the two дневник names, chosen per (L, S) pair.
        public List<AiProtocolOperationRule> OperationRules = AiProtocolOperationRule.Seed();
        public string Folder = "";
        public string CommentPrefix = "ф. ";
        public bool CommentWithInvoiceDate;
        public bool AccDateEqualsProtocolDate = true;
        public DateTime FixedAccDate = DateTime.Today;
        public bool GrossUpNoCredit = true;             // к.9 = ДО + ДДС

        // „Последен използван №" — blank = the numbers in col E; otherwise the
        // written протоколи get the next numbers after it, 10 digits, and col E
        // is ignored. NumberByDate orders them by дата протокол first (stable:
        // same date keeps the file order) — and the file is written in that order.
        //
        // OPTIONAL — SequentialNumbering is off by default (the file carries the
        // №); a saved LastProtocolNo does nothing until the user ticks it.
        public bool SequentialNumbering;
        public string LastProtocolNo = "";
        public bool NumberByDate = true;

        public bool Sequential => SequentialNumbering && CoreParser.ExtractDigits(LastProtocolNo ?? "").Length > 0;

        public AiProtocolSettings Clone() => (AiProtocolSettings)MemberwiseClone();
    }

    // One row of „Операции по дневници" — a VLOOKUP keyed on the DIARY PAIR,
    // the cells L and S name. Same three outputs as the licensed module's
    // маркер rule-set (ProtocolMarkerPreset), only the key differs:
    //
    //   OperationCode  → Row 2 field 3   (one per document)
    //   NameSales      → Prod field 4    (дневник продажби)
    //   NamePurchases  → POK  field 4    (дневник покупки)
    //
    // A pair with no rule is a blocking problem — no default is borrowed, so a
    // wrong операция cannot be filed quietly.
    internal sealed class AiProtocolOperationRule
    {
        public const int NameMaxLength = 30;   // the etalon field cap

        public string PokCells = "";    // "" = the протокол has no POK row
        public string ProdCells = "";
        public string OperationCode = "";
        public string NameSales = "";
        public string NamePurchases = "";

        public string Key => KeyOf(PokCells, ProdCells);

        public static string KeyOf(string pok, string prod) => (pok ?? "").Trim() + "|" + (prod ?? "").Trim();

        public AiProtocolOperationRule Copy() => (AiProtocolOperationRule)MemberwiseClone();

        public const string DefaultCode = "459";
        public const string DefaultName = "Самоначислен ДДС";

        // Every pair the AI Accounting template uses, at the values the
        // licensed module ships (459 / „Самоначислен ДДС") — i.e. exactly what
        // this lane wrote before the table existed. Retype to the client's codes.
        public static List<AiProtocolOperationRule> Seed(string code = DefaultCode, string name = DefaultName)
        {
            var list = new List<AiProtocolOperationRule>();
            // "" = no POK row (L is „-"): the 09-2026 export has 61 such rows on 14,15.
            foreach (var prod in new[] { "14,15", "13,15", "17,18" })
                foreach (var pok in new[] { "10,11", "12,13", "9", "" })
                    list.Add(new AiProtocolOperationRule
                    {
                        PokCells = pok, ProdCells = prod,
                        OperationCode = code, NameSales = name, NamePurchases = name,
                    });
            list.Add(new AiProtocolOperationRule
            {
                PokCells = "9", ProdCells = "19",
                OperationCode = code, NameSales = name, NamePurchases = name,
            });
            return list;
        }

        public static List<AiProtocolOperationRule> CopyAll(List<AiProtocolOperationRule> src)
        {
            var list = new List<AiProtocolOperationRule>();
            if (src != null) foreach (var r in src) list.Add(r.Copy());
            return list;
        }
    }
}
