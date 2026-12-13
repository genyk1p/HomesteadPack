// Port Weld — GPL v3. The button follows Konstruction's ModuleWeldablePort "Compress Parts" (Konstruction, (c) 2016 Robert
// Palmer, GPL v3, github.com/UmbraSpaceIndustries/Konstruction): in the part menu of each port of a connected pair, also for a
// kerbal on EVA nearby. New here: the tech node, the confirmation with what is lost, the reasons a weld cannot be done.
using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace PortWeld
{
    /// <summary>
    /// On every part with a docking node and no crew seats (Patches/PortWeld.cfg). "Weld" shows in flight when the tech node
    /// <see cref="Tech"/> is researched (always in sandbox) and the port is connected directly to another such port.
    /// </summary>
    public class ModulePortWeld : PartModule
    {
        /// <summary>
        /// The Part Upgrade (Patches/Upgrade.cfg) whose techRequired opens welding in career and science games: the icon in the
        /// R&amp;D node and the button read the same node of the config.
        /// </summary>
        [KSPField]
        public string weldUpgrade = "PortWeld_Weld";

        /// <summary>A tech node set right on the module, over the upgrade's; empty — the upgrade's.</summary>
        [KSPField]
        public string requiredTech = "";

        /// <summary>How near a kerbal on EVA must be, m.</summary>
        [KSPField]
        public float unfocusedRange = 10f;

        private const float CheckEvery = 0.5f;
        private const float MessageSeconds = 8f;
        private const string DialogName = "PortWeldConfirm";

        private float _nextCheck;
        private static PopupDialog _dialog;

        [KSPEvent(guiName = "#LOC_PortWeld_Weld", guiActive = true, guiActiveEditor = false, guiActiveUnfocused = true,
            externalToEVAOnly = true, unfocusedRange = 10f, active = false)]
        public void Weld()
        {
            if (_dialog != null)
                return;
            WeldPlan w = WeldPlan.Make(part, out string why);
            if (w == null)
            {
                Say(why);
                return;
            }
            string text;
            try
            {
                text = Losses.Text(w);
            }
            catch (Exception e)
            {
                Log.Error($"the confirmation for \"{part.name}\" failed, nothing welded: {e}");
                Say(Localizer.Format("#LOC_PortWeld_Failed"));
                return;
            }
            Part clicked = part;
            WeldPlan shown = w;
            var dialog = new MultiOptionDialog(DialogName, text, Localizer.Format("#LOC_PortWeld_ConfirmTitle"), HighLogic.UISkin,
                new Rect(0.5f, 0.5f, 460f, 50f),
                new DialogGUIButton(Localizer.Format("#LOC_PortWeld_ConfirmWeld"), () => Confirmed(clicked, shown)),
                new DialogGUIButton(Localizer.Format("#LOC_PortWeld_ConfirmCancel"), () => _dialog = null));
            _dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), dialog, false, HighLogic.UISkin);
        }

        /// <summary>
        /// "Weld" in the confirmation: checked again, the vessel may have changed while the window was open — and it must still be
        /// the weld the window showed (the same four parts), otherwise the player confirmed something else.
        /// </summary>
        private static void Confirmed(Part clicked, WeldPlan shown)
        {
            _dialog = null;
            if (clicked == null || clicked.State == PartStates.DEAD)
            {
                Log.Info("the port of the confirmed weld is gone, nothing welded");
                Say(Localizer.Format("#LOC_PortWeld_Changed"));
                return;
            }
            WeldPlan w = WeldPlan.Make(clicked, out string why);
            if (w == null)
            {
                Say(why);
                return;
            }
            if (w.PortA != shown.PortA || w.PortB != shown.PortB || w.LinkA != shown.LinkA || w.LinkB != shown.LinkB)
            {
                Say(Localizer.Format("#LOC_PortWeld_Changed"));
                return;
            }
            string a = WeldPlan.Quote(WeldPlan.Title(w.LinkA)), b = WeldPlan.Quote(WeldPlan.Title(w.LinkB));
            Welder.Prepared prep;
            try
            {
                prep = Welder.Prepare(w);
            }
            catch (Exception e)
            {
                Log.Error($"weld of \"{WeldPlan.Title(w.PortA)}\" and \"{WeldPlan.Title(w.PortB)}\" not started, the vessel is untouched: {e}");
                Say(Localizer.Format("#LOC_PortWeld_Failed"));
                return;
            }
            try
            {
                Welder.Weld(w, prep);
            }
            catch (Exception e)
            {
                // Leaving the flight would autosave persistent with the broken vessel: the message says to quickload at once.
                Log.Error($"weld of \"{WeldPlan.Title(w.PortA)}\" and \"{WeldPlan.Title(w.PortB)}\" failed part way, the vessel may be "
                    + $"broken — quickload (F9) or revert, do not save or leave the flight: {e}");
                Say(Localizer.Format("#LOC_PortWeld_Broken"));
                return;
            }
            Say(Localizer.Format("#LOC_PortWeld_Done", a, b));
        }

        public override void OnStart(StartState state)
        {
            BaseEvent e = Events[nameof(Weld)];
            e.unfocusedRange = unfocusedRange;
            // spread the checks of many ports over frames
            _nextCheck = Time.unscaledTime + UnityEngine.Random.Range(0f, CheckEvery);
            Refresh();
        }

        public void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _nextCheck)
                return;
            _nextCheck = Time.unscaledTime + CheckEvery;
            Refresh();
        }

        /// <summary>The button is there while the pair is there and the tech is researched; the other checks speak on a click.</summary>
        private void Refresh()
        {
            bool show = HighLogic.LoadedSceneIsFlight && vessel != null && TechReady() && WeldPlan.Partner(part) != null;
            BaseEvent e = Events[nameof(Weld)];
            if (e.active != show)
                e.active = show;
        }

        private bool TechReady()
        {
            Game game = HighLogic.CurrentGame;
            if (game == null)
                return false;
            if (game.Mode != Game.Modes.CAREER && game.Mode != Game.Modes.SCIENCE_SANDBOX)
                return true;
            if (string.IsNullOrEmpty(requiredTech) && string.IsNullOrEmpty(weldUpgrade))
                return true;
            string tech = Tech;
            // the upgrade named is not in the game (logged by TechOf): no node to wait for — never
            if (string.IsNullOrEmpty(tech))
                return false;
            // without the R&D scenario loaded yet GetTechnologyState says Available — wait for it
            return ResearchAndDevelopment.Instance != null
                && ResearchAndDevelopment.GetTechnologyState(tech) == RDTech.State.Available;
        }

        /// <summary>The tech node that opens welding: <see cref="requiredTech"/> if set, else the upgrade's; empty — none found.</summary>
        private string Tech => !string.IsNullOrEmpty(requiredTech) ? requiredTech : TechOf(weldUpgrade);

        private static readonly Dictionary<string, string> _techOfUpgrade = new Dictionary<string, string>();

        /// <summary>
        /// techRequired of the PARTUPGRADE node named <paramref name="name"/>, read once from the game database — the config as
        /// Module Manager left it, ready before parts compile (GetInfo needs it there); "" and an error in KSP.log once if there is
        /// no such node.
        /// </summary>
        private static string TechOf(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            if (_techOfUpgrade.TryGetValue(name, out string known))
                return known;
            string tech = null;
            try
            {
                foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("PARTUPGRADE"))
                    if (n.GetValue("name") == name)
                    {
                        tech = n.GetValue("techRequired");
                        break;
                    }
            }
            catch (Exception e)
            {
                Log.Error($"the upgrade \"{name}\" not read: {e}");
            }
            if (string.IsNullOrEmpty(tech))
                Log.Error($"no PARTUPGRADE \"{name}\" with techRequired (the upgrade of ModulePortWeld): in career and science games "
                    + "\"Weld\" will never show; fix PortWeld/Patches/Upgrade.cfg");
            _techOfUpgrade[name] = tech ?? "";
            return tech ?? "";
        }

        private static void Say(string text)
        {
            if (!string.IsNullOrEmpty(text))
                ScreenMessages.PostScreenMessage(text, MessageSeconds, ScreenMessageStyle.UPPER_CENTER);
        }

        public override string GetModuleDisplayName()
        {
            return Localizer.Format("#LOC_PortWeld_ModuleName");
        }

        public override string GetInfo()
        {
            return Localizer.Format("#LOC_PortWeld_Info", TechTitle());
        }

        private static bool _missingTechLogged;

        /// <summary>
        /// The tech node's title for the part info (GetInfo runs once per part as the game loads). A node id the tech tree does not
        /// have reads as "not researched" for ever — the button would never show in career and science — so it is logged here, once.
        /// </summary>
        private string TechTitle()
        {
            string tech = Tech;
            if (string.IsNullOrEmpty(tech))
                return "";
            try
            {
                string title = ResearchAndDevelopment.GetTechnologyTitle(tech);
                if (!string.IsNullOrEmpty(title))
                    return Localizer.Format(title);
                if (!_missingTechLogged)
                {
                    _missingTechLogged = true;
                    string fix = string.IsNullOrEmpty(requiredTech) ? "PortWeld/Patches/Upgrade.cfg" : "the patch that sets requiredTech on ModulePortWeld";
                    Log.Warning($"the tech node \"{tech}\" (of ModulePortWeld: weldUpgrade \"{weldUpgrade}\", requiredTech \"{requiredTech}\") is not "
                        + $"in the tech tree: in career and science games \"Weld\" will never show; fix {fix}");
                }
            }
            catch (Exception e)
            {
                Log.Warning($"title of the tech node \"{tech}\" not read, the part info shows its id: {e}");
            }
            return tech;
        }
    }
}
