using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Foreign
{
    // The three previews of ForeignForm's „Изход" frame, as data for the shared
    // LedgerDialog. Each one is built by the builder that already owns that
    // ledger and is laid out the way its desktop window laid it out:
    //
    //   Дневник покупки           → PurchaseDiaryPreviewBuilder    (PurchaseDiaryPreviewForm)
    //   Протоколи · дн. продажби → ProtocolSalesDiaryPreviewBuilder (DiaryPreviewForm)
    //   Протоколи · дн. покупки  → ProtocolPurchaseDiaryPreviewBuilder (ProtocolPurchaseLedgerForm)
    //
    // No amount is computed here — every one comes from the emitter that
    // writes the file.
    public static class ForeignLedger
    {
        private static ForeignClient Client { get { return ForeignAppState.ActiveClient; } }
        private static ForeignRowCollection Data { get { return ForeignAppState.CurrentData; } }

        // ForeignForm.HasData
        private static void RequireData(string title)
        {
            if (Client != null && Data != null && Data.Count > 0) return;
            throw new ApiException("Няма заредени документи. Първо импортирайте файл.", title);
        }

        // Purchases-ledger captions carry the credit type („10 · ДО пълен ДК")
        // and truncate at the 96px default — both purchases-shaped windows widen
        // their amount columns to 128.
        private static List<LedgerColumn> PurchaseColumns()
        {
            var cols = Ledger.Columns(PurchaseDiaryColumns.All);
            foreach (var c in cols) if (c.IsAmount) c.Width = 128;
            return cols;
        }

        private static void PurchaseTotals(LedgerViewDto view, PurchaseDiaryPreview preview)
        {
            foreach (var spec in PurchaseDiaryColumns.All)
            {
                if (!spec.IsAmount)
                {
                    view.Totals[spec.Number] = spec.Number == "7" ? "ОБЩО:" : "";
                    continue;
                }
                decimal total = preview.Total(int.Parse(spec.Number, CultureInfo.InvariantCulture));
                view.Totals[spec.Number] = total == 0m ? "" : Ledger.Amount(total);
            }
        }

        private static LedgerRow PurchaseRow(PurchaseDiaryPreviewRow r)
        {
            var row = Ledger.Row(r, PurchaseDiaryColumns.All);
            // Out-of-diary documents are shown struck through, not hidden.
            row.Struck = !r.InDiary;
            if (r.InDiary && !r.ValueOk)
                row.Failed = PurchaseDiaryPreviewRow.ValueColumns
                    .Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList();
            return row;
        }

        private static decimal SumValueColumns(PurchaseDiaryPreview preview)
        {
            decimal t = 0m;
            foreach (var c in PurchaseDiaryPreviewRow.ValueColumns) t += preview.Total(c);
            return t;
        }

        private static LedgerControl ValueControl(PurchaseDiaryPreview preview)
        {
            int good = 0, total = 0;
            foreach (var r in preview.DiaryRows) { total++; if (r.ValueOk) good++; }
            return Ledger.Comparison("стойност", "к.9+10+11+12+13",
                preview.TotalGross, SumValueColumns(preview), good, total);
        }

        // ===== Дневник покупки (PurchaseDiaryPreviewForm) =====
        //
        // `asBulgarian` is the window's „Покажи чуждите контрагенти като
        // български (само преглед)" what-if: it rebuilds the PREVIEW only.
        public static LedgerViewDto Purchases(bool asBulgarian)
        {
            RequireData("Дневник покупки");

            var preview = PurchaseDiaryPreviewBuilder.Build(Data.PurchaseProjection, Client.Purchases, asBulgarian);
            bool hasForeign = asBulgarian
                || preview.ExcludedBy(PurchaseDiaryExclusion.Foreign) > 0;

            string line2 = "Документи: " + preview.Rows.Count;
            if (preview.SkippedDocuments > 0)
                line2 += "   (в дневника: " + preview.DiaryRowCount
                       + "   ·   зачертани, извън дневника: " + preview.SkippedDocuments + ")";
            if (preview.ForeignCheckBypassed)
                line2 += "        ⚠ ПРЕГЛЕД „като български“ — НЕ е това, което ще се запише";

            var view = new LedgerViewDto
            {
                Title = "Дневник покупки — преглед (Приложение № 11)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\n" + line2,
                Hint = "Зачертан ред = документът е изнесен, но НЕ влиза в дневника — показан е, "
                     + "за да съвпада броят редове с броя документи. Кликнете заглавие за сортиране; "
                     + "задръжте мишката върху заглавие за пълното описание по Приложение № 11.",
                Columns = PurchaseColumns(),
                Extra = new Dictionary<string, object>
                {
                    { "canBypassForeign", hasForeign },
                    { "foreignBypassed", preview.ForeignCheckBypassed },
                },
            };

            foreach (var r in preview.Rows) view.Rows.Add(PurchaseRow(r));
            PurchaseTotals(view, preview);

            view.Controls.Add(ValueControl(preview));
            view.Controls.Add(new LedgerControl
            {
                Ok = true,
                Text = "СД:  кл.30 " + Formats.Money(preview.Total(9))
                     + "  ·  кл.31 " + Formats.Money(preview.Total(10))
                     + "  ·  кл.41 " + Formats.Money(preview.Total(11))
                     + "  ·  кл.32 " + Formats.Money(preview.Total(12))
                     + "  ·  кл.42 " + Formats.Money(preview.Total(13))
                     + "  ·  кл.43 " + Formats.Money(preview.Total(14))
                     + "  ·  кл.33 " + Formats.Money(preview.Total(15)),
            });

            // PurchaseDiaryPreviewForm.StatusWarnings
            if (preview.ForeignCheckBypassed)
                view.Warnings.Add("⚠ РЕЖИМ „както ако бяха български“ — чуждите контрагенти са показани "
                                + "в дневника, за да се види къде БИХА попаднали. Това НЕ е съдържанието "
                                + "на файла: при експорт за тях излизат само статия 1 и 2. "
                                + "Нищо не е променено в данните.");
            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма документи за преглед.");

            int byTreatment = preview.ExcludedBy(PurchaseDiaryExclusion.Treatment);
            if (byTreatment > 0)
                view.Warnings.Add("⚠ " + byTreatment
                                + " зачертани реда: третиране „Не влиза в дневник покупки“ — "
                                + "записват се във файла (статия 1, 2 и STTV), но НЕ влизат в дневника "
                                + "и не участват в сумите.");

            int byForeign = preview.ExcludedBy(PurchaseDiaryExclusion.Foreign);
            if (byForeign > 0)
                view.Warnings.Add("⚠ " + byForeign
                                + " зачертани реда: ЧУЖД контрагент — във файла влизат само статия 1 и 2. "
                                + "ДДС-то се декларира с отделен „протокол за самоначисляване на ДДС“, "
                                + "затова тези документи не са в този дневник.");

            int failures = preview.ValueFailures;
            if (failures > 0)
                view.Warnings.Add("⚠ " + failures + " документа не разпределят цялата си стойност в к.9–13 "
                                + "(най-често обратно начисляване по чл.163а, което не пълни колона) — "
                                + "проверете ги преди да подадете дневника.");

            int credits = preview.Rows.Count(r => DocTypes.Current.IsNegativeCode(r.DocTypeCode));
            if (credits > 0)
                view.Warnings.Add("Кредитни известия: " + credits + " — отразени с отрицателен знак.");

            return view;
        }

        // ===== Протоколи · дн. продажби (ProtocolSalesLedgerWindow → DiaryPreviewForm) =====
        public static LedgerViewDto ProtocolSales()
        {
            RequireData("Дневник продажби");

            var preview = ProtocolSalesDiaryPreviewBuilder.Build(Data.ProtocolProjection, Client.Protocols);
            var specs = DiaryColumns.All;

            var view = new LedgerViewDto
            {
                Title = "Дневник продажби — преглед (Приложение № 10)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\nДокументи: " + preview.Rows.Count,
                Hint = "Кликнете заглавие за сортиране. Задръжте мишката върху заглавие "
                     + "за пълното описание по Приложение № 10.",
                Columns = Ledger.Columns(specs),
            };

            foreach (var r in preview.Rows)
            {
                var row = Ledger.Row(r, specs);
                var failed = new List<string>();
                if (!r.Control9Ok) failed.Add("9");
                if (!r.Control10Ok) failed.Add("10");
                if (failed.Count > 0) row.Failed = failed;
                view.Rows.Add(row);
            }

            foreach (var spec in specs)
            {
                if (!spec.IsAmount)
                {
                    view.Totals[spec.Number] = spec.Number == "7" ? "ОБЩО:" : "";
                    continue;
                }
                decimal total = preview.Total(int.Parse(spec.Number, CultureInfo.InvariantCulture));
                view.Totals[spec.Number] = total == 0m ? "" : Ledger.Amount(total);
            }

            view.Controls.Add(SalesControl(preview, "к.9 ", "к.11+13+14+17+19+20+21+22+23",
                                           9, DiaryPreviewRow.Col9Components, r => r.Control9Ok));
            view.Controls.Add(SalesControl(preview, "к.10", "к.12+15+16+18",
                                           10, DiaryPreviewRow.Col10Components, r => r.Control10Ok));

            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма редове за преглед.");
            int credits = preview.Rows.Count(r => DocTypes.Current.IsNegativeCode(r.DocTypeCode));
            if (credits > 0)
                view.Warnings.Add("Кредитни известия: " + credits + " — отразени с отрицателен знак.");

            return view;
        }

        private static LedgerControl SalesControl(DiaryPreview preview, string name, string formula,
                                                  int subtotalColumn, int[] components,
                                                  Func<DiaryPreviewRow, bool> rowOk)
        {
            decimal expected = 0m;
            foreach (var c in components) expected += preview.Total(c);
            int good = preview.Rows.Count(rowOk);
            return Ledger.Comparison(name, formula, expected, preview.Total(subtotalColumn), good, preview.Rows.Count);
        }

        // ===== Протоколи · дн. покупки (ProtocolPurchaseLedgerForm) =====
        public static LedgerViewDto ProtocolPurchases()
        {
            RequireData("Дневник покупки (протоколи)");

            var preview = ProtocolPurchaseDiaryPreviewBuilder.Build(Data.ProtocolProjection, Client.Protocols);

            string line2 = "Протоколи: " + preview.Rows.Count;
            if (preview.SkippedDocuments > 0)
                line2 += "   (в дневника: " + preview.DiaryRowCount
                       + "   ·   зачертани, извън дневника: " + preview.SkippedDocuments + ")";

            var view = new LedgerViewDto
            {
                Title = "Протоколи · дневник покупки — преглед (Приложение № 11)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\n" + line2,
                Hint = "Приспаднатият данък по протоколите. При пълен данъчен кредит този дневник "
                     + "огледално компенсира начисленото в дневник продажби и ефектът в СД е нулев. "
                     + "Зачертан ред = протоколът не влиза в дневник покупки (напр. лични нужди).",
                Columns = PurchaseColumns(),
            };

            foreach (var r in preview.Rows) view.Rows.Add(PurchaseRow(r));
            PurchaseTotals(view, preview);

            view.Controls.Add(ValueControl(preview));
            view.Controls.Add(new LedgerControl
            {
                Ok = true,
                Text = "СД:  кл.30 " + Formats.Money(preview.Total(9))
                     + "  ·  кл.31 " + Formats.Money(preview.Total(10))
                     + "  ·  кл.41 " + Formats.Money(preview.Total(11))
                     + "  ·  кл.32 " + Formats.Money(preview.Total(12))
                     + "  ·  кл.42 " + Formats.Money(preview.Total(13)),
            });

            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма протоколи за преглед.");

            int excluded = preview.ExcludedBy(PurchaseDiaryExclusion.Treatment);
            if (excluded > 0)
                view.Warnings.Add("⚠ " + excluded + " зачертани реда: основанието не влиза в дневник "
                                + "покупки (напр. „лични нужди“) — за тях се начислява данък, но не се "
                                + "приспада. Проверете дали това е желаното третиране.");

            int failures = preview.ValueFailures;
            if (failures > 0)
                view.Warnings.Add("⚠ " + failures + " протокола не разпределят цялата си стойност "
                                + "в к.9–13 — проверете ги преди да подадете дневника.");

            return view;
        }
    }
}
