using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Npgsql;

namespace SchetiSalesConvertor.DB
{
    // PostgreSQL plumbing shared by the four repositories and the AI протоколи
    // settings store.
    //
    // The desktop build kept one SQLite file beside the .exe; every repository
    // opened it itself. Here they all open the same PostgreSQL database
    // (scheti_sales_convertor_web by default — see Web/Program.cs for where the
    // connection string comes from). The schema each repository owns is still
    // created lazily, CREATE ... IF NOT EXISTS, the first time its module is
    // opened, so the "a module nobody opened leaves no tables behind" contract
    // of the desktop build holds here too.
    //
    // Per-user data: every signed-in user has an own PostgreSQL schema — the
    // web counterpart of one desktop installation's database file. Open() sets
    // the connection's search_path to the schema of the current request's user
    // (SchemaProvider, wired by the web layer), so the repositories' unqualified
    // table names resolve to that user's tables and nobody else's.
    public static class Db
    {
        public static string ConnectionString { get; set; }

        // The current request's data schema; null when nobody is signed in.
        public static Func<string> SchemaProvider { get; set; }

        private static readonly Regex SafeSchema = new Regex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant);
        private static readonly ConcurrentDictionary<string, bool> Created = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

        public static NpgsqlConnection Open()
        {
            string schema = SchemaProvider?.Invoke();
            if (string.IsNullOrEmpty(schema))
                throw new InvalidOperationException("Няма влязъл потребител — данните не могат да бъдат отворени.");
            return OpenIn(schema);
        }

        // A connection whose unqualified names resolve in `schema` (created on
        // first use). Also used by the account tables, which live in "core".
        public static NpgsqlConnection OpenIn(string schema)
        {
            if (string.IsNullOrWhiteSpace(ConnectionString))
                throw new InvalidOperationException("Database connection string is not configured.");
            if (schema == null || !SafeSchema.IsMatch(schema))
                throw new ArgumentException("Invalid schema name.", nameof(schema));

            var conn = new NpgsqlConnection(ConnectionString);
            conn.Open();
            try
            {
                using (var cmd = conn.CreateCommand())
                {
                    // Set on EVERY open: a pooled connection may come back with
                    // another user's search_path.
                    cmd.CommandText = (Created.ContainsKey(schema) ? "" : "CREATE SCHEMA IF NOT EXISTS " + schema + "; ")
                                    + "SET search_path TO " + schema + ";";
                    cmd.ExecuteNonQuery();
                }
                Created[schema] = true;
            }
            catch
            {
                conn.Dispose();
                throw;
            }
            return conn;
        }

        // After DROP SCHEMA: the next open must create it again.
        public static void ForgetSchema(string schema)
        {
            bool removed;
            Created.TryRemove(schema, out removed);
            foreach (var key in Ready.Keys)
                if (key.StartsWith(schema + "|", StringComparison.Ordinal))
                    Ready.TryRemove(key, out removed);
        }

        // "This repository's tables exist" — remembered per data schema, since
        // every user has their own (the desktop's process-wide flag would let
        // the first user's initialisation stand in for everyone else's).
        private static readonly ConcurrentDictionary<string, bool> Ready = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

        public static bool IsReady(string what)
        {
            return Ready.ContainsKey((SchemaProvider?.Invoke() ?? "") + "|" + what);
        }

        public static void MarkReady(string what)
        {
            Ready[(SchemaProvider?.Invoke() ?? "") + "|" + what] = true;
        }

        // Idempotent "ALTER TABLE ... ADD COLUMN". PostgreSQL has the IF NOT
        // EXISTS form SQLite lacked, so no catalog probe is needed. definition
        // must carry a DEFAULT for a NOT NULL column on a populated table.
        public static void EnsureColumn(NpgsqlConnection conn, NpgsqlTransaction tx,
                                        string table, string column, string definition)
        {
            using (var cmd = conn.CreateCommand())
            {
                if (tx != null) cmd.Transaction = tx;
                cmd.CommandText = "ALTER TABLE " + table + " ADD COLUMN IF NOT EXISTS " + column + " " + definition + ";";
                cmd.ExecuteNonQuery();
            }
        }

        // Does a table exist in the current schema? Replaces the desktop's
        // sqlite_master probe. Unquoted identifiers fold to lower case in
        // PostgreSQL, which is how every table here is created.
        public static bool TableExists(NpgsqlConnection conn, NpgsqlTransaction tx, string name)
        {
            using (var cmd = conn.CreateCommand())
            {
                if (tx != null) cmd.Transaction = tx;
                cmd.CommandText =
                    "SELECT COUNT(*) FROM information_schema.tables " +
                    "WHERE table_schema = current_schema() AND table_name = lower(@n);";
                cmd.Parameters.AddWithValue("@n", name ?? string.Empty);
                return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
            }
        }
    }
}
