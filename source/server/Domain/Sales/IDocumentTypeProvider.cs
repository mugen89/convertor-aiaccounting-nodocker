using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    public interface IDocumentTypeProvider
    {
        List<DocumentTypeDefinition> GetAll();
    }

    public class StaticDocumentTypeProvider : IDocumentTypeProvider
    {
        public List<DocumentTypeDefinition> GetAll()
        {
            return DocumentTypeDefinitions.All;
        }
    }
}