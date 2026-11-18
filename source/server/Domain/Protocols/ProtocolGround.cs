using System.Collections.Generic;

namespace SchetiSalesConvertor.Protocols
{
    // Право на данъчен кредит по протокола — the PURCHASES-side axis.
    //
    // A протокол за самоначисляване lands in BOTH ДДС дневника. The ground
    // (основание) decides where it lands in дневник ПРОДАЖБИ; this decides
    // where it lands in дневник ПОКУПКИ, and it is a separate question: the
    // same чл.82, ал.2, т.3 услуга is credited in full by a trader with only
    // taxable supplies and not at all by an exempt one.
    //
    // Mirrors Purchases.PurchaseDiaryBucket field-for-field on purpose — the
    // POK row it feeds is written by the very same builder — but is declared
    // here so the protocols lane does not inherit the purchases module's
    // treatment semantics (RowCase, BooksGross, …), none of which apply to a
    // document that has no expense lines.
    public enum ProtocolCreditRight
    {
        // Без право на данъчен кредит → POK field 9 (к.9: ДО и данък без ДК).
        NoCredit = 0,
        // Пълен данъчен кредит → POK fields 10 + 11 (к.10 ДО, к.11 ДДС).
        Full = 1,
        // Частичен данъчен кредит → POK fields 12 + 13 (к.12 ДО, к.13 ДДС).
        Partial = 2,
    }

    // Основание за начисляване — the per-protocol choice that decides the whole
    // ДДС-дневник outcome of the document.
    //
    // The sales analogue is DDSDiaryDefinition (the user picks a diary column
    // per row); the purchases analogue is PurchaseTreatmentDefinition (derived
    // from the credit right). A протокол needs BOTH halves at once, so this
    // type carries the sales-side column pair AND the purchases-side defaults.
    //
    // ===== What each field drives in the output =====
    //   ProdBaseCol / ProdTaxCol — ledger columns of дневник продажби that the
    //                    данъчна основа / начислен данък stream into. V3.0
    //                    numbering, i.e. the same index space AmtBaseCol /
    //                    AmtTaxCol use on DDSDiaryDefinition, so the shared
    //                    OutputGenerator.ProdSlots writes them.
    //   ProdDdsVid     — Prod row field 5 (вид на ДДС операцията).
    //   SttvIndex      — the STTV row's field 4.
    //   PokDdsVid      — POK row field 5.
    //   K8a            — Prod col 8 AND POK field 7 — чл.163а / чл.167а marker.
    //   EmitPok        — false → the protocol reaches дневник продажби only.
    //                    Самоначисляване за лични нужди is such a case: there
    //                    is no доставка to credit, the начисленият данък is
    //                    simply owed.
    //   DefaultCredit  — the per-row ProtocolCreditRight seeded on import.
    //   Verified       — TRUE only for a ground whose parameters were read off
    //                    a real accepted file. Everything else is an inferred
    //                    default, flagged as such in the settings grid so the
    //                    user knows to confirm it before filing.
    //
    // Verified ground: „Услуги от доставчик извън страната" — every one of the
    // 93 documents in `Protocol Sample/Protocol sample output.txt` carries
    // Prod DDSVid 6 / STTV 5 / POK DDSVid 3 and streams into к.14 + к.15
    // (продажби) and к.10 + к.11 (покупки).
    public class ProtocolGroundDefinition
    {
        // Stable identity, persisted as ProtocolGroundPreferences.LegacyId.
        // Never renumber — a stored row resolves through this and nothing else.
        public int Id { get; }

        // ===== IMMUTABLE (from the seed) =====
        public string LegalBasis { get; }        // „чл.82, ал.2, т.3 ЗДДС"
        public int ProdBaseCol { get; }
        public int ProdTaxCol { get; }
        public int ProdDdsVid { get; }
        public int SttvIndex { get; }
        public int PokDdsVid { get; }
        public string K8a { get; }
        public bool EmitPok { get; }
        public ProtocolCreditRight DefaultCredit { get; }
        public bool Verified { get; }

