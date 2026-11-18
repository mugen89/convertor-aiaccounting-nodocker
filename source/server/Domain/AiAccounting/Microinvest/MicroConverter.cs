using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    public sealed class ConversionResult
    {
        public string SheetName { get; set; }
        public IList<AiAccountingRow> ParsedRows { get; set; }
        public IList<SkippedRow> SkippedRows { get; set; }
        public IList<MicroinvestInvoice> AllInvoices { get; set; }
        public IList<MicroinvestInvoice> ValidInvoices { get; set; }
        public IList<MicroinvestInvoice> InvalidInvoices { get; set; }

        public bool HasExportableInvoices { get { return ValidInvoices.Count > 0; } }

        /// <summary>Total sheet rows the export will occupy.</summary>
        public int OutputRowCount { get { return ValidInvoices.Sum(i => i.InfoRows); } }

        // Port of `ListErrorLog` — the message shown for rejected documents.
        public string BuildErrorLog()
        {
            if (InvalidInvoices.Count == 0) return string.Empty;

            var lines = InvalidInvoices.Select(x =>
                x.DocId + ":" + Environment.NewLine + "   -" + x.ErrorLog);

            return "Проблемни документи:" + Environment.NewLine +
                   string.Join(Environment.NewLine, lines);
        }
    }

    // Port of the VBA `testState` pipeline.
    public static class Converter
    {
        public static ConversionResult Convert(string sourcePath, int sheetIndex = 0)
        {
            SourceReadResult read = SourceWorkbookReader.Read(sourcePath, sheetIndex);
            List<MicroinvestInvoice> invoices = GroupRowsIntoInvoices(read.Rows);

            foreach (var invoice in invoices)
                invoice.Build();

            return new ConversionResult
            {
                SheetName = read.SheetName,
                ParsedRows = read.Rows,
                SkippedRows = read.Skipped,
                AllInvoices = invoices,
                ValidInvoices = invoices.Where(i => !i.ExistError).ToList(),
                InvalidInvoices = invoices.Where(i => i.ExistError).ToList(),
            };
        }

        // Consecutive rows carrying the same source document id („№") form one
        // invoice. The original compared the source id against the generated
        // running counter, which only lined up while the ids happened to be a
        // gapless 1..N sequence; the previous row's own id is what actually
        // decides the break.
        private static List<MicroinvestInvoice> GroupRowsIntoInvoices(IList<AiAccountingRow> sourceRows)
        {
            var invoices = new List<MicroinvestInvoice>();
            long currentId = 0;

            foreach (var source in sourceRows)
            {
                MicroinvestRow row = MicroinvestRow.FromSource(source);
                MicroinvestInvoice current = invoices.Count > 0 ? invoices[invoices.Count - 1] : null;

                if (current == null || row.InvoiceLink != current.SourceId)
                {
                    currentId++;
                    current = new MicroinvestInvoice
                    {
                        LinkId = currentId,
                        SourceId = row.InvoiceLink,
                    };
                    invoices.Add(current);
                }

                current.InvoiceRows.Add(row);
            }

            return invoices;
        }
    }
}
