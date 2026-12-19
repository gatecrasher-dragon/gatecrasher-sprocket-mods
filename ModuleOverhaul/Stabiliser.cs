using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace ModuleOverhaul
{
    internal enum StabType { None, Gyro, ElectricalVertical, HydraulicVertical, ElectricalHorizontal, HydraulicHorizontal }

    /// <summary>
    /// Stabilisers (design §4). Vanilla drives are thrown off when the hull turns faster than they can follow or
    /// reverses faster than they can brake. A stabiliser counters that with its own torque: each frame, on the
    /// linked axis, it adds to the drive's speed and acceleration budget for the physics step only (the drive's own
    /// budget is untouched, restored right after). Physics: the torque needed against hull motion is
    /// I·α + m·c·a (mount inertia, hull angular acceleration, gun mass × centre-of-mass offset × hull acceleration
    /// across the trunnion), so an unbalanced gun eats more of the budget than a balanced one.
    /// Linking: for now each stabiliser serves the nearest drive of its axis (vertical: laying drive elevation;
    /// horizontal: traverse motor), one stabiliser per drive. The designer link dropdown comes later.
    /// </summary>
    internal static class Stabilisers
    {
        internal sealed class Spec
        {
            internal ConfigEntry<float> Torque, Rate, Kw;
            internal bool Vertical, NeedsFcs, Hydraulic, Gyro;
        }

        internal static readonly Dictionary<StabType, Spec> Specs = new();
        internal static ConfigEntry<float> GyroCutoffKmh, TurretGyrationRadius;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Stabilisers";
            GyroCutoffKmh = cfg.Bind(s, "Gyro cut-off speed (km/h)", 16.1f, "The Gyro Stabilizer switches off above this vehicle speed (10 mph).");
            TurretGyrationRadius = cfg.Bind(s, "Turret radius of gyration (m)", 0.9f, "Turret inertia = moved mass x this squared.");
            Add(cfg, s, StabType.Gyro, "Gyro", 600f, 6f, 0.1f, vertical: true, fcs: true, hyd: false, gyro: true); // any FCS: mechanical is enough
            Add(cfg, s, StabType.ElectricalVertical, "Electrical vertical", 2500f, 30f, 0.5f, true, true, false, false);
            Add(cfg, s, StabType.HydraulicVertical, "Hydraulic vertical", 6000f, 40f, 0f, true, true, true, false);
            Add(cfg, s, StabType.ElectricalHorizontal, "Electrical horizontal", 8000f, 30f, 0.8f, false, true, false, false);
            Add(cfg, s, StabType.HydraulicHorizontal, "Hydraulic horizontal", 20000f, 40f, 0f, false, true, true, false);
        }

        private static void Add(ConfigFile cfg, string s, StabType t, string name, float torque, float rate, float kw,
                                bool vertical, bool fcs, bool hyd, bool gyro)
        {
            Specs[t] = new Spec
            {
                Torque = cfg.Bind(s, $"{name} torque (N m)", torque, ""),
                Rate = cfg.Bind(s, $"{name} max rate (deg/s)", rate, ""),
                Kw = cfg.Bind(s, $"{name} draw (kW)", kw, ""),
                Vertical = vertical, NeedsFcs = fcs, Hydraulic = hyd, Gyro = gyro,
            };
        }

        // ---- per-drive state ----

        internal sealed class AxisState
        {
            internal ModuleInfo Drive, Stab;
            internal Quaternion PrevRot;
            internal Vector3 PrevPos, PrevVel, Accel;
            internal float PrevOmega, Alpha;
            internal bool Primed;
            internal float PeakNeed, LastLog;
        }

        private static readonly Dictionary<IntPtr, AxisState> axes = new();          // by drive behaviour
        private static readonly HashSet<IntPtr> linkedVehicles = new();

        /// <summary>Links stabilisers to drives once all of a vehicle's modules exist (called from the vehicle tick).</summary>
        internal static void Link(VehicleRecord v)
        {
            if (linkedVehicles.Contains(v.Register.Pointer)) return;
            var stabs = new List<ModuleInfo>();
            foreach (var m in v.OfKind(ModuleKind.Stabiliser)) stabs.Add(m);
            bool drivesReady = true;
            foreach (var m in v.Modules)
                if ((m.Kind == ModuleKind.LayingDrive || m.Kind == ModuleKind.TraverseMotor) && m.Behaviour == IntPtr.Zero) drivesReady = false;
            if (!drivesReady) return;
            linkedVehicles.Add(v.Register.Pointer);

            foreach (var s in stabs)
            {
                var spec = Specs[s.Stab];
                var want = spec.Vertical ? ModuleKind.LayingDrive : ModuleKind.TraverseMotor;
                ModuleInfo best = null;
                float bestD = float.MaxValue;
                foreach (var d in v.OfKind(want))
                {
                    if (d.Behaviour == IntPtr.Zero || axes.ContainsKey(d.Behaviour)) continue;
                    float dist = (d.Component.transform.position - s.Component.transform.position).sqrMagnitude;
                    if (dist < bestD) { bestD = dist; best = d; }
                }
                if (best == null) { Plugin.Verb($"{s.Stab} stabiliser: no free {want} to link."); continue; }
                axes[best.Behaviour] = new AxisState { Drive = best, Stab = s };
                Plugin.Verb($"{s.Stab} stabiliser linked to {best.Name} ({Mathf.Sqrt(bestD):0.00} m).");
            }
        }

        internal static void Forget(VehicleRecord v)
        {
            linkedVehicles.Remove(v.Register.Pointer);
            List<IntPtr> dead = null;
            foreach (var kv in axes) if (kv.Value.Drive.Vehicle == v) (dead ??= new()).Add(kv.Key);
            if (dead != null) foreach (var k in dead) axes.Remove(k);
        }

        /// <summary>Whether the stabiliser can work right now (power / engine / FCS / gyro speed limit).</summary>
        internal static bool Active(ModuleInfo s, AxisState a, float speedKmh)
        {
            if (s.Fraction <= 0f) return false;
            var spec = Specs[s.Stab];
            var v = s.Vehicle;
            if (spec.Hydraulic) { if (!v.Power.EngineRunning) return false; }
            else if (!Power.Has(v)) return false;
            if (spec.NeedsFcs && !Fcs.Available(v)) return false;
            if (spec.Gyro && speedKmh > GyroCutoffKmh.Value) return false;
            return true;
        }

        internal static float DrawKw(VehicleRecord v)
        {
            float kw = 0f;
            foreach (var m in v.OfKind(ModuleKind.Stabiliser))
                if (m.Fraction > 0f && Specs.TryGetValue(m.Stab, out var spec)) kw += spec.Kw.Value;
            return kw;
        }

        // ---- the physics step (prefix First / postfix Last on RotationAxisPhysicsRegister.Update) ----

        private const int ElementSize = 0x38, ArrayData = 0x20, ArrayLength = 0x18;
        private const int MaxAccel = 0x18, MaxDecel = 0x1C, MaxSpeed = 0x20, Flags = 0x34;

        private struct Swap { internal IntPtr Element; internal float Accel, Decel, Speed; }
        private static readonly List<Swap> swaps = new();

        internal static void Before(float dt)
        {
            swaps.Clear();
            if (axes.Count == 0 || dt <= 0f) return;
            var arr = RotationAxisPhysicsRegister.axes;
            if (arr == null) return;
            IntPtr array = arr.Pointer;
            long length = Raw.P(array, ArrayLength).ToInt64();

            foreach (var a in axes.Values)
            {
                try { Step(a, dt, array, length); }
                catch (Exception e) { Plugin.Verb($"Stabiliser step failed: {e.Message}"); }
            }
        }

        private static unsafe void Step(AxisState a, float dt, IntPtr array, long length)
        {
            var d = a.Drive;
            Transform foundation, pivot;
            int handle;
            Vector3 axisWorld;
            float inertia, imbalance = 0f;

            if (d.Kind == ModuleKind.LayingDrive)
            {
                var b = new LayingDriveBehaviour(d.Behaviour);
                if (b.disposed) return;
                foundation = b.foundation;
                pivot = b.trunnions;
                handle = b.elevationHandle;
                axisWorld = foundation.rotation * b.zeroLocalRot * Vector3.right;
                inertia = Mathf.Max(1f, b.momentOfInertia);
                imbalance = Mathf.Abs(b.mass * b.centreOfMass);
            }
            else
            {
                var b = new TurretBehaviour(d.Behaviour);
                foundation = b.foundation;
                pivot = b.transform;
                handle = b.physicsHandle;
                axisWorld = foundation.rotation * b.axis;
                var tm = d.Component.TryCast<Sprocket.Vehicles.Turrets.TraverseMotor>();
                float r = TurretGyrationRadius.Value;
                inertia = Mathf.Max(1f, (tm != null ? tm.GetMovedMass() : 1000f) * r * r);
            }
            if (foundation == null || handle < 0 || handle >= length) return;

            // Hull motion at the mount.
            var rot = foundation.rotation;
            var pos = pivot != null ? pivot.position : foundation.position;
            if (!a.Primed)
            {
                a.PrevRot = rot; a.PrevPos = pos; a.PrevVel = Vector3.zero; a.Primed = true;
                return;
            }
            var dq = rot * Quaternion.Inverse(a.PrevRot);
            dq.ToAngleAxis(out float ang, out Vector3 ax);
            if (ang > 180f) ang -= 360f;
            float omega = float.IsNaN(ax.x) ? 0f : Vector3.Dot(ax, axisWorld.normalized) * ang / dt;   // deg/s
            float alpha = (omega - a.PrevOmega) / dt;                                                    // deg/s²
            a.Alpha = Mathf.Lerp(a.Alpha, alpha, 0.3f);
            var vel = (pos - a.PrevPos) / dt;
            a.Accel = Vector3.Lerp(a.Accel, (vel - a.PrevVel) / dt, 0.3f);
            a.PrevRot = rot; a.PrevPos = pos; a.PrevVel = vel; a.PrevOmega = omega;

            float speedKmh = vel.magnitude * 3.6f;
            var s = a.Stab;
            if (!Active(s, a, speedKmh)) return;

            byte* e = (byte*)array + ArrayData + handle * ElementSize;
            if ((*(e + Flags) & 2) != 0) return; // Lock: no gunner / aim lock — the gun rides with the hull

            var spec = Specs[s.Stab];
            // Torque against hull motion: inertia term + unbalanced-gun term (hull acceleration across the bore).
            float aPerp = pivot != null ? Mathf.Abs(Vector3.Dot(a.Accel, pivot.up)) : 0f;
            float imbalanceTorque = imbalance * aPerp;
            float need = inertia * Mathf.Abs(a.Alpha) * Mathf.Deg2Rad + imbalanceTorque;
            float budget = spec.Torque.Value * s.Performance;
            float spare = Mathf.Max(0f, budget - imbalanceTorque);
            float extraAccel = spare / inertia * Mathf.Rad2Deg;                    // deg/s²
            float extraSpeed = Mathf.Min(Mathf.Abs(omega), spec.Rate.Value);         // deg/s

            swaps.Add(new Swap { Element = (IntPtr)e, Accel = *(float*)(e + MaxAccel), Decel = *(float*)(e + MaxDecel), Speed = *(float*)(e + MaxSpeed) });
            *(float*)(e + MaxAccel) += extraAccel;
            *(float*)(e + MaxDecel) += extraAccel;
            *(float*)(e + MaxSpeed) += extraSpeed;

            if (need > a.PeakNeed) a.PeakNeed = need;
            if (Plugin.Verbose.Value && Time.time - a.LastLog > 5f)
            {
                a.LastLog = Time.time;
                Plugin.Logger.LogInfo($"Stabiliser {s.Stab} on {d.Name}: peak torque needed {a.PeakNeed:0} N m (budget {budget:0}), " +
                                      $"I {inertia:0} kg m2, m*c {imbalance:0}, hull {omega:0.0} deg/s, {speedKmh:0} km/h.");
                a.PeakNeed = 0f;
            }
        }

        internal static unsafe void After()
        {
            foreach (var sw in swaps)
            {
                byte* e = (byte*)sw.Element;
                *(float*)(e + MaxAccel) = sw.Accel;
                *(float*)(e + MaxDecel) = sw.Decel;
                *(float*)(e + MaxSpeed) = sw.Speed;
            }
            swaps.Clear();
        }
    }

    [HarmonyPatch(typeof(RotationAxisPhysicsRegister), nameof(RotationAxisPhysicsRegister.Update))]
    internal static class StabiliserAxisPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(float deltaTime)
        {
            try { Stabilisers.Before(deltaTime); }
            catch (Exception e) { Plugin.Logger.LogError($"Stabiliser (before axes) failed: {e.Message}"); }
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            try { Stabilisers.After(); }
            catch (Exception e) { Plugin.Logger.LogError($"Stabiliser (after axes) failed: {e.Message}"); }
        }
    }
}