        // ===== PER-CLIENT EDITABLE =====
        // Label doubles as the combo-box display AND the lookup key used when an
        // import file carries an „Основание" text column, so a client may rename
        // it to match whatever wording their source spreadsheet uses.
        public string Label { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool IsDefault { get; set; }

        // Grid tint, 0..255 per component. 255,255,255 (white) reads as „no
        // tint" — same convention as DDSDiaryDefinition / PurchaseTreatment.
        public const int DefaultColourComponent = 255;
        public int R { get; set; } = DefaultColourComponent;
        public int G { get; set; } = DefaultColourComponent;
        public int B { get; set; } = DefaultColourComponent;

        public ProtocolGroundDefinition(
            int id,
            string label,
            string legalBasis,
            int prodBaseCol,
            int prodTaxCol,
            int prodDdsVid,
            int sttvIndex,
            int pokDdsVid,
            string k8a,
            bool emitPok,
            ProtocolCreditRight defaultCredit,
            bool verified,
            bool isVisible = true,
            bool isDefault = false,
            int r = DefaultColourComponent,
            int g = DefaultColourComponent,
            int b = DefaultColourComponent)
        {
            Id = id;
            Label = label;
            LegalBasis = legalBasis;
            ProdBaseCol = prodBaseCol;
            ProdTaxCol = prodTaxCol;
            ProdDdsVid = prodDdsVid;
            SttvIndex = sttvIndex;
            PokDdsVid = pokDdsVid;
            K8a = k8a ?? "";
            EmitPok = emitPok;
            DefaultCredit = defaultCredit;
            Verified = verified;
            IsVisible = isVisible;
            IsDefault = isDefault;
            R = r;
            G = g;
            B = b;
        }

        // Copy constructor — deep clone for per-client lists. Mirrors the
        // DDSDiaryDefinition / PurchaseTreatmentDefinition copy-ctor pattern.
        public ProtocolGroundDefinition(ProtocolGroundDefinition src)
            : this(src.Id, src.Label, src.LegalBasis, src.ProdBaseCol, src.ProdTaxCol,
                   src.ProdDdsVid, src.SttvIndex, src.PokDdsVid, src.K8a, src.EmitPok,
                   src.DefaultCredit, src.Verified, src.IsVisible, src.IsDefault,
                   src.R, src.G, src.B)
        {
        }

        // ComboBox items bind via ToString() unless FormattingEnabled is set —
        // same reason ImportTemplate and PurchaseTreatmentDefinition override it.
        public override string ToString() => Label ?? string.Empty;
    }

