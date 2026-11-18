using System;
using Npgsql;

namespace SchetiSalesConvertor.DB
{
    // „Номенклатура документи" of the signed-in account (DocTypeNomenclature),
    // in the account's own schema.
    //
    //   * ONE table, one row: the list as JSON. A later field is a JSON field,
    //     never an ALTER.
    //   * LAZY — created the first time the account's list is read; an account
    //     that never opens a converter or the dialog gets no table.
    //   * No row = the defaults. Saving a list equal to the defaults deletes the
    //     row, so an account that never really changed it keeps following the
    //     defaults when they grow.
    //   * NOT fail-soft, unlike the AI протоколи settings: a list that could not
    //     be read must not silently turn into the defaults and change the codes
    //     in the next file. A failure surfaces as the request's error.
    internal static class DocTypeStore
    {
        private const string ReadyKey = "doctypes";

        private const string Ddl = @"
            CREATE TABLE IF NOT EXISTS DocTypeNomenclature (
                Id       INTEGER     PRIMARY KEY,
                Data     TEXT        NOT NULL,
                SavedUtc TIMESTAMPTZ NOT NULL DEFAULT now()
            );";

        private static void Ensure(NpgsqlConnection conn)
        {
            if (Db.IsReady(ReadyKey)) return;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = Ddl;
                cmd.ExecuteNonQuery();
            }
            Db.MarkReady(ReadyKey);
        }

        public static string Load()
        {
            using (var conn = Db.Open())
            {
                Ensure(conn);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Data FROM DocTypeNomenclature WHERE Id = 1;";
                    return cmd.ExecuteScalar() as string;
                }
            }
        }

        public static void Save(string json)
        {
            using (var conn = Db.Open())
            {
                Ensure(conn);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText =
                        "INSERT INTO DocTypeNomenclature (Id, Data, SavedUtc) VALUES (1, @d, now()) " +
                        "ON CONFLICT (Id) DO UPDATE SET Data = EXCLUDED.Data, SavedUtc = now();";
                    cmd.Parameters.AddWithValue("@d", json ?? "");
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public static void Clear()
        {
            using (var conn = Db.Open())
            {
                Ensure(conn);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM DocTypeNomenclature WHERE Id = 1;";
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }
}
