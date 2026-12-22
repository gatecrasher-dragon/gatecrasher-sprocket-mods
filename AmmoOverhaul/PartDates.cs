using System;
using System.Collections.Generic;
using Gatecrasher.Shared;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.PartImporting;
using Sprocket.Vehicles.PartImporting;

namespace AmmoOverhaul
{
    /// <summary>
    /// Gives every mod part (all the Gatecrasher plugins') its invention date from tech-dates.txt, as vanilla parts carry
    /// a "date": the designer then offers it only from that date on. Runs after the plugins have added their parts.
    /// Part dates are read when the game loads its parts: a change to the file applies at the next start.
    /// </summary>
    [HarmonyPatch(typeof(PartDefinitionIO), nameof(PartDefinitionIO.LoadAllPartDefinitions))]
    [HarmonyPriority(Priority.Last)]
    internal static class PartDates
    {
        private const string Mo = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c", Te = "7e1a3c52-9d40-4b8e-a6f1-2c0d5e8b4a0";

        private static readonly Dictionary<string, string> keyOf = Build();

        private static Dictionary<string, string> Build()
        {
            var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [Autocannons.PartGuid] = "part.autocannon",
                [RackKinds.MagazineGuid] = "part.autocannon",
                [Launchers.PartGuid] = "part.launcher",
                [Te + "1"] = "part.m26Wheel", [Te + "3"] = "part.m26Sprocket", [Te + "4"] = "part.t80e1Track",
            };
            void Mod(string key, params int[] ids) { foreach (int i in ids) m[Mo + i.ToString("x2")] = key; }
            Mod("part.battery", 0x01, 0x03, 0x04);
            Mod("part.fcsMechanical", 0x05);
            Mod("part.fcsElectronic", 0x02);
            Mod("part.fcsDigital", 0x06, 0x07);
            Mod("part.driverControls", 0x40, 0x42);
            Mod("part.recuperator", 0x41);
            Mod("part.stabGyro", 0x10);
            Mod("part.stabElecVert", 0x11);
            Mod("part.stabHydVert", 0x12);
            Mod("part.stabElecHorz", 0x13);
            Mod("part.stabHydHorz", 0x14);
            Mod("part.eraKontakt1", 0x30, 0x34);
            Mod("part.eraKontakt5", 0x31, 0x35, 0x36);
            Mod("part.eraBlazer", 0x32, 0x37);
            Mod("part.eraCustom", 0x33);
            Mod("part.rfStereo", 0x50);
            Mod("part.rfLaser", 0x51);
            Mod("part.radiator", 0x60, 0x61);
            Mod("part.radio", 0x70, 0x71);
            Mod("part.extinguisher", 0x90);
            for (int s = 0; s <= 10; s++) Mod("part.smoke", 0x80 + s);
            Mod("part.carouselAZ", 0xa0);
            Mod("part.carouselMZ", 0xa1);
            Mod("part.bustle", 0xa2);
            return m;
        }

        private static void Postfix(Il2CppReferenceArray<PartDefinition> __result)
        {
            try
            {
                if (__result == null) return;
                int dated = 0;
                foreach (var p in __result)
                {
                    if (p?.guid == null || !keyOf.TryGetValue(p.guid, out var key)) continue;
                    int d = TechDates.Of(key);
                    if (d <= 0) continue;
                    p.creationDate = new PartInventionDate((ushort)(d / 10000), (byte)(d / 100 % 100), (byte)(d % 100));
                    dated++;
                }
                Plugin.Logger.LogInfo($"Era dates: {dated} mod part(s) dated from {TechDates.FilePath}.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Dating mod parts failed: {e.Message}"); }
        }
    }
}
