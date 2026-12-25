# Changed files of KSP Interstellar Extended 1.29.6 and Interstellar Fuel Switch 3.30.0

This software is based in part on the Work of the KSP Interstellar team. The original distribution:
https://github.com/sswelm/KSP-Interstellar-Extended

What the changes are about: reactors, generators, beamed power and refineries work on vessels that are not loaded, by Kerbalism's rules;
reactor modes, converters and the warp drive by the physics of their fuel and energy; engines wear while they push on rails, and a burn
under time warp ends at its maneuver node; texts; errors that stopped radiators, collectors and beams.

The source of the three libraries (`Interstellar.dll`, `InterstellarFuelSwitch.dll`, `Interstellar_Redist.dll`), commit 272cac0ae2:
folder `KSP-Interstellar-Extended` of `HomesteadPack-0.11.0-source.zip`, offered beside this archive. It builds with `WarpPlugin.sln`; the references point to an installed
KSP 1.12.5 with the mods of the pack.

## Changed

- `GameData/InterstellarFuelSwitch/Plugins/InterstellarFuelSwitch.dll`
- `GameData/Interstellar_Redist.dll`
- `GameData/WarpPlugin/Localization/Fields/en-us.cfg`
- `GameData/WarpPlugin/Localization/Fields/ru.cfg`
- `GameData/WarpPlugin/Localization/Fields/zh-cn.cfg`
- `GameData/WarpPlugin/Localization/LocalizationREADME.md`
- `GameData/WarpPlugin/Localization/Parts/en-us.cfg`
- `GameData/WarpPlugin/Localization/Parts/ru.cfg`
- `GameData/WarpPlugin/Localization/Patches/en-us.cfg`
- `GameData/WarpPlugin/Localization/Patches/ru.cfg`
- `GameData/WarpPlugin/Localization/Resources/en-us.cfg`
- `GameData/WarpPlugin/Localization/Resources/ru.cfg`
- `GameData/WarpPlugin/Localization/Resources/zh-cn.cfg`
- `GameData/WarpPlugin/Parts/Command/30mHabitat/Centrifuge_30m.cfg`
- `GameData/WarpPlugin/Parts/Command/CommandCenterDome/part.cfg`
- `GameData/WarpPlugin/Parts/Command/IXSCommandModule/ixs_command.cfg`
- `GameData/WarpPlugin/Parts/Command/IXSModuleCrew/crewmodule.cfg`
- `GameData/WarpPlugin/Parts/Command/IXSModuleSciencelab/sciencelab.cfg`
- `GameData/WarpPlugin/Parts/Command/iHall/CDTcore.cfg`
- `GameData/WarpPlugin/Parts/Control/CrossArcjet/CrossArcjet.cfg`
- `GameData/WarpPlugin/Parts/Control/HWRCS/RCS-45d.cfg`
- `GameData/WarpPlugin/Parts/Control/HWRCS/RCS-90d.cfg`
- `GameData/WarpPlugin/Parts/Control/HWRCS/RCS-perpindicular.cfg`
- `GameData/WarpPlugin/Parts/Control/HeavyRCS/part.cfg`
- `GameData/WarpPlugin/Parts/Control/InlineRCS/InlineRCS.cfg`
- `GameData/WarpPlugin/Parts/Control/InlineRCS/InlineRCSpass.cfg`
- `GameData/WarpPlugin/Parts/Control/NBrcs5block/part.cfg`
- `GameData/WarpPlugin/Parts/Control/NBrcsCorner/part.cfg`
- `GameData/WarpPlugin/Parts/Control/OmniArcjetRcs/OmniArcjetRcs.cfg`
- `GameData/WarpPlugin/Parts/Control/RCSTank/serviceModule2.cfg`
- `GameData/WarpPlugin/Parts/Control/RCSTankSM500/RCSTankSM500.cfg`
- `GameData/WarpPlugin/Parts/Control/RetractablerRcsBlock/part.cfg`
- `GameData/WarpPlugin/Parts/Control/RetractablerRcsCurved/partCurved.cfg`
- `GameData/WarpPlugin/Parts/Electrical/NuclearReactor1Sphere/MoltenSaltReactor.cfg`
- `GameData/WarpPlugin/Parts/Engines/Halberd/RDE_Halberd.cfg`
- `GameData/WarpPlugin/Parts/Engines/KerbsteinDrive1/Kerbstein2.cfg`
- `GameData/WarpPlugin/Parts/Engines/KerbsteinDrive1/kerbsteinDrive1.cfg`
- `GameData/WarpPlugin/Parts/Engines/MethaneEngine/part.cfg`
- `GameData/WarpPlugin/Parts/Engines/MethaneEngine/part2.cfg`
- `GameData/WarpPlugin/Parts/Engines/NSWRb/SaltTank25.cfg`
- `GameData/WarpPlugin/Parts/Engines/Rutherford/Rutherford.cfg`
- `GameData/WarpPlugin/Parts/Engines/RutherfordAtm/Rutherford.cfg`
- `GameData/WarpPlugin/Parts/Engines/ThermalTurbojet/ThermalTurboJet2.cfg`
- `GameData/WarpPlugin/Parts/Engines/ToroidalAerospike2/turboramjet2m.cfg`
- `GameData/WarpPlugin/Parts/Engines/Wyvern/turboramjet2m.cfg`
- `GameData/WarpPlugin/Parts/Engines/ZPinchEngine2/part.cfg`
- `GameData/WarpPlugin/Parts/Science/IXSAntimatterCollector/ixs_antimatter.cfg`
- `GameData/WarpPlugin/Parts/Science/IXSLaser/ixs_laser.cfg`
- `GameData/WarpPlugin/Parts/Science/IXSScoop/ixs_scoop.cfg`
- `GameData/WarpPlugin/Parts/Science/IXSSensor/ixs_sensor.cfg`
- `GameData/WarpPlugin/Parts/Utility/Cyclotron/StnSciCyclo.cfg`
- `GameData/WarpPlugin/Parts/Utility/Cyclotron/Upgrades.cfg`
- `GameData/WarpPlugin/Parts/Utility/HexAssembly/HaberBosch.cfg`
- `GameData/WarpPlugin/Parts/Utility/HexAssembly/radioactive.cfg`
- `GameData/WarpPlugin/Parts/Utility/HexAssembly/sabatier.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRU/ISRU.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRUConstructor/part.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRUFabricator/ISRUFabricator.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRUNuclearSaltWater/NuclearSaltWaterISRU.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRUProcessor/Extractor.cfg`
- `GameData/WarpPlugin/Parts/Utility/ISRUProcessor/ExtractorLarge.cfg`
- `GameData/WarpPlugin/Parts/Utility/IXS_communotron/ixscomdish.cfg`
- `GameData/WarpPlugin/Parts/Utility/ParticleScoop/ParticleScoop.cfg`
- `GameData/WarpPlugin/Patches/B9PartSwitch/CryoTanksFuelTankSwitcher.cfg`
- `GameData/WarpPlugin/Patches/B9PartSwitch/CryoTanksFuelTankTypes.cfg`
- `GameData/WarpPlugin/Patches/IFS.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPCryoEngines.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPNFLV.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPNFS.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPReStockPlus.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPSquad.cfg`
- `GameData/WarpPlugin/Patches/ImprovedTreeEnginePlacement/ITEPSquadExpansion.cfg`
- `GameData/WarpPlugin/Patches/Kerbalism.cfg`
- `GameData/WarpPlugin/Patches/TweakscaleConfigs.cfg`
- `GameData/WarpPlugin/PlanetResourceData/atmosphericresourcedefinitions.cfg`
- `GameData/WarpPlugin/Plugins/Interstellar.dll`
- `GameData/WarpPlugin/ResourceConfigs/Alumina.cfg`
- `GameData/WarpPlugin/ResourceConfigs/Hydrates.cfg`
- `GameData/WarpPlugin/ResourceConfigs/Spodumene.cfg`
- `GameData/WarpPlugin/Resources/ElectricPropellants.cfg`
- `GameData/WarpPlugin/Resources/EnginePropellants.cfg`
- `GameData/WarpPlugin/Resources/IntakeEnginePropellants.cfg`
- `GameData/WarpPlugin/Resources/ReactorFuels.cfg`
- `GameData/WarpPlugin/WarpPluginSettings.cfg`

## Added

- `GameData/WarpPlugin/Localization/Scoop/en-us.cfg`
- `GameData/WarpPlugin/Localization/Scoop/ru.cfg`
- `GameData/WarpPlugin/Localization/Technodes/ru.cfg`
- `GameData/WarpPlugin/Parts/Electrical/Batteries/Batteries.cfg`
- `GameData/WarpPlugin/Parts/Utility/ParticleScoop/ScoopKeeping.cfg`
- `GameData/WarpPlugin/Patches/BackgroundPower.cfg`
- `GameData/WarpPlugin/Patches/BeamGeneratorWear.cfg`
- `GameData/WarpPlugin/Patches/CryostatBoiloff.cfg`
- `GameData/WarpPlugin/Patches/HonestStorage.cfg`
- `GameData/WarpPlugin/Resources/ResourceReplacement.cfg`
- `GameData/WarpPlugin/WaterfallFX/waterfall-interstellar-rcs-arcjet-1.cfg`
- `GameData/WarpPlugin/WaterfallFX/waterfall-interstellar-rcs-resistojet-1.cfg`
- `GameData/WarpPlugin/WaterfallFX/waterfall-interstellar-rcs-resistojet-heavy.cfg`
