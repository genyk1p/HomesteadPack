using System;
using System.Collections.Generic;
using Homestead.Finance.Core;
using KSP.Localization;

namespace Homestead.Finance
{
    /// <summary>
    /// Launch fee per takeoff: settings, the game events the rules need (docking, separation, crew boarding,
    /// rollout) and booking. Moved from BureaucracyFix 0.3.0 (Ф-8): booking goes through <see cref="Book"/> into the month's
    /// launch fees of FinanceScenario (paid on payday, ФН2 step 2), set up by LaunchFeeSetup.
    /// </summary>
    internal static class LaunchFees
    {
        /// <summary>Set up (rates from the model, events subscribed) and the finance module on — off, nothing is counted
        /// (todo/finance-module-tz.md, part 6: LaunchFees.Enabled = false, otherwise Report would log a lost fee on every
        /// takeoff), and a vessel in the air when it comes back on owes nothing for that time (LaunchFeeModule).</summary>
        public static bool Enabled => Ready && Finances.Enabled;

        internal static bool Ready;

        public static readonly FeeRates Rates = new FeeRates();

        /// <summary>Adds a fee to the month's launch fees (FinanceScenario): (SPH rate?, funds) -> booked?</summary>
        public static Func<bool, int, bool> Book;

        /// <summary>Rollout fees whose vessel had no module yet (persistentId -> fee and the number of its payday).</summary>
        private static readonly Dictionary<uint, KeyValuePair<double, int>> PendingRollout = new Dictionary<uint, KeyValuePair<double, int>>();

        /// <summary>Kerbal name -> persistentId of the vessel the kerbal went EVA from.</summary>
        private static readonly Dictionary<string, uint> EvaOrigin = new Dictionary<string, uint>();

        private static readonly HashSet<Guid> FailedVessels = new HashSet<Guid>();

        private static Handlers _handlers;

        public static void Subscribe()
        {
            // KSP's EventData.Add reads the handler's Target (evt.Target.GetType()): a static method throws there,
            // so the handlers are instance methods of one object, kept for the whole game.
            _handlers = new Handlers();
            GameEvents.onPartCouple.Add(_handlers.OnCouple);
            GameEvents.onPartCoupleComplete.Add(_handlers.OnCoupleComplete);
            GameEvents.onPartDeCoupleNewVesselComplete.Add(_handlers.OnSplit);
            GameEvents.onVesselsUndocking.Add(_handlers.OnSplit);
            GameEvents.onCrewOnEva.Add(_handlers.OnEva);
            GameEvents.onCrewTransferred.Add(_handlers.OnCrewTransferred);
            GameEvents.onVesselRecoveryProcessing.Add(_handlers.OnRecovering);
        }

        private sealed class Handlers
        {
            public void OnCouple(GameEvents.FromToAction<Part, Part> a) => LaunchFees.OnCouple(a);
            public void OnCoupleComplete(GameEvents.FromToAction<Part, Part> a) => LaunchFees.OnCoupleComplete(a);
            public void OnSplit(Vessel original, Vessel created) => LaunchFees.OnSplit(original, created);
            public void OnEva(GameEvents.FromToAction<Part, Part> a) => LaunchFees.OnEva(a);
            public void OnCrewTransferred(GameEvents.HostedFromToAction<ProtoCrewMember, Part> a) => LaunchFees.OnCrewTransferred(a);
            public void OnRecovering(ProtoVessel pv, KSP.UI.Screens.MissionRecoveryDialog dialog, float score) => LaunchFees.OnRecovering(pv);
        }

        public static LaunchFeeModule Module(Vessel v)
        {
            return v == null ? null : v.FindVesselModuleImplementing<LaunchFeeModule>();
        }

        /// <summary>
        /// Who pays: career only; not kerbals on EVA ("a kerbal in a suit is not
        /// a vessel"), flags, asteroids and comets, nor vessels without a command part — debris cannot be flown,
        /// and a stage thrown up by an explosion must not be charged.
        /// </summary>
        public static bool Applies(Vessel v, LaunchFeeModule m)
        {
            if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode != Game.Modes.CAREER)
                return false;
            if (v.isEVA || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject)
                return false;
            return m != null && m.HasCommand;
        }

