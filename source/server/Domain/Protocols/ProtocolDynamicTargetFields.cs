using System.Collections.Generic;

namespace SchetiSalesConvertor.Protocols
{
    // Canonical list of fields a ПРОТОКОЛИ dynamic-import template can map to.
    //
    // ===== What the file actually contains =====
    // The imported file is a list of the SOURCE DOCUMENTS — the supplier
    // invoices being self-charged — NOT a list of protocols. Frequently it is
    // the very same file the purchases (or sales) lane imports; what differs is
    // which columns matter and what the module does with them.
    //
    // So every field below describes the DOCUMENT. The protocol's own two
    // identifying fields are produced here, not read:
    //
    //   № на протокола   — handed out by ProtocolRowCollection.Renumber from the
    //                      client's „последен използван №“. A source file cannot
    //                      know what the accounting system has already used.
    //   дата на протокола — derived from the document date (the default, and
    //                      what the reference sample carries), or set once for
    //                      the whole batch. See ProtocolPreferences
    //                      .ProtocolDateEqualsDocumentDate.
    //
    // The labels deliberately match the PURCHASES import's wording wherever the
    // two mean the same thing („№ документ“, „Дата документ“, „Доставчик“,
    // „ДДС №“, „ЕИК“, „Без ДДС“, „ДДС“, „Сума Общо“), because the same source
    // file is often mapped in both modules and a user should recognise the
    // targets.
    //
    // Reuses DynamicTargetField / DynamicTargetKind from the sales module —
    // those types are pure description (key, label, how-optional) with nothing
    // sales-specific in them, which also means the shared TargetRow mapping
    // control works here unchanged.
    //
    // What is NOT shared is this list and the template STORE
    // (ProtocolImportTemplates), so a protocols template can never turn up in
    // the sales or purchases template dropdowns mapping fields that don't exist
    // there.
    //
    // Keys are persisted verbatim in ProtocolImportTemplateMappings.TargetField,
    // so renaming one orphans existing templates.
    //
    // ===== Also NOT mappable, deliberately =====
    //   Счетоводна дата           — one date for the whole batch, typed on the form.
    //   Основание / данъчен кредит — from the supplier dictionary or the client
    //                               default; correctable in the grid. An
    //                               „Основание“ text column IS accepted below,
    //                               but only as a hint that loses to the
    //                               dictionary.
    //   Дт/Кт сметки              — fixed tax accounts from the client's settings.
    public static class ProtocolDynamicTargetFields
    {
        public const string RawDocumentDate = "RawDocumentDate";
        public const string DocumentNo      = "DocumentNo";
        public const string SupplierName    = "SupplierName";
        public const string SupplierVat     = "SupplierVat";
        public const string SupplierEik     = "SupplierEik";
        public const string DocTypeStr      = "DocTypeStr";
        public const string RawAmountNet    = "RawAmountNet";
        public const string RawAmountTax    = "RawAmountTax";
        public const string RawAmountGross  = "RawAmountGross";

        public const string GroundLabel     = "GroundLabel";
        public const string Marker          = "Marker";
        public const string Comment         = "Comment";

        // Display order in the mapping form. Grouped mandatory-first as a visual
        // aid; DynamicTargetKind is what actually drives validation.
        public static readonly List<DynamicTargetField> All = new List<DynamicTargetField>
        {
            // Дата на ДОКУМЕНТА. The one hard requirement: the protocol's date is
            // derived from it, and the emitter skips a row that ends up without
            // one — exactly as the other two lanes skip an undated document.
            new DynamicTargetField(RawDocumentDate, "Дата документ",   DynamicTargetKind.Mandatory),

            // № на документа, който протоколът замества. Not emitted as a field
            // of its own — the protocol carries its OWN number in Row 1, and
            // this survives only through the STTV comment, which is the only
            // link back to the original. Mandatory even though nothing
            // technically breaks without it.
            new DynamicTargetField(DocumentNo,      "№ документ",      DynamicTargetKind.Mandatory),

            // The counterparty is the FOREIGN SUPPLIER, never the client's own
            // firm.
            new DynamicTargetField(SupplierName,    "Доставчик",       DynamicTargetKind.Mandatory),

            // ЕИК is MANDATORY and ДДС № is not — the reverse of what this
            // module shipped with, changed 2026-09-04 on the user's call.
            //
            // ДДС № is VatWithWarning, the same kind the sales lane gives it:
            // unmapped (or blank on a row) falls back to the ЕИК, warns after
            // the import and tints the column amber. A row that ends up with
            // neither identifier is parked in the temporary table rather than
            // dropped — see ProtocolMissingEikStore.
            new DynamicTargetField(SupplierEik,     "ЕИК",             DynamicTargetKind.Mandatory),
            new DynamicTargetField(SupplierVat,     "ДДС №",           DynamicTargetKind.VatWithWarning),

            // Вид на ДОКУМЕНТА, който протоколът самоначислява. Sets the SIGN
            // of the amounts — кредитно известие reverses the self-charge — and
            // nothing else; Row 1 keeps the client's протокол code (09).
            //
            // OPTIONAL, unlike the purchases dialog where the same column is
            // mandatory. A foreign-invoice list routinely has no such column,
            // and a row whose type does not resolve keeps the sign the file
            // carried — which is exactly how this module behaved before the
            // target existed, so nothing moves for an existing template.
            new DynamicTargetField(DocTypeStr,      "Тип документ",    DynamicTargetKind.OptionalVisibility),

            // ===== СУМИ =====
            //
            // All three are INPUTS for finding the document's TOTAL, and that
            // total IS the протокол's данъчна основа. Map whichever the file
            // actually carries — ProtocolRow.ResolveDocumentTotal reconciles them:
            //
            //   only „Обща сума“        → used as-is
            //   „Без ДДС“ + „ДДС“        → their SUM is the total
            //   all three                 → the LARGER of the two is taken
            //   only „Без ДДС“            → that is the total
            //
            // „ДДС по документа“ is the SUPPLIER's tax, read only to build the
            // total. The протокол's own данък is always computed from the ставка
            // and is never read from the file.
            //
            // All optional individually; the dialog refuses to import with
            // none of them mapped.
            new DynamicTargetField(RawAmountGross,  "Обща сума по документа",
                                                                          DynamicTargetKind.OptionalWithFallback),
            new DynamicTargetField(RawAmountNet,    "Без ДДС",         DynamicTargetKind.OptionalWithFallback),
            new DynamicTargetField(RawAmountTax,    "ДДС по документа",
                                                                          DynamicTargetKind.OptionalWithFallback),

            // Основание as free text, matched against the client's ground
            // LABELS. For a file that already carries the classification;
            // unmatched text falls back to the supplier dictionary, then the
            // client default, so a typo degrades rather than fails.
            new DynamicTargetField(GroundLabel,     "Основание",       DynamicTargetKind.OptionalVisibility),

            // Маркер — the client's own classification code, mapped to a pair
            // of дневник presets in „Настройки клиент“ → „Маркери“. Optional:
            // a file that carries no such column still imports, and every row
            // simply arrives unclassified for the quick-fill tools to handle.
            new DynamicTargetField(Marker,          "Маркер",          DynamicTargetKind.OptionalVisibility),

            // Overrides the auto-built „ф. …“ comment when mapped.
            new DynamicTargetField(Comment,         "Коментар",        DynamicTargetKind.OptionalVisibility),
        };

        public static DynamicTargetField Find(string key)
        {
            return All.Find(f => f.Key == key);
        }
    }
}
