using System;
using System.Collections.Generic;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    // Where the launcher's settings live.
    //
    //   * a signed-in user: AiProtocolSettingsStore — the account's own
    //     AiProtocolSettings table, as the desktop kept them per Windows user;
    //   * a visitor without an account (guestId set — see Infrastructure/Guests):
    //     the visitor's in-memory bag only. There is no data schema to write
    //     to (the store would fail soft and hand back bare defaults), and a
    //     visitor's settings are not worth a table: they last while the
    //     visitor keeps using the site (Guests.GuestIdle), across tabs.
    //
    // Same contract as the store either way: FixedAccDate is not kept (last
    // month's date is the wrong default for this month's batch).
    internal static class AiProtocolSettingsSource
    {
        private const string Key = "aiprot.settings";

        public static AiProtocolSettings Load(string guestId)
        {
            if (guestId == null) return AiProtocolSettingsStore.Load();
            var kept = Guests.Get<AiProtocolSettings>(guestId, Key);
            if (kept == null) return new AiProtocolSettings();
            var s = Copy(kept);
            s.FixedAccDate = DateTime.Today;
            return s;
        }

        public static void Save(string guestId, AiProtocolSettings s)
        {
            if (s == null) return;
            if (guestId == null)
            {
                AiProtocolSettingsStore.Save(s);
                return;
            }
            Guests.Set(guestId, Key, Copy(s));
        }

        private static AiProtocolSettings Copy(AiProtocolSettings s)
        {
            var c = s.Clone();
            c.OperationRules = s.OperationRules == null ? null : new List<AiProtocolOperationRule>(s.OperationRules);
            return c;
        }
    }
}
