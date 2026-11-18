using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor
{
    // „Номенклатура документи" (2026-11-17): which Счетоводство Плюс document
    // code a row of the Excel / TXT converters gets from the text of its
    // „Тип документ" column — Row 1's code, к.3 of the diary previews, and the
    // sign of a credit note's amounts.
    //
    // ONE list per account (the web counterpart of one desktop install), shared
    // by the four converters — sales, purchases, protocols and „Чуждестранни
    // Документи". Edited in the top bar or from a converter's settings
    // (client/src/components/DocTypesDialog.tsx); stored by DB/DocTypeStore.cs;
    // an account that never saved one uses Defaults. The Счетоводство Плюс
    // (AI Accounting) pages do not read it: their file carries the code itself
    // in col C.
    //
    // ===== How a text is resolved =====
    //   1. the „е точно" checks — the WHOLE text, ignoring case, spaces and
    //      punctuation („К.И." = „КИ");
    //   2. the text IS a code of the list („3", „03") or IS the name of a type
    //      („Кредитно известие – касова отчетност"), same loose comparison —
    //      two switches, MatchCodes / MatchNames, both on by default;
    //   3. the „съдържа" checks, top to bottom — the first one found in the
    //      text wins, so the order matters („Кредитно известие към фактура"
    //      carries both „кредит" and „фактура" and must stay a credit note).
    // Nothing matched → no type: Row 1 gets an empty code and „Тип док. OK"
    // stays unticked, exactly as an unknown text did before the list existed.
    //
    // ===== The defaults keep the old behaviour =====
    // Before the list the converters knew three types, fixed in code
    // (DocumentTypeDefinitions — „кредит"/„cred" → 3, „дебит"/„debit" → 2,
    // „фактура"/„inv"/„aggr" → 1, matched in that order) plus the purchases
    // translator's whole-value abbreviations КИ / ДИ / Ф / ФК / ФА. Those are
    // the default checks, in the same order, so every text that resolved before
    // resolves to the same code now. What changes: a text that resolved to
    // nothing may now resolve (a bare code, the exact name of one of the added
    // types, the abbreviations on the sales converter too), and a text that is
    // exactly the name of a more precise type gets that type — „Фактура -
    // касова отчетност" is 11, no longer 1.
    //
    // ===== „Отрицателни суми" =====
    // Replaces the old `code == 3` tests: the sales file and the protocols
    // converter write a credit note's amounts with a minus. 3, 13 and 23 are
    // credit notes by default; 1, 2 and 3 cannot be deleted or change sign.
    public sealed class DocTypeNomenclature
    {
        public IReadOnlyList<DocumentTypeDefinition> Types { get; }
        public IReadOnlyList<DocTypeCheck> Checks { get; }

        // Rule 2, as two switches (both on by default). Off, a text that is only
        // a number or only a type's name falls through to the „съдържа" checks,
        // as before the list. The byte-identity gates (tools/compare-*.mjs)
        // switch both off to compare with the desktop engine like for like: the
        // OCR purchases samples carry the export's column-number row, whose
        // „Тип документ" cell is the bare „2".
        public bool MatchCodes { get; }
        public bool MatchNames { get; }

        private readonly Dictionary<int, DocumentTypeDefinition> _byCode = new Dictionary<int, DocumentTypeDefinition>();
        private readonly Dictionary<string, DocumentTypeDefinition> _byName = new Dictionary<string, DocumentTypeDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, DocTypeCheck> _exact = new Dictionary<string, DocTypeCheck>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, DocTypeCheck>> _contains = new List<KeyValuePair<string, DocTypeCheck>>();

        // The three types the converters were built on: never deleted, never
        // re-signed (the forced sales import writes „Фактура" / „Кредитно
        // известие", and every lane's sign rule starts from them).
        public static readonly int[] CoreCodes = { 1, 2, 3 };
        public static bool IsCore(int code) => code >= 1 && code <= 3;
        public static bool CoreNegative(int code) => code == 3;

        public const int MaxCode = 9999;
        public const int MaxTypes = 300;
        public const int MaxChecks = 300;
        public const int MaxNameLength = 120;
        public const int MaxCheckLength = 80;

        private DocTypeNomenclature(List<DocumentTypeDefinition> types, List<DocTypeCheck> checks, bool matchCodes, bool matchNames)
        {
            Types = types;
            Checks = checks;
            MatchCodes = matchCodes;
            MatchNames = matchNames;
            foreach (var t in types)
            {
                _byCode[t.SchetiCode] = t;
                string key = Loose(t.Name);
                if (key.Length > 0 && !_byName.ContainsKey(key)) _byName[key] = t;
            }
            foreach (var c in checks)
            {
                if (c.Exact)
                {
                    string key = Loose(c.Text);
                    if (key.Length > 0 && !_exact.ContainsKey(key)) _exact[key] = c;
                }
                else
                {
                    string key = Norm(c.Text);
                    if (key.Length > 0) _contains.Add(new KeyValuePair<string, DocTypeCheck>(key, c));
                }
            }
        }

        public DocumentTypeDefinition ByCode(int code)
        {
            DocumentTypeDefinition t;
            return _byCode.TryGetValue(code, out t) ? t : null;
        }

        // „03" → the type with code 3, if any; for the diary previews, whose
        // к.3 is the zero-padded code.
        public bool IsNegativeCode(string code)
        {
            int c;
            if (string.IsNullOrWhiteSpace(code) || !int.TryParse(code.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out c)) return false;
            var t = ByCode(c);
            return t != null && t.Negative;
        }

        public DocumentTypeDefinition Translate(string raw)
        {
            return Resolve(raw)?.Type;
        }

        // The type AND which rule found it — for the dialog's „Проба".
        public DocTypeMatch Resolve(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            string loose = Loose(raw);
            if (loose.Length > 0)
            {
                DocTypeCheck check;
                if (_exact.TryGetValue(loose, out check))
                {
                    var t = ByCode(check.Code);
                    if (t != null) return new DocTypeMatch(t, "е точно „" + check.Text + "“");
                }

                int code;
                if (MatchCodes && TryCode(raw, out code))
                {
                    var t = ByCode(code);
                    if (t != null) return new DocTypeMatch(t, "кодът от номенклатурата");
                }

                DocumentTypeDefinition named;
                if (MatchNames && _byName.TryGetValue(loose, out named)) return new DocTypeMatch(named, "наименованието от номенклатурата");
            }

            string norm = Norm(raw);
            foreach (var kv in _contains)
            {
                if (norm.IndexOf(kv.Key, StringComparison.Ordinal) >= 0)
                {
                    var t = ByCode(kv.Value.Code);
                    if (t != null) return new DocTypeMatch(t, "съдържа „" + kv.Value.Text + "“");
                }
            }
            return null;
        }

        // ===== comparisons =====

        // Whole-value comparison: letters and digits only, lower case — „К.И.",
        // „ки" and „КИ" are one value; so are „чл.126б,ал.1" and „чл. 126б, ал. 1".
        public static string Loose(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }

        // „Съдържа" comparison: lower case, one kind of dash, single spaces. For
        // a keyword without spaces or dashes (every default one) this finds
        // exactly what the old case-insensitive IndexOf found.
        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char raw in s)
            {
                char ch = raw;
                if (char.IsWhiteSpace(ch))
                {
                    space = sb.Length > 0;
                    continue;
                }
                if (ch == '‐' || ch == '‑' || ch == '‒' || ch == '–' || ch == '—' || ch == '―' || ch == '−')
                    ch = '-';
                if (space)
                {
                    sb.Append(' ');
                    space = false;
                }
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        // „3", „03", „3.0" (a number cell) — a code; „3а" or „1/2" is not.
        private static readonly Regex CodeText = new Regex(@"^\s*0*(\d{1,4})(?:[.,]0+)?\s*$", RegexOptions.CultureInvariant);

        public static bool TryCode(string raw, out int code)
        {
            code = 0;
            if (raw == null) return false;
            var m = CodeText.Match(raw);
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out code) && code > 0;
        }

        // ===== the defaults =====

        // „Номенклатури. Вид документ" of Счетоводство Плюс as the owner sent it
        // (2026-11-17, a screenshot that ends at 260). Two typos of the
        // original are corrected: „прожажби" → „продажби" (81, 82).
        private static readonly (int Code, string Name, bool Negative)[] DefaultTypes =
        {
            (1, "Фактура", false),
            (2, "Дебитно известие", false),
            (3, "Кредитно известие", true),
            (4, "Регистър на стоки, изпратени от територията на страната", false),
            (5, "Регистър на стоки, получени на територията на страната", false),
            (7, "Митнически документ", false),
            (9, "Протокол или друг документ за ДДС разчет", false),
            (11, "Фактура - касова отчетност", false),
            (12, "Дебитно известие – касова отчетност", false),
            (13, "Кредитно известие – касова отчетност", true),
            (23, "Кредитно известие по чл. 126б, ал. 1 от ЗДДС", true),
            (29, "Протокол по чл. 126б, ал. 2 и 7 от ЗДДС", false),
            (50, "Доставките на гориво, с предоставени компенсации", false),
            (81, "Отчет за извършените продажби", false),
            (82, "Отчет за продажбите при спец. ред на облагане", false),
            (83, "Отчет продажби компенсации за горива", false),
            (84, "Отчет за извършените продажби на хляб", false),
            (85, "Отчет за извършените продажби на брашно", false),
            (90, "Протокол без ДДС", false),
            (91, "Протокол за изискуемия данък по чл. 151в, ал.3", false),
            (92, "Протокол за Д.К. по чл. 151г, ал.8 ЗДДС/отчет чл. 104ж, ал. 14", false),
            (93, "Протокол за изискуемия данък чл. 151в, ал.7 от лице без С.Р.", false),
            (94, "Протокол за изискуемия данък чл. 151в, ал.7 от лице със С.Р.", false),
            (95, "Протокол за безвъзмездно предоставяне на хранителни стоки", false),
            (200, "Банково извлечение в лева", false),
            (210, "Банково извлечение във валута", false),
            (220, "Приходен касов ордер в лева", false),
            (230, "Приходен касов ордер във валута", false),
            (240, "Разходен касов ордер в лева", false),
            (250, "Разходен касов ордер във валута", false),
            (260, "Авансов отчет в лева", false),
        };

        // The checks the converters had before the list, in their order.
        private static readonly (bool Exact, string Text, int Code)[] DefaultChecks =
        {
            // purchases translator, pass 1 — whole value (Mod_Enums of the VBA)
            (true, "КИ", 3),
            (true, "ДИ", 2),
            (true, "Ф", 1),
            (true, "ФК", 1),
            (true, "ФА", 1),
            // DocumentTypeDefinitions — contains, известия before Фактура
            (false, "кредит", 3),
            (false, "cred", 3),
            (false, "дебит", 2),
            (false, "debit", 2),
            (false, "фактура", 1),
            (false, "inv", 1),
            // „Aggregated …" — aggregated sales documents are plain invoices
            (false, "aggr", 1),
        };

        public static DocTypeNomenclature Defaults { get; } = Build(new DocTypesDto
        {
            Types = DefaultTypes.Select(t => new DocTypeDto { Code = t.Code, Name = t.Name, Negative = t.Negative }).ToList(),
            Checks = DefaultChecks.Select(c => new DocTypeCheckDto { Exact = c.Exact, Text = c.Text, Code = c.Code }).ToList(),
            MatchCodes = true,
            MatchNames = true,
        }, out _);

        // ===== building, validating, storing =====

        // A list from what the dialog sent (or the store held). Null and a
        // message when it cannot be used; codes are sorted, text trimmed, and the
        // core types keep their sign whatever was sent. A missing switch is on.
        public static DocTypeNomenclature Build(DocTypesDto dto, out string problem)
        {
            problem = null;
            var types = dto?.Types ?? new List<DocTypeDto>();
            var checks = dto?.Checks ?? new List<DocTypeCheckDto>();
            bool matchCodes = dto?.MatchCodes ?? true;
            bool matchNames = dto?.MatchNames ?? true;

            if (types.Count > MaxTypes) { problem = "Списъкът може да има най-много " + MaxTypes + " вида документи."; return null; }
            if (checks.Count > MaxChecks) { problem = "Проверките могат да бъдат най-много " + MaxChecks + "."; return null; }

            var defs = new List<DocumentTypeDefinition>();
            var codes = new HashSet<int>();
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in types)
            {
                if (t == null) continue;
                int code = t.Code;
                string name = (t.Name ?? "").Trim();
                if (code < 1 || code > MaxCode) { problem = "Кодът трябва да е цяло число от 1 до " + MaxCode + " (въведено: " + code.ToString(CultureInfo.InvariantCulture) + ")."; return null; }
                if (!codes.Add(code)) { problem = "Код " + code.ToString(CultureInfo.InvariantCulture) + " е въведен два пъти."; return null; }
                if (name.Length == 0) { problem = "Въведете наименование на код " + code.ToString(CultureInfo.InvariantCulture) + "."; return null; }
                if (name.Length > MaxNameLength) { problem = "Наименованието на код " + code.ToString(CultureInfo.InvariantCulture) + " е по-дълго от " + MaxNameLength + " знака."; return null; }
                string key = Loose(name);
                if (key.Length == 0) { problem = "Наименованието на код " + code.ToString(CultureInfo.InvariantCulture) + " трябва да съдържа букви или цифри."; return null; }
                int other;
                if (names.TryGetValue(key, out other))
                {
                    problem = "Кодове " + other.ToString(CultureInfo.InvariantCulture) + " и " + code.ToString(CultureInfo.InvariantCulture)
                            + " имат едно и също наименование „" + name + "“ — текстът не може да сочи и двата.";
                    return null;
                }
                names[key] = code;
                bool negative = IsCore(code) ? CoreNegative(code) : t.Negative;
                defs.Add(new DocumentTypeDefinition(name, new List<string>()) { DocCode = code, SchetiCode = code, Negative = negative });
            }
            foreach (int core in CoreCodes)
                if (!codes.Contains(core))
                {
                    problem = "Видове 1, 2 и 3 (Фактура, Дебитно и Кредитно известие) не могат да се изтриват.";
                    return null;
                }
            defs.Sort((a, b) => a.SchetiCode.CompareTo(b.SchetiCode));

            var list = new List<DocTypeCheck>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in checks)
            {
                if (c == null) continue;
                string text = (c.Text ?? "").Trim();
                string kind = c.Exact ? "„е точно“" : "„съдържа“";
                if (text.Length == 0) { problem = "Има проверка " + kind + " без текст — попълнете я или я изтрийте."; return null; }
                if (text.Length > MaxCheckLength) { problem = "Проверката „" + text + "“ е по-дълга от " + MaxCheckLength + " знака."; return null; }
                if (!codes.Contains(c.Code))
                {
                    problem = "Проверката „" + text + "“ сочи код " + c.Code.ToString(CultureInfo.InvariantCulture) + ", който го няма в списъка.";
                    return null;
                }
                string key = c.Exact ? Loose(text) : Norm(text);
                if (c.Exact && key.Length == 0) { problem = "Проверката „" + text + "“ трябва да съдържа букви или цифри."; return null; }
                if (!c.Exact && key.Length < 2) { problem = "Проверката „съдържа“ „" + text + "“ е твърде кратка — поне 2 знака."; return null; }
                if (!seen.Add((c.Exact ? "=" : "~") + key)) { problem = "Проверката " + kind + " „" + text + "“ е въведена два пъти."; return null; }
                list.Add(new DocTypeCheck(c.Exact, text, c.Code));
            }
            // exact checks first, as they are applied; the „съдържа" order is the user's
            var ordered = list.Where(c => c.Exact).Concat(list.Where(c => !c.Exact)).ToList();

            return new DocTypeNomenclature(defs, ordered, matchCodes, matchNames);
        }

        public DocTypesDto ToDto()
        {
            return new DocTypesDto
            {
                Types = Types.Select(t => new DocTypeDto { Code = t.SchetiCode, Name = t.Name, Negative = t.Negative }).ToList(),
                Checks = Checks.Select(c => new DocTypeCheckDto { Exact = c.Exact, Text = c.Text, Code = c.Code }).ToList(),
                MatchCodes = MatchCodes,
                MatchNames = MatchNames,
            };
        }

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public string ToJson()
        {
            return JsonSerializer.Serialize(ToDto(), Json);
        }

        // Null when the stored text is missing or unusable.
        public static DocTypeNomenclature FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var dto = JsonSerializer.Deserialize<DocTypesDto>(json, Json);
                if (dto == null) return null;
                string problem;
                return Build(dto, out problem);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public bool SameAs(DocTypeNomenclature other)
        {
            return other != null && string.Equals(ToJson(), other.ToJson(), StringComparison.Ordinal);
        }
    }

    public sealed class DocTypeCheck
    {
        public bool Exact { get; }
        public string Text { get; }
        public int Code { get; }

        public DocTypeCheck(bool exact, string text, int code)
        {
            Exact = exact;
            Text = text;
            Code = code;
        }
    }

    public sealed class DocTypeMatch
    {
        public DocumentTypeDefinition Type { get; }
        public string How { get; }

        public DocTypeMatch(DocumentTypeDefinition type, string how)
        {
            Type = type;
            How = how;
        }
    }

    public sealed class DocTypeDto
    {
        public int Code { get; set; }
        public string Name { get; set; }
        public bool Negative { get; set; }
    }

    public sealed class DocTypeCheckDto
    {
        public bool Exact { get; set; }
        public string Text { get; set; }
        public int Code { get; set; }
    }

    public sealed class DocTypesDto
    {
        public List<DocTypeDto> Types { get; set; }
        public List<DocTypeCheckDto> Checks { get; set; }
        // rule 2's switches; missing (a list stored before them) = on
        public bool? MatchCodes { get; set; }
        public bool? MatchNames { get; set; }
    }

    // The list of the current request's account (its own, or the defaults).
    public static class DocTypes
    {
        public static DocTypeNomenclature Current
        {
            get
            {
                var tenant = Tenants.CurrentOrNull;
                if (tenant == null) return DocTypeNomenclature.Defaults;
                var list = tenant.DocTypes;
                if (list != null) return list;
                lock (tenant.LoadLock)
                {
                    if (tenant.DocTypes == null)
                        tenant.DocTypes = DocTypeNomenclature.FromJson(DocTypeStore.Load()) ?? DocTypeNomenclature.Defaults;
                    return tenant.DocTypes;
                }
            }
        }

        // Saved from the dialog: the account's rows re-resolve on their next
        // read (the memo below compares the list by reference).
        public static void Replace(DocTypeNomenclature list)
        {
            if (list.SameAs(DocTypeNomenclature.Defaults))
            {
                DocTypeStore.Clear();
                Tenants.Current.DocTypes = DocTypeNomenclature.Defaults;
            }
            else
            {
                DocTypeStore.Save(list.ToJson());
                Tenants.Current.DocTypes = list;
            }
        }

        public static bool IsCustom => !ReferenceEquals(Current, DocTypeNomenclature.Defaults);
    }

    // A row's resolved type, kept until its raw text is reassigned or the
    // account's list is replaced. The grid reads the type for every visible
    // cell, so the translation is memoised as before — the list is now part
    // of the key.
    public struct DocTypeMemo
    {
        private string _raw;
        private DocTypeNomenclature _list;
        private DocumentTypeDefinition _value;

        public DocumentTypeDefinition Resolve(string raw)
        {
            var list = DocTypes.Current;
            if (!ReferenceEquals(_raw, raw) || !ReferenceEquals(_list, list))
            {
                _raw = raw;
                _list = list;
                _value = list.Translate(raw);
            }
            return _value;
        }
    }
}
