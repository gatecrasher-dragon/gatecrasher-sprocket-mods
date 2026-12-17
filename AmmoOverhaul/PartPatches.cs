using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Localization;
using Sprocket.PartImporting;
using Sprocket.Vehicles.PartImporting;

namespace AmmoOverhaul
{
    /// <summary>
    /// Adds the two rack parts (embedded JSON) to the game's default part list.
    /// PartAssetDatabaseLoader.LoadInternal inlines LoadDefaultPartDefinitions and calls
    /// LoadAllPartDefinitions directly, so that is the hook. Parts are only added to the list that
    /// contains the vanilla ammo rack, i.e. the game's own part set.
    /// </summary>
    [HarmonyPatch(typeof(PartDefinitionIO), nameof(PartDefinitionIO.LoadAllPartDefinitions))]
    internal static class PartDatabasePatch
    {
        private const string VanillaAmmoRackGuid = "85b83f8c-b64b-43e4-8785-24cde9fccc1d";
        private static readonly string[] Resources = { "projectileRackPart.json", "chargeRackPart.json", "launcherPart.json", "autocannonPart.json", "magazinePart.json" };

        private static void Postfix(GetComponentDefinitionType componentDefinitionSource,
                                    ref Il2CppReferenceArray<PartDefinition> __result)
        {
            try
            {
                var parts = new List<PartDefinition>();
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (__result != null)
                {
                    foreach (var p in __result)
                    {
                        parts.Add(p);
                        if (p != null && p.guid != null) known.Add(p.guid);
                    }
                }
                if (!known.Contains(VanillaAmmoRackGuid)) return;

                int added = 0;
                foreach (var file in Resources)
                {
                    var json = RackKinds.ReadResource(file);
                    var def = PartDefinitionIO.DeserializePartDefinitionJSON(json, componentDefinitionSource);
                    if (def == null)
                    {
                        Plugin.Logger.LogError($"Part definition {file} deserialized to null.");
                        continue;
                    }
                    if (known.Contains(def.guid)) continue;
                    parts.Add(def);
                    added++;
                }

                __result = new Il2CppReferenceArray<PartDefinition>(parts.ToArray());
                Plugin.Logger.LogInfo($"Registered {added} mod part(s) (racks, Launcher, Autocannon); {parts.Count} part definitions total.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Failed to register rack parts: {e}");
            }
        }
    }

    /// <summary>Supplies names/descriptions for the new parts without any localization files on disk.</summary>
    [HarmonyPatch(typeof(PartLocalizationIO), nameof(PartLocalizationIO.GetPartLocalization))]
    internal static class PartLocalizationPatch
    {
        private static bool Prefix(string localizationID, ref PartLocalization __result)
        {
            if (string.IsNullOrEmpty(localizationID)) return true;

            string name, description;
            if (Matches(localizationID, RackKinds.ProjectileRackName))
            {
                name = "Projectile Rack";
                description = "Stows projectiles for the selected cannon. Each load needs one projectile " +
                              "and one charge; the loader fetches both, so load time adds the trip to each rack.";
            }
            else if (Matches(localizationID, RackKinds.ChargeRackName))
            {
                name = "Charge Rack";
                description = "Stows propellant charges for the selected cannon. Each load needs one " +
                              "projectile and one charge; the loader fetches both, so load time adds the trip to each rack.";
            }
            else if (Matches(localizationID, Launchers.PartName))
            {
                name = "Launcher";
                description = "Fires rockets and missiles.";
            }
            else if (Matches(localizationID, Autocannons.PartName))
            {
                name = "Autocannon";
                description = "Rapid-fire cannon, 20 to 57 mm, fed from a magazine.";
            }
            else if (Matches(localizationID, RackKinds.MagazineName))
            {
                name = "Magazine";
                description = "Feeds an autocannon. Box, shell tray or drum, set in the autocannon's panel.";
            }
            else
            {
                return true;
            }

            __result = new PartLocalization { name = name, description = description };
            return false;
        }

        private static bool Matches(string id, string partName)
        {
            if (id.Equals(partName, StringComparison.OrdinalIgnoreCase)) return true;
            // Tolerate ids given as paths or with extensions, e.g. "Parts/chargeRack.xml".
            var file = System.IO.Path.GetFileNameWithoutExtension(id.Replace('\\', '/'));
            return file.Equals(partName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
