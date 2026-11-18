using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Npgsql;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.DB
{
    // Persistence for the PURCHASES module. Sibling of ClientRepository, sharing
    // the same {ExeFolder}/DB/scheti.db file but owning a disjoint set of tables,
    // all prefixed `Purchase`.
    //
    // ===== PRODUCTION-SAFETY CONTRACT =====
    // The app ships to users who already have a populated scheti.db. This class
    // therefore guarantees:
    //
    //   1. Every DDL statement is CREATE TABLE / CREATE INDEX **IF NOT EXISTS**.
    //      There is no ALTER, DROP or UPDATE against any pre-existing object.
    //   2. It touches ONLY tables whose name starts with `Purchase`. No sales
    //      table (Clients, PaymentDefinitions, ColumnPreferences,
    //      VatSubstitutions, ClientDDSDiaryPreferences, ClientPreferences,
    //      ImportTemplates, ImportTemplateMappings, Activation) is read or
    //      written here.
    //   3. Initialize() is **LAZY** — it is called the first time the user opens
    //      the purchases module, NOT from Program.Main. A user who never opens
    //      the module ends the session with a byte-identical DB. This is a
    //      deliberate strengthening of the original plan (which had it in
    //      Main): the safest migration is the one that doesn't run.
    //   4. Initialize() is idempotent and re-runs harmlessly on every open.
    //
    // Everything else — connection handling, wipe+reinsert child saves, the
    // FolderId numeric-affinity trick — follows ClientRepository verbatim so the
    // two stay recognisably the same code.
    public static class PurchaseRepository
    {

        // Idempotent, additive migration. Safe to call on every module open.
        public static void Initialize()
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = PurchaseSchemaDdl;
                cmd.ExecuteNonQuery();
            }

            // Column-level additive migration for installs that already have the
            // purchases tables from an earlier build of this module. Each ADD is
            // isolated and its "duplicate column name" failure swallowed —
            // same helper contract as ClientRepository.AddColumnIfMissing.
            try { EnsurePurchaseColumns(); }
            catch { /* intentionally swallowed — the module still opens */ }

            Db.MarkReady("purchases");
        }

        public static void EnsureInitialized()
        {
            if (!Db.IsReady("purchases")) Initialize();
        }

        // ===== LOAD =====

        public static List<PurchaseClient> LoadAll()
        {
            EnsureInitialized();

            var clients = new List<PurchaseClient>();
            var byId = new Dictionary<long, PurchaseClient>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, Bulstat, VatNumber, FolderId
                        FROM PurchaseClients
                        ORDER BY Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var c = new PurchaseClient(r.GetString(1), GetStringOrEmpty(r, 2), GetStringOrEmpty(r, 3))
                            {
                                Id = r.GetInt64(0),
                                FolderId = GetFolder(r, 4)
                            };

                            // The ctor seeded the child lists with templates; a
                            // persisted client owns every row in the DB, so clear
                            // first or the seed would duplicate (same reasoning as
                            // ClientRepository.LoadAll / LoadDDSDiaryPreferences).
                            c.PaymentDefinitions.Clear();
                            c.Treatments.Clear();

                            clients.Add(c);
                            byId[c.Id] = c;
                        }
                    }
                }

                LoadPaymentDefinitions(conn, byId);
                LoadColumnPreferences(conn, byId);
                LoadVatSubstitutions(conn, byId);
                LoadTreatments(conn, byId);
                LoadSupplierTreatments(conn, byId);
                LoadSupplierIdentities(conn, byId);
                LoadPreferences(conn, byId);
            }

            // A client whose treatment rows are missing (older row, manual DB
            // surgery) would otherwise reach the grid with an empty picker and
            // no default. Re-seed from the static list in that case — the
            // outcome fields are immutable anyway, so nothing user-owned is lost.
            foreach (var c in clients)
                if (c.Treatments.Count == 0)
                    foreach (var t in PurchaseTreatments.All)
                        c.Treatments.Add(new PurchaseTreatmentDefinition(t));

            return clients;
        }

        private static void LoadPaymentDefinitions(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, Name, Keywords, ExactMatch,
                           ExpenseAccount, ExpenseSubAccount,
                           PayableAccount, PayableSubAccount,
                           CashAccount, CashSubAccount,
                           HasSecondStatement,
                           MainOperationCode, MainOperationName,
                           CashOperationCode, CashOperationName
                    FROM PurchasePaymentDefinitions
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        var keywordsCsv = GetStringOrEmpty(r, 3);
                        var keywords = new List<string>();
                        if (!string.IsNullOrWhiteSpace(keywordsCsv))
                            keywords.AddRange(keywordsCsv.Split(','));

                        c.PaymentDefinitions.Add(new PurchasePaymentDefinition(r.GetString(2), keywords)
                        {
                            Id                 = r.GetInt64(0),
                            ExactMatch         = r.GetInt32(4) != 0,
                            ExpenseAccount     = GetStringOrEmpty(r, 5),
                            ExpenseSubAccount  = GetStringOrEmpty(r, 6),
                            PayableAccount     = GetStringOrEmpty(r, 7),
                            PayableSubAccount  = GetStringOrEmpty(r, 8),
                            CashAccount        = GetStringOrEmpty(r, 9),
                            CashSubAccount     = GetStringOrEmpty(r, 10),
                            HasSecondStatement = r.GetInt32(11) != 0,
                            MainOperationCode  = GetStringOrEmpty(r, 12),
                            MainOperationName  = GetStringOrEmpty(r, 13),
                            CashOperationCode  = GetStringOrEmpty(r, 14),
                            CashOperationName  = GetStringOrEmpty(r, 15),
                        });
                    }
                }
            }
        }

        private static void LoadColumnPreferences(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, ColumnName, IsVisible, OrderIndex
                    FROM PurchaseColumnPreferences
                    ORDER BY ClientId, OrderIndex;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.ColumnPreferences.Add(new ColumnPreference(
                            r.GetString(1), r.GetInt32(2) != 0, r.GetInt32(3)));
                    }
                }
            }
        }

        private static void LoadVatSubstitutions(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, VatSearch, VatSubstitute, CounterpartyName
                    FROM PurchaseVatSubstitutions
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.VatSubstitutions.Add(new VatSubstitution
                        {
                            Id               = r.GetInt64(0),
                            VatSearch        = GetStringOrEmpty(r, 2),
                            VatSubstitute    = GetStringOrEmpty(r, 3),
                            CounterpartyName = GetStringOrEmpty(r, 4),
                        });
                    }
                }
            }
        }

        // Доставчик → ЕИК / ДДС №. Loaded straight into the BindingList; the
        // client's normalised lookup index rebuilds itself off ListChanged.
        private static void LoadSupplierIdentities(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierName, Eik, VatNumber
                    FROM PurchaseSupplierIdentities
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.SupplierIdentities.Add(new PurchaseSupplierIdentity
                        {
                            Id           = r.GetInt64(0),
                            SupplierName = GetStringOrEmpty(r, 2),
                            Eik          = GetStringOrEmpty(r, 3),
                            VatNumber    = GetStringOrEmpty(r, 4),
                        });
                    }
                }
            }
        }

        // ДДС третиране по доставчик. Loaded straight into the BindingList;
        // the client's normalised lookup index rebuilds itself off ListChanged.
        // A TreatmentId with no matching treatment is kept here — it stays
        // visible (and fixable) in the settings grid, and FindSupplierTreatment
        // reads it as a miss.
        private static void LoadSupplierTreatments(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierKey, SupplierName, TreatmentId
                    FROM PurchaseSupplierTreatments
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.SupplierTreatments.Add(new PurchaseSupplierTreatment
                        {
                            Id           = r.GetInt64(0),
                            SupplierKey  = GetStringOrEmpty(r, 2),
                            SupplierName = GetStringOrEmpty(r, 3),
                            TreatmentId  = r.GetInt32(4),
                        });
                    }
                }
            }
        }

        // Per-client ДДС третирания. Only the user-editable fields live in the
        // DB; the immutable output behaviour (DdsVid / DiaryIndex / K8a /
        // BooksGross / bucket) is re-attached from the static seed by LegacyId,
        // exactly as ClientRepository does for the DDS diaries. A persisted row
        // whose LegacyId no longer exists in the seed is dropped silently.
        private static void LoadTreatments(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, LegacyId, Label, IsVisible, IsDefault, R, G, B
                    FROM PurchaseTreatmentPreferences
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        var seed = PurchaseTreatments.ById(r.GetInt32(1));
                        if (seed == null) continue; // stale row — treatment removed from the seed

                        c.Treatments.Add(new PurchaseTreatmentDefinition(seed)
                        {
                            Label     = GetStringOrEmpty(r, 2),
                            IsVisible = r.GetInt32(3) != 0,
                            IsDefault = r.GetInt32(4) != 0,
                            R = r.IsDBNull(5) ? PurchaseTreatmentDefinition.DefaultColourComponent : r.GetInt32(5),
                            G = r.IsDBNull(6) ? PurchaseTreatmentDefinition.DefaultColourComponent : r.GetInt32(6),
                            B = r.IsDBNull(7) ? PurchaseTreatmentDefinition.DefaultColourComponent : r.GetInt32(7),
                        });
                    }
                }
            }
        }

        private static void LoadPreferences(NpgsqlConnection conn, Dictionary<long, PurchaseClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, IncludeQuantities, EqualizeRow2,
                           AccountingDateEqualsDocDate, TreatmentLocked,
                           InferTreatmentFromAmounts, ForeignHeaderOnly
                    FROM PurchasePreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        PurchaseClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.Preferences = new PurchasePreferences
                        {
                            Id                          = r.GetInt64(0),
                            IncludeQuantities           = r.GetInt32(2) != 0,
                            EqualizeRow2                = r.GetInt32(3) != 0,
                            AccountingDateEqualsDocDate = r.GetInt32(4) != 0,
                            TreatmentLocked             = r.GetInt32(5) != 0,
                            InferTreatmentFromAmounts   = r.GetInt32(6) != 0,
                            ForeignHeaderOnly           = r.GetInt32(7) != 0,
                        };
                    }
                }
            }
        }

        // ===== SAVE =====

        // Upsert the client row, then wipe + reinsert every child collection.
        // Child Ids change on every save — same contract as ClientRepository.Save.
        public static void Save(PurchaseClient client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            EnsureInitialized();

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (client.Id == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO PurchaseClients (Name, Bulstat, VatNumber, FolderId)
                            VALUES (@name, @bulstat, @vat, @folder) RETURNING Id;";
                        BindClient(cmd, client);
                        client.Id = (long)cmd.ExecuteScalar();
                    }
                }
                else
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            UPDATE PurchaseClients
                            SET Name = @name, Bulstat = @bulstat, VatNumber = @vat, FolderId = @folder
                            WHERE Id = @id;";
                        BindClient(cmd, client);
                        cmd.Parameters.AddWithValue("@id", client.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                Wipe(conn, tx, "PurchasePaymentDefinitions", client.Id);
                if (client.PaymentDefinitions != null)
                {
                    foreach (var p in client.PaymentDefinitions)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchasePaymentDefinitions
                                    (ClientId, Name, Keywords, ExactMatch,
                                     ExpenseAccount, ExpenseSubAccount,
                                     PayableAccount, PayableSubAccount,
                                     CashAccount, CashSubAccount,
                                     HasSecondStatement,
                                     MainOperationCode, MainOperationName,
                                     CashOperationCode, CashOperationName)
                                VALUES
                                    (@cid, @name, @keywords, @exact,
                                     @exp, @expSub,
                                     @pay, @paySub,
                                     @cash, @cashSub,
                                     @hasSecond,
                                     @mainOp, @mainName,
                                     @cashOp, @cashName) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", p.Name ?? "");
                            cmd.Parameters.AddWithValue("@keywords", p.KeywordsText ?? "");
                            cmd.Parameters.AddWithValue("@exact", p.ExactMatch ? 1 : 0);
                            cmd.Parameters.AddWithValue("@exp", p.ExpenseAccount ?? "");
                            cmd.Parameters.AddWithValue("@expSub", p.ExpenseSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@pay", p.PayableAccount ?? "");
                            cmd.Parameters.AddWithValue("@paySub", p.PayableSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@cash", p.CashAccount ?? "");
                            cmd.Parameters.AddWithValue("@cashSub", p.CashSubAccount ?? "");
                            cmd.Parameters.AddWithValue("@hasSecond", p.HasSecondStatement ? 1 : 0);
                            cmd.Parameters.AddWithValue("@mainOp", p.MainOperationCode ?? "");
                            cmd.Parameters.AddWithValue("@mainName", p.MainOperationName ?? "");
                            cmd.Parameters.AddWithValue("@cashOp", p.CashOperationCode ?? "");
                            cmd.Parameters.AddWithValue("@cashName", p.CashOperationName ?? "");
                            p.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "PurchaseColumnPreferences", client.Id);
                if (client.ColumnPreferences != null)
                {
                    foreach (var pref in client.ColumnPreferences)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchaseColumnPreferences (ClientId, ColumnName, IsVisible, OrderIndex)
                                VALUES (@cid, @name, @vis, @idx);";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", pref.ColumnName ?? "");
                            cmd.Parameters.AddWithValue("@vis", pref.IsVisible ? 1 : 0);
                            cmd.Parameters.AddWithValue("@idx", pref.OrderIndex);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                Wipe(conn, tx, "PurchaseVatSubstitutions", client.Id);
                if (client.VatSubstitutions != null)
                {
                    foreach (var sub in client.VatSubstitutions)
                    {
                        // Skip blank keys so the UNIQUE constraint can't trip on
                        // multiple empty VatSearch values.
                        if (string.IsNullOrWhiteSpace(sub.VatSearch)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchaseVatSubstitutions
                                    (ClientId, VatSearch, VatSubstitute, CounterpartyName)
                                VALUES (@cid, @search, @substitute, @name) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@search", (sub.VatSearch ?? "").Trim());
                            cmd.Parameters.AddWithValue("@substitute", (sub.VatSubstitute ?? "").Trim());
                            cmd.Parameters.AddWithValue("@name", sub.CounterpartyName ?? "");
                            sub.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "PurchaseSupplierTreatments", client.Id);
                if (client.SupplierTreatments != null)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var sup in client.SupplierTreatments)
                    {
                        // Skip keys that normalise away to nothing — they can
                        // never match a row, and an empty key would otherwise
                        // collide with every blank-ЕИК row in the grid.
                        //
                        // The dedupe is on the RAW trimmed key, case-insensitively
                        // — i.e. strictly tighter than the table's case-sensitive
                        // UNIQUE (ClientId, SupplierKey), so a save can never trip
                        // the constraint, and a pure case variant (which Normalize
                        // folds anyway) can't produce two live rows. Keys that
                        // differ only in punctuation are NOT collapsed here:
                        // both rows persist and stay visible in the settings
                        // grid, and PurchaseSupplierIndex.Build resolves the
                        // collision last-wins at lookup time.
                        if (PurchaseSupplierTreatment.Normalize(sup.SupplierKey) == null) continue;

                        string raw = (sup.SupplierKey ?? "").Trim();
                        if (!seen.Add(raw)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchaseSupplierTreatments
                                    (ClientId, SupplierKey, SupplierName, TreatmentId)
                                VALUES (@cid, @key, @name, @tid) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@key", (sup.SupplierKey ?? "").Trim());
                            cmd.Parameters.AddWithValue("@name", sup.SupplierName ?? "");
                            cmd.Parameters.AddWithValue("@tid", sup.TreatmentId);
                            sup.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "PurchaseSupplierIdentities", client.Id);
                if (client.SupplierIdentities != null)
                {
                    var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var idn in client.SupplierIdentities)
                    {
                        // An entry with no name to key on, or no identifier to
                        // hand back, can never do anything. Dedupe on the RAW
                        // trimmed name (case-insensitively) so a save can never
                        // trip UNIQUE (ClientId, SupplierName).
                        if (idn == null || !idn.HasAnyIdentifier) continue;
                        if (PurchaseSupplierIdentity.Normalize(idn.SupplierName) == null) continue;

                        string rawName = (idn.SupplierName ?? "").Trim();
                        if (!seenNames.Add(rawName)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchaseSupplierIdentities
                                    (ClientId, SupplierName, Eik, VatNumber)
                                VALUES (@cid, @name, @eik, @vat) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", rawName);
                            cmd.Parameters.AddWithValue("@eik", (idn.Eik ?? "").Trim());
                            cmd.Parameters.AddWithValue("@vat", (idn.VatNumber ?? "").Trim());
                            idn.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "PurchaseTreatmentPreferences", client.Id);
                if (client.Treatments != null)
                {
                    foreach (var t in client.Treatments)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO PurchaseTreatmentPreferences
                                    (ClientId, LegacyId, Label, IsVisible, IsDefault, R, G, B)
                                VALUES (@cid, @legacy, @label, @vis, @def, @r, @g, @b);";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@legacy", t.Id);
                            cmd.Parameters.AddWithValue("@label", t.Label ?? "");
                            cmd.Parameters.AddWithValue("@vis", t.IsVisible ? 1 : 0);
                            cmd.Parameters.AddWithValue("@def", t.IsDefault ? 1 : 0);
                            cmd.Parameters.AddWithValue("@r", t.R);
                            cmd.Parameters.AddWithValue("@g", t.G);
                            cmd.Parameters.AddWithValue("@b", t.B);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                Wipe(conn, tx, "PurchasePreferences", client.Id);
                var prefs = client.Preferences ?? new PurchasePreferences();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO PurchasePreferences
                            (ClientId, IncludeQuantities, EqualizeRow2,
                             AccountingDateEqualsDocDate, TreatmentLocked,
                             InferTreatmentFromAmounts, ForeignHeaderOnly)
                        VALUES (@cid, @qty, @eq, @accDate, @lock, @infer, @foreign) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@qty", prefs.IncludeQuantities ? 1 : 0);
                    cmd.Parameters.AddWithValue("@eq", prefs.EqualizeRow2 ? 1 : 0);
                    cmd.Parameters.AddWithValue("@accDate", prefs.AccountingDateEqualsDocDate ? 1 : 0);
                    cmd.Parameters.AddWithValue("@lock", prefs.TreatmentLocked ? 1 : 0);
                    cmd.Parameters.AddWithValue("@infer", prefs.InferTreatmentFromAmounts ? 1 : 0);
                    cmd.Parameters.AddWithValue("@foreign", prefs.ForeignHeaderOnly ? 1 : 0);
                    prefs.Id = (long)cmd.ExecuteScalar();
                }
                client.Preferences = prefs;

                tx.Commit();
            }
        }

        public static void Delete(PurchaseClient client)
        {
            if (client == null || client.Id == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // Every child FK is ON DELETE CASCADE.
                cmd.CommandText = "DELETE FROM PurchaseClients WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", client.Id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== Dynamic-import templates (purchases-only store) =====
        // Deliberately a SEPARATE pair of tables from ImportTemplates /
        // ImportTemplateMappings: a purchases template maps purchases target
        // fields, so letting the two share a store would put unusable templates
        // in each other's dropdowns.

        public static List<ImportTemplate> LoadAllTemplates()
        {
            EnsureInitialized();

            var templates = new List<ImportTemplate>();
            var byId = new Dictionary<long, ImportTemplate>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, TitleRowIndex, DateOrder
                        FROM PurchaseImportTemplates
                        ORDER BY Name;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var t = new ImportTemplate
                            {
                                Id            = r.GetInt64(0),
                                Name          = r.GetString(1),
                                TitleRowIndex = r.GetInt32(2),
                                DateOrder     = GetStringOrEmpty(r, 3)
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
                        FROM PurchaseImportTemplateMappings
                        ORDER BY TemplateId, Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long templateId = r.GetInt64(1);
                            ImportTemplate t;
                            if (!byId.TryGetValue(templateId, out t)) continue;

                            t.Mappings.Add(new ImportTemplateMapping
                            {
                                Id                = r.GetInt64(0),
                                TemplateId        = templateId,
                                TargetField       = GetStringOrEmpty(r, 2),
                                SourceHeader      = GetStringOrEmpty(r, 3),
                                SourceColumnIndex = r.GetInt32(4)
                            });
                        }
                    }
                }
            }

            return templates;
        }

        public static void SaveTemplate(ImportTemplate template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            if (string.IsNullOrWhiteSpace(template.Name))
                throw new ArgumentException("Template name is required.", nameof(template));

            EnsureInitialized();

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (template.Id == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO PurchaseImportTemplates (Name, TitleRowIndex, DateOrder)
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
                            UPDATE PurchaseImportTemplates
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
                    cmd.CommandText = "DELETE FROM PurchaseImportTemplateMappings WHERE TemplateId = @tid;";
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
                                INSERT INTO PurchaseImportTemplateMappings
                                    (TemplateId, TargetField, SourceHeader, SourceColumnIndex)
                                VALUES (@tid, @field, @header, @idx) RETURNING Id;";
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
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // PurchaseImportTemplateMappings FK is ON DELETE CASCADE.
                cmd.CommandText = "DELETE FROM PurchaseImportTemplates WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", templateId);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== helpers =====

        private static void BindClient(NpgsqlCommand cmd, PurchaseClient client)
        {
            cmd.Parameters.AddWithValue("@name", client.Name ?? "");
            cmd.Parameters.AddWithValue("@bulstat", client.Bulstat ?? "");
            cmd.Parameters.AddWithValue("@vat", client.VatNumber ?? "");
            // Bound as double, not decimal: Microsoft.Data.Sqlite serialises
            // decimal as TEXT. Binding a native number lets the column's numeric
            // affinity keep whole folders as INTEGER — same trick and same
            // reasoning as ClientRepository.Save.
            cmd.Parameters.AddWithValue("@folder", (double)client.FolderId);
        }

        private static void Wipe(NpgsqlConnection conn, NpgsqlTransaction tx, string table, long clientId)
        {
            using (var cmd = conn.CreateCommand())
            {
                // `table` is never user input — every call site passes a literal
                // from the list of Purchase* tables above.
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM " + table + " WHERE ClientId = @cid;";
                cmd.Parameters.AddWithValue("@cid", clientId);
                cmd.ExecuteNonQuery();
            }
        }

        // Additive column migrations for the purchases tables only. Each ADD is
        // isolated; "duplicate column name" is the expected outcome on every run
        // after the first. Nothing here targets a sales table.
        private static void EnsurePurchaseColumns()
        {
            using (var conn = Open())
            {
                AddColumnIfMissing(conn,
                    "ALTER TABLE PurchasePreferences ADD COLUMN IF NOT EXISTS TreatmentLocked BIGINT NOT NULL DEFAULT 1;");
                AddColumnIfMissing(conn,
                    "ALTER TABLE PurchasePreferences ADD COLUMN IF NOT EXISTS AccountingDateEqualsDocDate BIGINT NOT NULL DEFAULT 0;");
                AddColumnIfMissing(conn,
                    "ALTER TABLE PurchasePreferences ADD COLUMN IF NOT EXISTS InferTreatmentFromAmounts BIGINT NOT NULL DEFAULT 1;");
                AddColumnIfMissing(conn,
                    "ALTER TABLE PurchasePreferences ADD COLUMN IF NOT EXISTS ForeignHeaderOnly BIGINT NOT NULL DEFAULT 1;");
            }
        }

        private static void AddColumnIfMissing(NpgsqlConnection conn, string alterSql)
        {
            try
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = alterSql;
                    cmd.ExecuteNonQuery();
                }
            }
            catch { /* column already present — expected on every run after the first */ }
        }

        private static NpgsqlConnection Open()
        {
            return Db.Open();
        }

        private static string GetStringOrEmpty(NpgsqlDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : r.GetString(ordinal);

        // FolderId is declared INTEGER but holds a decimal — INTEGER affinity ==
        // NUMERIC affinity in SQLite, so a whole value stores as INTEGER and a
        // fractional one stays REAL in the same column. Because the stored type
        // varies per row we go through GetValue + Convert rather than a fixed
        // getter, and parse TEXT invariantly. Verbatim from ClientRepository.
        private static decimal GetFolder(NpgsqlDataReader r, int ordinal)
        {
            if (r.IsDBNull(ordinal)) return 0m;

            var raw = r.GetValue(ordinal);
            var s = raw as string;
            if (s != null)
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

        // ===== SCHEMA =====
        // Every statement is CREATE ... IF NOT EXISTS and every table name is
        // prefixed `Purchase`. Running this against a populated legacy scheti.db
        // ADDS these objects and changes nothing else.
        private const string PurchaseSchemaDdl = @"
            -- Purchases client list. Intentionally DISJOINT from Clients: the
            -- name here is a working tag, not a legal name, and the two lists
            -- are not meant to correspond.
            CREATE TABLE IF NOT EXISTS PurchaseClients (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name      TEXT NOT NULL,
                Bulstat   TEXT NOT NULL DEFAULT '',
                VatNumber TEXT NOT NULL DEFAULT '',
                -- Holds a decimal despite the INTEGER declaration; see GetFolder.
                FolderId  DOUBLE PRECISION NOT NULL DEFAULT 0
            );

            -- Account/operation templates matched on the row's payment string.
            -- Direction is INVERTED vs the sales PaymentDefinitions table:
            -- Expense = Дт, Payable = Кт. See PurchasePaymentDefinition.
            CREATE TABLE IF NOT EXISTS PurchasePaymentDefinitions (
                Id                 BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId           BIGINT NOT NULL,
                Name               TEXT NOT NULL,
                Keywords           TEXT NOT NULL DEFAULT '',
                ExactMatch         BIGINT NOT NULL DEFAULT 0,
                ExpenseAccount     TEXT NOT NULL DEFAULT '',
                ExpenseSubAccount  TEXT NOT NULL DEFAULT '',
                PayableAccount     TEXT NOT NULL DEFAULT '',
                PayableSubAccount  TEXT NOT NULL DEFAULT '',
                CashAccount        TEXT NOT NULL DEFAULT '',
                CashSubAccount     TEXT NOT NULL DEFAULT '',
                HasSecondStatement BIGINT NOT NULL DEFAULT 0,
                MainOperationCode  TEXT NOT NULL DEFAULT '',
                MainOperationName  TEXT NOT NULL DEFAULT '',
                CashOperationCode  TEXT NOT NULL DEFAULT '',
                CashOperationName  TEXT NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_PurchasePaymentDefinitions_ClientId
                ON PurchasePaymentDefinitions (ClientId);

            CREATE TABLE IF NOT EXISTS PurchaseColumnPreferences (
                ClientId   BIGINT NOT NULL,
                ColumnName TEXT    NOT NULL,
                IsVisible  BIGINT NOT NULL DEFAULT 1,
                OrderIndex BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (ClientId, ColumnName),
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseColumnPreferences_ClientId
                ON PurchaseColumnPreferences (ClientId);

            CREATE TABLE IF NOT EXISTS PurchaseVatSubstitutions (
                Id               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId         BIGINT NOT NULL,
                VatSearch        TEXT    NOT NULL,
                VatSubstitute    TEXT    NOT NULL,
                CounterpartyName TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, VatSearch)
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseVatSubstitutions_ClientId
                ON PurchaseVatSubstitutions (ClientId);

            -- Per-client ДДС третирания. LegacyId == PurchaseTreatmentDefinition.Id
            -- (the VBA Buyer_Treatment_DDS value). Only user-editable fields are
            -- stored; the output behaviour is re-attached from the static seed.
            CREATE TABLE IF NOT EXISTS PurchaseTreatmentPreferences (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId  BIGINT NOT NULL,
                LegacyId  BIGINT NOT NULL,
                Label     TEXT    NOT NULL DEFAULT '',
                IsVisible BIGINT NOT NULL DEFAULT 1,
                IsDefault BIGINT NOT NULL DEFAULT 0,
                R         BIGINT NOT NULL DEFAULT 255,
                G         BIGINT NOT NULL DEFAULT 255,
                B         BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, LegacyId)
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseTreatmentPreferences_ClientId
                ON PurchaseTreatmentPreferences (ClientId);

            -- ДДС третиране по доставчик. SupplierKey is stored as the user
            -- typed it (ЕИК or ДДС №); matching normalises to upper-case
            -- alphanumerics at load time, so the UNIQUE below is deliberately on
            -- the RAW value — two rows that differ only in punctuation are a data
            -- entry mistake worth leaving visible in the settings grid rather
            -- than a constraint violation on save. TreatmentId is the
            -- PurchaseTreatmentDefinition.Id (VBA Buyer_Treatment_DDS), not a
            -- PurchaseTreatmentPreferences row id.
            CREATE TABLE IF NOT EXISTS PurchaseSupplierTreatments (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierKey  TEXT    NOT NULL,
                SupplierName TEXT    NOT NULL DEFAULT '',
                TreatmentId  BIGINT NOT NULL,
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, SupplierKey)
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseSupplierTreatments_ClientId
                ON PurchaseSupplierTreatments (ClientId);

            -- Доставчик → ЕИК / ДДС №. SupplierName is stored as it was spelled;
            -- matching normalises (upper-case, punctuation dropped, whitespace
            -- collapsed) at load time, so the UNIQUE below is on the RAW name and
            -- two spellings of one vendor coexist as separate rows — visible and
            -- fixable in the settings grid, resolved last-wins by the index.
            CREATE TABLE IF NOT EXISTS PurchaseSupplierIdentities (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierName TEXT    NOT NULL,
                Eik          TEXT    NOT NULL DEFAULT '',
                VatNumber    TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, SupplierName)
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseSupplierIdentities_ClientId
                ON PurchaseSupplierIdentities (ClientId);

            -- Per-client flag bag, one row per client. Grows via
            -- EnsurePurchaseColumns; new columns must always carry a DEFAULT.
            CREATE TABLE IF NOT EXISTS PurchasePreferences (
                Id                          BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId                    BIGINT NOT NULL UNIQUE,
                IncludeQuantities           BIGINT NOT NULL DEFAULT 1,
                EqualizeRow2                BIGINT NOT NULL DEFAULT 1,
                AccountingDateEqualsDocDate BIGINT NOT NULL DEFAULT 0,
                TreatmentLocked             BIGINT NOT NULL DEFAULT 1,
                InferTreatmentFromAmounts   BIGINT NOT NULL DEFAULT 1,
                ForeignHeaderOnly           BIGINT NOT NULL DEFAULT 1,
                FOREIGN KEY (ClientId) REFERENCES PurchaseClients(Id) ON DELETE CASCADE
            );

            -- Purchases dynamic-import templates. Global (not client-scoped),
            -- like their sales counterparts, but a SEPARATE store so the two
            -- target-field vocabularies never mix in a dropdown.
            CREATE TABLE IF NOT EXISTS PurchaseImportTemplates (
                Id            BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name          TEXT    NOT NULL UNIQUE,
                TitleRowIndex BIGINT NOT NULL DEFAULT 0,
                DateOrder     TEXT    NOT NULL DEFAULT 'DMY'
            );

            CREATE TABLE IF NOT EXISTS PurchaseImportTemplateMappings (
                Id                BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                TemplateId        BIGINT NOT NULL,
                TargetField       TEXT    NOT NULL,
                SourceHeader      TEXT    NOT NULL DEFAULT '',
                SourceColumnIndex BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (TemplateId) REFERENCES PurchaseImportTemplates(Id) ON DELETE CASCADE,
                UNIQUE (TemplateId, TargetField)
            );

            CREATE INDEX IF NOT EXISTS IX_PurchaseImportTemplateMappings_TemplateId
                ON PurchaseImportTemplateMappings (TemplateId);
        ";
    }
}
