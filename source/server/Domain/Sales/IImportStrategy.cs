using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    public interface IImportStrategy
    {
        SourceContainerCollection Import(string filePath);
    }
}