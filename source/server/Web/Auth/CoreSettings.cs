using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor.Web.Auth
{
    // The admin's variables, one row each in core.settings. Read through a small
    // cache: every request evaluates access, which needs the trial length.
    public static class CoreSettings
    {
        public const string TrialDaysKey = "trial_days";
        public const string RegistrationKey = "registration_enabled";
        public const string ApiKeyHashKey = "ai_api_key_hash";
        public const string ApiKeyHintKey = "ai_api_key_hint";
        public const string ApiKeyCreatedKey = "ai_api_key_created";
        public const string NewAccountMonthsKey = "new_account_access_months";
        public const string NewAccountEnabledKey = "new_account_access_enabled";
        public const string PriceTextKey = "price_text";
        public const string ReminderDaysKey = "expiry_reminder_days";
        public const string ReminderEmailKey = "expiry_reminder_email";
        public const string FilesMaxCountKey = "files_max_count";
        public const string FilesMaxMbKey = "files_max_mb";
        public const string FilesLimitEnabledKey = "files_limit_enabled";

        // Same as the desktop build's trial (KeyGenLogic.md: 3 days).
        public const int DefaultTrialDays = 3;

        // „Вътрешен режим“: every new account — registered or created by the AI
        // Accounting platform — gets full access (all but the admin panel) for
        // this many months from the day it is created. The office's own
        // installation (8108) runs this way; a commercial installation turns it
        // off, and then a new account is a free user on the trial.
        public const int DefaultNewAccountMonths = 12;

        // The expiry reminder shows this many days before the end date.
        public const int DefaultReminderDays = 7;

        // Read and written from requests AND from the background jobs (the
        // reminders, the exchange rates — 2026-12-06), which the API's one-at-
        // a-time gate does not cover: a read that began before a Set may hold
        // the old values, so it is kept only when no Set came in meanwhile
        // (_version); otherwise the change would seem undone until the next Set.
        private static readonly object CacheLock = new object();
        private static Dictionary<string, string> _cache;
        private static long _version;

        private static Dictionary<string, string> All
        {
            get
            {
                long version;
                lock (CacheLock)
                {
                    if (_cache != null) return _cache;
                    version = _version;
                }
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                using (var conn = CoreDb.Open())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT key, value FROM settings;";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) map[r.GetString(0)] = r.GetString(1);
                }
                lock (CacheLock)
                {
                    if (_version == version) _cache = map;
                }
                return map;
            }
        }

        public static string Get(string key, string fallback = "")
        {
            string v;
            return All.TryGetValue(key, out v) ? v : fallback;
        }

        public static void Set(string key, string value)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                if (value == null)
                {
                    cmd.CommandText = "DELETE FROM settings WHERE key = @k;";
                    cmd.Parameters.AddWithValue("@k", key);
                }
                else
                {
                    cmd.CommandText = "INSERT INTO settings (key, value) VALUES (@k, @v) " +
                                      "ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value;";
                    cmd.Parameters.AddWithValue("@k", key);
                    cmd.Parameters.AddWithValue("@v", value);
                }
                cmd.ExecuteNonQuery();
            }
            lock (CacheLock)
            {
                _version++;
                _cache = null;
            }
        }

        public static int TrialDays
        {
            get
            {
                int d;
                return int.TryParse(Get(TrialDaysKey, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out d) && d >= 0
                    ? d
                    : DefaultTrialDays;
            }
        }

        public static bool RegistrationEnabled => Get(RegistrationKey, "1") == "1";

        private static int Int(string key, int fallback, int min, int max)
        {
            int v;
            return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= min && v <= max
                ? v
                : fallback;
        }

        // SCHETI_NEW_ACCOUNT_MONTHS: the switch of a NEW installation (empty
        // settings table) — unset or 0 = off (commercial), N = internal mode
        // with N months. An installation whose admin saved the settings keeps
        // what the admin saved.
        private static int EnvNewAccountMonths
        {
            get
            {
                int m;
                return int.TryParse(Environment.GetEnvironmentVariable("SCHETI_NEW_ACCOUNT_MONTHS"), NumberStyles.Integer,
                                    CultureInfo.InvariantCulture, out m) && m > 0 && m <= 120 ? m : 0;
            }
        }

        // The number of months in the switch's field (kept while the switch is off).
        public static int NewAccountMonthsSetting
        {
            get
            {
                int stored = Int(NewAccountMonthsKey, 0, 0, 120);
                if (stored > 0) return stored;
                return EnvNewAccountMonths > 0 ? EnvNewAccountMonths : DefaultNewAccountMonths;
            }
        }

        // „Вътрешен режим“ on? Saved by the admin as its own key since
        // 2026-11-18; before that the months alone said it (0 = off) — 8108 has
        // 12 stored, so it stays on. A new installation follows the variable.
        public static bool NewAccountAccessEnabled
        {
            get
            {
                string flag = Get(NewAccountEnabledKey, "");
                if (flag.Length > 0) return flag == "1";
                string months = Get(NewAccountMonthsKey, "");
                if (months.Length > 0) return Int(NewAccountMonthsKey, 0, 0, 120) > 0;
                return EnvNewAccountMonths > 0;
            }
        }

        // What a new account gets now: the months while internal mode is on, else 0.
        public static int NewAccountMonths => NewAccountAccessEnabled ? NewAccountMonthsSetting : 0;

        // ----- „Разни“ -----

        // The price as the admin writes it („50 € на година“) — FAQ, the expiry
        // reminder, „Моят акаунт“. Empty = not shown.
        public static string PriceText => Get(PriceTextKey, "").Trim();

        // 0 = no reminder.
        public static int ReminderDays => Int(ReminderDaysKey, DefaultReminderDays, 0, 90);

        // The reminder also goes by e-mail (once per end date) when a mail server is configured.
        public static bool ReminderEmail => Get(ReminderEmailKey, "1") == "1";

        // ----- „Моите файлове“: the general limits (0 = none) -----

        public static int FilesMaxCount => Int(FilesMaxCountKey, 0, 0, 1000000);
        public static int FilesMaxMb => Int(FilesMaxMbKey, 0, 0, 1000000);

        // The switch over all of it: off = no account has a limit (its own one
        // included); the numbers stay for when it is switched on again. Not
        // saved yet → on when a general number is set.
        public static bool FilesLimitEnabled
        {
            get
            {
                string flag = Get(FilesLimitEnabledKey, "");
                if (flag.Length > 0) return flag == "1";
                return FilesMaxCount > 0 || FilesMaxMb > 0;
            }
        }

        // The activation window a new account gets: from today, for
        // NewAccountMonths months (inclusive end), or none when 0.
        public static void ApplyNewAccountWindow(UserRecord u)
        {
            int months = NewAccountMonths;
            if (months <= 0) return;
            u.ActiveFrom = DateTime.Today;
            u.ActiveTo = DateTime.Today.AddMonths(months).AddDays(-1);
        }
    }
}
