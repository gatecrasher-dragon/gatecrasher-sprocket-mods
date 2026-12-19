using System;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// HE bursts against ERA (design §4e): a shell that bursts on or right next to a tile without penetrating it
    /// never reaches the tile's hit list, so it is caught from Ammunition Overhaul's shell events instead
    /// (ShellEvent.Explosion, raised for every HE / HEAT / APHE burst with its position and calibre). A burst of at
    /// least the trigger calibre within "Burst reach" of a tile's box sets that tile off; it is removed at the end
    /// of the frame like a direct hit. Bursts behind armour (inside the hull) are too far from exterior tiles to
    /// reach them. Without Ammunition Overhaul there is no burst trigger (direct hits still work).
    /// </summary>
    internal static class EraBurst
    {
        internal static ConfigEntry<float> ReachM;
        private static bool hooked;

        internal static void Bind(ConfigFile cfg)
        {
            ReachM = cfg.Bind("ERA", "Burst reach (m)", 0.15f, "A burst this close to a tile's surface sets it off.");
        }

        /// <summary>Subscribes once Ammunition Overhaul is loaded (soft dependency; safe to call repeatedly).</summary>
        internal static void TryHook()
        {
            if (hooked) return;
            hooked = true;
            if (Type.GetType("AmmoOverhaul.ShellEffects, AmmoOverhaul") == null)
            {
                Plugin.Verb("ERA: Ammunition Overhaul not loaded; HE bursts do not set tiles off.");
                return;
            }
            try { Subscribe(); Plugin.Verb("ERA: listening for HE bursts."); }
            catch (Exception e) { Plugin.Logger.LogWarning($"ERA burst hook failed: {e.Message}"); }
        }

        // Kept in its own method so AmmoOverhaul types are only resolved when the mod is present.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Subscribe() => AmmoOverhaul.ShellEffects.EventRaised += OnShellEvent;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnShellEvent(AmmoOverhaul.ShellEventInfo info)
        {
            if (info.Event != AmmoOverhaul.ShellEvent.Explosion) return;
            if (info.CalibreMm < Era.TriggerCalibreMm.Value) return;
            Era.Burst(info.Position, ReachM.Value);
        }
    }
}
