using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace KerbinNuclearBan
{
    /// <summary>Reputation penalties and the windows that announce them.</summary>
    public static class Penalties
    {
        /// <summary>UT of the last crash penalty per kind: one breakup sets off many explosions and debris vessels.</summary>
        private static readonly Dictionary<CargoKind, double> LastCrash = new Dictionary<CargoKind, double>();

        public static void Landing(Vessel vessel, Cargo cargo)
        {
            float amount = Settings.LandingPenalty(cargo.Worst);
            if (amount <= 0f)
                return;
            float delta = Subtract(amount, false);
            string title = Localizer.Format(TitleKey("Landing", cargo.Worst));
            string text = Localizer.Format("#KerbinNuclearBan_LandingText", vessel.GetDisplayName(), cargo.Describe(6), Lost(delta));
            Log.Info($"landing: {vessel.vesselName} ({cargo.Worst}) reputation {delta:0.#}");
            Show(title, text);
        }

        public static void Crash(string vesselName, Cargo cargo)
        {
            CargoKind kind = cargo.Worst;
            if (kind == CargoKind.Antimatter)
            {
                CrashAntimatter(vesselName, cargo);
                return;
            }
            double now = Planetarium.GetUniversalTime();
            if (Recent(kind, now))
            {
                Log.Info($"crash: {vesselName} ({kind}) is part of the disaster of {now - LastCrash[kind]:0.#} s ago, no new penalty");
                return;
            }
            // A lesser crash right after a worse one is part of the same disaster.
            foreach (KeyValuePair<CargoKind, double> worse in LastCrash)
                if (worse.Key > kind && now - worse.Value < Settings.CrashWindow && now >= worse.Value)
                {
                    Log.Info($"crash: {vesselName} ({kind}) is part of a worse disaster ({worse.Key}), no new penalty");
                    return;
                }
            float amount = Settings.CrashPenalty(kind);
            if (amount <= 0f)
                return;
            LastCrash[kind] = now;

            float delta = Subtract(amount, false);
            string title = Localizer.Format(TitleKey("Crash", kind));
            string text = Localizer.Format("#KerbinNuclearBan_CrashRadioactiveText", vesselName, cargo.Describe(6), Lost(delta));
            Log.Info($"crash: {vesselName} ({kind}) reputation {delta:0.#}");
            Show(title, text);
        }

        /// <summary>Grams of antimatter annihilated in the current disaster, and the penalty taken for it so far.</summary>
        private static double _antimatterGrams;
        private static float _antimatterTaken;
        private static bool _antimatterAtMinimum;

        /// <summary>
        /// The penalty follows the energy: every exploding part adds its antimatter to the disaster, and when the total
        /// crosses into a worse tier, the difference is taken. So one big tank counts like many small ones.
        /// </summary>
        private static void CrashAntimatter(string vesselName, Cargo cargo)
        {
            double now = Planetarium.GetUniversalTime();
            if (!Recent(CargoKind.Antimatter, now))
            {
                _antimatterGrams = 0;
                _antimatterTaken = 0f;
                _antimatterAtMinimum = false;
            }
            LastCrash[CargoKind.Antimatter] = now;
            _antimatterGrams += cargo.AntimatterGrams();

            Settings.AntimatterCrashPenalty(_antimatterGrams, out float penalty, out bool toMinimum);
            float delta;
            if (toMinimum)
            {
                if (_antimatterAtMinimum)
                    return;
                _antimatterAtMinimum = true;
                delta = Subtract(0f, true);
            }
            else
            {
                float extra = penalty - _antimatterTaken;
                if (extra <= 0f)
                    return;
                _antimatterTaken = penalty;
                delta = Subtract(extra, false);
            }

            string title = Localizer.Format(TitleKey("Crash", CargoKind.Antimatter));
            string text = Localizer.Format(toMinimum ? "#KerbinNuclearBan_CrashAntimatterText" : "#KerbinNuclearBan_CrashAntimatterSmallText",
                vesselName, cargo.Describe(6), Lost(delta), Yield(_antimatterGrams));
            Log.Info($"crash: {vesselName} antimatter {_antimatterGrams:0.###} g, reputation {delta:0.#}");
            Show(title, text);
        }

        private static bool Recent(CargoKind kind, double now) =>
            LastCrash.TryGetValue(kind, out double last) && now - last < Settings.CrashWindow && now >= last;

        /// <summary>TNT equivalent of annihilating this much antimatter with as much matter: 2 m c^2.</summary>
        private static string Yield(double grams)
        {
            double tons = grams * 1e-3 * 2.0 * 299792458.0 * 299792458.0 / 4.184e9;
            if (tons < 1000)
                return Localizer.Format("#KerbinNuclearBan_YieldTons", tons.ToString("0.#"));
            if (tons < 1e6)
                return Localizer.Format("#KerbinNuclearBan_YieldKilotons", (tons / 1e3).ToString("0.#"));
            return Localizer.Format("#KerbinNuclearBan_YieldMegatons", (tons / 1e6).ToString("0.#"));
        }

        private static string TitleKey(string what, CargoKind kind) =>
            "#KerbinNuclearBan_" + what + (kind == CargoKind.Antimatter ? "Antimatter" : kind == CargoKind.Radioactive ? "Radioactive" : "LowLevel") + "Title";

        /// <summary>Takes exactly this much (no game multipliers), or sets the minimum. Returns the change (negative).</summary>
        private static float Subtract(float amount, bool toMinimum)
        {
            Reputation rep = Reputation.Instance;
            if (rep == null)
                return 0f;
            float before = rep.reputation;
            float target = toMinimum ? -Reputation.RepRange : before - Mathf.Abs(amount);
            rep.SetReputation(target, TransactionReasons.None);
            return rep.reputation - before;
        }

        private static string Lost(float delta) =>
            Reputation.Instance == null
                ? Localizer.Format("#KerbinNuclearBan_NoReputation")
                : Localizer.Format("#KerbinNuclearBan_ReputationLost", (-delta).ToString("0.#"), Reputation.Instance.reputation.ToString("0.#"));

        public static void Show(string title, string text)
        {
            ScreenMessages.PostScreenMessage(title, 10f, ScreenMessageStyle.UPPER_CENTER);
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "KerbinNuclearBanPenalty",
                title, text, Localizer.Format("#KerbinNuclearBan_Ok"), false, HighLogic.UISkin);
        }
    }
}
