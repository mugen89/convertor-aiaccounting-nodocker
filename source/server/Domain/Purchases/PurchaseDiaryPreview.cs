using System;
using System.Collections.Generic;
using System.Globalization;
using SchetiSalesConvertor.AiAccounting;

namespace SchetiSalesConvertor.Purchases
{
    // ===== Дневник за покупките — Приложение № 11 към чл. 113, ал. 3 ППЗДДС =====
    //
    // A READ-ONLY simulation of the purchases ledger the generated file will
    // produce. Nothing here writes: the builder walks the same documents
    // Generate walks and asks PurchaseFileEmitter for the very POK fields it
    // would emit, then lays them out in the official column order.
    //
    // The one rule this file must never break: it does not compute amounts.
    // Every value in columns 8а..15 comes back from
    // PurchaseFileEmitter.PreviewPok, so a preview that disagrees with the
    // generated file is impossible by construction.
    //
    // Columns 1..8а share their structure with Приложение № 10 (продажби) —
    // DiaryColumnSpec and DiaryRowIdentity live in DiaryLedger.cs and are used
    // by both. The NOTES are written out fresh here: к.6 is the доставчик on
    // this side, the документна номенклатура is not the sales list, and к.9
    // onwards is a completely different ledger.

    public static class PurchaseDiaryColumns
    {
        private static DiaryColumnSpec Id(string num, string header, string note,
                                          bool startsGroup = false)
        {
            return new DiaryColumnSpec
            {
                Number = num, Header = header, Note = note,
                IsAmount = false, StartsGroup = startsGroup
            };
        }

        // `pokField` is the index into the 15-field POK row the value is read
        // from — the preview's only source of amounts.
        private static DiaryColumnSpec Amt(int column, int pokField, string header, string note,
                                           bool startsGroup = false)
        {
            return new DiaryColumnSpec
            {
                Number = column.ToString(CultureInfo.InvariantCulture),
                Header = header, Note = note,
                IsAmount = true, StartsGroup = startsGroup,
                SlotIndex = pokField
            };
        }

