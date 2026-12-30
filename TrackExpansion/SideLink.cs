using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Tracks.Editor;

namespace TrackExpansion
{
    /// <summary>
    /// "Mirror sides" in the track panel (user, 2026-12-29). Vanilla shares one design between the two tracks, so a
    /// Tiger's reversed suspension on one side can't be built. Off: the other side gets its own copies of the road wheel
    /// arrays, rollers, sprocket and idler designs, and the mirror links between the arrays are cleared, so each side is
    /// edited on its own. On: the other side takes the selected side's designs again. Linked or not is read from the data
    /// (both sides naming the same array blueprint), so it saves with the vehicle and nothing extra is stored. The track
    /// itself (length, separation, brakes) and the belt stay shared, as does vanilla's per-side mount offset that keeps
    /// torsion bars clear of each other.
    /// </summary>
    internal static class SideLink
    {
        internal static TrackAssembly Other(TrackAssembly track)
        {
            var root = track?.VehicleRoot;
            if (root == null) return null;
            foreach (var c in root.transform.GetComponentsInChildren(Il2CppType.Of<TrackAssembly>(), true))
            {
                var t = c.TryCast<TrackAssembly>();
                if (t != null && t.Pointer != track.Pointer && t.LeftSide != track.LeftSide) return t;
            }
            return null;
        }

        internal static bool Linked(TrackAssembly track)
        {
            var other = Other(track);
            if (other == null) return true;
            int? a = ExtraArrays.MainOf(track)?.arrayBlueprintSlot?.registeredBlueprint?.ID;
            int? b = ExtraArrays.MainOf(other)?.arrayBlueprintSlot?.registeredBlueprint?.ID;
            return a == null || b == null || a == b;
        }

        private static void Link<T>(BlueprintSlot<T> to, BlueprintSlot<T> from) where T : Blueprint, new()
        {
            var rb = from?.registeredBlueprint;
            if (to != null && rb != null) to.Load(rb.ID);
        }

        private static void Own<T>(BlueprintSlot<T> slot) where T : Blueprint, new()
        {
            if (slot?.registeredBlueprint != null) slot.Copy();
        }

        private static void Arrays(WheelMountArray to, WheelMountArray from, bool link)
        {
            if (to == null) return;
            if (link && from != null)
            {
                Link(to.arrayBlueprintSlot, from.arrayBlueprintSlot);
                Link(to.sharedMountBlueprintSlot, from.sharedMountBlueprintSlot);
                Link(to.sharedWheelBlueprintSlot, from.sharedWheelBlueprintSlot);
                if (to.VehicleTransform != null && from.VehicleTransform != null && to.VehicleTransform.Mirror == null)
                    VehicleTransform.SetMirrors(from.VehicleTransform, to.VehicleTransform);
            }
            else
            {
                Own(to.arrayBlueprintSlot); Own(to.sharedMountBlueprintSlot); Own(to.sharedWheelBlueprintSlot);
                to.VehicleTransform?.ClearMirrors();
            }
        }

        private static void Mount(WheelMount to, WheelMount from, bool link)
        {
            if (to == null) return;
            if (link && from != null) { Link(to.mountBlueprintSlot, from.mountBlueprintSlot); Link(to.wheelBlueprintSlot, from.wheelBlueprintSlot); }
            else { Own(to.mountBlueprintSlot); Own(to.wheelBlueprintSlot); }
        }

        /// <summary>link: the other side takes <paramref name="source"/>'s designs; otherwise it gets its own copies.</summary>
        internal static void Set(TrackAssembly source, bool link)
        {
            var other = Other(source);
            if (other == null) return;
            Arrays(ExtraArrays.MainOf(other), ExtraArrays.MainOf(source), link);
            if (!link) ExtraArrays.MainOf(source)?.VehicleTransform?.ClearMirrors();
            Arrays(other.rollerAssemblies, source.rollerAssemblies, link);
            Mount(other.sprocketAssembly, source.sprocketAssembly, link);
            Mount(other.idlerAssembly, source.idlerAssembly, link);
            var seen = new HashSet<IntPtr>();
            if (other.sprocketAssembly != null) seen.Add(other.sprocketAssembly.Pointer);
            if (other.idlerAssembly != null) seen.Add(other.idlerAssembly.Pointer);
            if (other.frontWheelAssembly != null && seen.Add(other.frontWheelAssembly.Pointer)) Mount(other.frontWheelAssembly, source.frontWheelAssembly, link);
            if (other.rearWheelAssembly != null && seen.Add(other.rearWheelAssembly.Pointer)) Mount(other.rearWheelAssembly, source.rearWheelAssembly, link);

            // Extra arrays pair by order along each track.
            var mine = ExtraArrays.ExtrasOf(source) ?? new List<WheelMountArray>();
            var theirs = ExtraArrays.ExtrasOf(other) ?? new List<WheelMountArray>();
            if (!link) foreach (var a in mine) a.VehicleTransform?.ClearMirrors();
            for (int i = 0; i < theirs.Count; i++) Arrays(theirs[i], i < mine.Count ? mine[i] : null, link);

            // Extra idlers likewise.
            var myIdlers = Idlers.ExtrasOf(source) ?? new List<WheelMount>();
            var theirIdlers = Idlers.ExtrasOf(other) ?? new List<WheelMount>();
            for (int i = 0; i < theirIdlers.Count; i++) Mount(theirIdlers[i], i < myIdlers.Count ? myIdlers[i] : null, link);

            source.RequestRebuild();
            other.RequestRebuild();
            Plugin.Logger.LogInfo(link ? "Track sides linked." : "Track sides unlinked.");
        }

        private static readonly Dictionary<IntPtr, Il2CppSystem.Action<bool>> actions = new();

        [HarmonyPatch(typeof(TrackEditor), nameof(TrackEditor.OnGUI))]
        private static class Panel
        {
            private static void Postfix(TrackEditor __instance, IGUILayout layout)
            {
                try
                {
                    var track = __instance.Component;
                    if (layout == null || track == null || Other(track) == null) return;
                    if (!actions.TryGetValue(__instance.Pointer, out var act))
                    {
                        var editor = __instance;
                        act = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                        {
                            try { var t = editor.Component; if (t != null && v != Linked(t)) Set(t, v); }
                            catch (Exception e) { Plugin.Logger.LogError($"Mirror sides: {e}"); }
                        }));
                        actions[__instance.Pointer] = act;
                    }
                    new IGUIElementDrawer(layout.Pointer).ToggleField("Mirror sides", Linked(track), act, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Mirror sides panel: {e.Message}"); }
            }
        }
    }
}
