using System;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.SettingConfiguration;
using Sprocket.UI;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// Options > Gameplay: a "Module Overhaul" section with the module repair dropdown and verbose logging.
    /// Values live in the BepInEx config (the game's Settings.json has a fixed set of keys) and apply at once,
    /// like the Ammo Overhaul section above it.
    /// </summary>
    [HarmonyPatch(typeof(GameplaySettingsMenu), nameof(GameplaySettingsMenu.DisplayGUI))]
    [HarmonyAfter("sprocket.ammooverhaul")]
    internal static class SettingsSection
    {
        private static UnityAction<int> onRepair;
        private static Il2CppSystem.Action<bool> onVerbose, onBattery;
        private static GameplaySettingsMenu lastMenu;
        private static Il2CppGeneric.IReadOnlyList<string> repairOptions;

        private static void Postfix(GameplaySettingsMenu __instance, IGUILayout layout)
        {
            try
            {
                if (layout == null || Plugin.Repair == null) return;
                lastMenu = __instance;
                onRepair ??= DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                {
                    if (i < 0 || i > 2) return;
                    Plugin.Repair.Value = (RepairMode)i;
                    Plugin.Logger.LogInfo($"Module repair: {Plugin.Repair.Value}.");
                    Repaint();
                }));
                onVerbose ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    Plugin.Verbose.Value = v;
                    Repaint();
                }));
                onBattery ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    Power.RequireBattery.Value = v;
                    Repaint();
                }));
                if (repairOptions == null)
                {
                    var list = new Il2CppGeneric.List<string>();
                    list.Add("Full repair");
                    list.Add("Damaged only");
                    list.Add("No repair");
                    repairOptions = new Il2CppGeneric.IReadOnlyList<string>(list.Pointer);
                }

                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Header("Module Overhaul");
                drawer.Dropdown("Module repair", repairOptions, (int)Plugin.Repair.Value, onRepair, null);
                // Temporary: lets older designs without a Battery part pass the designer check.
                if (Power.RequireBattery != null) drawer.ToggleField("Battery required", Power.RequireBattery.Value, onBattery, null);
                drawer.ToggleField("Verbose logging", Plugin.Verbose.Value, onVerbose, null);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Module Overhaul options section failed: {e.Message}");
            }
        }

        private static void Repaint()
        {
            try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
        }
    }
}
