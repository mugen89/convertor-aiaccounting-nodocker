using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.Foreign
{
    // ===== АРХИВ НА ГЕНЕРИРАНИЯТА =====
    //
    // Every Generate in this module writes one ForeignExportBatch and its two
    // child lists. Nothing else in the application persists imported rows — the
    // other three modules deliberately keep only client configuration — so this
    // is a new kind of table for this codebase and the reason is specific:
    //
    //   the PDF протоколи are built LATER, from data that no longer exists in
    //   the grid by then.
    //
    // ===== It is a SNAPSHOT, not a reference =====
    // Every field is copied as text/number at export time, including the
    // client's own name and ЕИК and the основание's label and legal citation.
    // Nothing here points at a live settings row. A протокол issued in March
    // must still print in November exactly as it was declared, even if the
    // client has since been renamed, its основания re-labelled or its rule-sets
    // re-pointed. A foreign key into the settings would silently rewrite
    // history; a snapshot cannot.
    //
    // ===== What is stored, and why both lists =====
    //   ForeignExportProtocol — one row per ISSUED протокол. This is the PDF
    //       source: everything the printed document needs, and nothing that
    //       needs a second lookup to render.
    //   ForeignExportDocument — one row per DOCUMENT in the batch, българските
    //       included. This is the audit trail: it answers „what exactly did we
    //       send to Счетоводство+ that month, and why did this document get no
    //       протокол", which the протокол list alone cannot.
    //
    // A протокол row is linked back to its document by ProtocolNo, not by a key
    // — the two lists are independently useful and neither owns the other.

    public class ForeignExportBatch
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        // Кой клиент. Both the id (for filtering) and the name (so a renamed or
        // deleted client still reads correctly in the archive).
        public long ClientId { get; set; }
        public string ClientName { get; set; } = "";
        public string ClientBulstat { get; set; } = "";
        public string ClientVat { get; set; } = "";

        // Кога. Stored as "yyyy-MM-dd HH:mm:ss" LOCAL time, which sorts
        // lexicographically in exactly chronological order — so the archive can
        // group by date and sort by time straight out of SQL, with no parsing.
        // The DateTime property is the one the UI binds to.
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        // Периодът на документите в пакета (min / max дата на документ). Null on
        // an empty batch. This is what the user actually recognises a batch by —
        // „септември" — far more than the export timestamp.
        public DateTime? PeriodFrom { get; set; }
        public DateTime? PeriodTo { get; set; }

        // Къде бяха записани файловете. The paths may well be stale by the time
        // anyone looks; that is why the CONTENT is stored too and the archive
        // can write them out again anywhere.
        public string PurchaseFileName { get; set; } = "";
        public string PurchaseFilePath { get; set; } = "";
        public string ProtocolFileName { get; set; } = "";
        public string ProtocolFilePath { get; set; } = "";

        // The generated files themselves, verbatim (before the CP1251 encode —
        // the DB holds Unicode text, the .txt on disk is ANSI Windows-1251).
        // Kept so „Запиши файловете отново" can reproduce a byte-identical
        // export without re-running the conversion against settings that may
        // have moved since.
        public string PurchaseContent { get; set; } = "";
        public string ProtocolContent { get; set; } = "";

        // Броячи — denormalised so the archive list renders without loading the
        // child rows.
        public int DocumentCount { get; set; }
        public int ProtocolCount { get; set; }
        public int BulgarianCount { get; set; }

        // Сборове по протоколите — данъчна основа и начислен ДДС.
        public decimal TotalBase { get; set; }
        public decimal TotalTax { get; set; }

        // Свободна бележка на потребителя, editable in the archive form.
        public string Note { get; set; } = "";

        // Loaded on demand by the archive form, not by the list query.
        public List<ForeignExportProtocol> Protocols { get; set; } = new List<ForeignExportProtocol>();
        public List<ForeignExportDocument> Documents { get; set; } = new List<ForeignExportDocument>();

        // Как се чете периодът в списъка.
        public string PeriodDisplay
        {
            get
            {
                if (PeriodFrom == null && PeriodTo == null) return "—";
                if (PeriodFrom == null) return "… – " + PeriodTo.Value.ToString("dd.MM.yyyy");
                if (PeriodTo == null) return PeriodFrom.Value.ToString("dd.MM.yyyy") + " – …";
                if (PeriodFrom.Value.Date == PeriodTo.Value.Date)
                    return PeriodFrom.Value.ToString("dd.MM.yyyy");
                return PeriodFrom.Value.ToString("dd.MM.yyyy") + " – " + PeriodTo.Value.ToString("dd.MM.yyyy");
            }
        }

        public string DateDisplay { get { return CreatedAt.ToString("dd.MM.yyyy"); } }
        public string TimeDisplay { get { return CreatedAt.ToString("HH:mm:ss"); } }
    }

    // Един ИЗДАДЕН протокол. The PDF source — every field the printed document
    // needs, snapshot at export time.
    public class ForeignExportProtocol
    {
        public long Id { get; set; }
        public long BatchId { get; set; }

        // Поредността във файла, 1-based — the same seq the emitter wrote, so a
        // row here can be found in the .txt by eye.
        public int Seq { get; set; }

        // ===== протоколът =====
        public string ProtocolNo { get; set; } = "";
        public DateTime? ProtocolDate { get; set; }
        public DateTime? AccountingDate { get; set; }
        public decimal FolderId { get; set; }

        // ===== доставчикът (контрагентът по протокола) =====
        public string SupplierName { get; set; } = "";
        public string SupplierVat { get; set; } = "";
        public string SupplierEik { get; set; } = "";

        // ===== документът, който протоколът самоначислява =====
        public string DocumentNo { get; set; } = "";
        public DateTime? DocumentDate { get; set; }
        public string DocumentTypeName { get; set; } = "";

        // Сумите КАКТО ФАЙЛЪТ ГИ Е ДАЛ — what the supplier's invoice says. A
        // printed протокол normally shows these beside its own figures, and they
        // cannot be re-derived from the base/tax below once the ставка is
        // applied.
        public decimal? SourceNet { get; set; }
        public decimal? SourceTax { get; set; }
        public decimal? SourceTotal { get; set; }

        // ===== начисляването =====
        public decimal VatRate { get; set; }
        public decimal AmountBase { get; set; }   // данъчна основа = сумата по документа
        public decimal AmountTax { get; set; }    // начислен ДДС = основа × ставка

        // ===== класификацията =====
        public string Marker { get; set; } = "";
        public string GroundLabel { get; set; } = "";
        public string GroundBasis { get; set; } = "";   // правното основание, verbatim
        public string ProdColumns { get; set; } = "";   // „к.14 / к.15"
        public string CreditRight { get; set; } = "";   // the caption, not the enum

        // ===== операция / текстове =====
        public string OperationCode { get; set; } = "";
        public string OperationNameSales { get; set; } = "";
        public string OperationNamePurchases { get; set; } = "";
        public string Comment { get; set; } = "";

        public string RateDisplay
        {
            get { return VatRate.ToString("0.##") + "%"; }
        }
    }

    // Един ДОКУМЕНТ от пакета — including a български one, which produced a
    // покупка and no протокол. The audit trail.
    public class ForeignExportDocument
    {
        public long Id { get; set; }
        public long BatchId { get; set; }
        public int Seq { get; set; }

        public string DocTypeStr { get; set; } = "";
        public string DocumentTypeName { get; set; } = "";
        public int DocumentTypeCode { get; set; }
        public string DocID { get; set; } = "";
        public DateTime? DocDate { get; set; }
        public DateTime? AccountingDate { get; set; }
        public string TaxPeriod { get; set; } = "";

        public string SupplierName { get; set; } = "";
        public string SupplierEik { get; set; } = "";
        public string SupplierVat { get; set; } = "";

        // Ключовият признак: това е причината за (или липсата на) протокол.
        public bool IsBulgarian { get; set; }
        public string ProtocolNo { get; set; } = "";   // "" when no протокол was issued

        public decimal? AmountNet { get; set; }
        public decimal? AmountTax { get; set; }
        public decimal? AmountTotal { get; set; }
        public decimal? Quantity { get; set; }

        public string TreatmentLabel { get; set; } = "";

        public string ExpenseAccount { get; set; } = "";
        public string ExpenseSubAccount { get; set; } = "";
        public string PayableAccount { get; set; } = "";
        public string PayableSubAccount { get; set; } = "";
        public string CashAccount { get; set; } = "";
        public string CashSubAccount { get; set; } = "";
        public bool HasSecondStatement { get; set; }

        public string MainOperationCode { get; set; } = "";
        public string MainOperationName { get; set; } = "";
        public string CashOperationCode { get; set; } = "";
        public string CashOperationName { get; set; } = "";

        public decimal FolderId { get; set; }
        public string Comment { get; set; } = "";

        public string OriginDisplay { get { return IsBulgarian ? "Български" : "Чужд"; } }
    }
}
