using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Npgsql;

namespace SchetiSalesConvertor.DB
{
    // Persists Clients and their PaymentDefinitions.
    //
    // Web port: PostgreSQL instead of the {ExeFolder}/DB/scheti.db SQLite file
    // (connection via Db). The DB backup and activation machinery that lived
    // here are desktop concerns and are not part of the web build.
    public static class ClientRepository
    {

        // Run schema DDL. Safe to call multiple times.
        public static void Initialize()
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // Idempotent, ADDITIVE migration. Every statement is
                // CREATE TABLE/INDEX IF NOT EXISTS, so it only ever *adds*
                // missing objects and never alters, drops, or rewrites existing
                // tables or their data. Re-runs harmlessly on every start.
                cmd.CommandText = SchemaDdl;
                cmd.ExecuteNonQuery();
            }
            Db.MarkReady("clients");
        }

        public static List<Client> LoadAll()
        {
            var clients = new List<Client>();
            var byId = new Dictionary<long, Client>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, Bulstat, VatNumber, FolderId
                        FROM Clients
                        ORDER BY Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var c = new Client(r.GetString(1), GetStringOrEmpty(r, 2), GetStringOrEmpty(r, 3))
                            {
                                Id = r.GetInt64(0),
                                FolderId = GetFolder(r, 4)
                            };

                            // Constructor seeded PaymentDefinitions with templates — clear for DB-backed list.
                            c.PaymentDefinitions.Clear();

                            clients.Add(c);
                            byId[c.Id] = c;
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, ClientId, Name, Keywords, ExactMatch,
                               DebitAccount, CreditAccount, CashAccount,
                               DebitSubAccount, CreditSubAccount, CashSubAccount,
                               HasSecondStatement,
                               MainOperationCode, MainOperationName,
                               CashOperationCode, CashOperationStr
                        FROM PaymentDefinitions
                        ORDER BY ClientId, Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long clientId = r.GetInt64(1);
                            if (!byId.TryGetValue(clientId, out Client c))
                                continue;

                            var keywordsCsv = GetStringOrEmpty(r, 3);
                            var keywords = new List<string>();
                            if (!string.IsNullOrWhiteSpace(keywordsCsv))
                                keywords.AddRange(keywordsCsv.Split(','));

                            var p = new PaymentDefinition(r.GetString(2), keywords)
                            {
                                Id                 = r.GetInt64(0),
                                ExactMatch         = r.GetInt32(4) != 0,
                                DebitAccount       = GetStringOrEmpty(r, 5),
                                CreditAccount      = GetStringOrEmpty(r, 6),
                                CashAccount        = GetStringOrEmpty(r, 7),
                                DebitSubAccount    = GetStringOrEmpty(r, 8),
                                CreditSubAccount   = GetStringOrEmpty(r, 9),
                                CashSubAccount     = GetStringOrEmpty(r, 10),
                                HasSecondStatement = r.GetInt32(11) != 0,
                                MainOperationCode  = GetStringOrEmpty(r, 12),
                                MainOperationName  = GetStringOrEmpty(r, 13),
                                CashOperationCode  = GetStringOrEmpty(r, 14),
                                CashOperationStr   = GetStringOrEmpty(r, 15)
                            };

                            c.PaymentDefinitions.Add(p);
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT ClientId, ColumnName, IsVisible, OrderIndex
                        FROM ColumnPreferences
                        ORDER BY ClientId, OrderIndex;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long clientId = r.GetInt64(0);
                            if (!byId.TryGetValue(clientId, out Client c))
                                continue;

                            c.ColumnPreferences.Add(new ColumnPreference(
                                r.GetString(1),
                                r.GetInt32(2) != 0,
                                r.GetInt32(3)));
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, ClientId, VatSearch, VatSubstitute, CounterpartyName
                        FROM VatSubstitutions
                        ORDER BY ClientId, Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long clientId = r.GetInt64(1);
                            if (!byId.TryGetValue(clientId, out Client c))
                                continue;

                            c.VatSubstitutions.Add(new VatSubstitution
                            {
                                Id = r.GetInt64(0),
                                VatSearch = GetStringOrEmpty(r, 2),
                                VatSubstitute = GetStringOrEmpty(r, 3),
                                CounterpartyName = GetStringOrEmpty(r, 4),
                            });
                        }
                    }
                }

                LoadDDSDiaryPreferences(conn, byId);
                LoadClientPreferences(conn, byId);
            }

            return clients;
        }

        // Per-client boolean-flag bag. Read straight from the ClientPreferences
        // table — one row per client (UNIQUE on ClientId). Clients without a
        // persisted row keep the ctor-seeded defaults (the safe values that
        // ClientPreferences's property initialisers provide). Same defensive
        // CREATE TABLE IF NOT EXISTS guard as the diary loader so a dropped
        // table is recreated transparently.
        private static void LoadClientPreferences(NpgsqlConnection conn, Dictionary<long, Client> byId)
        {
            EnsureClientPreferencesTable(conn);

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, DiffBaseDefaultValue, DiffBaseLocked, Has8aTreatment
                    FROM ClientPreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        long clientId = r.GetInt64(1);
                        if (!byId.TryGetValue(clientId, out Client c))
                            continue;

                        c.Preferences = new ClientPreferences
                        {
                            Id                   = r.GetInt64(0),
                            DiffBaseDefaultValue = r.GetInt32(2) != 0,
                            DiffBaseLocked       = r.GetInt32(3) != 0,
                            Has8aTreatment       = r.GetInt32(4) != 0,
                        };
                    }
                }
            }
        }

        // Idempotent CREATE TABLE for ClientPreferences. Same DDL as in the
        // master SchemaDdl; extracted so Load and Save can call it as a
        // defensive guard. Optional tx for participation in the in-progress
        // transaction.
        private static void EnsureClientPreferencesTable(NpgsqlConnection conn, NpgsqlTransaction tx = null)
        {
            using (var cmd = conn.CreateCommand())
            {
                if (tx != null) cmd.Transaction = tx;
                cmd.CommandText = ClientPreferencesDdl;
                cmd.ExecuteNonQuery();
            }

            // CREATE TABLE IF NOT EXISTS is a no-op on a DB created before a
            // flag was added, so every column beyond the original two needs an
            // explicit ADD COLUMN. This is the column-existence helper the
            // expansion policy in ClientPreferences promised.
            EnsureColumn(conn, tx, "ClientPreferences", "Has8aTreatment",
                         "BIGINT NOT NULL DEFAULT 0");
        }

        private static void EnsureColumn(NpgsqlConnection conn, NpgsqlTransaction tx,
                                         string table, string column, string definition)
        {
            Db.EnsureColumn(conn, tx, table, column, definition);
        }

        private const string ClientPreferencesDdl = @"
            CREATE TABLE IF NOT EXISTS ClientPreferences (
                Id                   BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId             BIGINT NOT NULL UNIQUE,
                DiffBaseDefaultValue BIGINT NOT NULL DEFAULT 0,
                DiffBaseLocked       BIGINT NOT NULL DEFAULT 1,
                Has8aTreatment       BIGINT NOT NULL DEFAULT 0,
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE
            );
        ";

        // Per-client DDS diary preferences. Read straight from the
        // ClientDDSDiaryPreferences table — the static DDSDiaryDefinitions.All
        // list seeds NEW clients only (via the Client constructor), and
        // existing clients persist their own copy. We do NOT reconcile here:
        // adding a row to the static seed does not retroactively appear for
        // previously-saved clients.
        //
        // Immutable fields (AmtBaseCol / AmtTaxCol / DDSVidParam / Row5Index
        // / Info1 / Info2) still come from the static seed by LegacyId so the
        // DB only has to store the user-editable ones. A persisted row whose
        // LegacyId no longer exists in the static list is dropped silently.
        //
        // Defensive guard: the schema DDL runs in Initialize(), but if the
        // table got dropped at runtime (manual DB surgery, corrupt file) the
        // SELECT below would throw. We pre-run CREATE TABLE IF NOT EXISTS so
        // the worst case is an empty result rather than a NpgsqlException.
        private static void LoadDDSDiaryPreferences(NpgsqlConnection conn, Dictionary<long, Client> byId)
        {
            EnsureClientDDSDiaryPreferencesTable(conn);

            // Wipe the constructor-seeded list before populating from DB.
            // Save() does a wipe+reinsert, so a client that was previously
            // saved has every row in the DB; the seed would just duplicate.
            foreach (var c in byId.Values)
                c.DDSDiaryPreferences.Clear();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, LegacyId, DiaryKey, Info3,
                           IsVisible, IsMain, R, G, B
                    FROM ClientDDSDiaryPreferences
                    ORDER BY ClientId, LegacyId;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        long clientId = r.GetInt64(0);
                        if (!byId.TryGetValue(clientId, out Client c))
                            continue;

                        int legacyId = r.GetInt32(1);
                        var seed = DDSDiaryDefinitions.All.Find(d => d.Id == legacyId);
                        if (seed == null)
                            continue; // stale row — diary removed from the static list

                        var def = new DDSDiaryDefinition(seed)
                        {
                            DiaryKey  = GetStringOrEmpty(r, 2),
                            Info3     = GetStringOrEmpty(r, 3),
                            IsVisible = r.GetInt32(4) != 0,
                            IsMain    = r.GetInt32(5) != 0,
                            R         = r.IsDBNull(6) ? DDSDiaryDefinition.DefaultColourComponent : r.GetInt32(6),
                            G         = r.IsDBNull(7) ? DDSDiaryDefinition.DefaultColourComponent : r.GetInt32(7),
                            B         = r.IsDBNull(8) ? DDSDiaryDefinition.DefaultColourComponent : r.GetInt32(8),
                        };

                        c.DDSDiaryPreferences.Add(def);
                    }
                }
            }
        }

        // Idempotent CREATE TABLE for ClientDDSDiaryPreferences. Same DDL as
        // in SchemaDdl; extracted so Load and Save can both call it as a
        // defensive guard against a dropped/missing table at runtime.
        // Optional transaction param so the call inside Save participates
        // in the in-progress transaction.
        private static void EnsureClientDDSDiaryPreferencesTable(NpgsqlConnection conn, NpgsqlTransaction tx = null)
        {
            using (var cmd = conn.CreateCommand())
            {
                if (tx != null) cmd.Transaction = tx;
                cmd.CommandText = ClientDDSDiaryPreferencesDdl;
                cmd.ExecuteNonQuery();
            }
        }

        private const string ClientDDSDiaryPreferencesDdl = @"
            CREATE TABLE IF NOT EXISTS ClientDDSDiaryPreferences (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId  BIGINT NOT NULL,
                LegacyId  BIGINT NOT NULL,
                DiaryKey  TEXT    NOT NULL DEFAULT '',
                Info3     TEXT    NOT NULL DEFAULT '',
                IsVisible BIGINT NOT NULL DEFAULT 1,
                IsMain    BIGINT NOT NULL DEFAULT 0,
                R         BIGINT NOT NULL DEFAULT 255,
                G         BIGINT NOT NULL DEFAULT 255,
                B         BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, LegacyId)
            );

            CREATE INDEX IF NOT EXISTS IX_ClientDDSDiaryPreferences_ClientId
                ON ClientDDSDiaryPreferences (ClientId);
        ";

        // Upsert the client row, then replace all of its payment definition rows.
        // Client.Id and every PaymentDefinition.Id are updated in place.
        public static void Save(Client client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (client.Id == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO Clients (Name, Bulstat, VatNumber, FolderId)
                            VALUES (@name, @bulstat, @vat, @folder) RETURNING Id;";
                        cmd.Parameters.AddWithValue("@name", client.Name ?? "");
                        cmd.Parameters.AddWithValue("@bulstat", client.Bulstat ?? "");
                        cmd.Parameters.AddWithValue("@vat", client.VatNumber ?? "");
                        // Bound as double, not decimal: Microsoft.Data.Sqlite
                        // serialises decimal as TEXT, and we want the value to
                        // land as a native SQLite number so the column's
                        // numeric affinity keeps whole folders as INTEGER (i.e.
                        // byte-identical to what previous versions wrote).
                        cmd.Parameters.AddWithValue("@folder", (double)client.FolderId);
                        client.Id = (long)cmd.ExecuteScalar();
                    }
                }
                else
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            UPDATE Clients
                            SET Name = @name, Bulstat = @bulstat, VatNumber = @vat, FolderId = @folder
                            WHERE Id = @id;";
                        cmd.Parameters.AddWithValue("@name", client.Name ?? "");
                        cmd.Parameters.AddWithValue("@bulstat", client.Bulstat ?? "");
                        cmd.Parameters.AddWithValue("@vat", client.VatNumber ?? "");
                        // See the INSERT branch — bound as double on purpose.
                        cmd.Parameters.AddWithValue("@folder", (double)client.FolderId);
                        cmd.Parameters.AddWithValue("@id", client.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                // Wipe + reinsert all payment rows for this client. Ids will change.
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM PaymentDefinitions WHERE ClientId = @cid;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.ExecuteNonQuery();
                }

                if (client.PaymentDefinitions != null)
                {
                    foreach (var p in client.PaymentDefinitions)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PaymentDefinitions
                                    (ClientId, Name, Keywords, ExactMatch,
                                     DebitAccount, CreditAccount, CashAccount,
                                     DebitSubAccount, CreditSubAccount, CashSubAccount,
                                     HasSecondStatement,
                                     MainOperationCode, MainOperationName,
                                     CashOperationCode, CashOperationStr)
                                VALUES
                                    (@cid, @name, @keywords, @exact,
                                     @debit, @credit, @cash,
                                     @debitSub, @creditSub, @cashSub,
                                     @hasSecond,
                                     @mainOp, @mainName,
                                     @cashOp, @cashStr) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", p.Name ?? "");
                            cmd.Parameters.AddWithValue("@keywords", p.KeywordsText ?? "");
                            cmd.Parameters.AddWithValue("@exact", p.ExactMatch ? 1 : 0);
                            cmd.Parameters.AddWithValue("@debit", p.DebitAccount ?? "");
                            cmd.Parameters.AddWithValue("@credit", p.CreditAccount ?? "");
                            cmd.Parameters.AddWithValue("@cash", p.CashAccount ?? "");
                            cmd.Parameters.AddWithValue("@debitSub", p.DebitSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@creditSub", p.CreditSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@cashSub", p.CashSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@hasSecond", p.HasSecondStatement ? 1 : 0);
                            cmd.Parameters.AddWithValue("@mainOp", p.MainOperationCode ?? "");
                            cmd.Parameters.AddWithValue("@mainName", p.MainOperationName ?? "");
                            cmd.Parameters.AddWithValue("@cashOp", p.CashOperationCode ?? "");
                            cmd.Parameters.AddWithValue("@cashStr", p.CashOperationStr ?? "");
                            p.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                // Wipe + reinsert column preferences for this client.
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM ColumnPreferences WHERE ClientId = @cid;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.ExecuteNonQuery();
                }

                if (client.ColumnPreferences != null)
                {
                    foreach (var pref in client.ColumnPreferences)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ColumnPreferences (ClientId, ColumnName, IsVisible, OrderIndex)
                                VALUES (@cid, @name, @vis, @idx);";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", pref.ColumnName ?? "");
                            cmd.Parameters.AddWithValue("@vis", pref.IsVisible ? 1 : 0);
                            cmd.Parameters.AddWithValue("@idx", pref.OrderIndex);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                // Wipe + reinsert VAT substitutions for this client.
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM VatSubstitutions WHERE ClientId = @cid;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.ExecuteNonQuery();
                }

                if (client.VatSubstitutions != null)
                {
                    foreach (var sub in client.VatSubstitutions)
                    {
                        // Defensive: skip blank-keyed rows so the UNIQUE
                        // constraint can't trip on multiple empty VatSearch.
                        if (string.IsNullOrWhiteSpace(sub.VatSearch))
                            continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO VatSubstitutions (ClientId, VatSearch, VatSubstitute, CounterpartyName)
                                VALUES (@cid, @search, @substitute, @name) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@search", (sub.VatSearch ?? "").Trim());
                            cmd.Parameters.AddWithValue("@substitute", (sub.VatSubstitute ?? "").Trim());
                            cmd.Parameters.AddWithValue("@name", sub.CounterpartyName ?? "");
                            sub.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                // Wipe + reinsert diary preferences for this client. Mirrors
                // the PaymentDefinitions pattern — the per-client list is the
                // authoritative state, the DB is just storage. EnsureTable
                // covers the "dropped at runtime" defensive case.
                EnsureClientDDSDiaryPreferencesTable(conn, tx);

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM ClientDDSDiaryPreferences WHERE ClientId = @cid;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.ExecuteNonQuery();
                }

                if (client.DDSDiaryPreferences != null)
                {
                    foreach (var d in client.DDSDiaryPreferences)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ClientDDSDiaryPreferences
                                    (ClientId, LegacyId, DiaryKey, Info3,
                                     IsVisible, IsMain, R, G, B)
                                VALUES
                                    (@cid, @legacy, @key, @info3,
                                     @vis, @main, @r, @g, @b);";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@legacy", d.Id);
                            cmd.Parameters.AddWithValue("@key", d.DiaryKey ?? "");
                            cmd.Parameters.AddWithValue("@info3", d.Info3 ?? "");
                            cmd.Parameters.AddWithValue("@vis", d.IsVisible ? 1 : 0);
                            cmd.Parameters.AddWithValue("@main", d.IsMain ? 1 : 0);
                            cmd.Parameters.AddWithValue("@r", d.R);
                            cmd.Parameters.AddWithValue("@g", d.G);
                            cmd.Parameters.AddWithValue("@b", d.B);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                // Per-client preferences (single row, keyed UNIQUE on ClientId).
                // Wipe + reinsert keeps the pattern symmetric with the other
                // per-client tables; the row count is always ≤ 1 so this is
                // cheap. Ensure-table guard mirrors the diary section.
                EnsureClientPreferencesTable(conn, tx);

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM ClientPreferences WHERE ClientId = @cid;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.ExecuteNonQuery();
                }

                var prefs = client.Preferences ?? new ClientPreferences();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ClientPreferences
                            (ClientId, DiffBaseDefaultValue, DiffBaseLocked, Has8aTreatment)
                        VALUES
                            (@cid, @diffDefault, @diffLocked, @has8a) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@diffDefault", prefs.DiffBaseDefaultValue ? 1 : 0);
                    cmd.Parameters.AddWithValue("@diffLocked", prefs.DiffBaseLocked ? 1 : 0);
                    cmd.Parameters.AddWithValue("@has8a", prefs.Has8aTreatment ? 1 : 0);
                    prefs.Id = (long)cmd.ExecuteScalar();
                }
                client.Preferences = prefs;

                tx.Commit();
            }
        }

        public static void Delete(Client client)
        {
            if (client == null || client.Id == 0) return;

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // PaymentDefinitions FK is ON DELETE CASCADE.
                cmd.CommandText = "DELETE FROM Clients WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", client.Id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== Dynamic-import templates =====
        // Not client-scoped. Tables created on Initialize() via the unified
        // SchemaDdl (CREATE TABLE IF NOT EXISTS), so existing installs pick
        // them up transparently on next launch.

        public static List<ImportTemplate> LoadAllTemplates()
        {
            var templates = new List<ImportTemplate>();
            var byId = new Dictionary<long, ImportTemplate>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, TitleRowIndex, DateOrder
                        FROM ImportTemplates
                        ORDER BY Name;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var t = new ImportTemplate
                            {
                                Id = r.GetInt64(0),
                                Name = r.GetString(1),
                                TitleRowIndex = r.GetInt32(2),
                                DateOrder = GetStringOrEmpty(r, 3)
                            };
                            templates.Add(t);
                            byId[t.Id] = t;
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, TemplateId, TargetField, SourceHeader, SourceColumnIndex
                        FROM ImportTemplateMappings
                        ORDER BY TemplateId, Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long templateId = r.GetInt64(1);
                            if (!byId.TryGetValue(templateId, out ImportTemplate t))
                                continue;

                            t.Mappings.Add(new ImportTemplateMapping
                            {
                                Id = r.GetInt64(0),
                                TemplateId = templateId,
                                TargetField = GetStringOrEmpty(r, 2),
                                SourceHeader = GetStringOrEmpty(r, 3),
                                SourceColumnIndex = r.GetInt32(4)
                            });
                        }
                    }
                }
            }

            return templates;
        }

        // Upsert pattern matches Save(Client): insert/update the template
        // header, then wipe + reinsert all of its mappings. Mapping Ids
        // change on every save.
        public static void SaveTemplate(ImportTemplate template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            if (string.IsNullOrWhiteSpace(template.Name))
                throw new ArgumentException("Template name is required.", nameof(template));

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (template.Id == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO ImportTemplates (Name, TitleRowIndex, DateOrder)
                            VALUES (@name, @titleRow, @dateOrder) RETURNING Id;";
                        cmd.Parameters.AddWithValue("@name", template.Name.Trim());
                        cmd.Parameters.AddWithValue("@titleRow", template.TitleRowIndex);
                        cmd.Parameters.AddWithValue("@dateOrder", template.DateOrder ?? "DMY");
                        template.Id = (long)cmd.ExecuteScalar();
                    }
                }
                else
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            UPDATE ImportTemplates
                            SET Name = @name, TitleRowIndex = @titleRow, DateOrder = @dateOrder
                            WHERE Id = @id;";
                        cmd.Parameters.AddWithValue("@name", template.Name.Trim());
                        cmd.Parameters.AddWithValue("@titleRow", template.TitleRowIndex);
                        cmd.Parameters.AddWithValue("@dateOrder", template.DateOrder ?? "DMY");
                        cmd.Parameters.AddWithValue("@id", template.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM ImportTemplateMappings WHERE TemplateId = @tid;";
                    cmd.Parameters.AddWithValue("@tid", template.Id);
                    cmd.ExecuteNonQuery();
                }

                if (template.Mappings != null)
                {
                    foreach (var m in template.Mappings)
                    {
                        if (string.IsNullOrWhiteSpace(m.TargetField)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ImportTemplateMappings
                                    (TemplateId, TargetField, SourceHeader, SourceColumnIndex)
                                VALUES
                                    (@tid, @field, @header, @idx) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@tid", template.Id);
                            cmd.Parameters.AddWithValue("@field", m.TargetField);
                            cmd.Parameters.AddWithValue("@header", m.SourceHeader ?? "");
                            cmd.Parameters.AddWithValue("@idx", m.SourceColumnIndex);
                            m.Id = (long)cmd.ExecuteScalar();
                            m.TemplateId = template.Id;
                        }
                    }
                }

                tx.Commit();
            }
        }

        public static void DeleteTemplate(long templateId)
        {
            if (templateId == 0) return;

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // ImportTemplateMappings FK is ON DELETE CASCADE.
                cmd.CommandText = "DELETE FROM ImportTemplates WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", templateId);
                cmd.ExecuteNonQuery();
            }
        }

        private static NpgsqlConnection Open()
        {
            return Db.Open();
        }

        private static string GetStringOrEmpty(NpgsqlDataReader r, int ordinal)
        {
            return r.IsDBNull(ordinal) ? string.Empty : r.GetString(ordinal);
        }

        // Clients.FolderId is declared INTEGER but holds a decimal since the
        // folder gained fractional support. SQLite's INTEGER affinity is the
        // same as NUMERIC: a whole value is stored as BIGINT, a fractional one
        // stays REAL in the very same column — so no migration is needed and
        // old rows keep reading back exactly as before. Because the stored type
        // therefore varies per row, we go through GetValue + Convert rather
        // than a fixed GetInt32/GetDouble, and parse any TEXT invariantly so a
        // value written by an older/differently-localised build still loads.
        private static decimal GetFolder(NpgsqlDataReader r, int ordinal)
        {
            if (r.IsDBNull(ordinal)) return 0m;

            var raw = r.GetValue(ordinal);
            if (raw is string s)
            {
                decimal parsedText;
                return decimal.TryParse(
                        s.Replace(',', '.'),
                        NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out parsedText)
                    ? parsedText
                    : 0m;
            }

            try { return Convert.ToDecimal(raw, CultureInfo.InvariantCulture); }
            catch { return 0m; }
        }

        private const string SchemaDdl = @"
            CREATE TABLE IF NOT EXISTS Clients (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name      TEXT NOT NULL,
                Bulstat   TEXT NOT NULL DEFAULT '',
                VatNumber TEXT NOT NULL DEFAULT '',
                -- Holds a decimal despite the INTEGER declaration. BIGINT
                -- affinity == NUMERIC affinity in SQLite: whole values are
                -- stored as BIGINT, fractional ones stay REAL in the same
                -- column. Left as-is deliberately so existing installs need no
                -- migration; read back via GetFolder.
                FolderId  DOUBLE PRECISION NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS PaymentDefinitions (
                Id                 BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId           BIGINT NOT NULL,
                Name               TEXT NOT NULL,
                Keywords           TEXT NOT NULL DEFAULT '',
                ExactMatch         BIGINT NOT NULL DEFAULT 0,
                DebitAccount       TEXT NOT NULL DEFAULT '',
                CreditAccount      TEXT NOT NULL DEFAULT '',
                CashAccount        TEXT NOT NULL DEFAULT '',
                DebitSubAccount    TEXT NOT NULL DEFAULT '',
                CreditSubAccount   TEXT NOT NULL DEFAULT '',
                CashSubAccount     TEXT NOT NULL DEFAULT '',
                HasSecondStatement BIGINT NOT NULL DEFAULT 0,
                MainOperationCode  TEXT NOT NULL DEFAULT '',
                MainOperationName  TEXT NOT NULL DEFAULT '',
                CashOperationCode  TEXT NOT NULL DEFAULT '',
                CashOperationStr   TEXT NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_PaymentDefinitions_ClientId
                ON PaymentDefinitions (ClientId);

            CREATE TABLE IF NOT EXISTS ColumnPreferences (
                ClientId   BIGINT NOT NULL,
                ColumnName TEXT    NOT NULL,
                IsVisible  BIGINT NOT NULL DEFAULT 1,
                OrderIndex BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (ClientId, ColumnName),
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ColumnPreferences_ClientId
                ON ColumnPreferences (ClientId);

            CREATE TABLE IF NOT EXISTS VatSubstitutions (
                Id               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId         BIGINT NOT NULL,
                VatSearch        TEXT    NOT NULL,
                VatSubstitute    TEXT    NOT NULL,
                CounterpartyName TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, VatSearch)
            );

            CREATE INDEX IF NOT EXISTS IX_VatSubstitutions_ClientId
                ON VatSubstitutions (ClientId);

            -- Dynamic-import templates (global, not client-scoped).
            -- Two tables: header + per-target-field mapping rows.
            -- Existing installs pick these up transparently on next launch.
            CREATE TABLE IF NOT EXISTS ImportTemplates (
                Id            BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name          TEXT    NOT NULL UNIQUE,
                TitleRowIndex BIGINT NOT NULL DEFAULT 0,
                DateOrder     TEXT    NOT NULL DEFAULT 'DMY'
            );

            CREATE TABLE IF NOT EXISTS ImportTemplateMappings (
                Id                BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                TemplateId        BIGINT NOT NULL,
                TargetField       TEXT    NOT NULL,
                SourceHeader      TEXT    NOT NULL DEFAULT '',
                SourceColumnIndex BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (TemplateId) REFERENCES ImportTemplates(Id) ON DELETE CASCADE,
                UNIQUE (TemplateId, TargetField)
            );

            CREATE INDEX IF NOT EXISTS IX_ImportTemplateMappings_TemplateId
                ON ImportTemplateMappings (TemplateId);

            -- Per-client DDS diary preferences. One row per (Client, LegacyId)
            -- where LegacyId == DDSDiaryDefinition.Id from the static seed.
            -- The static seed owns the immutable fields (AmtBaseCol, AmtTaxCol,
            -- DDSVidParam, Row5Index, Info1, Info2); only the user-editable
            -- fields are stored here. R/G/B default to 255 (white).
            --
            -- Kept verbatim in sync with ClientDDSDiaryPreferencesDdl so that
            -- the Load/Save defensive ensure-table calls don't drift from the
            -- main schema. If you change one, change the other.
            CREATE TABLE IF NOT EXISTS ClientDDSDiaryPreferences (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId  BIGINT NOT NULL,
                LegacyId  BIGINT NOT NULL,
                DiaryKey  TEXT    NOT NULL DEFAULT '',
                Info3     TEXT    NOT NULL DEFAULT '',
                IsVisible BIGINT NOT NULL DEFAULT 1,
                IsMain    BIGINT NOT NULL DEFAULT 0,
                R         BIGINT NOT NULL DEFAULT 255,
                G         BIGINT NOT NULL DEFAULT 255,
                B         BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, LegacyId)
            );

            CREATE INDEX IF NOT EXISTS IX_ClientDDSDiaryPreferences_ClientId
                ON ClientDDSDiaryPreferences (ClientId);

            -- Per-client boolean-flag bag (one row per client, keyed on
            -- ClientId via UNIQUE). Designed to grow over time — adding a
            -- new flag = add a property to ClientPreferences + an
            -- ALTER TABLE ... ADD COLUMN here on the next schema bump.
            -- New columns must always carry a DEFAULT so existing rows
            -- backfill cleanly.
            --
            -- Kept verbatim in sync with ClientPreferencesDdl so that the
            -- Load/Save defensive ensure-table calls don't drift from the
            -- main schema. If you change one, change the other.
            CREATE TABLE IF NOT EXISTS ClientPreferences (
                Id                   BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId             BIGINT NOT NULL UNIQUE,
                DiffBaseDefaultValue BIGINT NOT NULL DEFAULT 0,
                DiffBaseLocked       BIGINT NOT NULL DEFAULT 1,
                Has8aTreatment       BIGINT NOT NULL DEFAULT 0,
                FOREIGN KEY (ClientId) REFERENCES Clients(Id) ON DELETE CASCADE
            );

        ";
    }
}
