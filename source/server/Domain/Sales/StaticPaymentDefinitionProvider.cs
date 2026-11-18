using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SchetiSalesConvertor
{
    public class StaticPaymentDefinitionProvider : IPaymentDefinitionProvider
    {
        public List<PaymentDefinition> GetAll()
        {
            if (AppState.ActiveClient?.PaymentDefinitions == null)
                return new List<PaymentDefinition>();

            return AppState.ActiveClient.PaymentDefinitions.ToList();
        }
    }
}
