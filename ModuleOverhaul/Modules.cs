using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket;
using Sprocket.Vehicles;
using UnityEngine;

namespace ModuleOverhaul
{
    internal enum ModuleKind
    {
        Other, Crew, Radio, Cannon, LayingDrive, TraverseMotor, AmmoRack, Engine, Transmission, FuelTank, Tracks,
        Battery, Fcs, Stabiliser, ElevationBooster, Era, DriverControls, Recuperator, Rangefinder, Radiator, SmokeLauncher, Extinguisher, Autoloader, BustleAutoloader, Turbo, Intercooler, AirFilter, LaserWarning, ApsRadar, ApsControl, ApsLauncher,
    }

    internal enum ModuleState { Working, Damaged, Destroyed }

    /// <summary>One module of a vehicle in battle: its component, its health pool and what kind it is.</summary>
    internal sealed class ModuleInfo
    {
        internal VehicleComponent Component;
        internal HealthPool Pool;
        internal ModuleKind Kind;
        internal VehicleRecord Vehicle;
        internal float VanillaMax;
        internal int ShotsUsed;             // Extinguisher: bottles discharged this battle
        internal StabType Stab;
        internal float SizeFactor = 1f;
        internal float Cells;               // Battery: batteries in the part (by volume for the resizable Battery)
        internal IntPtr Behaviour;          // the module's battle behaviour, once known
        internal object BehaviourRef;      // keeps the behaviour wrapper alive
        internal float BaseSpeed, BaseSpeed2, BaseTorque;
        internal ModuleInfo Booster;           // laying drive: linked powered elevation drive // drive top speeds read at spawn (laying drive: elevation, azimuth; traverse: rate)

        internal float Fraction
        {
            get
            {
                var p = Pool.Pointer;
                float max = Raw.F(p, Raw.PoolMax);
                return max > 0f ? Mathf.Clamp01(Raw.F(p, Raw.PoolCurrent) / max) : 0f;
            }
        }

        internal ModuleState State => ModuleRules.StateOf(Fraction);

        /// <summary>1 while Working, falls linearly to 0 across Damaged, 0 when Destroyed.</summary>
        internal float Performance => ModuleRules.PerformanceOf(Fraction);

        internal string Name => $"{Kind} #{Component?.Pointer.ToInt64():X}";
    }

    /// <summary>A vehicle in battle, keyed by its VehicleHealthRegister.</summary>
    internal sealed class VehicleRecord
    {
        internal VehicleHealthRegister Register;
        internal readonly List<ModuleInfo> Modules = new();
        internal GameObject Root;
        internal bool Repairing;
        internal float RepairStarted;
        internal readonly PowerState Power = new();
        internal float Coolant;          // cooling: 0 normal, 1 overheating, 2 the limit
        internal float FireWait;         // cooling: seconds before the next fire roll

        internal IEnumerable<ModuleInfo> OfKind(ModuleKind k)
        {
            foreach (var m in Modules) if (m.Kind == k) yield return m;
        }

        internal bool Alive => Root != null && Root;
    }

    internal static class ModuleRules
    {
        internal static ConfigEntry<float> DamagedBelow, SizeExponent, SizeMin, SizeMax;
        internal static ConfigEntry<float> ElevationCap, TraverseCap;
        internal static ConfigEntry<bool> SizeHp;
        private static readonly Dictionary<ModuleKind, ConfigEntry<float>> refs = new();

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Module health";
            SizeHp = cfg.Bind(s, "HP from size", true, "Scale each module's health with its size instead of the vanilla fixed 100 / 500.");
            SizeExponent = cfg.Bind(s, "Size exponent", 1f / 3f, "HP = vanilla HP x (size / reference size) ^ exponent.");
            SizeMin = cfg.Bind(s, "Size factor min", 0.5f, "Smallest HP multiplier from size.");
            SizeMax = cfg.Bind(s, "Size factor max", 3f, "Largest HP multiplier from size.");
            DamagedBelow = cfg.Bind(s, "Damaged below", 0.75f, "Health fraction under which a module counts as Damaged (0 HP = Destroyed).");
            ElevationCap = cfg.Bind(s, "Damaged elevation cap", 2f, "Laying drive top speed (deg/s) while Damaged or Destroyed.");
            TraverseCap = cfg.Bind(s, "Damaged traverse cap", 4f, "Traverse top speed (deg/s) while the traverse motor is Damaged, Destroyed or unpowered.");

