using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SchetiSalesConvertor
{
    public interface IDDSDiaryProvider
    {
        List<DDSDiaryDefinition> GetAll();
    }

    public class StaticDDSDiaryProvider : IDDSDiaryProvider
    {
        public List<DDSDiaryDefinition> GetAll()
        {
            return DDSDiaryDefinitions.All;
        }
    }
}