        // ------------------------------------------------------------ rollout (Г5)

        /// <summary>Rollout fee (booked by LaunchFeeSetup on OnVesselRollout): it becomes the deposit of the vessel's first takeoff.
        /// payday — the number of the payday that pays it.</summary>
        public static void Rollout(ShipConstruct ship, double fee, int payday)
        {
            Vessel v = ship != null && ship.parts != null && ship.parts.Count > 0 ? ship.parts[0].vessel : null;
            if (v == null)
                v = FlightGlobals.ActiveVessel;   // T24: the rolled-out vessel is the active one at this event
            if (v == null)
            {
                FinanceLog.Error($"launch fee: rollout of {ship?.shipName} has no vessel: its deposit {fee:N0} is booked but not "
                                 + "counted — the first takeoff pays in full");
                return;
            }
            LaunchFeeModule m = Module(v);
            if (m != null)
            {
                m.Logic.Rollout(fee, payday);
                m.MarkKnown();
            }
            else
            {
                PendingRollout[v.persistentId] = new KeyValuePair<double, int>(fee, payday);
            }
        }

        /// <summary>A rollout booked before the vessel had its module goes onto it. Also called as the module saves: the game's
        /// point of «revert to launch» may be saved before the module's first physics frame, and a deposit left out of it would
        /// be lost after the revert (the first takeoff paid in full, a recovery giving nothing back). Returns whether it took one.</summary>
        public static bool TakeRollout(Vessel v, LaunchFeeModule m)
        {
            if (PendingRollout.Count == 0 || !PendingRollout.TryGetValue(v.persistentId, out var pending))
                return false;
            PendingRollout.Remove(v.persistentId);
            m.Logic.Rollout(pending.Key, pending.Value);
            m.MarkKnown();
            return true;
        }

        // ------------------------------------------------------------ recovery without a takeoff (todo/rollout-refund-tz.md)

