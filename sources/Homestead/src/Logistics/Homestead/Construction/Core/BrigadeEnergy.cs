namespace Homestead.Construction.Core
{
    /// <summary>Р17: where a brigade's power comes from — the node's (а, booked), its vessel's own EC (б), a cable distributor's
    /// (в, portion 7-3в: the EC of the distributor's vessel through the scenario's counter, Core/DistributorCounter).</summary>
    public enum EnergySource
    {
        Node,
        Own,
        Distributor,
    }

    /// <summary>The words of <see cref="EnergySource"/> in the part's field and in the save: node, own, distributor.</summary>
    public static class EnergySources
    {
        public const string Node = "node", Own = "own", Distributor = "distributor";

        public static string Word(EnergySource e) => e == EnergySource.Own ? Own : e == EnergySource.Distributor ? Distributor : Node;

        /// <summary>False — not one of the words (<paramref name="e"/> is then Node).</summary>
        public static bool TryParse(string word, out EnergySource e)
        {
            e = word == Own ? EnergySource.Own : word == Distributor ? EnergySource.Distributor : EnergySource.Node;
            return word == Node || word == Own || word == Distributor;
        }
    }

    /// <summary>What a brigade on the vessel's own power or kits carries from one Kerbalism step to the next (not saved: a load
    /// loses at most the one step requested before it).</summary>
    public sealed class BrigadeStep
    {
        /// <summary>The seconds of the step requested last; 0 — none waits for its check.</summary>
        public double PendingS;
        /// <summary>The share of that step's power a cable distributor gave (Р17 в: known at once, <see cref="BrigadeEnergy.Fed"/>);
        /// 1 — the power is not a distributor's.</summary>
        public double PendingShare = 1;
        /// <summary>The next step goes without a request: the battery charges (Р18).</summary>
        public bool Skip;
        /// <summary>The last checked step was not credited: «ждёт ЭЦ» until one is.</summary>
        public bool Starved;
        /// <summary>The seconds of the last step asked (for the window's hint: the battery a step needs).</summary>
        public double LastStepS;
        /// <summary>What the last uncredited step lacked: the vessel's EC, its MaterialKits.</summary>
        public bool LackEc, LackKits;
        /// <summary>The last step asked got nothing of its cable distributor (Р17 в): «ждёт ЭЦ раздатчика».</summary>
        public bool LackFeed;
        /// <summary>The game time of the last step (Brigades.Step); &lt; 0 — none since the load: a brigade Kerbalism does not step
        /// (a vessel it does not simulate) is not «working».</summary>
        public double LastStepUT = -1;
        /// <summary>The game time it last asked a step (set by Brigades.Step); &lt; 0 — never since the load: a brigade on a
        /// distributor's power counts in its demand while it asks (Distributors).</summary>
        public double LastAskUT = -1;
        /// <summary>For the tests and the bridge: steps checked, seconds asked and credited, steps not credited.</summary>
        public long Steps, Failed;
        public double AskedS, CreditedS;
        /// <summary>For the tests and the bridge: steps a distributor fed in part (&lt; 1) or not at all (Р17 в).</summary>
        public long FedShort, FedNone;
    }

    /// <summary>
    /// Р18 (ECONOMY_draft.txt 24.3; stage 7, portion 7-1в-2): how a brigade on its vessel's own EC (Р17 б) or MaterialKits (Р19 б)
    /// learns whether it had them. Each Kerbalism step (a loaded vessel's ResourceUpdate, an unloaded one's BackgroundUpdate) the
    /// brigade asks for its rates over the step; the step is credited (CP × its seconds) at the start of the NEXT step, and only if
    /// the vessel's EC and MaterialKits there are above 0 (the request was met in full). Otherwise it is not credited, and the step
    /// after goes without a request (the battery charges), the brigade «ждёт ЭЦ». Nor does it ask while either of its own is empty
    /// now (it would only burn the other with no CP — and the crew's life support with it); a producer refills the tank meanwhile,
    /// the brigade asks again at the step after. No credit beyond what was met; less only in the step where the power really ran out.
    /// A brigade with no work (or away) asks nothing and its pending step is still checked.
    /// On a cable distributor's power (Р17 в) the brigade's power is not its vessel's: the share the distributor gave is known when
    /// it asks (<see cref="Fed"/>) and its step is credited by that share; nothing given — nothing pending, no kits asked.
    /// </summary>
    public static class BrigadeEnergy
    {
        /// <summary>«Above 0» of Р18, in units of the resource: Kerbalism's emptied battery keeps a rounding residue (2,8·10⁻¹⁷ EC
        /// seen in the game), which must not count as power left.</summary>
        public const double Empty = 1e-6;

        /// <summary>
        /// One step: checks the pending one by <paramref name="ecOk"/> and <paramref name="kitsOk"/> (the vessel's own above 0 now, or
        /// not its own), then decides this one by the same. Returns the seconds credited (the pending step's, or 0); <paramref name="request"/>
        /// — ask the rates over this step of <paramref name="elapsed"/> seconds.
        /// </summary>
        public static double Advance(BrigadeStep s, bool working, bool ecOk, bool kitsOk, double elapsed, out bool request)
        {
            double credited = 0;
            s.Steps++;
            if (s.PendingS > 0)
            {
                if (ecOk && kitsOk)
                {
                    credited = s.PendingS * s.PendingShare;
                    s.CreditedS += credited;
                    s.Starved = s.LackEc = s.LackKits = false;
                }
                else
                {
                    s.Starved = true;
                    s.Skip = true;
                    s.Failed++;
                    s.LackEc = !ecOk;
                    s.LackKits = !kitsOk;
                    // the vessel's own is the reason now, not the distributor
                    s.LackFeed = false;
                }
                s.PendingS = 0;
                s.PendingShare = 1;
            }
            request = false;
            if (!working || !(elapsed > 0) || double.IsInfinity(elapsed))
                return credited;
            s.LastStepS = elapsed;
            if (s.Skip)
            {
                s.Skip = false;
                return credited;
            }
            if (!ecOk || !kitsOk)
            {
                // empty now: asking would fail and take the other in vain
                s.Starved = true;
                s.LackEc = !ecOk;
                s.LackKits = !kitsOk;
                s.LackFeed = false;
                return credited;
            }
            request = true;
            s.PendingS = elapsed;
            s.PendingShare = 1;
            s.AskedS += elapsed;
            return credited;
        }

        /// <summary>Full, as the bridge and the window read a share (a rounding residue of the counter is not «short»).</summary>
        public const double FullShare = 0.999;

        /// <summary>
        /// Р17 в: the step just asked (<see cref="Advance"/> said «request») got <paramref name="share"/> of its power from its cable
        /// distributor's counter. Its credit at the next step is that share of its seconds; none — the step is not pending at all
        /// (nothing to credit, the kits not to be asked) and the brigade «ждёт ЭЦ раздатчика» until a step it was fed is credited.
        /// </summary>
        public static void Fed(BrigadeStep s, double share)
        {
            if (double.IsNaN(share) || share < 0) share = 0;
            if (share > 1) share = 1;
            s.PendingShare = share;
            if (share < FullShare) s.FedShort++;
            if (share > 0)
            {
                s.LackFeed = false;
                return;
            }
            s.FedNone++;
            s.PendingS = 0;
            s.PendingShare = 1;
            s.Starved = true;
            s.LackFeed = true;
        }
    }
}
