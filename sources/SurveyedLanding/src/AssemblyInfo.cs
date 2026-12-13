[assembly: KSPAssembly("SurveyedLanding", 0, 1, 0)]
// KSP will not load this DLL without all three: survey data is SCANsat's, the window lives in MechJeb's window list and sets
// MechJeb's landing target, the ban is a Harmony prefix on MechJeb's landing autopilot (000_Harmony is the assembly «HarmonyKSP»).
[assembly: KSPAssemblyDependency("SCANsat", 21, 1)]
[assembly: KSPAssemblyDependency("MechJeb2", 2, 15, 3)]
[assembly: KSPAssemblyDependency("HarmonyKSP", 1, 0)]
