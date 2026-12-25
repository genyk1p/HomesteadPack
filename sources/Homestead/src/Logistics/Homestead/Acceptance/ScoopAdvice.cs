using Homestead.Acceptance.Core;
using Homestead.UI.Core;
using Homestead.UI;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>
    /// СГ16 (todo/scoop-tz.md Х6): a body has one orbital base and it never moves, so how high to found it for a ship with a gas scoop is said
    /// before the founding — in the menu of the depot part and in the question of the founding. Said over a body with air (SCOOP_BASE) while it has no
    /// orbital base; stops nothing.
    /// </summary>
    internal static class ScoopAdvice
    {
        /// <summary>The heights for this ship to found a base at; null — nothing to say (not in orbit, no air, the base is there already).</summary>
        static ScoopBase Of(Vessel v, IRegistryCollection registry)
        {
            if (v == null || v.situation != Vessel.Situations.ORBITING || v.mainBody == null) return null;
            var b = AcceptanceConfig.ScoopBaseOf(v.mainBody.name);
            if (b == null || registry == null) return null;
            return registry.TryGetDepot(v.mainBody.name, "Orbit", out var depot) && depot != null && depot.IsEstablished ? null : b;
        }

        /// <summary>The base takes the height of its orbit's half axis (Depot.Anchor), not of this moment.</summary>
        static double AltKm(Vessel v) => (v.orbit.semiMajorAxis - v.mainBody.Radius) / 1000;

        /// <summary>The line of the part's menu: (its name, its value); null — not shown.</summary>
        internal static (string name, string value)? Row(Vessel v, IRegistryCollection registry)
        {
            var b = Of(v, registry);
            if (b == null) return null;
            var value = b.HasFloor ? Localizer.Format("#LOC_Homestead_Scoop_BaseRangeValue", Km(b.MinAltKm), Km(b.MaxAltKm))
                : Localizer.Format("#LOC_Homestead_Scoop_BaseMaxValue", Km(b.MaxAltKm));
            return (Localizer.Format(b.HasFloor ? "#LOC_Homestead_Scoop_BaseRange" : "#LOC_Homestead_Scoop_BaseMax"),
                b.Fits(AltKm(v)) ? value : Ember(value));
        }

        /// <summary>The words of the founding's question; null — nothing to say. <paramref name="fits"/> — a base on this orbit could take a scoop.</summary>
        internal static string Question(Vessel v, IRegistryCollection registry, out bool fits)
        {
            fits = true;
            var b = Of(v, registry);
            if (b == null) return null;
            fits = b.Fits(AltKm(v));
            var text = b.HasFloor ? Localizer.Format("#LOC_Homestead_Scoop_BaseQuestionRange", Km(b.MinAltKm), Km(b.MaxAltKm))
                : Localizer.Format("#LOC_Homestead_Scoop_BaseQuestion", Km(b.MaxAltKm));
            var now = Localizer.Format("#LOC_Homestead_Scoop_BaseNow", Km(AltKm(v)));
            return text + "\n" + (fits ? now : Ember(now));
        }

        static string Ember(string s) => $"<color=#{ColorUtility.ToHtmlStringRGB(HsStyle.Ember)}>{s}</color>";

        static string Km(double km) => NumberFormat.Whole(km, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"));
    }
}
