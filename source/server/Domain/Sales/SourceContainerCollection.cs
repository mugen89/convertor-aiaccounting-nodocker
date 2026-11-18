using System.Collections.Generic;

namespace SchetiSalesConvertor
{
    public class SourceContainerCollection
    {
        public List<SourceContainer> Items { get; } = new List<SourceContainer>();

        public void Add(SourceContainer item)
        {
            Items.Add(item);
        }

        public int Count => Items.Count;

        public void RecalculateAll()
        {
            foreach (var item in Items)
            {
                item.RecalculatePayment();
            }
        }

        public void SetAllDDSDiaries(DDSDiaryDefinition diary)
        {
            foreach (var item in Items)
            {
                item.SetDDSDiary(diary);
            }
        }

        public void SetAllDiffBase(bool value)
        {
            foreach (var item in Items)
            {
                item.Diff_Base_Bool = value;
            }
        }

        // Drops sub-total / grand-total / blank artifact rows that importers
        // pull in from spreadsheets. A row is kept ONLY when all three of
        // DocID, CounterpartyEIK, and a parseable DocDate are present — any
        // missing piece drops the row. Subtotal rows in real Microinvest
        // exports often carry a label string in the DocID column but leave
        // DocDate and EIK blank, so the all-three-required rule catches them
        // while the previous all-three-missing rule did not.
        //
        // requireCounterpartyEik = false waives ONLY the EIK leg. It exists for
        // dynamic imports whose template maps no ЕИК column at all: there every
        // row is blank on EIK by construction, so the strict rule would empty
        // the grid instead of filtering it, and the user is expected to fill the
        // column in afterwards with Form1's ЕИК setter. DocID + DocDate still
        // catch the subtotal/blank artifact rows on that path.
        public int RemoveInvalidRows(bool requireCounterpartyEik = true)
        {
            return Items.RemoveAll(r =>
                string.IsNullOrWhiteSpace(r.DocID) ||
                (requireCounterpartyEik && string.IsNullOrWhiteSpace(r.CounterpartyEIK)) ||
                r.DocDate == null);
        }
    }

}