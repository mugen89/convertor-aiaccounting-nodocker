using System;

namespace SchetiSalesConvertor
{
    public class DDSDiaryTranslator
    {
        private readonly IDDSDiaryProvider _provider;

        public DDSDiaryTranslator(IDDSDiaryProvider provider)
        {
            _provider = provider;
        }

        public DDSDiaryDefinition Translate(string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
                return null;

            string val = rawValue.Trim();

            foreach (var def in _provider.GetAll())
            {
                if (def.DiaryKey == val)
                    return def;
            }

            return null;
        }
    }
}