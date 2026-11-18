namespace SchetiSalesConvertor
{
    // One row of an ImportTemplate (Table 2).
    //
    // Replay strategy is "header-first, index-fallback": at import time the
    // strategy first tries to find a column whose header text matches
    // SourceHeader (case-insensitive trim). If not found, it falls back to
    // SourceColumnIndex. That gives templates a chance to survive minor
    // column reordering AND minor header renaming, without the user having
    // to choose between the two failure modes when saving.
    //
    // TargetField is one of the keys defined in DynamicImportTargetFields —
    // stored as a plain string in the DB so adding/removing target fields
    // doesn't break the schema.
    public class ImportTemplateMapping
    {
        public long Id { get; set; }
        public long TemplateId { get; set; }

        // Stable key (e.g. "DocID", "CounterpartyEIK") — see
        // DynamicImportTargetFields for the canonical list.
        public string TargetField { get; set; } = "";

        // Header text captured at template-creation time. May be empty if the
        // source column had no header (rare). Match is case-insensitive trim.
        public string SourceHeader { get; set; } = "";

        // 0-based Excel column index. Used as fallback when SourceHeader
        // doesn't match anything in the new file.
        public int SourceColumnIndex { get; set; } = -1;
    }
}
