using System;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Finance
{
    public partial class FinanceScenario
    {
        /// <summary>The journal's article of the colony's yard (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-2б): what an order costs
        /// when it is placed, what its cancel gives back.</summary>
        public const string YardArticle = "yard";

        /// <summary>The journal's article of the modules built on the spot (todo/departments-tz.md, D-4; ОТ24, ОТ30): what a build
        /// costs when it is placed, what its cancel gives back. The same rules of the money as the yard's.</summary>
        public const string ModuleArticle = "module";

        /// <summary>The journal's article of a ship's maintenance by a node's yard (todo/eng-tz.md Э9г). The same rules of the money.</summary>
        public const string ServiceArticle = "node_service";

        /// <summary>The journal's article of a real ship taken into a node (todo/accept-tz.md, Д8-2, ПМ15): the modules' price over the
        /// ship's own. The same rules of the money, paid at once.</summary>
        public const string AcceptArticle = "acceptance";

        /// <summary>
        /// Why an order of <paramref name="price"/> cannot be paid now (РС5: the price may not take the account with the colonies'
        /// debt below zero — the same rule as the VAB's queue, ФН16), or null.
        /// </summary>
        public string YardRefusal(double price)
        {
            if (!Finances.Enabled) return T("Off");
            if (Funding.Instance == null) return T("NoFunding");
            double shortBy = ShipMoney.Shortfall(Funding.Instance.Funds, WolfDebt, price);
            return shortBy > 0 ? T("ShortBy", Money(shortBy)) : null;
        }

        /// <summary>Takes an order's price (its checks passed: <see cref="YardRefusal"/> null), with a journal line of
        /// <paramref name="article"/> (the yard's, or <see cref="ModuleArticle"/>). Null when taken, else why not (nothing taken).</summary>
        public string YardPay(double price, string ship, string article = YardArticle)
        {
            string why = YardRefusal(price);
            if (why != null) return why;
            if (price > 0)
            {
                AllowNegativeAccount();
                OwnFunds(-price);
                AddJournal(new MoneyLine { Time = Now(), Article = article, Amount = -price, Note = ship ?? "" });
            }
            return null;
        }

        /// <summary>Gives an order's money back (РС8, ОТ30: a cancel before it is ready, 100 % of what it paid), with a journal line
        /// of <paramref name="article"/>. False when there is no money in this game to give it to (logged).</summary>
        public bool YardRefund(double amount, string ship, string article = YardArticle)
        {
            if (!(amount > 0)) return true;
            if (Funding.Instance == null)
            {
                Debug.LogError($"[Homestead] {article}: {amount:F0} of «{ship}» not given back — no funds in this game");
                return false;
            }
            OwnFunds(amount);
            AddJournal(new MoneyLine { Time = Now(), Article = article, Amount = amount, Note = ship ?? "" });
            return true;
        }
    }
}