            const string r = "Module reference sizes";
            Ref(cfg, r, ModuleKind.Engine, 400f, "Engine mass (kg) that keeps the vanilla 500 HP.");
            Ref(cfg, r, ModuleKind.Transmission, 300f, "Transmission mass (kg) that keeps the vanilla 500 HP.");
            Ref(cfg, r, ModuleKind.Cannon, 1500f, "Cannon mass (kg) that keeps the vanilla 500 HP.");
            Ref(cfg, r, ModuleKind.LayingDrive, 1500f, "Supported gun mass (kg) that keeps the vanilla 100 HP.");
            Ref(cfg, r, ModuleKind.TraverseMotor, 8000f, "Turret mass moved (kg) that keeps the vanilla 100 HP.");
            Ref(cfg, r, ModuleKind.FuelTank, 0.2f, "Fuel tank volume (m3) that keeps the vanilla 100 HP.");
            Ref(cfg, r, ModuleKind.AmmoRack, 0.1f, "Ammo rack volume (m3) that keeps the vanilla 100 HP.");
            Ref(cfg, r, ModuleKind.Radio, 0.02f, "Radio volume (m3) that keeps the vanilla 100 HP.");
        }

        private static void Ref(ConfigFile cfg, string s, ModuleKind k, float v, string d) => refs[k] = cfg.Bind(s, k.ToString(), v, d);

        internal static ModuleState StateOf(float f) =>
            f <= 0f ? ModuleState.Destroyed : f < DamagedBelow.Value ? ModuleState.Damaged : ModuleState.Working;

        internal static float PerformanceOf(float f)
        {
            float t = Mathf.Max(0.01f, DamagedBelow.Value);
            return f <= 0f ? 0f : Mathf.Clamp01(f / t);
        }

