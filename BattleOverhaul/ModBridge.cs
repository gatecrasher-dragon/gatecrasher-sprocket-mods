using System;
using System.Reflection;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>The other overhaul mods' public Api classes, by reflection: each works without the others installed.</summary>
    internal static class ModBridge
    {
        private static bool resolved;
        private static Func<GameObject, string> doing, hitShell;
        private static Func<GameObject, GameObject> hitBy;
        private static Func<GameObject, bool> repairing, knockedOut;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var ai = asm.GetType("AIOverhaul.Api", false);
                    var m = ai?.GetMethod("Doing", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (m != null) doing = (Func<GameObject, string>)Delegate.CreateDelegate(typeof(Func<GameObject, string>), m, false);
                    var k = ai?.GetMethod("KnockedOut", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (k != null) knockedOut = (Func<GameObject, bool>)Delegate.CreateDelegate(typeof(Func<GameObject, bool>), k, false);
                    var ka = asm.GetType("AmmoOverhaul.KillApi", false);
                    var hb = ka?.GetMethod("LastHitBy", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (hb != null) hitBy = (Func<GameObject, GameObject>)Delegate.CreateDelegate(typeof(Func<GameObject, GameObject>), hb, false);
                    var hs = ka?.GetMethod("LastHitShell", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (hs != null) hitShell = (Func<GameObject, string>)Delegate.CreateDelegate(typeof(Func<GameObject, string>), hs, false);
                    var mo = asm.GetType("ModuleOverhaul.Api", false);
                    var r = mo?.GetMethod("IsRepairing", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (r != null) repairing = (Func<GameObject, bool>)Delegate.CreateDelegate(typeof(Func<GameObject, bool>), r, false);
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Mod bridge ({asm.GetName().Name}): {e.Message}"); }
            }
            Plugin.Logger.LogInfo($"Mod bridge: AI Overhaul activity {(doing != null ? "found" : "not installed")}, Module Overhaul repairs {(repairing != null ? "found" : "not installed")}, Ammo Overhaul kill credit {(hitBy != null ? "found" : "not installed")}.");
        }

        /// <summary>AI Overhaul's name for what the tank is doing, or null.</summary>
        internal static string Doing(GameObject vehicle)
        {
            Resolve();
            if (doing == null || vehicle == null) return null;
            try { return doing(vehicle); } catch { return null; }
        }

        /// <summary>Knocked out by AI Overhaul's reckoning (crew dead, or immobile with the commander dead): the game itself
        /// does not always clear the control type.</summary>
        internal static bool KnockedOut(GameObject vehicle)
        {
            Resolve();
            if (knockedOut == null || vehicle == null) return false;
            try { return knockedOut(vehicle); } catch { return false; }
        }

        /// <summary>The vehicle that fired the last shell to hit this one (Ammo Overhaul), or null.</summary>
        internal static GameObject LastHitBy(GameObject victim)
        {
            Resolve();
            if (hitBy == null || victim == null) return null;
            try { return hitBy(victim); } catch { return null; }
        }

        /// <summary>"125 mm APFSDS": the last shell to hit this vehicle (Ammo Overhaul), or null.</summary>
        internal static string LastHitShell(GameObject victim)
        {
            Resolve();
            if (hitShell == null || victim == null) return null;
            try { return hitShell(victim); } catch { return null; }
        }

        /// <summary>The crew is repairing the vehicle (Module Overhaul).</summary>
        internal static bool Repairing(GameObject vehicle)
        {
            Resolve();
            if (repairing == null || vehicle == null) return false;
            try { return repairing(vehicle); } catch { return false; }
        }
    }
}
