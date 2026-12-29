using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Blueprints;
using Sprocket.Powertrains.FuelSystems;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.FuelTanks;
using Sprocket.Vehicles.FuelTanks.Editor;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Powertrains.Layouts;
using UnityEngine;
using UnityEngine.Events;
using VehicleDesigner.FuelTanks;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// Fuel types per fuel tank (research-fuel.md): Gasoline (default, and every vanilla tank), High octane, Diesel.
    /// Each engine draws only from tanks of its own fuel (plus its own built-in reserve): its fuel system's tank list
    /// is filtered once at spawn. Tank panel: fuel type dropdown, the engines with the fuel each needs, and totals.
    /// Fire: vanilla tanks never ignite, so the mod rolls a chance on each hit, scaled by HP lost and the fuel.
    /// </summary>
    internal static class FuelTypes
    {
        internal const string SaveKey = "moduleOverhaul.fuel";

        internal static ConfigEntry<float> FireChance, GasolineFire, HighOctaneFire, DieselFire;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Fuel";
            FireChance = cfg.Bind(s, "Fuel tank fire chance", 1f, "Chance a hit sets a fuel tank on fire, per share of the tank's HP lost in the hit.");
            GasolineFire = cfg.Bind(s, "Gasoline fire factor", 0.75f, "Fire chance multiplier for gasoline tanks.");
            HighOctaneFire = cfg.Bind(s, "High octane fire factor", 1.25f, "Fire chance multiplier for high octane tanks.");
            DieselFire = cfg.Bind(s, "Diesel fire factor", 0f, "Fire chance multiplier for diesel tanks.");
        }

        // ---- per-blueprint fuel type -------------------------------------------------------------------

        private sealed class Entry { public FuelTankBlueprint Keep; public FuelType Type; }
        private static readonly Dictionary<IntPtr, Entry> byBlueprint = new();

        internal static FuelType Get(IntPtr bp) => bp != IntPtr.Zero && byBlueprint.TryGetValue(bp, out var e) ? e.Type : FuelType.Gasoline;

        internal static void Set(FuelTankBlueprint bp, FuelType t)
        {
            if (bp == null) return;
            if (t == FuelType.Gasoline) byBlueprint.Remove(bp.Pointer);
            else byBlueprint[bp.Pointer] = new Entry { Keep = bp, Type = t };
        }

        internal static FuelType TypeOf(FuelTank tank)
        {
            try { return Get(tank?.blueprintSlot?.Blueprint?.Pointer ?? IntPtr.Zero); } catch { return FuelType.Gasoline; }
        }

        internal static EngineBlueprint EngineBp(CombustionEngine ce)
        {
            try { return ce?.blueprintSlot?.Blueprint; } catch { return null; }
        }

        [HarmonyPatch(typeof(FuelTankBlueprint), nameof(FuelTankBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(FuelTankBlueprint __instance, IBlueprintSerializer info)
            {
                try { var t = Get(__instance.Pointer); if (t != FuelType.Gasoline && info != null) info.AddValue(SaveKey, ((int)t).ToString()); }
                catch (Exception e) { Plugin.Logger.LogError($"Saving fuel type failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(FuelTankBlueprint), nameof(FuelTankBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(FuelTankBlueprint __instance, IBlueprintDeserializer info)
            {
                try
                {
                    string text = Drivetrain.ReadOptionalString(info, SaveKey);
                    Set(__instance, int.TryParse(text, out int v) && v >= 0 && v <= 2 ? (FuelType)v : FuelType.Gasoline);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Loading fuel type failed: {e.Message}"); }
            }
        }

        // ---- undo snapshots are memberwise clones: carry the mod's tags onto them ----------------------------

        [HarmonyPatch(typeof(BlueprintEdit), nameof(BlueprintEdit.StartEdit))]
        internal static class StartEditPatch
        {
            private static void Postfix(BlueprintEdit __instance) => CopyTags(__instance.target, __instance.initial);
        }

        [HarmonyPatch(typeof(BlueprintEdit), nameof(BlueprintEdit.FinishEdit))]
        internal static class FinishEditPatch
        {
            private static void Postfix(BlueprintEdit __instance) => CopyTags(__instance.target, __instance.final);
        }

        private static void CopyTags(Blueprint from, Blueprint to)
        {
            try
            {
                if (from == null || to == null || from.Pointer == to.Pointer) return;
                var ft = to.TryCast<FuelTankBlueprint>();
                if (ft != null) { Set(ft, Get(from.Pointer)); FuelShape.Set(ft, FuelShape.Get(from.Pointer)); return; }
                var et = to.TryCast<EngineBlueprint>();
                if (et != null)
                {
                    Turbine.Set(et, Turbine.Get(from.Pointer)?.Copy());
                    EngineOptions.Set(et, EngineOptions.Get(from.Pointer)?.Copy());
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Undo tag copy failed: {e.Message}"); }
        }

        // ---- tank panel ---------------------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, FuelTankEditor> editorOf = new();   // properties -> editor
        internal static FuelTankEditor EditorOf(FuelTankProperties p) =>
            p != null && editorOf.TryGetValue(p.Pointer, out var ed) && ed != null && !ed.WasCollected ? ed : null;
        private static readonly string[] TypeLabels = { "Gasoline", "High octane", "Diesel" };
        private static readonly string[] TypeKeys = { "fuel.gasoline", "fuel.highOctane", "fuel.diesel" };
        private static readonly Dictionary<IntPtr, EraOptions.Options> shownOptions = new();   // properties -> last drawn options
        private static readonly Dictionary<IntPtr, (FuelTankProperties keep, UnityAction<int> pick)> actions = new();

        // Registered on the editor's OnGUI: the game builds the editor natively, which a constructor patch never sees.
        [HarmonyPatch(typeof(FuelTankEditor), nameof(FuelTankEditor.OnGUI))]
        internal static class EditorCtorPatch
        {
            private static void Prefix(FuelTankEditor __instance)
            {
                try
                {
                    var p = __instance.properties;
                    if (p == null || (editorOf.TryGetValue(p.Pointer, out var known) && known != null && known.Pointer == __instance.Pointer)) return;
                    if (editorOf.Count > 256) editorOf.Clear();
                    editorOf[p.Pointer] = __instance;
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(FuelTankProperties), nameof(FuelTankProperties.DisplayInternalFuelDesignInterface))]
        internal static class PanelPatch
        {
            private static void Postfix(FuelTankProperties __instance, IGUILayout layout)
            {
                try
                {
                    var bp = __instance.Target;
                    if (bp == null || layout == null) return;
                    var shown = EraOptions.Get("fuel", TypeLabels, TypeKeys, (int)Get(bp.Pointer));
                    shownOptions[__instance.Pointer] = shown;
                    if (!actions.TryGetValue(__instance.Pointer, out var a))
                    {
                        var owner = __instance;
                        a.keep = owner;
                        a.pick = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(pos =>
                        {
                            var target = owner.Target;
                            int i = shownOptions.TryGetValue(owner.Pointer, out var opts) ? opts.Value(pos) : -1;
                            if (target == null || i < 0 || i > 2 || (int)Get(target.Pointer) == i) return;
                            if (!global::Gatecrasher.Shared.TechDates.Available(TypeKeys[i])) return;
                            Il2CppSystem.IDisposable frame = null;
                            try
                            {
                                if (editorOf.TryGetValue(owner.Pointer, out var fed) && fed != null && !fed.WasCollected)
                                    frame = fed.NewBlueprintEditFrame("Fuel type", target, null, fed.GetNewOperationGroupID(),
                                        Sprocket.VehicleDesigner.Access.VehicleOpExecutionMode.Synchronous);
                            }
                            catch (Exception e) { Plugin.Logger.LogError($"Undo frame failed: {e.Message}"); }
                            try
                            {
                                Set(target, (FuelType)i);
                                target.MarkModified();
                            }
                            finally { try { frame?.Dispose(); } catch { } }
                            Plugin.Verb($"Fuel type: {(FuelType)i}.");
                        }));
                        actions[__instance.Pointer] = a;
                    }

                    var type = Get(bp.Pointer);
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    layout.BeginDropdown("Fuel", true, null);
                    drawer.Dropdown("Fuel type", shown.List, shown.Position((int)type), a.pick, null);

                    if (editorOf.TryGetValue(__instance.Pointer, out var ed) && ed != null && !ed.WasCollected)
                    {
                        float sameType = 0f;
                        var tanks = ed.fuelTanks;
                        if (tanks != null)
                            foreach (var t in tanks)
                                if (t != null && TypeOf(t) == type) sameType += t.capacity;
                        drawer.InfoField($"{EngineOptions.FuelName(type)} total: {sameType:F0} L", 1);

                        var tank = ed.Component;
                        foreach (var ce in Engines(tank?.vehicleObject))
                        {
                            var ebp = EngineBp(ce);
                            var need = EngineOptions.FuelOf(ebp);
                            string text = $"{EngineName(ebp)}: {EngineOptions.FuelName(need)}";
                            if (need == type) drawer.InfoField(text, 1);
                            else drawer.InfoField(text, 1, new Color(0.6f, 0.6f, 0.6f, 1f));
                        }
                    }
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Fuel type panel failed: {e.Message}"); }
            }
        }

        internal static string EngineName(EngineBlueprint bp)
        {
            if (bp == null) return "Engine";
            var t = Turbine.Get(bp);
            if (t != null) return $"Turbine {t.PowerKw / Turbine.KwPerHp:F0} hp";
            string layout = (int)bp.EngineLayout switch { 1 => EngineOptions.Get(bp.Pointer)?.Flat == true ? "Flat" : "V", 3 => "Radial", _ => "Inline" };
            var o = EngineOptions.Get(bp.Pointer);
            string kind = o == null ? "" : (o.Diesel ? " diesel" : "") + (o.TwoStroke ? " two-stroke" : "");
            return $"{layout} {bp.CylinderCount}{kind} {bp.EngineLitres:F1} L";
        }

        /// <summary>Every CombustionEngine on the vehicle that owns this object.</summary>
        internal static IEnumerable<CombustionEngine> Engines(VehicleObject any)
        {
            var items = any?.reader?.Items;
            if (items == null) yield break;
            int count = new Il2CppGeneric.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
            for (int i = 0; i < count; i++)
            {
                var comps = items[i]?.behaviours;
                if (comps == null) continue;
                foreach (var c in comps)
                {
                    var ce = c?.TryCast<CombustionEngine>();
                    if (ce != null) yield return ce;
                }
            }
        }

        // ---- battle: each engine draws only its own fuel ------------------------------------------------

        // VehiclePowertrain.behaviour 0x118; PowertrainBehaviour.Engine 0x60; EngineBehaviour.fuelSystem 0x10;
        // CombustionEngine.behaviour 0xD0; FuelTank / FuelReserve behaviour 0xD8; FuelSystem.active 0x18.
        private const int VpBehaviour = 0x118, PbEngine = 0x60, EbFuel = 0x10, CeBehaviour = 0xD0, TankBehaviour = 0xD8, FsActive = 0x18;

        [HarmonyPatch(typeof(VehiclePowertrain), nameof(VehiclePowertrain.EnableBehaviour))]
        internal static class EnablePatch
        {
            private static unsafe void Postfix(VehiclePowertrain __instance)
            {
                try
                {
                    IntPtr engine = Raw.P(Raw.P(__instance.Pointer, VpBehaviour), PbEngine);
                    IntPtr fsPtr = Raw.P(engine, EbFuel);
                    if (engine == IntPtr.Zero || fsPtr == IntPtr.Zero) return;
                    var fs = new FuelSystem(fsPtr);
                    var tanks = fs.tanks;
                    if (tanks == null) return;

                    var items = __instance.vehicleObject?.reader?.Items;
                    if (items == null) return;
                    CombustionEngine ce = null;
                    var owner = new Dictionary<IntPtr, (FuelType type, bool reserve, IntPtr obj)>();
                    int count = new Il2CppGeneric.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
                    for (int i = 0; i < count; i++)
                    {
                        var vo = items[i];
                        var comps = vo?.behaviours;
                        if (comps == null) continue;
                        foreach (var c in comps)
                        {
                            if (c == null) continue;
                            var e = c.TryCast<CombustionEngine>();
                            if (e != null) { if (Raw.P(e.Pointer, CeBehaviour) == engine) ce = e; continue; }
                            var tank = c.TryCast<FuelTank>();
                            if (tank != null) { owner[Raw.P(tank.Pointer, TankBehaviour)] = (TypeOf(tank), false, vo.Pointer); continue; }
                            var res = c.TryCast<FuelReserve>();
                            if (res != null) owner[Raw.P(res.Pointer, TankBehaviour)] = (FuelType.Gasoline, true, vo.Pointer);
                        }
                    }
                    if (ce == null) return;
                    var need = EngineOptions.FuelOf(EngineBp(ce));
                    IntPtr engineObj = ce.vehicleObject?.Pointer ?? IntPtr.Zero;

                    var keep = new List<IFuelTankBehaviour>();
                    int dropped = 0;
                    foreach (var t in tanks)
                    {
                        if (t == null) continue;
                        if (!owner.TryGetValue(t.Pointer, out var o)
                            || (o.reserve ? o.obj == engineObj : o.type == need)) keep.Add(t);
                        else dropped++;
                    }
                    if (dropped == 0) return;
                    var arr = new Il2CppReferenceArray<IFuelTankBehaviour>(keep.Count);
                    for (int i = 0; i < keep.Count; i++) arr[i] = keep[i];
                    fs.SetFuelTanks(arr);
                    *(IntPtr*)((byte*)fsPtr + FsActive) = IntPtr.Zero;
                    Plugin.Verb($"Fuel: engine burns {need}; {keep.Count} tanks feed it, {dropped} ignored.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Fuel type filtering failed: {e.Message}"); }
            }
        }

        // ---- battle: fire roll on hits ------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, float> lastHp = new();
        private static readonly System.Random rng = new();

        /// <summary>Per vehicle tick: a fuel tank that lost HP may catch fire.</summary>
        internal static void Tick(VehicleRecord v)
        {
            foreach (var m in v.OfKind(ModuleKind.FuelTank))
            {
                IntPtr pool = m.Pool?.Pointer ?? IntPtr.Zero;
                if (pool == IntPtr.Zero) continue;
                float hp = Raw.F(pool, Raw.PoolCurrent), max = Raw.F(pool, Raw.PoolMax);
                if (!lastHp.TryGetValue(pool, out float last)) { lastHp[pool] = hp; continue; }
                lastHp[pool] = hp;
                if (hp >= last || max <= 0f) continue;
                var tank = m.Component?.TryCast<FuelTank>();
                var beh = tank?.behaviour;
                if (beh == null || beh.fireStarted) continue;
                float factor = TypeOf(tank) switch
                {
                    FuelType.Diesel => DieselFire.Value,
                    FuelType.HighOctane => HighOctaneFire.Value,
                    _ => GasolineFire.Value,
                };
                float p = Mathf.Clamp01(FireChance.Value * (last - hp) / max * factor);
                if (p > 0f && rng.NextDouble() < p)
                {
                    beh.StartFire();
                    Plugin.Verb($"Fuel tank fire ({TypeOf(tank)}, chance {p:P0}).");
                }
            }
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(byBlueprint.Keys))
                if (byBlueprint[k].Keep == null || byBlueprint[k].Keep.WasCollected) byBlueprint.Remove(k);
            foreach (var k in new List<IntPtr>(actions.Keys))
                if (actions[k].keep == null || actions[k].keep.WasCollected) actions.Remove(k);
            if (lastHp.Count > 4096) lastHp.Clear();
        }
    }
}
