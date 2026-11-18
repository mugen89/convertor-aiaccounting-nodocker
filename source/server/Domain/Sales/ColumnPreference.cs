namespace SchetiSalesConvertor
{
    public class ColumnPreference
    {
        public string ColumnName { get; set; }
        public bool IsVisible { get; set; }
        public int OrderIndex { get; set; }

        public ColumnPreference() { }

        public ColumnPreference(string name, bool visible, int order)
        {
            ColumnName = name;
            IsVisible = visible;
            OrderIndex = order;
        }
    }
}
