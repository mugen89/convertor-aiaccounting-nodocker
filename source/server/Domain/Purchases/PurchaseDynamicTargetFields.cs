using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // Canonical list of fields a PURCHASES dynamic-import template can map to.
    //
    // Reuses DynamicTargetField / DynamicTargetKind from the sales module — those
    // types are pure description (key, label, how-optional) with nothing
    // sales-specific in them, which also means the shared TargetRow mapping
    // control works here unchanged.
    //
    // What is NOT shared is this list and the template STORE
    // (PurchaseImportTemplates), so a purchases template can never turn up in the
    // sales template dropdown mapping fields that don't exist there.
    //
    // Keys are persisted verbatim in PurchaseImportTemplateMappings.TargetField,
    // so renaming one orphans existing templates. They match PurchaseRow property
    // names wherever there is a 1:1 correspondence, which keeps the replay in
    // PurchaseExcelDynamicImport short.
    public static class PurchaseDynamicTargetFields
    {
        public const string DocTypeStr        = "DocTypeStr";
        public const string DocID             = "DocID";
        public const string RawDocDate        = "RawDocDate";
        public const string TaxPeriod         = "TaxPeriod";
        public const string CounterpartyName  = "CounterpartyName";
        public const string CounterpartyEIK   = "CounterpartyEIK";
        public const string CounterpartyVAT   = "CounterpartyVAT";
        public const string RawAmountTotal    = "RawAmountTotal";
        public const string RawAmountTax      = "RawAmountTax";
        public const string RawAmountNet      = "RawAmountNet";
        public const string RawQuantity       = "RawQuantity";
        public const string RawPaymentType    = "RawPaymentType";
        public const string Comment           = "Comment";

        // Display order in the mapping form. Grouped mandatory-first as a visual
        // aid; DynamicTargetKind is what actually drives validation.
        public static readonly List<DynamicTargetField> All = new List<DynamicTargetField>
        {
            new DynamicTargetField(DocTypeStr,       "Тип документ",      DynamicTargetKind.Mandatory),
            new DynamicTargetField(DocID,            "№ документ",        DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawDocDate,       "Дата документ",     DynamicTargetKind.Mandatory),
            new DynamicTargetField(CounterpartyName, "Доставчик",         DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountTotal,   "Сума Общо",         DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountTax,     "ДДС",               DynamicTargetKind.Mandatory),

            // Unmapped → computed as Общо − ДДС inside the importer.
            new DynamicTargetField(RawAmountNet,     "Без ДДС",           DynamicTargetKind.OptionalWithFallback),

            // Unmapped → copied from ЕИК, with the amber tint + warning. Never
            // allowed to land blank: Счетоводство+ keys partners on ДДС №.
            new DynamicTargetField(CounterpartyVAT,  "ДДС №",             DynamicTargetKind.VatWithWarning),

            // Required downstream but frequently absent from a client's own
            // convention file — filled afterwards with the form's mass setters.
            new DynamicTargetField(CounterpartyEIK,  "ЕИК",               DynamicTargetKind.OptionalSetLater),
            new DynamicTargetField(RawPaymentType,   "Начин на плащане",  DynamicTargetKind.OptionalSetLater),

            // Дт / Кт сметки, аналитичността and the ДДС третиране are NOT
            // mappable — deliberately. They come from the CLIENT'S SETTINGS (the
            // payment definition matched on the row's payment string, plus the
            // client's default treatment), and offering them here only invited
            // the question "am I supposed to fill these in?" when the answer is
            // always no. Values are seeded by RecalculatePayment and corrected
            // in the grid; the file never overrides them.

            // Данъчен период ("mm.yyyy"). Unmapped → the accounting date falls
            // back to the document date.
            new DynamicTargetField(TaxPeriod,         "Данъчен период",   DynamicTargetKind.OptionalVisibility),

            new DynamicTargetField(RawQuantity,       "Количество",       DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(Comment,           "Коментар",         DynamicTargetKind.OptionalVisibility),
        };

        public static DynamicTargetField Find(string key)
        {
            return All.Find(f => f.Key == key);
        }
    }
}