    public static class ProtocolGrounds
    {
        // Master seed list, used ONLY when a new protocol client is created
        // (ProtocolClient's constructor deep-clones it). Existing clients load
        // their own copy from ProtocolGroundPreferences — editing the labels
        // below changes what NEW clients get, never what saved ones already
        // have. Same contract as DDSDiaryDefinitions.All / PurchaseTreatments.All.
        public static readonly List<ProtocolGroundDefinition> All =
            new List<ProtocolGroundDefinition>
        {
            // ===== VERIFIED =====
            // The whole of the reference sample. Услуги, доставени от данъчно
            // задължено лице извън страната, с място на изпълнение в България;
            // получателят начислява данъка. Sales к.14 + к.15, purchases
            // к.10 + к.11, Prod DDSVid 6, POK DDSVid 3, STTV 5.
            new ProtocolGroundDefinition(
                id: 1, label: "Услуги от доставчик извън страната",
                legalBasis: "чл.82, ал.2, т.3 ЗДДС",
                prodBaseCol: 14, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: true,
                isVisible: true, isDefault: true, r: 255, g: 255, b: 255),

            // ===== INFERRED — confirm before filing =====
            // Вътреобщностно придобиване на стоки. The one parameter that is
            // certainly different is the sales column: ВОП is reported in к.13,
            // not к.14 (к.15 still carries the начислен данък). Everything else
            // is carried over from the verified ground.
            new ProtocolGroundDefinition(
                id: 2, label: "Вътреобщностно придобиване на стоки (ВОП)",
                legalBasis: "чл.84 ЗДДС",
                prodBaseCol: 13, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: false,
                isVisible: true, isDefault: false, r: 242, g: 206, b: 239),

            // Монтаж или инсталиране на стоки от доставчик от ЕС. Also чл.82,
            // ал.2 — same к.14 + к.15 pair as the verified ground.
            new ProtocolGroundDefinition(
                id: 3, label: "Монтаж/инсталиране на стоки от доставчик от ЕС",
                legalBasis: "чл.82, ал.2, т.2 ЗДДС",
                prodBaseCol: 14, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: false,
                isVisible: true, isDefault: false, r: 218, g: 233, b: 248),

            // Природен газ и електроенергия по чл.82, ал.2, т.1 — same pair.
            new ProtocolGroundDefinition(
                id: 4, label: "Природен газ, електроенергия",
                legalBasis: "чл.82, ал.2, т.1 ЗДДС",
                prodBaseCol: 14, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: false,
                isVisible: true, isDefault: false, r: 218, g: 233, b: 248),

            // Обратно начисляване по чл.163а — Приложение №2 част I (отпадъци и
            // цветни метали). чл.163а sits inside чл.82, ал.2–6, so the sales
            // pair stays к.14 + к.15; what is added is the к.8а marker, which
            // lands in BOTH Prod col 8 and POK field 7.
            //
            // NOTE this is the RECIPIENT's protocol. The sales module's own 8a
            // override (OutputGenerator, cols 8/9/11 only) describes the SUPPLIER
            // invoicing such a доставка with no VAT — a different document. The
            // protocols lane deliberately does not route through it.
            new ProtocolGroundDefinition(
                id: 5, label: "Обратно начисляване 163а - 01 (отпадъци)",
                legalBasis: "чл.163а, ал.2 ЗДДС, Приложение №2 част I",
                prodBaseCol: 14, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "01", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: false,
                isVisible: true, isDefault: false, r: 245, g: 226, b: 200),

            // …част II (зърнени и технически култури).
            new ProtocolGroundDefinition(
                id: 6, label: "Обратно начисляване 163а - 02 (зърнени култури)",
                legalBasis: "чл.163а, ал.2 ЗДДС, Приложение №2 част II",
                prodBaseCol: 14, prodTaxCol: 15, prodDdsVid: 6, sttvIndex: 5,
                pokDdsVid: 3, k8a: "02", emitPok: true,
                defaultCredit: ProtocolCreditRight.Full, verified: false,
                isVisible: true, isDefault: false, r: 245, g: 226, b: 200),

            // Стоки/услуги за лични нужди. The odd one out: this is a
            // self-supply at 20%, reported in дневник ПРОДАЖБИ only (к.11 + к.12)
            // — there is no доставка to claim back, so EmitPok is false and the
            // document produces four lines instead of five.
            new ProtocolGroundDefinition(
                id: 7, label: "Стоки/услуги за лични нужди",
                legalBasis: "чл.9, ал.3 / чл.6, ал.3 ЗДДС",
                prodBaseCol: 11, prodTaxCol: 12, prodDdsVid: 0, sttvIndex: 0,
                pokDdsVid: 0, k8a: "", emitPok: false,
                defaultCredit: ProtocolCreditRight.NoCredit, verified: false,
                isVisible: true, isDefault: false, r: 221, g: 221, b: 211),
        };

        public static ProtocolGroundDefinition ById(int id)
            => All.Find(g => g.Id == id);

        public static ProtocolGroundDefinition Default
            => All.Find(g => g.IsDefault) ?? All[0];
    }
}
