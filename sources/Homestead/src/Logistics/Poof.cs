using FinePrint.Utilities;

namespace Homestead
{
    public static class Poof
    {
        /// <summary>True while GoPoof lets the crew die: a kerbal settled into a node is not a loss (rules_finance.txt ФН23),
        /// the finance module's death penalty skips them (CrewBook.OnStatusChanged).</summary>
        public static bool Settling { get; private set; }

        public static void GoPoof(Vessel vessel) => KeepingMoney(() => Vanish(vessel));

        /// <summary>One part taken off a vessel as Poof takes them all (Die): the warehouse takes a container whole (Р29 б). Money
        /// and reputation another mod took for it come back. The part has no crew (the warehouse refuses a crewed one).</summary>
        public static void RemovePart(Part part) => KeepingMoney(() => part.Die());

        /// <summary>A kerbal of the Space Center goes to live in a node (Colonies/Unsettling.Join): erased as Poof erases a ship's crew.</summary>
        public static void Expunge(ProtoCrewMember kerbal) => KeepingMoney(() =>
        {
            Settling = true;
            try
            {
                Erase(kerbal);
            }
            finally
            {
                Settling = false;
            }
        });

        static void Erase(ProtoCrewMember kerbal)
        {
            //We should let them die before disappearing, this will trigger some game-events, just to make sure everything is cleaned up and every other part and mod of the game is notified about the disappearance (LifeSupport-Scenarios etc)
            kerbal.Die();

            //Completely erase the kerbal from current game (Does not exist anymore in save)
            //https://kerbalspaceprogram.com/api/class_fine_print_1_1_utilities_1_1_system_utilities.html#afd1eea0118d0c37dacd3ea696b125ff2
            SystemUtilities.ExpungeKerbal(kerbal);
        }

        static void Vanish(Vessel vessel)
        {
            Settling = true;
            try
            {
                foreach (var kerbal in vessel.GetVesselCrew().ToArray())
                    Erase(kerbal);
            }
            finally
            {
                Settling = false;
            }
            foreach (var part in vessel.parts.ToArray())
            {
                part.Die();
            }

            vessel.Die();
        }

        /// <summary>Runs <paramref name="vanish"/>; whatever another mod took of the funds and the reputation for the «deaths» in it
        /// comes back exactly, even when it throws.</summary>
        static void KeepingMoney(System.Action vanish)
        {
            var startingReputation = 0f;
            var startingFunds = 0d;
            if (Reputation.Instance != null)
            {
                startingReputation = Reputation.Instance.reputation;
            }

            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                startingFunds = Funding.Instance.Funds;
            }

            try
            {
                vanish();
            }
            finally
            {
                GiveBack(startingFunds, startingReputation);
            }
        }

        static void GiveBack(double startingFunds, float startingReputation)
        {
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER)
            {
                var endingFunds = Funding.Instance.Funds;
                if (endingFunds + 0.0001f < startingFunds)
                {
                    Funding.Instance.AddFunds(startingFunds - endingFunds, TransactionReasons.None);
                }
            }

            if (Reputation.Instance != null)
            {
                // Whatever another mod took for these «deaths» comes back exactly: AddReputation would pass the stock curve,
                // which is not symmetric for losses and gains.
                var endingReputation = Reputation.Instance.reputation;
                if (endingReputation + 0.0001f < startingReputation)
                {
                    Reputation.Instance.SetReputation(startingReputation, TransactionReasons.None);
                }
            }
        }
    }
}
