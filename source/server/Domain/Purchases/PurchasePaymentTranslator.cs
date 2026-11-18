using System;

namespace SchetiSalesConvertor.Purchases
{
    // Resolves a row's raw payment string to the client's account/operation
    // template.
    //
    // The link is deliberately ONE-TO-ONE: a row matches an entry only when its
    // payment text EQUALS the entry's name. The single tolerance is casing (and
    // surrounding whitespace) — nothing else. „Плащане в брой при доставка" does
    // NOT resolve to „В брой"; the client dictionary is expected to carry one
    // entry per string that actually occurs in the source files, which is why
    // „Настройки клиент“ → „Начини на плащане“ lets you add as many presets as
    // the file needs.
    //
    // This replaced an earlier two-pass exact-then-keyword matcher. Fuzzy
    // matching silently attached the wrong accounts to rows whose payment text
    // merely contained a token, and „silently wrong accounts" is the one failure
    // mode this module cannot afford. The Keywords/ExactMatch members on
    // PurchasePaymentDefinition survive only so existing databases keep round-
    // tripping; nothing reads them.
    //
    // Unlike the sales translator this reads the ACTIVE CLIENT's list rather
    // than a static provider — purchases dictionaries are per-client by design
    // and there is no global seed to fall back to.
    public static class PurchasePaymentTranslator
    {
        public static PurchasePaymentDefinition Translate(string rawValue, PurchaseClient client)
        {
            if (client == null || client.PaymentDefinitions == null) return null;
            if (string.IsNullOrWhiteSpace(rawValue)) return null;

            string val = rawValue.Trim();

            foreach (var def in client.PaymentDefinitions)
            {
                if (string.IsNullOrWhiteSpace(def.Name)) continue;
                if (string.Equals(def.Name.Trim(), val, StringComparison.OrdinalIgnoreCase))
                    return def;
            }

            return null;
        }
    }
}
