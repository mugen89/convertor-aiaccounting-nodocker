namespace SchetiSalesConvertor
{
    public class DocumentTypeTranslator
    {
        private readonly IDocumentTypeProvider _provider;

        public DocumentTypeTranslator(IDocumentTypeProvider provider)
        {
            _provider = provider;
        }

        // Since „Номенклатура документи" (2026-11-17) every converter resolves
        // through the account's list — DocTypeNomenclature.Resolve has the rules
        // (exact checks, then code / name, then the „съдържа" checks in order,
        // which are the keywords this method used to walk, in the same order).
        // Kept as the entry point of Services.DocumentTypeTranslator.
        public DocumentTypeDefinition Translate(string rawValue)
        {
            return DocTypes.Current.Translate(rawValue);
        }
    }
}
