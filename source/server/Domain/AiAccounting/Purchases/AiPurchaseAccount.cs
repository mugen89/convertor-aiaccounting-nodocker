namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // One distinct DEBIT account (expense/goods) in a purchase document's Row 2.
    //
    // A document's lines collapse into one account per distinct (col K + col M);
    // the operation (col AK / AL) is captured on FIRST occurrence. The document
    // promotes the biggest-net account's operation to the statement's main
    // operation (Row 2 op code + Row 3 VidStock).
    // Implements the shared emitter's account contract (IPurchaseEmitAccount)
    // so PurchaseFileEmitter can write this lane's Row 2 debit blocks — the
    // four members it needs (AccountCode / SubAccount / Net / Quantity) already
    // existed with exactly these names and types.
    public class AiPurchaseAccount : SchetiSalesConvertor.Purchases.IPurchaseEmitAccount
    {
        public string AccountCode { get; set; }   // K
        public string SubAccount { get; set; }    // M (empty when none)

        public string OperationCode { get; set; } // AK (first occurrence)
        public string OperationName { get; set; } // AL (first occurrence)

        public decimal Net { get; private set; }        // Σ foundation (net for full/partial)
        public decimal Vat { get; private set; }         // Σ reclaimable VAT
        public decimal Gross { get; private set; }
        public decimal Quantity { get; private set; }
        public int LineCount { get; private set; }

        public string Key => (AccountCode ?? "") + "|" + (SubAccount ?? "");

        public void Observe(decimal net, decimal vat, decimal gross, decimal qty,
                            string opCode, string opName)
        {
            Net += net; Vat += vat; Gross += gross; Quantity += qty; LineCount++;

            if (string.IsNullOrEmpty(OperationCode) && !string.IsNullOrEmpty(opCode))
                OperationCode = opCode;
            if (string.IsNullOrEmpty(OperationName) && !string.IsNullOrEmpty(opName))
                OperationName = opName;
        }
    }
}
