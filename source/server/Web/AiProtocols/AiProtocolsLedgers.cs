using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    // „Дневник продажби" / „Дневник покупки" on the launcher. The desktop opened
    // the licensed module's own windows — DiaryPreviewForm (Приложение № 10)
    // and ProtocolPurchaseLedgerForm (Приложение № 11) — over the models
    // AiProtocolDiaryPreview builds. These are those two windows as
    // LedgerViewDto: the same titles, header strips, controls and warnings.
    // No amount is computed here: every cell comes from the preview model,
    // whose cells are AiProtocolOutput's own Prod slots and POK row.
    internal static class AiProtocolsLedgers
    {
        // ===== Приложение № 10 — DiaryPreviewForm over AiProtocolDiaryPreview.BuildSales =====

        public static LedgerViewDto Sales(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var preview = AiProtocolDiaryPreview.BuildSales(batch, s);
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

            Totals(view, specs, preview.Total);

            view.Controls.Add(SalesControl(preview, "к.9 ", "к.11+13+14+17+19+20+21+22+23",
                                           9, DiaryPreviewRow.Col9Components, r => r.Control9Ok));
            view.Controls.Add(SalesControl(preview, "к.10", "к.12+15+16+18",
                                           10, DiaryPreviewRow.Col10Components, r => r.Control10Ok));

            // DiaryPreviewForm.StatusWarnings
            if (preview.NoDiaryMode)
                view.Warnings.Add("⚠ Режим „Без Дневник\" е включен — дневникът НЯМА да бъде записан "
                                + "във файла (колони 9–25 остават празни).");
            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма редове за преглед.");
            int credits = preview.Rows.Count(r => r.DocTypeCode == "03");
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

        // ===== Приложение № 11 — ProtocolPurchaseLedgerForm over AiProtocolDiaryPreview.BuildPurchases =====

        public static LedgerViewDto Purchases(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var preview = AiProtocolDiaryPreview.BuildPurchases(batch, s);
            var specs = PurchaseDiaryColumns.All;

            string line2 = "Протоколи: " + preview.Rows.Count;
            if (preview.SkippedDocuments > 0)
                line2 += "   (в дневника: " + preview.DiaryRowCount
                       + "   ·   зачертани, извън дневника: "
                       + preview.SkippedDocuments + ")";

            // RenderDeclarationMap — on the desktop the second line of the
            // control band, in a neutral colour. The web control band paints
            // every line as pass / fail, so the map rides in the header strip.
            string declarationMap =
                "СД:  кл.30 " + Formats.Money(preview.Total(9))
                + "  ·  кл.31 " + Formats.Money(preview.Total(10))
                + "  ·  кл.41 " + Formats.Money(preview.Total(11))
                + "  ·  кл.32 " + Formats.Money(preview.Total(12))
                + "  ·  кл.42 " + Formats.Money(preview.Total(13));

            var view = new LedgerViewDto
            {
                Title = "Протоколи · дневник покупки — преглед (Приложение № 11)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\n" + line2
                            + "\n" + declarationMap,
                Hint = "Приспаднатият данък по протоколите. При пълен данъчен кредит този дневник "
                     + "огледално компенсира начисленото в дневник продажби и ефектът в СД е нулев.\n"
                     + "Зачертан ред = протоколът не влиза в дневник покупки (напр. лични нужди). "
                     + "Кликнете заглавие за сортиране.",
                Columns = Ledger.Columns(specs),
            };

            // ProtocolPurchaseLedgerForm.WidthFor — the captions carry the
            // credit type („10 · ДО пълен ДК") and truncate at the default.
            foreach (var c in view.Columns)
                if (c.IsAmount) c.Width = 128;

            foreach (var r in preview.Rows)
            {
                var row = Ledger.Row(r, specs);
                if (!r.InDiary) row.Struck = true;
                else if (!r.ValueOk)
                    row.Failed = PurchaseDiaryPreviewRow.ValueColumns
                        .Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList();
                view.Rows.Add(row);
            }

            Totals(view, specs, preview.Total);

            // RenderValueControl
            int good = 0, total = 0;
            foreach (var r in preview.DiaryRows) { total++; if (r.ValueOk) good++; }
            decimal declared = 0m;
            foreach (var c in PurchaseDiaryPreviewRow.ValueColumns) declared += preview.Total(c);
            view.Controls.Add(Ledger.Comparison("стойност", "к.9+10+11+12+13",
                                                preview.TotalGross, declared, good, total));

            // ProtocolPurchaseLedgerForm.StatusWarnings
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

        // DiaryLedgerFormBase's pinned totals row: „ОБЩО:" under к.7, blank for
        // a zero total.
        private static void Totals(LedgerViewDto view, List<DiaryColumnSpec> specs, Func<int, decimal> total)
        {
            foreach (var spec in specs)
            {
                if (!spec.IsAmount)
                {
                    view.Totals[spec.Number] = spec.Number == "7" ? "ОБЩО:" : "";
                    continue;
                }
                decimal t = total(int.Parse(spec.Number, CultureInfo.InvariantCulture));
                view.Totals[spec.Number] = t == 0m ? "" : Ledger.Amount(t);
            }
        }
    }
}
