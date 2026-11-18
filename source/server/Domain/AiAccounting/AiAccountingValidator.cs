using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor.AiAccounting
{
    // Post-parse validation for an AI Accounting batch.
    //
    // Two classes of problem, both surfaced in the review form:
    //
    //   1. MISSING CRITICAL VALUES. The OCR can only fill the accounting columns
    //      the user pre-configured in his chart of accounts. If he forgot one,
    //      the cell comes through empty ("-") and the output would be wrong.
    //      Critical columns: Дт сметка (AM), Папка (AT), Кт операция код/име
    //      (AO/AP) — always; cash операция код/име (AQ/AR) — ONLY when the
    //      document is paid in cash ("В брой"), since for bank documents those
    //      columns are legitimately empty.
    //
    //   2. DUPLICATE DOCUMENTS. Same document type + number + counterparty EIK
    //      appearing more than once in the file.
    //
    //   3. SUBTOTAL-EXCLUDED LEDGER COLUMNS. A base amount that belongs in
    //      дневник продажби к.22 / к.23 / к.24 / к.25 is legally OUTSIDE the
    //      к.9 (DO_All) subtotal, but this lane derives к.9 by summing every
    //      base bucket, so such a document would ship an inflated к.9 and fail
    //      the НАП check. We do NOT rewrite the amounts here — the free lane is
    //      expected to carry correct values — we only WARN so the operator can
    //      inspect the document before converting.
    //
    // Each problem flags the exact cells so the grid can highlight them; the
    // validator also fills the document's textual Issues list (one message per
    // distinct problem) which decides whether the document counts as "with
    // issues" for the split/convert flow.
    public static class AiAccountingValidator
    {

        // One critical column: where it lives, how to read it, and when it is
        // required. RequiredWhenCash-only fields are skipped for bank documents.
        private sealed class CriticalField
        {
            public readonly int Column;                            // 0-based AiAccountingColumns.*
            public readonly string ColumnLetter;                   // for the message
            public readonly string Label;                          // BG human label
            public readonly Func<AiAccountingLine, string> Read;   // raw cell value
            public readonly bool CashOnly;                         // required only for cash docs
            public CriticalField(int column, string letter, string label,
                                 Func<AiAccountingLine, string> read, bool cashOnly = false)
            { Column = column; ColumnLetter = letter; Label = label; Read = read; CashOnly = cashOnly; }
        }

        private static readonly CriticalField[] Fields =
        {
            new CriticalField(AiAccountingColumns.DebitAccount, "AM", "Дт сметка",         l => l.DebitAccount),
            new CriticalField(AiAccountingColumns.FolderCode,   "AT", "Папка",            l => l.FolderCode),
            new CriticalField(AiAccountingColumns.CreditOpCode, "AO", "Кт операция (код)", l => l.CreditOpCode),
            new CriticalField(AiAccountingColumns.CreditOpName, "AP", "Кт операция (име)", l => l.CreditOpName),
            new CriticalField(AiAccountingColumns.CashOpCode,   "AQ", "Операция в брой (код)", l => l.CashOpCode, cashOnly: true),
            new CriticalField(AiAccountingColumns.CashOpName,   "AR", "Операция в брой (име)", l => l.CashOpName, cashOnly: true),
        };

        public static void Validate(AiAccountingBatch batch)
        {
            if (batch == null) return;
            // Reset first so re-validation after an edit doesn't stack issues.
            foreach (var doc in batch.Documents)
                doc.ResetValidation();
            foreach (var doc in batch.Documents)
            {
                ValidateMissing(doc);
                ValidateSubtotalExcludedColumns(doc);
                // When the accounting date is forced to the document date, the tax
                // period (col H) is irrelevant, so its month-violation cannot occur.
                if (!batch.AccountingDateEqualsDocDate)
                    ValidateAccountingDate(doc);
            }
            ValidateDuplicates(batch);
        }

        // ===== accounting-date (tax-period) month violation =====
        //
        // The accounting date derives from the tax period (col H): default
        // 01.mm.yyyy, clamped up to the document date but KEEPING the period's
        // month. If the document date falls in a LATER month than the period, the
        // accounting date cannot be made >= the document date without changing the
        // month — a serious violation the user must resolve (fix col H or col E).
        private static void ValidateAccountingDate(AiAccountingDocument doc)
        {
            DateTime? docDate = AiAccParse.Date(doc.RawDocDate);
            if (docDate == null) return; // undated docs are skipped by the generator

            var acc = AiAccParse.ResolveAccountingDate(docDate.Value, doc.TaxPeriod);
            if (!acc.MonthViolation) return;

            string msg = "Данъчният период (H) «" + (AiAccParse.Norm(doc.TaxPeriod) ?? "—")
                       + "» е преди месеца на документа ("
                       + docDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                       + ") — счетоводната дата не може да смени месеца.";

            // Flag col H (the tax period, the likely OCR error) and col E (the
            // document date) on every line so the grid highlights both.
            foreach (var line in doc.Lines)
            {
                doc.AddIssue(new AiAccountingIssue
                {
                    Type = AiIssueType.AccountingDateViolation,
                    SourceRow = line.SourceRow,
                    Column = AiAccountingColumns.TaxPeriod,
                    Field = "Данъчен период",
                    Message = msg,
                });
                doc.AddIssue(new AiAccountingIssue
                {
                    Type = AiIssueType.AccountingDateViolation,
                    SourceRow = line.SourceRow,
                    Column = AiAccountingColumns.DocDate,
                    Field = "Дата на документа",
                    Message = msg,
                });
            }
        }

        // ===== subtotal-excluded ledger columns (к.22 / к.23 / к.24 / к.25) =====

        // Source base bucket → the ledger column it lands in. Mirrors the
        // BaseCats table in AiAccountingOutput; only the buckets that map to a
        // subtotal-excluded column are listed here. к.25 (тристранни операции)
        // has no source column in the current OCR template — add it here if one
        // ever appears.
        private sealed class ExcludedBase
        {
            public readonly int Column;                            // 0-based AiAccountingColumns.*
            public readonly string ColumnLetter;                   // for the message
            public readonly int LedgerColumn;                      // 22..25
            public readonly string Label;                          // BG human label
            public readonly Func<AiAccountingLine, decimal?> Read;
            public ExcludedBase(int column, string letter, int ledgerColumn, string label,
                                Func<AiAccountingLine, decimal?> read)
            { Column = column; ColumnLetter = letter; LedgerColumn = ledgerColumn; Label = label; Read = read; }
        }

        private static readonly ExcludedBase[] ExcludedBases =
        {
            new ExcludedBase(AiAccountingColumns.BaseUntaxedEU,    "AI", 22,
                             "ДО при необлагаеми доставки в ЕС",     l => l.BaseUntaxedEU),
            new ExcludedBase(AiAccountingColumns.BaseUntaxedNonEU, "AJ", 23,
                             "ДО при необлагаеми доставки извън ЕС", l => l.BaseUntaxedNonEU),
            new ExcludedBase(AiAccountingColumns.BaseExempt,       "AK", 24,
                             "ДО при освободени доставки",           l => l.BaseExempt),
        };

        private static void ValidateSubtotalExcludedColumns(AiAccountingDocument doc)
        {
            // Resolved by the „к.9 / к.10 без к.22–24" action — the output now
            // leaves these bases out of к.9.
            if (doc.SubtotalExclusionApplied) return;

            foreach (var b in ExcludedBases)
            {
                foreach (var line in doc.Lines)
                {
                    decimal? v = b.Read(line);
                    if (v == null || v.Value == 0m) continue;

                    doc.AddIssue(new AiAccountingIssue
                    {
                        Type = AiIssueType.SubtotalExcludedColumn,
                        SourceRow = line.SourceRow,
                        Column = b.Column,
                        Field = b.Label,
                        // Same text for every flagged row → de-duped to one
                        // message per bucket per document.
                        Message = "«" + b.Label + "» (колона " + b.ColumnLetter + ") отива в к."
                                + b.LedgerColumn.ToString(CultureInfo.InvariantCulture)
                                + " на дневник продажби, която НЕ влиза в к.9 (общ размер на "
                                + "данъчните основи) и к.10 (всичко начислен ДДС) — сумата трябва "
                                + "да е само в к." + b.LedgerColumn.ToString(CultureInfo.InvariantCulture)
                                + ". Натиснете «к.9 / к.10 без к.22–24».",
                    });
                }
            }
        }

        // ===== missing critical values =====

        private static void ValidateMissing(AiAccountingDocument doc)
        {
            bool isCash = doc.IsCash;

            foreach (var f in Fields)
            {
                if (f.CashOnly && !isCash) continue;

                foreach (var line in doc.Lines)
                {
                    if (AiAccParse.Norm(f.Read(line)) == null)
                    {
                        doc.AddIssue(new AiAccountingIssue
                        {
                            Type = AiIssueType.MissingValue,
                            SourceRow = line.SourceRow,
                            Column = f.Column,
                            Field = f.Label,
                            // Same text for every flagged row → de-duped to one
                            // message per field per document.
                            Message = "Липсва «" + f.Label + "» (колона " + f.ColumnLetter + ")",
                        });
                    }
                }
            }
        }

        // ===== duplicate documents =====

        private static void ValidateDuplicates(AiAccountingBatch batch)
        {
            // Group by (type code, number, counterparty EIK). Documents missing
            // a number can't be reliably matched, so they are left out.
            var groups = new Dictionary<string, List<AiAccountingDocument>>();
            foreach (var doc in batch.Documents)
            {
                string number = AiAccParse.Norm(doc.DocNumber);
                if (number == null) continue;
                string key = (AiAccParse.Norm(doc.DocCode) ?? "")
                           + "|" + number
                           + "|" + (AiAccParse.Norm(doc.CounterpartyVat) ?? "");

                List<AiAccountingDocument> bucket;
                if (!groups.TryGetValue(key, out bucket))
                {
                    bucket = new List<AiAccountingDocument>();
                    groups[key] = bucket;
                }
                bucket.Add(doc);
            }

            foreach (var bucket in groups.Values)
            {
                if (bucket.Count < 2) continue;
                foreach (var doc in bucket)
                {
                    doc.IsDuplicate = true;
                    var others = new List<string>();
                    foreach (var o in bucket)
                        if (!ReferenceEquals(o, doc))
                            others.Add("№" + (AiAccParse.Norm(o.DocumentIndex) ?? "?"));

                    doc.AddIssue(new AiAccountingIssue
                    {
                        Type = AiIssueType.DuplicateDocument,
                        SourceRow = 0,
                        Column = -1,
                        Field = "Дубликат",
                        Message = "Дубликат: същ вид + номер + ЕИК като документ "
                                + string.Join(", ", others),
                    });
                }
            }
        }

        // Key columns highlighted on a duplicate document's lines (type / number
        // / EIK). The grid colours these when the document IsDuplicate.
        public static readonly int[] DuplicateKeyColumns =
        {
            AiAccountingColumns.DocCode,
            AiAccountingColumns.DocNumber,
            AiAccountingColumns.CounterpartyVat,
        };
    }
}
