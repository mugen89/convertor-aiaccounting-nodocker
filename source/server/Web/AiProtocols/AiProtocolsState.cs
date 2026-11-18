using System;
using System.Collections.Generic;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    // ===== the launcher's settings as the browser holds them =====
    //
    // The desktop kept these in the launcher's controls and read them back with
    // ReadSettings() before every validation, preview and convert. The browser
    // is the form now: it sends the whole set with every request that needs
    // it, and the server converts it with the SAME trims ReadSettings applied.

    public sealed class AiProtocolRuleDto
    {
        public string PokCells { get; set; }
        public string ProdCells { get; set; }
        public string OperationCode { get; set; }
        public string NameSales { get; set; }
        public string NamePurchases { get; set; }
    }

    public sealed class AiProtocolSettingsDto
    {
        public string Bulstat { get; set; }
        public bool V3 { get; set; }
        public string DefaultDocCode { get; set; }
        public string TaxDebitAccount { get; set; }
        public string TaxCreditAccount { get; set; }
        public string NoCreditDebitAccount { get; set; }
        public List<AiProtocolRuleDto> OperationRules { get; set; }
        public string Folder { get; set; }
        public string CommentPrefix { get; set; }
        public bool CommentWithInvoiceDate { get; set; }
        public bool AccDateEqualsProtocolDate { get; set; }
        public string FixedAccDate { get; set; }          // yyyy-MM-dd
        public bool GrossUpNoCredit { get; set; }
        public bool SequentialNumbering { get; set; }
        public string LastProtocolNo { get; set; }
        public bool NumberByDate { get; set; }
    }

    public sealed class SettingsRequest { public AiProtocolSettingsDto Settings { get; set; } }

    // Everything the launcher window held besides its settings controls — the
    // web counterpart of AiProtocolHubForm's private fields. Lives in the
    // workspace bag: a reload keeps the batch (and every fix made in the
    // review), a new file resets it, exactly like Преглед… did.
    internal sealed class AiProtocolWork
    {
        public const string Key = "aiprot.work";

        public UploadedFile File;            // txtFile
        public AiProtocolBatch Batch;        // _batch
        public string ParsedToken;           // _parsedPath (the upload it was read from)
        public bool Tested;                  // _tested

        // ApplyClientFromFile — the ЕИК / name the export carries above its header.
        public bool ClientRead;              // a parse happened (the hint switches)
        public string FileEik;               // _fileEik
        public string FileClientName;        // _fileName

        public string Status = "Изберете файл и натиснете «Провери».";

        public static AiProtocolWork Of(Workspace ws) => ws.GetOrAdd(Key, () => new AiProtocolWork());
    }

    internal static class AiProtocolSettingsMap
    {
        // AiProtocolHubForm.ReadSettings — the same trims, the same padding.
        public static AiProtocolSettings Read(AiProtocolSettingsDto d)
        {
            if (d == null) throw new ApiException("Липсват настройките на изходния файл.");

            var rules = new List<AiProtocolOperationRule>();
            if (d.OperationRules != null)
                foreach (var r in d.OperationRules)
                {
                    if (r == null) continue;
                    rules.Add(new AiProtocolOperationRule
                    {
                        PokCells = r.PokCells ?? "",
                        ProdCells = r.ProdCells ?? "",
                        OperationCode = r.OperationCode ?? "",
                        NameSales = r.NameSales ?? "",
                        NamePurchases = r.NamePurchases ?? "",
                    });
                }

            var fixedDate = Formats.ParseIsoDate(d.FixedAccDate) ?? DateTime.Today;

            return new AiProtocolSettings
            {
                Bulstat = (d.Bulstat ?? "").Trim(),
                SequentialNumbering = d.SequentialNumbering,
                LastProtocolNo = PadLastNo(d.LastProtocolNo),
                NumberByDate = d.NumberByDate,
                V3 = d.V3,
                DefaultDocCode = (d.DefaultDocCode ?? "").Trim(),
                TaxDebitAccount = (d.TaxDebitAccount ?? "").Trim(),
                TaxCreditAccount = (d.TaxCreditAccount ?? "").Trim(),
                NoCreditDebitAccount = (d.NoCreditDebitAccount ?? "").Trim(),
                OperationRules = rules,
                Folder = (d.Folder ?? "").Trim(),
                CommentPrefix = d.CommentPrefix ?? "",
                CommentWithInvoiceDate = d.CommentWithInvoiceDate,
                GrossUpNoCredit = d.GrossUpNoCredit,
                AccDateEqualsProtocolDate = d.AccDateEqualsProtocolDate,
                FixedAccDate = fixedDate.Date,
            };
        }

        // AiProtocolHubForm.LoadSettings — what the controls showed after a
        // load: a blank папка becomes „0", the last № is shown padded.
        public static AiProtocolSettingsDto ToDto(AiProtocolSettings s)
        {
            var rules = new List<AiProtocolRuleDto>();
            foreach (var r in s.OperationRules ?? new List<AiProtocolOperationRule>())
            {
                if (r == null) continue;
                rules.Add(Rule(r));
            }

            return new AiProtocolSettingsDto
            {
                Bulstat = s.Bulstat ?? "",
                SequentialNumbering = s.SequentialNumbering,
                LastProtocolNo = PadLastNo(s.LastProtocolNo),
                NumberByDate = s.NumberByDate,
                V3 = s.V3,
                DefaultDocCode = s.DefaultDocCode ?? "",
                TaxDebitAccount = s.TaxDebitAccount ?? "",
                TaxCreditAccount = s.TaxCreditAccount ?? "",
                NoCreditDebitAccount = s.NoCreditDebitAccount ?? "",
                OperationRules = rules,
                Folder = string.IsNullOrWhiteSpace(s.Folder) ? DefaultFolder : s.Folder.Trim(),
                CommentPrefix = s.CommentPrefix ?? "",
                CommentWithInvoiceDate = s.CommentWithInvoiceDate,
                GrossUpNoCredit = s.GrossUpNoCredit,
                AccDateEqualsProtocolDate = s.AccDateEqualsProtocolDate,
                FixedAccDate = Formats.IsoDate(s.FixedAccDate),
            };
        }

        public static AiProtocolRuleDto Rule(AiProtocolOperationRule r)
        {
            return new AiProtocolRuleDto
            {
                PokCells = r.PokCells ?? "",
                ProdCells = r.ProdCells ?? "",
                OperationCode = r.OperationCode ?? "",
                NameSales = r.NameSales ?? "",
                NamePurchases = r.NamePurchases ?? "",
            };
        }

        public const string DefaultFolder = "0";

        // AiProtocolHubForm.PadLastNo — digits only, the last 10, zero-padded.
        public static string PadLastNo(string raw)
        {
            string d = CoreParser.ExtractDigits(raw ?? "");
            if (d.Length == 0) return "";
            if (d.Length > ProtocolDigits) d = d.Substring(d.Length - ProtocolDigits);
            return d.PadLeft(ProtocolDigits, '0');
        }

        public const int ProtocolDigits = SchetiSalesConvertor.Protocols.ProtocolClient.DocumentIdDigits;
    }
}
