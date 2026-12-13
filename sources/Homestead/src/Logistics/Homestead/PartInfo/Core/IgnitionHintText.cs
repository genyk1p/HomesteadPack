using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// Круг «ign» (todo/eng-tz.md Э2в; rules_ign.txt ИП7, ИП10, ИП13): what the engine's passport of ignitions means now, under
    /// the numbers Kerbalism's engine failures (KEF) write in the part's «Reliability» info. The passport rated_ignitions is per
    /// flight (until the maintenance), the wear of the maintenance counts from the bench life life_ignitions, and a throttle to 0
    /// and back is a new ignition. Groups of lines with an empty line between them, a hint under its line indented
    /// (ProcessRates.Indent; the rule «многострочный текст» of the homestead-ui skill). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class IgnitionHintText
    {
        /// <summary>A passport of one ignition a flight (ИП10, ИП13): first stages of round «ign» (ДК1), and upper stages too —
        /// the Able, the Agena «Hadar» — so its group says «ignites once a flight», not «a first stage».</summary>
        public const int OneBurn = 1;
        /// <summary>Upper stages and landers (ДК2: 2..7 a flight, ign-r2-B1, B8): every start of the main engine counts, so
        /// trims go on RCS, and a lander serviced at one end of its trip only wants «quality».</summary>
        public const int FewMax = 7;

        /// <summary>A variant of the part (a B9PartSwitch subtype) with its own passport: its title as the part's window shows
        /// it, its passport (0 or less — no limit) and the passport with «quality».</summary>
        public struct Variant
        {
            public string Title;
            public int Rated, Quality;

            public Variant(string title, int rated, int quality)
            {
                Title = title;
                Rated = rated;
                Quality = quality;
            }
        }

        /// <summary>
        /// The hint for a passport <paramref name="rated"/> (above 0; else null): <paramref name="life"/> — the bench life
        /// from the part's config (0 or less — no field: its line is left out), <paramref name="ratedQuality"/> — the passport
        /// with «quality» (Kerbalism's EffectiveIgnitions). <paramref name="text"/> gives the line of a key with its arguments
        /// (Localizer.Format in the game). <paramref name="variants"/> — the part's variants when their passports differ (Able 1,
        /// Ablestar 50; the info is built once, the variant chosen is not seen in it): the head lists each variant's passport
        /// and the groups that depend on the passport come once per passport, under the titles of its variants (todo/eng-tz.md,
        /// Э2в); null, or one passport for all — the part's own groups.
        /// </summary>
        public static string Build(int rated, int life, int ratedQuality, Func<string, object[], string> text,
                                   IList<Variant> variants = null)
        {
            if (rated <= 0 || text == null) return null;
            string T(string key, params object[] args) => text(key, args);
            string Sub(string key, params object[] args) => ProcessRates.Indent(ProcessRates.GroupIndent, T(key, args));
            bool byVariant = variants != null && variants.Select(v => Math.Max(0, v.Rated)).Distinct().Count() > 1;
            var groups = new List<string>();
            var head = new List<string> { T("Head") };
            if (byVariant)
            {
                head.Add(T("Variants"));
                foreach (var v in variants)
                    head.Add(v.Rated > 0 ? Sub("Variant", v.Title, v.Rated) : Sub("VariantNone", v.Title));
            }
            if (life > 0) head.Add(T("Life", life));
            groups.Add(string.Join("\n", head));
            groups.Add(T("Zero") + "\n" + Sub("ZeroTip"));
            groups.Add(T("Classic") + "\n" + Sub("ClassicTip"));
            if (!byVariant)
            {
                var own = PassportGroup(rated, ratedQuality, T, Sub);
                if (own != null) groups.Add(own);
            }
            else
                // variants of one passport share a group, in the order the part lists them
                foreach (var same in variants.Where(v => v.Rated > 0).GroupBy(v => v.Rated))
                {
                    var group = PassportGroup(same.Key, same.First().Quality, T, Sub);
                    if (group != null)
                        groups.Add(T("VariantsOf", string.Join(", ", same.Select(v => v.Title).ToArray())) + "\n" + group);
                }
            return string.Join("\n\n", groups);
        }

        /// <summary>The group that depends on the passport: once a flight (ИП10, ИП13), upper stages and landers (2..7), or
        /// none (a ship engine).</summary>
        static string PassportGroup(int rated, int quality, Func<string, object[], string> t, Func<string, object[], string> sub)
        {
            if (rated == OneBurn)
                return t("One", new object[0]) + "\n" + sub("OneService", new object[0]) + "\n" + sub("OneQuality", new object[] { quality });
            if (rated > 0 && rated <= FewMax)
                return t("FewRcs", new object[0]) + "\n" + sub("FewRcsTip", new object[0]) + "\n" + t("FewLander", new object[0]) + "\n" +
                       sub("FewLanderTip", new object[] { quality });
            return null;
        }
    }
}
