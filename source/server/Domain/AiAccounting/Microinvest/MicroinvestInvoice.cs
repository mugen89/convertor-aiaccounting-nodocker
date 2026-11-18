using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // All rows of one source document, rolled up into the one or two lines
    // Microinvest expects. Port of `obj_Invoice_Micro`.
    public sealed class MicroinvestInvoice
    {
        // The document type written for the cash counter-entry. Always „РКО" —
        // it is a nomenclature label, the sign of the amount carries the
        // direction of the payment.
        public const string CashDocumentType = "РКО";

        public List<MicroinvestRow> InvoiceRows { get; private set; }
        public List<AccountGroup> AccGroups { get; private set; }
        public List<MicroinvestRow> GroupedRows { get; private set; }

        /// <summary>Running index assigned while grouping.</summary>
        public long LinkId { get; set; }
        /// <summary>The source document id („№") these rows came from.</summary>
        public long SourceId { get; set; }

        public string InvoiceCreditAccount { get; set; }
        public bool ExistInvCreditAccount { get; set; }

        public string InvoiceCashAccount { get; set; }
        public bool ExistInvCashAccount { get; set; }

        public PaymentType InvoicePaymentType { get; set; }

        public string CounterPartyName { get; set; }
        public string CounterPartyVat { get; set; }
        public string CounterPartyDdsId { get; set; }
        public string CounterPartyEik { get; set; }
        public string Iban { get; set; }

        public string DocId { get; set; }
        public long DocTypeId { get; set; }

        // ---- dates --------------------------------------------------------

        /// <summary>„Дата на Документа" — source column 5.</summary>
        public DateTime DateDoc { get; set; }

        /// <summary>First day of the tax period — source column 8 with „01." prefixed.</summary>
        public DateTime DatePeriodStart { get; set; }

        /// <summary>„Дата на Счетоводен запис" — source column 16. Kept for
        /// diagnostics; it is no longer what drives the output.</summary>
        public DateTime DateAccountingSource { get; set; }

        /// <summary>The posting date written to column C. The tax period governs,
        /// but the entry is never dated before the document itself, so this is
        /// max(period start, document date).</summary>
        public DateTime DateAccounting { get; set; }

        /// <summary>Last day of the tax period month — written to the
        /// „Месец за експорт" columns P and T.</summary>
        public DateTime DateExport { get; set; }

        // ---- sequences ----------------------------------------------------

        public string SequenceSumInvoice { get; set; }
        public string SequenceAccounts { get; set; }
        public string SequenceDealTypeInvoice { get; set; }
        public string SequenceViesInvoice { get; set; }

        public string SequenceSumReverse { get; set; }
        public string SequenceAccountsReverse { get; set; }
        public string SequenceDealTypeReverse { get; set; }
        public string SequenceViesReverse { get; set; }

        // ---- accumulators -------------------------------------------------

        public double AcumSellerNet { get; set; }
        public double AcumSellerDds { get; set; }
        public double AcumSellerTotal { get; set; }

        public double AcumDiaryNoDds { get; set; }
        public double AcumDiaryFullBase { get; set; }
        public double AcumDiaryFullDds { get; set; }
        public double AcumDiaryPartBase { get; set; }
        public double AcumDiaryPartDds { get; set; }

        public bool ExistError { get; set; }
        public string ErrorLog { get; set; }

        /// <summary>How many sheet rows this invoice occupies (1, or 2 with a cash entry).</summary>
        public int InfoRows { get { return ExistInvCashAccount ? 2 : 1; } }

        public DocType EnumDoc { get; set; }

        /// <summary>Amount of the cash counter-entry.</summary>
        public double ReverseValue { get; set; }

        public string OutputCreditOperation { get; set; }
        public string OutputCashOperation { get; set; }

        public MicroinvestInvoice()
        {
            InvoiceRows = new List<MicroinvestRow>();
            AccGroups = new List<AccountGroup>();
            GroupedRows = new List<MicroinvestRow>();

            InvoiceCreditAccount = string.Empty;
            InvoiceCashAccount = string.Empty;
            CounterPartyName = string.Empty;
            CounterPartyVat = string.Empty;
            CounterPartyDdsId = string.Empty;
            CounterPartyEik = string.Empty;
            Iban = string.Empty;
            DocId = string.Empty;

            SequenceSumInvoice = string.Empty;
            SequenceAccounts = string.Empty;
            SequenceDealTypeInvoice = string.Empty;
            SequenceViesInvoice = string.Empty;
            SequenceSumReverse = string.Empty;
            SequenceAccountsReverse = string.Empty;
            SequenceDealTypeReverse = string.Empty;
            SequenceViesReverse = string.Empty;

            ErrorLog = string.Empty;
            OutputCreditOperation = string.Empty;
            OutputCashOperation = string.Empty;
        }

        // Port of `SetMictoinvestInvoice`.
        public void Build()
        {
            if (InvoiceRows.Count == 0) return;

            _operationRows = null; // a rebuild discards any per-row edits
            SetEnumerations();
            SetInvoiceValuesFromItem();
            SetInvoiceDates();
            SetInvoiceGlobals();
            GetAccumulators();
            BuildAccGroups();
            CleanRefillRows();
            SortCleaned();
            InvoiceLevelSequences();
        }

        private void SetEnumerations()
        {
            EnumDoc = EnumMapper.ToDocType(InvoiceRows[0].AiData.DocType);
        }

        private void SetInvoiceValuesFromItem()
        {
            AiAccountingRow ai = InvoiceRows[0].AiData;

            CounterPartyName = ai.CounterPartyName;
            CounterPartyDdsId = ai.CounterPartyVat;
            CounterPartyEik = ai.CounterPartyVat;
            CounterPartyVat = VatToEik(ai.CounterPartyVat);
            DocId = ai.DocId;
            DocTypeId = ai.DocTypeId;
            InvoicePaymentType = ai.PayRawValue;

            foreach (var row in InvoiceRows)
            {
                if (row.AiData.AccountingOperationName.Trim().Length > 2)
                {
                    OutputCreditOperation = row.AiData.AccountingOperationName;
                    break;
                }
            }

            foreach (var row in InvoiceRows)
            {
                if (row.AiData.CashAccountingOperationName.Trim().Length > 2)
                {
                    OutputCashOperation = row.AiData.CashAccountingOperationName;
                    break;
                }
            }
        }

        // Resolves the three dates the output needs. The tax period from column 8
        // governs the posting, but an entry is never dated before the document it
        // books, so the posting date is clamped up to the period start only when
        // the document predates it.
        private void SetInvoiceDates()
        {
            AiAccountingRow ai = InvoiceRows[0].AiData;

            DateDoc = ai.DateDoc;
            DatePeriodStart = ai.DateAccountingPeriod;
            DateAccountingSource = ai.DateAccounting;

            DateAccounting = DateDoc > DatePeriodStart ? DateDoc : DatePeriodStart;
            DateExport = VbaValues.GetMonthBoundary(DatePeriodStart, false);
        }

        private static string VatToEik(string v)
        {
            if (v != null && v.Length > 2 &&
                v.Substring(0, 2).Equals("BG", StringComparison.OrdinalIgnoreCase))
                return v.Substring(2);

            return string.Empty;
        }

        private void SetInvoiceGlobals()
        {
            // Credit account: first row that carries one wins.
            foreach (var row in InvoiceRows)
            {
                if (row.CreditAccount.Length > 0)
                {
                    InvoiceCreditAccount = row.CreditAccount;
                    ExistInvCreditAccount = true;
                    break;
                }
            }

            if (InvoiceCreditAccount.Length == 0)
            {
                ExistError = true;
                ErrorLog += "|Липсва кредитна сметка";
            }

            // Cash account: any row that carries one, plus the payment-type flag.
            foreach (var row in InvoiceRows)
            {
                if (row.CashAccount.Length > 0) InvoiceCashAccount = row.CashAccount;
                if (row.ExistCash) ExistInvCashAccount = true;
            }

            if (ExistInvCashAccount && InvoiceCashAccount.Length == 0)
            {
                ExistError = true;
                ErrorLog += "|Липсва касова сметка";
            }
        }

        private void GetAccumulators()
        {
            foreach (var row in InvoiceRows)
            {
                AcumSellerNet += row.AmtSellerNet;
                AcumSellerDds += row.AmtSellerDds;
                AcumSellerTotal += row.AmtSellerTotal;

                AcumDiaryNoDds += row.AmtDiaryNoDds;
                AcumDiaryFullBase += row.AmtDiaryFullBase;
                AcumDiaryFullDds += row.AmtDiaryFullDds;
                AcumDiaryPartBase += row.AmtDiaryPartBase;
                AcumDiaryPartDds += row.AmtDiaryPartDds;
            }
        }

        // Groups the rows by (diary case, debit account), preserving first-seen order.
        private void BuildAccGroups()
        {
            var index = new Dictionary<string, AccountGroup>(StringComparer.Ordinal);
            AccGroups = new List<AccountGroup>();

            foreach (var row in InvoiceRows)
            {
                string key = ((int)row.DdsCaseVals) + "|" + row.AccDebitComplex;

                AccountGroup group;
                if (!index.TryGetValue(key, out group))
                {
                    group = new AccountGroup
                    {
                        DdsCase = row.DdsCaseVals,
                        AccCode = row.AccDebitComplex,
                    };

                    index.Add(key, group);
                    AccGroups.Add(group);
                }

                group.Rows.Add(row);
            }
        }

        private void CleanRefillRows()
        {
            foreach (var group in AccGroups)
            {
                group.CalcGroup();

                MicroinvestRow face = group.GroupFace;
                face.CreditAccount = InvoiceCreditAccount;
                face.ExistCash = ExistInvCashAccount;

                if (ExistInvCashAccount) face.CashAccount = InvoiceCashAccount;

                face.BuildSequences();

                // A row-level failure has to reach the invoice, otherwise the
                // document is silently exported half-built.
                if (face.ExistError)
                {
                    ExistError = true;
                    ErrorLog += face.ErrorLog;
                }

                GroupedRows.Add(face);
            }
        }

        // Largest amount first. OrderBy is stable, so equal amounts keep their
        // grouping order.
        private void SortCleaned()
        {
            GroupedRows = GroupedRows.OrderByDescending(r => r.OrderVal).ToList();
        }

        private void InvoiceLevelSequences()
        {
            var sums = new List<string>();
            var accounts = new List<string>();
            var dealTypes = new List<string>();

            foreach (var row in GroupedRows)
            {
                sums.Add(row.SequenceSums);
                accounts.Add(row.SequenceAccounts);
                dealTypes.Add(row.SequenceDealType);
                ReverseValue += row.DiaryTotal();
            }

            SequenceSumInvoice = string.Join(";", sums);
            SequenceAccounts = string.Join(";", accounts) + "-" + InvoiceCreditAccount;
            SequenceDealTypeInvoice = string.Join(";", dealTypes);

            SequenceSumReverse = VbaValues.CastMicroFormat(ReverseValue);
            SequenceAccountsReverse = InvoiceCreditAccount + "-" + InvoiceCashAccount;

            SequenceViesInvoice = "1";
            SequenceDealTypeReverse = "1";
            SequenceViesReverse = "1";
        }

        private List<OperationRow> _operationRows;

        // The one or two output lines for this document.
        //
        // Built ONCE and cached: the preview grid and the workbook writer must
        // hand back the SAME instances, otherwise a per-row edit made in the
        // launcher (see MicroinvestHubForm — „Основание") would be thrown away
        // and re-derived at write time. Invalidated by Build().
        public IList<OperationRow> ToOperationRows()
        {
            if (_operationRows == null)
            {
                _operationRows = new List<OperationRow> { BuildMainStatement() };

                if (ExistInvCashAccount)
                    _operationRows.Add(BuildReverseStatement());
            }

            return _operationRows;
        }

        private OperationRow BuildMainStatement()
        {
            return new OperationRow
            {
                Sums = SequenceSumInvoice,
                Accounts = SequenceAccounts,
                Date = VbaValues.MicroDate(DateAccounting),
                Partner = CounterPartyName,
                Eik = CounterPartyVat,
                Vat = CounterPartyEik,
                Iban = Iban,
                DocNumber = DocId,
                DocType = EnumMapper.ToMicroinvestDocType(EnumDoc),
                DocDate = VbaValues.MicroDate(DateDoc),
                Reason = OutputCreditOperation,
                DealType = SequenceDealTypeInvoice,
                Vies = SequenceViesInvoice,
                ExportMonth = VbaValues.MicroDate(DateExport),
                SecondDate = VbaValues.MicroDate(DateExport),
                DdsOperation = SequenceDealTypeInvoice,
            };
        }

        // The cash counter-entry. Laid out exactly like the main statement; only
        // the amount, the account pair, the document number/type and the
        // operation text differ.
        private OperationRow BuildReverseStatement()
        {
            return new OperationRow
            {
                Sums = SequenceSumReverse,
                Accounts = SequenceAccountsReverse,
                Date = VbaValues.MicroDate(DateAccounting),
                Partner = CounterPartyName,
                Eik = CounterPartyVat,
                Vat = CounterPartyEik,
                Iban = Iban,
                DocNumber = CashDocumentType + "-" + DocId,
                DocType = CashDocumentType,
                DocDate = VbaValues.MicroDate(DateDoc),
                Reason = OutputCashOperation,
                DealType = SequenceDealTypeReverse,
                Vies = SequenceViesReverse,
                ExportMonth = VbaValues.MicroDate(DateExport),
                SecondDate = VbaValues.MicroDate(DateExport),
                DdsOperation = SequenceDealTypeReverse,
            };
        }
    }
}
