using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Homestead.Ships;
using Homestead.Ships.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// An edit of a ship of the store in the VAB / SPH (todo/refit-tz.md Р5–Р12; rules
    /// tools/wolf_economy/economy/rules_refit.txt): «Изменить» opens the craft of the store in the editor (<see cref="BeginRefit"/>),
    /// «Строить правку» counts the edit (Ships/Core/RefitRules.cs) and queues it (<see cref="QueueRefit"/>): the difference is taken
    /// at once, the scrap above it is given when the edit is done, its work is a line of the ship department's queue; until then
    /// the craft of the store stays the old one, the new one waits in <see cref="refitCrafts"/>.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>The craft of each ship being edited, until its edit is done (Р5).</summary>
        readonly Dictionary<string, ConfigNode> refitCrafts = new Dictionary<string, ConfigNode>();
        /// <summary>What edits of a broken save had taken (a ship «refitting» without its line or its craft): given back at the
        /// first update with the module on (Р5, refit-C10-r2).</summary>
        double refitRefundDue;
        const string RefitCraftFile = "Homestead_refit.craft";

        #region Refusals and the lock
        /// <summary>Why «Изменить» is grey for this ship now (РЕД1), or null.</summary>
        public string RefitRefusal(string id)
        {
            if (!Finances.Enabled) return T("Off");
            if (unreadShipyard != null) return T("LoadFailed");
            var s = Yard.Find(id);
            if (s == null) return T("NotInList");
            if (HighLogic.LoadedSceneIsEditor) return T("RefitFromEditor");   // refit-C3-r2: no editor -> editor
            if (RefitSession.ShipId == id) return T("RefitLocked");
            switch (s.State)
            {
                case ShipState.Ready: break;
                case ShipState.RollingOut:
                case ShipState.OnPad:
                case ShipState.Launching:
                    return T("RefitFromPad");
                default:
                    return T("RefitBusy");
            }
            // No logging here: the ships window asks twice a second (ShipRefusal logs; a rollout's click reaches it).
            var craft = Craft(id);
            if (craft == null) return T("NoCraft");
            var missing = MissingParts(craft);
            // refit-C16-r2: an item the editor would drop would be «removed» for nothing
            missing.AddRange(ShipCopies.MissingItems(craft).Where(x => !missing.Contains(x)));
            return missing.Count > 0 ? T("MissingParts", string.Join(", ", missing)) : null;
        }

        /// <summary>The ship whose edit is open in the editor: no rollout, maintenance or scrap (refit-C3-r2).</summary>
        string RefitLock(string id) => RefitSession.ShipId != null && RefitSession.ShipId == id ? T("RefitLocked") : null;
        #endregion

        #region Begin (Р6)
        /// <summary>
        /// «Изменить» (РЕД1, Р6): the craft of the store — a flown ship's topped up as it will roll out (РК-К3, РЕД16) — goes to
        /// a file of the save and the editor of its building loads it; the session remembers the craft of the store before the
        /// top-up. Null when the editor is loading, else why not.
        /// </summary>
        public string BeginRefit(string id)
        {
            string why = RefitRefusal(id);
            if (why != null) return why;
            var s = Yard.Find(id);
            var craft = Craft(id);
            string path;
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "Ships");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, RefitCraftFile);
                AsRolledOut(s, craft).Save(path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: the craft of «{s.Name}» not written for the editor: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            RefitSession.Begin(s, craft);
            try
            {
                var facility = s.Sph ? EditorFacility.SPH : EditorFacility.VAB;
                HighLogic.CurrentGame.editorFacility = facility;
                // as the Space Center's building click does before the editor (the editor scene reads the game saved now)
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                EditorDriver.StartAndLoadVessel(path, facility);
            }
            catch (Exception e)
            {
                RefitSession.End("the editor did not start");   // the ship is not left locked
                Debug.LogError($"[Homestead] refit: the editor for «{s.Name}» did not start: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            return null;
        }
        #endregion

        #region Count and queue (Р7)
        /// <summary>Why «Строить правку» is refused now (Р7 п. 1), or null.</summary>
        string RefitBuildRefusal(ShipEntry s)
        {
            if (!RefitSession.Active) return T("RefitStale");
            if (!Finances.Enabled) return T("Off");
            if (unreadShipyard != null) return T("LoadFailed");
            if (s == null) return T("NotInList");
            if (s.State != ShipState.Ready || (Craft(s.Id) == null ? null : ShipCopies.Flat(Craft(s.Id))) != RefitSession.StoreText || s.Flown != RefitSession.Flown
                || s.Serviced != RefitSession.Serviced || s.TopUpPrice != RefitSession.TopUpPrice)
                return T("RefitStale");
            if (!RefitSession.Taken || RefitSession.Old == null) return T("RefitStale");
            return null;
        }

        /// <summary>The edit as it stands in the editor now: the old copies (with the window's switches) against the ship.</summary>
        internal RefitResult RefitPreview(ShipConstruct ship, out List<RefitCopy> news, out List<ShipCopies.RefitPlace> places)
        {
            var s = Yard.Find(RefitSession.ShipId);
            news = ShipCopies.NewCopies(ship, out places);
            if (s == null || RefitSession.Old == null) return null;
            return RefitRules.Compare(ShipRules, RefitSession.OldWithSwitches(), news, ShipCopies.UnitCosts(), s.Flown, s.Serviced);
        }

        /// <summary>
        /// «Строить правку» (Р7): the editor's ship against the session's old copies. The same craft (but its name) — nothing,
        /// a new name only renames (РЕД2 а); else the craft of the store after the edit is built, the difference taken
        /// (ФН16: refused when the account can not take it), and the edit queued — without work it is done at once. Returns
        /// "queued ID", "done ID", "renamed", "no changes"; null with <paramref name="why"/> when refused. A failure after the money
        /// was taken gives it back.
        /// </summary>
        public string QueueRefit(ShipConstruct ship, out string why)
        {
            string id = RefitSession.ShipId;
            var s = Yard.Find(id);
            why = RefitBuildRefusal(s);
            if (why != null) return null;
            // круг «serial» (СЕР5, Cr2-18): the launcher pieces of the edited ship counted first — the craft's module costs and the
            // price below take their series; their numbers go into the edit's craft, a launcher changed by the edit without marks
            var series = Homestead.Ships.Series.SeriesRegistry.Refresh(ship);
            ShipCopies.ClearMarks(ship);
            var craft = ship.SaveShip();
            if (craft == null)
            {
                why = T("NoCraft");
                return null;
            }
            Homestead.Ships.Series.SeriesRegistry.WriteMarks(craft, ship.parts, series);
            string typed = EditorLogic.fetch?.shipNameField?.text;
            if (!string.IsNullOrEmpty(typed)) ship.shipName = typed;
            string name = string.IsNullOrEmpty(ship.shipName) ? s.Name : ship.shipName;
            string oldName = s.Name;   // an edit done at once renames the entry (FinishRefit) before the career event
            // The craft's text stays the same, yet it is an edit: «Заменить новой» alone (a worn part for a new one), or a variant
            // the editor made on loading — Kerbalism's setups filled into empty slots (SetupDelta): the window showed their price,
            // building it buys them; a player who does not want them sets the slot to «None».
            bool replacing = RefitSession.OldWithSwitches().Any(c => c.Replace);
            bool sameText = ShipCopies.RefitText(craft) == RefitSession.OpenedText;
            bool loadVariant = sameText && !replacing
                               && RefitPreview(ship, out _, out _)?.New.Any(x => x.Kind == RefitKind.Variant) == true;
            // the crew tab of the edit (null — the editor's default: the kept seating stays); taken even when the craft is the same
            var editSeats = EditedSeats(craft, name);
            if (sameText && !replacing && !loadVariant)
            {
                if (editSeats != null)
                {
                    s.Seats = editSeats;   // only the crew changed: the craft (and its part ids) is the same
                    Changed();
                }
                if (name == s.Name)
                {
                    RefitSession.End("no changes");
                    return "no changes";
                }
                // РЕД2 а: only the name — in the record and in the craft (the ship flies with the craft's name, refit-C13-r2)
                Debug.Log($"[Homestead] refit: «{s.Name}» renamed «{name}»");
                s.Name = name;
                crafts[id].SetValue("ship", name, true);
                RefitSession.End("renamed");
                Changed();
                return "renamed";
            }
            var r = RefitPreview(ship, out _, out var places);
            double pay = r.PayNow;
            why = pay >= 0.5 ? QueueRefusal(pay) : null;   // ФН16 on what is taken: an edit that gives money back is never short
            if (why != null) return null;
            int noRecord = ShipCopies.RefitCraft(ship, craft, RefitSession.Store, r, places, RefitSession.OldNodes, Now());
            if (noRecord > 0)
                Debug.LogWarning($"[Homestead] refit: «{name}»: {noRecord} copies without the record module (they recover at today's price)");
            craft.SetValue("ship", name, true);
            ShipNumbers(ship, out _, out double dry, out double full);
            var after = new ShipEntry
            {
                Name = name, DryMass = dry, FullMass = full, Sph = EditorDriver.editorFacility == EditorFacility.SPH,
                Flown = r.Flown, Serviced = r.Serviced,
                // the edit's seating replaces the kept one when the edit is done; null — kept as it is
                Seats = editSeats,
            };
            bool paid = false, done = false;
            try
            {
                if (pay >= 0.5)
                {
                    AllowNegativeAccount();
                    OwnFunds(-pay);
                    paid = true;
                    AddJournal(new MoneyLine
                    {
                        Time = Now(), Article = "rocket", Amount = -pay,
                        Note = T("RefitJournal", name, Money(r.A), Money(r.B)),
                    });
                }
                why = Yard.QueueRefit(id, paid ? pay : 0, r.Credit, r.Work, after, out done);
                if (why != null) throw new InvalidOperationException(why);
                if (!done) refitCrafts[id] = craft;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] refit: queueing the edit of «{s.Name}» failed (paid {paid}): {e}");
                if (s.State == ShipState.Refitting) Yard.Cancel(id);   // the line out again: the ship as it was
                refitCrafts.Remove(id);
                if (paid)
                {
                    OwnFunds(pay);
                    AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = pay, Note = s.Name });
                }
                why = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                return null;
            }
            // Cr2-15: the edited cargo rocket as a one-way rocket — its draft waits for the edit to be done (RefitDone)
            NotePendingRouteDraft(id, ship, series, EditorDriver.editorFacility == EditorFacility.SPH);
            if (done)
            {
                // applied after the money is settled: a failure here must not give back the money of an applied edit
                crafts[id] = craft;
                try
                {
                    RefitDone(s);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] refit: the edit of «{s.Name}» is applied, its finishing failed: {e}");
                }
            }
            Debug.Log($"[Homestead] refit: «{name}» {(done ? "done at once" : "queued")}: A {r.A:F2}, B {r.B:F2}, taken {pay:F2}, " +
                      $"credit {r.Credit:F2}, work {r.Work:F3} t; kept {r.New.Count(x => x.Kind != RefitKind.New)}, new " +
                      $"{r.New.Count(x => x.Kind == RefitKind.New)}, new parts {r.NewParts} (to hull {r.ToHull}), removed {r.Old.Count(x => x.Removed)}; same set {r.SameSet}, flown " +
                      $"{r.Flown}, serviced {r.Serviced}");
            Diagnostics.CareerEvents.Fire("refit_queued", () => Diagnostics.CareerEvents.F("id", id, "name", name, "from", oldName,
                "done_at_once", done, "a", r.A, "b", r.B, "taken", pay, "credit", r.Credit, "work_t", r.Work,
                "kept", r.New.Count(x => x.Kind != RefitKind.New), "new", r.New.Count(x => x.Kind == RefitKind.New),
                "removed", r.Old.Count(x => x.Removed), "flown", r.Flown, "serviced", r.Serviced,
                "new_parts", r.NewParts, "to_hull", r.ToHull));   // КЛ6, КЛВ4
            RefitSession.End(done ? "done" : "queued");
            Changed();
            return (done ? "done " : "queued ") + id;
        }

        /// <summary>The edit is done (its line, or at once without work): the craft of the store is the new one, the ship takes
        /// its record after the edit, the scrap above А is given (РЕД9, РЕД18).</summary>
        void RefitDone(ShipEntry s)
        {
            ApplyPendingRouteDraft(s.Id);   // Cr2-15: the edited rocket's draft replaces the old one
            if (refitCrafts.TryGetValue(s.Id, out var c))
            {
                crafts[s.Id] = c;
                refitCrafts.Remove(s.Id);
            }
            else if (s.State == ShipState.Refitting)
            {
                // the line finished but the edit's craft is gone: the edit is dropped — its money back, the ship as it was
                double back = Yard.Cancel(s.Id);
                Debug.LogError($"[Homestead] refit: the edit of «{s.Name}» finished without its craft — dropped, {back:F0} back");
                if (back >= 0.5)
                {
                    OwnFunds(back);
                    AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = back, Note = T("RefitDropped") });
                }
                ScreenMessages.PostScreenMessage(T("RefitDroppedSay", Money(Math.Max(0, back))), 10f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            double credit = Yard.FinishRefit(s);
            if (credit >= 0.5)
            {
                OwnFunds(credit);
                AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = credit, Note = T("RefitJournalCredit", s.Name) });
            }
            Debug.Log($"[Homestead] refit: «{s.Name}» edited: {credit:F2} given, edits since the list {s.RefitSpent:F2}");
            Diagnostics.CareerEvents.Fire("refit_done", () => Diagnostics.CareerEvents.F("id", s.Id, "name", s.Name, "credit", credit,
                "spent_since_list", s.RefitSpent));
        }

        /// <summary>What edits of a broken save had taken, given back (Р5): with the module on and the account there.</summary>
        void PayRefitRefundDue()
        {
            if (refitRefundDue < 0.5 || Funding.Instance == null) return;
            double back = refitRefundDue;
            refitRefundDue = 0;
            OwnFunds(back);
            AddJournal(new MoneyLine { Time = Now(), Article = "rocket", Amount = back, Note = T("RefitDropped") });
            ScreenMessages.PostScreenMessage(T("RefitDroppedSay", Money(back)), 10f, ScreenMessageStyle.UPPER_CENTER);
            Debug.LogWarning($"[Homestead] refit: {back:F0} of edits lost with a broken save given back");
        }
        #endregion

        #region Without dialogs (MCP, Р12)
        /// <summary>«Изменить» without the window: "" when the editor is loading, else why not. From the space center only, as the
        /// ships' window begins it (the window is there and in the editor, where an edit is refused): begun from the flight, the
        /// editor kept the flight's FloatingOrigin and AmbienceControl, a NullReferenceException each frame (seen 2026-11-21).</summary>
        public string McpBeginRefit(string id) =>
            HighLogic.LoadedScene != GameScenes.SPACECENTER ? "MCP: an edit begins from the space center only (scene " + HighLogic.LoadedScene + ")"
            : BeginRefit(id) ?? "";

        /// <summary>The edit in the editor now, as text: <paramref name="replaceIds"/> — numbers (persistentId) of old copies to
        /// replace with new ones, «,»-separated.</summary>
        public string McpRefitPreview(string replaceIds)
        {
            var ship = EditorLogic.fetch?.ship;
            if (!RefitSession.Active || ship == null) return "no edit open";
            if (!RefitSession.Taken) return "the old copies are not taken yet";
            SetReplace(replaceIds);
            var r = RefitPreview(ship, out var news, out _);
            var s = Yard.Find(RefitSession.ShipId);
            if (r == null || s == null) return "no ship of the store for the edit";
            var c = CultureInfo.InvariantCulture;
            string F(double v) => v.ToString("0.####", c);
            double scrapAfter = RefitRules.ScrapAfter(ShipRules, r, news, ShipCopies.UnitCosts(), ShipCopies.RecoveryFactor(RefitSession.Store));
            return $"kept {r.New.Count(x => x.Kind == RefitKind.Kept)}, variant {r.New.Count(x => x.Kind == RefitKind.Variant)}, " +
                   $"new {r.New.Count(x => x.Kind == RefitKind.New)}, new parts {r.NewParts} (to hull {r.ToHull}), removed {r.Old.Count(x => x.Removed)}, " +
                   $"replaced {r.Old.Count(x => x.Replaced)}; " +
                   $"A {F(r.A)} (new {F(r.NewCost)}, surcharge {F(r.Surcharge)}, resources added {F(r.ResourcesAdded)}, moved service " +
                   $"{F(r.MovedService)}, pad service {F(r.PadService)}); B {F(r.B)} (scrap {F(r.Scrap)}, removed resources " +
                   $"{F(r.RemovedResources)}, drained {F(r.ResourcesBack)}); pay {F(r.PayNow)}, credit {F(r.Credit)}; work {F(r.Work)} t " +
                   $"(moved {F(r.MovedWork)}, pad {F(r.PadWork)}, series cut {F(r.SeriesCut)}); same set {r.SameSet}; after: flown {r.Flown}, serviced {r.Serviced}, " +
                   $"service {F(r.ServiceAfter)} / {F(r.ServiceAfterWork)} t; scrap after {F(scrapAfter)}, now {F(ScrapValue(s))}";
        }

        /// <summary>«Строить правку» without the windows: the editor's tests at once (a warning passes), then the edit. Returns
        /// "queued ID" / "done ID" / "renamed" / "no changes" / "refused: …".</summary>
        public string McpQueueRefit(string replaceIds)
        {
            var ship = EditorLogic.fetch?.ship;
            if (!RefitSession.Active || ship == null || ship.parts.Count == 0) return "refused: no edit open";
            if (!RefitSession.Taken) return "refused: the old copies are not taken yet (a second after the editor loads)";
            SetReplace(replaceIds);
            bool sph = EditorDriver.editorFacility == EditorFacility.SPH;
            string site = sph ? "Runway" : "LaunchPad";
            var tests = LimitTests(ship, null, sph, site);
            tests.Add(new PreFlightTests.ExperimentalPartsAvailable(ship));
            tests.Add(NuclearCargo.Test(NuclearCargo.OfParts(ship.parts)));
            tests.Add(Construction.FrameCargo.Test(Construction.FrameCargo.OfParts(ship.parts)));   // D-9
            string failed = FirstFailed(tests);
            if (failed != null) return "refused: " + failed;
            string r = QueueRefit(ship, out string why);
            return r ?? "refused: " + why;
        }

        static void SetReplace(string replaceIds)
        {
            RefitSession.Replace.Clear();
            foreach (var part in (replaceIds ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (uint.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
                    RefitSession.Replace.Add(id);
        }
        #endregion
    }
}
