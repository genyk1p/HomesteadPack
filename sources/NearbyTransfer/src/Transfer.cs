using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KSP.Localization;
using NearbyTransfer.Core;
using UnityEngine;

namespace NearbyTransfer
{
    /// <summary>
    /// The transfer between two vessels near the active one: which vessels count, may a pair transfer (docking ports, as
    /// Transfer Port Check did for Konstruction), the resources they share and the move itself. The move goes through the
    /// game's resource requests over the whole vessel (ResourceFlowMode.ALL_VESSEL): a locked tank is not touched, and what
    /// the receiver does not take goes back to the giver.
    /// </summary>
    public static class TransferApi
    {
        /// <summary>After every move: giver, receiver, the resource's name, the amount. Homestead counts a transfer near
        /// Kerbin's surface as a landing of both vessels for its launch fee (subscribes by reflection, without a reference).</summary>
        public static event Action<Vessel, Vessel, string, double> Transferred;

        /// <summary>Resources never offered: an asteroid's or comet's ore lode.</summary>
        static readonly HashSet<string> Blacklist = new HashSet<string> { "ResourceLode" };

        /// <summary>Port states that count as free: ready, closed behind a shield (it can be opened) and just undocked.
        /// Docked, acquiring and attached in the editor are taken; a part on the port's face too, whatever the state says
        /// (<see cref="Covered"/>).</summary>
        static readonly HashSet<string> FreeStates = new HashSet<string> { "Ready", "Disabled", "Disengage" };

        static readonly HashSet<string> HandlerFailures = new HashSet<string>();

        /// <summary>The resource's name for the window: the display name without the grammatical gender mark of the Russian
        /// translation («Жидкое топливо^N»).</summary>
        public static string Title(PartResourceDefinition d) =>
            d == null ? "" : Regex.Replace(d.displayName ?? d.name ?? "", @"\^[A-Za-z]{1,3}\b", "");

        public static bool Transferable(PartResourceDefinition d) =>
            d != null && d.resourceFlowMode != ResourceFlowMode.NO_FLOW && d.isVisible && !Blacklist.Contains(d.name);

