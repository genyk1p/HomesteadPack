using Homestead.Ports;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// «Заправочный порт» (ГМ21–ГМ27; todo/freight-tz.md Ф4): the button «Заправить» in flight opens the window of the ship's refuelling from the free stream of
    /// the node it is at. A plain module on purpose, not a Homestead_AbstractPartModule or ICorporeal: a hopper and the joining of a colony's modules would
    /// take it for a module of their own.
    /// </summary>
    public class Homestead_FuelPortModule : PartModule
    {
        [KSPField(guiActive = false, guiActiveEditor = false, guiName = "#LOC_Homestead_Port_StatusName")]
        public string Status = "";

        [KSPEvent(guiActive = true, guiActiveEditor = false, guiName = "#LOC_Homestead_Port_Button")]
        public void RefuelEvent() => PortWindow.Show(part);

        float _next;

        void Update()
        {
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            Status = PortFills.StatusText(PortFills.Of(vessel, part.flightID));
            Fields["Status"].guiActive = Status.Length > 0;
        }
    }
}
