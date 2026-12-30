using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.ContinuousTracks;
using Sprocket.Placements;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Tracks.Editor;
using UnityEngine;
using Duplicate = Sprocket.Vehicles.Operations.Duplicate;

namespace TrackExpansion
{
    /// <summary>
    /// Idlers (user, 2026-12-29; design\research-idlers.md).
    /// - Extra idlers: Alt-drag the idler to add another hull-fixed wheel to the same track; pick one up to delete it. Each
    ///   is a vanilla fixed wheel mount parented to the track with its own designs, placed by its own Forward / Height
    ///   offsets from the track centre. Next to an end of the track it is an idler (wrap pinned); on the return run it
    ///   behaves as a return roller, so it never stiffens the suspension under it.
    /// - "Idler" toggle in the track panel: off, the belt wraps the end road wheel instead. Vanilla can't run a track
    ///   without its idler object, so it stays in the vehicle, hidden and out of the belt, physics and damage. Saved as a
    ///   key vanilla ignores, so the vehicle loads in vanilla with its idler back.
    /// - Belt order: the belt follows the wheel list as one loop, so the bottom run is sorted front→rear here. That also
    ///   puts road wheels of extra arrays in their place along the track.
    /// </summary>
    internal static class Idlers
    {
        private const string OffKey = "teIdlerOff";
        private const byte RoadContact = 0x08, Roadwheel = 0x02, Unpin = 0x01, Sprocket = 0x04, Idler = 0x20, Roller = 0x10;

        private static readonly HashSet<IntPtr> Off = new();
        private static readonly Dictionary<IntPtr, List<WheelMount>> Extras = new();

        internal static bool IsOff(TrackAssembly track) => track != null && Off.Contains(track.Pointer);
        internal static List<WheelMount> ExtrasOf(TrackAssembly track) =>
            track != null && Extras.TryGetValue(track.Pointer, out var l) ? l : null;

        private static bool Same(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase a, Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase b) => a != null && b != null && a.Pointer == b.Pointer;

        private static bool IsMainIdler(WheelMount m)
        {
            var track = m?.ParentAssembly?.TryCast<TrackAssembly>();
            return track != null && Same(m, track.idlerAssembly);
        }

        // ---- Find

        private static void Scan(TrackAssembly track)
        {
            var list = new List<WheelMount>();
            foreach (var c in track.transform.GetComponentsInChildren(Il2CppType.Of<WheelMount>(), true))
            {
                var m = c.TryCast<WheelMount>();
                if (m == null || m.parentArray != null || Same(m, track.sprocketAssembly) || Same(m, track.idlerAssembly)) continue;
                if (m.vehicleObject == null || VehicleObject.IsMarkedForDestroy(m.vehicleObject) || VehicleObject.IsReleased(m.vehicleObject)) continue;
                if (m.mountBlueprintSlot?.Blueprint == null || m.wheelBlueprintSlot?.Blueprint == null) continue;
                if (!Same(m.ParentAssembly, track))
                {
                    m.TrackInitiation(track.VUID, new IWheelMountParentAssembly(track.Pointer));
                    Plugin.Logger.LogInfo($"Extra idler attached to the {(track.LeftSide ? "left" : "right")} track.");
                }
                var t = m.VehicleTransform;
                if (t != null && (t.options & PlacementOptions.LockAttachStatus) != 0) t.options &= ~PlacementOptions.LockAttachStatus;
                Allow(t);
                list.Add(m);
            }
            if (list.Count > 0) Extras[track.Pointer] = list; else Extras.Remove(track.Pointer);

            Allow(track.idlerAssembly?.VehicleTransform);
            LinkIdlerMirrors(track);
        }

        private static void Allow(VehicleTransform t)
        {
            if (t == null) return;
            var want = t.options | PlacementOptions.DuplicateEnabled | PlacementOptions.MirrorWithDuplicate;
            if (t.options != want) t.options = want;
        }

