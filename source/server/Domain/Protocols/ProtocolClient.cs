using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace SchetiSalesConvertor.Protocols
{
    // Per-client settings bag for the protocols module. Persisted as a SINGLE
    // row in ProtocolPreferences (UNIQUE on ClientId). Same expansion policy as
    // ClientPreferences / PurchasePreferences: add a property here with a sane
    // default + a column via AddColumnIfMissing, always with a DEFAULT so
    // existing rows backfill.
    public class ProtocolPreferences
    {
        public long Id { get; set; }

        // ===== Номерация =====
        //
        // „Последен използван № на протокол“ — the number ALREADY in
        // Счетоводство+ for this client. The next generated protocol is this
        // value + 1, zero-padded back to the same width, so entering
        // „0000000100“ produces 0000000101, 0000000102, … exactly as the
        // reference file numbers them.
        //
        // Stored as the raw string the user typed, not as a number: the width
        // is part of the setting and „101“ and „0000000101“ are different
        // documents to Счетоводство+.
        public string LastDocumentId { get; set; } = "";

        // Bump LastDocumentId to the last number actually emitted, right after
        // a successful generate. OFF by default — a generate that the user then
        // discards (wrong period, wrong file) would otherwise burn a block of
        // numbers, and the field is one edit away in the settings form.
        public bool AutoAdvanceNumbering { get; set; } = false;

        // Дата на протокола = датата на документа.
        //
        // TRUE (the default) is what the reference sample carries: every one of
        // its 93 protocols is dated on the day of the invoice it self-charges.
        // FALSE means the client issues all its protocols on one day — then the
        // date is entered once for the batch on the form.
        //
        // Either way it is NOT imported: the source file lists documents, not
        // protocols. See ProtocolDynamicTargetFields.
        public bool ProtocolDateEqualsDocumentDate { get; set; } = true;

        // Счетоводна дата = датата на документа.
        //
        // FALSE by default, which is what the reference sample carries: every
        // one of its 93 protocols is booked on 01.10.2026 while the document
        // dates run across July — the batch is declared in one period.
        //
        // TRUE books each protocol on its own document's date. It also makes
        // the „не по-рано от документа" rule trivially true, since the two
        // dates are then equal.
        public bool AccountingDateEqualsDocumentDate { get; set; } = false;

        // Пропускай български контрагенти при генериране.
        //
        // A протокол за самоначисляване exists because the supplier did not
        // charge Bulgarian ДДС; a български контрагент charges it itself, so
        // there is nothing to self-charge. ON by default.
        //
        // It is an OUTPUT-TIME filter only. Such rows are imported, visible and
        // fully editable either way — the toggle decides whether they reach the
        // FILE, nothing else.
        public bool SkipBulgarianCounterparties { get; set; } = true;

        // ===== Row 1 =====
        //
        // Вид на документа по номенклатурата на Приложение №10.
        //
        // NO UI since 2026-09-06 — a протокол за самоначисляване is код 09
        // („протокол или друг документ"), which is what the accepted
        // reference file carries and what the module assumes. The field and its
        // column stay so a stored non-default value still emits, and so the
        // setting is one line away if 91/93/94/95 (протоколи по чл.151в) ever
        // turn out to be needed.
        public string DocumentTypeCode { get; set; } = "9";

        // ===== Row 2 (само данъчните сметки) =====
        //
        // Дт 4531 (данъчен кредит) / Кт 4532 (начислен данък) for the tax
        // amount, and nothing else — a протокол за самоначисляване moves no
        // money, it only recognises the ДДС on both sides. Both accounts are
        // exposed because a chart of accounts may number them differently.
        public string TaxDebitAccount { get; set; } = "4531";
        public string TaxCreditAccount { get; set; } = "4532";

        // Where the начисленият данък is debited when there is NO right to
        // deduct it: the VAT is then a cost, not a receivable, so 4531 would be
        // wrong. Blank = fall back to TaxDebitAccount, which keeps the previous
        // behaviour for a client who never sets it.
        public string NoCreditDebitAccount { get; set; } = "";

        // Row 2 field 3, and the two дневник captions.
        //
        // NO UI since 2026-09-06: all three are defined per rule-set in
        // „Основания и маркери", which is where the user now expects to
        // find them. They survive here as the fallback a BLANK cell in that
        // table falls through to — without it a blank would emit an empty
        // операция, which Счетоводство+ will not take.
        public string OperationCode { get; set; } = "459";

        // Основание за дневник ПРОДАЖБИ / ПОКУПКИ — the „вид на стоката или
        // услугата" slot each ledger row carries (Prod col 4, POK field 4).
        //
        // `OperationName` keeps its name because it keeps its DB column: it is
        // now the ПРОДАЖБИ default, and OperationNamePurchases is the new
        // sibling. Renaming the column would mean an ALTER against an existing
        // object, which this repository's additive contract forbids — see
        // ProtocolRepository.EnsureProtocolColumns.
        //
        // Both default to „Самоначислен ДДС“, which is what the reference
        // sample carries on both rows, so an existing client's output does not
        // move until the user deliberately splits the two.
        public string OperationName { get; set; } = "Самоначислен ДДС";
        public string OperationNamePurchases { get; set; } = "Самоначислен ДДС";

        // ===== STTV коментар =====
        //
        // The protocol replaces the supplier's invoice in the ledger, so the
        // only surviving link back to it is this comment. Prefix + номер, and
        // optionally the invoice date — „ф. 420112601197“ or
        // „ф. 420112601197 от 16.07.2026“.
        public string CommentPrefix { get; set; } = "ф. ";
        public bool CommentIncludeDate { get; set; } = false;

        // ===== Суми =====
        //
        // Applied when the source carries a base but no tax (or the reverse).
        // 20 covers every ground in the seed list.
        public decimal DefaultVatRate { get; set; } = 20m;

        // Guards the „Основание“ mass setter the same way PurchasePreferences
        // .TreatmentLocked guards the ДДС-третиране one: the ground decides
        // which ledger column the whole batch lands in, and a careless bulk
        // flip is a wrong declaration rather than a cosmetic mistake.
        public bool GroundLocked { get; set; } = true;

        // ===== Версия на изходния файл =====
        //
        // 2 → „Text Export To BMScety V2.0“; 3 → V3.0. The ONLY difference is
        // the чл.163а marker field, which V3 inserts into both diary rows
        // (Prod col 8, POK field 7), shifting every column after it right by
        // one. Rows 1, 2 and STTV are identical in both.
        //
        // Defaults to 2 ON PURPOSE. The only протоколи file we know
        // Счетоводство+ has accepted is the V2.0 reference sample, and V2 mode
        // reproduces it byte-for-byte. V3 is the shape the sales and purchases
        // lanes ship — accepted there, never yet tried for a протокол — so it
        // is opt-in until someone files one successfully. Flip it back if that
        // ever happens.
        //
        // A ground carrying a K8a marker (обратно начисляване чл.163а) has
        // nowhere to put it in V2; ProtocolFileEmitter surfaces that rather
        // than dropping it silently.
        public const int OutputVersionV2 = 2;
        public const int OutputVersionV3 = 3;
        public int OutputVersion { get; set; } = OutputVersionV2;
    }

    // A protocols client. Deliberately a SEPARATE record from both the sales
    // `Client` and the purchases `PurchaseClient`, stored in its own table
    // (ProtocolClients) — same product decision as the purchases split: the
    // name is a working tag, and nothing about the three lists is meant to line
    // up. Adding, renaming or deleting a protocol client cannot touch either of
    // the other two modules.
    public class ProtocolClient
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }

        // Счетоводна папка — Row 1 field 7. Decimal for the same reason as
        // Client.FolderId / PurchaseClient.FolderId; rendering rules live in
        // CoreParser.FormatFolder so every entry point agrees.
        public decimal FolderId { get; set; }

        public List<ColumnPreference> ColumnPreferences { get; set; }
        public BindingList<VatSubstitution> VatSubstitutions { get; set; }

        // Основание по доставчик. Empty for a new client and filled from the
        // grid over the first import or two.
        public BindingList<ProtocolSupplierGround> SupplierGrounds { get; set; }

        // „Основания и маркери“ — the ONE classification table since
        // 2026-09-04, replacing the separate Grounds + MarkerPresets pair. A new
        // client gets the seven seeded rule-sets with blank markers; see
        // ProtocolMarkerPresets.Seed.
        public BindingList<ProtocolMarkerPreset> MarkerPresets { get; set; }

        public ProtocolPreferences Preferences { get; set; }

        public ProtocolClient(string name, string bulstat, string vatNumber)
        {
            Name = Normalize(name);
            // Stored verbatim (trimmed); the emitter strips it to digits for the
            // BULSTAT header line, as on the other two lanes.
            Bulstat = Normalize(bulstat);
            VatNumber = Normalize(vatNumber);
            FolderId = 0m;

            ColumnPreferences = new List<ColumnPreference>();
            VatSubstitutions = new BindingList<VatSubstitution>();
            SupplierGrounds = new BindingList<ProtocolSupplierGround>();
            MarkerPresets = new BindingList<ProtocolMarkerPreset>(ProtocolMarkerPresets.Seed());
            SupplierGrounds.ListChanged += (s, e) => _supplierIndex = null;
            Preferences = new ProtocolPreferences();
        }

        // There is NO default rule-set (2026-09-04).
        //
        // A протокол's ДДС columns are not something to guess at: a row whose
        // маркер matches nothing stays unclassified and blocks Generate, rather
        // than quietly borrowing some other rule-set's columns. Same contract
        // the sales module's вид-плащане lookup has.
        //
        // The method is kept, returning null, so the intent is stated where the
        // old default used to live rather than only in a commit message.
        public ProtocolMarkerPreset DefaultClassification
        {
            get { return null; }
        }

        // Маркерът от файла → classification row. One-to-one on the marker
        // text, casing and outer whitespace aside — the same rule the purchases
        // payment dictionary settled on, and for the same reason: a fuzzy match
        // here picks the wrong ДДС columns for a declaration.
        //
        // A row with a BLANK marker is skipped rather than matching everything:
        // the seven seeded rule-sets ship blank, and „“ must not swallow the
        // lookup.
        public ProtocolMarkerPreset FindMarkerPreset(string marker)
        {
            if (MarkerPresets == null) return null;
            if (string.IsNullOrWhiteSpace(marker)) return null;

            string needle = marker.Trim();
            foreach (var p in MarkerPresets)
            {
                if (string.IsNullOrWhiteSpace(p.Marker)) continue;
                if (string.Equals(p.Marker.Trim(), needle, StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            return null;
        }

        // A second lookup key, for a file that carries its codes in an
        // „Основание“ column rather than a „Маркер“ one. It matches the same
        // MARKER — Наименование no longer exists, and inventing a second
        // vocabulary to match against would defeat the point of one lookup key.
        public ProtocolMarkerPreset FindClassification(string text)
        {
            return FindMarkerPreset(text);
        }

        // ===== Основание по доставчик =====
        //
        // Rebuilt lazily and dropped by the BindingList's ListChanged, so an
        // edit in the settings form takes effect on the next import with no
        // explicit invalidation at the call sites. Null until first use.
        private Dictionary<string, ProtocolSupplierGround> _supplierIndex;

        private Dictionary<string, ProtocolSupplierGround> SupplierIndex
        {
            get
            {
                if (_supplierIndex == null)
                    _supplierIndex = ProtocolSupplierGroundIndex.Build(SupplierGrounds);
                return _supplierIndex;
            }
        }

        // The entry this client has recorded for a supplier, or null. ЕИК first
        // (the more stable identifier), then ДДС № — which is the one that
        // matters here, since a protocol supplier is by definition foreign and
        // usually has no ЕИК at all.
        public ProtocolSupplierGround FindSupplierGround(string eik, string vat)
        {
            var index = SupplierIndex;
            if (index.Count == 0) return null;

            ProtocolSupplierGround hit;
            string key = ProtocolSupplierGround.Normalize(eik);
            if (key != null && index.TryGetValue(key, out hit)) return hit;

            key = ProtocolSupplierGround.Normalize(vat);
            if (key != null && index.TryGetValue(key, out hit)) return hit;

            return null;
        }

        // Record `ground` (and optionally the credit right) for a supplier,
        // replacing any entry already stored under the same normalised key.
        // Returns false when the supplier cannot be keyed at all, which the
        // caller reports rather than silently dropping.
        public bool RememberSupplierGround(
            string eik, string vat, string name,
            ProtocolGroundDefinition ground, ProtocolCreditRight? credit)
        {
            if (ground == null) return false;

            string raw = !string.IsNullOrWhiteSpace(vat) ? vat : eik;
            string key = ProtocolSupplierGround.Normalize(raw);
            if (key == null) return false;

            int creditValue = credit.HasValue
                ? (int)credit.Value
                : ProtocolSupplierGround.NoCreditOpinion;

            foreach (var e in SupplierGrounds)
            {
                if (ProtocolSupplierGround.Normalize(e.SupplierKey) != key) continue;
                e.GroundId = ground.Id;
                e.CreditRight = creditValue;
                if (!string.IsNullOrWhiteSpace(name)) e.SupplierName = name.Trim();
                _supplierIndex = null;
                return true;
            }

            SupplierGrounds.Add(new ProtocolSupplierGround(
                raw.Trim(), (name ?? "").Trim(), ground.Id, creditValue));
            return true;
        }

        // „Основание по доставчик“ resolved a ground by its stable id. The
        // table, its model and its loader survive unused (see
        // RememberSupplierGround above and the note in Protocols_Module.md), but
        // there is no per-client ground list to resolve against any more — the
        // classification table replaced it on 2026-09-04. Nothing calls this
        // path, so it is gone rather than left returning null.

        // ===== Номерация =====
        //
        // Номерът на протокола е ВИНАГИ 10-цифрен (2026-09-08, на клиента).
        //
        // Before this, the width came from whatever the user typed into
        // „последен използван №“ — so „100“ produced „101“ and „0000000100“
        // produced „0000000101“, and the setting silently decided the format of
        // every number in the file. It is a fixed-width field, so that was a
        // way to emit a wrong one.
        //
        // The stored width is still READ, and still wins when it is LARGER: a
        // client already numbering past ten digits keeps its width. This is a
        // floor, not an override.
        public const int DocumentIdDigits = 10;

        // Pads the trailing run of digits to DocumentIdDigits.
        //
        // The single place a протокол number gets its shape — generated,
        // typed into the grid, or pasted — because ProtocolRow.ProtocolNo runs
        // every assignment through it. That is what keeps „what is on screen“
        // and „what is in the file“ the same string.
        //
        // Blank in, blank out: Renumber clears the number of an excluded row,
        // and that must stay empty rather than becoming „0000000000“.
        //
        // ⚠ A PREFIXED number keeps its prefix and pads only the digits, so
        // „ПР-100“ → „ПР-0000000100“ — thirteen characters, not ten. The rule
        // the user gave is about the digit run; a client who types a prefix has
        // deliberately chosen a different shape and is not overridden here.
        public static string NormalizeDocumentId(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0) return s;

            int i = s.Length;
            while (i > 0 && char.IsDigit(s[i - 1])) i--;
            if (i == s.Length) return s;          // no trailing digits — leave it alone

            string prefix = s.Substring(0, i);
            string digits = s.Substring(i);

            if (digits.Length < DocumentIdDigits)
                digits = digits.PadLeft(DocumentIdDigits, '0');

            return prefix + digits;
        }

        // Splits „последен използван №“ into its numeric value and its printed
        // width. „0000000100“ → (100, 10); „100“ → (100, 3); blank or
        // non-numeric → (0, 0), which makes the first protocol „0000000001“.
        //
        // Only the trailing run of digits is read, so a prefixed number like
        // „ПР-0100“ still advances — the prefix is preserved and reprinted.
        public void SplitLastDocumentId(out string prefix, out long value, out int width)
        {
            prefix = "";
            value = 0;
            width = 0;

            string raw = (Preferences?.LastDocumentId ?? "").Trim();
            if (raw.Length == 0) return;

            int i = raw.Length;
            while (i > 0 && char.IsDigit(raw[i - 1])) i--;
            if (i == raw.Length) return; // no trailing digits at all

            prefix = raw.Substring(0, i);
            string digits = raw.Substring(i);
            width = digits.Length;

            long parsed;
            if (long.TryParse(digits, out parsed)) value = parsed;
        }

        // The n-th protocol number after the stored one (n is 1-based).
        public string NextDocumentId(int offset)
        {
            string prefix;
            long value;
            int width;
            SplitLastDocumentId(out prefix, out value, out width);

            long next = value + offset;
            string digits = next.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // The stored width, but never below the fixed 10 — see
            // DocumentIdDigits.
            int target = Math.Max(width, DocumentIdDigits);
            if (digits.Length < target) digits = digits.PadLeft(target, '0');

            return prefix + digits;
        }

        private static string Normalize(string input)
            => string.IsNullOrWhiteSpace(input) ? string.Empty : input.Trim();

        // Identity is the Bulstat, same as Client / PurchaseClient.
        public override bool Equals(object obj)
        {
            if (obj == null || obj.GetType() != typeof(ProtocolClient)) return false;
            return Bulstat == ((ProtocolClient)obj).Bulstat;
        }

        public override int GetHashCode() => (Bulstat ?? string.Empty).GetHashCode();

        public override string ToString() => Name ?? string.Empty;
    }
}
