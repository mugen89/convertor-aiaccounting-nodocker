using System.Collections.Generic;
using System.Linq;


namespace SchetiSalesConvertor
{
    public static class DocumentTypeDefinitions
    {
        // Was „TEMP: will be user-defined later" — three types fixed in code,
        // matched by keyword (кредит/cred → 3, дебит/debit → 2,
        // фактура/inv/aggr → 1, in that order). It is user-defined now: the
        // account's „Номенклатура документи" (DocTypeNomenclature), whose
        // default checks are exactly those keywords, in the same order.
        //
        // The types of the current account's list, for the provider interface.
        public static List<DocumentTypeDefinition> All => DocTypes.Current.Types.ToList();
    }
}
