using System;
using System.Reflection;
using UnityEngine;

namespace AIOverhaul
{
    /// <summary>
    /// Talks to the Module Overhaul's public Api by reflection, so this mod also works without it (every tank then
    /// counts as having a working radio).
    /// </summary>
    internal static class ModuleBridge
    {
        private static bool resolved;
        private static Func<GameObject, bool> radioWorking;
        private static Func<GameObject, Vector3, Vector3, int> laserFired;

        /// <summary>Module Overhaul's rangefinder hook: the tank ranges along a line (it only counts with a working
        /// laser rangefinder or Digital FCS; laser warning sensors on the line then warn their tank).</summary>
        internal static void LaserRangefinderActivated(GameObject vehicle, Vector3 origin, Vector3 direction)
        {
            Resolve();
            if (laserFired == null || vehicle == null) return;
            try { laserFired(vehicle, origin, direction); } catch { }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var api = asm.GetType("ModuleOverhaul.Api", false);
                    if (api == null) continue;
                    var m = api.GetMethod("RadioWorking", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null);
                    if (m != null) radioWorking = (Func<GameObject, bool>)Delegate.CreateDelegate(typeof(Func<GameObject, bool>), m, false);
                    var lf = api.GetMethod("LaserRangefinderActivated", BindingFlags.Public | BindingFlags.Static);
                    if (lf != null) laserFired = (Func<GameObject, Vector3, Vector3, int>)Delegate.CreateDelegate(typeof(Func<GameObject, Vector3, Vector3, int>), lf, false);
                    break;
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Module Overhaul API could not be used: {e.Message}"); radioWorking = null; }
        }

        /// <summary>A working, powered radio on the vehicle; true without Module Overhaul.</summary>
        internal static bool RadioWorking(GameObject vehicle)
        {
            Resolve();
            if (radioWorking == null || vehicle == null) return true;
            try { return radioWorking(vehicle); } catch { return true; }
        }
    }
}
