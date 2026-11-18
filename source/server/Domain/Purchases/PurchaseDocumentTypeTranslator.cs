namespace SchetiSalesConvertor.Purchases
{
    // Resolves a purchases row's raw document-type text to a Scheti document
    // type.
    //
    // Before „Номенклатура документи" (2026-11-17) this was the purchases'
    // own translator: the supplier-side abbreviations the VBA reference parses
    // (Mod_Enums.Assign_Enums_By_String — „КИ" → 3, „ДИ" → 2, „Ф" / „ФК" /
    // „ФА" → 1) as WHOLE-VALUE matches, then the shared keyword translator.
    // Whole-value, because a two-letter stem like „ди" matched with CONTAINS
    // would fire on any text that merely has those letters („Студио",
    // „Кредитни услуги").
    //
    // Those abbreviations are now the default „е точно" checks of the
    // account's list (DocTypeNomenclature), which every converter shares — so
    // this is a plain pass-through, kept for its callers.
    public static class PurchaseDocumentTypeTranslator
    {
        public static DocumentTypeDefinition Translate(string rawValue)
        {
            return DocTypes.Current.Translate(rawValue);
        }
    }
}
