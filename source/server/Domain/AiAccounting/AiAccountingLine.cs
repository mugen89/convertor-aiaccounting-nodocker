using System;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // One source row from "AI Acc Analitic.xlsx".
    //
    // Holds the RAW string of every column (exactly as the OCR exported it)
    // plus CoreParser-backed getters for the numeric / date fields. Values
    // are small in count and built once by the parser, so getters parse on
    // demand without the reference-keyed caching SourceContainer uses.
    //
    // Document-level fields (B..P, AI..AR) repeat on every line of a
    // document; line-level fields are Q..Y. The grouping into documents and
    // accounts happens one level up (AiAccountingDocument).
    public class AiAccountingLine
    {
        // 1-based worksheet row this came from (for issue messages / traceability).
        public int SourceRow { get; set; }

        // ===== RAW (as exported by the OCR) =====
        public string GroupIndex { get; set; }        // A
        public string DocType { get; set; }           // B
        public string DocCode { get; set; }           // C
        public string DocNumber { get; set; }         // D
        public string RawDocDate { get; set; }        // E
        public string RawUploadDate { get; set; }     // F
        public string RawFirstExportDate { get; set; }// G
        public string TaxPeriod { get; set; }         // H
        public string CounterpartyName { get; set; }  // I
        public string CounterpartyVat { get; set; }   // J

        public string RevenueAcctCode { get; set; }   // K
        public string RevenueAcctName { get; set; }   // L
        public string AnalyticCode { get; set; }      // M
        public string AnalyticName { get; set; }      // N
        public string RawPostingDate { get; set; }    // P

        public string Kind { get; set; }              // Q
        public string Article { get; set; }           // R
        public string RawQuantity { get; set; }       // S
        public string Currency { get; set; }          // T
        public string RawUnitPrice { get; set; }      // U

        public string RawSellerBase { get; set; }     // V
        public string RawSellerVatPercent { get; set; }// W
        public string RawSellerVat { get; set; }      // X
        public string RawSellerTotal { get; set; }    // Y

        public string VatKind { get; set; }           // Z
        public string JournalCell { get; set; }       // AA

        public string RawBase20 { get; set; }         // AB
        public string RawVat20 { get; set; }          // AC
        public string RawBase9 { get; set; }          // AD
        public string RawVat9 { get; set; }           // AE
        public string RawBaseICS { get; set; }        // AF  (ВОД)
        public string RawBase0 { get; set; }          // AG  (износ - 0%)
        public string RawBaseIntlTransport { get; set; } // AH  (междунар. транспорт - 0%)
        public string RawBaseUntaxedEU { get; set; }  // AI  (необлагаеми доставки в ЕС)
        public string RawBaseUntaxedNonEU { get; set; }// AJ  (необлагаеми доставки извън ЕС)
        public string RawBaseExempt { get; set; }     // AK

        public string PaymentMethod { get; set; }     // AL
        public string DebitAccount { get; set; }      // AM
        public string CashAccount { get; set; }       // AN
        public string CreditOpCode { get; set; }      // AO
        public string CreditOpName { get; set; }      // AP
        public string CashOpCode { get; set; }        // AQ
        public string CashOpName { get; set; }        // AR
        public string Comment { get; set; }           // AS
        public string FolderCode { get; set; }        // AT
        public string OperationName { get; set; }     // AU

        // Web, 2026-12-03: D as the file (or an edit) gave it when it held Greek
        // letters — DocNumber carries them in Latin (GreekLetters). Null otherwise.
        public string DocNumberGreek { get; set; }

        // Every write of D — the parser and the editor — comes here. The same
        // number written again (a column fill) keeps how it came.
        public void SetDocNumber(string value)
        {
            string original;
            string latin = GreekLetters.ToLatin(value, out original);
            if (original == null && string.Equals(latin, DocNumber, StringComparison.Ordinal)) return;
            DocNumber = latin;
            DocNumberGreek = original;
        }

        // ===== PARSED =====
        public DateTime? DocDate => AiAccParse.Date(RawDocDate);
        public DateTime? UploadDate => AiAccParse.Date(RawUploadDate);
        public DateTime? FirstExportDate => AiAccParse.Date(RawFirstExportDate);
        public DateTime? PostingDate => AiAccParse.Date(RawPostingDate);

        public decimal? Quantity => AiAccParse.Dec(RawQuantity);
        public decimal? UnitPrice => AiAccParse.Dec(RawUnitPrice);
        public decimal? SellerBase => AiAccParse.Dec(RawSellerBase);
        public decimal? SellerVat => AiAccParse.Dec(RawSellerVat);
        public decimal? SellerTotal => AiAccParse.Dec(RawSellerTotal);

        public decimal? Base20 => AiAccParse.Dec(RawBase20);
        public decimal? Vat20 => AiAccParse.Dec(RawVat20);
        public decimal? Base9 => AiAccParse.Dec(RawBase9);
        public decimal? Vat9 => AiAccParse.Dec(RawVat9);
        public decimal? BaseICS => AiAccParse.Dec(RawBaseICS);
        public decimal? Base0 => AiAccParse.Dec(RawBase0);
        public decimal? BaseIntlTransport => AiAccParse.Dec(RawBaseIntlTransport);
        public decimal? BaseUntaxedEU => AiAccParse.Dec(RawBaseUntaxedEU);
        public decimal? BaseUntaxedNonEU => AiAccParse.Dec(RawBaseUntaxedNonEU);
        public decimal? BaseExempt => AiAccParse.Dec(RawBaseExempt);

        // Raw cell value for a given source-column index (AiAccountingColumns.*).
        // Used by the review grid to render every output-feeding column and to
        // line cell highlights up with the validator's column coordinates.
        public string RawCell(int column)
        {
            switch (column)
            {
                case AiAccountingColumns.GroupIndex:       return GroupIndex;
                case AiAccountingColumns.DocType:          return DocType;
                case AiAccountingColumns.DocCode:          return DocCode;
                case AiAccountingColumns.DocNumber:        return DocNumber;
                case AiAccountingColumns.DocDate:          return RawDocDate;
                case AiAccountingColumns.TaxPeriod:        return TaxPeriod;
                case AiAccountingColumns.CounterpartyName: return CounterpartyName;
                case AiAccountingColumns.CounterpartyVat:  return CounterpartyVat;
                case AiAccountingColumns.RevenueAcctCode:  return RevenueAcctCode;
                case AiAccountingColumns.RevenueAcctName:  return RevenueAcctName;
                case AiAccountingColumns.AnalyticCode:     return AnalyticCode;
                case AiAccountingColumns.AnalyticName:     return AnalyticName;
                case AiAccountingColumns.PostingDate:      return RawPostingDate;
                case AiAccountingColumns.Kind:             return Kind;
                case AiAccountingColumns.Article:          return Article;
                case AiAccountingColumns.Quantity:         return RawQuantity;
                case AiAccountingColumns.Currency:         return Currency;
                case AiAccountingColumns.UnitPrice:        return RawUnitPrice;
                case AiAccountingColumns.SellerBase:       return RawSellerBase;
                case AiAccountingColumns.SellerVatPercent: return RawSellerVatPercent;
                case AiAccountingColumns.SellerVat:        return RawSellerVat;
                case AiAccountingColumns.SellerTotal:      return RawSellerTotal;
                case AiAccountingColumns.VatKind:          return VatKind;
                case AiAccountingColumns.JournalCell:      return JournalCell;
                case AiAccountingColumns.Base20:           return RawBase20;
                case AiAccountingColumns.Vat20:            return RawVat20;
                case AiAccountingColumns.Base9:            return RawBase9;
                case AiAccountingColumns.Vat9:             return RawVat9;
                case AiAccountingColumns.BaseICS:          return RawBaseICS;
                case AiAccountingColumns.Base0:            return RawBase0;
                case AiAccountingColumns.BaseIntlTransport:return RawBaseIntlTransport;
                case AiAccountingColumns.BaseUntaxedEU:    return RawBaseUntaxedEU;
                case AiAccountingColumns.BaseUntaxedNonEU: return RawBaseUntaxedNonEU;
                case AiAccountingColumns.BaseExempt:       return RawBaseExempt;
                case AiAccountingColumns.PaymentMethod:    return PaymentMethod;
                case AiAccountingColumns.DebitAccount:     return DebitAccount;
                case AiAccountingColumns.CashAccount:      return CashAccount;
                case AiAccountingColumns.CreditOpCode:     return CreditOpCode;
                case AiAccountingColumns.CreditOpName:     return CreditOpName;
                case AiAccountingColumns.CashOpCode:       return CashOpCode;
                case AiAccountingColumns.CashOpName:       return CashOpName;
                case AiAccountingColumns.Comment:          return Comment;
                case AiAccountingColumns.FolderCode:       return FolderCode;
                case AiAccountingColumns.OperationName:    return OperationName;
                default:                                   return null;
            }
        }

        // Inverse of RawCell — write a raw value back into the column's field.
        // Used by the fix-issues grid; parsed getters re-derive from the raw
        // string, so setting the raw value is enough.
        public void SetRawCell(int column, string value)
        {
            switch (column)
            {
                case AiAccountingColumns.GroupIndex:       GroupIndex = value; break;
                case AiAccountingColumns.DocType:          DocType = value; break;
                case AiAccountingColumns.DocCode:          DocCode = value; break;
                case AiAccountingColumns.DocNumber:        SetDocNumber(value); break;
                case AiAccountingColumns.DocDate:          RawDocDate = value; break;
                case AiAccountingColumns.TaxPeriod:        TaxPeriod = value; break;
                case AiAccountingColumns.CounterpartyName: CounterpartyName = value; break;
                case AiAccountingColumns.CounterpartyVat:  CounterpartyVat = value; break;
                case AiAccountingColumns.RevenueAcctCode:  RevenueAcctCode = value; break;
                case AiAccountingColumns.RevenueAcctName:  RevenueAcctName = value; break;
                case AiAccountingColumns.AnalyticCode:     AnalyticCode = value; break;
                case AiAccountingColumns.AnalyticName:     AnalyticName = value; break;
                case AiAccountingColumns.PostingDate:      RawPostingDate = value; break;
                case AiAccountingColumns.Kind:             Kind = value; break;
                case AiAccountingColumns.Article:          Article = value; break;
                case AiAccountingColumns.Quantity:         RawQuantity = value; break;
                case AiAccountingColumns.Currency:         Currency = value; break;
                case AiAccountingColumns.UnitPrice:        RawUnitPrice = value; break;
                case AiAccountingColumns.SellerBase:       RawSellerBase = value; break;
                case AiAccountingColumns.SellerVatPercent: RawSellerVatPercent = value; break;
                case AiAccountingColumns.SellerVat:        RawSellerVat = value; break;
                case AiAccountingColumns.SellerTotal:      RawSellerTotal = value; break;
                case AiAccountingColumns.VatKind:          VatKind = value; break;
                case AiAccountingColumns.JournalCell:      JournalCell = value; break;
                case AiAccountingColumns.Base20:           RawBase20 = value; break;
                case AiAccountingColumns.Vat20:            RawVat20 = value; break;
                case AiAccountingColumns.Base9:            RawBase9 = value; break;
                case AiAccountingColumns.Vat9:             RawVat9 = value; break;
                case AiAccountingColumns.BaseICS:          RawBaseICS = value; break;
                case AiAccountingColumns.Base0:            RawBase0 = value; break;
                case AiAccountingColumns.BaseIntlTransport:RawBaseIntlTransport = value; break;
                case AiAccountingColumns.BaseUntaxedEU:    RawBaseUntaxedEU = value; break;
                case AiAccountingColumns.BaseUntaxedNonEU: RawBaseUntaxedNonEU = value; break;
                case AiAccountingColumns.BaseExempt:       RawBaseExempt = value; break;
                case AiAccountingColumns.PaymentMethod:    PaymentMethod = value; break;
                case AiAccountingColumns.DebitAccount:     DebitAccount = value; break;
                case AiAccountingColumns.CashAccount:      CashAccount = value; break;
                case AiAccountingColumns.CreditOpCode:     CreditOpCode = value; break;
                case AiAccountingColumns.CreditOpName:     CreditOpName = value; break;
                case AiAccountingColumns.CashOpCode:       CashOpCode = value; break;
                case AiAccountingColumns.CashOpName:       CashOpName = value; break;
                case AiAccountingColumns.Comment:          Comment = value; break;
                case AiAccountingColumns.FolderCode:       FolderCode = value; break;
                case AiAccountingColumns.OperationName:    OperationName = value; break;
            }
        }

        // Convenience for tree labels.
        public string ShortLabel
        {
            get
            {
                string art = AiAccParse.Norm(Article) ?? "(без артикул)";
                string tot = SellerTotal?.ToString("0.00") ?? AiAccParse.Norm(RawSellerTotal) ?? "";
                return tot.Length > 0 ? art + "  —  " + tot : art;
            }
        }

        // Read-only field dump for the inspector form.
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Ред (source row): " + SourceRow);
            sb.AppendLine("Вид: " + (AiAccParse.Norm(Kind) ?? "—"));
            sb.AppendLine("Артикул: " + (AiAccParse.Norm(Article) ?? "—"));
            sb.AppendLine("Количество: " + (Quantity?.ToString() ?? "—"));
            sb.AppendLine("Валута: " + (AiAccParse.Norm(Currency) ?? "—"));
            sb.AppendLine("Единична цена: " + (UnitPrice?.ToString() ?? "—"));
            sb.AppendLine();
            sb.AppendLine("Данъчна основа (продавач): " + (SellerBase?.ToString("0.00") ?? "—"));
            sb.AppendLine("% ДДС: " + (AiAccParse.Norm(RawSellerVatPercent) ?? "—"));
            sb.AppendLine("ДДС: " + (SellerVat?.ToString("0.00") ?? "—"));
            sb.AppendLine("Обща сума: " + (SellerTotal?.ToString("0.00") ?? "—"));
            sb.AppendLine("Вид на ДДС: " + (AiAccParse.Norm(VatKind) ?? "—"));
            sb.AppendLine("Клетка дневник продажби: " + (AiAccParse.Norm(JournalCell) ?? "—"));
            sb.AppendLine();
            sb.AppendLine("ДО 20%/9%/ВОД/износ 0%/освободени: "
                + Fmt(Base20) + " / " + Fmt(Base9) + " / " + Fmt(BaseICS)
                + " / " + Fmt(Base0) + " / " + Fmt(BaseExempt));
            sb.AppendLine("ДО межд.транспорт/необл.ЕС/необл.извън ЕС: "
                + Fmt(BaseIntlTransport) + " / " + Fmt(BaseUntaxedEU)
                + " / " + Fmt(BaseUntaxedNonEU));
            sb.AppendLine();
            sb.AppendLine("Сметка приход (код / име): "
                + (AiAccParse.Norm(RevenueAcctCode) ?? "—") + " / " + (AiAccParse.Norm(RevenueAcctName) ?? "—"));
            sb.AppendLine("Крайна аналитичност (код / име): "
                + (AiAccParse.Norm(AnalyticCode) ?? "—") + " / " + (AiAccParse.Norm(AnalyticName) ?? "—"));
            sb.AppendLine();
            sb.AppendLine("Начин на плащане: " + (AiAccParse.Norm(PaymentMethod) ?? "—"));
            sb.AppendLine("Дт сметка: " + (AiAccParse.Norm(DebitAccount) ?? "—"));
            sb.AppendLine("Кт операция (код / име): "
                + (AiAccParse.Norm(CreditOpCode) ?? "—") + " / " + (AiAccParse.Norm(CreditOpName) ?? "—"));
            sb.AppendLine("Операция / шаблон: " + (AiAccParse.Norm(OperationName) ?? "—"));
            sb.AppendLine("Папка (код): " + (AiAccParse.Norm(FolderCode) ?? "—"));
            return sb.ToString();
        }

        private static string Fmt(decimal? d) => d?.ToString("0.00") ?? "—";
    }
}
