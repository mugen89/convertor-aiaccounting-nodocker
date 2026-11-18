using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Npgsql;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Account
{
    // „Импорт от desktop програмата": the user uploads the desktop build's
    // scheti.db (SQLite) and everything it holds — clients of every module,
    // payment and diary settings, ДДС № речници, import templates, column
    // layouts, протоколи основания, the „Чуждестранни Документи" archive, the
    // AI протоколи launcher settings — replaces the same tables of the user's
    // own data schema.
    //
    // The web repositories' tables are the desktop ones translated table by
    // table, column by column, so the copy is generic: every table that exists
    // on both sides is copied over the columns both sides have, values
    // converted to the PostgreSQL column type, ids kept (the tables reference
    // each other by them) and the identity counters moved past them. Tables
    // the web build does not have (the activation, SQLite internals) are
    // reported and skipped.
    public static class DesktopImport
    {
        public sealed class TableInfo
        {
            public string Name { get; set; }
            public long Rows { get; set; }
            public string Module { get; set; }
            public bool Imported { get; set; }
            public string Note { get; set; }
        }

        public static bool LooksLikeSqlite(string path)
        {
            var head = new byte[16];
            using (var fs = File.OpenRead(path))
            {
                if (fs.Read(head, 0, 16) < 16) return false;
            }
            return System.Text.Encoding.ASCII.GetString(head, 0, 15) == "SQLite format 3";
        }

        private static SqliteConnection OpenSqlite(string path)
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            var conn = new SqliteConnection(cs.ToString());
            conn.Open();
            return conn;
        }

        public static string ModuleOf(string table)
        {
            string t = table.ToLowerInvariant();
            if (t.StartsWith("purchase")) return "Разходи";
            if (t.StartsWith("protocol")) return "Протоколи";
            if (t.StartsWith("foreign")) return "Чуждестранни документи";
            if (t.StartsWith("aiprotocol")) return "AI Протоколи";
            if (t == "activation" || t.StartsWith("activation")) return "Лиценз";
            return "Приходи";
        }

        private static List<string> SqliteTables(SqliteConnection conn)
        {
            var list = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(r.GetString(0));
            }
            return list;
        }

        private static long Count(SqliteConnection conn, string table)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM \"" + table.Replace("\"", "\"\"") + "\";";
                return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }

        // Every module table, created in the user's schema (lazy elsewhere).
        private static void EnsureModuleTables()
        {
            ClientRepository.Initialize();
            PurchaseRepository.Initialize();
            ProtocolRepository.Initialize();
            ForeignRepository.Initialize();
            AiProtocolSettingsStore.Load();
        }

        private sealed class PgColumn
        {
            public string Name;
            public string Type;
            public bool Identity;
        }

        private static Dictionary<string, List<PgColumn>> PgTables(NpgsqlConnection conn)
        {
            var map = new Dictionary<string, List<PgColumn>>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT table_name, column_name, data_type, is_identity FROM information_schema.columns " +
                    "WHERE table_schema = current_schema() ORDER BY table_name, ordinal_position;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        List<PgColumn> cols;
                        if (!map.TryGetValue(r.GetString(0), out cols)) map[r.GetString(0)] = cols = new List<PgColumn>();
                        cols.Add(new PgColumn { Name = r.GetString(1), Type = r.GetString(2), Identity = r.GetString(3) == "YES" });
                    }
            }
            return map;
        }

        // child → parents, from the FOREIGN KEYs of the user's schema.
        private static Dictionary<string, HashSet<string>> Parents(NpgsqlConnection conn)
        {
            var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT c.conrelid::regclass::text, c.confrelid::regclass::text FROM pg_constraint c " +
                    "JOIN pg_namespace n ON n.oid = c.connamespace WHERE c.contype = 'f' AND n.nspname = current_schema();";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        string child = Bare(r.GetString(0)), parent = Bare(r.GetString(1));
                        HashSet<string> set;
                        if (!map.TryGetValue(child, out set)) map[child] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (!string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)) set.Add(parent);
                    }
            }
            return map;
        }

        private static string Bare(string regclass)
        {
            string s = regclass.Trim('"');
            int dot = s.LastIndexOf('.');
            return dot >= 0 ? s.Substring(dot + 1).Trim('"') : s;
        }

        public static List<TableInfo> Inspect(string path)
        {
            EnsureModuleTables();
            Dictionary<string, List<PgColumn>> pg;
            using (var pc = Db.Open()) pg = PgTables(pc);

            var list = new List<TableInfo>();
            using (var conn = OpenSqlite(path))
            {
                foreach (var t in SqliteTables(conn))
                {
                    bool known = pg.ContainsKey(t);
                    list.Add(new TableInfo
                    {
                        Name = t,
                        Rows = Count(conn, t),
                        Module = ModuleOf(t),
                        Imported = known,
                        Note = known ? "" : ModuleOf(t) == "Лиценз" ? "не се пренася (лиценз на desktop програмата)" : "не се пренася (няма я в уеб версията)",
                    });
                }
            }
            return list;
        }

        public sealed class Result
        {
            public List<TableInfo> Tables = new List<TableInfo>();
            public int Clients, PurchaseClients, ProtocolClients, ForeignClients;
            public long Rows;
            public List<string> Warnings = new List<string>();
        }

        public static Result Import(string path)
        {
            EnsureModuleTables();
            var result = new Result();

            using (var src = OpenSqlite(path))
            using (var pgc = Db.Open())
            {
                var pg = PgTables(pgc);
                var parents = Parents(pgc);
                var tables = SqliteTables(src).Where(t => pg.ContainsKey(t)).ToList();

                // parents before children
                var ordered = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Visit(string t, int depth)
                {
                    if (seen.Contains(t) || depth > 50) return;
                    HashSet<string> ps;
                    if (parents.TryGetValue(t, out ps))
                        foreach (var p in ps)
                            if (tables.Contains(p, StringComparer.OrdinalIgnoreCase)) Visit(tables.First(x => x.Equals(p, StringComparison.OrdinalIgnoreCase)), depth + 1);
                    if (seen.Add(t)) ordered.Add(t);
                }
                foreach (var t in tables) Visit(t, 0);

                using (var tx = pgc.BeginTransaction())
                {
                    if (ordered.Count > 0)
                        using (var cmd = pgc.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = "TRUNCATE " + string.Join(", ", ordered.Select(t => Q(PgName(pg, t)))) + " RESTART IDENTITY CASCADE;";
                            cmd.ExecuteNonQuery();
                        }

                    foreach (var t in ordered)
                    {
                        string pgTable = PgName(pg, t);
                        var pgCols = pg[t];
                        var srcCols = SqliteColumns(src, t);
                        var common = pgCols.Where(c => srcCols.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                        if (common.Count == 0) continue;

                        bool hasParents = parents.ContainsKey(t);
                        long copied = 0, skipped = 0;

                        using (var read = src.CreateCommand())
                        {
                            read.CommandText = "SELECT " + string.Join(", ", common.Select(c => "\"" + srcCols.First(s => s.Equals(c.Name, StringComparison.OrdinalIgnoreCase)) + "\""))
                                             + " FROM \"" + t.Replace("\"", "\"\"") + "\";";
                            using (var r = read.ExecuteReader())
                            using (var ins = pgc.CreateCommand())
                            {
                                ins.Transaction = tx;
                                ins.CommandText = "INSERT INTO " + Q(pgTable) + " (" + string.Join(", ", common.Select(c => Q(c.Name))) + ") " +
                                                  (common.Any(c => c.Identity) ? "OVERRIDING SYSTEM VALUE " : "") +
                                                  "VALUES (" + string.Join(", ", common.Select((c, i) => "@p" + i)) + ");";
                                var ps = common.Select((c, i) => ins.Parameters.Add(new NpgsqlParameter("@p" + i, DbTypeOf(c.Type)))).ToList();
                                ins.Prepare();

                                while (r.Read())
                                {
                                    for (int i = 0; i < common.Count; i++)
                                        ps[i].Value = Coerce(r.IsDBNull(i) ? null : r.GetValue(i), common[i].Type);

                                    if (!hasParents)
                                    {
                                        ins.ExecuteNonQuery();
                                        copied++;
                                        continue;
                                    }
                                    // A row whose parent is missing (an orphan the
                                    // desktop's SQLite tolerated) is skipped, not fatal.
                                    using (var sp = pgc.CreateCommand()) { sp.Transaction = tx; sp.CommandText = "SAVEPOINT r;"; sp.ExecuteNonQuery(); }
                                    try
                                    {
                                        ins.ExecuteNonQuery();
                                        copied++;
                                        using (var sp = pgc.CreateCommand()) { sp.Transaction = tx; sp.CommandText = "RELEASE SAVEPOINT r;"; sp.ExecuteNonQuery(); }
                                    }
                                    catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                                    {
                                        skipped++;
                                        using (var sp = pgc.CreateCommand()) { sp.Transaction = tx; sp.CommandText = "ROLLBACK TO SAVEPOINT r;"; sp.ExecuteNonQuery(); }
                                    }
                                }
                            }
                        }

                        // identity counters past the copied ids
                        foreach (var idc in pgCols.Where(c => c.Identity))
                            using (var cmd = pgc.CreateCommand())
                            {
                                cmd.Transaction = tx;
                                cmd.CommandText = "SELECT setval(pg_get_serial_sequence(@t, @c), COALESCE((SELECT MAX(" + Q(idc.Name) + ") FROM " + Q(pgTable) + "), 0) + 1, false);";
                                cmd.Parameters.AddWithValue("@t", Q(pgTable));
                                cmd.Parameters.AddWithValue("@c", idc.Name);
                                cmd.ExecuteNonQuery();
                            }

                        result.Rows += copied;
                        result.Tables.Add(new TableInfo { Name = t, Rows = copied, Module = ModuleOf(t), Imported = true,
                                                          Note = skipped > 0 ? skipped + " реда без съществуващ клиент — пропуснати" : "" });
                        if (skipped > 0) result.Warnings.Add(t + ": " + skipped + " реда без съществуващ клиент бяха пропуснати.");

                        string lower = t.ToLowerInvariant();
                        if (lower == "clients") result.Clients = (int)copied;
                        else if (lower == "purchaseclients") result.PurchaseClients = (int)copied;
                        else if (lower == "protocolclients") result.ProtocolClients = (int)copied;
                        else if (lower == "foreignclients") result.ForeignClients = (int)copied;
                    }

                    // AI протоколи settings are keyed by the desktop's Windows user;
                    // the web build reads the key "web".
                    if (ordered.Any(t => t.Equals("AiProtocolSettings", StringComparison.OrdinalIgnoreCase)))
                        using (var cmd = pgc.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText =
                                "UPDATE aiprotocolsettings SET username = 'web' WHERE username = (" +
                                "  SELECT username FROM aiprotocolsettings WHERE username <> 'web' GROUP BY username ORDER BY COUNT(*) DESC, username LIMIT 1) " +
                                "AND NOT EXISTS (SELECT 1 FROM aiprotocolsettings WHERE username = 'web');";
                            cmd.ExecuteNonQuery();
                        }

                    tx.Commit();
                }

                foreach (var t in SqliteTables(src).Where(t => !pg.ContainsKey(t)))
                    result.Tables.Add(new TableInfo { Name = t, Rows = Count(src, t), Module = ModuleOf(t), Imported = false,
                                                      Note = ModuleOf(t) == "Лиценз" ? "не се пренася (лиценз на desktop програмата)" : "не се пренася" });
            }

            // The user's open tabs and cached client lists reload from the new data.
            var tenant = Tenants.Current;
            lock (tenant.LoadLock)
            {
                tenant.SalesLoaded = tenant.PurchasesLoaded = tenant.ProtocolsLoaded = tenant.ForeignLoaded = false;
            }
            Workspaces.DropUser(tenant.UserId);
            return result;
        }

        private static List<string> SqliteColumns(SqliteConnection conn, string table)
        {
            var list = new List<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(\"" + table.Replace("\"", "\"\"") + "\");";
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(r.GetString(1));
            }
            return list;
        }

        private static string PgName(Dictionary<string, List<PgColumn>> pg, string t)
        {
            return pg.Keys.First(k => k.Equals(t, StringComparison.OrdinalIgnoreCase));
        }

        private static string Q(string ident) => "\"" + ident.Replace("\"", "\"\"") + "\"";

        private static NpgsqlTypes.NpgsqlDbType DbTypeOf(string pgType)
        {
            switch (pgType)
            {
                case "bigint": return NpgsqlTypes.NpgsqlDbType.Bigint;
                case "integer": return NpgsqlTypes.NpgsqlDbType.Integer;
                case "smallint": return NpgsqlTypes.NpgsqlDbType.Smallint;
                case "boolean": return NpgsqlTypes.NpgsqlDbType.Boolean;
                case "double precision": return NpgsqlTypes.NpgsqlDbType.Double;
                case "real": return NpgsqlTypes.NpgsqlDbType.Real;
                case "numeric": return NpgsqlTypes.NpgsqlDbType.Numeric;
                case "bytea": return NpgsqlTypes.NpgsqlDbType.Bytea;
                case "timestamp without time zone": return NpgsqlTypes.NpgsqlDbType.Timestamp;
                case "timestamp with time zone": return NpgsqlTypes.NpgsqlDbType.TimestampTz;
                case "date": return NpgsqlTypes.NpgsqlDbType.Date;
                default: return NpgsqlTypes.NpgsqlDbType.Text;
            }
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // SQLite is loosely typed: the desktop wrote 0/1 for flags, text for
        // dates, numbers sometimes as text. Each value is coerced to the
        // PostgreSQL column's type; what cannot be read becomes NULL.
        private static object Coerce(object v, string pgType)
        {
            if (v == null || v is DBNull) return DBNull.Value;
            try
            {
                switch (pgType)
                {
                    case "bigint": return v is string s1 ? (object)long.Parse(s1.Trim(), Inv) : System.Convert.ToInt64(v, Inv);
                    case "integer": return v is string s2 ? (object)int.Parse(s2.Trim(), Inv) : System.Convert.ToInt32(v, Inv);
                    case "smallint": return v is string s3 ? (object)short.Parse(s3.Trim(), Inv) : System.Convert.ToInt16(v, Inv);
                    case "boolean":
                        if (v is string sb) return sb.Trim() == "1" || sb.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                        return System.Convert.ToInt64(v, Inv) != 0;
                    case "double precision": return v is string s4 ? (object)double.Parse(s4.Trim(), NumberStyles.Float, Inv) : System.Convert.ToDouble(v, Inv);
                    case "real": return v is string s5 ? (object)float.Parse(s5.Trim(), NumberStyles.Float, Inv) : System.Convert.ToSingle(v, Inv);
                    case "numeric": return v is string s6 ? (object)decimal.Parse(s6.Trim(), NumberStyles.Float, Inv) : System.Convert.ToDecimal(v, Inv);
                    case "bytea": return v as byte[] ?? (object)System.Text.Encoding.UTF8.GetBytes(System.Convert.ToString(v, Inv));
                    case "timestamp without time zone":
                    case "timestamp with time zone":
                    case "date":
                    {
                        DateTime d;
                        if (v is DateTime dt) d = dt;
                        else if (v is string sd && DateTime.TryParse(sd, Inv, DateTimeStyles.AllowWhiteSpaces, out d)) { }
                        else if (v is double oa) d = DateTime.FromOADate(oa);
                        else return DBNull.Value;
                        if (pgType == "timestamp with time zone") return DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime();
                        return pgType == "date" ? d.Date : DateTime.SpecifyKind(d, DateTimeKind.Unspecified);
                    }
                    default:
                        if (v is byte[] bytes) return System.Text.Encoding.UTF8.GetString(bytes);
                        if (v is double dbl) return dbl.ToString("R", Inv);
                        return System.Convert.ToString(v, Inv);
                }
            }
            catch (FormatException) { return DBNull.Value; }
            catch (OverflowException) { return DBNull.Value; }
            catch (InvalidCastException) { return DBNull.Value; }
        }
    }
}