        // Column order is the официален образец: 1..15, with 8а between 8 and 9.
        // StartsGroup marks where the form draws a vertical divider, splitting
        // the ledger into: идентификация | документ | без кредит | пълен кредит |
        // частичен кредит | корекции и тристранни.
        public static readonly List<DiaryColumnSpec> All = new List<DiaryColumnSpec>
        {
            Id("1", "№ в дневника",
               "Пореден номер на документа в дневника — последователен в рамките на данъчния период. "
               + "Тук съвпада с номера на статията във файла. Документ извън дневника "
               + "(„Не влиза в дневник покупки“) се показва ЗАЧЕРТАН на своя номер, а не се скрива — "
               + "така броят редове тук е равен на броя изнесени документи."),
            Id("2", "Клон",
               "Клон — четири цифри или празно. Приложението не работи с клонове, така че полето остава празно."),

            Id("3", "Вид док.",
               "Вид на документа по кодова номенклатура: 01 фактура · 02 дебитно известие · "
               + "03 кредитно известие · 07 митническа декларация · 09 протокол или друг документ · "
               + "11/12/13 същите, но при касова отчетност на ДДС.",
               startsGroup: true),
            Id("4", "№ документ",
               "Номер на документа."),
            Id("5", "Дата",
               "Дата на документа."),
            Id("6", "ИН доставчик",
               "Идентификационен номер на контрагента — тук ДОСТАВЧИКЪТ. ЕИК / ЕГН / ДДС номер от ЕС. "
               + "При ВОП и получени услуги по чл.82, ал.2 трябва да е валиден VIES номер."),
            Id("7", "Доставчик",
               "Име на контрагента — доставчикът."),
            Id("8", "Вид стока/услуга",
               "Вид на стоката/услугата — свободен текст. Идва от името на счетоводната операция "
               + "на най-голямата разходна сметка в документа, отрязано на 30 знака."),
            Id("8а", "8а",
               "Доставка по чл.163а или внос по чл.167а от ЗДДС. "
               + "Код 01 — отпадъци и цветни метали · 02 — зърнени и технически култури · 03 — отложен внос."),

            Amt(9, PurchaseFileEmitter.PokNoCredit, "9 · Без ДК (ДО+данък)",
                "ДО и данък на получените доставки, ВОП, получените доставки по чл.82, ал.2 – 6 и вносът "
                + "БЕЗ право на данъчен кредит или без данък → кл.30 от справката-декларация. "
                + "Тук влиза ЦЯЛАТА стойност (основа + данък) — затова редовете с това третиране "
                + "осчетоводяват брутото по разходната сметка и не пълнят 4531.",
                startsGroup: true),

            Amt(10, PurchaseFileEmitter.PokFullNet, "10 · ДО пълен ДК",
                "ДО на получените доставки, ВОП, получените доставки по чл.82, ал.2 – 6, вносът, както и ДО "
                + "на получените доставки, използвани за доставки по чл.69, ал.2, с право на ПЪЛЕН данъчен "
                + "кредит → кл.31.",
                startsGroup: true),
            Amt(11, PurchaseFileEmitter.PokFullVat, "11 · ДДС пълен ДК",
                "ДДС с право на пълен данъчен кредит → кл.41."),

            Amt(12, PurchaseFileEmitter.PokPartNet, "12 · ДО частичен ДК",
                "ДО на получените доставки, ВОП, получените доставки по чл.82, ал.2 – 6 и вносът "
                + "с право на ЧАСТИЧЕН данъчен кредит → кл.32.",
                startsGroup: true),
            Amt(13, PurchaseFileEmitter.PokPartVat, "13 · ДДС частичен ДК",
                "ДДС с право на частичен данъчен кредит → кл.42."),

            Amt(14, PurchaseFileEmitter.PokYearKk, "14 · Год. корекция чл.73",
                "Годишна корекция по чл.73, ал.8 ЗДДС (+/−) — само в ПОСЛЕДНИЯ данъчен период на годината; "
                + "може да е отрицателна → кл.43. Приложението не изчислява годишната корекция: "
                + "полето се попълва в Счетоводство+.",
                startsGroup: true),
            Amt(15, PurchaseFileEmitter.PokDo3D, "15 · ДО тристранна",
                "ДО от придобиване на стоки от посредник в тристранна операция → кл.33. "
                + "Информативна колона — не участва в данъчния кредит."),
        };
    }

    public enum PurchaseDiaryExclusion
    {
        None = 0,
        Treatment,   // „Не влиза в дневник покупки"
        Foreign,     // чужд контрагент — само статия 1 и 2
    }

    // One rendered ledger line. Columns 1..8а and the amount bag come from
    // DiaryRowIdentity; what is added here is the purchases reconciliation.
    public class PurchaseDiaryPreviewRow : DiaryRowIdentity
    {
        // False when the document emits Row 1 / Row 2 but NO POK line ("Не влиза
        // в дневник покупки", or the mixed y==0 branch with no чл.163а marker).
        //
        // Such a row is still SHOWN — struck through — rather than hidden. The
        // first thing anyone checks in a ledger preview is whether the row count
        // equals the document count; a silently missing line looks exactly like a
        // lost document. Showing it struck through says "handled, deliberately
        // out" in the one glance that check takes.
        //
        // It contributes nothing: not to the column totals, not to the value
        // control, not to the СД map.
        public bool InDiary { get; set; } = true;

        // WHY the row is out, so the status banner can separate two very
        // different situations that look identical in the grid:
        //   Treatment — „Не влиза в дневник покупки" (a bookkeeping choice)
        //   Foreign   — чужд контрагент: only Row 1 + Row 2 reach the file and
        //               the ДДС is declared through a separate протокол.
        public PurchaseDiaryExclusion Exclusion { get; set; } = PurchaseDiaryExclusion.None;

        // Row 2's credit for the same document — Σ бруто as the emitter rounds
        // it. The ledger has no cross-column control of the Приложение № 10 kind
        // (к.9 is its own bucket, not a subtotal of the others), so this is what
        // is actually worth checking instead.
        public decimal DocumentGross { get; set; }

