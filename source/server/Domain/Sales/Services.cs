using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    public static class Services
    {
        public static IPaymentDefinitionProvider PaymentProvider
            = new StaticPaymentDefinitionProvider();

        public static PaymentTypeTranslator PaymentTranslator
            = new PaymentTypeTranslator(PaymentProvider);

        public static IDocumentTypeProvider DocumentTypeProvider
            = new StaticDocumentTypeProvider();

        public static DocumentTypeTranslator DocumentTypeTranslator
            = new DocumentTypeTranslator(DocumentTypeProvider);

        public static IDDSDiaryProvider DDSProvider
            = new StaticDDSDiaryProvider();

        public static DDSDiaryTranslator DDSTranslator
            = new DDSDiaryTranslator(DDSProvider);
    }
}
