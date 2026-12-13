using System.Collections.Generic;
using Homestead.Yard.Core;

namespace Homestead.Yard
{
    /// <summary>
    /// Something a node builds of materials that gather by reserves of its streams (Y-2, РС9, РС38; rules_departments.txt ОТ25: «всё
    /// как у верфи, одной функцией»): an order of the colony's yard (YardOrder) and a module's build on the spot (D-4,
    /// Departments.ModuleOrder). YardOrders' functions of the stocks — the steps, the refusal of no free stream, «Авто», the
    /// gathering by the clock, the reserves set and given back, the lag of the queue's line — take either.
    /// </summary>
    public interface IMaterialOrder
    {
        /// <summary>A key unique among the orders of both kinds (KSP.log says a failure once a key).</summary>
        string Key { get; }
        string Body { get; }
        string Biome { get; }
        /// <summary>Its name in the player's messages: the ship's, the module's title.</summary>
        string Title { get; }
        /// <summary>What KSP.log calls it: «yard «Name»», «module build «Title»».</summary>
        string What { get; }
        /// <summary>The resource of its uranium stock (counted in units, not tonnes).</summary>
        string UraniumName { get; }
        /// <summary>Its materials: what each needs, what is gathered, the reserve it holds.</summary>
        Dictionary<string, YardStock> Stocks { get; }
        /// <summary>A text of the messages of its kind by the key of the yard's (#LOC_Homestead_Yard_&lt;key&gt;), with its own
        /// words where the yard's speak of a ship.</summary>
        string Text(string key, params object[] args);
    }
}