        /// <summary>Left and right idlers as mirrors, so Alt-drag adds a pair.</summary>
        private static void LinkIdlerMirrors(TrackAssembly track)
        {
            var t = track.idlerAssembly?.VehicleTransform;
            if (t == null || t.Mirror != null || !SideLink.Linked(track)) return;
            var other = SideLink.Other(track)?.idlerAssembly?.VehicleTransform;
            if (other != null && other.Mirror == null) VehicleTransform.SetMirrors(t, other);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildTrackBlueprint))]
        private static class FindOnBuild
        {
            private static void Prefix(TrackAssembly __instance)
            {
                try { Scan(__instance); }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, find: {e}"); }
            }
        }

        // ---- Build the extras, centred on the track

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildEndWheels))]
        private static class BuildExtras
        {
            private static void Postfix(TrackAssembly __instance, TrackBuildFlags buildFlags, TrackBuildContext buildContext)
            {
                try
                {
                    var extras = ExtrasOf(__instance);
                    var source = __instance.suspensionMountAssemblies?.PartInfoSource;
                    if (extras == null || source == null) return;
                    foreach (var m in extras)
                    {
                        var wheel = m.wheelBlueprintSlot.Blueprint;
                        TrackWheelModelInfo info;
                        wheel.GetModelInfo(source, out info);
                        var layout = __instance.GetSingleLayoutBuilder(wheel, ref info, Vector3.zero);
                        m.TrackBuildInternal(layout, buildFlags, buildContext, 0, 1, 0);
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, build: {e}"); }
            }
        }

        // ---- Hide the idler while it is off

        private static readonly Dictionary<IntPtr, List<Renderer>> Hidden = new();

        [HarmonyPatch(typeof(WheelMount), nameof(WheelMount.TrackBuildInternal))]
        private static class HideIdler
        {
            private static void Postfix(WheelMount __instance)
            {
                try
                {
                    if (!IsMainIdler(__instance)) return;
                    SetHidden(__instance, IsOff(__instance.ParentAssembly.TryCast<TrackAssembly>()));
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, hide: {e}"); }
            }
        }

        private static void SetHidden(WheelMount m, bool hide)
        {
            if (hide)
            {
                var list = new List<Renderer>();
                foreach (var c in m.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
                {
                    var r = c.TryCast<Renderer>();
                    if (r != null && r.enabled) { r.enabled = false; list.Add(r); }
                }
                if (Hidden.TryGetValue(m.Pointer, out var old)) list.AddRange(old);
                Hidden[m.Pointer] = list;
            }
            else if (Hidden.Remove(m.Pointer, out var list))
                foreach (var r in list) if (r != null) r.enabled = true;
        }

        [HarmonyPatch(typeof(WheelMount), nameof(WheelMount.EnableTrackPhysicsInternal))]
        private static class SkipEnable
        {
            private static bool Prefix(WheelMount __instance) => !(IsMainIdler(__instance) && IsOff(__instance.ParentAssembly.TryCast<TrackAssembly>()));
        }

        [HarmonyPatch(typeof(WheelMount), nameof(WheelMount.DisableTrackPhysicsInternal))]
        private static class SkipDisable
        {
            private static bool Prefix(WheelMount __instance) => !(IsMainIdler(__instance) && IsOff(__instance.ParentAssembly.TryCast<TrackAssembly>()));
        }

        [HarmonyPatch(typeof(WheelMount), nameof(WheelMount.BuildTrackDamageModelColliders))]
        private static class SkipDamage
        {
            private static bool Prefix(WheelMount __instance) => !(IsMainIdler(__instance) && IsOff(__instance.ParentAssembly.TryCast<TrackAssembly>()));
        }

        // ---- Belt and physics wheel lists

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildWheelBuffers))]
        private static class Buffers
        {
            private static void Postfix(TrackAssembly __instance, ref Matrix4x4 worldToLocal, bool rollers,
                Il2CppSystem.Collections.Generic.List<BeltWheelInfo> beltBuffer, Il2CppSystem.Collections.Generic.List<TrackWheel> trackBuffer)
            {
                try
                {
                    if (beltBuffer == null || trackBuffer == null) return;
                    string before = Order(beltBuffer);
                    SortRuns(beltBuffer);
                    if (IsOff(__instance)) RemoveIdler(__instance, beltBuffer, trackBuffer);
                    var extras = ExtrasOf(__instance);
                    if (extras != null) foreach (var m in extras) Insert(m, worldToLocal, beltBuffer, trackBuffer);
                    LogOrder(__instance, beltBuffer, before);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, wheel lists: {e}"); }
            }
        }

        private static readonly Dictionary<IntPtr, string> LastOrder = new Dictionary<IntPtr, string>();

        private static string Order(Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < belt.Count; i++) { var w = belt[i]; sb.Append($" {w.ID}:{(byte)w.Flags:X2}@{w.Position.x:0.00},{w.Position.y:0.00}"); }
            return sb.ToString();
        }

        private static void LogOrder(TrackAssembly track, Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt, string before)
        {
            string s = Order(belt);
            if (LastOrder.TryGetValue(track.Pointer, out var old) && old == s) return;
            LastOrder[track.Pointer] = s;
            Plugin.Logger.LogInfo($"Belt order ({track.name}): game{before}\n  ours{s}");
        }

        /// <summary>Bottom run front→rear; road wheel tops on the return run rear→front.</summary>
        private static void SortRuns(Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt)
        {
            int n = belt.Count;
            var bottom = new List<int>(); var tops = new List<int>();
            for (int i = 0; i < n; i++)
            {
                byte f = (byte)belt[i].Flags;
                if ((f & RoadContact) != 0) bottom.Add(i);
                else if ((f & Roadwheel) != 0) tops.Add(i);
            }
            // Keep the loop's own direction: the bottom run heads from the wheel before it toward the wheel after it.
            bool descending = true;
            if (bottom.Count > 0)
            {
                float before = belt[(bottom[0] - 1 + n) % n].Position.x, after = belt[(bottom[bottom.Count - 1] + 1) % n].Position.x;
                if (before != after) descending = before > after;
                else descending = belt[bottom[0]].Position.x > belt[bottom[bottom.Count - 1]].Position.x;
            }
            if (!Contiguous(bottom, n) || !Contiguous(tops, n)) return;
            Reorder(belt, bottom, descending, reflag: false);
            Reorder(belt, tops, !descending, reflag: true);
        }

        private static bool Contiguous(List<int> slots, int n)
        {
            for (int k = 1; k < slots.Count; k++) if (slots[k] != slots[k - 1] + 1) return false;
            return true;
        }

        private static void Reorder(Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt, List<int> slots, bool descending, bool reflag)
        {
            if (slots.Count < 2) return;
            // BeltWheelInfo is a boxed IL2CPP struct: read everything into plain values before writing anything back.
            var items = new List<Entry>();
            foreach (var i in slots) items.Add(Entry.Read(belt[i]));
            var sorted = new List<Entry>(items);
            sorted.Sort((a, b) => descending ? b.Pos.x.CompareTo(a.Pos.x) : a.Pos.x.CompareTo(b.Pos.x));
            bool same = true;
            for (int k = 0; k < sorted.Count; k++) if (!ReferenceEquals(sorted[k], items[k])) { same = false; break; }
            if (same) return;
            for (int k = 0; k < slots.Count; k++)
            {
                var e = sorted[k];
                if (reflag) e.Flags = (byte)(k == 0 || k == slots.Count - 1 ? Roadwheel | Unpin : Roadwheel);
                belt[slots[k]] = e.Make();
            }
        }

        private sealed class Entry
        {
            public Vector2 Pos; public float Radius; public byte Flags; public Transform Transform; public sbyte ID; public byte Assigned;
            public static Entry Read(BeltWheelInfo w) => new Entry
            { Pos = w.Position, Radius = w.Radius, Flags = (byte)w.Flags, Transform = w.Transform, ID = w.ID, Assigned = w.AssignedSegmentCount };
            public BeltWheelInfo Make()
            {
                var w = new BeltWheelInfo(Pos, Radius, (BeltGenWheelFlags)Flags, Transform, ID);
                if (Assigned != 0) w.AssignedSegmentCount = Assigned;
                return w;
            }
        }

        private static void RemoveIdler(TrackAssembly track, Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt,
            Il2CppSystem.Collections.Generic.List<TrackWheel> wheels)
        {
            var axle = track.idlerAssembly?.GetAxle(0)?.transform;
            if (axle == null) return;
            int k = -1;
            for (int i = 0; i < wheels.Count; i++) if (Same(wheels[i].transform, axle)) { k = i; break; }
            if (k < 0) return;
            wheels.RemoveAt(k);
            for (int i = belt.Count - 1; i >= 0; i--)
            {
                var e = Entry.Read(belt[i]);
                if (e.ID == k) { belt.RemoveAt(i); continue; }
                if (e.ID > k) { e.ID = (sbyte)(e.ID - 1); belt[i] = e.Make(); }
            }
            // Without rollers the belt rides the road wheel tops; the top of the end road wheel now meets its own bottom.
            for (int i = 0; i < belt.Count && belt.Count > 2; i++)
            {
                int j = (i + 1) % belt.Count;
                if (belt[i].ID != belt[j].ID) continue;
                int drop = ((byte)belt[i].Flags & RoadContact) != 0 ? j : i;
                belt.RemoveAt(drop);
                i = -1;
            }
        }

        private static void Insert(WheelMount m, Matrix4x4 worldToLocal, Il2CppSystem.Collections.Generic.List<BeltWheelInfo> belt,
            Il2CppSystem.Collections.Generic.List<TrackWheel> wheels)
        {
            var axle = m.GetAxle(0);
            float r = m.beltWrapRadius;
            if (axle == null || r <= 0f || belt.Count < 2 || wheels.Count >= 120) return;
            Vector3 local = worldToLocal.MultiplyPoint(axle.Position);
            var p = new Vector2(local.z, local.y);

            // Cheapest place in the loop.
            int n = belt.Count, best = 0; float bestCost = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = belt[i].Position, b = belt[(i + 1) % n].Position;
                float cost = Vector2.Distance(a, p) + Vector2.Distance(p, b) - Vector2.Distance(a, b);
                if (cost < bestCost) { bestCost = cost; best = i + 1; }
            }
            byte prev = (byte)belt[best - 1].Flags, next = (byte)belt[best % n].Flags;

            // On the return run, between the track's end wheels: a return roller. Otherwise an idler.
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                byte f = (byte)belt[i].Flags;
                if ((f & (Sprocket | Idler)) == 0) continue;
                minZ = Math.Min(minZ, belt[i].Position.x); maxZ = Math.Max(maxZ, belt[i].Position.x);
            }
            bool returnRun = (prev & (RoadContact | Sprocket | Idler)) == 0 && (next & (RoadContact | Sprocket | Idler)) == 0
                             && p.x > minZ && p.x < maxZ;

            int id = wheels.Count;
            wheels.Add(new TrackWheel(axle.transform, axle.ID, axle.ParentID, r, returnRun ? TrackWheelType.Roller : TrackWheelType.Idler));
            belt.Insert(best, new BeltWheelInfo(local, r, (BeltGenWheelFlags)(returnRun ? Roller : Idler), axle.transform, (sbyte)id));
        }

        // ---- Physics, health and damage for the extras: they ride along with the return rollers

        private static Il2CppReferenceArray<WheelMount> Combine(TrackAssembly track)
        {
            try
            {
                var extras = ExtrasOf(track);
                var spawner = track.rollerAssemblies?.spawner;
                if (extras == null || spawner == null) return null;
                var all = new List<WheelMount>();
                if (spawner.assemblies != null) foreach (var m in spawner.assemblies) if (m != null) all.Add(m);
                all.AddRange(extras);
                var original = spawner.assemblies ?? new Il2CppReferenceArray<WheelMount>(0);
                var combined = new Il2CppReferenceArray<WheelMount>(all.Count);
                for (int i = 0; i < all.Count; i++) combined[i] = all[i];
                spawner.assemblies = combined;
                return original;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Idlers, combine: {e}"); return null; }
        }

        private static void Restore(TrackAssembly track, Il2CppReferenceArray<WheelMount> original)
        {
            if (original == null) return;
            var spawner = track.rollerAssemblies?.spawner;
            if (spawner != null) spawner.assemblies = original;
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.EnableBehaviour))]
        private static class Enable
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Combine(__instance);
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.DisableBehaviour))]
        private static class Disable
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Combine(__instance);
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.BuildDamageModelColliders))]
        private static class Damage
        {
            private static void Prefix(TrackAssembly __instance, out Il2CppReferenceArray<WheelMount> __state) => __state = Combine(__instance);
            private static void Postfix(TrackAssembly __instance, Il2CppReferenceArray<WheelMount> __state) => Restore(__instance, __state);
        }

        // ---- Alt-drag: copies get their own designs (right copies share their mirror's)

        [HarmonyPatch(typeof(Duplicate), nameof(Duplicate.Execute))]
        private static class Adopt
        {
            private static void Postfix(Duplicate __instance)
            {
                try
                {
                    var copies = new List<(WheelMount mount, TrackAssembly track)>();
                    foreach (var d in __instance.dupes)
                    {
                        var src = d.Source?.Object;
                        if (src == null) continue;
                        var mount = Behaviour<WheelMount>(__instance.GetDupe(src));
                        var track = Behaviour<TrackAssembly>(mount?.Parent);
                        if (mount == null || track == null || mount.parentArray != null) continue;
                        copies.Add((mount, track));
                    }
                    if (copies.Count == 0) return;
                    foreach (var (m, t) in copies)
                        if (t.LeftSide || m.VehicleTransform?.Mirror == null) { m.mountBlueprintSlot.Copy(); m.wheelBlueprintSlot.Copy(); }
                    foreach (var (m, t) in copies)
                    {
                        if (t.LeftSide) continue;
                        var mirror = Behaviour<WheelMount>(m.VehicleTransform?.Mirror?.GetComponent(Il2CppType.Of<VehicleObject>())?.TryCast<VehicleObject>());
                        if (mirror == null) continue;
                        m.mountBlueprintSlot.Load(mirror.mountBlueprintSlot.BlueprintID);
                        m.wheelBlueprintSlot.Load(mirror.wheelBlueprintSlot.BlueprintID);
                    }
                    foreach (var (_, t) in copies) t.RequestRebuild();
                    Plugin.Logger.LogInfo($"Alt-drag: {copies.Count} idler cop{(copies.Count == 1 ? "y" : "ies")} added.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, duplicate: {e}"); }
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

        // ---- Save the off state

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.SaveDataInternal))]
        private static class Save
        {
            private static void Postfix(TrackAssembly __instance, Il2CppSystem.Runtime.Serialization.SerializationInfo info)
            {
                try { if (IsOff(__instance)) info.AddValue(OffKey, true); }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, save: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(TrackAssembly), nameof(TrackAssembly.LoadDataInternal))]
        private static class Load
        {
            private static void Postfix(TrackAssembly __instance, Il2CppSystem.Runtime.Serialization.SerializationInfo info)
            {
                try
                {
                    bool off = false;
                    var it = info.GetEnumerator();
                    while (it.MoveNext()) if (it.Name == OffKey) { off = true; break; }
                    if (off) Off.Add(__instance.Pointer); else Off.Remove(__instance.Pointer);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idlers, load: {e.Message}"); }
            }
        }

        // ---- "Idler" toggle in the track panel

        private static void SetOff(TrackAssembly track, bool off)
        {
            foreach (var t in new[] { track, SideLink.Linked(track) ? SideLink.Other(track) : null })
            {
                if (t == null) continue;
                if (off) Off.Add(t.Pointer); else Off.Remove(t.Pointer);
                var idler = t.idlerAssembly;
                if (idler != null) SetHidden(idler, off);
                t.RequestRebuild();
            }
            Plugin.Logger.LogInfo(off ? "Idler removed." : "Idler restored.");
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
                    if (layout == null || track == null) return;
                    if (!actions.TryGetValue(__instance.Pointer, out var act))
                    {
                        var editor = __instance;
                        act = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                        {
                            try { var t = editor.Component; if (t != null && v == IsOff(t)) SetOff(t, !v); }
                            catch (Exception e) { Plugin.Logger.LogError($"Idler toggle: {e}"); }
                        }));
                        actions[__instance.Pointer] = act;
                    }
                    new IGUIElementDrawer(layout.Pointer).ToggleField("Idler", !IsOff(track), act, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Idler panel: {e.Message}"); }
            }
        }
    }
}
