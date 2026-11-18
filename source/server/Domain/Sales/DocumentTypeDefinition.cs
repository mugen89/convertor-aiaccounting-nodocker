using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    // One type of the account's „Номенклатура документи" (DocTypeNomenclature).
    public class DocumentTypeDefinition
    {
        public string Name { get; }
        // Vestigial since the nomenclature (2026-11-17): the text checks are the
        // list's own (DocTypeNomenclature.Checks), so this is always empty.
        public List<string> Keywords { get; }

        public int DocCode { get; set; }
        public int SchetiCode { get; set; }

        // „Отрицателни суми" — a credit note: the sales file and the protocols
        // converter write its amounts with a minus (3, 13 and 23 by default).
        public bool Negative { get; set; }

        public DocumentTypeDefinition(string name, List<string> keywords)
        {
            Name = name;
            Keywords = keywords;
        }
    }
}
