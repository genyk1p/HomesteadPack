using System;
using System.Collections.Generic;

namespace Homestead.Trials.Core
{
    /// <summary>
    /// One vessel's step of Kerbalism's resource simulation, as the trial counter sees it (todo/trials-tz.md Т5 а): how much
    /// each process (its broker, named as the process) put into each resource, and how much of each resource the step threw
    /// away (more than the tanks hold: an output with an open valve, «dump»). Pure — the Harmony patches on
    /// KERBALISM.ResourceInfo.Sync fill it (TrialCounter), <see cref="CreditKg"/> says what a group gets. One object serves every
    /// vessel in turn (<see cref="Clear"/> between): called a step a vessel, it allocates nothing.
    /// </summary>
    public sealed class TrialStep
    {
        /// <summary>A tank with less room than this share of its capacity is full (the clamp leaves float dust).</summary>
        public const double FullShare = 1e-9;

        /// <summary>Processes that put anything into any tank this step (mode «all»: every process of the group must).</summary>
        public readonly HashSet<string> Producing = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<string, double>> produced =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
        readonly Dictionary<string, double> thrown = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly Dictionary<string, double> room = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly HashSet<string> full = new HashSet<string>(StringComparer.Ordinal);

        public void Clear()
        {
            Producing.Clear();
            produced.Clear();
            thrown.Clear();
            room.Clear();
            full.Clear();
        }

        /// <summary>Units of <paramref name="resource"/> the tanks can still take after this step, of <paramref name="capacity"/>
        /// (Т9: «the tank is full in …», «the tank is full»). A resource the vessel has with no capacity counts as full: nothing
        /// can go in. A resource never set here (Kerbalism keeps no ResourceInfo of it: no tank, no process asks for it) is
        /// unknown — <see cref="Explain"/> leaves it out.</summary>
        public void SetRoom(string resource, double units, double capacity)
        {
            if (!(units >= 0) || double.IsInfinity(units))
                return;
            room[resource] = units;
            if (!(capacity > 0) || units <= capacity * FullShare)
                full.Add(resource);
            else
                full.Remove(resource);
        }

        /// <summary>The broker <paramref name="process"/> moved <paramref name="amount"/> units of <paramref name="resource"/> this
        /// step (negative — took it).</summary>
        public void AddBroker(string resource, string process, double amount)
        {
            if (!(amount > 0) || double.IsInfinity(amount))
                return;
            Producing.Add(process);
            if (!produced.TryGetValue(resource, out var byProcess))
                produced[resource] = byProcess = new Dictionary<string, double>(StringComparer.Ordinal);
            byProcess.TryGetValue(process, out var was);
            byProcess[process] = was + amount;
        }

        /// <summary>Units of <paramref name="resource"/> the step put in beyond the room left and threw away.</summary>
        public void AddThrown(string resource, double amount)
        {
            if (!(amount > 0) || double.IsInfinity(amount))
                return;
            thrown.TryGetValue(resource, out var was);
            thrown[resource] = was + amount;
        }

        /// <summary>Units of <paramref name="resource"/> the group's processes that count it (TrialGroup.Counts: the group's
        /// resource, or a process's own) put in this step.</summary>
        double Made(TrialGroup group, string resource)
        {
            if (!produced.TryGetValue(resource, out var byProcess))
                return 0;
            double made = 0;
            foreach (var p in group.Processes)
                if (p.Broker != null && group.Counts(p, resource) && byProcess.TryGetValue(p.Broker, out var amount))
                    made += amount;
            return made;
        }

        /// <summary>Mode «all»: every process of the group put something in this step.</summary>
        bool EveryProcessMade(TrialGroup group)
        {
            foreach (var p in group.Processes)
                if (p.Broker == null || !Producing.Contains(p.Broker))
                    return false;
            return true;
        }

