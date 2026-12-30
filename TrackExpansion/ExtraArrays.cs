using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Placements;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Tracks.Editor;
using UnityEngine;
using Duplicate = Sprocket.Vehicles.Operations.Duplicate;

namespace TrackExpansion
{
    /// <summary>
    /// Several road wheel arrays on one track (design\research-multi-array.md), so suspension types can be mixed on one belt.
    ///
    /// An extra array is an ordinary vanilla wheelMountArray object parented to the track, with its own array, mount and
    /// wheel blueprints. Vanilla saves and loads it like the main array; the track just never builds it. We do:
    /// - Find: every build, the track's child arrays other than its rollers and main array are its extras (so load,
    ///   duplicate, undo and delete need no bookkeeping of our own).
    /// - Build: after the main array's TrackBuild, the extras' TrackBuild with the same flags and context.
    /// - Belt, physics, damage: while the track reads its wheels (BuildWheelBuffers, EnableBehaviour, DisableBehaviour,
    ///   BuildDamageModelColliders) the main array's spawner holds the main mounts followed by every extra mount, so
    ///   vanilla code lays the belt over all wheels, enables every arm and bogie, and splits the weight over all mounts.
    /// - Alt-drag: road wheel arrays get DuplicateEnabled and MirrorWithDuplicate, and the two tracks' main arrays are
    ///   linked as mirrors, so vanilla Alt-drag copies an array on both tracks. The copies get their own blueprints
    ///   (left copy) or link to the left copy's (right copy), so both sides stay one design.
    /// - Editor: when the selection is an extra array, the track panel is built and drawn with that array swapped in as
    ///   the main one, so it edits the extra's wheel, suspension type and layout.
    /// Vehicle-wide suspension settings (arm length, angle, damper, torsion bar) are still shared by every array.
    /// </summary>
    internal static class ExtraArrays
    {
        private static readonly Dictionary<IntPtr, List<WheelMountArray>> Extras = new();

        /// <summary>Tracks whose main array is temporarily swapped for an extra by the editor: track → the real main array.</summary>
        private static readonly Dictionary<IntPtr, WheelMountArray> SwappedMain = new();

        internal static WheelMountArray MainOf(TrackAssembly track) => Main(track);
        internal static List<WheelMountArray> ExtrasOf(TrackAssembly track) => Of(track);

        private static WheelMountArray Main(TrackAssembly track) =>
            SwappedMain.TryGetValue(track.Pointer, out var main) ? main : track.suspensionMountAssemblies;

        private static List<WheelMountArray> Of(TrackAssembly track) =>
            Extras.TryGetValue(track.Pointer, out var list) ? list : null;

        private static bool Same(Il2CppSystem.Object a, Il2CppSystem.Object b) =>
            a != null && b != null && a.Pointer == b.Pointer;

        /// <summary>Finds the track's extra arrays and attaches any new one.</summary>
        private static void Scan(TrackAssembly track)
        {
            var main = Main(track);
            var rollers = track.rollerAssemblies;
            var list = new List<WheelMountArray>();
            var found = track.transform.GetComponentsInChildren(Il2CppType.Of<WheelMountArray>(), true);
            foreach (var c in found)
            {
                var a = c.TryCast<WheelMountArray>();
                if (a == null || Same(a, main) || Same(a, rollers)) continue;
                if (a.vehicleObject == null || VehicleObject.IsMarkedForDestroy(a.vehicleObject) || VehicleObject.IsReleased(a.vehicleObject)) continue;
                if (!Same(a.parentAssembly, track))
                {
                    a.TrackInitiation(track, track.tech);
                    Plugin.Logger.LogInfo($"Extra road wheel array attached to the {(track.LeftSide ? "left" : "right")} track.");
                }
                list.Add(a);
            }
            if (list.Count > 0) Extras[track.Pointer] = list; else Extras.Remove(track.Pointer);

            AllowDuplicate(main);
            foreach (var a in list) { AllowDuplicate(a); AllowPickup(a); }
            if (SideLink.Linked(track)) LinkMainMirrors(track, main);
        }

        /// <summary>Extra arrays can be picked up, which is how the designer deletes a part. The main array stays locked, so a track always keeps one.</summary>
        private static void AllowPickup(WheelMountArray array)
        {
            var t = array?.VehicleTransform;
            if (t != null && (t.options & PlacementOptions.LockAttachStatus) != 0) t.options &= ~PlacementOptions.LockAttachStatus;
        }

        private static void AllowDuplicate(WheelMountArray array)
        {
            var t = array?.VehicleTransform;
            if (t == null) return;
            var want = t.options | PlacementOptions.DuplicateEnabled | PlacementOptions.MirrorWithDuplicate;
            if (t.options != want) t.options = want;
        }

