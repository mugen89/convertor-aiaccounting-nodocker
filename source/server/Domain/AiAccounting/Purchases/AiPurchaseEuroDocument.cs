using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // A purchase in another currency as the file books it: in euro (web,
    // 2026-12-15 — „Вид Доставчик" on „Разходи").
    //
    // The ordinary export gives the amounts in the invoice's currency (col T)
    // and no total in euro, while the foreign one has both. So here they are
    // worked out: every amount ÷ the rate of the document date (units of the
    // currency for one euro — AiPurchaseDocument.Conversion), which is how AI
    // Accounting itself fills the foreign export's „Обща сума евро". The total
    // in the currency goes beside them on the payable (CurrencyAmount), as on
    // the foreign lane, and Счетоводство Плюс derives the rate from the two.
    //
    // The cents: the total and the VAT are rounded on their own. The accounts,
    // and the diary's amounts, are then made to add up to them wherever they add
    // up in the export (Fit), so the statement balances and the diary says the
    // same as it. A gap that is in the export itself stays visible, as in every
    // other document.
    //
    // Everything else is the document's own, so PurchaseFileEmitter writes it
    // like any other.
    public sealed class AiPurchaseEuroDocument : IPurchaseEmitDocument
    {
        // The writer's tolerance for rounding (PurchaseFileEmitter.EqualizeDebits),
        // in euro: a bigger gap is in the export.
        private const decimal Tolerance = 0.05m;

        private readonly AiPurchaseDocument _doc;
        private readonly List<IPurchaseEmitAccount> _accounts = new List<IPurchaseEmitAccount>();

        // The document as the file books it: itself, unless it is in another
        // currency and has a rate.
        public static IPurchaseEmitDocument For(AiPurchaseDocument doc)
        {
            return doc.Conversion?.PerEuro == null ? (IPurchaseEmitDocument)doc : new AiPurchaseEuroDocument(doc);
        }

        public AiPurchaseEuroDocument(AiPurchaseDocument doc)
        {
            _doc = doc;
            decimal perEuro = doc.Conversion.PerEuro.Value;
            Func<decimal, decimal> euro = v => v / perEuro;
            Func<decimal, decimal, bool> same = (a, b) => Math.Abs(a - b) / perEuro <= Tolerance;

            SumGross = Round2(euro(doc.SumGross));
            SumTax = Round2(euro(doc.SumTax));

            // Row 2: the expense accounts and the VAT against the payable.
            decimal bookedTax = doc.DdsAccountExists ? SumTax : 0m;
            bool balanced = same(doc.SumNet + (doc.DdsAccountExists ? doc.SumTax : 0m), doc.SumGross);
            var nets = Fit(doc.Accounts.Select(a => euro(a.Net)).ToArray(), balanced ? SumGross - bookedTax : (decimal?)null);
            for (int i = 0; i < doc.Accounts.Count; i++)
            {
                var a = doc.Accounts[i];
                _accounts.Add(new Account
                {
                    AccountCode = a.AccountCode,
                    SubAccount = a.SubAccount,
                    Net = nets[i],
                    Gross = Round2(euro(a.Gross)),
                    Quantity = a.Quantity,
                });
            }
            SumNet = nets.Sum();

            // Row 3: the VAT credit's amounts (AB … AF).
            decimal split = doc.AggrNoCredit + doc.AggrFullNet + doc.AggrFullVat + doc.AggrPartNet + doc.AggrPartVat;
            bool empty = doc.AggrNoCredit == 0m && doc.AggrFullNet == 0m && doc.AggrFullVat == 0m
                      && doc.AggrPartNet == 0m && doc.AggrPartVat == 0m;
            SplitAddsUp = empty || same(split, doc.SumGross);

            var vat = Fit(new[] { euro(doc.AggrFullVat), euro(doc.AggrPartVat) },
                          same(doc.AggrFullVat + doc.AggrPartVat, doc.SumTax) ? SumTax : (decimal?)null);
            var bases = Fit(new[] { euro(doc.AggrNoCredit), euro(doc.AggrFullNet), euro(doc.AggrPartNet) },
                            !empty && SplitAddsUp ? SumGross - vat.Sum() : (decimal?)null);
            AggrFullVat = vat[0];
            AggrPartVat = vat[1];
            AggrNoCredit = bases[0];
            AggrFullNet = bases[1];
            AggrPartNet = bases[2];
        }

        // The VAT credit's amounts add up to the document's total, i.e. they are
        // in its currency too. When not, nobody can say what they are in — the
        // web lane makes it a problem (AiPurchasesCurrency) rather than guess.
        public bool SplitAddsUp { get; }

        public decimal SumNet { get; }

        // ===== in euro =====
        public IEnumerable<IPurchaseEmitAccount> EmitAccounts => _accounts;
        public decimal SumTax { get; }
        public decimal SumGross { get; }
        public decimal AggrNoCredit { get; }
        public decimal AggrFullNet { get; }
        public decimal AggrFullVat { get; }
        public decimal AggrPartNet { get; }
        public decimal AggrPartVat { get; }

        // ===== in the invoice's currency =====
        public decimal? CurrencyAmount => _doc.Conversion.Amount;

        // ===== the document's own =====
        public string RawDocDate => _doc.RawDocDate;
        public string TaxPeriod => _doc.TaxPeriod;
        public string RawAccountingDate => _doc.RawAccountingDate;
        public string DocCode => _doc.DocCode;
        public string DocNumber => _doc.DocNumber;
        public string SupplierVat => _doc.SupplierVat;
        public bool? IsBulgarianOverride => _doc.IsBulgarianOverride;
        public string SupplierName => _doc.SupplierName;
        public string FolderCode => _doc.FolderCode;
        public decimal SumQty => _doc.SumQty;
        public bool DdsAccountExists => _doc.DdsAccountExists;
        public string PayableAccount => _doc.PayableAccount;
        public string MainOperationCode => _doc.MainOperationCode;
        public bool EmitRow3 => _doc.EmitRow3;
        public string MainOperationName => _doc.MainOperationName;
        public string DdsVid => _doc.DdsVid;
        public bool DifferentBase => _doc.DifferentBase;
        public string K8a => _doc.K8a;
        public bool EmitSttv => _doc.EmitSttv;
        public int DiaryIndex => _doc.DiaryIndex;
        public string Comment => _doc.Comment;
        public bool IsCash => _doc.IsCash;
        public string CashOpCode => _doc.CashOpCode;
        public string CashAccount => _doc.CashAccount;

        private sealed class Account : IPurchaseEmitAccount
        {
            public string AccountCode { get; set; }
            public string SubAccount { get; set; }
            public decimal Net { get; set; }
            public decimal Gross { get; set; }
            public decimal Quantity { get; set; }
        }

        private static decimal Round2(decimal v)
        {
            return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }

        // The amounts to the cent. With a total, the cents their rounding left
        // over go to them one by one, first to the one it moved the furthest the
        // other way, so that they add up to it. At most a cent each: rounding
        // never leaves more, and what is over it is not rounding.
        private static decimal[] Fit(decimal[] amounts, decimal? total)
        {
            var cents = amounts.Select(Round2).ToArray();
            if (total == null) return cents;

            decimal left = total.Value - cents.Sum();
            decimal step = left < 0m ? -0.01m : 0.01m;
            var order = Enumerable.Range(0, amounts.Length)
                .Where(i => amounts[i] != 0m)
                .OrderByDescending(i => (amounts[i] - cents[i]) * step)
                .Take((int)(left / step));
            foreach (int i in order.ToList()) cents[i] += step;
            return cents;
        }
    }
}
