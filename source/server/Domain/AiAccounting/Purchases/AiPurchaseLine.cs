using System.Data;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // One source row of the purchases OCR export. Raw strings + AiAccParse-backed
    // getters. Document-level fields (B..P, AH..AQ) repeat across a document's
    // lines; line-level fields are Q..AG. Grouping happens in AiPurchaseParser.
    public class AiPurchaseLine
    {
        public int SourceRow { get; set; }   // 1-based worksheet row (traceability)

        // ===== RAW =====
        public string GroupIndex { get; set; }
        public string DocCode { get; set; }
        public string DocNumber { get; set; }
        public string RawDocDate { get; set; }
        public string TaxPeriod { get; set; }
        public string SupplierName { get; set; }
        public string SupplierVat { get; set; }

        public string AcctCode { get; set; }        // K  debit account
        public string AcctName { get; set; }
        public string AnalyticCode { get; set; }     // M
        public string AnalyticName { get; set; }

        public string Kind { get; set; }
        public string Article { get; set; }
        public string RawQuantity { get; set; }      // S
        public string RawSellerBase { get; set; }    // V
        public string RawSellerVat { get; set; }     // X
        public string RawSellerTotal { get; set; }   // Y

        public string Treatment { get; set; }        // Z
        public string RawNoCredit { get; set; }      // AB
        public string RawFullNet { get; set; }       // AC
        public string RawFullVat { get; set; }       // AD
        public string RawPartNet { get; set; }       // AE
        public string RawPartVat { get; set; }       // AF
        public string RawNoDiary { get; set; }       // AG

        public string Payment { get; set; }          // AH
        public string PayableAccount { get; set; }   // AI
        public string CashAccount { get; set; }      // AJ
        public string OperationCode { get; set; }    // AK
        public string OperationName { get; set; }    // AL
        public string CashOpCode { get; set; }       // AM
        public string CashOpName { get; set; }       // AN
        public string Comment { get; set; }          // AO
        public string FolderCode { get; set; }       // AP

        // The invoice's currency (EUR / USD / …). On the FOREIGN export
        // (AiForeignPurchaseParser) the amounts above are EUR and these two keep
        // the invoice's own: the code and the total in it. The ordinary export
        // has only the code (T, read since 2026-12-15) — the amounts above ARE
        // in that currency (AiPurchaseDocument.Conversion).
        public string Currency { get; set; }          // U  Валута (ordinary: T)
        public string RawCurrencyTotal { get; set; }  // Z  Обща сума продавач, in that currency (foreign only)

        // Web, 2026-12-03: D as the file (or an edit) gave it when it held Greek
        // letters — DocNumber carries them in Latin (GreekLetters). Null otherwise.
        public string DocNumberGreek { get; set; }

        // Every write of D — the parsers and the editor — comes here. The same
        // number written again (a column fill) keeps how it came.
        public void SetDocNumber(string value)
        {
            string original;
            string latin = GreekLetters.ToLatin(value, out original);
            if (original == null && string.Equals(latin, DocNumber, System.StringComparison.Ordinal)) return;
            DocNumber = latin;
            DocNumberGreek = original;
        }

        // ===== PARSED =====
        public decimal Quantity   => AiAccParse.Dec(RawQuantity) ?? 0m;
        public decimal SellerBase => AiAccParse.Dec(RawSellerBase) ?? 0m;   // V
        public decimal SellerVat  => AiAccParse.Dec(RawSellerVat) ?? 0m;    // X
        public decimal SellerTotal=> AiAccParse.Dec(RawSellerTotal) ?? 0m;  // Y
        public decimal CurrencyTotal => AiAccParse.Dec(RawCurrencyTotal) ?? 0m;  // foreign Z

        public decimal NoCredit => AiAccParse.Dec(RawNoCredit) ?? 0m;   // AB
        public decimal FullNet  => AiAccParse.Dec(RawFullNet) ?? 0m;    // AC
        public decimal FullVat  => AiAccParse.Dec(RawFullVat) ?? 0m;    // AD
        public decimal PartNet  => AiAccParse.Dec(RawPartNet) ?? 0m;    // AE
        public decimal PartVat  => AiAccParse.Dec(RawPartVat) ?? 0m;    // AF

        // A line the VBA marks Internal_Valid_Row = False: base, VAT and total all
        // zero. Such rows still aggregate (their quantity counts) but are excluded
        // from the document's DDS-case / Different_base determination.
        public bool IsValueRow => !(SellerBase == 0m && SellerVat == 0m && SellerTotal == 0m);

        // Row-level VAT-credit case (VBA Define_Row_DDS_Case):
        //   0  = без кредит (no credit)      : x>0, y=0, z=0
        //   1  = пълен кредит (full)         : x=0, y>0, z=0
        //   2  = частичен кредит (partial)   : x=0, y=0, z>0
        //  -1  = различна основа (all zero)  : x=0, y=0, z=0
        //   3  = смесен (mixed)              : otherwise
        public int RowCase
        {
            get
            {
                decimal x = Abs(NoCredit);
                decimal y = Abs(FullNet) + Abs(FullVat);
                decimal z = Abs(PartNet) + Abs(PartVat);
                if (x > 0 && y == 0 && z == 0) return 0;
                if (x == 0 && y > 0 && z == 0) return 1;
                if (x == 0 && y == 0 && z > 0) return 2;
                if (x == 0 && y == 0 && z == 0) return -1;
                return 3;
            }
        }

        // Foundation/tax/total this line contributes to its debit account. Full &
        // partial credit split net/VAT/gross; other cases carry the gross as the
        // base with no reclaimable VAT. Signs come straight from the source.
        public decimal Foundation => (RowCase == 1 || RowCase == 2) ? SellerBase : SellerTotal;
        public decimal Tax        => (RowCase == 1 || RowCase == 2) ? SellerVat : 0m;
        public decimal Total      => SellerTotal;

        private static decimal Abs(decimal v) => v < 0 ? -v : v;

        // ===== GENERIC COLUMN ACCESS (fix editor) =====
        // Read/write a raw field by its AiPurchaseColumns index so the master-detail
        // fix grid can bind and edit lines generically (mirror of the sales line's
        // RawCell/SetRawCell). Only the columns surfaced in the editor are mapped;
        // anything else reads null / is ignored on write.
        public string RawCell(int index)
        {
            switch (index)
            {
                case AiPurchaseColumns.GroupIndex:       return GroupIndex;
                case AiPurchaseColumns.DocCode:          return DocCode;
                case AiPurchaseColumns.DocNumber:        return DocNumber;
                case AiPurchaseColumns.DocDate:          return RawDocDate;
                case AiPurchaseColumns.TaxPeriod:        return TaxPeriod;
                case AiPurchaseColumns.SupplierName:     return SupplierName;
                case AiPurchaseColumns.SupplierVat:      return SupplierVat;
                case AiPurchaseColumns.AcctCode:         return AcctCode;
                case AiPurchaseColumns.AcctName:         return AcctName;
                case AiPurchaseColumns.AnalyticCode:     return AnalyticCode;
                case AiPurchaseColumns.AnalyticName:     return AnalyticName;
                case AiPurchaseColumns.Kind:             return Kind;
                case AiPurchaseColumns.Article:          return Article;
                case AiPurchaseColumns.Quantity:         return RawQuantity;
                case AiPurchaseColumns.Currency:         return Currency;
                case AiPurchaseColumns.CurrencyTotal:    return RawCurrencyTotal;
                case AiPurchaseColumns.SellerBase:       return RawSellerBase;
                case AiPurchaseColumns.SellerVat:        return RawSellerVat;
                case AiPurchaseColumns.SellerTotal:      return RawSellerTotal;
                case AiPurchaseColumns.Treatment:        return Treatment;
                case AiPurchaseColumns.NoCredit:         return RawNoCredit;
                case AiPurchaseColumns.FullCreditNet:    return RawFullNet;
                case AiPurchaseColumns.FullCreditVat:    return RawFullVat;
                case AiPurchaseColumns.PartialCreditNet: return RawPartNet;
                case AiPurchaseColumns.PartialCreditVat: return RawPartVat;
                case AiPurchaseColumns.NoDiary:          return RawNoDiary;
                case AiPurchaseColumns.Payment:          return Payment;
                case AiPurchaseColumns.PayableAccount:   return PayableAccount;
                case AiPurchaseColumns.CashAccount:      return CashAccount;
                case AiPurchaseColumns.OperationCode:    return OperationCode;
                case AiPurchaseColumns.OperationName:    return OperationName;
                case AiPurchaseColumns.CashOpCode:       return CashOpCode;
                case AiPurchaseColumns.CashOpName:       return CashOpName;
                case AiPurchaseColumns.Comment:          return Comment;
                case AiPurchaseColumns.FolderCode:       return FolderCode;
                default:                                 return null;
            }
        }

        public void SetRawCell(int index, string value)
        {
            switch (index)
            {
                case AiPurchaseColumns.GroupIndex:       GroupIndex = value; break;
                case AiPurchaseColumns.DocCode:          DocCode = value; break;
                case AiPurchaseColumns.DocNumber:        SetDocNumber(value); break;
                case AiPurchaseColumns.DocDate:          RawDocDate = value; break;
                case AiPurchaseColumns.TaxPeriod:        TaxPeriod = value; break;
                case AiPurchaseColumns.SupplierName:     SupplierName = value; break;
                case AiPurchaseColumns.SupplierVat:      SupplierVat = value; break;
                case AiPurchaseColumns.AcctCode:         AcctCode = value; break;
                case AiPurchaseColumns.AcctName:         AcctName = value; break;
                case AiPurchaseColumns.AnalyticCode:     AnalyticCode = value; break;
                case AiPurchaseColumns.AnalyticName:     AnalyticName = value; break;
                case AiPurchaseColumns.Kind:             Kind = value; break;
                case AiPurchaseColumns.Article:          Article = value; break;
                case AiPurchaseColumns.Quantity:         RawQuantity = value; break;
                case AiPurchaseColumns.Currency:         Currency = value; break;
                case AiPurchaseColumns.CurrencyTotal:    RawCurrencyTotal = value; break;
                case AiPurchaseColumns.SellerBase:       RawSellerBase = value; break;
                case AiPurchaseColumns.SellerVat:        RawSellerVat = value; break;
                case AiPurchaseColumns.SellerTotal:      RawSellerTotal = value; break;
                case AiPurchaseColumns.Treatment:        Treatment = value; break;
                case AiPurchaseColumns.NoCredit:         RawNoCredit = value; break;
                case AiPurchaseColumns.FullCreditNet:    RawFullNet = value; break;
                case AiPurchaseColumns.FullCreditVat:    RawFullVat = value; break;
                case AiPurchaseColumns.PartialCreditNet: RawPartNet = value; break;
                case AiPurchaseColumns.PartialCreditVat: RawPartVat = value; break;
                case AiPurchaseColumns.NoDiary:          RawNoDiary = value; break;
                case AiPurchaseColumns.Payment:          Payment = value; break;
                case AiPurchaseColumns.PayableAccount:   PayableAccount = value; break;
                case AiPurchaseColumns.CashAccount:      CashAccount = value; break;
                case AiPurchaseColumns.OperationCode:    OperationCode = value; break;
                case AiPurchaseColumns.OperationName:    OperationName = value; break;
                case AiPurchaseColumns.CashOpCode:       CashOpCode = value; break;
                case AiPurchaseColumns.CashOpName:       CashOpName = value; break;
                case AiPurchaseColumns.Comment:          Comment = value; break;
                case AiPurchaseColumns.FolderCode:       FolderCode = value; break;
                default: break;
            }
        }

        internal static string Cell(DataRow row, int index)
        {
            if (row == null || index < 0 || index >= row.ItemArray.Length) return null;
            return CellText.Of(row[index]);
        }
    }
}