        /// <summary>Links the left and right main arrays as mirrors, so Alt-drag copies both sides.</summary>
        private static void LinkMainMirrors(TrackAssembly track, WheelMountArray main)
        {
            var t = main?.VehicleTransform;
            if (t == null || t.Mirror != null) return;
            var root = track.VehicleRoot;
            if (root == null) return;
            foreach (var c in root.transform.GetComponentsInChildren(Il2CppType.Of<TrackAssembly>(), true))
            {
                var other = c.TryCast<TrackAssembly>();
                if (other == null || Same(other, track) || other.LeftSide == track.LeftSide) continue;
                var otherMain = Main(other)?.VehicleTransform;
                if (otherMain == null || otherMain.Mirror != null) continue;
                VehicleTransform.SetMirrors(t, otherMain);
                return;
            }
        }

        // ---- Find and build

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildTrackBlueprint))]
        private static class FindOnBuild
        {
            // A build during an editor swap must see the real main array.
            private static void Prefix(TrackAssembly __instance, out WheelMountArray __state)
            {
                __state = null;
                try
                {
                    if (SwappedMain.TryGetValue(__instance.Pointer, out var main))
                    {
                        __state = __instance.suspensionMountAssemblies;
                        __instance.suspensionMountAssemblies = main;
                        SwappedMain.Remove(__instance.Pointer);
                    }
                    Scan(__instance);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, find: {e}"); }
            }

            private static void Postfix(TrackAssembly __instance, WheelMountArray __state)
            {
                if (__state == null) return;
                SwappedMain[__instance.Pointer] = __instance.suspensionMountAssemblies;
                __instance.suspensionMountAssemblies = __state;
            }
        }

        [HarmonyPatch(typeof(WheelMountArray), nameof(WheelMountArray.TrackBuild))]
        private static class BuildExtras
        {
            private static bool busy;

            private static void Postfix(WheelMountArray __instance, TrackBuildFlags flags, TrackBuildContext buildContext)
            {
                if (busy) return;
                try
                {
                    var track = __instance.parentAssembly;
                    if (track == null || !Same(__instance, Main(track))) return;
                    var extras = Of(track);
                    if (extras == null) return;
                    busy = true;
                    foreach (var a in extras) a.TrackBuild(flags, buildContext);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, build: {e}"); }
                finally { busy = false; }
            }
        }

        // ---- Belt, physics and damage: the main spawner briefly holds every mount

        private static Il2CppReferenceArray<WheelMount> Combine(TrackAssembly track)
        {
            var extras = Of(track);
            var spawner = Main(track)?.spawner;
            if (extras == null || spawner == null || spawner.assemblies == null) return null;
            var all = new List<WheelMount>();
            foreach (var m in spawner.assemblies) if (m != null) all.Add(m);
            foreach (var a in extras)
            {
                var s = a.spawner;
                if (s?.assemblies == null) continue;
                foreach (var m in s.assemblies) if (m != null) all.Add(m);
            }
            var original = spawner.assemblies;
            var combined = new Il2CppReferenceArray<WheelMount>(all.Count);
            for (int i = 0; i < all.Count; i++) combined[i] = all[i];
            spawner.assemblies = combined;
            return original;
        }

        private static void Restore(TrackAssembly track, Il2CppReferenceArray<WheelMount> original)
        {
            if (original == null) return;
            var spawner = Main(track)?.spawner;
            if (spawner != null) spawner.assemblies = original;
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildWheelBuffers))]
        private static class Buffers
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Guard(() => Combine(__instance));
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.EnableBehaviour))]
        private static class Enable
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Guard(() => Combine(__instance));
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.DisableBehaviour))]
        private static class Disable
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Guard(() => Combine(__instance));
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildDamageModelColliders))]
        private static class Damage
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Guard(() => Combine(__instance));
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        private static Il2CppReferenceArray<WheelMount> Guard(Func<Il2CppReferenceArray<WheelMount>> f)
        {
            try { return f(); }
            catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, combine: {e}"); return null; }
        }

        // ---- Alt-drag

        [HarmonyPatch(typeof(Duplicate), nameof(Duplicate.Execute))]
        private static class Adopt
        {
            private static void Postfix(Duplicate __instance)
            {
                try
                {
                    var copies = new List<(WheelMountArray array, TrackAssembly track)>();
                    foreach (var d in __instance.dupes)
                    {
                        var src = d.Source?.Object;
                        if (src == null) continue;
                        var dupe = __instance.GetDupe(src);
                        var array = Behaviour<WheelMountArray>(dupe);
                        var track = Behaviour<TrackAssembly>(array?.Parent);
                        if (array == null || track == null || Same(array, track.rollerAssemblies)) continue;
                        copies.Add((array, track));
                    }
                    if (copies.Count == 0) return;

                    // Left copies (and unpaired ones) get their own blueprints; right copies share their mirror's.
                    foreach (var (a, t) in copies)
                        if (t.LeftSide || a.VehicleTransform?.Mirror == null)
                        {
                            // Its own layout in mm (Forward / Height / Side, length, count), free of the chassis length.
                            var layout = a.arrayBlueprintSlot.Copy();
                            if (layout != null && layout.SyncLength) { layout.SyncLength = false; layout.MarkModified(); }
                            a.sharedMountBlueprintSlot.Copy(); a.sharedWheelBlueprintSlot.Copy();
                        }
                    foreach (var (a, t) in copies)
                    {
                        if (t.LeftSide) continue;
                        var mirror = Behaviour<WheelMountArray>(a.VehicleTransform?.Mirror?.GetComponent(Il2CppType.Of<VehicleObject>())?.TryCast<VehicleObject>());
                        if (mirror == null) continue;
                        a.arrayBlueprintSlot.Load(mirror.arrayBlueprintSlot.registeredBlueprint.ID);
                        a.sharedMountBlueprintSlot.Load(mirror.sharedMountBlueprintSlot.registeredBlueprint.ID);
                        a.sharedWheelBlueprintSlot.Load(mirror.sharedWheelBlueprintSlot.registeredBlueprint.ID);
                    }
                    foreach (var (_, t) in copies) t.RequestRebuild();
                    Plugin.Logger.LogInfo($"Alt-drag: {copies.Count} road wheel array cop{(copies.Count == 1 ? "y" : "ies")} added.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, duplicate: {e}"); }
            }
        }

        private static T Behaviour<T>(VehicleObject obj) where T : Il2CppSystem.Object
        {
            if (obj?.behaviours == null) return null;
            foreach (var b in obj.behaviours)
            {
                var t = b?.TryCast<T>();
                if (t != null) return t;
            }
            return null;
        }

        // ---- Editor: edit the selected extra array

        private static WheelMountArray pendingSelection;
        private static readonly Dictionary<IntPtr, WheelMountArray> EditorArray = new();

        [HarmonyPatch(typeof(TrackEditorModule), nameof(TrackEditorModule.CreateEditors))]
        private static class Select
        {
            private static void Prefix(Il2CppSystem.Collections.Generic.IReadOnlyList<VehicleComponent> selection)
            {
                pendingSelection = null;
                try
                {
                    var col = selection.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleComponent>>();
                    for (int i = 0; i < col.Count; i++)
                    {
                        var c = selection[i];
                        var array = c?.TryCast<WheelMountArray>() ?? c?.TryCast<WheelMount>()?.parentArray?.TryCast<WheelMountArray>();
                        var track = array?.parentAssembly;
                        if (track == null) continue;
                        var extras = Of(track);
                        if (extras != null && extras.Exists(a => Same(a, array))) { pendingSelection = array; return; }
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, selection: {e}"); }
            }

            private static void Postfix() => pendingSelection = null;
        }

        private static bool SwapIn(TrackEditor editor, TrackAssembly track, WheelMountArray extra)
        {
            if (track == null || extra == null || SwappedMain.ContainsKey(track.Pointer)) return false;
            SwappedMain[track.Pointer] = track.suspensionMountAssemblies;
            track.suspensionMountAssemblies = extra;
            return true;
        }

        private static void SwapOut(TrackAssembly track)
        {
            if (track == null || !SwappedMain.TryGetValue(track.Pointer, out var main)) return;
            track.suspensionMountAssemblies = main;
            SwappedMain.Remove(track.Pointer);
        }

        [HarmonyPatch(typeof(TrackEditor), MethodType.Constructor, new[] { typeof(TrackAssembly), typeof(Sprocket.VehicleDesigner.Access.Editors.IVehicleComponentEditorGateway), typeof(TrackDesignerText), typeof(Sprocket.Vehicles.Tracks.Belts.TrackBelt), typeof(WheelMount) })]
        private static class EditorCtor
        {
            private static void Prefix(TrackAssembly track, out bool __state)
            {
                __state = false;
                try
                {
                    var extra = pendingSelection;
                    if (extra != null && Same(extra.parentAssembly, track)) __state = SwapIn(null, track, extra);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, editor: {e}"); }
            }

            private static void Postfix(TrackEditor __instance, TrackAssembly track, bool __state)
            {
                if (!__state) return;
                EditorArray[__instance.Pointer] = track.suspensionMountAssemblies;
                SwapOut(track);
            }
        }

        /// <summary>Every TrackEditor call that reads the track's arrays runs with its extra swapped in.</summary>
        [HarmonyPatch]
        private static class EditorCalls
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(TrackEditor), nameof(TrackEditor.OnGUI));
                yield return AccessTools.Method(typeof(TrackEditor), nameof(TrackEditor.OnComponentRebuilt));
                yield return AccessTools.Method(typeof(TrackEditor), nameof(TrackEditor.GetSelection));
                yield return AccessTools.Method(typeof(TrackEditor), nameof(TrackEditor.SaveBlueprint));
                yield return AccessTools.Method(typeof(TrackEditor), nameof(TrackEditor.LoadBlueprint));
            }

            private static void Prefix(TrackEditor __instance, out TrackAssembly __state)
            {
                __state = null;
                try
                {
                    if (!EditorArray.TryGetValue(__instance.Pointer, out var extra)) return;
                    var track = extra.parentAssembly;
                    if (track == null || VehicleObject.IsReleased(extra.vehicleObject)) { EditorArray.Remove(__instance.Pointer); return; }
                    if (SwapIn(__instance, track, extra)) __state = track;
                }
                catch (Exception e) { Plugin.Logger.LogError($"Extra arrays, editor: {e}"); }
            }

            private static void Postfix(TrackAssembly __state) => SwapOut(__state);
        }
    }
}
