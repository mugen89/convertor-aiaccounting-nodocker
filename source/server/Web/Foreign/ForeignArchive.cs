using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Foreign
{
    public sealed class ForeignNoteRequest { public string Note { get; set; } }
    public sealed class ForeignArchiveClearRequest { public long ClientId { get; set; } }

    // „Предишни генерирания" — ForeignArchiveForm. The only persisted imported
    // data in the application: every Generate's header, both file contents and
    // the snapshot rows the PDF протоколи will be printed from.
    //
    // The grouping / sorting of the desktop tree runs in the browser over the
    // header list (an archive is hundreds of rows at most); the children and
    // the stored file contents are loaded on demand, as the desktop did.
    public static class ForeignArchive
    {
        private static string D(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";
        }

        private static string Money(decimal? v)
        {
            return v.HasValue ? v.Value.ToString("0.00", Formats.BG) : "";
        }

        private static object Header(ForeignExportBatch b)
        {
            return new
            {
                id = b.Id,
                clientId = b.ClientId,
                clientName = string.IsNullOrWhiteSpace(b.ClientName) ? "(без име)" : b.ClientName,
                clientBulstat = b.ClientBulstat,
                createdAt = b.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                date = b.DateDisplay,
                time = b.TimeDisplay,
                period = b.PeriodDisplay,
                periodTo = b.PeriodTo.HasValue ? b.PeriodTo.Value.ToString("MM.yyyy", CultureInfo.InvariantCulture) : null,
                documentCount = b.DocumentCount,
                protocolCount = b.ProtocolCount,
                bulgarianCount = b.BulgarianCount,
                totalBase = b.TotalBase.ToString("0.00", Formats.BG),
                totalTax = b.TotalTax.ToString("0.00", Formats.BG),
                note = b.Note ?? "",
            };
        }

        // ForeignArchiveForm.BuildFilters + Reload. `clientId` 0 = every client.
        public static object List(long clientId)
        {
            List<ForeignExportBatch> batches;
            try { batches = ForeignRepository.LoadBatches(clientId); }
            catch (Exception ex)
            {
                RequestNotices.Error("Архив", "Грешка при четене на архива: " + ex.Message);
                batches = new List<ForeignExportBatch>();
            }

            return new
            {
                clients = ForeignAppState.Clients.Select(c => new { id = c.Id, name = c.Name }).ToList(),
                batches = batches.Select(Header).ToList(),
            };
        }

        private static ForeignExportBatch Load(long id)
        {
            var batch = ForeignRepository.LoadBatches(0).FirstOrDefault(b => b.Id == id);
            if (batch == null) throw new ApiException("Записът не е намерен в архива.", "Архив");
            return batch;
        }

        // ForeignArchiveForm.ShowDetails — header text plus the two read-only
        // lists, children loaded on demand.
        public static object Details(long id)
        {
            var batch = Load(id);
            try { ForeignRepository.LoadBatchDetails(batch); }
            catch (Exception ex)
            {
                RequestNotices.Error("Архив", "Грешка при четене: " + ex.Message);
            }

            var sb = new StringBuilder();
            sb.Append(string.IsNullOrWhiteSpace(batch.ClientName) ? "(без име)" : batch.ClientName);
            if (!string.IsNullOrWhiteSpace(batch.ClientBulstat))
                sb.Append("  (").Append(batch.ClientBulstat).Append(")");
            sb.Append("   —   ").Append(batch.DateDisplay).Append(" ").Append(batch.TimeDisplay);
            sb.Append('\n');
            sb.Append("Период на документите: ").Append(batch.PeriodDisplay);
            sb.Append("      Протоколи: ").Append(batch.ProtocolCount);
            sb.Append("      Документи: ").Append(batch.DocumentCount);
            sb.Append("      Български: ").Append(batch.BulgarianCount);
            sb.Append('\n');
            sb.Append("Данъчна основа: ").Append(batch.TotalBase.ToString("0.00", Formats.BG));
            sb.Append("      Начислен ДДС: ").Append(batch.TotalTax.ToString("0.00", Formats.BG));

            return new
            {
                batch = Header(batch),
                header = sb.ToString(),
                hasFiles = !string.IsNullOrEmpty(batch.PurchaseContent) || !string.IsNullOrEmpty(batch.ProtocolContent),
                // BindProtocols — the PDF source.
                protocols = batch.Protocols.Select(p => new
                {
                    seq = p.Seq,
                    protocolNo = p.ProtocolNo,
                    protocolDate = D(p.ProtocolDate),
                    supplierName = p.SupplierName,
                    supplierVat = p.SupplierVat,
                    documentNo = p.DocumentNo,
                    documentDate = D(p.DocumentDate),
                    marker = p.Marker,
                    groundLabel = p.GroundLabel,
                    rate = p.RateDisplay,
                    amountBase = Money(p.AmountBase),
                    amountTax = Money(p.AmountTax),
                    creditRight = p.CreditRight,
                    comment = p.Comment,
                }).ToList(),
                // BindDocuments — the audit trail.
                documents = batch.Documents.Select(d => new
                {
                    seq = d.Seq,
                    docId = d.DocID,
                    docDate = D(d.DocDate),
                    supplierName = d.SupplierName,
                    supplierVat = d.SupplierVat,
                    origin = d.OriginDisplay,
                    protocolNo = d.ProtocolNo,
                    amountNet = Money(d.AmountNet),
                    amountTax = Money(d.AmountTax),
                    amountTotal = Money(d.AmountTotal),
                    treatment = d.TreatmentLabel,
                    expenseAccount = d.ExpenseAccount,
                    payableAccount = d.PayableAccount,
                    comment = d.Comment,
                }).ToList(),
            };
        }

        // btnSaveNote_Click
        public static object SaveNote(long id, string note)
        {
            note = (note ?? "").Trim();
            try { ForeignRepository.UpdateBatchNote(id, note); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Архив"); }
            return new { ok = true, note };
        }

        // btnRewrite_Click — the stored contents, byte for byte, under the stored
        // names. Never re-runs the conversion against settings that may have
        // moved since.
        public static object Files(long id)
        {
            var batch = Load(id);
            try { ForeignRepository.LoadBatchDetails(batch); }
            catch { /* the content check below reports it */ }

            bool hasPurchase = !string.IsNullOrEmpty(batch.PurchaseContent);
            bool hasProtocol = !string.IsNullOrEmpty(batch.ProtocolContent);

            if (!hasPurchase && !hasProtocol)
            {
                RequestNotices.Info("Запиши файловете",
                    "Това генериране е записано без съдържание на файловете и не може да бъде възстановено.");
                return new { files = new List<object>() };
            }

            var files = new List<object>();
            if (hasPurchase)
                files.Add(ForeignEdit.FilePayload(
                    string.IsNullOrWhiteSpace(batch.PurchaseFileName) ? "Разходи.txt" : batch.PurchaseFileName,
                    batch.PurchaseContent, "purchases"));
            if (hasProtocol)
                files.Add(ForeignEdit.FilePayload(
                    string.IsNullOrWhiteSpace(batch.ProtocolFileName) ? "Протоколи.txt" : batch.ProtocolFileName,
                    batch.ProtocolContent, "protocols"));

            return new { files };
        }

        // btnDelete_Click — the browser confirms (default No) first.
        public static object Delete(long id)
        {
            try { ForeignRepository.DeleteBatch(id); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { ok = true };
        }

        // btnDeleteAll_Click — everything the current filter shows; behind the
        // lock toggle and two confirmations in the browser.
        public static object DeleteAll(long clientId)
        {
            int removed;
            try { removed = ForeignRepository.DeleteAllBatches(clientId); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { removed };
        }
    }
}
