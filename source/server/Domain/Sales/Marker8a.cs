namespace SchetiSalesConvertor
{
    // Row 3 field 8 — the "8a" marker of дневник продажби.
    //
    // V3.0 of the BMScety format inserted this slot between ZVOP_50 (field 7)
    // and DO_All (field 9); it was the reason for the version bump and stayed
    // unwritten until now. It flags a supply under **чл.163а ЗДДС** (обратно
    // начисляване / reverse charge), where the SUPPLIER issues the invoice with
    // no VAT and the RECIPIENT self-charges:
    //
    //   01 — Приложение №2, част I  — отпадъци и цветни метали
    //   02 — Приложение №2, част II — зърнени и технически култури
    //
    // Two digits, not one: the licensed purchases module already emits this
    // same field (IPurchaseEmitDocument.K8a, seeded from PurchaseTreatment ids
    // 5 and 6) as "01"/"02", and both lanes write into the same file family.
    // The grid accepts the lazy "1"/"2" and normalises on the way in, so the
    // user never has to remember the padding.
    //
    // Consumed by OutputGenerator.BuildRow3 / BuildProdColumns. Opt-in per
    // client via ClientPreferences.Has8aTreatment — see Form1's 8a setter.
    public static class Marker8a
    {
        public const string None = "";
        public const string NonFerrous = "01";   // отпадъци / цветни метали
        public const string Grain = "02";        // зърнени и технически култури

        // Grid dropdown captions. Index 0 is the "clear it" choice.
        public const string NoneCaption = "—";
        public const string NonFerrousCaption = "01 — отпадъци / цветни метали";
        public const string GrainCaption = "02 — зърнени / технически култури";

        // "1", "01", " 1 ", "1." → "01"; "2", "02" → "02"; anything else → "".
        // Deliberately forgiving on input and strict on output: whatever reaches
        // the file is one of exactly three values.
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return None;

            string s = raw.Trim();

            // Accept the dropdown captions verbatim so a value round-tripping
            // through the combo column normalises the same way as typed input.
            if (s == NonFerrousCaption) return NonFerrous;
            if (s == GrainCaption) return Grain;
            if (s == NoneCaption) return None;

            // Strip a leading zero so "01"/"1" collapse to the same token.
            s = s.TrimStart('0');
            if (s == "1") return NonFerrous;
            if (s == "2") return Grain;
            return None;
        }

        // True when the raw text is something the user is allowed to leave in
        // the cell: blank, or a value that normalises to a real marker. Used by
        // Form1's strict-validation tint.
        public static bool IsValidInput(string raw)
        {
            return string.IsNullOrWhiteSpace(raw) || Normalize(raw) != None;
        }

        // True when a normalised value actually marks a чл.163а supply — the
        // condition that rewrites the Row 3 amount slots.
        public static bool IsSet(string normalized)
        {
            return normalized == NonFerrous || normalized == Grain;
        }

        public static string Caption(string normalized)
        {
            if (normalized == NonFerrous) return NonFerrousCaption;
            if (normalized == Grain) return GrainCaption;
            return NoneCaption;
        }
    }
}
