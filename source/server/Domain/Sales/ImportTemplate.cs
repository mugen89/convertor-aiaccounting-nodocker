using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    // Persisted Dynamic-import template (Table 1).
    //
    // Stores the "shape" of a recurring Excel source so the user can re-run an
    // import without re-mapping every column. Templates are global (not
    // client-scoped) — the dynamic importer is a tool for ingesting unknown
    // file formats, not a per-client preference.
    //
    // DateOrder is a 3-letter string ("DMY" / "YMD" / "MDY") rather than the
    // DateFormatType enum so the schema stays portable and human-
    // readable in raw DB inspection. ToParserType() maps it back at import
    // time. Separator (`.` / `/` / `-`) is irrelevant — CoreParser handles all
    // three regardless of which order is selected.
    public class ImportTemplate
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";

        // 0-based index of the Excel row that carries the column headers.
        // The UI shows this as 1-based to match Excel's row numbering.
        public int TitleRowIndex { get; set; }

        // "DMY" (default — Bulgarian convention), "YMD" (ISO), "MDY" (US).
        public string DateOrder { get; set; } = "DMY";

        // Only mapped fields get a row in ImportTemplateMappings — an empty
        // list means everything is unmapped. Order is not significant.
        public List<ImportTemplateMapping> Mappings { get; set; } = new List<ImportTemplateMapping>();

        public DateFormatType ParserDateType
        {
            get
            {
                switch ((DateOrder ?? "DMY").Trim().ToUpperInvariant())
                {
                    case "YMD": return DateFormatType.YMD;
                    case "MDY": return DateFormatType.US;
                    default:    return DateFormatType.Default; // DMY
                }
            }
        }

        // ComboBoxes default to ToString() for items added via Items.Add (the
        // Format event only fires when FormattingEnabled = true, which we
        // don't set). Without this override the dropdown would show the
        // fully-qualified type name instead of the user-chosen Name.
        public override string ToString() => Name ?? string.Empty;
    }
}
