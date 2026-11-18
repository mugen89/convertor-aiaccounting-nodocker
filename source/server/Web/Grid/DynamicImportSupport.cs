using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExcelDataReader;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Grid
{
    // Shared plumbing for the four "Динамичен импорт" dialogs (sales,
    // purchases, protocols, foreign). Each module keeps its own target-field
    // list, template store and importer; what they share is how the header row
    // is read and how a template crosses the wire.

    public sealed class TargetFieldDto
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }        // mandatory | setLater | fromSettings | optional
        public string Hint { get; set; }
    }

    public sealed class TemplateMappingDto
    {
        public string TargetField { get; set; }
        public string SourceHeader { get; set; }
        public int SourceColumnIndex { get; set; } = -1;
    }

    public sealed class TemplateDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public int TitleRowIndex { get; set; }
        public string DateOrder { get; set; } = "DMY";
        public List<TemplateMappingDto> Mappings { get; set; } = new List<TemplateMappingDto>();
    }

    public sealed class SourceColumnDto
    {
        public int Index { get; set; }
        public string Header { get; set; }
        public string Display { get; set; }
        public string Letter { get; set; }
    }

    public static class DynamicImportSupport
    {
        // DynamicImportForm.ReadHeaderRow — every cell of the 0-based title row,
        // trimmed, blank headers kept (they map by index).
        public static List<SourceColumnDto> ReadHeaderRow(string filePath, int titleRowIndex)
        {
            var columns = new List<SourceColumnDto>();
            using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var result = reader.AsDataSet();
                var table = result.Tables[0];
                if (titleRowIndex < 0 || titleRowIndex >= table.Rows.Count)
                    return columns;

                var row = table.Rows[titleRowIndex];
                for (int c = 0; c < row.ItemArray.Length; c++)
                {
                    var header = CellText.Of(row[c]);
                    var sc = new SourceColumn
                    {
                        ColumnIndex = c,
                        HeaderText = string.IsNullOrWhiteSpace(header) ? "" : header.Trim(),
                    };
                    columns.Add(new SourceColumnDto
                    {
                        Index = c,
                        Header = sc.HeaderText,
                        Display = sc.Display,
                        Letter = SourceColumn.ToExcelLetter(c),
                    });
                }
            }
            return columns;
        }

        public static object Inspect(UploadedFile up, int titleRowIndex)
        {
            List<SourceColumnDto> cols;
            try
            {
                cols = ReadHeaderRow(up.Path, titleRowIndex);
            }
            catch (IOException)
            {
                throw new ApiException("Файлът не може да бъде прочетен. Опитайте отново.", "Грешка при достъп до файла");
            }
            catch (Exception ex)
            {
                throw new ApiException("Неуспешно четене на файла: " + ex.Message, "Грешка");
            }
            return new { token = up.Token, fileName = up.FileName, columns = cols };
        }

        public static TemplateDto ToDto(ImportTemplate t)
        {
            return new TemplateDto
            {
                Id = t.Id,
                Name = t.Name,
                TitleRowIndex = t.TitleRowIndex,
                DateOrder = t.DateOrder ?? "DMY",
                Mappings = (t.Mappings ?? new List<ImportTemplateMapping>()).Select(m => new TemplateMappingDto
                {
                    TargetField = m.TargetField,
                    SourceHeader = m.SourceHeader,
                    SourceColumnIndex = m.SourceColumnIndex,
                }).ToList(),
            };
        }

        public static ImportTemplate FromDto(TemplateDto dto)
        {
            var t = new ImportTemplate
            {
                Id = dto?.Id ?? 0,
                Name = string.IsNullOrWhiteSpace(dto?.Name) ? "(ad-hoc)" : dto.Name.Trim(),
                TitleRowIndex = Math.Max(0, dto?.TitleRowIndex ?? 0),
                DateOrder = NormalizeDateOrder(dto?.DateOrder),
                Mappings = new List<ImportTemplateMapping>(),
            };
            if (dto?.Mappings != null)
                foreach (var m in dto.Mappings)
                {
                    if (m == null || string.IsNullOrWhiteSpace(m.TargetField)) continue;
                    t.Mappings.Add(new ImportTemplateMapping
                    {
                        TargetField = m.TargetField,
                        SourceHeader = m.SourceHeader ?? "",
                        SourceColumnIndex = m.SourceColumnIndex,
                    });
                }
            return t;
        }

        public static string NormalizeDateOrder(string code)
        {
            code = (code ?? "DMY").Trim().ToUpperInvariant();
            return code == "YMD" || code == "MDY" ? code : "DMY";
        }

        public static string KindOf(DynamicTargetKind kind)
        {
            switch (kind)
            {
                case DynamicTargetKind.Mandatory: return "mandatory";
                case DynamicTargetKind.OptionalSetLater: return "setLater";
                case DynamicTargetKind.OptionalFromSettings: return "fromSettings";
                default: return "optional";
            }
        }

        public static List<TargetFieldDto> Fields(IEnumerable<DynamicTargetField> fields)
        {
            return fields.Select(f => new TargetFieldDto
            {
                Key = f.Key,
                Name = f.DisplayName,
                Kind = KindOf(f.Kind),
            }).ToList();
        }
    }
}