        /// <summary>
        /// Kg of the group's resource the step counts (Т5): what its processes put in, less what the step threw away of that
        /// resource (all of it charged to the group — only what entered a tank counts), never below 0; mode «all» — 0 unless
        /// every process of the group put something in. The group's resource may be several («Silicon+Aluminium+…»: their kg
        /// add up), a process may count its own (ИС-К13: kg of Hydrazine for MonoPropellant's group, the same M_min).
        /// <paramref name="kgPerUnit"/> — the resource's density, kg a unit; a resource without one counts nothing.
        /// </summary>
        public double CreditKg(TrialGroup group, Func<string, double> kgPerUnit)
        {
            if (group?.Processes == null || group.Processes.Count == 0 || group.CountedResources.Length == 0)
                return 0;
            if (group.Mode == "all" && !EveryProcessMade(group))
                return 0;
            double kg = 0;
            foreach (var resource in group.CountedResources)
            {
                var made = Made(group, resource);
                if (!(made > 0))
                    continue;
                thrown.TryGetValue(resource, out var lost);
                var units = Math.Max(0, made - lost);
                var density = kgPerUnit(resource);
                if (units > 0 && density > 0 && !double.IsInfinity(density))
                    kg += units * density;
            }
            return kg;
        }

        /// <summary>
        /// Т9: what the step did for <paramref name="group"/> — the window's reason when time stands still:
        /// <list type="bullet">
        /// <item>mode «all» with some of its processes making and some not — NotAll, the idle ones into <paramref name="missing"/>
        /// (cleared here), whatever they make;</item>
        /// <item>nothing of the group's resources made (its own and its processes' own): every one of them the step knows
        /// (<see cref="SetRoom"/>; at least one) full — Full (a process without a valve, a stock converter, KSPIE stop at a full
        /// tank), else Idle. A resource the step does not know has no tank on the vessel, so no process of it can make anything
        /// there: ГИДРАЗИН on a chemical plant with a full MonoPropellant tank and no Hydrazine tank is Full. Both known, one with
        /// room — Idle: the step cannot tell which process the vessel has;</item>
        /// <item>made and anything counted — Counted, made and all of it thrown away by the clamp — Thrown.</item>
        /// </list>
        /// <paramref name="madeKg"/> — what its processes put in before the clamp, <paramref name="creditKg"/> — what counts
        /// (<see cref="CreditKg"/>), <paramref name="roomKg"/> — kg the group's resource can still be made at this step's split
        /// before the first of its tanks is full (several resources: the one that fills first), NaN when nothing was made or the
        /// step did not say. The place (ПИ6) is the caller's: the step does not know where the vessel is.
        /// </summary>
        public TrialOutcome Explain(TrialGroup group, Func<string, double> kgPerUnit, List<TrialProcess> missing,
                                    out double madeKg, out double creditKg, out double roomKg)
        {
            madeKg = creditKg = 0;
            roomKg = double.NaN;
            missing?.Clear();
            if (group?.Processes == null || group.Processes.Count == 0 || group.CountedResources.Length == 0)
                return TrialOutcome.Idle;
            double steps = double.PositiveInfinity;   // steps like this one until the first tank fills
            bool anyKnown = false, allFull = true;   // of the resources the step knows (SetRoom)
            foreach (var resource in group.CountedResources)
            {
                if (room.ContainsKey(resource))
                {
                    anyKnown = true;
                    if (!full.Contains(resource))
                        allFull = false;
                }
                var density = kgPerUnit(resource);
                if (!(density > 0) || double.IsInfinity(density))
                    continue;
                var made = Made(group, resource);
                if (!(made > 0))
                    continue;
                madeKg += made * density;
                if (room.TryGetValue(resource, out var units))
                    steps = Math.Min(steps, units / made);
            }
            if (group.Mode == "all")
            {
                bool any = false, every = true;
                foreach (var p in group.Processes)
                {
                    if (p.Broker != null && Producing.Contains(p.Broker))
                        any = true;
                    else
                    {
                        every = false;
                        missing?.Add(p);
                    }
                }
                if (any && !every)
                    return TrialOutcome.NotAll;
                missing?.Clear();
            }
            if (!(madeKg > 0))
                return anyKnown && allFull ? TrialOutcome.Full : TrialOutcome.Idle;
            if (!double.IsInfinity(steps))
                roomKg = madeKg * steps;
            creditKg = CreditKg(group, kgPerUnit);
            return creditKg > 0 ? TrialOutcome.Counted : TrialOutcome.Thrown;
        }
    }

    /// <summary>What a step did for a group (Т9): nothing made; counted; made where it does not count (ПИ6); made but thrown away
    /// by the clamp (a full tank with an open dump valve); made while a group of mode «all» waits for another process; nothing
    /// made because every tank of the group's resource is full (no valve: the process stops).</summary>
    public enum TrialOutcome
    {
        Idle,
        Counted,
        WrongPlace,
        Thrown,
        NotAll,
        Full,
    }
}
