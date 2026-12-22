using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.TechTrees;
using Sprocket.Vehicles;

namespace AmmoOverhaul
{
    /// <summary>
    /// Three playable eras after Latewar, each with its own cannon operating pressure, so post-war APDS and APFSDS reach
    /// their real velocities without changing anything in the WWII eras (design\kinetic-rods-and-heat-fs.md, "Muzzle
    /// velocity check"). The game's own unplayable "Coldwar" era (1945.09.03, Latewar's end cap) is replaced by these.
    /// The cannon tech of each era starts on the era's first day; everything else stays at Latewar's tech.
    /// </summary>
    internal static class ColdWarEras
    {
        private sealed class Era
        {
            public string Name;
            public ushort Year; public byte Month, Day;
            public float Medium, Heavy;      // weight class thresholds, kg
            public int Pressure;             // cannon operating pressure, psi
            public int MaxArmour;            // the designer's expected maximum armour thickness, mm
        }

        private static readonly Era[] Eras =
        {
            new Era { Name = "Postwar", Year = 1945, Month = 9, Day = 3, Medium = 20000f, Heavy = 40000f, Pressure = 55000, MaxArmour = 350 },
            new Era { Name = "Cold War", Year = 1960, Month = 1, Day = 1, Medium = 25000f, Heavy = 45000f, Pressure = 65000, MaxArmour = 500 },
            new Era { Name = "Late Cold War", Year = 1975, Month = 1, Day = 1, Medium = 35000f, Heavy = 55000f, Pressure = 80000, MaxArmour = 800 },
        };

        private const string VanillaEndCap = "Coldwar";

        [HarmonyPatch(typeof(VehiclesMain), nameof(VehiclesMain.LoadEras))]
        internal static class LoadErasPatch
        {
            private static void Postfix(ref Il2CppReferenceArray<EraDefinition> __result)
            {
                try
                {
                    if (__result == null) return;
                    var keep = new List<EraDefinition>();
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < __result.Length; i++)
                    {
                        var e = __result[i];
                        if (e == null || string.Equals(e.Name, VanillaEndCap, StringComparison.OrdinalIgnoreCase)) continue;
                        keep.Add(e);
                        names.Add(e.Name ?? "");
                    }
                    int added = 0;
                    foreach (var era in Eras)
                    {
                        if (names.Contains(era.Name)) continue;
                        var d = new EraDefinition
                        {
                            Name = era.Name,
                            StartDate = new TechDate(era.Year, era.Month, era.Day),
                            MediumMassThreshold = era.Medium,
                            HeavyMassThreshold = era.Heavy,
                            Playable = true,
                        };
                        keep.Add(d);
                        added++;
                    }
                    keep.Sort((a, b) => Key(a.StartDate).CompareTo(Key(b.StartDate)));
                    var grown = new Il2CppReferenceArray<EraDefinition>(keep.Count);
                    for (int i = 0; i < keep.Count; i++) grown[i] = keep[i];
                    __result = grown;
                    Plugin.Logger.LogInfo($"Eras: added {added} after Latewar ({string.Join(", ", Array.ConvertAll(Eras, e => e.Name))}); now {string.Join(", ", keep.ConvertAll(e => e.Name))}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Adding eras failed: {e}"); }
            }
        }

        /// <summary>
        /// The game's era test is start &lt;= date &lt; next era's start, and for the last era the end is TechDate's maximum
        /// (9999.12.31), excluded. Picking the last era saves the tank at that end date (GetEraEndDate), so on loading no era
        /// matched and the designer's era dropdown fell back to its first entry, WWI. Vanilla never met this: its last era was
        /// the unplayable "Coldwar" end cap, which these eras replace. The last era now includes its end date.
        /// </summary>
        [HarmonyPatch(typeof(VehicleClassifications), nameof(VehicleClassifications.IsInEra))]
        internal static class IsInEraPatch
        {
            private static void Postfix(TechDate date, int eraIndex, ref bool __result)
            {
                if (__result) return;
                try
                {
                    var eras = VehicleClassifications.eras;
                    if (eras == null || eraIndex != eras.Length - 1) return;
                    if (Key(date) >= Key(eras[eraIndex].StartDate)) __result = true;
                }
                catch { }
            }
        }

        private static int Key(TechDate d) => d.Year * 10000 + d.Month * 100 + d.Day;

        private static unsafe Il2CppSystem.Object Box(int v) =>
            new Il2CppSystem.Object(IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<int>.NativeClassPtr, (IntPtr)(&v)));

        /// <summary>The cannon tech entries of the new eras, for ArmourCatalog.With to add to the technology list.</summary>
        internal static IEnumerable<Tech> CannonTech()
        {
            foreach (var era in Eras)
            {
                var fields = new Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Object>();
                fields["operatingPressure"] = Box(era.Pressure);
                fields["expectedMaxArmourThickness"] = Box(era.MaxArmour);
                yield return new Tech("ammoOverhaul.cannon." + era.Name.Replace(" ", ""), "cannon", new TechDate(era.Year, era.Month, era.Day), fields);
            }
        }
    }
}
