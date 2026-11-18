namespace SchetiSalesConvertor
{
    // Per-client VAT dictionary entry. The translator pattern is intentionally
    // simple: when a SourceContainer's CounterpartyVAT matches VatSearch
    // (case-insensitive, trimmed), it is replaced with VatSubstitute.
    // CounterpartyName is optional — purely descriptive, shown in the
    // management form so the user can verify which counterparty a substitution
    // belongs to without leaving the dialog.
    public class VatSubstitution
    {
        // 0 = not yet persisted. Set by ClientRepository.Save.
        public long Id { get; set; }

        public string VatSearch { get; set; }
        public string VatSubstitute { get; set; }
        public string CounterpartyName { get; set; }

        public VatSubstitution() { }

        public VatSubstitution(string vatSearch, string vatSubstitute, string counterpartyName = "")
        {
            VatSearch = vatSearch ?? string.Empty;
            VatSubstitute = vatSubstitute ?? string.Empty;
            CounterpartyName = counterpartyName ?? string.Empty;
        }
    }
}