        // Every treatment routes a document's whole value into exactly ONE
        // bucket pair: к.9 carries основа+данък, к.10+к.11 and к.12+к.13 carry
        // основа and данък separately. So the five together must reproduce the
        // document's gross — and when they don't, the ДДС дневник and the
        // счетоводна статия are declaring different amounts for one document.
        //
        // к.14 (годишна корекция) and к.15 (тристранна, информативна) are
        // deliberately excluded: neither is part of the document's value.
        public static readonly int[] ValueColumns = { 9, 10, 11, 12, 13 };

        public decimal DeclaredValue { get { return SumOf(ValueColumns); } }

        // Compared on the ROUNDED values both sides came out of the emitter
        // with, so this is an exact equality test rather than a tolerance one.
        // An out-of-diary row declares nothing ANYWHERE by design, so the test
        // does not apply to it — running it would paint every such row red for
        // doing exactly what it was told.
        public bool ValueOk
        {
            get { return !InDiary || DeclaredValue == DocumentGross; }
        }
    }

    public class PurchaseDiaryPreview
    {
        // Шапка (идентификационен блок).
        public string VatNumber { get; set; }     // ИН по ЗДДС: BG + ЕИК
        public string CompanyName { get; set; }
        public string TaxPeriod { get; set; }     // ГГГГММ, без разстояние

        public PurchaseDiaryPreview()
        {
            VatNumber = ""; CompanyName = ""; TaxPeriod = "";
        }

        // EVERY document that reaches the file, in file order — including the
        // ones whose POK line is not written. So Rows.Count == the number of
        // documents exported, which is the count a user compares against.
        public List<PurchaseDiaryPreviewRow> Rows { get; private set; }
            = new List<PurchaseDiaryPreviewRow>();

        // The subset that actually appears in the ДДС дневник. Everything that
        // sums, controls or maps to a справка-декларация cell runs over THIS,
        // never over Rows.
        public IEnumerable<PurchaseDiaryPreviewRow> DiaryRows
        {
            get
            {
                foreach (var r in Rows) if (r.InDiary) yield return r;
            }
        }

        public int DiaryRowCount
        {
            get
            {
                int n = 0;
                foreach (var r in Rows) if (r.InDiary) n++;
                return n;
            }
        }

        // TRUE while the preview is rendering the what-if view described on
        // PurchaseDiaryPreviewBuilder.Build. Nothing downstream reads it except
        // the window's own banner — it exists so the view can never be mistaken
        // for what the file will contain.
        public bool ForeignCheckBypassed { get; set; }

        // Documents shown struck through: emitted to the file, absent from the
        // diary.
        public int SkippedDocuments { get { return Rows.Count - DiaryRowCount; } }

        public int ExcludedBy(PurchaseDiaryExclusion reason)
        {
            int n = 0;
            foreach (var r in Rows) if (r.Exclusion == reason) n++;
            return n;
        }

        public decimal Total(int column)
        {
            decimal t = 0m;
            foreach (var r in DiaryRows) t += r.Amount(column) ?? 0m;
            return t;
        }

        public decimal TotalGross
        {
            get
            {
                decimal t = 0m;
                foreach (var r in DiaryRows) t += r.DocumentGross;
                return t;
            }
        }

        public int ValueFailures
        {
            get
            {
                int n = 0;
                foreach (var r in DiaryRows) if (!r.ValueOk) n++;
                return n;
            }
        }
    }

