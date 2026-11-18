using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Npgsql;
using SchetiSalesConvertor.Protocols;

namespace SchetiSalesConvertor.DB
{
    // Persistence for the ПРОТОКОЛИ module. Third sibling of ClientRepository
    // and PurchaseRepository, sharing the same {ExeFolder}/DB/scheti.db file but
    // owning a disjoint set of tables, all prefixed `Protocol`.
    //
    // ===== PRODUCTION-SAFETY CONTRACT =====
    // This ships to users who already have a populated scheti.db carrying both
    // the sales and the purchases data. This class therefore guarantees:
    //
    //   1. Every DDL statement is CREATE TABLE / CREATE INDEX **IF NOT EXISTS**.
    //      There is no ALTER, DROP or UPDATE against any pre-existing object.
    //   2. It touches ONLY tables whose name starts with `Protocol`. No sales
    //      table (Clients, PaymentDefinitions, ColumnPreferences,
    //      VatSubstitutions, ClientDDSDiaryPreferences, ClientPreferences,
    //      ImportTemplates, ImportTemplateMappings, Activation) and no
    //      purchases table (Purchase*) is read or written here.
    //   3. Initialize() is **LAZY** — it is called the first time the user opens
    //      the protocols module, NOT from Program.Main and not from either of
    //      the other two modules. A user who never presses the „Протоколи“
    //      button ends the session with a byte-identical DB. The safest
    //      migration is the one that doesn't run.
    //   4. Initialize() is idempotent and re-runs harmlessly on every open.
    //
    // Everything else — connection handling, wipe+reinsert child saves, the
    // FolderId numeric-affinity trick — follows PurchaseRepository verbatim so
    // the three stay recognisably the same code.
    public static class ProtocolRepository
    {

        // Idempotent, additive migration. Safe to call on every module open.
        public static void Initialize()
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = ProtocolSchemaDdl;
                cmd.ExecuteNonQuery();
            }

            // Column-level additive migration for installs that already have the
            // protocol tables from an earlier build of this module. Each ADD is
            // isolated and its "duplicate column name" failure swallowed — same
            // helper contract as PurchaseRepository.AddColumnIfMissing.
            try { EnsureProtocolColumns(); }
            catch { /* intentionally swallowed — the module still opens */ }

