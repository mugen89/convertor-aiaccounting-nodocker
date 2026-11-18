using System.Collections.Generic;

namespace SchetiSalesConvertor
{


    public static class DDSDiaryDefinitions
    {
        // Master seed list. Used only at NEW-CLIENT creation time
        // (Client constructor deep-clones the entries into the client's
        // own BindingList). Existing clients load their list straight from
        // the ClientDDSDiaryPreferences table — no reconciliation against
        // this list — so editing entries below changes the defaults handed
        // out to new clients, but does NOT retroactively touch saved ones.
        //
        // Every row spells out the per-client mutable defaults
        // (isVisible / isMain / r / g / b) by name so they can be edited
        // inline without having to remember positional ctor order:
        //
        //   isVisible — does the diary show up in Form1's dropdowns at all?
        //   isMain    — flagged on EXACTLY ONE row. Drives the "Главен
        //               дневник" default and the white-row exemption from
        //               the diary RGB tint.
        //   r/g/b     — 0..255 per component. White (255, 255, 255) reads
        //               as "no tint" because the Form1 tinting layer
        //               paints with these values directly.
        public static List<DDSDiaryDefinition> All = new List<DDSDiaryDefinition>
    {
        new DDSDiaryDefinition("11-12 кол", 11, 12, "",                       "DO_20; DDS_20", 0, "Данък 20%", 1,  0, isVisible: true, isMain: true,  r: 255, g: 255, b: 255),
        new DDSDiaryDefinition("13-15 кол", 13, 15, "",                       "DO_0",          4, "",                   2,  7, isVisible: false, isMain: false, r: 88, g: 200, b: 190),
        new DDSDiaryDefinition("14-15 кол", 14, 15, "",                       "DO_0",          4, "",                   3,  7, isVisible: false, isMain: false, r: 88, g: 200, b: 190),
        new DDSDiaryDefinition("16 кол",     0, 16, "",                       "DO_0",          4, "",                   4, 10, isVisible: false, isMain: false, r: 88, g: 200, b: 190),
        new DDSDiaryDefinition("17-18 кол", 17, 18, "Туризъм",                "",              5, "",                   5,  0, isVisible: false, isMain: false, r: 88, g: 200, b: 190),
        new DDSDiaryDefinition("19 кол",    19,  0, "Износ Необлагаеми",      "DO_0",          3, "ДО на доставките със ставка 0%",        6, 10, isVisible: true, isMain: false, r: 193, g: 240, b: 200),
        new DDSDiaryDefinition("20 ВОД",    20,  0, "ВОД",                    "",              2, "ДО на ВОД на стоки",       7,  8, isVisible: true, isMain: false, r: 242, g: 206, b: 239),
        new DDSDiaryDefinition("21 кол",    21,  0, "Туризъм 0 + Марж",       "DO_0",          6, "ДО на доставките по чл.140, 146, 173 ЗДДС",                   8, 10, isVisible: true, isMain: false, r: 218, g: 233, b: 248),
        new DDSDiaryDefinition("22 кол",    22,  0, "услуга от ЧЮЛ",          "DO_0",          6, "ДO на услуги по чл.21 ал.3 и чл.22",                   9, 10, isVisible: true, isMain: false, r: 221, g: 221, b: 211),
        new DDSDiaryDefinition("23 кол",    23,  0, "Дист. Прод и други",     "DO_0",          6, "ДО на доставки по чл.69 [EU]",                  10, 10, isVisible: true, isMain: false, r: 240, g: 102, b: 255),
        new DDSDiaryDefinition("24 кол",    24,  0, "Освободени 0%",          "",              1, "",                  11,  0, isVisible: false, isMain: false, r: 88, g: 200, b: 190),
        new DDSDiaryDefinition("25 кол",    25,  0, "Тристр. Операции",       "DO_0",          6, "",                  12, 10, isVisible: false, isMain: false, r: 88, g: 200, b: 190)
    };
    }

    // Per-client diary preference. The static `All` list seeds new clients;
    // each client then keeps its own mutable copy (deep-cloned via the copy
    // constructor) so edits to DiaryKey / Info3 / IsVisible / IsMain / RGB
    // don't leak across clients.
    //
    // What's mutable vs immutable:
    //   Mutable (user-editable on the Settings tab):
    //     DiaryKey, Info3, IsVisible, IsMain, R, G, B
    //   Immutable (set by the seed, never edited):
    //     Id (legacy ordering / lookup key — must stay stable to reconcile
    //         persisted rows against the static list on load), AmtBaseCol,
    //         AmtTaxCol, DDSVidParam, Row5Index, Info1, Info2
    //
    // R/G/B are concrete 0–255 colour components (no longer nullable). Wired
    // through storage now; consumers in Form1 come in a follow-up turn.
    public class DDSDiaryDefinition
    {
        // Default colour applied when ctor params are omitted. White means
        // "no tint" semantically — distinct from any deliberately-set colour.
        public const int DefaultColourComponent = 255;

