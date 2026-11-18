using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SchetiSalesConvertor
{
    // Per-user UI state that is NOT business data: which toolbar sections are
    // collapsed, and anything else of that kind later.
    //
    // A flat key=value file in %AppData%\SchetiSalesConvertor\ui.cfg rather
    // than the DB, for two reasons. It is not per-client — a user who
    // collapsed the mass-setter strip wants it collapsed for every client —
    // and putting it in scheti.db would mean a schema bump (and therefore a
    // pre-migration backup for every user) for something that does not
    // survive a reinstall anyway. Losing this file costs a user one click.
    //
    // Every read fails soft: a missing, unreadable or garbled file yields the
    // caller's default and never throws.
    public static class UiPreferences
    {
        private const string AppFolderName = "SchetiSalesConvertor";
        private const string FileName = "ui.cfg";

        // ===== keys =====
        public const string SalesToolbarCollapsed = "sales.toolbar.collapsed";

        private static Dictionary<string, string> _cache;

        private static string FilePath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(appData, AppFolderName), FileName);
            }
        }

        private static Dictionary<string, string> Load()
        {
            if (_cache != null) return _cache;

            _cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return _cache;

                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    _cache[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch { /* a corrupt prefs file is not worth a dialog */ }

            return _cache;
        }

        private static void Save()
        {
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                var sb = new StringBuilder();
                sb.Append("# Scheti Sales Convertor - UI state. Safe to delete.\n");
                foreach (var kv in Load())
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { /* read-only profile: the setting just does not persist */ }
        }

        public static bool GetBool(string key, bool fallback)
        {
            string raw;
            if (!Load().TryGetValue(key, out raw)) return fallback;
            return raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static void SetBool(string key, bool value)
        {
            Load()[key] = value ? "1" : "0";
            Save();
        }

        public static int GetInt(string key, int fallback)
        {
            string raw;
            if (!Load().TryGetValue(key, out raw)) return fallback;
            int n;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                ? n : fallback;
        }

        public static void SetInt(string key, int value)
        {
            Load()[key] = value.ToString(CultureInfo.InvariantCulture);
            Save();
        }
    }
}
