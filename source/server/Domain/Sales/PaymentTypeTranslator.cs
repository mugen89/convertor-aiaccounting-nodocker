using System;

namespace SchetiSalesConvertor
{
    public class PaymentTypeTranslator
    {
        private readonly IPaymentDefinitionProvider _provider;

        public PaymentTypeTranslator(IPaymentDefinitionProvider provider)
        {
            _provider = provider;
        }

        // Exact, case-insensitive match against PaymentDefinition.Name (trimmed).
        public PaymentDefinition Translate(string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
                return null;

            string val = rawValue.Trim();

            foreach (var def in _provider.GetAll())
            {
                if (string.IsNullOrWhiteSpace(def.Name))
                    continue;

                if (string.Equals(def.Name.Trim(), val, StringComparison.OrdinalIgnoreCase))
                    return def;
            }

            return null;
        }
    }
}
