using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    public class PaymentDefinition
    {
        // 0 = not yet persisted
        public long Id { get; set; }

        // ===== IDENTIFICATION =====
        public string Name { get; set; }   // ✔ must be editable in grid
        public List<string> Keywords { get; }

        // ===== MATCHING CONTROL =====
        public bool ExactMatch { get; set; }

        // ===== ACCOUNTING =====

        // PRIMARY ACCOUNTS
        public string DebitAccount { get; set; }
        public string CreditAccount { get; set; }
        public string CashAccount { get; set; }

        // SUB ACCOUNTS (optional)
        public string DebitSubAccount { get; set; }
        public string CreditSubAccount { get; set; }
        public string CashSubAccount { get; set; }

        // CONTROL FLAGS
        public bool HasSecondStatement { get; set; }

        // OPERATION CODES
        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }
        public string CashOperationCode { get; set; }
        public string CashOperationStr { get; set; }

        // ===== GRID HELPER =====
        public string KeywordsText
        {
            get => string.Join(",", Keywords);
            set
            {
                Keywords.Clear();

                if (string.IsNullOrWhiteSpace(value))
                    return;

                foreach (var k in value.Split(','))
                {
                    var normalized = k.Trim().ToLowerInvariant();

                    if (!string.IsNullOrWhiteSpace(normalized) && !Keywords.Contains(normalized))
                        Keywords.Add(normalized);
                }
            }
        }

        public PaymentDefinition(string name, List<string> keywords)
        {
            Name = name;

            Keywords = new List<string>();

            if (keywords != null)
            {
                foreach (var k in keywords)
                {
                    if (!string.IsNullOrWhiteSpace(k))
                        Keywords.Add(k.Trim().ToLowerInvariant());
                }
            }
        }

        // Copy constructor — used to deep-clone a template definition when
        // seeding a new client. The new instance has Id=0 (unpersisted).
        public PaymentDefinition(PaymentDefinition other)
            : this(other.Name, new List<string>(other.Keywords))
        {
            ExactMatch         = other.ExactMatch;
            DebitAccount       = other.DebitAccount;
            CreditAccount      = other.CreditAccount;
            CashAccount        = other.CashAccount;
            DebitSubAccount    = other.DebitSubAccount;
            CreditSubAccount   = other.CreditSubAccount;
            CashSubAccount     = other.CashSubAccount;
            HasSecondStatement = other.HasSecondStatement;
            MainOperationCode  = other.MainOperationCode;
            MainOperationName  = other.MainOperationName;
            CashOperationCode  = other.CashOperationCode;
            CashOperationStr   = other.CashOperationStr;
        }
    }
}