using System;
using System.Collections;
using System.Collections.Generic;
using Homestead.Discovery.Core;
using Homestead.Surveys;
using UnityEngine;

namespace Homestead.Discovery
{
    /// <summary>
    /// Kerbalism's side of a discovery's data (todo/discovery-tz.md ДС-3, ДС-6): the two subjects of a body — its telescope's and
    /// close-up's —, what is left of them and what came home, the writing of their files on a vessel's drives. Kerbalism is reached
    /// by reflection, with the members the biome survey found (Surveys/SurveyScience). Nothing here throws to the caller.
    /// </summary>
    internal static class DiscoveryScience
    {
        internal const string Telescope = "HomesteadDiscoveryTelescope", Near = "HomesteadDiscoveryNear";

        static readonly HashSet<string> Said = new HashSet<string>(StringComparer.Ordinal);

        static void Once(string key, string text)
        {
            if (Said.Count < 50 && Said.Add(key)) Debug.LogError(Discoveries.Log + text);
        }

        /// <summary>Kerbalism keeps the discoveries' data (else Homestead counts shares of its own, ДС-12).</summary>
        internal static bool Ready => SurveyScience.Ready();

        /// <summary>What Kerbalism knows of a body's data by both ways.</summary>
        internal struct BodyData
        {
            /// <summary>The subjects read (false — not yet: Kerbalism's database not loaded, or no experiment).</summary>
            public bool Known;
            /// <summary>The science of the whole body.</summary>
            public double Whole;
            public double TelescopeLeft, NearLeft, TelescopeHome, NearHome;
            /// <summary>Science a MB of each subject's file.</summary>
            public double TelescopePerMb, NearPerMb;

            /// <summary>The science not yet written anywhere.</summary>
            public double Left => Known ? DiscoveryStore.Left(TelescopeLeft, NearLeft, Whole) : 0;
            public bool Delivered => Known && DiscoveryStore.Delivered(TelescopeHome, NearHome, Whole);
            /// <summary>The shares of the body's data, 0–1: written anywhere, come home.</summary>
            public double WrittenShare => Known && Whole > 0 ? 1 - Left / Whole : 0;
            public double HomeShare => Known && Whole > 0 ? Math.Min(1, (TelescopeHome + NearHome) / Whole) : 0;
        }

        /// <summary>The subject of <paramref name="experiment"/> at the body (its own space high above it, not the vessel's place);
        /// null — none.</summary>
        static object Subject(string experiment, CelestialBody body)
        {
            var info = SurveyScience._expInfo.Invoke(null, new object[] { experiment });
            if (info == null)
            {
                Once("no " + experiment, $"Kerbalism has no experiment «{experiment}» (Discovery/Experiments.cfg not loaded?) — no data of discoveries");
                return null;
            }
            var situation = SurveyScience._situation.Invoke(new object[]
                { body.flightGlobalsIndex, Enum.Parse(SurveyScience._scienceSituation, "InSpaceHigh"), -1 });
            return SurveyScience._subject.Invoke(null, new[] { info, situation });
        }

        /// <summary>The name of a topic of the science department for the player: the data of a body not known yet do not name it
        /// (ОН19). <paramref name="id"/> — Kerbalism's subject («HomesteadDiscoveryTelescope@UsirInSpaceHigh»); another's — its title.</summary>
        internal static string TopicTitle(string id, string title)
        {
            const string place = "InSpaceHigh";
            int at = id?.IndexOf('@') ?? -1;
            if (at <= 0 || !id.EndsWith(place, StringComparison.Ordinal)) return title;
            string experiment = id.Substring(0, at), body = id.Substring(at + 1, id.Length - at - 1 - place.Length);
            if (experiment != Telescope && experiment != Near || !Discoveries.Hidden(body)) return title;
            try
            {
                return UnknownTopic(experiment, body);
            }
            catch (Exception e)
            {
                // the science intake calls this: it must get its title whatever happens
                Once("topic " + e.GetType().Name, $"the title of «{id}» not made: {e}");
                return title;
            }
        }

        static string UnknownTopic(string experiment, string body)
        {
            var star = Discoveries.TheSky.StarOf(body);
            return KSP.Localization.Localizer.Format("#LOC_Homestead_Discovery_Topic" + (experiment == Telescope ? "Telescope" : "Near"),
                star == null ? "?" : Discoveries.Title(star.Name));
        }

