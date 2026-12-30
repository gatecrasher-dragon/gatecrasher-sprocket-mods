using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Brings a gun to a loading elevation and holds it there. Anything that loads a cannon asks every frame
    /// with <see cref="Hold"/> and gets back whether the gun is in position; while it keeps asking, the
    /// gun's elevation is driven to the nearest valid loading angle (LoadingZone) and the gunner's elevation
    /// input, player or AI, is ignored. Traverse is never touched. When the asking stops, or on
    /// <see cref="Release"/>, the gunner has the elevation back. The crew loader (LoadTask) is the first
    /// user; autoloader modules are meant to call the same three things.
    ///
    /// Elevation is one RotationAxisPhysics struct per axis in a static array, integrated once a frame by
    /// RotationAxisPhysicsRegister.Update. The gunner's target is swapped for the loading angle around that
    /// one call and put back afterwards, so everything else still sees where the gunner is aiming.
    /// </summary>
    internal static class LoadingPosition
    {
        private static ConfigEntry<float> tolerance, giveUp;

        internal static void Bind(ConfigFile config)
        {
            tolerance = config.Bind("Loading position", "Arrival tolerance (deg)", 0.25f,
                "How close to its loading elevation the gun must be before loading starts.");
            giveUp = config.Bind("Loading position", "Give up after (s)", 20f,
                "If the gun has not reached its loading elevation after this long, it is loaded where it is. 0: wait for ever.");
        }

        // RotationAxisPhysics, 0x38 bytes an element, elements from 0x20 in the array object.
        private const int ElementSize = 0x38, ArrayData = 0x20, ArrayLength = 0x18;
        private const int Angle = 0x00, Velocity = 0x04, Min = 0x0C, Max = 0x10, Target = 0x14,
                          MaxAcceleration = 0x18, MaxDeceleration = 0x1C, MaxSpeed = 0x20, Flags = 0x34, AxisFlags = 0x36;
        private const byte Lock = 2, Active = 1;

        private sealed class Request
        {
            public IntPtr Owner;
            public string Name;
            public LayingDriveBehaviour Drive;   // null: nothing to move, load in place
            public List<Vector2> Arcs;
            public float Goal, Since, LastSeen;
            public bool GoalSet, InPosition;
            public IntPtr Element;               // this frame's axis struct, or zero
        }

        private struct Swap
        {
            public IntPtr Element, Drive;
            public float Target, MaxSpeed, MaxAcceleration, MaxDeceleration;
            public byte Flags;
        }

        private static readonly Dictionary<IntPtr, Request> requests = new();
        private static readonly List<Request> queue = new();   // oldest first: the first on a mount moves it
        private static readonly List<Swap> swaps = new();
        private static int logged;

        private static void Log(string text)
        {
            if (logged < 16) { logged++; Plugin.Logger.LogInfo("Loading position: " + text); }
            else Plugin.Verb("Loading position: " + text);
        }

        private static float ReadF(IntPtr p, int offset) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, offset));
        private static void WriteF(IntPtr p, int offset, float value) => Marshal.WriteInt32(p, offset, BitConverter.SingleToInt32Bits(value));

        // ------------------------------------------------------------------ the service

        /// <summary>Whether this owner already has a request; refreshes it and reports its state.</summary>
        internal static bool Touch(IntPtr owner, out bool inPosition)
        {
            if (requests.TryGetValue(owner, out var r))
            {
                r.LastSeen = Time.time;
                inPosition = r.InPosition;
                return true;
            }
            inPosition = false;
            return false;
        }

        /// <summary>
        /// Asks for the cannon's loading position on behalf of an owner (any stable pointer). Call every
        /// frame for as long as the position is needed. True once the gun is there.
        /// </summary>
        internal static bool Hold(IntPtr owner, Cannon cannon, CannonBehaviour behaviour, List<Vector2> arcs = null)
        {
            if (Touch(owner, out bool inPosition)) return inPosition;
            var r = new Request { Owner = owner, Since = Time.time, LastSeen = Time.time, Name = "cannon" };
            try { if (cannon != null) r.Name = cannon.name; } catch { }
            try
            {
                // An autocannon is fed from its magazine: it has no loading zone and no loading position.
                r.Arcs = arcs ?? (cannon != null && Autocannons.Is(cannon) ? null : LoadingZone.ArcsFor(behaviour));
                if (r.Arcs != null && cannon != null)
                {
                    var mechanism = cannon.VerticalAimingMechanism;
                    if (mechanism != null) r.Drive = new Il2CppSystem.Object(mechanism.Pointer).TryCast<LayingDriveBehaviour>();
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Loading position: could not read the mount of '{r.Name}': {e.Message}"); }
            if (r.Drive == null || r.Arcs == null) { r.Drive = null; r.InPosition = true; }
            requests[owner] = r;
            queue.Add(r);
            return r.InPosition;
        }

        internal static void Release(IntPtr owner)
        {
            if (!requests.TryGetValue(owner, out var r)) return;
            requests.Remove(owner);
            queue.Remove(r);
        }

        /// <summary>True while the owner's gun is still on its way to the loading position.</summary>
        internal static bool Moving(IntPtr owner) =>
            requests.TryGetValue(owner, out var r) && !r.InPosition && r.Drive != null;

        // ------------------------------------------------------------------ arcs

        private static float Nearest(List<Vector2> arcs, float angle)
        {
            float best = angle, bestDistance = float.MaxValue;
            for (int i = 0; i < arcs.Count; i++)
            {
                float a = Mathf.Clamp(angle, arcs[i].x, arcs[i].y);
                float d = Math.Abs(a - angle);
                if (d < bestDistance) { bestDistance = d; best = a; }
            }
            return best;
        }

        private static bool Inside(List<Vector2> arcs, float angle, float margin)
        {
            for (int i = 0; i < arcs.Count; i++)
                if (angle >= arcs[i].x - margin && angle <= arcs[i].y + margin) return true;
            return false;
        }

        // ------------------------------------------------------------------ the axis

        internal static void BeforeAxes()
        {
            swaps.Clear();
            if (queue.Count == 0) return;
            float now = Time.time;
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                var stale = queue[i];
                stale.Element = IntPtr.Zero;
                if (now - stale.LastSeen <= 0.5f) continue;
                requests.Remove(stale.Owner);
                queue.RemoveAt(i);
            }
            if (queue.Count == 0) return;

            var axes = RotationAxisPhysicsRegister.axes;
            if (axes == null) return;
            IntPtr array = axes.Pointer;
            long length = Marshal.ReadInt64(array, ArrayLength);
            float limit = giveUp?.Value ?? 20f;

            for (int i = 0; i < queue.Count; i++)
            {
                var r = queue[i];
                if (r.Drive == null) continue;
                try
                {
                    if (r.Drive.disposed) { r.Drive = null; r.InPosition = true; continue; }
                    int handle = r.Drive.elevationHandle;
                    if (handle < 0 || handle >= length) { r.Drive = null; r.InPosition = true; continue; }
                    IntPtr p = array + ArrayData + handle * ElementSize;
                    r.Element = p;
                    float min = ReadF(p, Min), max = ReadF(p, Max);
                    if (min >= max) { r.InPosition = true; continue; } // the mount cannot elevate

                    IntPtr drive = r.Drive.Pointer;
                    bool taken = false;
                    for (int s = 0; s < swaps.Count; s++) if (swaps[s].Drive == drive) { taken = true; break; }
                    if (taken) continue; // another weapon on this mount is being loaded first

                    if (!r.InPosition && limit > 0f && now - r.Since > limit)
                    {
                        r.InPosition = true;
                        Plugin.Logger.LogWarning($"Loading position: '{r.Name}' did not reach {r.Goal:0.#} deg in {limit:0} s (at {ReadF(p, Angle):0.#}); loading where it is.");
                    }
                    if (!r.GoalSet)
                    {
                        float at = ReadF(p, Angle);
                        r.Goal = Mathf.Clamp(Nearest(r.Arcs, at), min, max);
                        r.GoalSet = true;
                        Log($"'{r.Name}' at {at:0.#} deg goes to {r.Goal:0.#} deg to load.");
                    }

                    var swap = new Swap
                    {
                        Element = p, Drive = drive,
                        Target = ReadF(p, Target), MaxSpeed = ReadF(p, MaxSpeed),
                        MaxAcceleration = ReadF(p, MaxAcceleration), MaxDeceleration = ReadF(p, MaxDeceleration),
                        Flags = Marshal.ReadByte(p, Flags),
                    };
                    if (swap.MaxSpeed <= 0f)
                    {
                        // Nobody is laying the gun: it is cranked to position at the drive's own speed.
                        float speed = r.Drive.elevationInfo.MaxSpeed * r.Drive.healthFraction;
                        if (speed <= 0f) { r.InPosition = true; continue; } // the drive is wrecked: load in place
                        WriteF(p, MaxSpeed, speed);
                    }
                    if (swap.MaxAcceleration <= 0f) WriteF(p, MaxAcceleration, 90f);
                    if (swap.MaxDeceleration <= 0f) WriteF(p, MaxDeceleration, 90f);
                    WriteF(p, Target, r.Goal);
                    Marshal.WriteByte(p, Flags, (byte)(swap.Flags & ~Lock));
                    Marshal.WriteByte(p, AxisFlags, (byte)(Marshal.ReadByte(p, AxisFlags) | Active));
                    swaps.Add(swap);
                }
                catch (Exception e)
                {
                    r.Drive = null;
                    r.InPosition = true;
                    Plugin.Logger.LogError($"Loading position: elevation override failed for '{r.Name}': {e.Message}");
                }
            }
        }

        // ------------------------------------------------------------------ standing limits (ammo box belts)

        private sealed class AxisLimit { public Func<int> Handle; public float Lo, Hi; public bool Wrap; }
        private static readonly Dictionary<long, AxisLimit> limits = new();
        private static readonly List<(IntPtr element, float target)> limitSwaps = new();
        private static readonly List<long> deadLimits = new();

        /// <summary>
        /// Holds an aiming axis between two angles for as long as the limit stands (an ammo box's belt reaches no
        /// further). The gunner's target is held to the range only while the axes are integrated, as for a loading
        /// position, so sights and the AI still see where the gunner aims. handle: the axis's index in the game's
        /// axis array (-1 once it is gone, which ends the limit). wrap: the axis turns all the way round (a turret).
        /// </summary>
        internal static void SetAxisLimit(long key, string what, Func<int> handle, float lo, float hi, bool wrap)
        {
            limits[key] = new AxisLimit { Handle = handle, Lo = Math.Min(lo, hi), Hi = Math.Max(lo, hi), Wrap = wrap };
            Plugin.Logger.LogInfo($"Belt limit: {what} held between {lo:0.#} and {hi:0.#} deg.");
        }

        /// <summary>The elevation and azimuth axes of a cannon's mount (null without one).</summary>
        internal static LayingDriveBehaviour DriveOf(Cannon cannon)
        {
            try
            {
                var mechanism = cannon != null ? cannon.VerticalAimingMechanism : null;
                return mechanism != null ? new Il2CppSystem.Object(mechanism.Pointer).TryCast<LayingDriveBehaviour>() : null;
            }
            catch { return null; }
        }

        internal static void ClearLimits(long key) { limits.Remove(key); limits.Remove(key + 1); limits.Remove(key + 2); }

        internal static void BeforeLimits()
        {
            limitSwaps.Clear();
            if (limits.Count == 0) return;
            var axes = RotationAxisPhysicsRegister.axes;
            if (axes == null) return;
            IntPtr array = axes.Pointer;
            long length = Marshal.ReadInt64(array, ArrayLength);
            deadLimits.Clear();
            foreach (var kv in limits)
            {
                var l = kv.Value;
                try
                {
                    int handle = l.Handle();
                    if (handle < 0) { deadLimits.Add(kv.Key); continue; }
                    if (handle >= length) continue;
                    IntPtr p = array + ArrayData + handle * ElementSize;
                    bool loading = false;
                    for (int s = 0; s < swaps.Count; s++) if (swaps[s].Element == p) { loading = true; break; }
                    if (loading) continue;
                    float target = ReadF(p, Target);
                    float seen = l.Wrap ? Mathf.DeltaAngle(0f, target) : target;
                    float held = Mathf.Clamp(seen, l.Lo, l.Hi);
                    if (Math.Abs(held - seen) < 1e-4f) continue;
                    limitSwaps.Add((p, target));
                    WriteF(p, Target, l.Wrap ? target + (held - seen) : held);
                }
                catch { deadLimits.Add(kv.Key); }
            }
            foreach (var k in deadLimits) limits.Remove(k);
        }

        internal static void AfterLimits()
        {
            for (int i = limitSwaps.Count - 1; i >= 0; i--) WriteF(limitSwaps[i].element, Target, limitSwaps[i].target);
            limitSwaps.Clear();
        }

        internal static void AfterAxes()
        {
            for (int i = 0; i < swaps.Count; i++)
            {
                var s = swaps[i];
                WriteF(s.Element, Target, s.Target);
                WriteF(s.Element, MaxSpeed, s.MaxSpeed);
                WriteF(s.Element, MaxAcceleration, s.MaxAcceleration);
                WriteF(s.Element, MaxDeceleration, s.MaxDeceleration);
                Marshal.WriteByte(s.Element, Flags, s.Flags);
            }
            if (queue.Count == 0) return;
            float margin = Math.Max(0.02f, tolerance?.Value ?? 0.25f);
            for (int i = 0; i < queue.Count; i++)
            {
                var r = queue[i];
                if (r.InPosition || r.Drive == null || r.Element == IntPtr.Zero) continue;
                float angle = ReadF(r.Element, Angle), speed = Math.Abs(ReadF(r.Element, Velocity));
                bool there = speed < 2f && (r.GoalSet ? Math.Abs(angle - r.Goal) <= margin : Inside(r.Arcs, angle, margin));
                if (!there) continue;
                r.InPosition = true;
                Log($"'{r.Name}' in position at {angle:0.#} deg after {Time.time - r.Since:0.0} s.");
            }
            swaps.Clear();
        }
    }

    [HarmonyPatch(typeof(RotationAxisPhysicsRegister), nameof(RotationAxisPhysicsRegister.Update))]
    internal static class LoadingPositionAxisPatch
    {
        private static void Prefix()
        {
            try { LoadingPosition.BeforeAxes(); }
            catch (Exception e) { Plugin.Logger.LogError($"Loading position (before axes) failed: {e.Message}"); }
            try { LoadingPosition.BeforeLimits(); } catch { }
        }

        private static void Postfix()
        {
            try { LoadingPosition.AfterLimits(); } catch { }
            try { LoadingPosition.AfterAxes(); }
            catch (Exception e) { Plugin.Logger.LogError($"Loading position (after axes) failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// The crew loader. While a load is under way and someone is working on it, the gun is asked to its
    /// loading position; until it is there the load makes no progress.
    /// </summary>
    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Update))]
    internal static class LoadingPositionLoadPatch
    {
        internal struct Held
        {
            public bool On;
            public float Prepare, Pickup, Travel, Dropoff;
            public LoadTask.LoadAction Action;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Prefix(LoadTask __instance, float travelSpeed, float manipulationSpeed, ref float deltaTime, out Held __state)
        {
            __state = default;
            try
            {
                if (!LoadingZone.On) return;
                IntPtr owner = __instance.Pointer;
                if (__instance.state != LoadState.Loading || (travelSpeed <= 0f && manipulationSpeed <= 0f))
                {
                    LoadingPosition.Release(owner); // loaded, idle, or nobody is loading: the gunner has the gun
                    return;
                }
                if (!LoadingPosition.Touch(owner, out bool inPosition))
                {
                    var behaviour = LauncherRuntime.BehaviourOf(__instance);
                    inPosition = LoadingPosition.Hold(owner, LauncherRuntime.CannonOf(behaviour), behaviour);
                }
                if (inPosition) return;

                __state = new Held
                {
                    On = true,
                    Prepare = __instance.prepareCurrentTime, Pickup = __instance.pickupCurrentTime,
                    Travel = __instance.travelProgress, Dropoff = __instance.dropoffCurrentTime,
                    Action = __instance.action,
                };
                deltaTime = 0f;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Loading position (load hold) failed: {e.Message}"); }
        }

        private static void Postfix(LoadTask __instance, Held __state)
        {
            if (!__state.On) return;
            try
            {
                if (__instance.state != LoadState.Loading) return;
                __instance.prepareCurrentTime = __state.Prepare;
                __instance.pickupCurrentTime = __state.Pickup;
                __instance.travelProgress = __state.Travel;
                __instance.dropoffCurrentTime = __state.Dropoff;
                __instance.action = __state.Action;
            }
            catch { }
        }
    }
}
