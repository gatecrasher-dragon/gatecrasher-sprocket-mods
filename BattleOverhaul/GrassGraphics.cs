using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Two rows in the game's Graphics options, under our grass distance: "Grass density (%)" (50-200, scales how much
    /// grass generated maps plant; takes effect on the next map) and "Grass shadows" (the game's BRG grass renderer has
    /// a shadow switch per prototype group; we flip the groups our terrain grass uses, so trees keep theirs).
    /// </summary>
    internal static class GrassGraphics
    {
        public static string Report = "";

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Sprocket.SettingConfiguration.GraphicsSettingsMenu), "DisplayGUI"),
                postfix: new HarmonyMethod(typeof(GrassGraphics), nameof(OptionsGUI)));
            h.Patch(AccessTools.Method(typeof(Sprocket.GraphicsSettings), nameof(Sprocket.GraphicsSettings.Apply), Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(GrassGraphics), nameof(ApplyShadows)));
        }

        private static Il2CppSystem.Action<float> onDensity;
        private static Il2CppSystem.Action<bool> onShadows;

        private static void OptionsGUI(Sprocket.UI.IGUILayout layout)
        {
            try
            {
                if (layout == null) return;
                onDensity ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Plugin.GrassDensityScale.Value = MathF.Round(v / 5f) * 0.05f));
                onShadows ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => { Plugin.GrassShadows.Value = v; ApplyShadows(); }));
                var d = new Sprocket.UI.IGUIElementDrawer(layout.Pointer);
                d.Slider("Grass density (%)", (int)Math.Clamp(MathF.Round(Plugin.GrassDensityScale.Value * 100f), 50f, 200f), 50, 200, onDensity);
                d.ToggleField("Grass shadows", Plugin.GrassShadows.Value, onShadows, "");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Grass options: " + e.Message); }
        }

        /// <summary>Switches shadows for the BRG groups of every terrain's grass and flowers (not its trees).</summary>
        public static void ApplyShadows()
        {
            try
            {
                bool on = Plugin.GrassShadows.Value;
                var groups = new HashSet<IntPtr>();
                int protos = 0;
                foreach (var t in Terrain.activeTerrains)
                {
                    var dps = t?.terrainData?.detailPrototypes;
                    if (dps == null) continue;
                    foreach (var dp in dps)
                    {
                        var pf = dp?.prototype;
                        if (pf == null) continue;
                        var extra = pf.GetComponent<BRGInstancedRenderer.BRGPrototypeExtraData>();
                        if (extra == null) continue;
                        protos++;
                        var g = extra.prototypeGroup;
                        if (g != null && groups.Add(g.Pointer)) g.SetShadowsEnabled(on);
                        else if (g == null) extra.forceDisableShadows = !on;
                    }
                }
                Report = $"grass shadows {(on ? "on" : "off")} ({groups.Count} groups, {protos} prototypes)";
            }
            catch (Exception e) { Report = "grass shadows: " + e.Message; }
        }
    }
}