        internal static bool TryRef(ModuleKind k, out float v)
        {
            v = 0f;
            if (!refs.TryGetValue(k, out var e)) return false;
            v = e.Value;
            return v > 0f;
        }
    }

    internal static class Registry
    {
        internal static readonly Dictionary<IntPtr, VehicleRecord> Vehicles = new();
        internal static readonly Dictionary<IntPtr, ModuleInfo> ByComponent = new();
        internal static readonly Dictionary<IntPtr, ModuleInfo> ByBehaviour = new();
        private static float lastPrune;

        internal static VehicleRecord VehicleOf(VehicleHealthRegister reg, VehicleComponent owner)
        {
            if (!Vehicles.TryGetValue(reg.Pointer, out var v))
            {
                v = new VehicleRecord { Register = reg };
                Vehicles[reg.Pointer] = v;
            }
            if (v.Root == null && owner != null)
            {
                try { v.Root = owner.transform.root.gameObject; } catch { }
            }
            return v;
        }

        internal static ModuleKind KindOf(VehicleComponent c)
        {
            string n;
            try { n = c.GetIl2CppType().Name; } catch { return ModuleKind.Other; }
            return n switch
            {
                "CrewSeat" => ModuleKind.Crew,
                "Radio" => Parts.Of(c)?.Kind ?? ModuleKind.Radio,
                "Cannon" => ModuleKind.Cannon,
                "LayingDrive" => ModuleKind.LayingDrive,
                "TraverseMotor" => ModuleKind.TraverseMotor,
                "AmmoRack" => ModuleKind.AmmoRack,
                "CombustionEngine" => ModuleKind.Engine,
                "TransmissionBlock" => ModuleKind.Transmission,
                "FuelTank" => ModuleKind.FuelTank,
                "TrackAssembly" => ModuleKind.Tracks,
                _ => ModuleKind.Other,
            };
        }

        internal static void SetBehaviour(ModuleInfo m, Il2CppSystem.Object behaviour)
        {
            if (m == null || behaviour == null) return;
            m.Behaviour = behaviour.Pointer;
            m.BehaviourRef = behaviour;
            ByBehaviour[m.Behaviour] = m;
        }

        internal static ModuleInfo Find(Il2CppSystem.Object component) =>
            component != null && ByComponent.TryGetValue(component.Pointer, out var m) ? m : null;

        /// <summary>Drops vehicles whose GameObject is gone (end of battle, despawn).</summary>
        internal static void Prune()
        {
            if (Time.unscaledTime - lastPrune < 2f) return;
            lastPrune = Time.unscaledTime;
            List<IntPtr> dead = null;
            foreach (var kv in Vehicles)
                if (kv.Value.Root != null && !kv.Value.Root) (dead ??= new()).Add(kv.Key);
            if (dead == null) return;
            foreach (var k in dead)
            {
                foreach (var m in Vehicles[k].Modules)
                {
                    if (m.Component != null) ByComponent.Remove(m.Component.Pointer);
                    if (m.Behaviour != IntPtr.Zero) ByBehaviour.Remove(m.Behaviour);
                }
                Stabilisers.Forget(Vehicles[k]);
                ElevationBooster.Forget(Vehicles[k]);
                Turbochargers.Forget(Vehicles[k]);
                AirFilters.Forget(Vehicles[k]);
                LaserWarning.Forget(Vehicles[k]);
                Era.Prune();
                Drivetrain.Prune();
                Turbine.Prune();
                EngineOptions.Prune();
                FuelTypes.Prune();
                DriverControls.Prune();
                Vehicles.Remove(k);
            }
            Plugin.Verb($"Pruned {dead.Count} vehicle(s); {Vehicles.Count} tracked.");
        }

        /// <summary>Size of a module for the HP rule (mass in kg or volume in m3, per kind); 0 = unknown.</summary>
        internal static float SizeOf(ModuleInfo m)
        {
            try
            {
                switch (m.Kind)
                {
                    case ModuleKind.FuelTank:
                    {
                        var t = m.Component.TryCast<Sprocket.Vehicles.FuelTanks.FuelTank>();
                        var d = t != null ? t.Dimensions : Vector3.zero;
                        return Mathf.Abs(d.x * d.y * d.z);
                    }
                    case ModuleKind.AmmoRack:
                    {
                        var r = m.Component.TryCast<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>();
                        var d = r != null ? r.boundsSize : Vector3.zero;
                        return Mathf.Abs(d.x * d.y * d.z);
                    }
                    case ModuleKind.Radio:
                    {
                        var r = m.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                        var d = r != null ? r.size : Vector3.zero;
                        return Mathf.Abs(d.x * d.y * d.z);
                    }
                    case ModuleKind.LayingDrive:
                    {
                        var l = m.Component.TryCast<Sprocket.Vehicles.Weapons.LayingDrive>();
                        return l != null ? l.supportedMassInfo.Mass : 0f;
                    }
                    case ModuleKind.TraverseMotor:
                    {
                        var t = m.Component.TryCast<Sprocket.Vehicles.Turrets.TraverseMotor>();
                        return t != null ? t.GetMovedMass() : 0f;
                    }
                    case ModuleKind.Engine:
                    case ModuleKind.Transmission:
                    case ModuleKind.Cannon:
                        return m.Component.CachedMass;
                }
            }
            catch (Exception e)
            {
                Plugin.Verb($"Size of {m.Kind} unavailable: {e.Message}");
            }
            return 0f;
        }
    }

    /// <summary>
    /// Every module pool the game creates passes through here: the module is recorded and, with HP from size on,
    /// its pool is resized. The module sets its own damage modifiers right after this returns; they are kept.
    /// </summary>
    [HarmonyPatch(typeof(VehicleHealthRegister), nameof(VehicleHealthRegister.CreateHealthPool))]
    internal static class CreateHealthPoolPatch
    {
        private static void Postfix(VehicleHealthRegister __instance, int id, float maxHealth, IDurable __result)
        {
            try
            {
                if (__result == null) return;
                var entries = __instance.entries;
                if (entries == null || entries.Count == 0) return;
                var last = entries[entries.Count - 1];
                var owner = last.Owner;
                if (owner == null || last.HealthPool == null || last.HealthPool.Pointer != __result.Pointer) return;

                var m = new ModuleInfo
                {
                    Component = owner,
                    Pool = new HealthPool(__result.Pointer),
                    Kind = Registry.KindOf(owner),
                    VanillaMax = maxHealth,
                    Stab = Parts.Of(owner)?.Stab ?? StabType.None,
                };
                var v = Registry.VehicleOf(__instance, owner);
                m.Vehicle = v;
                v.Modules.Add(m);
                Registry.ByComponent[owner.Pointer] = m;

                if (m.Kind == ModuleKind.Rangefinder) // fixed health, whatever the size
                {
                    float hp = Mathf.Max(1f, Rangefinders.Health.Value);
                    var p = __result.Pointer;
                    Raw.F(p, Raw.PoolMax, hp);
                    Raw.F(p, Raw.PoolCurrent, hp);
                    Raw.F(p, Raw.PoolPublished, hp);
                    Plugin.Verb($"Module pool: Rangefinder HP {hp:0}.");
                }
                else if (ModuleRules.SizeHp.Value && m.Kind != ModuleKind.Crew && m.Kind != ModuleKind.Tracks
                    && ModuleRules.TryRef(m.Kind, out float reference))
                {
                    float size = Registry.SizeOf(m);
                    if (size > 0f)
                    {
                        m.SizeFactor = Mathf.Clamp(Mathf.Pow(size / reference, ModuleRules.SizeExponent.Value),
                            ModuleRules.SizeMin.Value, ModuleRules.SizeMax.Value);
                        float hp = maxHealth * m.SizeFactor;
                        var p = __result.Pointer;
                        Raw.F(p, Raw.PoolMax, hp);
                        Raw.F(p, Raw.PoolCurrent, hp);
                        Raw.F(p, Raw.PoolPublished, hp);
                    }
                    Plugin.Verb($"Module pool: {m.Kind} size {size:0.###} (ref {reference}) -> HP {maxHealth} x {m.SizeFactor:0.00} = {maxHealth * m.SizeFactor:0}.");
                }
                else Plugin.Verb($"Module pool: {m.Kind} HP {maxHealth} (unscaled).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Module pool setup failed: {e}");
            }
        }
    }

    /// <summary>Per-vehicle tick: runs once a frame after the vehicle's health handlers.</summary>
    [HarmonyPatch(typeof(VehicleHealthRegister), nameof(VehicleHealthRegister.Update))]
    internal static class VehicleTickPatch
    {
        private static void Postfix(VehicleHealthRegister __instance)
        {
            try
            {
                Registry.Prune();
                if (!Registry.Vehicles.TryGetValue(__instance.Pointer, out var v)) return;
                float dt = Time.deltaTime;
                if (dt <= 0f) return;
                Stabilisers.Link(v);
                ElevationBooster.Link(v);
                ModuleEffects.Tick(v);
                Power.Tick(v, dt);
                Repair.Tick(v, dt);
                FuelTypes.Tick(v);
                Turbochargers.Tick(v);
                AirFilters.Link(v);
                Cooling.Tick(v, dt);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Vehicle tick failed: {e.Message}");
            }
        }
    }
}
