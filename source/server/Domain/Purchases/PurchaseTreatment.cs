using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // ДДС третиране от купувача — the purchases analogue of the sales
    // DDSDiaryDefinition, and the reason the sales diary picker does NOT
    // appear in this module.
    //
    // On the SALES side the user picks one of 12 diary columns per row and that
    // choice streams the amounts into a named slot of the 25-field `Prod` row.
    // On the PURCHASES side there is no such choice: the ДДС дневник outcome is
    // DERIVED from how the buyer may credit the input VAT. That derivation is
    // transcribed from the VBA reference:
    //
    //   * the treatment enum itself — `Buyer_Treatment_DDS`
    //     (VBA Purchases/Mod_Enums.txt:29)
    //   * per-row foundation/tax split — `Obj_Inv_Row.Define_Row_DDS_Case`
    //   * per-document outcome        — `OBJ_Invoice.Set_General_Data`
    //
    // and it agrees with the (independently validated) AI Accounting purchases
    // lane, AiPurchaseDocument.ResolveDiary.
    //
    // ===== What each field drives in the output =====
    //   RowCase        — the document-level homogeneity test. Rows of one and the
    //                    same RowCase give a clean outcome; a mix falls through
    //                    to the "смесен" branch (DDSVid 3 / STTV 9 / DiffDO "T").
    //                    -1 means "does not participate in the case test"
    //                    (reverse-charge / not-in-diary are decided by identity).
    //   DdsVid         — Row 3 (POK) field 5, вид на данъчната основа.
    //   DiaryIndex     — the STTV row's field 4 (0 normal / 9 special).
    //   DdsAccountExists — emit the D4531 input-VAT block on Row 2?
    //   K8a            — Row 3 field 7, the V3.0 reverse-charge marker.
    //   BooksGross     — TRUE  → the whole GROSS is booked to the expense account
    //                            and the row contributes no tax (VBA case x>0:
    //                            Seller_Foundation = Item_Amt_Gross, tax = 0).
    //                    FALSE → normal net / tax / gross split.
    //   EmitDiaryRows  — false → the document leaves the ДДС дневник: Row 3
    //                            (POK) is dropped, not blanked (VBA
    //                            `Exception_NO_DDS`). The STTV row SURVIVES —
    //                            VBA `Printable` omits only `Scheti_Row_3`.
    //
    // ===== Which diary column the amounts land in =====
    // Unlike sales there is no column index — the POK row has five fixed amount
    // slots and the treatment picks which pair receives the row:
    //   Bucket.NoCredit  → field 9  (БезДК)
    //   Bucket.Full      → fields 10 + 11 (ПъленДК основа / ДДС)
    //   Bucket.Partial   → fields 12 + 13 (ЧастиченДК основа / ДДС)
    //   Bucket.None      → nothing (reverse charge / not in diary)
    public enum PurchaseDiaryBucket
    {
        None = 0,
        NoCredit = 1,
        Full = 2,
        Partial = 3,
    }

    public class PurchaseTreatmentDefinition
    {
        // Stable identity, persisted as PurchaseTreatmentPreferences.LegacyId.
        // MUST stay in sync with the VBA Buyer_Treatment_DDS numbering — the
        // whole point of keeping the odd ordering below is that a stored row
        // still resolves after this list grows.
        public int Id { get; }

        // ===== IMMUTABLE (from the seed) =====
        public int RowCase { get; }
        public string DdsVid { get; }
        public int DiaryIndex { get; }
        public bool DdsAccountExists { get; }
        public string K8a { get; }
        public bool BooksGross { get; }
        public bool EmitDiaryRows { get; }
        public PurchaseDiaryBucket Bucket { get; }

        // ===== PER-CLIENT EDITABLE =====
        // Label doubles as the combo-box display AND the lookup key used when an
        // import file carries a "ДДС третиране" text column, so a client may
        // rename it to match whatever wording their source spreadsheet uses.
        public string Label { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool IsDefault { get; set; }

        // Grid tint, 0..255 per component. 255,255,255 (white) reads as "no
        // tint" — same convention as DDSDiaryDefinition.
        public const int DefaultColourComponent = 255;
        public int R { get; set; } = DefaultColourComponent;
        public int G { get; set; } = DefaultColourComponent;
        public int B { get; set; } = DefaultColourComponent;

        public PurchaseTreatmentDefinition(
            int id,
            string label,
            int rowCase,
            string ddsVid,
            int diaryIndex,
            bool ddsAccountExists,
            string k8a,
            bool booksGross,
            bool emitDiaryRows,
            PurchaseDiaryBucket bucket,
            bool isVisible = true,
            bool isDefault = false,
            int r = DefaultColourComponent,
            int g = DefaultColourComponent,
            int b = DefaultColourComponent)
        {
            Id = id;
            Label = label;
            RowCase = rowCase;
            DdsVid = ddsVid;
            DiaryIndex = diaryIndex;
            DdsAccountExists = ddsAccountExists;
            K8a = k8a;
            BooksGross = booksGross;
            EmitDiaryRows = emitDiaryRows;
            Bucket = bucket;
            IsVisible = isVisible;
            IsDefault = isDefault;
            R = r;
            G = g;
            B = b;
        }

        // Copy constructor — deep clone for per-client lists. Mirrors the
        // DDSDiaryDefinition / PaymentDefinition copy-ctor pattern.
        public PurchaseTreatmentDefinition(PurchaseTreatmentDefinition src)
            : this(src.Id, src.Label, src.RowCase, src.DdsVid, src.DiaryIndex,
                   src.DdsAccountExists, src.K8a, src.BooksGross, src.EmitDiaryRows,
                   src.Bucket, src.IsVisible, src.IsDefault, src.R, src.G, src.B)
        {
        }

        // ComboBox items bind via ToString() unless FormattingEnabled is set —
        // same reason ImportTemplate overrides it.
        public override string ToString() => Label ?? string.Empty;
    }

    public static class PurchaseTreatments
    {
        // Master seed list, used ONLY when a new purchase client is created
        // (PurchaseClient's constructor deep-clones it). Existing clients load
        // their own copy from PurchaseTreatmentPreferences — editing the labels
        // below changes what new clients get, never what saved ones already have.
        //
        // Ids are the VBA Buyer_Treatment_DDS values; the display order below is
        // by real-world frequency, not by Id.
        public static readonly List<PurchaseTreatmentDefinition> All =
            new List<PurchaseTreatmentDefinition>
        {
            // Пълен данъчен кредит — the overwhelmingly common case, hence the
            // default. VBA: ROW_DDS_CASE 1 → Purchases_Diary_Index 0, DDS_VID 1.
            new PurchaseTreatmentDefinition(
                id: 1, label: "Пълен данъчен кредит",
                rowCase: 1, ddsVid: "1", diaryIndex: 0, ddsAccountExists: true,
                k8a: "", booksGross: false, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.Full,
                isVisible: true, isDefault: true, r: 255, g: 255, b: 255),

            // Частичен данъчен кредит. VBA: ROW_DDS_CASE 2 → index 0, DDS_VID 2.
            new PurchaseTreatmentDefinition(
                id: 4, label: "Частичен данъчен кредит",
                rowCase: 2, ddsVid: "2", diaryIndex: 0, ddsAccountExists: true,
                k8a: "", booksGross: false, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.Partial,
                isVisible: true, isDefault: false, r: 218, g: 233, b: 248),

            // Без данъчен кредит. VBA: ROW_DDS_CASE 0 → index 9, DDS_VID 0, no
            // 4531, and the GROSS is booked to the expense account.
            new PurchaseTreatmentDefinition(
                id: 3, label: "Без данъчен кредит",
                rowCase: 0, ddsVid: "0", diaryIndex: 9, ddsAccountExists: false,
                k8a: "", booksGross: true, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.NoCredit,
                isVisible: true, isDefault: false, r: 245, g: 226, b: 200),

            // Необлагаема с ДДС — no VAT to credit, so it behaves as "без
            // данъчен кредит" on the wire (VBA BT_Unassigned carries no separate
            // branch; it falls into the same no-credit aggregate).
            new PurchaseTreatmentDefinition(
                id: 2, label: "Необлагаема с ДДС",
                rowCase: 0, ddsVid: "0", diaryIndex: 9, ddsAccountExists: false,
                k8a: "", booksGross: true, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.NoCredit,
                isVisible: true, isDefault: false, r: 245, g: 226, b: 200),

            // Обратно начисляване по чл.163а — the K8a marker is the V3.0
            // addition that bumped the POK row from 14 to 15 fields.
            // VBA: index 9, DDS_VID 3, no 4531.
            //
            // booksGross is TRUE here, which is easy to misread. Under reverse
            // charge the SUPPLIER charges no VAT, so the invoice's "gross" is its
            // net and there is no input VAT to put in 4531. The VBA reaches the
            // same place from the other direction: with none of the credit
            // columns filled, Define_Row_DDS_Case hits its x=y=z=0 branch and
            // sets Seller_Foundation = Item_Amt_Gross with zero tax. Booking the
            // gross also makes Row 2 balance unconditionally — if a user (or a
            // sloppy source file) leaves a VAT amount on a reverse-charge row,
            // the debit still equals the credit instead of silently emitting an
            // out-of-balance statement.
            new PurchaseTreatmentDefinition(
                id: 5, label: "Обратно начисляване 163а - 01",
                rowCase: -1, ddsVid: "3", diaryIndex: 9, ddsAccountExists: false,
                k8a: "01", booksGross: true, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.None,
                isVisible: true, isDefault: false, r: 242, g: 206, b: 239),

            new PurchaseTreatmentDefinition(
                id: 6, label: "Обратно начисляване 163а - 02",
                rowCase: -1, ddsVid: "3", diaryIndex: 9, ddsAccountExists: false,
                k8a: "02", booksGross: true, emitDiaryRows: true,
                bucket: PurchaseDiaryBucket.None,
                isVisible: true, isDefault: false, r: 242, g: 206, b: 239),

            // Не влиза в дневник покупки. VBA `Exception_NO_DDS` — Row 3 AND the
            // STTV row are dropped entirely; Row 1 / Row 2 / cash are unaffected.
            new PurchaseTreatmentDefinition(
                id: 7, label: "Не влиза в дневник покупки",
                rowCase: -1, ddsVid: "0", diaryIndex: 0, ddsAccountExists: false,
                k8a: "", booksGross: true, emitDiaryRows: false,
                bucket: PurchaseDiaryBucket.None,
                isVisible: true, isDefault: false, r: 221, g: 221, b: 211),
        };

        public static PurchaseTreatmentDefinition ById(int id)
            => All.Find(t => t.Id == id);

        public static PurchaseTreatmentDefinition Default
            => All.Find(t => t.IsDefault) ?? All[0];
    }
}
