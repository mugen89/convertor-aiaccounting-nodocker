using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Validates a parsed purchases batch for the same class of problems as the
    // sales validator: the OCR can only fill accounting columns the user
    // pre-configured, so a forgotten setup arrives empty ("-"). We flag missing
    // critical values per document.
    //
    // Critical (always):
    //   • debit account   — col K  (every value line must carry one)
    //   • payable account — col AI (the single credit)
    //   • folder          — col AP
    //   • operation       — col AK/AL (the biggest-net account's op)
    // Cash-only (payment contains "брой"):
    //   • cash account    — col AJ
    //   • cash operation  — col AM
    //
    // Also flags duplicate documents (same doc code + number + counterparty EIK).
    public static class AiPurchaseValidator
    {
        // Columns that make up the duplicate key (code C + number D + EIK J).
        // Exposed so the fix editor can tint exactly these cells on a duplicate.
        public static readonly int[] DuplicateKeyColumns =
        {
            AiPurchaseColumns.DocCode,
            AiPurchaseColumns.DocNumber,
            AiPurchaseColumns.SupplierVat,
        };

        public static void Validate(AiPurchaseBatch batch)
        {
            if (batch == null) return;

            bool foreign = batch.ForeignLayout;
            Func<int, string> col = i => AiPurchaseColumns.Letter(i, foreign);

            foreach (var d in batch.Documents)
            {
                d.ResetValidation();

                // Debit account(s) — col K. A value line whose account is empty
                // cannot post; report once.
                bool missingDebit = false;
                foreach (var acc in d.Accounts)
                    if (string.IsNullOrEmpty(acc.AccountCode)) { missingDebit = true; break; }
                if (d.Accounts.Count == 0 || missingDebit)
                    d.AddIssue("Липсва счетоводна сметка (Дт, кол. " + col(AiPurchaseColumns.AcctCode) + ").");

                // Payable / credit account — col AI.
                if (AiAccParse.Norm(d.PayableAccount) == null)
                    d.AddIssue("Липсва сметка за контрагент (Кт, кол. " + col(AiPurchaseColumns.PayableAccount) + ").");

                // Folder — col AP.
                if (AiAccParse.Norm(d.FolderCode) == null)
                    d.AddIssue("Липсва счетоводна папка (кол. " + col(AiPurchaseColumns.FolderCode) + ").");

                // Operation — col AK / AL (biggest-net account).
                if (AiAccParse.Norm(d.MainOperationCode) == null)
                    d.AddIssue("Липсва код на операция (кол. " + col(AiPurchaseColumns.OperationCode) + ").");

                if (foreign)
                {
                    // The EUR total is the only amount a foreign document books
                    // (Row 2 is gross). The parser leaves it blank when col AI is
                    // empty on a non-EUR line rather than guess a rate. The
                    // operation NAME and the cash columns are not checked: the
                    // document stops after Row 2, so neither is written.
                    foreach (var l in d.Lines)
                        if (AiAccParse.Norm(l.RawSellerTotal) == null)
                        {
                            d.AddIssue("Липсва обща сума в евро (кол. " + col(AiPurchaseColumns.SellerTotal) + ").");
                            break;
                        }

                    if (batch.CurrencyOperations) ValidateCurrency(d, col);
                }
                else
                {
                    if (AiAccParse.Norm(d.ResolvedOperationName) == null)
                        d.AddIssue("Липсва име на операция (кол. " + col(AiPurchaseColumns.OperationName) + ").");

                    // Cash-only requirements.
                    if (d.IsCash)
                    {
                        if (AiAccParse.Norm(d.CashAccount) == null)
                            d.AddIssue("Плащане в брой: липсва каса (кол. " + col(AiPurchaseColumns.CashAccount) + ").");
                        if (AiAccParse.Norm(d.CashOpCode) == null)
                            d.AddIssue("Плащане в брой: липсва операция за каса (кол. " + col(AiPurchaseColumns.CashOpCode) + ").");
                    }
                }

                // Accounting-date (tax-period) month violation. Only relevant when
                // the accounting date is DERIVED from col H — when it is forced to
                // the document date (the hub toggle, default on) col H is ignored,
                // so the mismatch is intentionally suppressed ("adjust the
                // accounting date and move on").
                if (!batch.AccountingDateEqualsDocDate)
                    ValidateAccountingDate(d);
            }

            FlagDuplicates(batch);
        }

        // „Вид Доставчик" on (foreign export; „Валутни операции" alone until
        // 2026-12-06, both choices since): a document in a currency other
        // than EUR books its total in that currency (Σ col Z) beside the EUR
        // amount, and Счетоводство Плюс derives the exchange rate from the two.
        // So such a document needs ONE currency, a Z on every line, and a Z total
        // that is not zero and has the EUR total's sign — otherwise the rate
        // would be wrong, infinite or negative. EUR documents book no currency
        // amount and are not checked. (2026-11-16)
        private static void ValidateCurrency(AiPurchaseDocument d, Func<int, string> col)
        {
            if (!d.MixedCurrency && !d.IsForeignCurrency) return;
            d.CurrencyChecked = true;

            string u = col(AiPurchaseColumns.Currency);
            string z = col(AiPurchaseColumns.CurrencyTotal);
            if (d.MixedCurrency)
                d.AddIssue("Редовете на документа са в различни валути (кол. " + u + ") — валутната операция изисква една валута.");

            bool missing = false;
            foreach (var l in d.Lines)
                if (AiAccParse.Norm(l.RawCurrencyTotal) == null) { missing = true; break; }
            if (missing)
                d.AddIssue("Липсва обща сума във валута (кол. " + z + ").");

            if (d.MixedCurrency || missing) return;
            if (d.SumCurrency == 0m)
                d.AddIssue("Общата сума във валута (кол. " + z + ") е нула — курсът не може да се изчисли.");
            else if (d.SumGross != 0m && Math.Sign(d.SumCurrency) != Math.Sign(d.SumGross))
                d.AddIssue("Сумата във валута (кол. " + z + ") и сумата в евро (кол. "
                    + col(AiPurchaseColumns.SellerTotal) + ") са с различен знак.");
        }

        // The accounting date derives from the tax period (col H): default
        // 01.mm.yyyy, clamped up to the document date but KEEPING the period's
        // month. If the document date falls in a LATER month than the period, the
        // accounting date can't be made >= the document date without changing the
        // month — a violation the user resolves by fixing col E (document date) or
        // col H (tax period), or by re-enabling «Сч. дата = дата на документа».
        private static void ValidateAccountingDate(AiPurchaseDocument doc)
        {
            DateTime? docDate = AiAccParse.Date(doc.RawDocDate);
            if (docDate == null) return; // undated docs are skipped by the generator

            var acc = AiAccParse.ResolveAccountingDate(docDate.Value, doc.TaxPeriod);
            if (!acc.MonthViolation) return;

            doc.HasDateViolation = true;
            doc.AddIssue("Данъчният период (H) «" + (AiAccParse.Norm(doc.TaxPeriod) ?? "—")
                + "» е преди месеца на документа ("
                + docDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                + ") — счетоводната дата не може да смени месеца.");
        }

        // Same doc code (C) + number (D) + counterparty EIK (J) appearing more
        // than once. Documents with no number are not matched.
        private static void FlagDuplicates(AiPurchaseBatch batch)
        {
            var seen = new Dictionary<string, int>();
            foreach (var d in batch.Documents)
            {
                string num = AiAccParse.Norm(d.DocNumber);
                if (num == null) continue;
                string key = (AiAccParse.Norm(d.DocCode) ?? "") + "|" + num + "|"
                             + (AiAccParse.Norm(d.SupplierVat) ?? "");
                seen[key] = seen.TryGetValue(key, out int c) ? c + 1 : 1;
            }

            foreach (var d in batch.Documents)
            {
                string num = AiAccParse.Norm(d.DocNumber);
                if (num == null) continue;
                string key = (AiAccParse.Norm(d.DocCode) ?? "") + "|" + num + "|"
                             + (AiAccParse.Norm(d.SupplierVat) ?? "");
                if (seen.TryGetValue(key, out int c) && c > 1)
                {
                    d.IsDuplicate = true;
                    d.AddIssue("Дублиран документ (същ код + номер + ЕИК).");
                }
            }
        }
    }
}
