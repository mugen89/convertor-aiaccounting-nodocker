using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor
{
    // ===== Дневник за продажбите — Приложение № 10 към чл. 113, ал. 2 ППЗДДС =====
    //
    // A READ-ONLY simulation of the sales ledger the generated file will
    // produce. Nothing here writes: DiaryPreviewBuilder walks the same rows
    // Generate walks, asks OutputGenerator for the very strings it would emit,
    // and lays them out in the official column order so the user can eyeball
    // where the money landed before shipping the .txt.
    //
    // The one rule this file must never break: it does not compute amounts.
    // Every value in columns 8а..25 comes back from
    // OutputGenerator.PreviewProdSlots, so a preview that disagrees with the
    // generated file is impossible by construction.

    // DiaryColumnSpec and the identification block (columns 1..8а) live in
    // DiaryLedger.cs — they are shared verbatim with Приложение № 11 (покупки).

    public static class DiaryColumns
    {
        // Output column N maps to slot index N - PreviewFirstProdColumn.
        private static int Slot(int outputColumn)
        {
            return outputColumn - OutputGenerator.PreviewFirstProdColumn;
        }

        private static DiaryColumnSpec Id(string num, string header, string note,
                                          bool startsGroup = false)
        {
            return new DiaryColumnSpec
            {
                Number = num, Header = header, Note = note,
                IsAmount = false, StartsGroup = startsGroup
            };
        }

        private static DiaryColumnSpec Amt(int outputColumn, string header, string note,
                                           bool startsGroup = false)
        {
            return new DiaryColumnSpec
            {
                Number = outputColumn.ToString(CultureInfo.InvariantCulture),
                Header = header, Note = note,
                IsAmount = true, StartsGroup = startsGroup,
                SlotIndex = Slot(outputColumn)
            };
        }

        // Column order is the официален образец: 1..25, with 8а between 8 and 9.
        // StartsGroup marks where the form draws a vertical divider, splitting
        // the ledger into: идентификация | документ | сборни | 20% |
        // самоначисляване | 9% | 0% и извън страната | освободени и тристранни.
        public static readonly List<DiaryColumnSpec> All = new List<DiaryColumnSpec>
        {
            Id("1", "№ в дневника",
               "Пореден номер на документа в дневника — уникален в рамките на данъчния период, последователен."),
            Id("2", "Клон",
               "Клон. Историческо поле; обикновено 0000 или празно."),

            Id("3", "Вид док.",
               "Вид на документа по кодова номенклатура: 01 фактура · 02 дебитно известие · "
               + "03 кредитно известие · 04 регистър по чл.123, ал.5 · 07 митнически документ · "
               + "09 протокол или друг документ · 11/12/13 същите, но касова отчетност · "
               + "81 отчет за извършените продажби · 82 отчет по специалния ред на облагане на маржа · "
               + "91/93/94 протоколи по чл.151в · 95 протокол за безвъзмездно предоставяне на храни.",
               startsGroup: true),
            Id("4", "№ документ",
               "Номер на документа — до 20 знака."),
            Id("5", "Дата",
               "Дата на документа."),
            Id("6", "ИН контрагент",
               "Идентификационен номер на контрагента — ЕИК / ЕГН / ДДС номер от ЕС. "
               + "Празно при отчети за продажби. За ВОД и услуги по чл.21, ал.2 трябва да е валиден VIES номер."),
            Id("7", "Контрагент",
               "Име на контрагента."),
            Id("8", "Вид стока/услуга",
               "Вид на стоката/услугата — свободен текст."),
            Id("8а", "8а",
               "Доставка по чл.163а или внос по чл.167а от ЗДДС. "
               + "Код 01 — отпадъци и цветни метали · 02 — зърнени и технически култури · 03 — отложен внос. "
               + "При доставка по чл.163а данъчната основа отива в к.11, но в к.12 не се посочва размер на данъка."),

            Amt(9, "9 · Всичко ДО",
                "Общ размер на данъчните основи за облагане с ДДС. Сборна колона → кл.01 от справката-декларация. "
                + "Контрола: к.9 = к.11 + к.13 + к.14 + к.17 + к.19 + к.20 + к.21 + к.22 + к.23 "
                + "(освободените по к.24 и тристранните по к.25 не влизат).",
                startsGroup: true),
            Amt(10, "10 · Всичко ДДС",
                "Всичко начислен ДДС. Сборна колона → кл.20 от справката-декларация. "
                + "Контрола: к.10 = к.12 + к.15 + к.16 + к.18."),

            Amt(11, "11 · ДО 20%",
                "Данъчна основа на облагаемите доставки със ставка 20%, вкл. дистанционни продажби с място "
                + "на изпълнение на територията на страната. Основната колона за нормалните фактури.",
                startsGroup: true),
            Amt(12, "12 · ДДС 20%",
                "Начислен ДДС за доставките по к.11 и начислен данък (20%) в други предвидени от ЗДДС случаи."),

            Amt(13, "13 · ДО ВОП",
                "Данъчна основа на вътреобщностните придобивания. Протоколът по чл.117 при ВОП влиза с код 09.",
                startsGroup: true),
            Amt(14, "14 · ДО чл.82",
                "Данъчна основа на получените доставки по чл.82, ал.2 – 6 от ЗДДС — самоначисляване при услуги "
                + "от чужбина и др."),
            Amt(15, "15 · ДДС ВОП+к.14",
                "Начислен ДДС за ВОП и за доставките по к.14 — общ за к.13 и к.14."),
            Amt(16, "16 · ДДС лични нужди",
                "Начислен данък за доставки на стоки и услуги за лични нужди — протокол по чл.9, ал.3 / чл.6, ал.3."),

            Amt(17, "17 · ДО 9%",
                "Данъчна основа на облагаемите доставки със ставка 9% — настаняване и др. по чл.66, ал.2.",
                startsGroup: true),
            Amt(18, "18 · ДДС 9%",
                "Начислен ДДС за доставките по к.17."),

            Amt(19, "19 · ДО 0% гл.3",
                "Данъчна основа на доставките със ставка 0% по глава трета от ЗДДС — износ, международен транспорт.",
                startsGroup: true),
            Amt(20, "20 · ДО ВОД",
                "Данъчна основа на вътреобщностните доставки. Обвързана с VIES."),
            Amt(21, "21 · ДО чл.140/146/173",
                "Данъчна основа на доставките със ставка 0% по чл.140, чл.146 и чл.173, ал.1 и 4."),
            Amt(22, "22 · ДО чл.21 ал.2",
                "Данъчна основа на доставки на услуги по чл.21, ал.2 с място на изпълнение в друга държава членка. "
                + "Също влиза във VIES."),
            Amt(23, "23 · ДО чл.69 ал.2",
                "Данъчна основа на доставки по чл.69, ал.2, вкл. дистанционни продажби с място на изпълнение "
                + "в друга държава членка."),

            Amt(24, "24 · ДО освободени",
                "Данъчна основа на освободените доставки и освободените ВОП.", startsGroup: true),
            Amt(25, "25 · ДО тристранни",
                "Данъчна основа на доставки като посредник в тристранна операция. Също влиза във VIES."),
        };
    }

    // One rendered ledger line. Columns 1..8а (already in output form) and the
    // amount bag come from DiaryRowIdentity; what is added here is the
    // Приложение № 10 subtotal controls, which have no counterpart in № 11.
    public class DiaryPreviewRow : DiaryRowIdentity
    {
        // ===== Приложение № 10 logical controls =====
        //   к.9  = к.11 + к.13 + к.14 + к.17 + к.19 + к.20 + к.21 + к.22 + к.23
        //          (к.24 освободени and к.25 тристранни are NOT part of it)
        //   к.10 = к.12 + к.15 + к.16 + к.18
        public static readonly int[] Col9Components = { 11, 13, 14, 17, 19, 20, 21, 22, 23 };
        public static readonly int[] Col10Components = { 12, 15, 16, 18 };

        public decimal Expected9 { get { return SumOf(Col9Components); } }
        public decimal Expected10 { get { return SumOf(Col10Components); } }

        // Compared on the ROUNDED output values, so this is an exact equality
        // test rather than a tolerance one: both sides came out of the same
        // formatter that wrote the file.
        public bool Control9Ok { get { return (Amount(9) ?? 0m) == Expected9; } }
        public bool Control10Ok { get { return (Amount(10) ?? 0m) == Expected10; } }
        public bool ControlsOk { get { return Control9Ok && Control10Ok; } }
    }

    public class DiaryPreview
    {
        // Шапка (идентификационен блок) — repeats for every row in the real file.
        public string VatNumber { get; set; }     // ИН по ЗДДС: BG + ЕИК
        public string CompanyName { get; set; }
        public string TaxPeriod { get; set; }     // ГГГГММ
        public bool NoDiaryMode { get; set; }

        public DiaryPreview()
        {
            VatNumber = ""; CompanyName = ""; TaxPeriod = "";
        }

        public List<DiaryPreviewRow> Rows { get; private set; } = new List<DiaryPreviewRow>();

        public int ControlFailures
        {
            get
            {
                int n = 0;
                foreach (var r in Rows) if (!r.ControlsOk) n++;
                return n;
            }
        }

        public decimal Total(int outputColumn)
        {
            decimal t = 0m;
            foreach (var r in Rows) t += r.Amount(outputColumn) ?? 0m;
            return t;
        }
    }

    public static class DiaryPreviewBuilder
    {
        public static DiaryPreview Build(SourceContainerCollection data, Client client, bool noDiary)
        {
            var preview = new DiaryPreview { NoDiaryMode = noDiary };

            if (client != null)
            {
                string digits = CoreParser.ExtractDigits(client.Bulstat);
                preview.VatNumber = string.IsNullOrEmpty(digits) ? "" : "BG" + digits;
                preview.CompanyName = client.Name ?? "";
            }
            if (data == null) return preview;

            bool allow8a = client != null && client.Preferences != null
                        && client.Preferences.Has8aTreatment;

            // Mirrors Generate exactly: undated rows are skipped BEFORE the
            // counter moves, so к.1 lines up with the numbers in the file.
            int seq = 0;
            DateTime? earliest = null;

            foreach (var row in data.Items)
            {
                if (!OutputGenerator.PreviewIsEmitted(row)) continue;
                seq++;

                if (row.DocDate != null && (earliest == null || row.DocDate < earliest))
                    earliest = row.DocDate;

                var slots = OutputGenerator.PreviewProdSlots(row, allow8a, noDiary);

                var pr = new DiaryPreviewRow
                {
                    Seq = seq,
                    DocTypeCode = OutputGenerator.PreviewDocTypeCode(row),
                    DocNumber = row.DocID ?? "",
                    DocDate = row.DocDate != null
                        ? row.DocDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                        : "",
                    CounterpartyId = row.CounterpartyVAT ?? "",
                    CounterpartyName = row.CounterpartyName ?? "",
                    GoodsKind = row.MainOperationName ?? "",
                    Marker8a = slots[8 - OutputGenerator.PreviewFirstProdColumn],
                };

                for (int col = 9; col <= OutputGenerator.PreviewLastProdColumn; col++)
                {
                    string slot = slots[col - OutputGenerator.PreviewFirstProdColumn];
                    pr.Amounts[col] = OutputGenerator.PreviewParseAmount(slot);
                }

                preview.Rows.Add(pr);
            }

            // Данъчен период (ГГГГММ) is not a field this app stores, but the
            // ledger header needs one — derive it from the EARLIEST document
            // date, which is the period the batch belongs to in a normal import.
            if (earliest != null)
                preview.TaxPeriod = earliest.Value.ToString("yyyyMM", CultureInfo.InvariantCulture);

            return preview;
        }
    }
}
