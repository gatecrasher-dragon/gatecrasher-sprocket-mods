using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.Engines;
using Sprocket.Engines.Editor;
using Sprocket.UI;
using Sprocket.Vehicles.Engines;

namespace ModuleOverhaul
{
    internal enum FuelType { Gasoline = 0, HighOctane = 1, Diesel = 2 }

    internal sealed class PistonOptions
    {
        public bool Diesel, TwoStroke, Flat;   // Flat: a V engine drawn with its banks opposed 180 degrees (model only)
        public bool Any => Diesel || TwoStroke || Flat;
        public PistonOptions Copy() => (PistonOptions)MemberwiseClone();
        public override string ToString() => $"diesel={(Diesel ? 1 : 0)};two={(TwoStroke ? 1 : 0)};flat={(Flat ? 1 : 0)}";
        public static PistonOptions Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var o = new PistonOptions();
            foreach (var part in text.Split(';'))
            {
                var kv = part.Split('=');
                if (kv.Length != 2) continue;
                if (kv[0] == "diesel") o.Diesel = kv[1] == "1";
                else if (kv[0] == "two") o.TwoStroke = kv[1] == "1";
                else if (kv[0] == "flat") o.Flat = kv[1] == "1";
            }
            return o.Any ? o : null;
        }
    }

    /// <summary>
    /// Piston engine options: Diesel (wider, flatter powerband; burns diesel) and Two-stroke (taller powerband:
    /// less torque at both edges, more in the middle). Both reshape the battle torque table, by multipliers on
    /// the vanilla curve's points, so gear choice follows. Also the fuel each engine needs.
    /// </summary>
    internal static class EngineOptions
    {
        internal const string SaveKey = "moduleOverhaul.piston";

        // Vanilla curve points (x = speed / max speed) and the shape multipliers at each.
        private static readonly float[] X = { 0f, 0.05f, 0.1f, 0.2f, 0.4f, 0.6f, 0.8f, 1.0f, 1.2f };
        //                               vanilla y: 0  .05   .3   .65  .85  .95  1.0  .8   0
        private static readonly float[] DieselMul = { 1f, 3.0f, 1.83f, 1.31f, 1.14f, 1.05f, 0.98f, 1.06f, 1f };   // 0 .15 .55 .85 .97 1.0 .98 .85 0
        private static readonly float[] TwoStrokeMul = { 1f, 0.6f, 0.6f, 0.77f, 1.0f, 1.1f, 1.15f, 0.875f, 1f }; // 0 .03 .18 .5 .85 1.05 1.15 .7 0

        private sealed class Entry { public EngineBlueprint Keep; public PistonOptions Options; }
        private static readonly Dictionary<IntPtr, Entry> byBlueprint = new();

        internal static PistonOptions Get(IntPtr bp) => bp != IntPtr.Zero && byBlueprint.TryGetValue(bp, out var e) ? e.Options : null;

        internal static void Set(EngineBlueprint bp, PistonOptions o)
        {
            if (bp == null) return;
            if (o == null || !o.Any) byBlueprint.Remove(bp.Pointer);
            else byBlueprint[bp.Pointer] = new Entry { Keep = bp, Options = o };
        }

        /// <summary>The fuel an engine burns: diesel engines diesel, radials and turbines high octane, others gasoline.</summary>
        internal static FuelType FuelOf(EngineBlueprint bp)
        {
            if (bp == null) return FuelType.Gasoline;
            if (Turbine.Get(bp) != null) return FuelType.HighOctane;
            if (Get(bp.Pointer)?.Diesel == true) return FuelType.Diesel;
            return (int)bp.EngineLayout == 3 ? FuelType.HighOctane : FuelType.Gasoline;
        }

        internal static string FuelName(FuelType f) => f switch
        {
            FuelType.HighOctane => "High octane",
            FuelType.Diesel => "Diesel",
            _ => "Gasoline",
        };

        private static float Mul(float[] m, float x)
        {
            if (x <= X[0]) return m[0];
            for (int i = 1; i < X.Length; i++)
                if (x <= X[i]) return m[i - 1] + (m[i] - m[i - 1]) * (x - X[i - 1]) / (X[i] - X[i - 1]);
            return m[^1];
        }

        // ---- diesel idle ----------------------------------------------------------------------------------

        /// <summary>A diesel idles slower: about 600 rpm where the same gasoline engine idles at 800 (user, 2026-12-28).
        /// The idle sound follows by itself, since the game pitches it from the idle speed.</summary>
        internal const float DieselIdle = 0.75f;

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.IdleRPM), MethodType.Getter)]
        internal static class DieselIdlePatch
        {
            private static void Postfix(EngineBlueprint __instance, ref int __result)
            {
                try { if (Turbine.Get(__instance.Pointer) == null && Get(__instance.Pointer)?.Diesel == true) __result = (int)MathF.Round(__result * DieselIdle); }
                catch { }
            }
        }

        // ---- saving -------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintSerializer info)
            {
                try { var o = Get(__instance.Pointer); if (o != null && info != null) info.AddValue(SaveKey, o.ToString()); }
                catch (Exception e) { Plugin.Logger.LogError($"Saving engine options failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintDeserializer info)
            {
                try { Set(__instance, PistonOptions.Parse(Drivetrain.ReadOptionalString(info, SaveKey))); }
                catch (Exception e) { Plugin.Logger.LogError($"Loading engine options failed: {e.Message}"); }
            }
        }

        // ---- editor: two boxes under the physical rows (both pages) ----------------------------------------

        private static readonly Dictionary<IntPtr, (EnginePropertyDrawer keep, Il2CppSystem.Action<bool> diesel, Il2CppSystem.Action<bool> two)> actions = new();

        [HarmonyPatch(typeof(EnginePropertyDrawer), nameof(EnginePropertyDrawer.DisplayPhysical))]
        internal static class TogglesPatch
        {
            private static void Postfix(EnginePropertyDrawer __instance, IGUILayout layout)
            {
                try
                {
                    var bp = __instance.properties?.Target;
                    if (bp == null || layout == null || Turbine.Get(bp) != null) return;
                    if (!actions.TryGetValue(__instance.Pointer, out var a))
                    {
                        var owner = __instance;
                        a.keep = owner;
                        a.diesel = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                        { if (!v || global::Gatecrasher.Shared.TechDates.Available("engine.diesel")) Change(owner, o => o.Diesel = v); }));
                        a.two = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                        { if (!v || global::Gatecrasher.Shared.TechDates.Available("engine.twoStroke")) Change(owner, o => o.TwoStroke = v); }));
                        actions[__instance.Pointer] = a;
                    }
                    var o = Get(bp.Pointer);
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    // A box shows once the era has it, or while the design already uses it.
                    if (o?.Diesel == true || global::Gatecrasher.Shared.TechDates.Available("engine.diesel"))
                        drawer.ToggleField("Diesel", o?.Diesel == true, a.diesel, null);
                    if (o?.TwoStroke == true || global::Gatecrasher.Shared.TechDates.Available("engine.twoStroke"))
                        drawer.ToggleField("Two-stroke", o?.TwoStroke == true, a.two, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine option boxes failed: {e.Message}"); }
            }
        }

        private static void Change(EnginePropertyDrawer owner, Action<PistonOptions> edit)
        {
            var bp = owner.properties?.Target;
            if (bp == null) return;
            var o = Get(bp.Pointer)?.Copy() ?? new PistonOptions();
            edit(o);
            Turbine.Undoable(Turbine.EditorOf(owner), "Engine options", bp, () =>
            {
                Set(bp, o);
                bp.MarkModified();
            });
            Turbine.RefreshPreview(owner, bp);
            Plugin.Verb($"Engine options: {o}.");
        }

        /// <summary>Torque multiplier of the options at x = speed / max speed (1 for a plain engine).</summary>
        internal static float Factor(PistonOptions o, float x)
        {
            if (o == null) return 1f;
            float m = 1f;
            if (o.Diesel) m *= Mul(DieselMul, x);
            if (o.TwoStroke) m *= Mul(TwoStrokeMul, x);
            return m;
        }

        // ---- editor: the power preview and the power category follow the battle curves -------------------

        // The engine EngineRules.CalculatePowerAtRPM is being asked about (it gets no blueprint): the power preview
        // (UpdatePowerDisplay) and the power category (UpdateContextMass) are its only callers.
        [ThreadStatic] private static EngineBlueprint previewTarget;
        // Power factor of the engine's modules (turbochargers, air filter), for the power preview only; 0 = none.
        // Never set while PeakKw runs: that is the engine's own power, which the modules are sized against.
        [ThreadStatic] private static float previewBoost;

        /// <summary>Peak power (kW) of an engine blueprint, from the same curves as the power preview.</summary>
        internal static float PeakKw(EngineBlueprint bp)
        {
            if (bp == null) return 0f;
            var t = Turbine.Get(bp);
            if (t != null) return t.PowerKw;
            var prev = previewTarget;
            float prevBoost = previewBoost;
            previewTarget = bp;
            previewBoost = 0f;
            try
            {
                float max = bp.MaxRPM, tq = bp.MaxTorque, best = 0f;
                if (max <= 0f) return 0f;
                for (int i = 1; i <= 40; i++) best = Math.Max(best, EngineRules.CalculatePowerAtRPM(tq, max * i / 40f, max));
                return best;
            }
            finally { previewTarget = prev; previewBoost = prevBoost; }
        }

        [HarmonyPatch(typeof(EngineProperties), nameof(EngineProperties.UpdatePowerDisplay))]
        internal static class PowerDisplayPatch
        {
            private static void Prefix(EngineBlueprint target) { previewTarget = target; previewBoost = EnginePower.Boost(target); }
            private static Exception Finalizer(Exception __exception) { previewTarget = null; previewBoost = 0f; return __exception; }
        }

        [HarmonyPatch(typeof(Sprocket.Vehicles.Engines.Editor.CombustionEngineComponentEditor),
            nameof(Sprocket.Vehicles.Engines.Editor.CombustionEngineComponentEditor.UpdateContextMass))]
        internal static class PowerCategoryPatch
        {
            private static void Prefix(Sprocket.Vehicles.Engines.Editor.CombustionEngineComponentEditor __instance) => previewTarget = __instance.blueprint;
            private static Exception Finalizer(Exception __exception) { previewTarget = null; return __exception; }
        }

        [HarmonyPatch(typeof(EngineRules), nameof(EngineRules.CalculatePowerAtRPM))]
        internal static class PowerAtRpmPatch
        {
            private static void Postfix(float maxEngineTorque, float RPM, float maxRPM, ref float __result)
            {
                var bp = previewTarget;
                if (bp == null || maxRPM <= 0f) return;
                try
                {
                    float x = RPM / maxRPM;
                    if (Turbine.Get(bp) != null)
                        __result = Turbine.Curve(x) * maxEngineTorque * RPM / 9.5488f * 0.001f;   // kW, as the game's
                    else
                        __result *= Factor(Get(bp.Pointer), x);
                    if (previewBoost > 0f) __result *= previewBoost;
                }
                catch (Exception e) { Plugin.Verb($"Power preview failed: {e.Message}"); }
            }
        }

        // ---- battle: reshape the torque table -------------------------------------------------------------

        [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.SetBlueprint))]
        internal static class SetBlueprintPatch
        {
            private static unsafe void Postfix(EngineBehaviour __instance, IEngineBlueprint blueprint)
            {
                try
                {
                    if (blueprint == null || Turbine.Get(blueprint.Pointer) != null) return;
                    var o = Get(blueprint.Pointer);
                    if (o == null) return;
                    IntPtr beh = __instance.Pointer;
                    float maxSpeed = Raw.F(beh, 0x6C);
                    float* table = (float*)Raw.P(beh, 0x98);
                    int n = Raw.I(beh, 0xA0);
                    if (table == null || maxSpeed <= 1f) return;
                    for (int i = 0; i < n; i++)
                    {
                        float x = table[i * 2] / maxSpeed;
                        table[i * 2 + 1] *= Factor(o, x);
                    }
                    Plugin.Verb($"Engine powerband: {o}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Engine powerband failed: {e.Message}"); }
            }
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(byBlueprint.Keys))
                if (byBlueprint[k].Keep == null || byBlueprint[k].Keep.WasCollected) byBlueprint.Remove(k);
            foreach (var k in new List<IntPtr>(actions.Keys))
                if (actions[k].keep == null || actions[k].keep.WasCollected) actions.Remove(k);
        }
    }
}
