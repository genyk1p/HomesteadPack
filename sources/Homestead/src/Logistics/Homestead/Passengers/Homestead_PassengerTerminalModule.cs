namespace Homestead
{
    /// <summary>
    /// Б15: the passenger terminal of a node (part Homestead_PassengerTerminal) — a converter like any WOLF module: its recipe
    /// (Economy/Passengers.cfg) joins the depot through Homestead_ConverterModule.ConnectToDepot, which also asks
    /// Passengers.Terminals for the pad and records F and Q. Its own class only so the editor's Filter Extensions tab can put it
    /// with depots and terminals (Patches/FilterExtensions.cfg checks module names) — not with production.
    /// </summary>
    public class Homestead_PassengerTerminalModule : Homestead_ConverterModule
    {
    }
}
