[assembly: KSPAssembly("FlightSheet", 0, 4, 3)]
// KSP will not load this DLL without all four: the planner reads Kerbalism's science database,
// the landing part needs SCANsat's biome coverage, the «Set target» button writes MechJeb's landing target,
// and the section in Kerbalism's vessel panel is a Harmony postfix (000_Harmony is the assembly «HarmonyKSP»).
[assembly: KSPAssemblyDependency("Kerbalism", 3, 43)]
[assembly: KSPAssemblyDependency("SCANsat", 21, 1)]
[assembly: KSPAssemblyDependency("MechJeb2", 2, 15, 3)]
[assembly: KSPAssemblyDependency("HarmonyKSP", 1, 0)]
