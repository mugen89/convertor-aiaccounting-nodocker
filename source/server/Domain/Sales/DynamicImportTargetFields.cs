using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    // Canonical list of fields a Dynamic-import template can map to.
    //
    // Keys are stored as plain strings in ImportTemplateMapping.TargetField so
    // adding/removing entries here doesn't require a schema migration. The
    // string is also the SourceContainer property name when there's a 1:1
    // match — keeps replay logic short.
    //
    // Mandatory vs Optional drives:
    //   * the form's "Import" button being enabled (every mandatory must be
    //     mapped), and
    //   * the fallback rules executed inside ExcelDynamicImport when an
    //     optional field is missing.
    //
    // The three "extra-visibility" optionals (Comment, MiscRelatedDocument,
    // Subject_Location) ALSO drive the Dynamic column preset in
    // GridColumnCatalog — unmapped → not shown in Form1.
    public enum DynamicTargetKind
    {
        Mandatory,

        // Optional with a deterministic fallback inside the importer:
        //   AmountNet → Total - Tax
        OptionalWithFallback,

        // Optional, behaves like Mandatory but if unmapped we fall back to EIK
        // AND warn the user AND tint the VAT column amber in Form1.
        VatWithWarning,

        // Optional. Only affects whether the corresponding catalog column is
        // visible in Form1 after import.
        OptionalVisibility,

        // Optional because the source sheet may not carry the column at all,
        // even though the value itself is required downstream. Unmapped → the
        // field lands blank and the user fills it in from Form1's row-4 mass
        // setters (ЕИК / вид плащане), which is the whole point of those
        // controls: no more hand-editing the raw file just to add a constant
        // column. Form1.RunDynamicImport warns after such an import, and the
        // gaps stay visible afterwards — a blank payment type leaves the
        // accounting cells red, so strict validation still blocks Generate.
        OptionalSetLater,

        // Optional, and NOT the user's problem when unmapped: the value comes
        // from the client's settings instead (the purchases module seeds Дт/Кт
        // accounts and the ДДС третиране from the matched payment definition).
        //
        // Distinct from OptionalSetLater on purpose — that one means "you still
        // have to supply this, just not here", and the mapping form marks it
        // with an amber "!". A field that resolves itself from settings must NOT
        // carry that warning, or every import of the many files that don't have
        // an account column looks like it has a problem.
        //
        // No sales field uses this today; it exists for the purchases target
        // list. TargetRow renders it with a neutral "⚙" hint.
        OptionalFromSettings
    }

    public class DynamicTargetField
    {
        public string Key { get; }
        public string DisplayName { get; }
        public DynamicTargetKind Kind { get; }

        public DynamicTargetField(string key, string displayName, DynamicTargetKind kind)
        {
            Key = key;
            DisplayName = displayName;
            Kind = kind;
        }

        public bool IsMandatory => Kind == DynamicTargetKind.Mandatory;

        // Not mandatory to map, but the value IS required downstream — the
        // mapping form marks these differently so "I can skip this" doesn't
        // read as "this doesn't matter".
        public bool IsSetLater => Kind == DynamicTargetKind.OptionalSetLater;

        // Unmapped is perfectly fine — the client's settings supply the value.
        public bool IsFromSettings => Kind == DynamicTargetKind.OptionalFromSettings;
    }

    public static class DynamicImportTargetFields
    {
        public const string DocTypeStr          = "DocTypeStr";
        public const string DocID               = "DocID";
        public const string RawDocDate          = "RawDocDate";
        public const string CounterpartyName    = "CounterpartyName";
        public const string CounterpartyEIK     = "CounterpartyEIK";
        public const string CounterpartyVAT     = "CounterpartyVAT";
        public const string RawAmountTotal      = "RawAmountTotal";
        public const string RawAmountTax        = "RawAmountTax";
        public const string RawAmountNet        = "RawAmountNet";
        public const string RawPaymentType      = "RawPaymentType";
        public const string Comment             = "Comment";
        public const string MiscRelatedDocument = "MiscRelatedDocument";
        public const string Subject_Location    = "Subject_Location";
        public const string IBAN                = "IBAN";

        // Display order in the form. The mandatory/optional grouping is a
        // visual help but not enforced — Kind drives validation.
        public static readonly List<DynamicTargetField> All = new List<DynamicTargetField>
        {
            new DynamicTargetField(DocTypeStr,          "Тип документ",          DynamicTargetKind.Mandatory),
            new DynamicTargetField(DocID,               "№ документ",            DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawDocDate,          "Дата документ",         DynamicTargetKind.Mandatory),
            new DynamicTargetField(CounterpartyName,    "Контрагент",            DynamicTargetKind.Mandatory),
            new DynamicTargetField(CounterpartyEIK,     "ЕИК",                   DynamicTargetKind.OptionalSetLater),
            new DynamicTargetField(CounterpartyVAT,     "ДДС №",                 DynamicTargetKind.VatWithWarning),
            new DynamicTargetField(RawAmountTotal,      "Сума Общо",             DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountTax,        "ДДС",                   DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountNet,        "Без ДДС",               DynamicTargetKind.OptionalWithFallback),
            new DynamicTargetField(RawPaymentType,      "Тип плащане",           DynamicTargetKind.OptionalSetLater),
            new DynamicTargetField(Comment,             "Коментар",              DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(MiscRelatedDocument, "Свързан документ",      DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(Subject_Location,    "Обект",                 DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(IBAN,                "IBAN",                  DynamicTargetKind.OptionalVisibility),
        };

        public static DynamicTargetField Find(string key)
        {
            return All.Find(f => f.Key == key);
        }
    }
}