    public static class PurchaseDiaryPreviewBuilder
    {
        // `ignoreForeignCheck` is a PREVIEW-ONLY what-if: it renders the ledger as
        // though every counterparty were Bulgarian, so the user can see where a
        // foreign document WOULD land. It writes nothing, changes no row and does
        // not touch the client's settings — the generated file is unaffected.
        public static PurchaseDiaryPreview Build(
            PurchaseRowCollection data, PurchaseClient client, bool ignoreForeignCheck = false)
        {
            var preview = new PurchaseDiaryPreview { ForeignCheckBypassed = ignoreForeignCheck };

            var options = PurchaseOutputGenerator.OptionsFor(client);
            if (ignoreForeignCheck) options.ForeignHeaderOnly = false;

            if (client != null)
            {
                string digits = CoreParser.ExtractDigits(client.Bulstat);
                preview.VatNumber = string.IsNullOrEmpty(digits) ? "" : "BG" + digits;
                preview.CompanyName = client.Name ?? "";
            }
            if (data == null) return preview;

            // Fold exactly as Generate folds — same builder, so the document
            // count and the sequence numbers match the file line for line.
            var documents = PurchaseOutputGenerator.BuildDocuments(data);

            int seq = 0;
            DateTime? earliest = null;

            foreach (var doc in documents)
            {
                // Mirrors Generate: undated documents are skipped BEFORE the
                // counter moves, so к.1 lines up with the numbers in the file.
                if (!PurchaseFileEmitter.PreviewIsEmitted(doc)) continue;
                seq++;

                // AiAccParse.Date, not CoreParser — this must be the SAME parse
                // the emitter performs, or a borderline date could render here
                // and be skipped in the file (or vice versa).
                DateTime? docDate = AiAccParse.Date(doc.RawDocDate);
                if (docDate != null && (earliest == null || docDate < earliest))
                    earliest = docDate;

                // Returned for every document, in-diary or not — an
                // out-of-diary one is shown struck through rather than dropped.
                var pok = PurchaseFileEmitter.PreviewPok(doc, seq);

                // A foreign counterparty truncates the document to Row 1 + Row 2,
                // which takes it out of the ledger just as surely as the
                // treatment does — asked of the emitter rather than restated, so
                // the preview cannot disagree with the file.
                bool headerOnly = PurchaseFileEmitter.IsHeaderOnly(doc, options);

                var pr = new PurchaseDiaryPreviewRow
                {
                    InDiary = doc.EmitRow3 && !headerOnly,
                    Exclusion = headerOnly ? PurchaseDiaryExclusion.Foreign
                              : !doc.EmitRow3 ? PurchaseDiaryExclusion.Treatment
                              : PurchaseDiaryExclusion.None,
                    Seq = seq,
                    DocTypeCode = PurchaseFileEmitter.PreviewDocTypeCode(doc),
                    DocNumber = doc.DocNumber ?? "",
                    DocDate = docDate != null
                        ? docDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                        : (doc.RawDocDate ?? ""),
                    CounterpartyId = doc.SupplierVat ?? "",
                    CounterpartyName = doc.SupplierName ?? "",
                    GoodsKind = Field(pok, PurchaseFileEmitter.PokVidStock),
                    Marker8a = Field(pok, PurchaseFileEmitter.PokK8a),
                    DocumentGross = PurchaseFileEmitter.PreviewDocumentGross(doc),
                };

                // Amounts only for a row that is actually in the ledger. An
                // out-of-diary document has zero in every bucket anyway, so this
                // is belt-and-braces — but it makes the intent explicit and keeps
                // a future non-zero case from leaking into the totals.
                if (pr.InDiary)
                {
                    foreach (var spec in PurchaseDiaryColumns.All)
                    {
                        if (!spec.IsAmount) continue;
                        int col = int.Parse(spec.Number, CultureInfo.InvariantCulture);
                        pr.Amounts[col] = PurchaseFileEmitter.PreviewParseAmount(
                            Field(pok, spec.SlotIndex));
                    }
                }

                preview.Rows.Add(pr);
            }

            // Данъчен период (ГГГГММ) is not a field this app stores, so derive
            // it from the EARLIEST document date — the period the batch belongs
            // to in a normal import.
            if (earliest != null)
                preview.TaxPeriod = earliest.Value.ToString("yyyyMM", CultureInfo.InvariantCulture);

            return preview;
        }

        private static string Field(string[] pok, int index)
        {
            return (pok != null && index >= 0 && index < pok.Length) ? pok[index] : "";
        }
    }
}
