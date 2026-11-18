using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Npgsql;
using SchetiSalesConvertor.AiAccounting.Protocols;

namespace SchetiSalesConvertor.DB
{
    // Per-user settings of the free AI Accounting ПРОТОКОЛИ lane (БУЛСТАТ,
    // accounts, operation, folder, comment, version …), in scheti.db.
    //
    // ===== PRODUCTION-SAFETY CONTRACT =====
    // Same contract as the module repositories (ProtocolRepository et al.):
    //
    //   1. ONE table, `AiProtocolSettings`, created with CREATE TABLE IF NOT
    //      EXISTS. No ALTER, DROP or UPDATE against any pre-existing object;
    //      no other table is read or written.
    //   2. KEY / VALUE rows, so a future setting is a new KEY, never a new
    //      column — this table should never need an ALTER either.
    //   3. LAZY — created the first time the AI протоколи launcher opens, never
    //      from Program.Main. A user who never opens it keeps the same tables.
    //   4. Rows are keyed by the Windows user name: the DB sits next to the
    //      .exe and may be shared by everyone who logs on to the machine.
    //   5. FAIL-SOFT. A locked, read-only or damaged DB yields the defaults on
    //      load and silently skips the save. Settings are a convenience; they
    //      must never stop the lane from converting.
    //
    // The schema change is covered by DbBackup.SchemaVersion 2: every existing
    // DB takes a pinned pre-migration backup on its first launch of this build.
    internal static class AiProtocolSettingsStore
    {
        private const string DbFolderName = "DB";
        private const string DbFileName = "scheti.db";

        private const string Ddl = @"
            CREATE TABLE IF NOT EXISTS AiProtocolSettings (
                UserName   TEXT NOT NULL,
                SettingKey TEXT NOT NULL,
                Value      TEXT NOT NULL DEFAULT '',
                PRIMARY KEY (UserName, SettingKey)
            );";

        // ===== keys — never rename one: a stored row resolves only through it =====
        private const string KBulstat = "Bulstat";
        private const string KV3 = "V3";
        private const string KDocCode = "DefaultDocCode";
        private const string KTaxDebit = "TaxDebitAccount";
        private const string KTaxCredit = "TaxCreditAccount";
        private const string KNoCreditDebit = "NoCreditDebitAccount";
        // Before „Операции по дневници" the lane had ONE code and ONE name.
        // No longer written; read only to seed the rule table of a user who
        // had saved them, so their values carry over.
        private const string KOpCode = "OperationCode";
        private const string KOpName = "OperationName";
        // The rule table, one rule per line:
        //   {L cells} TAB {S cells} TAB {code} TAB {name продажби} TAB {name покупки}
        // A missing key seeds the defaults; a PRESENT but empty value is a user
        // who deleted every rule, and stays empty.
        private const string KRules = "OperationRules";
        private const string KFolder = "Folder";
        private const string KCommentPrefix = "CommentPrefix";
        private const string KCommentDate = "CommentWithInvoiceDate";
        private const string KAccEqProtocol = "AccDateEqualsProtocolDate";
        private const string KGrossUp = "GrossUpNoCredit";
        private const string KSequential = "SequentialNumbering";
        private const string KLastNo = "LastProtocolNo";
        private const string KNumberByDate = "NumberByDate";
        // FixedAccDate is deliberately NOT stored: last month's date is the
        // wrong default for this month's batch.

        // Web port: there are no user accounts yet, so every browser shares one
        // settings row set under a fixed key. When users arrive this becomes the
        // signed-in user id — the table is already keyed for it.
        private static string UserKey => "web";

        private static bool EnsureTable()
        {
            try
            {
                using (var conn = Db.Open())
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = Ddl;
                        cmd.ExecuteNonQuery();
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        // The user's saved settings over the defaults. Unknown or unparseable
        // values keep the default for that one field.
        public static AiProtocolSettings Load()
        {
            var s = new AiProtocolSettings();
            if (!EnsureTable()) return s;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var conn = Db.Open())
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT SettingKey, Value FROM AiProtocolSettings WHERE UserName = @u;";
                        cmd.Parameters.AddWithValue("@u", UserKey);
                        using (var r = cmd.ExecuteReader())
                            while (r.Read())
                                map[r.GetString(0)] = r.IsDBNull(1) ? "" : r.GetString(1);
                    }
                }
            }
            catch
            {
                return s;
            }

