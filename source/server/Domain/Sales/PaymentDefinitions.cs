using System.Collections.Generic;
using System.ComponentModel;

namespace SchetiSalesConvertor
{
    public static class PaymentDefinitions
    {
        // TEMP: initial seed data, editable via UI later
        public static BindingList<PaymentDefinition> All = new BindingList<PaymentDefinition>
        {
            new PaymentDefinition("В брой", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("Наложен платеж", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("С карта", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("ППП", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("Превод по сметка", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("Дебитна/Кредитна карта", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("Банков път", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = "",
                CashAccount = ""
            },

            new PaymentDefinition("Насрещно прихващане", new List<string>())
            {
                DebitAccount = "",
                DebitSubAccount = "AN",
                CreditAccount = ""
            },
        };
    }
}
