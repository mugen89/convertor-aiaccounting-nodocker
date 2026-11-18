using System;
using System.Collections.Generic;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Protocols
{
    // МАРКЕР → настройките за двата дневника. One row = one lookup entry.
    //
    // ===== The model, in one line =====
    // A VLOOKUP keyed on the маркер the client's own file carries, exactly as
    // the sales module looks a row up by вид плащане — the key is a маркер
    // here only because the criteria for a протокол are too ambiguous to read
    // off anything the document itself carries.
    //
    // Six fields, and nothing else:
    //
    //   Marker               the lookup key
    //   SalesDiaryKey        → which дневник-продажби column pair
    //   PurchaseTreatmentId  → credit right, чл.163а marker, POK row at all
    //   OperationCode        → Row 2 field 3
    //   LedgerNameSales      → Prod col 4
    //   LedgerNamePurchases  → POK field 4
    //
    // „Наименование" and „Правно основание" were removed on 2026-09-04:
    // descriptive text that reached no output field and made the window harder
    // to read than the six that do.
    //
    // „По подразбиране" went with them, and that is a BEHAVIOUR change:
    // there is NO default rule-set any more. A row whose маркер matches nothing
    // stays unclassified and blocks Generate, rather than quietly taking some
    // other rule-set's ДДС columns — the same contract the sales module's
    // payment lookup has.
    //
    // ===== Where each output parameter comes from =====
    //   дневник ПРОДАЖБИ  →  SalesDiaryKey, a DDSDiaryDefinition — the same
    //                        twelve column presets, with the same rules
    //                        (including „к.22 и нататък не влизат в к.9/к.10"),
    //                        that the sales module offers. Contributes ONLY the
    //                        column pair.
    //   дневник ПОКУПКИ   →  PurchaseTreatmentId, a PurchaseTreatmentDefinition
    //                        — the same seven ДДС третирания the purchases
    //                        module derives. Plus „автоматично по сумите".
    //
    // Three parameters are CONSTANT and come from neither preset — see
    // ProtocolMarkerPresets.ProdDdsVidConst and friends.
    public class ProtocolMarkerPreset
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        // Which seeded rule-set this row started life as, 0 for one the user
        // created. Persisted, and used ONLY to re-attach the immutable seed
        // trio below on load — it is not an output parameter.
        public int SeedId { get; set; }

        // ===== CLASSIFICATION =====

        // The value as it appears in the import file's marker column. Matched
        // case-insensitively and trimmed — a one-to-one rule, like the
        // purchases payment dictionary and for the same reason: a fuzzy match
        // here attaches the wrong ДДС columns to a declaration.
        //
        // BLANK IS LEGAL and expected: the seven seeded rows ship with no
        // marker, and the user types their own code next to the ones they use.
        // A blank row simply never matches a marker — it is still reachable as
        // the default, from the file's „Основание“ text, and from the grid
        // dropdown.
        public string Marker { get; set; }

        // ===== ДНЕВНИЦИ =====

        // DDSDiaryDefinition.DiaryKey, e.g. „14-15 кол“. Blank → the row keeps
        // the fallback's columns.
        // Defaults to "" rather than null so a row the user adds in the grid
        // matches the combo's „(по подразбиране)“ item, whose Value is also
        // "". A null would render as an empty cell the grid cannot re-pick.
        public string SalesDiaryKey { get; set; } = "";

        // PurchaseTreatmentDefinition.Id, or PurchaseAuto to run the purchases
        // lane's amount-based inference per row.
        public const int PurchaseAuto = 0;
        public int PurchaseTreatmentId { get; set; } = PurchaseAuto;

        // ===== Row 2 и текстовете на двата дневника =====
        //
        // Blank falls back to the client-wide default on „Документ и
        // номерация", so a row only has to name what it actually overrides.
        public string OperationCode { get; set; }
        public string LedgerNameSales { get; set; }
        public string LedgerNamePurchases { get; set; }

        // Grid tint, 0..255 per component. 255,255,255 (white) reads as „no
        // tint" — same convention as DDSDiaryDefinition / PurchaseTreatment.
        public const int DefaultColourComponent = 255;
        public int R { get; set; } = DefaultColourComponent;
        public int G { get; set; } = DefaultColourComponent;
        public int B { get; set; } = DefaultColourComponent;

        // ===== ПОТВЪРДЕНО =====
        //
        // The immutable trio re-attached from the seed by SeedId. Not
        // persisted: the seed list is the authority, so a corrected seed
        // reaches every existing client on the next load.
        private bool _seedVerified;
        private string _seedDiaryKey;
        private int _seedTreatmentId;

        public void AttachSeed(bool verified, string diaryKey, int treatmentId)
        {
            _seedVerified = verified;
            _seedDiaryKey = diaryKey;
            _seedTreatmentId = treatmentId;
        }

        // True only for a seeded rule-set whose parameters were read off a real
        // accepted file AND which still carries the seed's own two presets.
        //
        // The second half matters: „Потвърдено“ claims the OUTPUT was checked,
        // and the moment the user repoints either dropdown that claim stops
        // being about anything that was ever checked. Silently keeping the tick
        // would be worse than not having the column.
        public bool Verified
        {
            get
            {
                if (SeedId == 0 || !_seedVerified) return false;
                return string.Equals(SalesDiaryKey ?? "", _seedDiaryKey ?? "",
                                     StringComparison.OrdinalIgnoreCase)
                    && PurchaseTreatmentId == _seedTreatmentId;
            }
        }

        public ProtocolMarkerPreset() { }

        public ProtocolMarkerPreset(ProtocolMarkerPreset src)
        {
            SeedId = src.SeedId;
            Marker = src.Marker;
            SalesDiaryKey = src.SalesDiaryKey;
            PurchaseTreatmentId = src.PurchaseTreatmentId;
            OperationCode = src.OperationCode;
            LedgerNameSales = src.LedgerNameSales;
            LedgerNamePurchases = src.LedgerNamePurchases;
            R = src.R; G = src.G; B = src.B;
            AttachSeed(src._seedVerified, src._seedDiaryKey, src._seedTreatmentId);
        }

        // ===== GRID BINDING =====
        // The purchases side is an int on the wire but a caption in the grid.
        public const string AutoCaption = "Автоматично по сумите";

        public string PurchaseTreatmentDisplay
        {
            get
            {
                if (PurchaseTreatmentId == PurchaseAuto) return AutoCaption;
                var t = PurchaseTreatments.ById(PurchaseTreatmentId);
                return t == null ? AutoCaption : t.Label;
            }
            set
            {
                if (string.IsNullOrWhiteSpace(value)
                    || string.Equals(value, AutoCaption, StringComparison.OrdinalIgnoreCase))
                {
                    PurchaseTreatmentId = PurchaseAuto;
                    return;
                }

                var t = PurchaseTreatments.All.Find(
                    x => string.Equals(x.Label, value, StringComparison.OrdinalIgnoreCase));
                PurchaseTreatmentId = t == null ? PurchaseAuto : t.Id;
            }
        }

        // The дневник-продажби column pair this row streams into, „к.14 / к.15“,
        // read-only. Replaces the two editable Прод.ДО / Прод.ДДС columns the
        // старата „Основания“ tab carried: those duplicated the diary preset and
        // could silently contradict it.
        public string ProdColumnsDisplay
        {
            get
            {
                var d = ProtocolMarkerPresets.FindDiary(SalesDiaryKey);
                if (d == null) return "";
                string b = d.AmtBaseCol > 0 ? "к." + d.AmtBaseCol : "—";
                string t = d.AmtTaxCol > 0 ? "к." + d.AmtTaxCol : "—";
                return b + " / " + t;
            }
        }

        // чл.163а marker and „ражда ли ред в покупки“, both read-only and both
        // decided by the ДДС третиране beside them.
        public string K8aDisplay
        {
            get
            {
                var t = PurchaseTreatments.ById(PurchaseTreatmentId);
                return t == null ? "" : t.K8a;
            }
        }

        public bool EmitPokDisplay
        {
            get
            {
                if (PurchaseTreatmentId == PurchaseAuto) return true;
                var t = PurchaseTreatments.ById(PurchaseTreatmentId);
                return t == null || t.EmitDiaryRows;
            }
        }

        public static string Normalize(string raw)
        {
            return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        }

        public override string ToString() => Marker ?? string.Empty;
    }

    public static class ProtocolMarkerPresets
    {
        // The seven rule-sets a NEW client starts with — the same семь основания
        // the „Основания за начисляване“ tab used to hold, re-expressed as
        // (дневник продажби preset, ДДС третиране) pairs instead of raw column
        // numbers. Every one maps exactly; nothing was lost in the merge.
        //
        // They ship with a BLANK marker on purpose: a marker is whatever code
        // the client's own spreadsheet uses, and inventing plausible ones
        // („EU“, „VOP“) would put text here that matches nothing in any real
        // file. The user types their code next to the rows they use and deletes
        // the rest.
        private struct SeedRow
        {
            public int GroundId;
            public string Marker;
            public string DiaryKey;
            public int TreatmentId;
            public SeedRow(int groundId, string marker, string diaryKey, int treatmentId)
            {
                GroundId = groundId; Marker = marker; DiaryKey = diaryKey; TreatmentId = treatmentId;
            }
        }

        // Treatment ids, from PurchaseTreatments.All.
        private const int TrFullCredit = 1;   // Пълен данъчен кредит
        private const int Tr163a01     = 5;   // Обратно начисляване 163а - 01
        private const int Tr163a02     = 6;   // Обратно начисляване 163а - 02
        private const int TrNoDiary    = 7;   // Не влиза в дневник покупки

        // The seeded markers are PRE-FILLED (2026-09-04). They used to ship
        // blank, on the reasoning that a marker is whatever code the client's
        // own file uses and inventing one would match nothing. That left the
        // column empty and the table hard to read; a placeholder the user
        // retypes to their own code is the better trade. They are short, ASCII
        // and obvious — nothing downstream depends on their value.
        private static readonly SeedRow[] SeedRows =
        {
            new SeedRow(1, "USL",    "14-15 кол", TrFullCredit),   // услуги извън страната ✔
            new SeedRow(2, "VOP",    "13-15 кол", TrFullCredit),   // ВОП
            new SeedRow(3, "MONT",   "14-15 кол", TrFullCredit),   // монтаж/инсталиране
            new SeedRow(4, "ENERG",  "14-15 кол", TrFullCredit),   // природен газ, електроенергия
            new SeedRow(5, "163A01", "14-15 кол", Tr163a01),       // обратно начисляване 163а-01
            new SeedRow(6, "163A02", "14-15 кол", Tr163a02),       // обратно начисляване 163а-02
            new SeedRow(7, "LICHNI", "11-12 кол", TrNoDiary),      // лични нужди — продажби only
        };

        // What a rule-set starts with when nothing says otherwise — operation
        // 459 / „Самоначислен ДДС", which is what every one of the 93
        // documents in the accepted reference sample carries.
        public const string DefaultOperationCode = "459";
        public const string DefaultLedgerName = "Самоначислен ДДС";

        public static List<ProtocolMarkerPreset> Seed()
        {
            var list = new List<ProtocolMarkerPreset>();
            foreach (var s in SeedRows)
            {
                var g = ProtocolGrounds.ById(s.GroundId);
                if (g == null) continue;

                // Код операция and the two дневник captions are seeded HERE
                // since 2026-09-06: their client-wide fields lost their UI when
                // the „Документ и номерация" tab was stripped, because this
                // is where they are defined now. The values are the ones the
                // accepted reference sample carries.
                var p = new ProtocolMarkerPreset
                {
                    SeedId = g.Id,
                    Marker = s.Marker,
                    SalesDiaryKey = s.DiaryKey,
                    PurchaseTreatmentId = s.TreatmentId,
                    OperationCode = DefaultOperationCode,
                    LedgerNameSales = DefaultLedgerName,
                    LedgerNamePurchases = DefaultLedgerName,
                    R = g.R, G = g.G, B = g.B,
                };
                p.AttachSeed(g.Verified, s.DiaryKey, s.TreatmentId);
                list.Add(p);
            }
            return list;
        }

        // Re-attaches the immutable seed trio to a row loaded from the DB, which
        // stores only SeedId. A row whose SeedId matches nothing (shrunken seed,
        // hand-edited DB) simply stays unverified.
        public static void ReattachSeed(ProtocolMarkerPreset p)
        {
            if (p == null || p.SeedId == 0) return;

            foreach (var s in SeedRows)
            {
                if (s.GroundId != p.SeedId) continue;
                var g = ProtocolGrounds.ById(s.GroundId);
                p.AttachSeed(g != null && g.Verified, s.DiaryKey, s.TreatmentId);
                return;
            }
        }

        public static DDSDiaryDefinition FindDiary(string diaryKey)
        {
            if (string.IsNullOrWhiteSpace(diaryKey)) return null;
            return DDSDiaryDefinitions.All.Find(
                x => string.Equals(x.DiaryKey, diaryKey, StringComparison.OrdinalIgnoreCase));
        }

        // Captions for the two combo columns on the settings grid.
        public static string[] SalesDiaryCaptions()
        {
            var list = new List<string>();
            foreach (var d in DDSDiaryDefinitions.All)
                if (!string.IsNullOrWhiteSpace(d.DiaryKey))
                    list.Add(d.DiaryKey);
            return list.ToArray();
        }

        public static string[] PurchaseTreatmentCaptions()
        {
            var list = new List<string> { ProtocolMarkerPreset.AutoCaption };
            foreach (var t in PurchaseTreatments.All)
                list.Add(t.Label);
            return list.ToArray();
        }

        // Turns a classification row into the ground-shaped parameter set the
        // emitter already reads, so NOTHING downstream changes: Prod / POK /
        // STTV are built exactly as they were, and the V2.0 byte-identity of the
        // reference sample is untouched.
        //
        // `net` / `tax` are only consulted when the purchases side is set to
        // „автоматично“ — that runs PurchaseTreatmentInference, the same rule
        // the purchases module applies to its own rows.
        public static ProtocolGroundDefinition BuildGround(
            ProtocolMarkerPreset preset, decimal? net, decimal? tax, ProtocolGroundDefinition fallback)
        {
            if (preset == null) return fallback;

            // --- sales side: the column pair, and nothing else ---
            int baseCol = fallback != null ? fallback.ProdBaseCol : 0;
            int taxCol = fallback != null ? fallback.ProdTaxCol : 0;

            var d = FindDiary(preset.SalesDiaryKey);
            if (d != null) { baseCol = d.AmtBaseCol; taxCol = d.AmtTaxCol; }

            // --- purchases side: credit right, чл.163а marker, POK at all? ---
            int treatmentId = preset.PurchaseTreatmentId;
            if (treatmentId == ProtocolMarkerPreset.PurchaseAuto)
                treatmentId = PurchaseTreatmentInference.InferId(net, tax)
                              ?? PurchaseTreatmentInference.IdFullCredit;

            var tr = PurchaseTreatments.ById(treatmentId);

            string k8a = tr != null ? tr.K8a : "";
            bool emitPok = tr == null || tr.EmitDiaryRows;
            ProtocolCreditRight credit = CreditFrom(tr);

            return new ProtocolGroundDefinition(
                id: MarkerGroundId,
                // The маркер IS the name — there is no separate Наименование
                // any more, so the grid's „Основание" column reads back the
                // key that matched.
                label: preset.Marker ?? "",
                legalBasis: "",
                prodBaseCol: baseCol,
                prodTaxCol: taxCol,
                prodDdsVid: ProdDdsVidConst,
                sttvIndex: SttvIndexConst,
                pokDdsVid: PokDdsVidConst,
                k8a: k8a,
                emitPok: emitPok,
                defaultCredit: credit,
                verified: preset.Verified,
                isVisible: true,
                isDefault: false,
                r: preset.R, g: preset.G, b: preset.B);
        }

        // The three protocol constants — see the class comment on
        // ProtocolMarkerPreset for why they do NOT come from either preset.
        //
        // POK ДДСВид is 3 in every protocol case seen so far, so it stays a
        // constant deliberately. If one ever needs a different value it belongs
        // beside the free-text columns on the classification row, not on either
        // preset.
        public const int ProdDdsVidConst = 6;
        public const int SttvIndexConst = 5;
        public const int PokDdsVidConst = 3;

        // Sentinel id for a ground synthesised from a classification row, so it
        // can never collide with a seeded ProtocolGroundDefinition.Id.
        public const int MarkerGroundId = -100;

        private static ProtocolCreditRight CreditFrom(PurchaseTreatmentDefinition t)
        {
            if (t == null) return ProtocolCreditRight.Full;

            switch (t.Bucket)
            {
                case PurchaseDiaryBucket.Full:
                    return ProtocolCreditRight.Full;
                case PurchaseDiaryBucket.Partial:
                    return ProtocolCreditRight.Partial;
                case PurchaseDiaryBucket.NoCredit:
                    return ProtocolCreditRight.NoCredit;
                default:
                    // Bucket.None is обратно начисляване / не влиза в дневник.
                    // For a протокол the first still claims the credit normally
                    // — the marker is what makes it special, not the columns —
                    // which is what the shipped 163а rule-sets do. The second
                    // emits no POK row at all, so the credit right is moot.
                    return t.EmitDiaryRows ? ProtocolCreditRight.Full : ProtocolCreditRight.NoCredit;
            }
        }
    }
}
