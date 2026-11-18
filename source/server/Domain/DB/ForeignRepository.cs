using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Npgsql;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.DB
{
    // Persistence for the „ЧУЖДЕСТРАННИ ДОКУМЕНТИ" module. Fourth sibling of
    // ClientRepository / PurchaseRepository / ProtocolRepository, sharing the
    // same {ExeFolder}/DB/scheti.db file but owning a disjoint set of tables,
    // all prefixed `Foreign`.
    //
    // ===== PRODUCTION-SAFETY CONTRACT =====
    // This ships to users who already have a populated scheti.db carrying the
    // sales, purchases and protocols data. This class therefore guarantees:
    //
    //   1. Every DDL statement is CREATE TABLE / CREATE INDEX **IF NOT EXISTS**.
    //      There is no ALTER, DROP or UPDATE against any pre-existing object.
    //   2. It WRITES only to tables whose name starts with `Foreign`. No sales,
    //      purchases or protocols table is ever written here.
    //   3. It READS two foreign-to-it tables — PurchaseClients and
    //      ProtocolClients — and ONLY through LoadCopySources, ONLY with a
    //      SELECT, and ONLY after checking they exist. That is the „копирай
    //      настройките от…" picker; see the comment there for why it cannot
    //      simply call the other modules' EnsureLoaded.
    //   4. Initialize() is **LAZY** — called the first time the user opens this
    //      module, never from Program.Main and never from another module. A user
    //      who never presses the „Чуждестранни документи" button ends the
    //      session with a byte-identical DB.
    //   5. Initialize() is idempotent and re-runs harmlessly on every open.
    //
    // Everything else — connection handling, wipe+reinsert child saves, the
    // FolderId numeric-affinity trick — follows the three siblings verbatim so
    // all four stay recognisably the same code.
    //
    // ===== The one structural difference =====
    // The three siblings persist CONFIGURATION only. This one also persists
    // DATA: the export archive (ForeignExports + its two child tables), which is
    // what the PDF протоколи will later be built from. See ForeignExportArchive
    // for why that is a snapshot rather than a set of foreign keys.
    public static class ForeignRepository
    {

        // Discriminator on ForeignVatSubstitutions — the two halves keep
        // independent ДДС № dictionaries in one table.
        private const string SidePurchases = "P";
        private const string SideProtocols = "R";

        // Idempotent, additive migration. Safe to call on every module open.
        public static void Initialize()
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = ForeignSchemaDdl;
                cmd.ExecuteNonQuery();
            }

            try { EnsureForeignColumns(); }
            catch { /* intentionally swallowed — the module still opens */ }

            Db.MarkReady("foreign");
        }

        public static void EnsureInitialized()
        {
            if (!Db.IsReady("foreign")) Initialize();
        }

        // ===== LOAD =====

        public static List<ForeignClient> LoadAll()
        {
            EnsureInitialized();

            var clients = new List<ForeignClient>();
            var byId = new Dictionary<long, ForeignClient>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, Bulstat, VatNumber, FolderId
                        FROM ForeignClients
                        ORDER BY Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var c = new ForeignClient(
                                r.GetString(1), GetStringOrEmpty(r, 2), GetStringOrEmpty(r, 3))
                            {
                                Id = r.GetInt64(0),
                                FolderId = GetFolder(r, 4),
                            };

                            // The two nested constructors seeded their own
                            // dictionaries; a persisted client owns every row in
                            // the DB, so clear first or the seed would duplicate
                            // (same reasoning as the three sibling loaders).
                            c.Purchases.PaymentDefinitions.Clear();
                            c.Protocols.MarkerPresets.Clear();

                            clients.Add(c);
                            byId[c.Id] = c;
                        }
                    }
                }

                LoadColumnPreferences(conn, byId);
                LoadModulePreferences(conn, byId);

                LoadPaymentDefinitions(conn, byId);
                LoadTreatments(conn, byId);
                LoadSupplierTreatments(conn, byId);
                LoadSupplierIdentities(conn, byId);
                LoadPurchasePreferences(conn, byId);

                LoadClassifications(conn, byId);
                LoadSupplierGrounds(conn, byId);
                LoadProtocolPreferences(conn, byId);

                LoadVatSubstitutions(conn, byId);
            }

            // Re-seed anything that came back empty. Two ways to get here and
            // both want the same answer: manual DB surgery, or a client saved by
            // an older build. The seeds carry no user-owned data, so nothing is
            // lost by putting them back.
            foreach (var c in clients)
            {
                if (c.Purchases.PaymentDefinitions.Count == 0)
                    foreach (var d in PurchasePaymentDefinitions.Seed())
                        c.Purchases.PaymentDefinitions.Add(d);

                if (c.Purchases.Treatments.Count == 0)
                    foreach (var t in PurchaseTreatments.All)
                        c.Purchases.Treatments.Add(new PurchaseTreatmentDefinition(t));

                if (c.Protocols.MarkerPresets.Count == 0)
                    foreach (var p in ProtocolMarkerPresets.Seed())
                        c.Protocols.MarkerPresets.Add(p);

                c.SyncIdentity();
            }

            return clients;
        }

        private static void LoadColumnPreferences(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, ColumnName, IsVisible, OrderIndex
                    FROM ForeignColumnPreferences
                    ORDER BY ClientId, OrderIndex;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.ColumnPreferences.Add(new ColumnPreference(
                            r.GetString(1), r.GetInt32(2) != 0, r.GetInt32(3)));
                    }
                }
            }
        }

        private static void LoadModulePreferences(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, LastExportFolder, OpenFolderAfterExport,
                           EmitPurchases, EmitProtocols, ArchiveOnGenerate
                    FROM ForeignPreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.Preferences = new ForeignPreferences
                        {
                            LastExportFolder      = GetStringOrEmpty(r, 1),
                            OpenFolderAfterExport = r.GetInt32(2) != 0,
                            EmitPurchases         = r.GetInt32(3) != 0,
                            EmitProtocols         = r.GetInt32(4) != 0,
                            ArchiveOnGenerate     = r.GetInt32(5) != 0,
                        };
                    }
                }
            }
        }

        private static void LoadPaymentDefinitions(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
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
                    FROM ForeignPaymentDefinitions
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        var keywords = new List<string>();
                        foreach (var k in GetStringOrEmpty(r, 3).Split(','))
                            if (!string.IsNullOrWhiteSpace(k)) keywords.Add(k.Trim());

                        c.Purchases.PaymentDefinitions.Add(new PurchasePaymentDefinition(
                            GetStringOrEmpty(r, 2), keywords)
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

        // Treatments carry immutable seed-derived output parameters, so only the
        // user-editable overlay is stored and the definition itself is rebuilt
        // from the static seed by LegacyId — verbatim what PurchaseRepository
        // does.
        private static void LoadTreatments(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            var touched = new HashSet<long>();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, LegacyId, Label, IsVisible, IsDefault, R, G, B
                    FROM ForeignTreatmentPreferences
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        long clientId = r.GetInt64(0);
                        if (!byId.TryGetValue(clientId, out c)) continue;

                        var seed = PurchaseTreatments.ById(r.GetInt32(1));
                        if (seed == null) continue; // stale row — removed from the seed

                        // First stored row for this client replaces the ctor's
                        // seed wholesale; the rest append.
                        if (touched.Add(clientId)) c.Purchases.Treatments.Clear();

                        var def = new PurchaseTreatmentDefinition(seed)
                        {
                            Label     = GetStringOrEmpty(r, 2),
                            IsVisible = r.GetInt32(3) != 0,
                            IsDefault = r.GetInt32(4) != 0,
                            R         = r.GetInt32(5),
                            G         = r.GetInt32(6),
                            B         = r.GetInt32(7),
                        };

                        if (string.IsNullOrWhiteSpace(def.Label)) def.Label = seed.Label;

                        c.Purchases.Treatments.Add(def);
                    }
                }
            }
        }

        private static void LoadSupplierTreatments(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierKey, SupplierName, TreatmentId
                    FROM ForeignSupplierTreatments
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.Purchases.SupplierTreatments.Add(new PurchaseSupplierTreatment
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

        private static void LoadSupplierIdentities(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierName, Eik, VatNumber
                    FROM ForeignSupplierIdentities
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.Purchases.SupplierIdentities.Add(new PurchaseSupplierIdentity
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

        private static void LoadPurchasePreferences(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, IncludeQuantities, EqualizeRow2,
                           AccountingDateEqualsDocDate, InferTreatmentFromAmounts,
                           ForeignHeaderOnly, TreatmentLocked
                    FROM ForeignPurchasePreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.Purchases.Preferences = new PurchasePreferences
                        {
                            IncludeQuantities           = r.GetInt32(1) != 0,
                            EqualizeRow2                = r.GetInt32(2) != 0,
                            AccountingDateEqualsDocDate = r.GetInt32(3) != 0,
                            InferTreatmentFromAmounts   = r.GetInt32(4) != 0,
                            ForeignHeaderOnly           = r.GetInt32(5) != 0,
                            TreatmentLocked             = r.GetInt32(6) != 0,
                        };
                    }
                }
            }
        }

        private static void LoadClassifications(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SeedId, Marker,
                           SalesDiaryKey, PurchaseTreatmentId,
                           OperationCode, LedgerNameSales, LedgerNamePurchases,
                           R, G, B
                    FROM ForeignClassifications
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        var preset = new ProtocolMarkerPreset
                        {
                            Id                  = r.GetInt64(0),
                            SeedId              = r.GetInt32(2),
                            Marker              = GetStringOrEmpty(r, 3),
                            SalesDiaryKey       = GetStringOrEmpty(r, 4),
                            PurchaseTreatmentId = r.GetInt32(5),
                            OperationCode       = GetStringOrEmpty(r, 6),
                            LedgerNameSales     = GetStringOrEmpty(r, 7),
                            LedgerNamePurchases = GetStringOrEmpty(r, 8),
                            R                   = r.GetInt32(9),
                            G                   = r.GetInt32(10),
                            B                   = r.GetInt32(11),
                        };

                        // Re-attach the immutable „Потвърдено" trio from the
                        // seed. Not persisted: the seed list is the authority, so
                        // a corrected seed reaches every existing client on the
                        // next load.
                        ProtocolMarkerPresets.ReattachSeed(preset);

                        c.Protocols.MarkerPresets.Add(preset);
                    }
                }
            }
        }

        private static void LoadSupplierGrounds(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierKey, SupplierName, GroundId, CreditRight
                    FROM ForeignSupplierGrounds
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.Protocols.SupplierGrounds.Add(new ProtocolSupplierGround
                        {
                            Id           = r.GetInt64(0),
                            SupplierKey  = GetStringOrEmpty(r, 2),
                            SupplierName = GetStringOrEmpty(r, 3),
                            GroundId     = r.GetInt32(4),
                            CreditRight  = r.GetInt32(5),
                        });
                    }
                }
            }
        }

        private static void LoadProtocolPreferences(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, LastDocumentId, AutoAdvanceNumbering, DocumentTypeCode,
                           TaxDebitAccount, TaxCreditAccount, NoCreditDebitAccount,
                           OperationCode, OperationName, OperationNamePurchases,
                           CommentPrefix, CommentIncludeDate, DefaultVatRate,
                           GroundLocked, ProtocolDateEqualsDocumentDate,
                           AccountingDateEqualsDocumentDate, SkipBulgarianCounterparties,
                           OutputVersion
                    FROM ForeignProtocolPreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.Protocols.Preferences = new ProtocolPreferences
                        {
                            LastDocumentId                   = GetStringOrEmpty(r, 1),
                            AutoAdvanceNumbering             = r.GetInt32(2) != 0,
                            DocumentTypeCode                 = GetStringOrEmpty(r, 3),
                            TaxDebitAccount                  = GetStringOrEmpty(r, 4),
                            TaxCreditAccount                 = GetStringOrEmpty(r, 5),
                            NoCreditDebitAccount             = GetStringOrEmpty(r, 6),
                            OperationCode                    = GetStringOrEmpty(r, 7),
                            OperationName                    = GetStringOrEmpty(r, 8),
                            OperationNamePurchases           = GetStringOrEmpty(r, 9),
                            CommentPrefix                    = GetStringOrEmpty(r, 10),
                            CommentIncludeDate               = r.GetInt32(11) != 0,
                            DefaultVatRate                   = GetDecimal(r, 12, 20m),
                            GroundLocked                     = r.GetInt32(13) != 0,
                            ProtocolDateEqualsDocumentDate   = r.GetInt32(14) != 0,
                            AccountingDateEqualsDocumentDate = r.GetInt32(15) != 0,
                            SkipBulgarianCounterparties      = r.GetInt32(16) != 0,
                            OutputVersion                    = r.GetInt32(17),
                        };
                    }
                }
            }
        }

        private static void LoadVatSubstitutions(NpgsqlConnection conn, Dictionary<long, ForeignClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, Side, VatSearch, VatSubstitute, CounterpartyName
                    FROM ForeignVatSubstitutions
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ForeignClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        var sub = new VatSubstitution
                        {
                            Id               = r.GetInt64(0),
                            VatSearch        = GetStringOrEmpty(r, 3),
                            VatSubstitute    = GetStringOrEmpty(r, 4),
                            CounterpartyName = GetStringOrEmpty(r, 5),
                        };

                        if (GetStringOrEmpty(r, 2) == SideProtocols)
                            c.Protocols.VatSubstitutions.Add(sub);
                        else
                            c.Purchases.VatSubstitutions.Add(sub);
                    }
                }
            }
        }

        // ===== SAVE =====

        public static void Save(ForeignClient client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            EnsureInitialized();

            client.SyncIdentity();

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (client.Id == 0)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO ForeignClients (Name, Bulstat, VatNumber, FolderId)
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
                            UPDATE ForeignClients
                            SET Name = @name, Bulstat = @bulstat,
                                VatNumber = @vat, FolderId = @folder
                            WHERE Id = @id;";
                        BindClient(cmd, client);
                        cmd.Parameters.AddWithValue("@id", client.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                // The nested clients carry the parent's id so a future direct
                // query reads naturally; nothing else depends on it.
                client.SyncIdentity();

                SaveColumnPreferences(conn, tx, client);
                SaveModulePreferences(conn, tx, client);
                SavePaymentDefinitions(conn, tx, client);
                SaveTreatments(conn, tx, client);
                SaveSupplierTreatments(conn, tx, client);
                SaveSupplierIdentities(conn, tx, client);
                SavePurchasePreferences(conn, tx, client);
                SaveClassifications(conn, tx, client);
                SaveSupplierGrounds(conn, tx, client);
                SaveProtocolPreferences(conn, tx, client);
                SaveVatSubstitutions(conn, tx, client);

                tx.Commit();
            }
        }

        private static void SaveColumnPreferences(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignColumnPreferences", client.Id);
            if (client.ColumnPreferences == null) return;

            foreach (var pref in client.ColumnPreferences)
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignColumnPreferences (ClientId, ColumnName, IsVisible, OrderIndex)
                        VALUES (@cid, @name, @vis, @idx);";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@name", pref.ColumnName ?? "");
                    cmd.Parameters.AddWithValue("@vis", pref.IsVisible ? 1 : 0);
                    cmd.Parameters.AddWithValue("@idx", pref.OrderIndex);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        private static void SaveModulePreferences(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            var p = client.Preferences ?? new ForeignPreferences();

            Wipe(conn, tx, "ForeignPreferences", client.Id);

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
                    INSERT INTO ForeignPreferences
                        (ClientId, LastExportFolder, OpenFolderAfterExport,
                         EmitPurchases, EmitProtocols, ArchiveOnGenerate)
                    VALUES (@cid, @folder, @open, @ep, @er, @arch);";
                cmd.Parameters.AddWithValue("@cid", client.Id);
                cmd.Parameters.AddWithValue("@folder", p.LastExportFolder ?? "");
                cmd.Parameters.AddWithValue("@open", p.OpenFolderAfterExport ? 1 : 0);
                cmd.Parameters.AddWithValue("@ep", p.EmitPurchases ? 1 : 0);
                cmd.Parameters.AddWithValue("@er", p.EmitProtocols ? 1 : 0);
                cmd.Parameters.AddWithValue("@arch", p.ArchiveOnGenerate ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
        }

        private static void SavePaymentDefinitions(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignPaymentDefinitions", client.Id);
            if (client.Purchases == null || client.Purchases.PaymentDefinitions == null) return;

            foreach (var d in client.Purchases.PaymentDefinitions)
            {
                if (d == null || string.IsNullOrWhiteSpace(d.Name)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignPaymentDefinitions
                            (ClientId, Name, Keywords, ExactMatch,
                             ExpenseAccount, ExpenseSubAccount,
                             PayableAccount, PayableSubAccount,
                             CashAccount, CashSubAccount, HasSecondStatement,
                             MainOperationCode, MainOperationName,
                             CashOperationCode, CashOperationName)
                        VALUES (@cid, @name, @kw, @exact,
                                @ea, @eas, @pa, @pas,
                                @ca, @cas, @hss,
                                @moc, @mon, @coc, @con) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@name", d.Name ?? "");
                    cmd.Parameters.AddWithValue("@kw", string.Join(",", d.Keywords ?? new List<string>()));
                    cmd.Parameters.AddWithValue("@exact", d.ExactMatch ? 1 : 0);
                    cmd.Parameters.AddWithValue("@ea", d.ExpenseAccount ?? "");
                    cmd.Parameters.AddWithValue("@eas", d.ExpenseSubAccount ?? "");
                    cmd.Parameters.AddWithValue("@pa", d.PayableAccount ?? "");
                    cmd.Parameters.AddWithValue("@pas", d.PayableSubAccount ?? "");
                    cmd.Parameters.AddWithValue("@ca", d.CashAccount ?? "");
                    cmd.Parameters.AddWithValue("@cas", d.CashSubAccount ?? "");
                    cmd.Parameters.AddWithValue("@hss", d.HasSecondStatement ? 1 : 0);
                    cmd.Parameters.AddWithValue("@moc", d.MainOperationCode ?? "");
                    cmd.Parameters.AddWithValue("@mon", d.MainOperationName ?? "");
                    cmd.Parameters.AddWithValue("@coc", d.CashOperationCode ?? "");
                    cmd.Parameters.AddWithValue("@con", d.CashOperationName ?? "");
                    d.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        private static void SaveTreatments(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignTreatmentPreferences", client.Id);
            if (client.Purchases == null || client.Purchases.Treatments == null) return;

            foreach (var t in client.Purchases.Treatments)
            {
                if (t == null) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignTreatmentPreferences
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

        private static void SaveSupplierTreatments(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignSupplierTreatments", client.Id);
            if (client.Purchases == null || client.Purchases.SupplierTreatments == null) return;

            foreach (var s in client.Purchases.SupplierTreatments)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.SupplierKey)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignSupplierTreatments
                            (ClientId, SupplierKey, SupplierName, TreatmentId)
                        VALUES (@cid, @key, @name, @tid) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@key", s.SupplierKey ?? "");
                    cmd.Parameters.AddWithValue("@name", s.SupplierName ?? "");
                    cmd.Parameters.AddWithValue("@tid", s.TreatmentId);
                    s.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        private static void SaveSupplierIdentities(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignSupplierIdentities", client.Id);
            if (client.Purchases == null || client.Purchases.SupplierIdentities == null) return;

            foreach (var s in client.Purchases.SupplierIdentities)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.SupplierName)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignSupplierIdentities
                            (ClientId, SupplierName, Eik, VatNumber)
                        VALUES (@cid, @name, @eik, @vat) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@name", s.SupplierName ?? "");
                    cmd.Parameters.AddWithValue("@eik", s.Eik ?? "");
                    cmd.Parameters.AddWithValue("@vat", s.VatNumber ?? "");
                    s.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        private static void SavePurchasePreferences(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            var p = (client.Purchases != null ? client.Purchases.Preferences : null) ?? new PurchasePreferences();

            Wipe(conn, tx, "ForeignPurchasePreferences", client.Id);

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
                    INSERT INTO ForeignPurchasePreferences
                        (ClientId, IncludeQuantities, EqualizeRow2,
                         AccountingDateEqualsDocDate, InferTreatmentFromAmounts,
                         ForeignHeaderOnly, TreatmentLocked)
                    VALUES (@cid, @iq, @eq, @ad, @inf, @fho, @tl);";
                cmd.Parameters.AddWithValue("@cid", client.Id);
                cmd.Parameters.AddWithValue("@iq", p.IncludeQuantities ? 1 : 0);
                cmd.Parameters.AddWithValue("@eq", p.EqualizeRow2 ? 1 : 0);
                cmd.Parameters.AddWithValue("@ad", p.AccountingDateEqualsDocDate ? 1 : 0);
                cmd.Parameters.AddWithValue("@inf", p.InferTreatmentFromAmounts ? 1 : 0);
                cmd.Parameters.AddWithValue("@fho", p.ForeignHeaderOnly ? 1 : 0);
                cmd.Parameters.AddWithValue("@tl", p.TreatmentLocked ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
        }

        private static void SaveClassifications(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignClassifications", client.Id);
            if (client.Protocols == null || client.Protocols.MarkerPresets == null) return;

            foreach (var e in client.Protocols.MarkerPresets)
            {
                // A row with no marker can never be matched — the marker IS the
                // lookup key. That is also what the DataGridView's new-row
                // placeholder leaves behind, so it is dropped rather than
                // persisted as clutter. Same call the protocols repository makes.
                if (e == null || string.IsNullOrWhiteSpace(e.Marker)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignClassifications
                            (ClientId, SeedId, Marker, SalesDiaryKey, PurchaseTreatmentId,
                             OperationCode, LedgerNameSales, LedgerNamePurchases, R, G, B)
                        VALUES (@cid, @seed, @m, @sk, @pt, @oc, @lns, @lnp, @r, @g, @b) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@seed", e.SeedId);
                    cmd.Parameters.AddWithValue("@m", e.Marker ?? "");
                    cmd.Parameters.AddWithValue("@sk", e.SalesDiaryKey ?? "");
                    cmd.Parameters.AddWithValue("@pt", e.PurchaseTreatmentId);
                    cmd.Parameters.AddWithValue("@oc", e.OperationCode ?? "");
                    cmd.Parameters.AddWithValue("@lns", e.LedgerNameSales ?? "");
                    cmd.Parameters.AddWithValue("@lnp", e.LedgerNamePurchases ?? "");
                    cmd.Parameters.AddWithValue("@r", e.R);
                    cmd.Parameters.AddWithValue("@g", e.G);
                    cmd.Parameters.AddWithValue("@b", e.B);
                    e.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        private static void SaveSupplierGrounds(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignSupplierGrounds", client.Id);
            if (client.Protocols == null || client.Protocols.SupplierGrounds == null) return;

            foreach (var g in client.Protocols.SupplierGrounds)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.SupplierKey)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignSupplierGrounds
                            (ClientId, SupplierKey, SupplierName, GroundId, CreditRight)
                        VALUES (@cid, @key, @name, @gid, @cr) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@key", g.SupplierKey ?? "");
                    cmd.Parameters.AddWithValue("@name", g.SupplierName ?? "");
                    cmd.Parameters.AddWithValue("@gid", g.GroundId);
                    cmd.Parameters.AddWithValue("@cr", g.CreditRight);
                    g.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        private static void SaveProtocolPreferences(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            var p = (client.Protocols != null ? client.Protocols.Preferences : null) ?? new ProtocolPreferences();

            Wipe(conn, tx, "ForeignProtocolPreferences", client.Id);

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = @"
                    INSERT INTO ForeignProtocolPreferences
                        (ClientId, LastDocumentId, AutoAdvanceNumbering, DocumentTypeCode,
                         TaxDebitAccount, TaxCreditAccount, NoCreditDebitAccount,
                         OperationCode, OperationName, OperationNamePurchases,
                         CommentPrefix, CommentIncludeDate, DefaultVatRate,
                         GroundLocked, ProtocolDateEqualsDocumentDate,
                         AccountingDateEqualsDocumentDate, SkipBulgarianCounterparties,
                         OutputVersion)
                    VALUES (@cid, @last, @auto, @doc,
                            @td, @tc, @ncd,
                            @oc, @on, @onp,
                            @cp, @cid2, @rate,
                            @lock, @pdd, @add, @skip, @ver);";
                cmd.Parameters.AddWithValue("@cid", client.Id);
                cmd.Parameters.AddWithValue("@last", p.LastDocumentId ?? "");
                cmd.Parameters.AddWithValue("@auto", p.AutoAdvanceNumbering ? 1 : 0);
                cmd.Parameters.AddWithValue("@doc", p.DocumentTypeCode ?? "9");
                cmd.Parameters.AddWithValue("@td", p.TaxDebitAccount ?? "");
                cmd.Parameters.AddWithValue("@tc", p.TaxCreditAccount ?? "");
                cmd.Parameters.AddWithValue("@ncd", p.NoCreditDebitAccount ?? "");
                cmd.Parameters.AddWithValue("@oc", p.OperationCode ?? "");
                cmd.Parameters.AddWithValue("@on", p.OperationName ?? "");
                cmd.Parameters.AddWithValue("@onp", p.OperationNamePurchases ?? "");
                cmd.Parameters.AddWithValue("@cp", p.CommentPrefix ?? "");
                cmd.Parameters.AddWithValue("@cid2", p.CommentIncludeDate ? 1 : 0);
                cmd.Parameters.AddWithValue("@rate", (double)p.DefaultVatRate);
                cmd.Parameters.AddWithValue("@lock", p.GroundLocked ? 1 : 0);
                cmd.Parameters.AddWithValue("@pdd", p.ProtocolDateEqualsDocumentDate ? 1 : 0);
                cmd.Parameters.AddWithValue("@add", p.AccountingDateEqualsDocumentDate ? 1 : 0);
                cmd.Parameters.AddWithValue("@skip", p.SkipBulgarianCounterparties ? 1 : 0);
                cmd.Parameters.AddWithValue("@ver", p.OutputVersion);
                cmd.ExecuteNonQuery();
            }
        }

        private static void SaveVatSubstitutions(NpgsqlConnection conn, NpgsqlTransaction tx, ForeignClient client)
        {
            Wipe(conn, tx, "ForeignVatSubstitutions", client.Id);

            InsertVatSide(conn, tx, client, SidePurchases,
                client.Purchases == null ? null : client.Purchases.VatSubstitutions);
            InsertVatSide(conn, tx, client, SideProtocols,
                client.Protocols == null ? null : client.Protocols.VatSubstitutions);
        }

        private static void InsertVatSide(NpgsqlConnection conn, NpgsqlTransaction tx,
                                          ForeignClient client, string side,
                                          System.Collections.Generic.IEnumerable<VatSubstitution> list)
        {
            if (list == null) return;

            foreach (var v in list)
            {
                if (v == null || string.IsNullOrWhiteSpace(v.VatSearch)) continue;

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignVatSubstitutions
                            (ClientId, Side, VatSearch, VatSubstitute, CounterpartyName)
                        VALUES (@cid, @side, @search, @sub, @name) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@side", side);
                    cmd.Parameters.AddWithValue("@search", v.VatSearch ?? "");
                    cmd.Parameters.AddWithValue("@sub", v.VatSubstitute ?? "");
                    cmd.Parameters.AddWithValue("@name", v.CounterpartyName ?? "");
                    v.Id = (long)cmd.ExecuteScalar();
                }
            }
        }

        // ===== DELETE (client) =====

        public static void Delete(ForeignClient client)
        {
            if (client == null || client.Id == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // Every child table's FK is ON DELETE CASCADE — including the
                // export archive, so deleting a client takes its history with
                // it. That is why the settings form gates this behind the
                // lock-toggle convention and says so.
                cmd.CommandText = "DELETE FROM ForeignClients WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", client.Id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== „КОПИРАЙ НАСТРОЙКИТЕ ОТ…" =====
        //
        // Reads the purchases and protocols client lists so the Add dialog can
        // offer them as a starting point.
        //
        // ===== Why not PurchaseAppState.EnsureLoaded() =====
        // Because that would BREAK the safety contract. EnsureLoaded calls
        // PurchaseRepository.Initialize() (creating that module's tables) and,
        // on an empty list, SAVES a demo client — so merely opening this
        // module's Add dialog would materialise the purchases module for a user
        // who has never touched it.
        //
        // So this checks whether the table exists first and returns an empty
        // list if it does not. A user who has never opened the purchases module
        // simply has nothing to copy from, which is the truth.
        //
        // Only Name / Id are read here — enough to populate the picker. The full
        // client is loaded through the other repository's own LoadAll only once
        // the user actually picks one, and only then (see LoadPurchaseSource /
        // LoadProtocolSource), still read-only.
        public static List<CopySource> LoadPurchaseCopySources()
        {
            return LoadCopySources("PurchaseClients");
        }

        public static List<CopySource> LoadProtocolCopySources()
        {
            return LoadCopySources("ProtocolClients");
        }

        private static List<CopySource> LoadCopySources(string table)
        {
            EnsureInitialized();

            var list = new List<CopySource>();

            using (var conn = Open())
            {
                if (!TableExists(conn, table)) return list;

                using (var cmd = conn.CreateCommand())
                {
                    // `table` is never user input — the two call sites above pass
                    // a literal.
                    cmd.CommandText = "SELECT Id, Name FROM " + table + " ORDER BY Name;";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                            list.Add(new CopySource { Id = r.GetInt64(0), Name = GetStringOrEmpty(r, 1) });
                }
            }

            return list;
        }

        // Loads ONE purchases client in full, for the copy. Goes through
        // PurchaseRepository (read path only) rather than duplicating its
        // loader, and is called only after LoadPurchaseCopySources has confirmed
        // the module exists — so Initialize() there finds its tables already
        // present and creates nothing.
        public static PurchaseClient LoadPurchaseSource(long id)
        {
            foreach (var c in PurchaseRepository.LoadAll())
                if (c.Id == id) return c;
            return null;
        }

        public static ProtocolClient LoadProtocolSource(long id)
        {
            foreach (var c in ProtocolRepository.LoadAll())
                if (c.Id == id) return c;
            return null;
        }

        public class CopySource
        {
            public long Id { get; set; }
            public string Name { get; set; }
            public override string ToString() { return Name ?? ""; }
        }

        private static bool TableExists(NpgsqlConnection conn, string name)
        {
            return Db.TableExists(conn, null, name);
        }

        // ===== АРХИВ =====

        public static void SaveBatch(ForeignExportBatch batch)
        {
            if (batch == null) throw new ArgumentNullException(nameof(batch));
            EnsureInitialized();

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ForeignExports
                            (ClientId, ClientName, ClientBulstat, ClientVat,
                             CreatedAt, PeriodFrom, PeriodTo,
                             PurchaseFileName, PurchaseFilePath,
                             ProtocolFileName, ProtocolFilePath,
                             PurchaseContent, ProtocolContent,
                             DocumentCount, ProtocolCount, BulgarianCount,
                             TotalBase, TotalTax, Note)
                        VALUES (@cid, @cname, @cb, @cv,
                                @created, @pfrom, @pto,
                                @pfn, @pfp, @rfn, @rfp,
                                @pc, @rc,
                                @dc, @prc, @bc,
                                @tb, @tt, @note) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", batch.ClientId);
                    cmd.Parameters.AddWithValue("@cname", batch.ClientName ?? "");
                    cmd.Parameters.AddWithValue("@cb", batch.ClientBulstat ?? "");
                    cmd.Parameters.AddWithValue("@cv", batch.ClientVat ?? "");
                    cmd.Parameters.AddWithValue("@created", Stamp(batch.CreatedAt));
                    cmd.Parameters.AddWithValue("@pfrom", Day(batch.PeriodFrom));
                    cmd.Parameters.AddWithValue("@pto", Day(batch.PeriodTo));
                    cmd.Parameters.AddWithValue("@pfn", batch.PurchaseFileName ?? "");
                    cmd.Parameters.AddWithValue("@pfp", batch.PurchaseFilePath ?? "");
                    cmd.Parameters.AddWithValue("@rfn", batch.ProtocolFileName ?? "");
                    cmd.Parameters.AddWithValue("@rfp", batch.ProtocolFilePath ?? "");
                    cmd.Parameters.AddWithValue("@pc", batch.PurchaseContent ?? "");
                    cmd.Parameters.AddWithValue("@rc", batch.ProtocolContent ?? "");
                    cmd.Parameters.AddWithValue("@dc", batch.DocumentCount);
                    cmd.Parameters.AddWithValue("@prc", batch.ProtocolCount);
                    cmd.Parameters.AddWithValue("@bc", batch.BulgarianCount);
                    cmd.Parameters.AddWithValue("@tb", (double)batch.TotalBase);
                    cmd.Parameters.AddWithValue("@tt", (double)batch.TotalTax);
                    cmd.Parameters.AddWithValue("@note", batch.Note ?? "");
                    batch.Id = (long)cmd.ExecuteScalar();
                }

                foreach (var p in batch.Protocols)
                {
                    p.BatchId = batch.Id;

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO ForeignExportProtocols
                                (BatchId, Seq, ProtocolNo, ProtocolDate, AccountingDate, FolderId,
                                 SupplierName, SupplierVat, SupplierEik,
                                 DocumentNo, DocumentDate, DocumentTypeName,
                                 SourceNet, SourceTax, SourceTotal,
                                 VatRate, AmountBase, AmountTax,
                                 Marker, GroundLabel, GroundBasis, ProdColumns, CreditRight,
                                 OperationCode, OperationNameSales, OperationNamePurchases, Comment)
                            VALUES (@bid, @seq, @no, @pd, @ad, @folder,
                                    @sn, @sv, @se,
                                    @dn, @dd, @dt,
                                    @srn, @srt, @srg,
                                    @rate, @base, @tax,
                                    @marker, @gl, @gb, @pcols, @cr,
                                    @oc, @ons, @onp, @comment) RETURNING Id;";
                        cmd.Parameters.AddWithValue("@bid", batch.Id);
                        cmd.Parameters.AddWithValue("@seq", p.Seq);
                        cmd.Parameters.AddWithValue("@no", p.ProtocolNo ?? "");
                        cmd.Parameters.AddWithValue("@pd", Day(p.ProtocolDate));
                        cmd.Parameters.AddWithValue("@ad", Day(p.AccountingDate));
                        cmd.Parameters.AddWithValue("@folder", (double)p.FolderId);
                        cmd.Parameters.AddWithValue("@sn", p.SupplierName ?? "");
                        cmd.Parameters.AddWithValue("@sv", p.SupplierVat ?? "");
                        cmd.Parameters.AddWithValue("@se", p.SupplierEik ?? "");
                        cmd.Parameters.AddWithValue("@dn", p.DocumentNo ?? "");
                        cmd.Parameters.AddWithValue("@dd", Day(p.DocumentDate));
                        cmd.Parameters.AddWithValue("@dt", p.DocumentTypeName ?? "");
                        cmd.Parameters.AddWithValue("@srn", Money(p.SourceNet));
                        cmd.Parameters.AddWithValue("@srt", Money(p.SourceTax));
                        cmd.Parameters.AddWithValue("@srg", Money(p.SourceTotal));
                        cmd.Parameters.AddWithValue("@rate", (double)p.VatRate);
                        cmd.Parameters.AddWithValue("@base", (double)p.AmountBase);
                        cmd.Parameters.AddWithValue("@tax", (double)p.AmountTax);
                        cmd.Parameters.AddWithValue("@marker", p.Marker ?? "");
                        cmd.Parameters.AddWithValue("@gl", p.GroundLabel ?? "");
                        cmd.Parameters.AddWithValue("@gb", p.GroundBasis ?? "");
                        cmd.Parameters.AddWithValue("@pcols", p.ProdColumns ?? "");
                        cmd.Parameters.AddWithValue("@cr", p.CreditRight ?? "");
                        cmd.Parameters.AddWithValue("@oc", p.OperationCode ?? "");
                        cmd.Parameters.AddWithValue("@ons", p.OperationNameSales ?? "");
                        cmd.Parameters.AddWithValue("@onp", p.OperationNamePurchases ?? "");
                        cmd.Parameters.AddWithValue("@comment", p.Comment ?? "");
                        p.Id = (long)cmd.ExecuteScalar();
                    }
                }

                foreach (var d in batch.Documents)
                {
                    d.BatchId = batch.Id;

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            INSERT INTO ForeignExportDocuments
                                (BatchId, Seq, DocTypeStr, DocumentTypeName, DocumentTypeCode,
                                 DocID, DocDate, AccountingDate, TaxPeriod,
                                 SupplierName, SupplierEik, SupplierVat,
                                 IsBulgarian, ProtocolNo,
                                 AmountNet, AmountTax, AmountTotal, Quantity,
                                 TreatmentLabel,
                                 ExpenseAccount, ExpenseSubAccount,
                                 PayableAccount, PayableSubAccount,
                                 CashAccount, CashSubAccount, HasSecondStatement,
                                 MainOperationCode, MainOperationName,
                                 CashOperationCode, CashOperationName,
                                 FolderId, Comment)
                            VALUES (@bid, @seq, @dts, @dtn, @dtc,
                                    @did, @dd, @ad, @tp,
                                    @sn, @se, @sv,
                                    @bg, @pno,
                                    @net, @tax, @total, @qty,
                                    @treat,
                                    @ea, @eas, @pa, @pas,
                                    @ca, @cas, @hss,
                                    @moc, @mon, @coc, @con,
                                    @folder, @comment) RETURNING Id;";
                        cmd.Parameters.AddWithValue("@bid", batch.Id);
                        cmd.Parameters.AddWithValue("@seq", d.Seq);
                        cmd.Parameters.AddWithValue("@dts", d.DocTypeStr ?? "");
                        cmd.Parameters.AddWithValue("@dtn", d.DocumentTypeName ?? "");
                        cmd.Parameters.AddWithValue("@dtc", d.DocumentTypeCode);
                        cmd.Parameters.AddWithValue("@did", d.DocID ?? "");
                        cmd.Parameters.AddWithValue("@dd", Day(d.DocDate));
                        cmd.Parameters.AddWithValue("@ad", Day(d.AccountingDate));
                        cmd.Parameters.AddWithValue("@tp", d.TaxPeriod ?? "");
                        cmd.Parameters.AddWithValue("@sn", d.SupplierName ?? "");
                        cmd.Parameters.AddWithValue("@se", d.SupplierEik ?? "");
                        cmd.Parameters.AddWithValue("@sv", d.SupplierVat ?? "");
                        cmd.Parameters.AddWithValue("@bg", d.IsBulgarian ? 1 : 0);
                        cmd.Parameters.AddWithValue("@pno", d.ProtocolNo ?? "");
                        cmd.Parameters.AddWithValue("@net", Money(d.AmountNet));
                        cmd.Parameters.AddWithValue("@tax", Money(d.AmountTax));
                        cmd.Parameters.AddWithValue("@total", Money(d.AmountTotal));
                        cmd.Parameters.AddWithValue("@qty", Money(d.Quantity));
                        cmd.Parameters.AddWithValue("@treat", d.TreatmentLabel ?? "");
                        cmd.Parameters.AddWithValue("@ea", d.ExpenseAccount ?? "");
                        cmd.Parameters.AddWithValue("@eas", d.ExpenseSubAccount ?? "");
                        cmd.Parameters.AddWithValue("@pa", d.PayableAccount ?? "");
                        cmd.Parameters.AddWithValue("@pas", d.PayableSubAccount ?? "");
                        cmd.Parameters.AddWithValue("@ca", d.CashAccount ?? "");
                        cmd.Parameters.AddWithValue("@cas", d.CashSubAccount ?? "");
                        cmd.Parameters.AddWithValue("@hss", d.HasSecondStatement ? 1 : 0);
                        cmd.Parameters.AddWithValue("@moc", d.MainOperationCode ?? "");
                        cmd.Parameters.AddWithValue("@mon", d.MainOperationName ?? "");
                        cmd.Parameters.AddWithValue("@coc", d.CashOperationCode ?? "");
                        cmd.Parameters.AddWithValue("@con", d.CashOperationName ?? "");
                        cmd.Parameters.AddWithValue("@folder", (double)d.FolderId);
                        cmd.Parameters.AddWithValue("@comment", d.Comment ?? "");
                        d.Id = (long)cmd.ExecuteScalar();
                    }
                }

                tx.Commit();
            }
        }

        // Batch headers only — the two child lists are loaded on demand, so the
        // archive list stays fast with hundreds of exports and does not drag the
        // stored file contents into memory.
        //
        // `clientId` 0 = every client.
        public static List<ForeignExportBatch> LoadBatches(long clientId)
        {
            EnsureInitialized();

            var list = new List<ForeignExportBatch>();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, ClientName, ClientBulstat, ClientVat,
                           CreatedAt, PeriodFrom, PeriodTo,
                           PurchaseFileName, PurchaseFilePath,
                           ProtocolFileName, ProtocolFilePath,
                           DocumentCount, ProtocolCount, BulgarianCount,
                           TotalBase, TotalTax, Note
                    FROM ForeignExports
                    WHERE (@cid = 0 OR ClientId = @cid)
                    ORDER BY CreatedAt DESC, Id DESC;";
                cmd.Parameters.AddWithValue("@cid", clientId);

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new ForeignExportBatch
                        {
                            Id               = r.GetInt64(0),
                            ClientId         = r.GetInt64(1),
                            ClientName       = GetStringOrEmpty(r, 2),
                            ClientBulstat    = GetStringOrEmpty(r, 3),
                            ClientVat        = GetStringOrEmpty(r, 4),
                            CreatedAt        = ParseStamp(GetStringOrEmpty(r, 5)),
                            PeriodFrom       = ParseDay(GetStringOrEmpty(r, 6)),
                            PeriodTo         = ParseDay(GetStringOrEmpty(r, 7)),
                            PurchaseFileName = GetStringOrEmpty(r, 8),
                            PurchaseFilePath = GetStringOrEmpty(r, 9),
                            ProtocolFileName = GetStringOrEmpty(r, 10),
                            ProtocolFilePath = GetStringOrEmpty(r, 11),
                            DocumentCount    = r.GetInt32(12),
                            ProtocolCount    = r.GetInt32(13),
                            BulgarianCount   = r.GetInt32(14),
                            TotalBase        = GetDecimal(r, 15, 0m),
                            TotalTax         = GetDecimal(r, 16, 0m),
                            Note             = GetStringOrEmpty(r, 17),
                        });
                    }
                }
            }

            return list;
        }

        // Fills the two child lists and the stored file contents on an already
        // loaded header.
        public static void LoadBatchDetails(ForeignExportBatch batch)
        {
            if (batch == null || batch.Id == 0) return;
            EnsureInitialized();

            batch.Protocols = new List<ForeignExportProtocol>();
            batch.Documents = new List<ForeignExportDocument>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText =
                        "SELECT PurchaseContent, ProtocolContent FROM ForeignExports WHERE Id = @id;";
                    cmd.Parameters.AddWithValue("@id", batch.Id);
                    using (var r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            batch.PurchaseContent = GetStringOrEmpty(r, 0);
                            batch.ProtocolContent = GetStringOrEmpty(r, 1);
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Seq, ProtocolNo, ProtocolDate, AccountingDate, FolderId,
                               SupplierName, SupplierVat, SupplierEik,
                               DocumentNo, DocumentDate, DocumentTypeName,
                               SourceNet, SourceTax, SourceTotal,
                               VatRate, AmountBase, AmountTax,
                               Marker, GroundLabel, GroundBasis, ProdColumns, CreditRight,
                               OperationCode, OperationNameSales, OperationNamePurchases, Comment
                        FROM ForeignExportProtocols
                        WHERE BatchId = @bid
                        ORDER BY Seq, Id;";
                    cmd.Parameters.AddWithValue("@bid", batch.Id);

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            batch.Protocols.Add(new ForeignExportProtocol
                            {
                                Id                     = r.GetInt64(0),
                                BatchId                = batch.Id,
                                Seq                    = r.GetInt32(1),
                                ProtocolNo             = GetStringOrEmpty(r, 2),
                                ProtocolDate           = ParseDay(GetStringOrEmpty(r, 3)),
                                AccountingDate         = ParseDay(GetStringOrEmpty(r, 4)),
                                FolderId               = GetFolder(r, 5),
                                SupplierName           = GetStringOrEmpty(r, 6),
                                SupplierVat            = GetStringOrEmpty(r, 7),
                                SupplierEik            = GetStringOrEmpty(r, 8),
                                DocumentNo             = GetStringOrEmpty(r, 9),
                                DocumentDate           = ParseDay(GetStringOrEmpty(r, 10)),
                                DocumentTypeName       = GetStringOrEmpty(r, 11),
                                SourceNet              = GetNullableDecimal(r, 12),
                                SourceTax              = GetNullableDecimal(r, 13),
                                SourceTotal            = GetNullableDecimal(r, 14),
                                VatRate                = GetDecimal(r, 15, 0m),
                                AmountBase             = GetDecimal(r, 16, 0m),
                                AmountTax              = GetDecimal(r, 17, 0m),
                                Marker                 = GetStringOrEmpty(r, 18),
                                GroundLabel            = GetStringOrEmpty(r, 19),
                                GroundBasis            = GetStringOrEmpty(r, 20),
                                ProdColumns            = GetStringOrEmpty(r, 21),
                                CreditRight            = GetStringOrEmpty(r, 22),
                                OperationCode          = GetStringOrEmpty(r, 23),
                                OperationNameSales     = GetStringOrEmpty(r, 24),
                                OperationNamePurchases = GetStringOrEmpty(r, 25),
                                Comment                = GetStringOrEmpty(r, 26),
                            });
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Seq, DocTypeStr, DocumentTypeName, DocumentTypeCode,
                               DocID, DocDate, AccountingDate, TaxPeriod,
                               SupplierName, SupplierEik, SupplierVat,
                               IsBulgarian, ProtocolNo,
                               AmountNet, AmountTax, AmountTotal, Quantity,
                               TreatmentLabel,
                               ExpenseAccount, ExpenseSubAccount,
                               PayableAccount, PayableSubAccount,
                               CashAccount, CashSubAccount, HasSecondStatement,
                               MainOperationCode, MainOperationName,
                               CashOperationCode, CashOperationName,
                               FolderId, Comment
                        FROM ForeignExportDocuments
                        WHERE BatchId = @bid
                        ORDER BY Seq, Id;";
                    cmd.Parameters.AddWithValue("@bid", batch.Id);

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            batch.Documents.Add(new ForeignExportDocument
                            {
                                Id                 = r.GetInt64(0),
                                BatchId            = batch.Id,
                                Seq                = r.GetInt32(1),
                                DocTypeStr         = GetStringOrEmpty(r, 2),
                                DocumentTypeName   = GetStringOrEmpty(r, 3),
                                DocumentTypeCode   = r.GetInt32(4),
                                DocID              = GetStringOrEmpty(r, 5),
                                DocDate            = ParseDay(GetStringOrEmpty(r, 6)),
                                AccountingDate     = ParseDay(GetStringOrEmpty(r, 7)),
                                TaxPeriod          = GetStringOrEmpty(r, 8),
                                SupplierName       = GetStringOrEmpty(r, 9),
                                SupplierEik        = GetStringOrEmpty(r, 10),
                                SupplierVat        = GetStringOrEmpty(r, 11),
                                IsBulgarian        = r.GetInt32(12) != 0,
                                ProtocolNo         = GetStringOrEmpty(r, 13),
                                AmountNet          = GetNullableDecimal(r, 14),
                                AmountTax          = GetNullableDecimal(r, 15),
                                AmountTotal        = GetNullableDecimal(r, 16),
                                Quantity           = GetNullableDecimal(r, 17),
                                TreatmentLabel     = GetStringOrEmpty(r, 18),
                                ExpenseAccount     = GetStringOrEmpty(r, 19),
                                ExpenseSubAccount  = GetStringOrEmpty(r, 20),
                                PayableAccount     = GetStringOrEmpty(r, 21),
                                PayableSubAccount  = GetStringOrEmpty(r, 22),
                                CashAccount        = GetStringOrEmpty(r, 23),
                                CashSubAccount     = GetStringOrEmpty(r, 24),
                                HasSecondStatement = r.GetInt32(25) != 0,
                                MainOperationCode  = GetStringOrEmpty(r, 26),
                                MainOperationName  = GetStringOrEmpty(r, 27),
                                CashOperationCode  = GetStringOrEmpty(r, 28),
                                CashOperationName  = GetStringOrEmpty(r, 29),
                                FolderId           = GetFolder(r, 30),
                                Comment            = GetStringOrEmpty(r, 31),
                            });
                        }
                    }
                }
            }
        }

        public static void UpdateBatchNote(long batchId, string note)
        {
            if (batchId == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE ForeignExports SET Note = @note WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@note", note ?? "");
                cmd.Parameters.AddWithValue("@id", batchId);
                cmd.ExecuteNonQuery();
            }
        }

        public static void DeleteBatch(long batchId)
        {
            if (batchId == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // The two child tables cascade.
                cmd.CommandText = "DELETE FROM ForeignExports WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", batchId);
                cmd.ExecuteNonQuery();
            }
        }

        // `clientId` 0 = every client's archive. The caller is responsible for
        // the confirmation; this just does what it is told.
        public static int DeleteAllBatches(long clientId)
        {
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM ForeignExports WHERE (@cid = 0 OR ClientId = @cid);";
                cmd.Parameters.AddWithValue("@cid", clientId);
                return cmd.ExecuteNonQuery();
            }
        }

        // ===== TEMPLATES =====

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
                        FROM ForeignImportTemplates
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
                                DateOrder     = GetStringOrEmpty(r, 3),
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
                        FROM ForeignImportTemplateMappings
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
                                SourceColumnIndex = r.GetInt32(4),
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
                            INSERT INTO ForeignImportTemplates (Name, TitleRowIndex, DateOrder)
                            VALUES (@name, @title, @order) RETURNING Id;";
                        cmd.Parameters.AddWithValue("@name", template.Name ?? "");
                        cmd.Parameters.AddWithValue("@title", template.TitleRowIndex);
                        cmd.Parameters.AddWithValue("@order", template.DateOrder ?? "");
                        template.Id = (long)cmd.ExecuteScalar();
                    }
                }
                else
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"
                            UPDATE ForeignImportTemplates
                            SET Name = @name, TitleRowIndex = @title, DateOrder = @order
                            WHERE Id = @id;";
                        cmd.Parameters.AddWithValue("@name", template.Name ?? "");
                        cmd.Parameters.AddWithValue("@title", template.TitleRowIndex);
                        cmd.Parameters.AddWithValue("@order", template.DateOrder ?? "");
                        cmd.Parameters.AddWithValue("@id", template.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM ForeignImportTemplateMappings WHERE TemplateId = @tid;";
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
                                INSERT INTO ForeignImportTemplateMappings
                                    (TemplateId, TargetField, SourceHeader, SourceColumnIndex)
                                VALUES (@tid, @field, @header, @idx);";
                            cmd.Parameters.AddWithValue("@tid", template.Id);
                            cmd.Parameters.AddWithValue("@field", m.TargetField ?? "");
                            cmd.Parameters.AddWithValue("@header", m.SourceHeader ?? "");
                            cmd.Parameters.AddWithValue("@idx", m.SourceColumnIndex);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                tx.Commit();
            }
        }

        public static void DeleteTemplate(long id)
        {
            if (id == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM ForeignImportTemplates WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== helpers =====

        private static NpgsqlConnection Open()
        {
            return Db.Open();
        }

        private static void BindClient(NpgsqlCommand cmd, ForeignClient client)
        {
            cmd.Parameters.AddWithValue("@name", client.Name ?? "");
            cmd.Parameters.AddWithValue("@bulstat", client.Bulstat ?? "");
            cmd.Parameters.AddWithValue("@vat", client.VatNumber ?? "");
            // Bound as a double so SQLite stores a fractional folder as REAL and
            // lets INTEGER affinity keep whole folders as INTEGER — same trick
            // and same reasoning as the three sibling repositories.
            cmd.Parameters.AddWithValue("@folder", (double)client.FolderId);
        }

        private static void Wipe(NpgsqlConnection conn, NpgsqlTransaction tx, string table, long clientId)
        {
            using (var cmd = conn.CreateCommand())
            {
                // `table` is never user input — every call site passes a literal
                // from the list of Foreign* tables below.
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM " + table + " WHERE ClientId = @cid;";
                cmd.Parameters.AddWithValue("@cid", clientId);
                cmd.ExecuteNonQuery();
            }
        }

        private static string GetStringOrEmpty(NpgsqlDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : r.GetString(ordinal);

        private static decimal GetDecimal(NpgsqlDataReader r, int ordinal, decimal fallback)
        {
            if (r.IsDBNull(ordinal)) return fallback;
            try { return Convert.ToDecimal(r.GetValue(ordinal), CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static decimal? GetNullableDecimal(NpgsqlDataReader r, int ordinal)
        {
            if (r.IsDBNull(ordinal)) return null;
            try { return Convert.ToDecimal(r.GetValue(ordinal), CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        // FolderId is declared INTEGER but holds a decimal — INTEGER affinity ==
        // NUMERIC affinity in SQLite, so a whole value stores as INTEGER and a
        // fractional one stays REAL in the same column.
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

        // Dates are stored as ISO text so they sort chronologically in SQL and
        // read the same on any machine's locale. A null date is "" — never NULL —
        // so every reader can go through GetStringOrEmpty.
        private static string Day(DateTime? d)
            => d.HasValue ? d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";

        private static DateTime? ParseDay(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            DateTime parsed;
            return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                          DateTimeStyles.None, out parsed)
                ? parsed
                : (DateTime?)null;
        }

        private static string Stamp(DateTime d)
            => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        private static DateTime ParseStamp(string s)
        {
            DateTime parsed;
            return DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                                          DateTimeStyles.None, out parsed)
                ? parsed
                : DateTime.MinValue;
        }

        private static object Money(decimal? v)
            => v.HasValue ? (object)(double)v.Value : DBNull.Value;

        // Additive column migrations for the Foreign tables only. Each ADD is
        // isolated; "duplicate column name" is the expected outcome on every run
        // after the first. Nothing here targets another module's table.
        //
        // Empty on this module's first release — the schema below is complete.
        // Kept wired up so the first added column is a one-line change rather
        // than a new mechanism.
        private static void EnsureForeignColumns()
        {
            // Nothing yet — the schema above is complete on this module's first
            // release. The first added column becomes:
            //
            //   using (var conn = Open())
            //       AddColumnIfMissing(conn, "ALTER TABLE Foreign... ADD COLUMN ...;");
            //
            // Deliberately not opening a connection to do nothing.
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

        // ===== SCHEMA =====
        // Every statement is CREATE ... IF NOT EXISTS and every table name is
        // prefixed `Foreign`. Running this against a populated scheti.db that
        // already carries the sales, purchases and protocols data ADDS these
        // objects and changes nothing else.
        private const string ForeignSchemaDdl = @"
            -- Клиенти на модула. Intentionally DISJOINT from Clients,
            -- PurchaseClients and ProtocolClients: a client here carries BOTH
            -- settings trees, and the four lists are not meant to correspond.
            CREATE TABLE IF NOT EXISTS ForeignClients (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name      TEXT NOT NULL,
                Bulstat   TEXT NOT NULL DEFAULT '',
                VatNumber TEXT NOT NULL DEFAULT '',
                -- Holds a decimal despite the INTEGER declaration; see GetFolder.
                FolderId  DOUBLE PRECISION NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS ForeignColumnPreferences (
                ClientId   BIGINT NOT NULL,
                ColumnName TEXT    NOT NULL,
                IsVisible  BIGINT NOT NULL DEFAULT 1,
                OrderIndex BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (ClientId, ColumnName),
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignColumnPreferences_ClientId
                ON ForeignColumnPreferences (ClientId);

            -- Настройки на самия модул (не на едната от двете половини).
            CREATE TABLE IF NOT EXISTS ForeignPreferences (
                Id                    BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId              BIGINT NOT NULL UNIQUE,
                LastExportFolder      TEXT    NOT NULL DEFAULT '',
                OpenFolderAfterExport BIGINT NOT NULL DEFAULT 1,
                EmitPurchases         BIGINT NOT NULL DEFAULT 1,
                EmitProtocols         BIGINT NOT NULL DEFAULT 1,
                ArchiveOnGenerate     BIGINT NOT NULL DEFAULT 1,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            -- ===== ПОКУПКИ половината =====
            -- Mirrors the Purchase* schema field for field, so the same settings
            -- form edits either and a „копирай от“ is a straight row copy.

            CREATE TABLE IF NOT EXISTS ForeignPaymentDefinitions (
                Id                 BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId           BIGINT NOT NULL,
                Name               TEXT    NOT NULL,
                Keywords           TEXT    NOT NULL DEFAULT '',
                ExactMatch         BIGINT NOT NULL DEFAULT 0,
                ExpenseAccount     TEXT    NOT NULL DEFAULT '',
                ExpenseSubAccount  TEXT    NOT NULL DEFAULT '',
                PayableAccount     TEXT    NOT NULL DEFAULT '',
                PayableSubAccount  TEXT    NOT NULL DEFAULT '',
                CashAccount        TEXT    NOT NULL DEFAULT '',
                CashSubAccount     TEXT    NOT NULL DEFAULT '',
                HasSecondStatement BIGINT NOT NULL DEFAULT 0,
                MainOperationCode  TEXT    NOT NULL DEFAULT '',
                MainOperationName  TEXT    NOT NULL DEFAULT '',
                CashOperationCode  TEXT    NOT NULL DEFAULT '',
                CashOperationName  TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignPaymentDefinitions_ClientId
                ON ForeignPaymentDefinitions (ClientId);

            -- Only the user-editable overlay is stored; the immutable output
            -- parameters are re-attached from the static seed by LegacyId.
            CREATE TABLE IF NOT EXISTS ForeignTreatmentPreferences (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId  BIGINT NOT NULL,
                LegacyId  BIGINT NOT NULL,
                Label     TEXT    NOT NULL DEFAULT '',
                IsVisible BIGINT NOT NULL DEFAULT 1,
                IsDefault BIGINT NOT NULL DEFAULT 0,
                R         BIGINT NOT NULL DEFAULT 255,
                G         BIGINT NOT NULL DEFAULT 255,
                B         BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, LegacyId)
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignTreatmentPreferences_ClientId
                ON ForeignTreatmentPreferences (ClientId);

            CREATE TABLE IF NOT EXISTS ForeignSupplierTreatments (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierKey  TEXT    NOT NULL,
                SupplierName TEXT    NOT NULL DEFAULT '',
                TreatmentId  BIGINT NOT NULL,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, SupplierKey)
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignSupplierTreatments_ClientId
                ON ForeignSupplierTreatments (ClientId);

            CREATE TABLE IF NOT EXISTS ForeignSupplierIdentities (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierName TEXT    NOT NULL,
                Eik          TEXT    NOT NULL DEFAULT '',
                VatNumber    TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignSupplierIdentities_ClientId
                ON ForeignSupplierIdentities (ClientId);

            CREATE TABLE IF NOT EXISTS ForeignPurchasePreferences (
                Id                          BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId                    BIGINT NOT NULL UNIQUE,
                IncludeQuantities           BIGINT NOT NULL DEFAULT 1,
                EqualizeRow2                BIGINT NOT NULL DEFAULT 1,
                AccountingDateEqualsDocDate BIGINT NOT NULL DEFAULT 0,
                InferTreatmentFromAmounts   BIGINT NOT NULL DEFAULT 1,
                -- ⚠ Default 1 and it MATTERS on this module: it is what
                -- truncates a чужд документ to Ред 1 + Ред 2 so the ДДС is
                -- carried by the протокол instead of being claimed twice.
                ForeignHeaderOnly           BIGINT NOT NULL DEFAULT 1,
                TreatmentLocked             BIGINT NOT NULL DEFAULT 1,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            -- ===== ПРОТОКОЛИ половината =====

            CREATE TABLE IF NOT EXISTS ForeignClassifications (
                Id                  BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId            BIGINT NOT NULL,
                SeedId              BIGINT NOT NULL DEFAULT 0,
                Marker              TEXT    NOT NULL DEFAULT '',
                SalesDiaryKey       TEXT    NOT NULL DEFAULT '',
                PurchaseTreatmentId BIGINT NOT NULL DEFAULT 0,
                OperationCode       TEXT    NOT NULL DEFAULT '',
                LedgerNameSales     TEXT    NOT NULL DEFAULT '',
                LedgerNamePurchases TEXT    NOT NULL DEFAULT '',
                R                   BIGINT NOT NULL DEFAULT 255,
                G                   BIGINT NOT NULL DEFAULT 255,
                B                   BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignClassifications_ClientId
                ON ForeignClassifications (ClientId);

            CREATE TABLE IF NOT EXISTS ForeignSupplierGrounds (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierKey  TEXT    NOT NULL,
                SupplierName TEXT    NOT NULL DEFAULT '',
                GroundId     BIGINT NOT NULL,
                CreditRight  BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, SupplierKey)
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignSupplierGrounds_ClientId
                ON ForeignSupplierGrounds (ClientId);

            CREATE TABLE IF NOT EXISTS ForeignProtocolPreferences (
                Id                               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId                         BIGINT NOT NULL UNIQUE,
                LastDocumentId                   TEXT    NOT NULL DEFAULT '',
                AutoAdvanceNumbering             BIGINT NOT NULL DEFAULT 0,
                DocumentTypeCode                 TEXT    NOT NULL DEFAULT '9',
                TaxDebitAccount                  TEXT    NOT NULL DEFAULT '4531',
                TaxCreditAccount                 TEXT    NOT NULL DEFAULT '4532',
                NoCreditDebitAccount             TEXT    NOT NULL DEFAULT '',
                OperationCode                    TEXT    NOT NULL DEFAULT '459',
                OperationName                    TEXT    NOT NULL DEFAULT 'Самоначислен ДДС',
                OperationNamePurchases           TEXT    NOT NULL DEFAULT 'Самоначислен ДДС',
                CommentPrefix                    TEXT    NOT NULL DEFAULT 'ф. ',
                CommentIncludeDate               BIGINT NOT NULL DEFAULT 0,
                DefaultVatRate                   DOUBLE PRECISION    NOT NULL DEFAULT 20,
                GroundLocked                     BIGINT NOT NULL DEFAULT 1,
                ProtocolDateEqualsDocumentDate   BIGINT NOT NULL DEFAULT 1,
                AccountingDateEqualsDocumentDate BIGINT NOT NULL DEFAULT 0,
                -- Read but NOT decisive on this module: the БГ flag lives on the
                -- row and is written into every protocol's OutputOverride, so a
                -- документ is skipped because the grid says so, not because of
                -- this switch. Persisted for the settings form's sake.
                SkipBulgarianCounterparties      BIGINT NOT NULL DEFAULT 1,
                OutputVersion                    BIGINT NOT NULL DEFAULT 2,
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            -- ДДС № речник за двете половини в една таблица. Side = 'P'
            -- (покупки) or 'R' (протоколи).
            CREATE TABLE IF NOT EXISTS ForeignVatSubstitutions (
                Id               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId         BIGINT NOT NULL,
                Side             TEXT    NOT NULL DEFAULT 'P',
                VatSearch        TEXT    NOT NULL,
                VatSubstitute    TEXT    NOT NULL,
                CounterpartyName TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, Side, VatSearch)
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignVatSubstitutions_ClientId
                ON ForeignVatSubstitutions (ClientId);

            -- ===== ШАБЛОНИ ЗА ИМПОРТ =====
            -- Global (not client-scoped), like their three counterparts, but a
            -- SEPARATE store so the four target-field vocabularies never mix.
            CREATE TABLE IF NOT EXISTS ForeignImportTemplates (
                Id            BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name          TEXT    NOT NULL UNIQUE,
                TitleRowIndex BIGINT NOT NULL DEFAULT 0,
                DateOrder     TEXT    NOT NULL DEFAULT 'DMY'
            );

            CREATE TABLE IF NOT EXISTS ForeignImportTemplateMappings (
                Id                BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                TemplateId        BIGINT NOT NULL,
                TargetField       TEXT    NOT NULL,
                SourceHeader      TEXT    NOT NULL DEFAULT '',
                SourceColumnIndex BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (TemplateId) REFERENCES ForeignImportTemplates(Id) ON DELETE CASCADE,
                UNIQUE (TemplateId, TargetField)
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignImportTemplateMappings_TemplateId
                ON ForeignImportTemplateMappings (TemplateId);

            -- ===== АРХИВ НА ГЕНЕРИРАНИЯТА =====
            --
            -- The only place in this application where imported DATA is
            -- persisted, and the reason is specific: the PDF протоколи are built
            -- later, from data the grid no longer holds by then. Every column is
            -- a SNAPSHOT — see ForeignExportArchive for why nothing here is a
            -- foreign key into the settings.
            --
            -- CreatedAt is 'yyyy-MM-dd HH:mm:ss' local, which sorts
            -- lexicographically in chronological order; the dates are
            -- 'yyyy-MM-dd', '' for none.
            CREATE TABLE IF NOT EXISTS ForeignExports (
                Id               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId         BIGINT NOT NULL,
                ClientName       TEXT    NOT NULL DEFAULT '',
                ClientBulstat    TEXT    NOT NULL DEFAULT '',
                ClientVat        TEXT    NOT NULL DEFAULT '',
                CreatedAt        TEXT    NOT NULL DEFAULT '',
                PeriodFrom       TEXT    NOT NULL DEFAULT '',
                PeriodTo         TEXT    NOT NULL DEFAULT '',
                PurchaseFileName TEXT    NOT NULL DEFAULT '',
                PurchaseFilePath TEXT    NOT NULL DEFAULT '',
                ProtocolFileName TEXT    NOT NULL DEFAULT '',
                ProtocolFilePath TEXT    NOT NULL DEFAULT '',
                PurchaseContent  TEXT    NOT NULL DEFAULT '',
                ProtocolContent  TEXT    NOT NULL DEFAULT '',
                DocumentCount    BIGINT NOT NULL DEFAULT 0,
                ProtocolCount    BIGINT NOT NULL DEFAULT 0,
                BulgarianCount   BIGINT NOT NULL DEFAULT 0,
                TotalBase        DOUBLE PRECISION    NOT NULL DEFAULT 0,
                TotalTax         DOUBLE PRECISION    NOT NULL DEFAULT 0,
                Note             TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ForeignClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignExports_ClientId
                ON ForeignExports (ClientId);
            CREATE INDEX IF NOT EXISTS IX_ForeignExports_CreatedAt
                ON ForeignExports (CreatedAt);

            -- Един ИЗДАДЕН протокол. This is the PDF source.
            CREATE TABLE IF NOT EXISTS ForeignExportProtocols (
                Id                     BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                BatchId                BIGINT NOT NULL,
                Seq                    BIGINT NOT NULL DEFAULT 0,
                ProtocolNo             TEXT    NOT NULL DEFAULT '',
                ProtocolDate           TEXT    NOT NULL DEFAULT '',
                AccountingDate         TEXT    NOT NULL DEFAULT '',
                FolderId               DOUBLE PRECISION NOT NULL DEFAULT 0,
                SupplierName           TEXT    NOT NULL DEFAULT '',
                SupplierVat            TEXT    NOT NULL DEFAULT '',
                SupplierEik            TEXT    NOT NULL DEFAULT '',
                DocumentNo             TEXT    NOT NULL DEFAULT '',
                DocumentDate           TEXT    NOT NULL DEFAULT '',
                DocumentTypeName       TEXT    NOT NULL DEFAULT '',
                SourceNet              DOUBLE PRECISION,
                SourceTax              DOUBLE PRECISION,
                SourceTotal            DOUBLE PRECISION,
                VatRate                DOUBLE PRECISION    NOT NULL DEFAULT 0,
                AmountBase             DOUBLE PRECISION    NOT NULL DEFAULT 0,
                AmountTax              DOUBLE PRECISION    NOT NULL DEFAULT 0,
                Marker                 TEXT    NOT NULL DEFAULT '',
                GroundLabel            TEXT    NOT NULL DEFAULT '',
                GroundBasis            TEXT    NOT NULL DEFAULT '',
                ProdColumns            TEXT    NOT NULL DEFAULT '',
                CreditRight            TEXT    NOT NULL DEFAULT '',
                OperationCode          TEXT    NOT NULL DEFAULT '',
                OperationNameSales     TEXT    NOT NULL DEFAULT '',
                OperationNamePurchases TEXT    NOT NULL DEFAULT '',
                Comment                TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (BatchId) REFERENCES ForeignExports(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignExportProtocols_BatchId
                ON ForeignExportProtocols (BatchId);

            -- Всеки ДОКУМЕНТ от пакета, българските включително. The audit trail:
            -- it answers „why did this document get no протокол“.
            CREATE TABLE IF NOT EXISTS ForeignExportDocuments (
                Id                 BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                BatchId            BIGINT NOT NULL,
                Seq                BIGINT NOT NULL DEFAULT 0,
                DocTypeStr         TEXT    NOT NULL DEFAULT '',
                DocumentTypeName   TEXT    NOT NULL DEFAULT '',
                DocumentTypeCode   BIGINT NOT NULL DEFAULT 0,
                DocID              TEXT    NOT NULL DEFAULT '',
                DocDate            TEXT    NOT NULL DEFAULT '',
                AccountingDate     TEXT    NOT NULL DEFAULT '',
                TaxPeriod          TEXT    NOT NULL DEFAULT '',
                SupplierName       TEXT    NOT NULL DEFAULT '',
                SupplierEik        TEXT    NOT NULL DEFAULT '',
                SupplierVat        TEXT    NOT NULL DEFAULT '',
                IsBulgarian        BIGINT NOT NULL DEFAULT 0,
                ProtocolNo         TEXT    NOT NULL DEFAULT '',
                AmountNet          DOUBLE PRECISION,
                AmountTax          DOUBLE PRECISION,
                AmountTotal        DOUBLE PRECISION,
                Quantity           DOUBLE PRECISION,
                TreatmentLabel     TEXT    NOT NULL DEFAULT '',
                ExpenseAccount     TEXT    NOT NULL DEFAULT '',
                ExpenseSubAccount  TEXT    NOT NULL DEFAULT '',
                PayableAccount     TEXT    NOT NULL DEFAULT '',
                PayableSubAccount  TEXT    NOT NULL DEFAULT '',
                CashAccount        TEXT    NOT NULL DEFAULT '',
                CashSubAccount     TEXT    NOT NULL DEFAULT '',
                HasSecondStatement BIGINT NOT NULL DEFAULT 0,
                MainOperationCode  TEXT    NOT NULL DEFAULT '',
                MainOperationName  TEXT    NOT NULL DEFAULT '',
                CashOperationCode  TEXT    NOT NULL DEFAULT '',
                CashOperationName  TEXT    NOT NULL DEFAULT '',
                FolderId           DOUBLE PRECISION NOT NULL DEFAULT 0,
                Comment            TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (BatchId) REFERENCES ForeignExports(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ForeignExportDocuments_BatchId
                ON ForeignExportDocuments (BatchId);
        ";
    }
}
