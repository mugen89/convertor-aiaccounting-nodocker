using System.Collections.Generic;

namespace SchetiSalesConvertor.Foreign
{
    // Canonical list of fields a „Чуждестранни документи" import template can
    // map to.
    //
    // ===== It is the UNION of the other two =====
    // The source file is a list of supplier documents — usually the very same
    // file the purchases module reads. What this module needs on top is the
    // classification column the протоколи module reads („Маркер", and the free-
    // text „Основание" beside it), because one import has to feed both outputs.
    //
    // The labels match the purchases and протоколи dialogs verbatim wherever the
    // three mean the same thing („№ документ", „Дата документ", „Доставчик",
    // „ЕИК", „ДДС №", „Без ДДС", „ДДС", „Сума Общо", „Маркер"), so a user who
    // has mapped this file in either module recognises every target here.
    //
    // Reuses DynamicTargetField / DynamicTargetKind from the sales module —
    // those types are pure description (key, label, how-optional) with nothing
    // sales-specific in them, which is also why the shared TargetRow mapping
    // control works here unchanged.
    //
    // The template STORE is separate (ForeignImportTemplates), so a template of
    // this module can never turn up in the sales, purchases or протоколи
    // dropdowns mapping fields that do not exist there.
    //
    // Keys are persisted verbatim in ForeignImportTemplateMappings.TargetField,
    // so renaming one orphans existing templates.
    //
    // ===== Deliberately NOT mappable =====
    //   Дт/Кт сметки, аналитичност, ДДС третиране  — from the client's
    //       начини-на-плащане dictionary and its default третиране.
    //   Ставка на протокола                        — from the client default,
    //       picked per row from 20 / 9 / 0. The file's own «ДДС» is an input for
    //       finding the document total, never the протокол's tax.
    //   № и дата на протокола                      — produced, not read: the
    //       number comes from the client's „последен използван №", the date from
    //       the document's own (or one batch date).
    //   Счетоводните дати                          — derived / batch-wide.
    //   БГ контрагент                              — derived from the ДДС №, and
    //       correctable per row. It decides the shape of BOTH outputs, so it is
    //       a judgement the module makes and shows, not a column a file asserts.
    public static class ForeignDynamicTargetFields
    {
        public const string DocTypeStr        = "DocTypeStr";
        public const string DocID             = "DocID";
        public const string RawDocDate        = "RawDocDate";
        public const string TaxPeriod         = "TaxPeriod";
        public const string SupplierName      = "SupplierName";
        public const string SupplierEIK       = "SupplierEIK";
        public const string SupplierVAT       = "SupplierVAT";
        public const string RawAmountTotal    = "RawAmountTotal";
        public const string RawAmountTax      = "RawAmountTax";
        public const string RawAmountNet      = "RawAmountNet";
        public const string RawQuantity       = "RawQuantity";
        public const string RawPaymentType    = "RawPaymentType";
        public const string Comment           = "Comment";

        // ===== протокол-only =====
        public const string Marker            = "Marker";
        public const string GroundLabel       = "GroundLabel";
        public const string ProtocolComment   = "ProtocolComment";

        // Display order in the mapping form. Grouped mandatory-first as a visual
        // aid; DynamicTargetKind is what actually drives validation.
        public static readonly List<DynamicTargetField> All = new List<DynamicTargetField>
        {
            new DynamicTargetField(DocTypeStr,     "Тип документ",     DynamicTargetKind.Mandatory),
            new DynamicTargetField(DocID,          "№ документ",       DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawDocDate,     "Дата документ",    DynamicTargetKind.Mandatory),
            new DynamicTargetField(SupplierName,   "Доставчик",        DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountTotal, "Сума Общо",        DynamicTargetKind.Mandatory),
            new DynamicTargetField(RawAmountTax,   "ДДС",              DynamicTargetKind.Mandatory),

            // Unmapped → computed as Общо − ДДС inside the importer.
            new DynamicTargetField(RawAmountNet,   "Без ДДС",          DynamicTargetKind.OptionalWithFallback),

            // ===== ДДС № — the field this module hangs on =====
            //
            // Unmapped (or blank on a row) → copied from the ЕИК, with the amber
            // tint and a post-import warning, exactly as on the other two lanes.
            //
            // ⚠ On THIS module that fallback is far more than cosmetic. It
            // writes a bare 9- or 13-digit value, and a bare 9/13-digit value
            // reads as БЪЛГАРСКИ — so on a file where the column is unmapped
            // EVERY document looks domestic: no протокол is produced at all, and
            // the покупки file books input VAT that no supplier ever charged.
            // Generate refuses an empty протоколи result and says exactly this.
            new DynamicTargetField(SupplierVAT,    "ДДС №",            DynamicTargetKind.VatWithWarning),

            new DynamicTargetField(SupplierEIK,    "ЕИК",              DynamicTargetKind.OptionalSetLater),
            new DynamicTargetField(RawPaymentType, "Начин на плащане", DynamicTargetKind.OptionalSetLater),

            // ===== класификация на протокола =====
            //
            // Маркерът е кодът на клиента, съпоставен в „Настройки" →
            // „Основания и маркери". Optional: a file with no such column still
            // imports and every чужд документ arrives unclassified, which the
            // grid tints and Generate refuses — the quick-fill setter handles a
            // whole batch in one go.
            new DynamicTargetField(Marker,         "Маркер",           DynamicTargetKind.OptionalVisibility),

            // Основание as free text, matched against the rule-set names. Loses
            // to the маркер, which is a code with a definition behind it.
            new DynamicTargetField(GroundLabel,    "Основание",        DynamicTargetKind.OptionalVisibility),

            new DynamicTargetField(TaxPeriod,      "Данъчен период",   DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(RawQuantity,    "Количество",       DynamicTargetKind.OptionalVisibility),

            // Two comments, because the two documents say different things: the
            // покупки STTV describes the purchase, the протокол's names the
            // invoice being self-charged. Leaving the second unmapped lets it be
            // auto-built („ф. 1234 от 03.09.2026"), which is the normal case.
            new DynamicTargetField(Comment,          "Коментар (разходи)",   DynamicTargetKind.OptionalVisibility),
            new DynamicTargetField(ProtocolComment,  "Коментар (протокол)",  DynamicTargetKind.OptionalVisibility),
        };

        public static DynamicTargetField Find(string key)
        {
            return All.Find(f => f.Key == key);
        }

        public static bool Maps(ImportTemplate template, string targetField)
        {
            if (template == null || template.Mappings == null) return false;
            foreach (var m in template.Mappings)
                if (m != null && m.TargetField == targetField) return true;
            return false;
        }
    }
}