        // ===== KEY =====
        public string DiaryKey { get; set; }      // "11-12 кол" — visible choice + lookup key

        // ===== OUTPUT STREAMING (Row 3 amount slots) =====
        // Column index in the Prod row where AmountNet is written (0 = skip).
        public int AmtBaseCol { get; }
        // Column index in the Prod row where AmountTax is written (0 = skip).
        public int AmtTaxCol { get; }

        // Ledger columns 22..25 of дневник продажби (к.22 услуги по чл.21 ал.3
        // и чл.22, к.23 доставки по чл.69 ал.2, к.24 освободени доставки,
        // к.25 тристранни операции) are NOT part of the two subtotal columns:
        //
        //     к.9  (DO_All)  = к.11+13+14+15+16+17+18+19+20+21
        //     к.10 (DDS_All) = к.12+15+18
        //
        // So a diary that streams its base into one of those columns must leave
        // Row 3 cols 9 and 10 EMPTY — writing the amount there double-counts the
        // supply into "общ размер на данъчните основи за облагане с ДДС" and the
        // file is rejected by the НАП check. Keyed on AmtBaseCol (immutable)
        // rather than DiaryKey, which the user can rename per client.
        //
        // This is a legal requirement, not a preference — there is no flag to
        // turn it off. Consumed by OutputGenerator.BuildProdColumns.
        public const int SubtotalExcludedFirstCol = 22;
        public const int SubtotalExcludedLastCol = 25;

        public bool ExcludedFromSubtotals
            => AmtBaseCol >= SubtotalExcludedFirstCol && AmtBaseCol <= SubtotalExcludedLastCol;

        // ===== INFO =====
        public string Info1 { get; }              // free-text description (admin, immutable)
        public string Info2 { get; }              // legacy DDSMapping label (admin, immutable)
        public string Info3 { get; set; }         // free-text accounting description (per-client editable)

        // ===== OUTPUT CONTROL =====
        public int DDSVidParam { get; }           // emitted as Row 3 col 5 (Вид ДДС)
        public int Id { get; }                    // legacy ordering / identification — NOT a DB primary key
        public int Row5Index { get; }             // emitted in the STTV row (drives Row 5 metadata)

        // ===== PER-CLIENT FLAGS =====
        // Visibility on Form1's DDS-diary picker. Default true; flipped on
        // the Settings tab. Hidden diaries are excluded from the "Главен
        // дневник" dropdown but still kept in the per-client list (so flipping
        // visibility back on later doesn't lose any state).
        public bool IsVisible { get; set; } = true;

        // Exactly one entry in a client's list carries IsMain=true. Drives the
        // upcoming Form1 default-diary behaviour. Enforcement (only-one) lives
        // in ClientSettingsForm via the "Главен дневник" dropdown.
        public bool IsMain { get; set; }

        // ===== RGB COLOUR =====
        // Each component is 0–255; default 255 (white). Hand-edited per-diary
        // in DDSDiaryDefinitions.All for new clients, and per-client on the
        // Settings tab afterwards.
        public int R { get; set; } = DefaultColourComponent;
        public int G { get; set; } = DefaultColourComponent;
        public int B { get; set; } = DefaultColourComponent;

        public DDSDiaryDefinition(
            string diaryKey,
            int amtBaseCol,
            int amtTaxCol,
            string info1,
            string info2,
            int ddsVidParam,
            string info3,
            int id,
            int row5Index,
            bool isVisible = true,
            bool isMain = false,
            int r = DefaultColourComponent,
            int g = DefaultColourComponent,
            int b = DefaultColourComponent)
        {
            DiaryKey = diaryKey;
            AmtBaseCol = amtBaseCol;
            AmtTaxCol = amtTaxCol;
            Info1 = info1;
            Info2 = info2;
            DDSVidParam = ddsVidParam;
            Info3 = info3;
            Id = id;
            Row5Index = row5Index;
            IsVisible = isVisible;
            IsMain = isMain;
            R = r;
            G = g;
            B = b;
        }

        // Copy constructor — deep clone for per-client lists. Mirrors the
        // PaymentDefinition copy-ctor pattern: every settable field is copied
        // so the new instance starts identical, then per-client edits diverge.
        public DDSDiaryDefinition(DDSDiaryDefinition src)
            : this(src.DiaryKey,
                   src.AmtBaseCol,
                   src.AmtTaxCol,
                   src.Info1,
                   src.Info2,
                   src.DDSVidParam,
                   src.Info3,
                   src.Id,
                   src.Row5Index,
                   src.IsVisible,
                   src.IsMain,
                   src.R,
                   src.G,
                   src.B)
        {
        }
    }
}