            Str(map, KBulstat, ref s.Bulstat);
            Bool(map, KV3, ref s.V3);
            Str(map, KDocCode, ref s.DefaultDocCode);
            Str(map, KTaxDebit, ref s.TaxDebitAccount);
            Str(map, KTaxCredit, ref s.TaxCreditAccount);
            Str(map, KNoCreditDebit, ref s.NoCreditDebitAccount);
            string rules;
            if (map.TryGetValue(KRules, out rules))
                s.OperationRules = ParseRules(rules);
            else
            {
                string code = AiProtocolOperationRule.DefaultCode, name = AiProtocolOperationRule.DefaultName;
                Str(map, KOpCode, ref code);
                Str(map, KOpName, ref name);
                s.OperationRules = AiProtocolOperationRule.Seed(code, name);
            }
            Str(map, KFolder, ref s.Folder);
            Str(map, KCommentPrefix, ref s.CommentPrefix);
            Bool(map, KCommentDate, ref s.CommentWithInvoiceDate);
            Bool(map, KAccEqProtocol, ref s.AccDateEqualsProtocolDate);
            Bool(map, KGrossUp, ref s.GrossUpNoCredit);
            Bool(map, KSequential, ref s.SequentialNumbering);
            Str(map, KLastNo, ref s.LastProtocolNo);
            Bool(map, KNumberByDate, ref s.NumberByDate);
            return s;
        }

        // Upserts every key for this user in one transaction. Only this user's
        // rows of this one table are written.
        public static void Save(AiProtocolSettings s)
        {
            if (s == null || !EnsureTable()) return;

            var values = new Dictionary<string, string>
            {
                { KBulstat, s.Bulstat ?? "" },
                { KV3, B(s.V3) },
                { KDocCode, s.DefaultDocCode ?? "" },
                { KTaxDebit, s.TaxDebitAccount ?? "" },
                { KTaxCredit, s.TaxCreditAccount ?? "" },
                { KNoCreditDebit, s.NoCreditDebitAccount ?? "" },
                { KRules, FormatRules(s.OperationRules) },
                { KFolder, s.Folder ?? "" },
                { KCommentPrefix, s.CommentPrefix ?? "" },
                { KCommentDate, B(s.CommentWithInvoiceDate) },
                { KAccEqProtocol, B(s.AccDateEqualsProtocolDate) },
                { KGrossUp, B(s.GrossUpNoCredit) },
                { KSequential, B(s.SequentialNumbering) },
                { KLastNo, s.LastProtocolNo ?? "" },
                { KNumberByDate, B(s.NumberByDate) },
            };

            try
            {
                using (var conn = Db.Open())
                {
                    using (var tx = conn.BeginTransaction())
                    {
                        foreach (var kv in values)
                        {
                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.Transaction = tx;
                                cmd.CommandText = @"
                                    INSERT INTO AiProtocolSettings (UserName, SettingKey, Value)
                                    VALUES (@u, @k, @v)
                                    ON CONFLICT (UserName, SettingKey) DO UPDATE SET Value = excluded.Value;";
                                cmd.Parameters.AddWithValue("@u", UserKey);
                                cmd.Parameters.AddWithValue("@k", kv.Key);
                                cmd.Parameters.AddWithValue("@v", kv.Value);
                                cmd.ExecuteNonQuery();
                            }
                        }
                        tx.Commit();
                    }
                }
            }
            catch
            {
                // Read-only install / locked DB: the settings just do not persist.
            }
        }

        private static string B(bool v) => v ? "1" : "0";

        private const char FieldSep = '\t';
        private const char LineSep = '\n';

        private static string FormatRules(List<AiProtocolOperationRule> rules)
        {
            var lines = new List<string>();
            if (rules != null)
                foreach (var r in rules)
                    if (r != null)
                        lines.Add(string.Join(FieldSep.ToString(), Clean(r.PokCells), Clean(r.ProdCells),
                            Clean(r.OperationCode), Clean(r.NameSales), Clean(r.NamePurchases)));
            return string.Join(LineSep.ToString(), lines);
        }

        private static List<AiProtocolOperationRule> ParseRules(string raw)
        {
            var list = new List<AiProtocolOperationRule>();
            if (string.IsNullOrEmpty(raw)) return list;
            foreach (var line in raw.Replace("\r", "").Split(LineSep))
            {
                if (line.Length == 0) continue;
                var f = line.Split(FieldSep);
                if (f.Length < 5) continue;   // a damaged line is dropped, not guessed
                list.Add(new AiProtocolOperationRule
                {
                    PokCells = f[0], ProdCells = f[1], OperationCode = f[2],
                    NameSales = f[3], NamePurchases = f[4],
                });
            }
            return list;
        }

        // The separators of the stored form cannot appear inside a field.
        private static string Clean(string v)
            => (v ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        private static void Str(Dictionary<string, string> map, string key, ref string field)
        {
            string v;
            if (map.TryGetValue(key, out v) && v != null) field = v;
        }

        private static void Bool(Dictionary<string, string> map, string key, ref bool field)
        {
            string v;
            if (!map.TryGetValue(key, out v)) return;
            if (v == "1") field = true;
            else if (v == "0") field = false;
        }
    }
}
