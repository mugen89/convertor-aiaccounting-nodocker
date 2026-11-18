using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SchetiSalesConvertor
{
    public interface IPaymentDefinitionProvider
    {
        List<PaymentDefinition> GetAll();
    }
}