        /// <summary>Test (MCP): science of the body's data come home at once (Kerbalism's SubjectData.RetrieveScience).</summary>
        internal static string Deliver(string experiment, string name, double points)
        {
            var body = FlightGlobals.GetBodyByName(name);
            var subject = body == null || !Ready ? null : Subject(experiment, body);
            if (subject == null) return "no subject";
            foreach (var m in subject.GetType().GetMethods())
                if (m.Name == "RetrieveScience" && m.GetParameters().Length == 4)
                    return "credited " + m.Invoke(subject, new object[] { points, false, null, null });
            return "no RetrieveScience";
        }

        internal static BodyData Read(string name)
        {
            var d = new BodyData();
            var body = FlightGlobals.GetBodyByName(name);
            if (body == null || !Ready) return d;
            try
            {
                object tel = Subject(Telescope, body), near = Subject(Near, body);
                if (tel == null || near == null)
                {
                    Once("subject " + name, $"Kerbalism has no subject of the discovery of {name} — its data cannot be gathered");
                    return d;
                }
                var t = SurveyScience.State(tel);
                var n = SurveyScience.State(near);
                if (!t.Known || !n.Known) return d;
                d.Known = true;
                d.Whole = t.MaxValue;
                d.TelescopeLeft = t.RemainingTotal;
                d.NearLeft = n.RemainingTotal;
                d.TelescopeHome = t.RetrievedInKsc;
                d.NearHome = n.RetrievedInKsc;
                d.TelescopePerMb = t.PerMB;
                d.NearPerMb = n.PerMB;
            }
            catch (Exception e)
            {
                Once("read " + e.GetType().Name, $"the data of {name} not read: {e}");
            }
            return d;
        }

        /// <summary>
        /// Writes science <paramref name="points"/> of the body's data on the vessel's drives (loaded or not; not the private ones of
        /// other experiments), as much as they have room for. Returns the science written; less than asked — no room; below zero — a
        /// failure (in KSP.log).
        /// </summary>
        internal static double Write(Vessel v, string experiment, string name, double points)
        {
            var body = FlightGlobals.GetBodyByName(name);
            if (v == null || body == null || !(points > 0) || !Ready) return -1;
            try
            {
                var subject = Subject(experiment, body);
                if (subject == null) return -1;
                double perMb = SurveyScience.State(subject).PerMB;
                var vd = SurveyScience._vesselData.Invoke(null, new object[] { v });
                if (!(perMb > 0) || vd == null || !(SurveyScience._drives.Invoke(null, new[] { vd, (object)false }) is IEnumerable drives))
                {
                    Once("drives", $"the data of {name} not written on «{v.vesselName}»: Kerbalism says nothing of its drives ({(vd == null ? "no vessel data" : $"{perMb} science a MB")})");
                    return -1;
                }
                double left = points / perMb, written = 0;
                foreach (var drive in drives)
                {
                    if (drive == null) continue;
                    double mb = Math.Min(left, (double)SurveyScience._capacity.Invoke(drive, null));
                    if (!(mb > 0) || !(bool)SurveyScience._record.Invoke(drive, new[] { subject, mb, true, (object)false })) continue;
                    written += mb;
                    left -= mb;
                    if (left <= 0) break;
                }
                return written * perMb;
            }
            catch (Exception e)
            {
                Once("write " + e.GetType().Name, $"the data of {name} not written on «{v.vesselName}»: {e}");
                return -1;
            }
        }

        /// <summary>The vessel's drives have room for more data (nothing known of them — yes).</summary>
        internal static bool Room(Vessel v)
        {
            try
            {
                var vd = SurveyScience._vesselData.Invoke(null, new object[] { v });
                if (vd == null || !(SurveyScience._drives.Invoke(null, new[] { vd, (object)false }) is IEnumerable drives)) return true;
                foreach (var drive in drives)
                    if (drive != null && (double)SurveyScience._capacity.Invoke(drive, null) > 0.001) return true;
                return false;
            }
            catch (Exception e)
            {
                Once("room " + e.GetType().Name, $"the drives of «{v.vesselName}» not read: {e}");
                return true;
            }
        }
    }
}
