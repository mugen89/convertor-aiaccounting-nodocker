namespace SchetiSalesConvertor
{
    // Per-client preference/flag bag. Persisted as a SINGLE row per client
    // in the ClientPreferences table (UNIQUE on ClientId). Owned by
    // Client.Preferences — always non-null on a constructed Client (defaults
    // come from the property initialisers below).
    //
    // ===== Expansion policy =====
    //   * Adding a new flag = add a property here with a sane default + a
    //     column to the ClientPreferences table. New columns must be added
    //     via ALTER TABLE ... ADD COLUMN (SQLite doesn't support
    //     "ADD COLUMN IF NOT EXISTS"; the next time we add one we'll wrap
    //     it in a column-existence check helper). Always provide a DEFAULT
    //     so existing rows backfill cleanly.
    //   * Removing a flag = leave the column in place (defensive); just stop
    //     reading/writing it from C#. A dedicated migration can drop it
    //     later if anyone cares.
    //   * Renaming = treat as remove + add.
    //
    // The class is intentionally separated from Client itself so that
    // version-conditional flag sets don't clutter the Client surface, and
    // so the DB table can grow without touching the main Clients schema.
    public class ClientPreferences
    {
        // 0 = not yet persisted. We don't actually need the Id (UNIQUE on
        // ClientId is the natural key) but keeping a row PK aligns with the
        // pattern used by every other table in this repo.
        public long Id { get; set; }

        // ===== Form1 "Diff. base" column controls =====
        // The Diff_Base_Bool grid column flips an output flag (T/F at Row 3
        // col 6 in the BMScety file). Per-row editable historically — but
        // accidental flips have real downstream consequences, so we now gate
        // the column behind a per-client lock plus a configurable default.
        //
        //   DiffBaseDefaultValue — seed value applied to every imported row
        //                          when the importer runs. Defaults to false.
        //   DiffBaseLocked       — when true (the safe default), the grid
        //                          column is ReadOnly and the toolbar setter
        //                          (btnApplyDiffBase + chkDiffBase) is
        //                          disabled. Inexperienced users can't toggle
        //                          the flag by mistake.
        public bool DiffBaseDefaultValue { get; set; } = false;
        public bool DiffBaseLocked { get; set; } = true;

        // ===== Row 3 field 8 — the "8a" чл.163а marker =====
        // Opt-in, OFF for every existing and new client. Reverse-charge sales
        // (отпадъци/цветни метали, зърнени култури) are rare enough that the
        // column and its setter would be noise on a normal client's grid, so
        // both stay hidden until this is ticked in ClientSettingsForm.
        //
        // When true, Form1 appends the read/write "8a" grid column (it is NOT
        // part of any import preset or of the client's ColumnPreferences) and
        // shows the 8a setter frame in the toolbar. Marking a row rewrites its
        // Row 3 amount slots — see Marker8a and OutputGenerator.BuildProdColumns.
        public bool Has8aTreatment { get; set; } = false;
    }
}
