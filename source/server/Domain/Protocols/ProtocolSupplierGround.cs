using System.Collections.Generic;
using System.Text;

namespace SchetiSalesConvertor.Protocols
{
    // Основание по доставчик — „this supplier always means чл.82, ал.2, т.3".
    //
    // The protocols lane has the same shape of problem the purchases lane
    // solved with PurchaseSupplierTreatment: the ground cannot be derived from
    // the amounts (every protocol looks like 20% of something), but it IS
    // stable per supplier — a freight forwarder in Slovakia is a чл.82, ал.2,
    // т.3 услуга this month and every month after. So the user classifies a
    // supplier once and the next import arrives already classified.
    //
    // Keyed on ЕИК or ДДС №, normalised to upper-case alphanumerics so
    // „SK1234567890", „SK 1234567890" and „sk1234567890" are one supplier.
    // Stored RAW in ProtocolSupplierGrounds — see the DDL note there for why
    // the UNIQUE constraint is deliberately on the unnormalised value.
    public class ProtocolSupplierGround
    {
        public long Id { get; set; }

        public string SupplierKey { get; set; }   // ЕИК or ДДС №, as typed
        public string SupplierName { get; set; }  // display only
        public int GroundId { get; set; }         // ProtocolGroundDefinition.Id

        // Право на данъчен кредит remembered alongside the ground. -1 means
        // „no opinion" — the ground's DefaultCredit wins. Stored as an int so
        // the sentinel survives a round-trip through SQLite without a nullable.
        public const int NoCreditOpinion = -1;
        public int CreditRight { get; set; } = NoCreditOpinion;

        public ProtocolSupplierGround() { }

        public ProtocolSupplierGround(string key, string name, int groundId, int creditRight)
        {
            SupplierKey = key;
            SupplierName = name;
            GroundId = groundId;
            CreditRight = creditRight;
        }

        // Upper-case alphanumerics only. Returns null for a value that carries
        // no identifying character at all, which callers treat as „unkeyable"
        // rather than as the empty key (every blank supplier would collide).
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));

            return sb.Length == 0 ? null : sb.ToString();
        }
    }

    public static class ProtocolSupplierGroundIndex
    {
        // Last-wins on a duplicate normalised key: two rows that differ only in
        // punctuation are a data-entry mistake, and the settings grid shows
        // both, so resolving silently here beats throwing at import time.
        public static Dictionary<string, ProtocolSupplierGround> Build(
            IEnumerable<ProtocolSupplierGround> entries)
        {
            var map = new Dictionary<string, ProtocolSupplierGround>();
            if (entries == null) return map;

            foreach (var e in entries)
            {
                string key = ProtocolSupplierGround.Normalize(e?.SupplierKey);
                if (key == null) continue;
                map[key] = e;
            }

            return map;
        }
    }
}
