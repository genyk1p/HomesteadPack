using System.Linq;
using Contracts;
using UnityEngine;

// Ported from the colony plugin of the original pack (KolonyTools.KolonyOptions.RescueKerbalFilter,
// (c) 2016 Robert Palmer, GPL v3).
namespace Homestead.Hiring
{
    /// <summary>
    /// Stock rescue contracts create the stranded kerbal with a random trait out of all traits, so with the
    /// colony professions installed most rescued kerbals would be Miners, Farmers and so on. Unless
    /// "Enable Kolonist Rescues" is on, the kerbal is recreated as a Pilot, Engineer or Scientist when the
    /// contract is accepted (optionally with random stars).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly | KSPAddon.Startup.EveryScene, true)]
    public class RescueKerbalFilter : MonoBehaviour
    {
        private static readonly string[] ApprovedTraits = { "Pilot", "Engineer", "Scientist" };
        private static System.Random _rnd;

        public void Start()
        {
            DontDestroyOnLoad(this);
            GameEvents.Contract.onAccepted.Add(OnContractAccepted);
            _rnd = new System.Random();
        }

        public void OnDestroy()
        {
            GameEvents.Contract.onAccepted.Remove(OnContractAccepted);
        }

        public void OnContractAccepted(Contract contract)
        {
            if (HiringOptions.KolonistRescueEnabled)
                return;

            var contractData = new ConfigNode("CONTRACT");
            contract.Save(contractData);
            int type = contractData.HasValue("recoveryType") ? int.Parse(contractData.GetValue("recoveryType")) : 0;
            if (type != 1 && type != 3)
                return;

            string kerbalName = contractData.GetValue("kerbalName");
            if (string.IsNullOrEmpty(kerbalName))
                return;

            var roster = HighLogic.CurrentGame.CrewRoster;
            if (roster.Exists(kerbalName))
                roster.Remove(kerbalName);

            var kerbal = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
            kerbal.ChangeName(kerbalName);
            if (HiringOptions.VeteranRescueEnabled)
            {
                var level = _rnd.Next(6);
                var acLevel = 5f;
                if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
                    acLevel = ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.AstronautComplex);
                var xp = HighLogic.CurrentGame.Parameters.CustomParams<GameParameters.AdvancedParams>()
                    .KerbalExperienceEnabled(HighLogic.CurrentGame.Mode);

                if (level > 0)
                {
                    var homeworld = FlightGlobals.Bodies.First(cb => cb.isHomeWorld).name;
                    kerbal.flightLog.AddEntry("RecruitementLevel" + level, homeworld);
                    kerbal.ArchiveFlightLog();
                    kerbal.experience = HiringWindow.GetExperienceNeededFor(level);
                    kerbal.experienceLevel = level;
                }
                // Sandbox / science mode or experience disabled: always level 5.
                if (acLevel == 5f || !xp)
                {
                    kerbal.experience = 9999;
                    kerbal.experienceLevel = 5;
                }
            }
            KerbalRoster.SetExperienceTrait(kerbal, ApprovedTraits[_rnd.Next(ApprovedTraits.Length)]);
            kerbal.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
        }
    }
}