        /// <summary>A vessel recovered (sold, put into the list of ships, from the pad, the runway or anywhere) with a rollout
        /// deposit no confirmed takeoff counted: the deposit is given back whole — out of the month's launch fees before its
        /// payday, onto the account after it (FinanceScenario.RefundLaunchFee); a message on screen and a line in KSP.log.
        /// Also with the finance module switched off (Ready, not Enabled): a deposit booked while it was on stays in the month's
        /// launch fees (switching off does not clear them), and the first payday after switching back on would charge it.</summary>
        private static void OnRecovering(ProtoVessel pv)
        {
            if (!Ready || pv == null || HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode != Game.Modes.CAREER)
                return;
            string name = pv.vesselName;
            double deposit;
            int payday;
            try
            {
                deposit = TakeDeposit(pv, out payday);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: recovery of {name}: its rollout deposit not read, nothing given back: {e}");
                return;
            }
            if (!(deposit > 0))
                return;
            var s = FinanceScenario.Instance;
            if (s == null)
            {
                FinanceLog.Error($"launch fee: recovery of {name}: rollout deposit {deposit:N0} NOT given back (no finance scenario)");
                return;
            }
            DepositRefund r;
            try
            {
                r = s.RefundLaunchFee(name, deposit, payday);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: recovery of {name}: rollout deposit {deposit:N0} NOT given back: {e}");
                return;
            }
            double back = r.FromMonth + r.ToAccount;
            FinanceLog.Info($"launch fee: {name} recovered without a takeoff: rollout deposit {deposit:N0} (payday {payday}, next "
                            + $"{s.NextPaydayNumber}) given back — {r.FromMonth:N0} out of the month's launch fees (now "
                            + $"{s.LaunchFeesMonth:N0}), {r.ToAccount:N0} onto the account"
                            + (r.Missing > 0 ? $"; {r.Missing:N0} NOT given back: the month's launch fees held less" : ""));
            if (r.Missing > 0)
                FinanceLog.Error($"launch fee: {name}: {r.Missing:N0} of its rollout deposit not found in the month's launch fees");
            if (!(back > 0))
                return;
            try
            {
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Finance_LaunchFee_Refund", name,
                    ((int)Math.Round(back)).ToString("N0")), 8f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception e)
            {
                FinanceLog.Warning($"launch fee: refund message failed (the deposit is given back): {e.Message}");
            }
        }

        /// <summary>The deposit of a vessel being recovered, taken off it (it keeps none): from its live module (a rollout not
        /// taken yet goes onto it first), else a rollout still waiting for the module, else the module's saved state.</summary>
        private static double TakeDeposit(ProtoVessel pv, out int payday)
        {
            payday = 0;
            Vessel v = pv.vesselRef;
            LaunchFeeModule m = Module(v);
            if (m != null)
            {
                TakeRollout(v, m);
                return m.Logic.TakeRefund(out payday);
            }
            if (PendingRollout.TryGetValue(pv.persistentId, out var pending))
            {
                PendingRollout.Remove(pv.persistentId);
                payday = pending.Value;
                return Math.Max(0, pending.Key);
            }
            ConfigNode node = pv.vesselModules?.GetNode(nameof(LaunchFeeModule));
            if (node == null)
                return 0;
            var saved = new LaunchFeeLogic(Rates);
            if (!saved.Load(node.GetValue))
                return 0;
            double deposit = saved.TakeRefund(out payday);
            saved.Save((k, val) => node.SetValue(k, val, true));   // the snapshot keeps none either
            return deposit;
        }

        // ------------------------------------------------------------ transfers below 1 km (Г2)

        /// <summary>A resource transfer, docking or crew transfer involving v. Counts only below 1 km over Kerbin.</summary>
        public static void Transfer(Vessel v, string reason)
        {
            if (!Enabled || v == null || !HighLogic.LoadedSceneIsFlight)
                return;
            LaunchFeeModule m = Module(v);
            if (m == null || !Applies(v, m))
                return;
            if (v.mainBody != FlightGlobals.GetHomeBody() || v.radarAltitude >= LaunchFeeLogic.TransferBelowM)
                return;
            m.PendingTransfer = reason;
        }

        private static void OnCouple(GameEvents.FromToAction<Part, Part> a)
        {
            if (!Enabled)
                return;
            try
            {
                // KSP keeps the target's vessel and destroys the other one: carry its state over.
                LaunchFeeModule from = Module(a.from?.vessel), to = Module(a.to?.vessel);
                if (from != null && to != null && from != to)
                    to.Logic.Absorb(from.Logic);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: docking not counted: {e}");
            }
        }

        private static void OnCoupleComplete(GameEvents.FromToAction<Part, Part> a)
        {
            if (Enabled)
                Transfer(a.to?.vessel, "docking");
        }

        private static void OnEva(GameEvents.FromToAction<Part, Part> a)
        {
            if (!Enabled || a.from == null || a.to == null || a.to.protoModuleCrew.Count == 0 || a.from.vessel == null)
                return;
            EvaOrigin[a.to.protoModuleCrew[0].name] = a.from.vessel.persistentId;
        }

        private static void OnCrewTransferred(GameEvents.HostedFromToAction<ProtoCrewMember, Part> a)
        {
            if (!Enabled || a.host == null || a.from?.vessel == null || a.to?.vessel == null)
                return;
            Vessel from = a.from.vessel, to = a.to.vessel;
            if (!from.isEVA || to.isEVA)
                return; // a transfer inside one vessel, or a kerbal leaving
            bool known = EvaOrigin.TryGetValue(a.host.name, out uint origin);
            EvaOrigin.Remove(a.host.name);
            if (known && origin == to.persistentId)
                return; // back aboard the same vessel
            Transfer(to, $"{a.host.name} boarded from another vessel");
        }

        // ------------------------------------------------------------ separation on the ground (Г9)

        private static void OnSplit(Vessel original, Vessel created)
        {
            if (!Enabled)
                return;
            LaunchFeeModule m0 = Module(original), m1 = Module(created);
            if (m0 == null || m1 == null)
                return;
            if (m0.Logic.Phase == Phase.Ground)
            {
                m0.PendingSplit = 1;
                m1.PendingSplit = 2;
                return;
            }
            if (m0.Logic.Phase == Phase.Pending)
                m0.Companions.Add(created);   // left the ground with it: flown if its liftoff is confirmed (mark E1)
            // Г7: where the lifting parts recorded for the takeoff went (decided now: they may be destroyed before
            // the takeoff is confirmed).
            List<uint> ids = m0.Logic.LiftParts;
            bool liftsToNew = ids.Count > 0 && created.parts.Exists(p => p != null && ids.Contains(p.persistentId));
            bool liftsStay = ids.Count > 0 && original.parts.Exists(p => p != null && ids.Contains(p.persistentId));
            if (m1.Logic.InheritTakeoff(m0.Logic))
            {
                // Г3: separated during the takeoff (a rocket off a winged sled, a booster) — it carries on that takeoff.
                m1.MarkKnown();
                m1.Companions.Add(original);   // whichever confirms the liftoff marks the other flown too
                if (liftsStay)
                    m1.Logic.LiftPartsSeparated = true;
                FinanceLog.Info($"launch fee: {created.vesselName} separated from {original.vesselName} during its takeoff: "
                         + "they share it, the first to rise 100 m above the leave point pays it");
            }
            if (liftsToNew && (m0.Logic.Phase == Phase.Pending || m0.Logic.WingWatch))
                m0.Logic.LiftPartsSeparated = true;
        }

        // ------------------------------------------------------------ booking

        /// <summary>Books a fee the logic already counted as paid; a failed booking is logged every time with the
        /// amount lost (the logic does not charge that takeoff again).</summary>
        public static void Report(Vessel v, Charge c)
        {
            // a sample round trip of a cargo route adds its full fee (Б9), whatever the deposit paid
            Routes.Samples.Takeoff(v, c.Kind, c.Fee);
            int amount = (int)Math.Round(c.Amount);
            string rate = c.Sph ? "SPH" : "VAB";
            if (amount > 0)
            {
                bool booked;
                try
                {
                    booked = Book != null && Book(c.Sph, amount);
                }
                catch (Exception e)
                {
                    FinanceLog.Error($"launch fee: booking failed: {e}");
                    booked = false;
                }
                if (!booked)
                {
                    FinanceLog.Error($"launch fee: {c.Kind} of {v.vesselName}: {amount:N0} at the {rate} rate NOT booked into "
                              + "the month's launch fees, this fee is lost");
                    return;
                }
            }
            FinanceLog.Info($"launch fee: {c.Kind}, {v.vesselName}, {rate} (lift {c.LiftRatio:P0} of weight), {c.MassT:0.0} t -> "
                     + $"fee {c.Fee:N0}, counted before {c.CountedBefore:N0}, charged {amount:N0}");
            string text;
            if (c.Kind == "wings dropped")
                text = Localizer.Format("#LOC_Homestead_Finance_LaunchFee_Wings", amount.ToString("N0"), c.MassT.ToString("0.0"));
            else if (amount > 0)
                text = Localizer.Format(c.CountedBefore > 0 ? "#LOC_Homestead_Finance_LaunchFee_Extra" : "#LOC_Homestead_Finance_LaunchFee",
                    amount.ToString("N0"), rate, c.MassT.ToString("0.0"), c.CountedBefore.ToString("N0"));
            else
                text = Localizer.Format("#LOC_Homestead_Finance_LaunchFee_Covered", rate, c.MassT.ToString("0.0"), c.CountedBefore.ToString("N0"));
            try
            {
                ScreenMessages.PostScreenMessage(text, 8f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception e)
            {
                FinanceLog.Warning($"launch fee: screen message failed (the fee is booked): {e.Message}");
            }
        }

        /// <summary>An error in the module: logged once per vessel, the flight goes on.</summary>
        public static void ModuleFailed(Vessel v, Exception e)
        {
            if (v != null && FailedVessels.Add(v.id))
                FinanceLog.Error($"launch fee: tracking {v.vesselName} failed, its takeoffs may go unpaid: {e}");
        }
    }
}