            Db.MarkReady("protocols");
        }

        public static void EnsureInitialized()
        {
            if (!Db.IsReady("protocols")) Initialize();
        }

        // ===== LOAD =====

        public static List<ProtocolClient> LoadAll()
        {
            EnsureInitialized();

            var clients = new List<ProtocolClient>();
            var byId = new Dictionary<long, ProtocolClient>();

            using (var conn = Open())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        SELECT Id, Name, Bulstat, VatNumber, FolderId
                        FROM ProtocolClients
                        ORDER BY Id;";

                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var c = new ProtocolClient(r.GetString(1), GetStringOrEmpty(r, 2), GetStringOrEmpty(r, 3))
                            {
                                Id = r.GetInt64(0),
                                FolderId = GetFolder(r, 4)
                            };

                            // The ctor seeded the classification table; a
                            // persisted client owns every row in the DB, so
                            // clear first or the seed would duplicate (same
                            // reasoning as PurchaseRepository.LoadAll).
                            c.MarkerPresets.Clear();

                            clients.Add(c);
                            byId[c.Id] = c;
                        }
                    }
                }

                LoadColumnPreferences(conn, byId);
                LoadVatSubstitutions(conn, byId);
                LoadSupplierGrounds(conn, byId);
                LoadClassifications(conn, byId);
                LoadPreferences(conn, byId);
            }

            // A client with no classification rows re-seeds from the static
            // list. Two ways to get here, and both want the same answer:
            //
            //   * manual DB surgery / an older row — the previous behaviour;
            //   * a client saved BEFORE 2026-09-04, whose rules live in the
            //     now-unread ProtocolGroundPreferences and ProtocolMarkerPresets
            //     tables. Re-seeding gives them the same seven rule-sets they
            //     had, with blank markers to fill in. Their old rows are left
            //     untouched in place rather than migrated: the two old tables
            //     cannot express the merged row (a ground had no marker, a
            //     marker had no name or default flag), so a guessed migration
            //     could silently mis-classify a declaration. Re-picking seven
            //     dropdowns is the safer ask.
            foreach (var c in clients)
                if (c.MarkerPresets.Count == 0)
                    foreach (var seeded in ProtocolMarkerPresets.Seed())
                        c.MarkerPresets.Add(seeded);

            return clients;
        }

        private static void LoadColumnPreferences(NpgsqlConnection conn, Dictionary<long, ProtocolClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT ClientId, ColumnName, IsVisible, OrderIndex
                    FROM ProtocolColumnPreferences
                    ORDER BY ClientId, OrderIndex;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ProtocolClient c;
                        if (!byId.TryGetValue(r.GetInt64(0), out c)) continue;

                        c.ColumnPreferences.Add(new ColumnPreference(
                            r.GetString(1), r.GetInt32(2) != 0, r.GetInt32(3)));
                    }
                }
            }
        }

        private static void LoadVatSubstitutions(NpgsqlConnection conn, Dictionary<long, ProtocolClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, VatSearch, VatSubstitute, CounterpartyName
                    FROM ProtocolVatSubstitutions
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ProtocolClient c;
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

        // „Основания и маркери“ — the merged classification table (2026-09-04).
        //
        // Reads ProtocolClassifications ONLY. The two tables it replaced,
        // ProtocolGroundPreferences and ProtocolMarkerPresets, are no longer
        // read or written; they are left in place because this repository never
        // drops a pre-existing object, and because a user who downgrades gets
        // their old settings back untouched.
        private static void LoadClassifications(NpgsqlConnection conn, Dictionary<long, ProtocolClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SeedId, Marker,
                           SalesDiaryKey, PurchaseTreatmentId,
                           OperationCode, LedgerNameSales, LedgerNamePurchases,
                           R, G, B
                    FROM ProtocolClassifications
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ProtocolClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        // Label / LegalBasis / IsVisible / IsDefault left the
                        // model on 2026-09-04. Their COLUMNS stay in the table
                        // — this repository never drops a pre-existing object —
                        // they are simply not read.
                        var p = new ProtocolMarkerPreset
                        {
                            Id                  = r.GetInt64(0),
                            SeedId              = r.IsDBNull(2) ? 0 : r.GetInt32(2),
                            Marker              = GetStringOrEmpty(r, 3),
                            SalesDiaryKey       = GetStringOrEmpty(r, 4),
                            PurchaseTreatmentId = r.IsDBNull(5)
                                ? ProtocolMarkerPreset.PurchaseAuto
                                : r.GetInt32(5),
                            OperationCode       = GetStringOrEmpty(r, 6),
                            LedgerNameSales     = GetStringOrEmpty(r, 7),
                            LedgerNamePurchases = GetStringOrEmpty(r, 8),
                            R = r.IsDBNull(9)  ? ProtocolMarkerPreset.DefaultColourComponent : r.GetInt32(9),
                            G = r.IsDBNull(10) ? ProtocolMarkerPreset.DefaultColourComponent : r.GetInt32(10),
                            B = r.IsDBNull(11) ? ProtocolMarkerPreset.DefaultColourComponent : r.GetInt32(11),
                        };

                        // „Потвърдено“ is derived, not stored — the seed list is
                        // the authority, so a corrected seed reaches every
                        // existing client on the next load.
                        ProtocolMarkerPresets.ReattachSeed(p);

                        c.MarkerPresets.Add(p);
                    }
                }
            }
        }

        private static void LoadSupplierGrounds(NpgsqlConnection conn, Dictionary<long, ProtocolClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, SupplierKey, SupplierName, GroundId, CreditRight
                    FROM ProtocolSupplierGrounds
                    ORDER BY ClientId, Id;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ProtocolClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.SupplierGrounds.Add(new ProtocolSupplierGround
                        {
                            Id           = r.GetInt64(0),
                            SupplierKey  = GetStringOrEmpty(r, 2),
                            SupplierName = GetStringOrEmpty(r, 3),
                            GroundId     = r.GetInt32(4),
                            CreditRight  = r.IsDBNull(5)
                                ? ProtocolSupplierGround.NoCreditOpinion
                                : r.GetInt32(5),
                        });
                    }
                }
            }
        }

        private static void LoadPreferences(NpgsqlConnection conn, Dictionary<long, ProtocolClient> byId)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT Id, ClientId, LastDocumentId, AutoAdvanceNumbering,
                           DocumentTypeCode, TaxDebitAccount, TaxCreditAccount,
                           NoCreditDebitAccount, OperationCode, OperationName,
                           CommentPrefix, CommentIncludeDate, DefaultVatRate,
                           GroundLocked, ProtocolDateEqualsDocumentDate,
                           OutputVersion, OperationNamePurchases,
                           AccountingDateEqualsDocumentDate, SkipBulgarianCounterparties
                    FROM ProtocolPreferences;";

                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ProtocolClient c;
                        if (!byId.TryGetValue(r.GetInt64(1), out c)) continue;

                        c.Preferences = new ProtocolPreferences
                        {
                            Id                   = r.GetInt64(0),
                            LastDocumentId       = GetStringOrEmpty(r, 2),
                            AutoAdvanceNumbering = r.GetInt32(3) != 0,
                            DocumentTypeCode     = GetStringOrEmpty(r, 4),
                            TaxDebitAccount      = GetStringOrEmpty(r, 5),
                            TaxCreditAccount     = GetStringOrEmpty(r, 6),
                            NoCreditDebitAccount = GetStringOrEmpty(r, 7),
                            OperationCode        = GetStringOrEmpty(r, 8),
                            OperationName        = GetStringOrEmpty(r, 9),
                            CommentPrefix        = GetStringOrEmpty(r, 10),
                            CommentIncludeDate   = r.GetInt32(11) != 0,
                            DefaultVatRate       = GetDecimal(r, 12, 20m),
                            GroundLocked         = r.GetInt32(13) != 0,
                            ProtocolDateEqualsDocumentDate = r.GetInt32(14) != 0,
                            // Anything that is not an explicit 3 means V2 — the
                            // format the reference sample proves is accepted.
                            OutputVersion        = r.GetInt32(15) == ProtocolPreferences.OutputVersionV3
                                                   ? ProtocolPreferences.OutputVersionV3
                                                   : ProtocolPreferences.OutputVersionV2,
                            // A client migrated from before the split has this
                            // backfilled to the same „Самоначислен ДДС“ the
                            // sales caption carries, so its output does not move.
                            OperationNamePurchases = GetStringOrEmpty(r, 16),
                            AccountingDateEqualsDocumentDate = r.GetInt32(17) != 0,
                            SkipBulgarianCounterparties = r.GetInt32(18) != 0,
                        };
                    }
                }
            }
        }

        // ===== SAVE =====

        // Upsert the client row, then wipe + reinsert every child collection.
        // Child Ids change on every save — same contract as the other two
        // repositories.
        public static void Save(ProtocolClient client)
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
                            INSERT INTO ProtocolClients (Name, Bulstat, VatNumber, FolderId)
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
                            UPDATE ProtocolClients
                            SET Name = @name, Bulstat = @bulstat, VatNumber = @vat, FolderId = @folder
                            WHERE Id = @id;";
                        BindClient(cmd, client);
                        cmd.Parameters.AddWithValue("@id", client.Id);
                        cmd.ExecuteNonQuery();
                    }
                }

                Wipe(conn, tx, "ProtocolColumnPreferences", client.Id);
                if (client.ColumnPreferences != null)
                {
                    foreach (var pref in client.ColumnPreferences)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ProtocolColumnPreferences (ClientId, ColumnName, IsVisible, OrderIndex)
                                VALUES (@cid, @name, @vis, @idx);";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@name", pref.ColumnName ?? "");
                            cmd.Parameters.AddWithValue("@vis", pref.IsVisible ? 1 : 0);
                            cmd.Parameters.AddWithValue("@idx", pref.OrderIndex);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }

                Wipe(conn, tx, "ProtocolVatSubstitutions", client.Id);
                if (client.VatSubstitutions != null)
                {
                    foreach (var v in client.VatSubstitutions)
                    {
                        if (string.IsNullOrWhiteSpace(v.VatSearch)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ProtocolVatSubstitutions
                                    (ClientId, VatSearch, VatSubstitute, CounterpartyName)
                                VALUES (@cid, @search, @sub, @name) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@search", v.VatSearch ?? "");
                            cmd.Parameters.AddWithValue("@sub", v.VatSubstitute ?? "");
                            cmd.Parameters.AddWithValue("@name", v.CounterpartyName ?? "");
                            v.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                // „Основания и маркери“ — ONE table since 2026-09-04.
                //
                // ProtocolGroundPreferences and ProtocolMarkerPresets are no
                // longer written. They are deliberately NOT wiped either: this
                // repository never destroys a pre-existing object, and leaving
                // them means a downgrade finds the old settings intact.
                //
                // Unlike the old marker table, a row with a BLANK marker IS
                // saved — the seven seeded rule-sets ship without one, and
                // skipping them would silently discard the whole table on the
                // first save.
                Wipe(conn, tx, "ProtocolClassifications", client.Id);
                if (client.MarkerPresets != null)
                {
                    foreach (var e in client.MarkerPresets)
                    {
                        // A row with no marker can never be matched — the
                        // marker IS the lookup key. That is the empty row the
                        // DataGridView's new-row placeholder leaves behind, so
                        // it is dropped on save rather than persisted as clutter.
                        if (string.IsNullOrWhiteSpace(e.Marker)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ProtocolClassifications
                                    (ClientId, SeedId, Marker, Label, LegalBasis,
                                     SalesDiaryKey, PurchaseTreatmentId,
                                     OperationCode, LedgerNameSales, LedgerNamePurchases,
                                     IsVisible, IsDefault, R, G, B)
                                VALUES (@cid, @seed, @m, @label, @legal,
                                        @sk, @pt,
                                        @oc, @lns, @lnp,
                                        @vis, @def, @r, @g, @b) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@seed", e.SeedId);
                            cmd.Parameters.AddWithValue("@m", e.Marker ?? "");
                            // Both columns survive in the table but carry
                            // nothing the model reads back.
                            cmd.Parameters.AddWithValue("@label", "");
                            cmd.Parameters.AddWithValue("@legal", "");
                            cmd.Parameters.AddWithValue("@sk", e.SalesDiaryKey ?? "");
                            cmd.Parameters.AddWithValue("@pt", e.PurchaseTreatmentId);
                            cmd.Parameters.AddWithValue("@oc", e.OperationCode ?? "");
                            cmd.Parameters.AddWithValue("@lns", e.LedgerNameSales ?? "");
                            cmd.Parameters.AddWithValue("@lnp", e.LedgerNamePurchases ?? "");
                            cmd.Parameters.AddWithValue("@vis", 1);
                            cmd.Parameters.AddWithValue("@def", 0);
                            cmd.Parameters.AddWithValue("@r", e.R);
                            cmd.Parameters.AddWithValue("@g", e.G);
                            cmd.Parameters.AddWithValue("@b", e.B);
                            e.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "ProtocolSupplierGrounds", client.Id);
                if (client.SupplierGrounds != null)
                {
                    foreach (var e in client.SupplierGrounds)
                    {
                        if (string.IsNullOrWhiteSpace(e.SupplierKey)) continue;

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"
                                INSERT INTO ProtocolSupplierGrounds
                                    (ClientId, SupplierKey, SupplierName, GroundId, CreditRight)
                                VALUES (@cid, @key, @name, @gid, @cr) RETURNING Id;";
                            cmd.Parameters.AddWithValue("@cid", client.Id);
                            cmd.Parameters.AddWithValue("@key", e.SupplierKey ?? "");
                            cmd.Parameters.AddWithValue("@name", e.SupplierName ?? "");
                            cmd.Parameters.AddWithValue("@gid", e.GroundId);
                            cmd.Parameters.AddWithValue("@cr", e.CreditRight);
                            e.Id = (long)cmd.ExecuteScalar();
                        }
                    }
                }

                Wipe(conn, tx, "ProtocolPreferences", client.Id);
                var p = client.Preferences ?? new ProtocolPreferences();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"
                        INSERT INTO ProtocolPreferences
                            (ClientId, LastDocumentId, AutoAdvanceNumbering,
                             DocumentTypeCode, TaxDebitAccount, TaxCreditAccount,
                             NoCreditDebitAccount, OperationCode, OperationName,
                             CommentPrefix, CommentIncludeDate, DefaultVatRate, GroundLocked,
                             ProtocolDateEqualsDocumentDate, OutputVersion,
                             OperationNamePurchases, AccountingDateEqualsDocumentDate,
                             SkipBulgarianCounterparties)
                        VALUES
                            (@cid, @last, @auto,
                             @doc, @dr, @cr,
                             @ncdr, @opCode, @opName,
                             @prefix, @incDate, @rate, @locked, @pdDoc, @ver,
                             @opNamePok, @acctDoc, @skipBg) RETURNING Id;";
                    cmd.Parameters.AddWithValue("@cid", client.Id);
                    cmd.Parameters.AddWithValue("@last", p.LastDocumentId ?? "");
                    cmd.Parameters.AddWithValue("@auto", p.AutoAdvanceNumbering ? 1 : 0);
                    cmd.Parameters.AddWithValue("@doc", p.DocumentTypeCode ?? "9");
                    cmd.Parameters.AddWithValue("@dr", p.TaxDebitAccount ?? "");
                    cmd.Parameters.AddWithValue("@cr", p.TaxCreditAccount ?? "");
                    cmd.Parameters.AddWithValue("@ncdr", p.NoCreditDebitAccount ?? "");
                    cmd.Parameters.AddWithValue("@opCode", p.OperationCode ?? "");
                    cmd.Parameters.AddWithValue("@opName", p.OperationName ?? "");
                    cmd.Parameters.AddWithValue("@opNamePok", p.OperationNamePurchases ?? "");
                    cmd.Parameters.AddWithValue("@acctDoc", p.AccountingDateEqualsDocumentDate ? 1 : 0);
                    cmd.Parameters.AddWithValue("@skipBg", p.SkipBulgarianCounterparties ? 1 : 0);
                    cmd.Parameters.AddWithValue("@prefix", p.CommentPrefix ?? "");
                    cmd.Parameters.AddWithValue("@incDate", p.CommentIncludeDate ? 1 : 0);
                    cmd.Parameters.AddWithValue("@rate", (double)p.DefaultVatRate);
                    cmd.Parameters.AddWithValue("@locked", p.GroundLocked ? 1 : 0);
                    cmd.Parameters.AddWithValue("@pdDoc", p.ProtocolDateEqualsDocumentDate ? 1 : 0);
                    cmd.Parameters.AddWithValue("@ver",
                        p.OutputVersion == ProtocolPreferences.OutputVersionV3
                            ? ProtocolPreferences.OutputVersionV3
                            : ProtocolPreferences.OutputVersionV2);
                    p.Id = (long)cmd.ExecuteScalar();
                }
                client.Preferences = p;

                tx.Commit();
            }
        }

        public static void Delete(ProtocolClient client)
        {
            if (client == null || client.Id == 0) return;
            EnsureInitialized();

            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                // Every child table declares ON DELETE CASCADE and Open() turns
                // foreign keys on, so the one statement clears the lot.
                cmd.CommandText = "DELETE FROM ProtocolClients WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", client.Id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== IMPORT TEMPLATES =====
        //
        // Deliberately a SEPARATE pair of tables from ImportTemplates /
        // ImportTemplateMappings AND from the purchases pair: a protocols
        // template maps protocol target fields (фактура №, основа, данък), which
        // mean nothing to either of the other two lanes. Same reasoning as
        // PurchaseImportTemplates.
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
                        FROM ProtocolImportTemplates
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
                        FROM ProtocolImportTemplateMappings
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
                            INSERT INTO ProtocolImportTemplates (Name, TitleRowIndex, DateOrder)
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
                            UPDATE ProtocolImportTemplates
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
                    cmd.CommandText = "DELETE FROM ProtocolImportTemplateMappings WHERE TemplateId = @tid;";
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
                                INSERT INTO ProtocolImportTemplateMappings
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
                // ProtocolImportTemplateMappings FK is ON DELETE CASCADE.
                cmd.CommandText = "DELETE FROM ProtocolImportTemplates WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        // ===== helpers =====

        private static void BindClient(NpgsqlCommand cmd, ProtocolClient client)
        {
            cmd.Parameters.AddWithValue("@name", client.Name ?? "");
            cmd.Parameters.AddWithValue("@bulstat", client.Bulstat ?? "");
            cmd.Parameters.AddWithValue("@vat", client.VatNumber ?? "");
            // Bound as a double so SQLite stores a fractional folder as REAL and
            // lets INTEGER affinity keep whole folders as INTEGER — same trick
            // and same reasoning as ClientRepository.Save.
            cmd.Parameters.AddWithValue("@folder", (double)client.FolderId);
        }

        private static void Wipe(NpgsqlConnection conn, NpgsqlTransaction tx, string table, long clientId)
        {
            using (var cmd = conn.CreateCommand())
            {
                // `table` is never user input — every call site passes a literal
                // from the list of Protocol* tables above.
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM " + table + " WHERE ClientId = @cid;";
                cmd.Parameters.AddWithValue("@cid", clientId);
                cmd.ExecuteNonQuery();
            }
        }

        // Additive column migrations for the protocol tables only. Each ADD is
        // isolated; "duplicate column name" is the expected outcome on every run
        // after the first. Nothing here targets a sales or a purchases table.
        //
        // Empty on the module's first release — the initial schema below is
        // complete. Kept wired up so the first added column is a one-line change
        // rather than a new mechanism.
        private static void EnsureProtocolColumns()
        {
            using (var conn = Open())
            {
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolSupplierGrounds ADD COLUMN IF NOT EXISTS CreditRight BIGINT NOT NULL DEFAULT -1;");
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolPreferences ADD COLUMN IF NOT EXISTS ProtocolDateEqualsDocumentDate BIGINT NOT NULL DEFAULT 1;");
                // DEFAULT 2, so a client saved before this column existed lands
                // on V2 rather than keeping the V3 it was silently emitting.
                // V3 has never been accepted for a протокол; V2 has. Moving an
                // existing client TO the proven format is the safe direction.
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolPreferences ADD COLUMN IF NOT EXISTS OutputVersion BIGINT NOT NULL DEFAULT 2;");

                // 2026-09-04. The маркер now carries Row 2's операция and a
                // caption per дневник; all three default to blank, which the
                // loader reads as „use the client's own default“ — so a client
                // saved before these columns existed keeps the exact output it
                // had.
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolMarkerPresets ADD COLUMN IF NOT EXISTS OperationCode TEXT NOT NULL DEFAULT '';");
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolMarkerPresets ADD COLUMN IF NOT EXISTS LedgerNameSales TEXT NOT NULL DEFAULT '';");
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolMarkerPresets ADD COLUMN IF NOT EXISTS LedgerNamePurchases TEXT NOT NULL DEFAULT '';");

                // The ПОКУПКИ half of what used to be one OperationName. Same
                // default as the sales one, so splitting the two is a
                // deliberate act rather than something a migration does.
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolPreferences ADD COLUMN IF NOT EXISTS OperationNamePurchases TEXT NOT NULL DEFAULT 'Самоначислен ДДС';");

                // Счетоводна дата = датата на документа. DEFAULT 0 keeps every
                // existing client on the batch-date behaviour they had.
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolPreferences ADD COLUMN IF NOT EXISTS AccountingDateEqualsDocumentDate BIGINT NOT NULL DEFAULT 0;");

                // Не извеждай български контрагенти. DEFAULT 1 — a български
                // доставчик charges ДДС itself, so there is nothing to
                // self-charge; the rule is on unless the user turns it off.
                AddColumnIfMissing(conn,
                    "ALTER TABLE ProtocolPreferences ADD COLUMN IF NOT EXISTS SkipBulgarianCounterparties BIGINT NOT NULL DEFAULT 1;");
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

        private static decimal GetDecimal(NpgsqlDataReader r, int ordinal, decimal fallback)
        {
            if (r.IsDBNull(ordinal)) return fallback;

            try { return Convert.ToDecimal(r.GetValue(ordinal), CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        // FolderId is declared INTEGER but holds a decimal — INTEGER affinity ==
        // NUMERIC affinity in SQLite, so a whole value stores as INTEGER and a
        // fractional one stays REAL in the same column. Verbatim from
        // PurchaseRepository / ClientRepository.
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
        // prefixed `Protocol`. Running this against a populated scheti.db that
        // already carries the sales and purchases data ADDS these objects and
        // changes nothing else.
        private const string ProtocolSchemaDdl = @"
            -- Протоколи client list. Intentionally DISJOINT from both Clients
            -- and PurchaseClients: the name here is a working tag, not a legal
            -- name, and the three lists are not meant to correspond.
            CREATE TABLE IF NOT EXISTS ProtocolClients (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name      TEXT NOT NULL,
                Bulstat   TEXT NOT NULL DEFAULT '',
                VatNumber TEXT NOT NULL DEFAULT '',
                -- Holds a decimal despite the INTEGER declaration; see GetFolder.
                FolderId  DOUBLE PRECISION NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS ProtocolColumnPreferences (
                ClientId   BIGINT NOT NULL,
                ColumnName TEXT    NOT NULL,
                IsVisible  BIGINT NOT NULL DEFAULT 1,
                OrderIndex BIGINT NOT NULL DEFAULT 0,
                PRIMARY KEY (ClientId, ColumnName),
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolColumnPreferences_ClientId
                ON ProtocolColumnPreferences (ClientId);

            CREATE TABLE IF NOT EXISTS ProtocolVatSubstitutions (
                Id               BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId         BIGINT NOT NULL,
                VatSearch        TEXT    NOT NULL,
                VatSubstitute    TEXT    NOT NULL,
                CounterpartyName TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, VatSearch)
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolVatSubstitutions_ClientId
                ON ProtocolVatSubstitutions (ClientId);

            -- Per-client основания за начисляване. LegacyId ==
            -- ProtocolGroundDefinition.Id. Only user-editable fields are stored;
            -- the output behaviour is re-attached from the static seed.
            CREATE TABLE IF NOT EXISTS ProtocolGroundPreferences (
                Id        BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId  BIGINT NOT NULL,
                LegacyId  BIGINT NOT NULL,
                Label     TEXT    NOT NULL DEFAULT '',
                IsVisible BIGINT NOT NULL DEFAULT 1,
                IsDefault BIGINT NOT NULL DEFAULT 0,
                R         BIGINT NOT NULL DEFAULT 255,
                G         BIGINT NOT NULL DEFAULT 255,
                B         BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, LegacyId)
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolGroundPreferences_ClientId
                ON ProtocolGroundPreferences (ClientId);

            -- Основание по доставчик. SupplierKey is stored as the user typed
            -- it (ЕИК or ДДС №); matching normalises to upper-case alphanumerics
            -- at load time, so the UNIQUE below is deliberately on the RAW value
            -- — two rows that differ only in punctuation are a data-entry
            -- mistake worth leaving visible in the settings grid rather than a
            -- constraint violation on save. CreditRight is -1 for „no opinion“,
            -- in which case the ground's own default wins.
            CREATE TABLE IF NOT EXISTS ProtocolSupplierGrounds (
                Id           BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId     BIGINT NOT NULL,
                SupplierKey  TEXT    NOT NULL,
                SupplierName TEXT    NOT NULL DEFAULT '',
                GroundId     BIGINT NOT NULL,
                CreditRight  BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, SupplierKey)
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolSupplierGrounds_ClientId
                ON ProtocolSupplierGrounds (ClientId);

            -- Маркер → пресети за двата дневника. SalesDiaryKey is a
            -- DDSDiaryDefinition.DiaryKey (which the sales module lets a client
            -- RENAME, so this is a soft reference: an unresolvable key simply
            -- falls back to the default ground rather than failing the import).
            -- PurchaseTreatmentId is a PurchaseTreatmentDefinition.Id, or 0 for
            -- „автоматично по сумите“.
            --
            -- UNIQUE on the raw marker, deliberately: the lookup trims and
            -- ignores case, so „EU“ and „eu “ resolve identically, but two such
            -- rows are a data-entry mistake worth leaving visible in the grid
            -- rather than a constraint violation on save. Same call as
            -- ProtocolSupplierGrounds above.
            CREATE TABLE IF NOT EXISTS ProtocolMarkerPresets (
                Id                  BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId            BIGINT NOT NULL,
                Marker              TEXT    NOT NULL,
                SalesDiaryKey       TEXT    NOT NULL DEFAULT '',
                PurchaseTreatmentId BIGINT NOT NULL DEFAULT 0,
                -- Row 2's операция and the two дневник captions. All three are
                -- blank by default and fall back to the client-wide values in
                -- ProtocolPreferences, so a marker only has to name what it
                -- actually overrides.
                OperationCode       TEXT    NOT NULL DEFAULT '',
                LedgerNameSales     TEXT    NOT NULL DEFAULT '',
                LedgerNamePurchases TEXT    NOT NULL DEFAULT '',
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE,
                UNIQUE (ClientId, Marker)
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolMarkerPresets_ClientId
                ON ProtocolMarkerPresets (ClientId);

            -- „Основания и маркери“ — the MERGED classification table
            -- (2026-09-04). One row = one complete rule-set for a протокол,
            -- optionally keyed by the code the client's own file uses.
            --
            -- A NEW table rather than more columns on ProtocolMarkerPresets,
            -- for one hard reason: that table carries UNIQUE (ClientId, Marker),
            -- and the seven seeded rule-sets ship with a BLANK marker — seven
            -- blanks would collide on the first save. Dropping a constraint
            -- means recreating the table, which this repository's additive
            -- contract forbids.
            --
            -- SeedId is the ProtocolGrounds seed a row started as, 0 for a
            -- user-created one. It is NOT an output parameter: it only
            -- re-attaches the immutable „Потвърдено“ trio on load.
            --
            -- No UNIQUE on Marker here. Two rows sharing one marker are a
            -- data-entry mistake worth leaving visible in the grid (the lookup
            -- takes the first) rather than a constraint violation on save —
            -- the same call ProtocolMarkerPresets and ProtocolSupplierGrounds
            -- already made.
            CREATE TABLE IF NOT EXISTS ProtocolClassifications (
                Id                  BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId            BIGINT NOT NULL,
                SeedId              BIGINT NOT NULL DEFAULT 0,
                Marker              TEXT    NOT NULL DEFAULT '',
                Label               TEXT    NOT NULL DEFAULT '',
                LegalBasis          TEXT    NOT NULL DEFAULT '',
                SalesDiaryKey       TEXT    NOT NULL DEFAULT '',
                PurchaseTreatmentId BIGINT NOT NULL DEFAULT 0,
                OperationCode       TEXT    NOT NULL DEFAULT '',
                LedgerNameSales     TEXT    NOT NULL DEFAULT '',
                LedgerNamePurchases TEXT    NOT NULL DEFAULT '',
                IsVisible           BIGINT NOT NULL DEFAULT 1,
                IsDefault           BIGINT NOT NULL DEFAULT 0,
                R                   BIGINT NOT NULL DEFAULT 255,
                G                   BIGINT NOT NULL DEFAULT 255,
                B                   BIGINT NOT NULL DEFAULT 255,
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolClassifications_ClientId
                ON ProtocolClassifications (ClientId);

            -- Per-client settings bag, one row per client. Grows via
            -- EnsureProtocolColumns; new columns must always carry a DEFAULT.
            CREATE TABLE IF NOT EXISTS ProtocolPreferences (
                Id                   BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                ClientId             BIGINT NOT NULL UNIQUE,
                LastDocumentId       TEXT    NOT NULL DEFAULT '',
                AutoAdvanceNumbering BIGINT NOT NULL DEFAULT 0,
                DocumentTypeCode     TEXT    NOT NULL DEFAULT '9',
                TaxDebitAccount      TEXT    NOT NULL DEFAULT '4531',
                TaxCreditAccount     TEXT    NOT NULL DEFAULT '4532',
                NoCreditDebitAccount TEXT    NOT NULL DEFAULT '',
                OperationCode        TEXT    NOT NULL DEFAULT '459',
                OperationName        TEXT    NOT NULL DEFAULT 'Самоначислен ДДС',
                OperationNamePurchases TEXT  NOT NULL DEFAULT 'Самоначислен ДДС',
                CommentPrefix        TEXT    NOT NULL DEFAULT 'ф. ',
                CommentIncludeDate   BIGINT NOT NULL DEFAULT 0,
                DefaultVatRate       DOUBLE PRECISION    NOT NULL DEFAULT 20,
                GroundLocked         BIGINT NOT NULL DEFAULT 1,
                ProtocolDateEqualsDocumentDate BIGINT NOT NULL DEFAULT 1,
                AccountingDateEqualsDocumentDate BIGINT NOT NULL DEFAULT 0,
                SkipBulgarianCounterparties BIGINT NOT NULL DEFAULT 1,
                OutputVersion        BIGINT NOT NULL DEFAULT 2,
                FOREIGN KEY (ClientId) REFERENCES ProtocolClients(Id) ON DELETE CASCADE
            );

            -- Протоколи dynamic-import templates. Global (not client-scoped),
            -- like their sales and purchases counterparts, but a SEPARATE store
            -- so the three target-field vocabularies never mix in a dropdown.
            CREATE TABLE IF NOT EXISTS ProtocolImportTemplates (
                Id            BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                Name          TEXT    NOT NULL UNIQUE,
                TitleRowIndex BIGINT NOT NULL DEFAULT 0,
                DateOrder     TEXT    NOT NULL DEFAULT 'DMY'
            );

            CREATE TABLE IF NOT EXISTS ProtocolImportTemplateMappings (
                Id                BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                TemplateId        BIGINT NOT NULL,
                TargetField       TEXT    NOT NULL,
                SourceHeader      TEXT    NOT NULL DEFAULT '',
                SourceColumnIndex BIGINT NOT NULL DEFAULT -1,
                FOREIGN KEY (TemplateId) REFERENCES ProtocolImportTemplates(Id) ON DELETE CASCADE,
                UNIQUE (TemplateId, TargetField)
            );

            CREATE INDEX IF NOT EXISTS IX_ProtocolImportTemplateMappings_TemplateId
                ON ProtocolImportTemplateMappings (TemplateId);
        ";
    }
}