        /// <summary>Loaded vessels within <paramref name="radius"/> metres of the active one, with a transferable resource; the
        /// active vessel first, then by distance.</summary>
        public static List<(Vessel vessel, double distance)> Nearby(double radius)
        {
            var list = new List<(Vessel, double)>();
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null) return list;
            Vector3d here = active.GetWorldPos3D();
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.state == Vessel.State.DEAD || v.vesselType == VesselType.Flag
                    || v.vesselType == VesselType.SpaceObject)
                    continue;
                double d = v == active ? 0 : Vector3d.Distance(here, v.GetWorldPos3D());
                if (d > radius || !Resources(v).Any()) continue;
                list.Add((v, d));
            }
            return list.OrderBy(x => x.Item1 == active ? 0 : 1).ThenBy(x => x.Item2).ToList();
        }

        /// <summary>The transferable resources the vessel has tanks for.</summary>
        public static IEnumerable<PartResourceDefinition> Resources(Vessel v)
        {
            var seen = new HashSet<int>();
            foreach (Part p in v.parts)
                foreach (PartResource r in p.Resources)
                    if (r.maxAmount > 0 && seen.Add(r.info.id) && Transferable(r.info))
                        yield return r.info;
        }

        /// <summary>The resources both vessels have tanks for, by display name.</summary>
        public static List<PartResourceDefinition> Shared(Vessel a, Vessel b)
        {
            var inB = new HashSet<int>(Resources(b).Select(r => r.id));
            return Resources(a).Where(r => inB.Contains(r.id)).OrderBy(r => Title(r), StringComparer.CurrentCulture).ToList();
        }

        /// <summary>The resource in the vessel's unlocked tanks (what a transfer reaches) and whether some tank is locked.</summary>
        public static void Sum(Vessel v, int id, out double amount, out double capacity, out bool someLocked)
        {
            amount = capacity = 0;
            someLocked = false;
            foreach (Part p in v.parts)
                foreach (PartResource r in p.Resources)
                {
                    if (r.info.id != id) continue;
                    if (!r.flowState)
                    {
                        someLocked = true;
                        continue;
                    }
                    amount += r.amount;
                    capacity += r.maxAmount;
                }
        }

        /// <summary>Why the two vessels may not transfer; null when they may (a shipyard on either, or a pair of free docking
        /// ports that could dock).</summary>
        public static string Refusal(Vessel a, Vessel b)
        {
            if (a == null || b == null)
                return Localizer.Format("#LOC_NearbyTransfer_PickTwo");
            if (a == b)
                return Localizer.Format("#LOC_NearbyTransfer_Same");
            if (HasShipyard(a) || HasShipyard(b))
                return null;
            List<PortSpec> pa = FreePorts(a), pb = FreePorts(b);
            if (pa.Count == 0)
                return WithRule(Localizer.Format("#LOC_NearbyTransfer_NoFreePort", a.GetDisplayName()));
            if (pb.Count == 0)
                return WithRule(Localizer.Format("#LOC_NearbyTransfer_NoFreePort", b.GetDisplayName()));
            if (TransferRules.AnyPairDocks(pa, pb))
                return null;
            return WithRule(Localizer.Format("#LOC_NearbyTransfer_NoMatch", a.GetDisplayName(), Describe(pa), b.GetDisplayName(),
                Describe(pb)));
        }

        static string WithRule(string reason) =>
            reason + " " + Localizer.Format(Settings.ShipyardModules.Count > 0 ? "#LOC_NearbyTransfer_RuleShipyard" : "#LOC_NearbyTransfer_Rule");

        static bool HasShipyard(Vessel v) =>
            Settings.ShipyardModules.Count > 0
            && v.parts.Any(p => p.Modules.Cast<PartModule>().Any(m => Settings.ShipyardModules.Contains(m.moduleName)));

        static List<PortSpec> FreePorts(Vessel v) =>
            v.FindPartModulesImplementing<ModuleDockingNode>()
                .Where(p => FreeStates.Contains(p.state) && !Covered(p))
                .Select(p => new PortSpec(p.nodeType, p.gendered, p.genderFemale))
                .ToList();

        /// <summary>A part stands on the port's docking face: nothing can dock there (player's decision 2026-12-12, А). The game's
        /// state alone does not tell: at a load such a port is «PreAttached», but a part an engineer puts on it in flight leaves it
        /// «Ready» until the vessel loads again (ModuleDockingNode listens only to another port put on it), and the same ship was
        /// refused before the work and allowed after it.</summary>
        static bool Covered(ModuleDockingNode p) => p.referenceNode != null && p.referenceNode.attachedPart != null;

        static string Describe(List<PortSpec> ports)
        {
            string male = Localizer.Format("#LOC_NearbyTransfer_Male"), female = Localizer.Format("#LOC_NearbyTransfer_Female");
            return string.Join(", ", ports.Select(p => p.Describe(male, female)).Distinct().OrderBy(s => s, StringComparer.Ordinal));
        }

        /// <summary>
        /// Move up to <paramref name="amount"/> of the resource from <paramref name="giver"/> to <paramref name="receiver"/> now,
        /// checks left to the caller. Returns what moved; what the receiver did not take goes back to the giver. Fires
        /// <see cref="Transferred"/> when something moved.
        /// </summary>
        public static double MoveNow(Vessel giver, Vessel receiver, PartResourceDefinition res, double amount)
        {
            if (giver == null || receiver == null || res == null || giver == receiver || amount <= TransferRules.Tolerance
                || giver.rootPart == null || receiver.rootPart == null)
                return 0;
            double taken = giver.rootPart.RequestResource(res.id, amount, ResourceFlowMode.ALL_VESSEL);
            if (taken <= TransferRules.Tolerance)
                return 0;
            double stored = 0;
            try
            {
                stored = Math.Max(0, -receiver.rootPart.RequestResource(res.id, -taken, ResourceFlowMode.ALL_VESSEL));
            }
            finally
            {
                // What the receiver did not take goes back, also when storing threw: the giver must not lose it.
                double back = taken - stored;
                if (back > TransferRules.Tolerance)
                {
                    double returned = -giver.rootPart.RequestResource(res.id, -back, ResourceFlowMode.ALL_VESSEL);
                    if (back - returned > TransferRules.Tolerance)
                        Log.Error($"{back - returned} {res.name} of «{giver.GetDisplayName()}» did not fit back after a transfer to "
                                  + $"«{receiver.GetDisplayName()}» and is lost");
                }
            }
            if (stored > TransferRules.Tolerance)
                Fire(giver, receiver, res.name, stored);
            return stored;
        }

        /// <summary>For scripts (the MCP bridge): the window's checks — both vessels near the active one, a pair that may
        /// transfer, a resource both have — then the whole <paramref name="amount"/> at once. Returns what moved, or the
        /// refusal in <paramref name="why"/>.</summary>
        public static double Move(Vessel giver, Vessel receiver, string resource, double amount, out string why)
        {
            why = null;
            var near = Nearby(TransferOptions.Radius).Select(x => x.vessel).ToList();
            if (giver == null || receiver == null || !near.Contains(giver) || !near.Contains(receiver))
            {
                why = Localizer.Format("#LOC_NearbyTransfer_NotNear", TransferOptions.Radius);
                return 0;
            }
            why = Refusal(giver, receiver);
            if (why != null) return 0;
            PartResourceDefinition res = Shared(giver, receiver).FirstOrDefault(r => r.name == resource);
            if (res == null)
            {
                why = Localizer.Format("#LOC_NearbyTransfer_NoCommon");
                return 0;
            }
            double moved = MoveNow(giver, receiver, res, amount);
            if (moved <= TransferRules.Tolerance)
                why = Localizer.Format("#LOC_NearbyTransfer_NothingMoved");
            return moved;
        }

        static void Fire(Vessel giver, Vessel receiver, string resource, double amount)
        {
            var handlers = Transferred;
            if (handlers == null) return;
            foreach (Action<Vessel, Vessel, string, double> h in handlers.GetInvocationList())
            {
                try
                {
                    h(giver, receiver, resource, amount);
                }
                catch (Exception e)
                {
                    string key = h.Method.DeclaringType?.FullName + "." + h.Method.Name;
                    if (HandlerFailures.Add(key))
                        Log.Error($"a handler of Transferred ({key}) failed (logged once): {e}");
                }
            }
        }
    }
}
