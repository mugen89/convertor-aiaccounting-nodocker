using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // Per-client purchases account/operation template, matched on the raw
    // payment-type string of an imported row.
    //
    // This is the purchases counterpart of PaymentDefinition, and the direction
    // is INVERTED — read the account names carefully, they are NOT the same
    // fields under different labels:
    //
    //        SALES (PaymentDefinition)          PURCHASES (this class)
    //   Дт   DebitAccount   = вземане/каса      ExpenseAccount = разход/стока
    //   Кт   CreditAccount  = приход            PayableAccount = задължение (401)
    //   ДДС  K4532 (credit)                     D4531 (debit)
    //   Каса CashAccount (Дт on 2-ра статия)    CashAccount    (Кт on 2-ра статия)
    //
    // Stored in its OWN table (PurchasePaymentDefinitions). Nothing here is
    // shared with the sales dictionary — a client may legitimately use different
    // accounts and operation codes on the two sides.
    public class PurchasePaymentDefinition
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        // ===== IDENTIFICATION =====
        // The ONLY thing the translator looks at. A row matches when its raw
        // payment text equals this, ignoring case and surrounding whitespace —
        // see PurchasePaymentTranslator.
        public string Name { get; set; }

        // LEGACY — no longer read by anything. Kept so the Keywords /
        // ExactMatch columns of PurchasePaymentDefinitions keep round-tripping
        // for databases written before matching became one-to-one; dropping
        // them would need a migration for zero gain. Not shown on the settings
        // grid any more.
        public List<string> Keywords { get; }
        public bool ExactMatch { get; set; }

        // ===== ACCOUNTS =====
        // Дт — разходна/стокова сметка (601 / 602 / 304 …). Seeds the Row 2 debit
        // block. A document may end up with SEVERAL of these when its rows carry
        // different expense accounts; that is the N-debit case.
        public string ExpenseAccount { get; set; }
        public string ExpenseSubAccount { get; set; }

        // Кт — сметка на контрагента (401). The single Row 2 credit.
        public string PayableAccount { get; set; }
        public string PayableSubAccount { get; set; }

        // Каса (501) — the credit side of the „в брой" second statement.
        public string CashAccount { get; set; }
        public string CashSubAccount { get; set; }

        // ===== CONTROL =====
        // Emit the |2| cash settlement. On the sales side the equivalent flag is
        // HasSecondStatement; here it additionally corresponds to the VBA's
        // `Reverse_Statement`, which is what makes the cash operation mandatory.
        public bool HasSecondStatement { get; set; }

        // ===== OPERATIONS =====
        // Code and name are DECOUPLED on purpose — the CODE is the internal
        // Счетоводство+ operation number (Row 2 field 3) and the NAME is the
        // government-facing „вид на стоката/услугата" string that lands in
        // Row 3 (POK) field 4, capped at 30 chars. See Purchase_Specifics.md.
        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }

        // Operation for the cash statement (VBA
        // Scheti_Accounting_Operation_Index_Reverse, e.g. 903 „Плащане в брой").
        public string CashOperationCode { get; set; }
        public string CashOperationName { get; set; }

        // ===== LEGACY DB HELPER =====
        // Comma-separated round-trip for the DB column. Was also the settings
        // grid's „Ключови думи" cell before matching became one-to-one.
        public string KeywordsText
        {
            get => string.Join(",", Keywords);
            set
            {
                Keywords.Clear();
                if (string.IsNullOrWhiteSpace(value)) return;

                foreach (var k in value.Split(','))
                {
                    var normalized = k.Trim().ToLowerInvariant();
                    if (!string.IsNullOrWhiteSpace(normalized) && !Keywords.Contains(normalized))
                        Keywords.Add(normalized);
                }
            }
        }

        public PurchasePaymentDefinition(string name, List<string> keywords)
        {
            Name = name;
            Keywords = new List<string>();

            if (keywords != null)
            {
                foreach (var k in keywords)
                    if (!string.IsNullOrWhiteSpace(k))
                        Keywords.Add(k.Trim().ToLowerInvariant());
            }
        }

        // Copy constructor — deep-clone a seed template for a new client. The
        // new instance has Id = 0 (unpersisted).
        public PurchasePaymentDefinition(PurchasePaymentDefinition other)
            : this(other.Name, new List<string>(other.Keywords))
        {
            ExactMatch         = other.ExactMatch;
            ExpenseAccount     = other.ExpenseAccount;
            ExpenseSubAccount  = other.ExpenseSubAccount;
            PayableAccount     = other.PayableAccount;
            PayableSubAccount  = other.PayableSubAccount;
            CashAccount        = other.CashAccount;
            CashSubAccount     = other.CashSubAccount;
            HasSecondStatement = other.HasSecondStatement;
            MainOperationCode  = other.MainOperationCode;
            MainOperationName  = other.MainOperationName;
            CashOperationCode  = other.CashOperationCode;
            CashOperationName  = other.CashOperationName;
        }

        public override string ToString() => Name ?? string.Empty;
    }

    public static class PurchasePaymentDefinitions
    {
        // Seed handed to every NEW purchase client. Accounts are deliberately
        // left blank except the two that are effectively universal in Bulgarian
        // practice (401 задължения към доставчици, 501 каса) — the operation
        // codes are client-specific and must be filled in on the settings form
        // before the first Generate, which strict validation enforces.
        //
        // „В брой" is the one entry that pre-arms the second statement.
        //
        // These names are only a starting point: matching is one-to-one on the
        // name, so a client whose file says „Плащане по банков път" needs an
        // entry spelled exactly that. Adding those is the point of „Добави ред".
        public static List<PurchasePaymentDefinition> Seed()
        {
            return new List<PurchasePaymentDefinition>
            {
                new PurchasePaymentDefinition("В брой", null)
                {
                    PayableAccount = "401",
                    CashAccount = "501",
                    HasSecondStatement = true,
                },
                new PurchasePaymentDefinition("Банков път", null)
                {
                    PayableAccount = "401",
                },
                new PurchasePaymentDefinition("С карта", null)
                {
                    PayableAccount = "401",
                },
                new PurchasePaymentDefinition("Наложен платеж", null)
                {
                    PayableAccount = "401",
                },
                new PurchasePaymentDefinition("Насрещно прихващане", null)
                {
                    PayableAccount = "401",
                },
            };
        }
    }
}
