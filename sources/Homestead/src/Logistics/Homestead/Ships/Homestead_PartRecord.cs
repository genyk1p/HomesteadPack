using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// What the money rules need to know about one copy of a part (todo/finance-module-tz.md Ф-12, Ф-16а г; rules ФН35, mark
    /// E1). Module Manager puts it on every part (GameData/Homestead/Finance/PartRecord.cfg); it only carries saved fields —
    /// in the part, in the craft of a ship in the list, and in the snapshot of an item stored in a container (the item keeps
    /// them when it is taken out and put on another ship). The fields are written straight into the nodes by
    /// <see cref="ShipCopies"/>: the price when a ship is queued, the mark at a confirmed liftoff, the mended nodes when a
    /// flown ship's maintenance is done.
    /// In the editor it is also the price module of experience (step 3, Ф-16, Ф-16а, Ф-17): it adds the markup of the part's
    /// work at the counter of now, and a container adds the markup of its stored items (ShipCopies.EditorCost); outside the
    /// editor it adds nothing, so a snapshot and the stock recovery see today's price. Its label in the part's menu shows the
    /// counter and the markup.
    /// </summary>
    public class Homestead_PartRecord : PartModule, IPartCostModifier
    {
        /// <summary>The copy was on a ship at a confirmed liftoff (or on a ship first seen off Kerbin's ground).</summary>
        [KSPField(isPersistant = true)]
        public bool flown;

        /// <summary>The copy came out of an edit of a ship of the store (todo/refit-tz.md Р1, rules РЕД13) without leaving the
        /// Space Center: its recovery and scrap count it as flown, at distance factor 1, and the maintenance charges its whole
        /// share only when that share is above the least one — wear above it or a critical failure —, else nothing (РЕД14,
        /// РК-К9). Not «flown»: that mark is also «counted» for experience
        /// (ShipCopies.Experience.cs), and the copy's first liftoff still counts it.</summary>
        [KSPField(isPersistant = true)]
        public bool refit;

        /// <summary>What was paid for the copy's dry part when its ship was queued, funds (invariant «R» text); empty — never
        /// paid through the list (a ship launched past it, a part made in flight).</summary>
        [KSPField(isPersistant = true)]
        public string paid = "";

        /// <summary>What its resources cost when its ship was queued — the ship's craft does not change in the list, so the
        /// same as the game took at the rollout (Ф26 = А); empty — no such field.</summary>
        [KSPField(isPersistant = true)]
        public string paidRes = "";

        /// <summary>The level of its resources when its ship was first queued, «name=amount;…» (Ф28 А: a flown ship's rollout
        /// tops its tanks up to it); empty — never queued.</summary>
        [KSPField(isPersistant = true)]
        public string resFirst = "";

        /// <summary>Failure nodes mended by the maintenance on Kerbin (Э9а, «Module:type;…», ShipCopies.ResetNodes; also a node
        /// broken in the craft of a ship queued new, ShipCopies.ResetNew): their
        /// mod's Apply(false) runs once the ship is in flight and unpacked; an entry that found no module to apply stays for
        /// the next load, the rest is cleared.</summary>
        [KSPField(isPersistant = true)]
        public string repairOnStart = "";

        /// <summary>The part's staging as it stood on the launch site — «istg,sqor,sidx,launch,fired»: istg, sqor, sidx of a
        /// craft (inverseStage, manualStageOffset, inStageIndex), the launch it was kept on (Part.launchID: the parts of one
        /// launch share it) and 1 once a stage of that launch fired (the numbers are final then: a load on the launch site
        /// after it — F9, «Fly» back to it — keeps them); empty — not seen there. In flight the game pulls the stage numbers of the parts
        /// left down to the stages left (Part.UpdateStageability: inverseStage above StageManager.StageCount is set to it): a
        /// ship that flew all its stages comes back with every part in stage 0, and the list's craft of it would fire them all
        /// at once (seen in the game 2026-11-14: a Flea's booster and parachute in one stage after it was stored and serviced).
        /// The list takes the numbers back from here (ShipCopies.RestoreLaunchStages).</summary>
        [KSPField(isPersistant = true)]
        public string launchStage = "";

        /// <summary>The part's rotation in the editor, as the craft of its last rollout holds it — «x,y,z,w,VAB|SPH,launch»: the
        /// craft's own «rot» text (the world rotation in the editor), the launch site's editor (the frame of that rotation) and
        /// the launch (Part.launchID); empty — not known (a rollout before Homestead 0.8.108, a part the rollout could not match
        /// in its craft, an item stored in an inventory). Written at every rollout (ShipCopies.StampLaunch, from
        /// ShipConstruction.ShipConfig). The store (StorageRecovery.CraftOf) turns the vessel so that a part of the root's
        /// launch stands as here — the ship comes into the editor as it was built, whatever its root: a rocket whose root is
        /// a coupler put upside down stood upside down in the VAB when only the root was set upright (player's report
        /// 2026-12-03, todo/storage-upside-down-tz.md). A part put on in flight from an inventory brings its old value with
        /// another launch, which the store skips.</summary>
        [KSPField(isPersistant = true)]
        public string editorRot = "";

        /// <summary>For the career log only (item 14 of todo/dev-next-2026-11-15.md): the id of the ship of the list this copy
        /// was rolled out with (its last rollout; empty — a rollout past the list, or never rolled out since Homestead
        /// 0.8.39). Written at every rollout (ShipCopies.StampLaunch); the log's launch, recovery and storing lines tell by it
        /// which ship of the list a vessel is. Since 0.8.140 the one-way route reads it too: the transporter finds the draft of
        /// its rocket by it (and checks every copy is of that ship), the finance scenario keeps a draft while a vessel has it.</summary>
        [KSPField(isPersistant = true)]
        public string shipId = "";

        /// <summary>Круг «serial» (todo/serial-tz.md Н-5; rules СЕР10): the key of the launcher this copy belongs to (the series of
        /// FinanceScenario.Series); empty — not a launcher's copy. Set by «Merge» of a launcher of the rocket folder (with a copy
        /// number), «Load» of a launcher's own craft (no number: it is opened to be edited) and «Save launcher» (no number); the
        /// list sorts the copies into pieces at queueing (stage 2). Rides in the craft, the list and the store; an Alt copy and a
        /// symmetry copy carry it too (the editor clones the part with its fields); taken off an item put into an inventory.</summary>
        [KSPField(isPersistant = true)]
        public string launcher = "";

        /// <summary>The copy number of the launcher on its ship (rules СЕР10): a connected piece of copies with one key and one
        /// number is one copy of the launcher; 0 — no number (the launcher's own craft).</summary>
        [KSPField(isPersistant = true)]
        public int launcherInst;

        /// <summary>For the career log only: «0» — the copy has not left the ground since its last rollout, «1» — it has (set
        /// by LaunchFeeModule.MarkFlown: a confirmed takeoff from Kerbin — 100 m up or 1 km away, rule Г3; a hop lower than
        /// that does not set it — or a vessel first seen in the air or away from Kerbin); empty — not known (rolled out
        /// before Homestead 0.8.39 or with the finance module off — its takeoffs are not watched then —, or a part added in
        /// an edit of the store). The log's maintenance line tells by it a ship that flew from one only taken off its pad
        /// (rules РК-К9). Unlike «flown» it starts again at every rollout.</summary>
        [KSPField(isPersistant = true)]
        public string liftoff = "";

        /// <summary>What this module adds to the part's price now (<see cref="GetModuleCost"/>: in the editor the markup of
        /// experience, its stored items' too), invariant «R» text — so a craft's «modCost» can be read without it: the colony's
        /// yard prices a craft file at today's counter (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-2а). «0» — nothing added
        /// (outside the editor, the finance module off, or its count failed); empty — not known (a craft saved before Homestead
        /// 0.8.102, a part being stored).</summary>
        [KSPField(isPersistant = true)]
        public string markup = "";

        /// <summary>Ф-17: the part's counter and markup, in its menu in the editor (not saved).</summary>
        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#LOC_Homestead_Exp_Label")]
        public string experience = "";

        /// <summary>Ф-17: the markup of the items stored in it (a container only; not saved).</summary>
        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#LOC_Homestead_Exp_ItemsLabel")]
        public string itemsExperience = "";

        /// <summary>Ф-16а а: set while the part is being stored in a container — the snapshot taken right after must hold no
        /// markup (its container counts it). Not saved: a part made from that snapshot prices itself again.</summary>
        bool storing;

        static readonly System.Collections.Generic.HashSet<string> warnedCost = new System.Collections.Generic.HashSet<string>();

        public override void OnStoredInInventory(ModuleInventoryPart moduleInventoryPart)
        {
            storing = true;
            markup = "";   // a stored item's snapshot holds no markup: its container's does
            editorRot = "";   // put on another ship later, it is not of that ship's launch
            launcher = "";   // a part taken out on another ship is not a launcher's copy there (Cr2-24)
            launcherInst = 0;
        }

        public float GetModuleCost(float defaultCost, ModifierStagingSituation sit)
        {
            if (storing) return 0;   // «markup» is empty: a stored item's snapshot holds no markup
            if (!HighLogic.LoadedSceneIsEditor || part == null || part.partInfo == null || part == part.partInfo.partPrefab)
            {
                markup = "0";   // nothing added here: a craft saved outside the editor (a vessel into the list) holds none
                return 0;
            }
            double cost, pieces, mult, items;
            var lines = part.Modules.GetModule<ModuleInventoryPart>() != null ? new Dictionary<string, ShipCopies.ItemLine>() : null;
            try
            {
                cost = ShipCopies.EditorCost(part, out pieces, out mult, out items, lines);
            }
            catch (Exception e)
            {
                if (warnedCost.Add(part.partInfo.name))
                    Debug.LogError($"[Homestead] experience: the markup of {part.partInfo.name} not counted (its price is today's): {e}");
                experience = Localizer.Format("#LOC_Homestead_Exp_Error");
                itemsExperience = "";
                markup = "0";   // nothing added: the craft's modCost holds no markup of this part
                return 0;
            }
            markup = ((float)cost).ToString("R", System.Globalization.CultureInfo.InvariantCulture);   // the float the game sums
            try
            {
                ShowLabel(pieces, mult, cost - items, items, lines);
            }
            catch (Exception e)
            {
                // Not the text of a former recalculation next to today's price: say the label failed.
                experience = itemsExperience = Localizer.Format("#LOC_Homestead_Exp_LabelError");
                if (warnedCost.Add("label " + part.partInfo.name))
                    Debug.LogWarning($"[Homestead] experience: the label of {part.partInfo.name} not shown (its price is right): {e}");
            }
            return (float)cost;
        }

        public ModifierChangeWhen GetModuleCostChangeWhen() => ModifierChangeWhen.FIXED;

        void ShowLabel(double pieces, double mult, double own, double items, Dictionary<string, ShipCopies.ItemLine> lines)
        {
            var hasInventory = lines != null;
            Fields[nameof(itemsExperience)].guiActiveEditor = hasInventory;
            if (!Finance.Finances.Enabled)
            {
                experience = Localizer.Format("#LOC_Homestead_Exp_Off");
                itemsExperience = "";
                return;
            }
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            experience = Localizer.Format("#LOC_Homestead_Exp_Value", Pieces(pieces, ru), Mult(mult, ru), Finance.FinanceScenario.Money(own));
            itemsExperience = hasInventory ? ItemsLabel(items, lines, ru) : "";
        }

        /// <summary>At most this many kinds of items get a line of their own in a container's label; the rest — one line.</summary>
        const int ItemLinesMax = 6;

        /// <summary>Д-fin-12: the markup of a container's items, then a line per kind of them — the most expensive first —:
        /// how many lie there, its counter, multiplier and markup, as the label of a part has them (Ф-17).</summary>
        static string ItemsLabel(double items, Dictionary<string, ShipCopies.ItemLine> lines, bool ru)
        {
            var sb = new StringBuilder(Localizer.Format("#LOC_Homestead_Exp_ItemsValue", Finance.FinanceScenario.Money(items)));
            int shown = 0, rest = 0;
            double restMarkup = 0;
            foreach (var l in lines.Values.OrderByDescending(l => l.Markup).ThenBy(l => l.Title, StringComparer.Ordinal))
            {
                if (shown == ItemLinesMax)
                {
                    rest++;
                    restMarkup += l.Markup;
                    continue;
                }
                shown++;
                string title = l.Quantity > 1 ? Localizer.Format("#LOC_Homestead_Exp_ItemStack", l.Title, l.Quantity) : l.Title;
                sb.Append('\n').Append(Localizer.Format("#LOC_Homestead_Exp_ItemLine", title, Pieces(l.Pieces, ru), Mult(l.Mult, ru),
                    Finance.FinanceScenario.Money(l.Markup)));
            }
            if (rest > 0)
                sb.Append('\n').Append(Localizer.Format("#LOC_Homestead_Exp_ItemsMore", rest, Finance.FinanceScenario.Money(restMarkup)));
            return sb.ToString();
        }

        static string Pieces(double pieces, bool ru) => UI.Core.NumberFormat.Number(pieces, pieces < 10 ? 2 : 1, ru) ?? "0";

        static string Mult(double mult, bool ru) => UI.Core.NumberFormat.Number(mult, 2, ru) ?? "1";

        /// <summary>The maintenance of the whole ship in flight (todo/eng-tz.md Э9е): its window, for a kerbal outside. Here, on the
        /// module every part has already, rather than on one of its own: the ships in flight get the button without a change of the
        /// save. On only for a part with a node serviced in flight.</summary>
        [KSPEvent(guiActive = false, guiActiveUnfocused = true, externalToEVAOnly = true, unfocusedRange = 3.5f, active = false,
            guiName = "#LOC_Homestead_Service_Button")]
        public void ServiceShip() => Service.ServiceWindow.Open(part);

        /// <summary>The maintenance at the node the ship stands at: by its yard, by its workshops (Э9г, Э9д). On a pod, a probe core or the
        /// root of a loaded ship, shown while there is such a place (Service/NodeUpkeepWatch); the ship need not be the active one.</summary>
        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 2500, active = false, guiName = "#LOC_Homestead_Upkeep_YardButton")]
        public void ServiceByYard() => Service.ServiceWindow.OpenNode(part, true);

        [KSPEvent(guiActive = true, guiActiveUnfocused = true, externalToEVAOnly = false, unfocusedRange = 2500, active = false, guiName = "#LOC_Homestead_Upkeep_ShopButton")]
        public void ServiceByShop() => Service.ServiceWindow.OpenNode(part, false);

        internal void NodeButtons(bool yard, bool shop)
        {
            if (Events[nameof(ServiceByYard)].active != yard) Events[nameof(ServiceByYard)].active = yard;
            if (Events[nameof(ServiceByShop)].active != shop) Events[nameof(ServiceByShop)].active = shop;
        }

        /// <summary>The materials of that maintenance in the editor (Э9е): what the ship needs, «Fill» of its containers. On a supply
        /// container, a pod, a probe core.</summary>
        [KSPEvent(guiActive = false, guiActiveEditor = true, active = false, guiName = "#LOC_Homestead_Service_MaterialsButton")]
        public void ServiceMaterials() => Service.MaterialsWindow.Open();

        /// <summary>The two buttons on or off: by the switch of the settings and the part. Tables that did not load leave them on (in
        /// flight — on pods): pressed, they say so, rather than vanish without a word. Again when the settings change in flight
        /// (ServiceWindow).</summary>
        internal void ServiceButtons()
        {
            try
            {
                bool on = Service.ServiceParameters.On, loaded = Service.ServiceData.Loaded;
                Events[nameof(ServiceShip)].active = on && HighLogic.LoadedSceneIsFlight && part.Modules.GetModule<KerbalEVA>() == null
                    && (loaded ? Service.ServiceData.Table.Has(part.partInfo?.name, Service.Core.ServicePlace.Kit) : part.Modules.GetModule<ModuleCommand>() != null);
                Events[nameof(ServiceMaterials)].active = on && HighLogic.LoadedSceneIsEditor && Service.EditorMaterials.ButtonOn(part);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: the buttons of {part?.partInfo?.name} not set: {e}");
            }
        }

        public override void OnStart(StartState state)
        {
            ServiceButtons();
            if (!HighLogic.LoadedSceneIsFlight) return;
            // On the launch site nothing has fired yet: the numbers are the craft's, then the player's own changes there, up
            // to the first stage fired — the first one pulls nothing down (the stages left are as many as the highest number);
            // after it they are kept, also through a load on the launch site. A revert to launch takes the snapshot of before
            // the first stage, so the numbers again.
            if (OnLaunchSite && !FiredThisLaunch())
            {
                KeepStage(false);
                GameEvents.StageManager.OnGUIStageSequenceModified.Add(OnStageSequence);
                GameEvents.onStageActivate.Add(OnStageActivate);
                watchingStages = true;
            }
            if (!string.IsNullOrEmpty(repairOnStart))
                StartCoroutine(Repair());
        }

        bool watchingStages;
        bool OnLaunchSite => vessel != null && vessel.situation == Vessel.Situations.PRELAUNCH;

        void KeepStage(bool fired) => launchStage = string.Join(",", part.inverseStage, part.manualStageOffset, part.inStageIndex,
            part.launchID, fired ? 1 : 0);

        bool FiredThisLaunch()
        {
            var v = (launchStage ?? "").Split(',');
            return v.Length == 5 && v[4] == "1" && v[3] == part.launchID.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        void OnStageSequence()
        {
            if (OnLaunchSite) KeepStage(false);
        }

        void OnStageActivate(int stage)
        {
            if (vessel == null || vessel != FlightGlobals.ActiveVessel) return;
            if (OnLaunchSite) KeepStage(true);
            StopWatchingStages();
        }

        void StopWatchingStages()
        {
            if (!watchingStages) return;
            watchingStages = false;
            GameEvents.StageManager.OnGUIStageSequenceModified.Remove(OnStageSequence);
            GameEvents.onStageActivate.Remove(OnStageActivate);
        }

        void OnDestroy() => StopWatchingStages();

        IEnumerator Repair()
        {
            // As Kerbalism's own DeferredApply: the node's state is applied to an unpacked vessel.
            while (vessel != null && vessel.packed)
                yield return null;
            string repairs = repairOnStart;
            try
            {
                var failed = ShipCopies.ApplyRepairs(part, repairs);
                repairOnStart = string.Join(";", failed);   // what found no module stays: tried again at the next load
                if (failed.Count == 0)
                    Debug.Log($"[Homestead] ships: {part.partInfo?.name} of {vessel?.vesselName}: mended nodes re-applied ({repairs})");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: {part.partInfo?.name}: mended nodes ({repairs}) not re-applied — a radiator, process " +
                               $"or experiment of it may stay off: {e}");
            }
        }
    }
}
