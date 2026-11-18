using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // Entry point for the licensed purchases module's export: grid rows +
    // client → BMScety V3.0 text.
    //
    // Two steps, deliberately separated so each is testable on its own:
    //   1. FOLD  — group rows into documents (PurchaseDocumentBuilder).
    //   2. EMIT  — write the file (PurchaseFileEmitter, shared with the free
    //              OCR lane).
    //
    // The caller writes the returned string as ANSI Windows-1251 — the file is
    // NOT UTF-8, BMScety needs CP1251 for Cyrillic.
    public static class PurchaseOutputGenerator
    {
        public static string Generate(PurchaseRowCollection data, PurchaseClient client)
        {
            var prefs = (client != null && client.Preferences != null)
                ? client.Preferences
                : new PurchasePreferences();

            var options = new PurchaseEmitOptions
            {
                IncludeQuantities           = prefs.IncludeQuantities,
                AccountingDateEqualsDocDate = prefs.AccountingDateEqualsDocDate,
                EqualizeRow2                = prefs.EqualizeRow2,
                ForeignHeaderOnly           = prefs.ForeignHeaderOnly,
            };

            var documents = PurchaseDocumentBuilder.Build(data);

            return PurchaseFileEmitter.Generate(
                client == null ? null : client.Bulstat,
                ToEmit(documents),
                options);
        }

        // The emit options a Generate for this client would use. Exposed so the
        // ledger preview truncates exactly the documents the file truncates,
        // rather than restating the rule.
        public static PurchaseEmitOptions OptionsFor(PurchaseClient client)
        {
            var prefs = (client != null && client.Preferences != null)
                ? client.Preferences
                : new PurchasePreferences();

            return new PurchaseEmitOptions
            {
                IncludeQuantities           = prefs.IncludeQuantities,
                AccountingDateEqualsDocDate = prefs.AccountingDateEqualsDocDate,
                EqualizeRow2                = prefs.EqualizeRow2,
                ForeignHeaderOnly           = prefs.ForeignHeaderOnly,
            };
        }

        // Exposed so the form can show the document count / preview the fold
        // without generating the whole file.
        public static List<PurchaseDocument> BuildDocuments(PurchaseRowCollection data)
        {
            return PurchaseDocumentBuilder.Build(data);
        }

        private static IEnumerable<IPurchaseEmitDocument> ToEmit(List<PurchaseDocument> docs)
        {
            foreach (var d in docs) yield return d;
        }
    }

    // Folds grid rows into documents.
    //
    // Grouping key is (№ документ + ЕИК) — see PurchaseRow.DocumentKey. Rows are
    // kept in FIRST-SEEN order so the emitted sequence numbers follow the order
    // the user sees in the grid rather than a hash order; that matters because a
    // human cross-checks the export against the grid line by line.
    //
    // Rows without a parseable document date are dropped here rather than in the
    // emitter, so the document count the form reports matches what is actually
    // exported.
    public static class PurchaseDocumentBuilder
    {
        public static List<PurchaseDocument> Build(PurchaseRowCollection data)
        {
            var documents = new List<PurchaseDocument>();
            var byKey = new Dictionary<string, PurchaseDocument>();

            if (data == null) return documents;

            foreach (var row in data.Items)
            {
                if (row == null || row.DocDate == null) continue;

                string key = row.DocumentKey;

                PurchaseDocument doc;
                if (!byKey.TryGetValue(key, out doc))
                {
                    doc = new PurchaseDocument();
                    byKey[key] = doc;
                    documents.Add(doc);
                }

                doc.AddRow(row);
            }

            foreach (var d in documents)
                d.Resolve();

            return documents;
        }
    }
}
