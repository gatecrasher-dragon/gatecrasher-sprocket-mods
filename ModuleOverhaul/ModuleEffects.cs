using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Radios;
using Sprocket.Vehicles.Transmissions;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// What Working / Damaged / Destroyed do to each module (design §1.2). Vanilla's own health effects are replaced
    /// by writing the behaviour fields the game reads (offsets in research-health.md); no tiny method is patched.
    /// </summary>
    internal static class ModuleEffects
    {
        // LayingDriveBehaviour: elevation MaxSpeed 0x44, azimuth MaxSpeed 0x58, healthFraction 0x74.
        private const int LdElevSpeed = 0x44, LdAzimSpeed = 0x58, LdHealth = 0x74;
        // TurretBehaviour: maxTraverseRate 0x18, MotorTorqueMultiplier 0x30.
        private const int TbRate = 0x18, TbTorque = 0x30;
        // EngineBehaviour: healthFraction (job) 0x68.
        internal const int EbHealth = 0x68;
        // TransmissionBehaviour: outputTorqueMultiplier 0x50.
        private const int TrOutput = 0x50;
        // RadioBehaviour: functional 0x14.
        private const int RbFunctional = 0x14;
        // AmmoRackBehaviour: amountStored 0x28 (int).
        private const int RackStored = 0x28;

        private static readonly Dictionary<IntPtr, int> heldRounds = new();
        private static readonly HashSet<IntPtr> loggedSpeeds = new();

        /// <summary>Per-frame work that isn't tied to a game method of its own.</summary>
        internal static void Tick(VehicleRecord v)
        {
            foreach (var m in v.Modules)
            {
                if (m.Behaviour == IntPtr.Zero) continue;
                switch (m.Kind)
                {
                    case ModuleKind.Transmission:
                        // Vanilla: output = clamp01(f / 0.1). Ours: full while Working, falls across Damaged.
                        Raw.F(m.Behaviour, TrOutput, m.Performance);
                        break;
                    case ModuleKind.Radio:
                        Raw.B(m.Behaviour, RbFunctional, (byte)(m.Fraction > 0f && Power.Has(v) ? 1 : 0));
                        break;
                    case ModuleKind.Battery:
                    case ModuleKind.Fcs:
                    case ModuleKind.Stabiliser:
                    case ModuleKind.ElevationBooster:
                    case ModuleKind.Era:
                    case ModuleKind.DriverControls:
                    case ModuleKind.Recuperator:
                    case ModuleKind.Rangefinder:
                    case ModuleKind.Radiator:
                    case ModuleKind.SmokeLauncher:
                    case ModuleKind.Extinguisher:
                    case ModuleKind.Autoloader:
                    case ModuleKind.BustleAutoloader:
                    case ModuleKind.Turbo:
                    case ModuleKind.Intercooler:
                    case ModuleKind.AirFilter:
                    case ModuleKind.LaserWarning:
                    case ModuleKind.ApsRadar:
                    case ModuleKind.ApsControl:
                    case ModuleKind.ApsLauncher:
                        // Mod parts built on the radio component never act as radios.
                        Raw.B(m.Behaviour, RbFunctional, 0);
                        break;
                    case ModuleKind.AmmoRack:
                        UpdateRack(m);
                        break;
                }
            }
        }

        /// <summary>A destroyed rack stops supplying shells; its rounds come back if it is repaired.</summary>
        private static unsafe void UpdateRack(ModuleInfo m)
        {
            int* stored = (int*)((byte*)m.Behaviour + RackStored);
            bool dead = m.Fraction <= 0f;
            if (dead && !heldRounds.ContainsKey(m.Behaviour))
            {
                heldRounds[m.Behaviour] = *stored;
                *stored = 0;
                Plugin.Verb($"{m.Name} destroyed: {heldRounds[m.Behaviour]} round(s) unavailable.");
            }
            else if (!dead && heldRounds.TryGetValue(m.Behaviour, out int n))
            {
                *stored += n;
                heldRounds.Remove(m.Behaviour);
                Plugin.Verb($"{m.Name} repaired: {n} round(s) available again.");
            }
        }

        internal static void LogSpeeds(ModuleInfo m, string what)
        {
            if (loggedSpeeds.Add(m.Behaviour)) Plugin.Verb($"{m.Name}: {what}");
        }
    }

    // ---- Behaviour registration (large setup methods, safe to postfix) ----

    [HarmonyPatch(typeof(LayingDrive), nameof(LayingDrive.EnableBehaviour))]
    internal static class LayingDriveEnablePatch
    {
        private static void Postfix(LayingDrive __instance)
        {
            try
            {
                var m = Registry.Find(__instance);
                var b = __instance.behaviour;
                if (m == null || b == null) return;
                Registry.SetBehaviour(m, b.Cast<Il2CppSystem.Object>());
                m.BaseSpeed = Raw.F(m.Behaviour, 0x44);
                m.BaseSpeed2 = Raw.F(m.Behaviour, 0x58);
                m.BaseTorque = Raw.F(m.Behaviour, 0x40);
                ModuleEffects.LogSpeeds(m, $"elevation {m.BaseSpeed:0.##}, azimuth {m.BaseSpeed2:0.##} (deg/s?)");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Laying drive setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(TraverseMotor), nameof(TraverseMotor.EnableBehaviour))]
    internal static class TraverseEnablePatch
    {
        private static void Postfix(TraverseMotor __instance)
        {
            try
            {
                var m = Registry.Find(__instance);
                var b = __instance.behaviour;
                if (m == null || b == null) return;
                Registry.SetBehaviour(m, b.Cast<Il2CppSystem.Object>());
                m.BaseSpeed = Raw.F(m.Behaviour, 0x18);
                ModuleEffects.LogSpeeds(m, $"traverse {m.BaseSpeed:0.##} (deg/s?)");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Traverse motor setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CombustionEngine), nameof(CombustionEngine.GetBehaviour))]
    internal static class EngineGetBehaviourPatch
    {
        private static void Postfix(CombustionEngine __instance, IEngineBehaviour __result)
        {
            try
            {
                var m = Registry.Find(__instance);
                if (m == null || __result == null || m.Behaviour != IntPtr.Zero) return;
                Registry.SetBehaviour(m, __result.Cast<Il2CppSystem.Object>());
            }
            catch (Exception e) { Plugin.Logger.LogError($"Engine setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(TransmissionBlock), nameof(TransmissionBlock.GetBehaviour))]
    internal static class TransmissionGetBehaviourPatch
    {
        private static void Postfix(TransmissionBlock __instance)
        {
            try
            {
                var m = Registry.Find(__instance);
                var b = __instance.behaviour;
                if (m == null || b == null || m.Behaviour != IntPtr.Zero) return;
                Registry.SetBehaviour(m, b);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Transmission setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Radio), nameof(Radio.EnableBehaviour))]
    internal static class RadioEnablePatch
    {
        private static void Postfix(Radio __instance)
        {
            try
            {
                var m = Registry.Find(__instance);
                var b = __instance.behaviour;
                if (m == null || b == null) return;
                Registry.SetBehaviour(m, b);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Radio setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Sprocket.Vehicles.AmmunitionStorage.AmmoRack), nameof(Sprocket.Vehicles.AmmunitionStorage.AmmoRack.EnableBehaviour))]
    internal static class RackEnablePatch
    {
        private static void Postfix(Sprocket.Vehicles.AmmunitionStorage.AmmoRack __instance)
        {
            try
            {
                var m = Registry.Find(__instance);
                var b = __instance.behaviour;
                if (m == null || b == null) return;
                Registry.SetBehaviour(m, b);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Ammo rack setup failed: {e.Message}"); }
        }
    }

    // ---- Per-frame drive limits (large methods; the tiny UpdateAxis is not touched) ----

    /// <summary>
    /// Laying drive: vanilla scales top speed by health and stops at 0 HP. User rule: Damaged or Destroyed drops
    /// at once to the hand-crank cap (2 deg/s elevation) and never stops.
    /// </summary>
    [HarmonyPatch(typeof(LayingDriveBehaviour), nameof(LayingDriveBehaviour.MoveToTarget))]
    internal static class LayingDriveMovePatch
    {
        private static void Prefix(LayingDriveBehaviour __instance)
        {
            if (!Registry.ByBehaviour.TryGetValue(__instance.Pointer, out var m)) return;
            var p = m.Behaviour;
            Raw.F(p, 0x74, 1f);
            bool capped = m.State != ModuleState.Working;
            // Powered elevation drive (design §5): boosts the manual drive's torque and speed while it works.
            float boost = ElevationBooster.Factor(m, out float torqueBoost);
            Raw.F(p, 0x40, m.BaseTorque * torqueBoost);
            float elev = m.BaseSpeed * boost;
            Raw.F(p, 0x44, capped ? Mathf.Min(elev, ModuleRules.ElevationCap.Value) : elev);
            Raw.F(p, 0x58, capped ? Mathf.Min(m.BaseSpeed2, ModuleRules.TraverseCap.Value) : m.BaseSpeed2);
        }
    }

    /// <summary>
    /// Traverse motor: vanilla scales torque by health (0 HP = can't start moving). User rule: Damaged, Destroyed
    /// or unpowered (it is electric) drops to the hand-crank cap of 4 deg/s with full hand-crank torque.
    /// </summary>
    [HarmonyPatch(typeof(TurretBehaviour), nameof(TurretBehaviour.MoveToTarget))]
    internal static class TraverseMovePatch
    {
        private static void Prefix(TurretBehaviour __instance)
        {
            if (!Registry.ByBehaviour.TryGetValue(__instance.Pointer, out var m)) return;
            var p = m.Behaviour;
            Raw.F(p, 0x30, 1f);
            bool capped = m.State != ModuleState.Working || !Power.Has(m.Vehicle);
            Raw.F(p, 0x18, capped ? Mathf.Min(m.BaseSpeed, ModuleRules.TraverseCap.Value) : m.BaseSpeed);
            if (Power.Has(m.Vehicle) && Raw.B(p, 0x1C) != 0) m.Vehicle.Power.TraverseMoving = true;
        }
    }

    /// <summary>
    /// Engine: torque follows performance (full while Working) instead of raw health; also the battery restart
    /// block and the restart after repair (see Power).
    /// </summary>
    [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.Update))]
    internal static class EngineUpdatePatch
    {
        private static void Prefix(EngineBehaviour __instance)
        {
            if (!Registry.ByBehaviour.TryGetValue(__instance.Pointer, out var m)) return;
            Raw.F(m.Behaviour, ModuleEffects.EbHealth, m.Performance * Cooling.PowerFactor(m) * Turbochargers.PowerFactor(m) * AirFilters.PowerFactor(m));
            Power.EngineGate(m);
        }
    }
}
