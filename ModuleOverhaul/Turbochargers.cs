using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Engines.Editor;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Modules;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Turbocharger and intercooler modules (design §4d). Both resizable.
    /// - A turbocharger links to the nearest piston engine that is not a radial (turbines and radials never take one);
    ///   several turbos may feed one engine. Coverage = linked turbo volume (x each one's performance) / the volume the
    ///   engine needs (per kW of its plain peak power), capped at 1. Full coverage: power, heat and fuel use all rise
    ///   by their config shares. Damage lowers coverage with lost HP; a destroyed turbo chokes the exhaust, taking the
    ///   engine below its plain power (its share of the engine's turbo volume x the destroyed penalty).
    /// - An intercooler links to the nearest turbocharger. It only removes the turbo's extra heat: coverage =
    ///   intercooler volume (x performance) / the volume that turbo's boost needs, capped at 1.
    /// Linking is by distance, once per battle (as stabilisers); the designer panels show the same links live.
    /// </summary>
    internal static class Turbochargers
    {
        internal static ConfigEntry<float> PowerGain, HeatGain, FuelGain, DestroyedPower, TurboPerKw, IntercoolerPerKw;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Turbocharger";
            PowerGain = cfg.Bind(s, "Power gain", 0.35f, "Extra engine power with full turbo coverage (0.35 = +35%).");
            HeatGain = cfg.Bind(s, "Heat gain", 0.45f, "Extra engine heat with full turbo coverage, before the intercooler.");
            FuelGain = cfg.Bind(s, "Fuel use gain", 0.20f, "Extra fuel use with full turbo coverage.");
            DestroyedPower = cfg.Bind(s, "Power with a destroyed turbo", 0.85f, "Engine power when its turbo is destroyed, as a share of its plain (no turbo) power.");
            TurboPerKw = cfg.Bind(s, "Turbo volume per engine kW (m3)", 6.8e-5f, "Turbocharger volume an engine needs per kW of plain peak power for full boost.");
            IntercoolerPerKw = cfg.Bind(s, "Intercooler volume per engine kW (m3)", 4.0e-5f, "Intercooler volume per kW of plain engine power to remove all of a full turbo's extra heat.");
            EngineSoundChoice.HasTurbo = HasWorkingTurbo;
        }

        // ---- shared rules -----------------------------------------------------------------------------------

        internal static float Volume(Radio r)
        {
            if (r == null) return 0f;
            var s = Era.WorldSize(r);
            return Mathf.Abs(s.x * s.y * s.z);
        }

        /// <summary>0..1 boost coverage of an engine of this plain peak power from this much (working) turbo volume.</summary>
        internal static float Coverage(float turboVolume, float kw) =>
            kw > 0f ? Mathf.Clamp01(turboVolume / (TurboPerKw.Value * kw)) : 0f;

        /// <summary>0..1 share of the turbo's extra heat an intercooler volume removes, for an engine at boost coverage k.</summary>
        internal static float IntercoolerCoverage(float icVolume, float kw, float k) =>
            kw > 0f && k > 0f ? Mathf.Clamp01(icVolume / (IntercoolerPerKw.Value * kw * k)) : 0f;

        internal static float PowerOf(float k, float destroyedShare) =>
            (1f + PowerGain.Value * k) * (1f - (1f - DestroyedPower.Value) * Mathf.Clamp01(destroyedShare));

        internal static float HeatOf(float k, float ic) => 1f + HeatGain.Value * k * (1f - ic);
        internal static float FuelOf(float k) => 1f + FuelGain.Value * k;

        // ---- battle ------------------------------------------------------------------------------------------

        private sealed class Charged
        {
            internal ModuleInfo Engine;
            internal readonly List<ModuleInfo> Turbos = new();
            internal readonly List<ModuleInfo> Intercoolers = new();
            internal float Kw, BaseFuel;
            internal bool Working;
        }

        // EngineBehaviour: maxFuelUsePerRotation 0x50.
        private const int EbFuelPerRev = 0x50;

        private static readonly Dictionary<IntPtr, Charged> byEngine = new();     // engine behaviour
        private static readonly HashSet<IntPtr> linked = new();                   // vehicle registers

        private static bool Eligible(ModuleInfo e, out float kw)
        {
            kw = 0f;
            if (e.Behaviour == IntPtr.Zero || Turbine.SettingsOf(e.Behaviour) != null) return false;
            return Heat.EngineInfo(e.Behaviour, out kw, out bool radial) && !radial && kw > 0f;
        }

        /// <summary>Links turbos to engines and intercoolers to turbos once every engine has its behaviour.</summary>
        internal static void Link(VehicleRecord v)
        {
            if (linked.Contains(v.Register.Pointer)) return;
            bool any = false;
            foreach (var m in v.Modules)
            {
                if (m.Kind == ModuleKind.Turbo) any = true;
                if (m.Kind == ModuleKind.Engine && (m.Behaviour == IntPtr.Zero || !Heat.EngineInfo(m.Behaviour, out _, out _))) return;
            }
            linked.Add(v.Register.Pointer);
            if (!any) return;

            var turboOf = new Dictionary<ModuleInfo, Charged>();
            foreach (var t in v.OfKind(ModuleKind.Turbo))
            {
                ModuleInfo best = null; float bestD = float.MaxValue, bestKw = 0f;
                foreach (var e in v.OfKind(ModuleKind.Engine))
                {
                    if (!Eligible(e, out float kw)) continue;
                    float d = (e.Component.transform.position - t.Component.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = e; bestKw = kw; }
                }
                if (best == null) { Plugin.Verb("Turbocharger: no piston engine to link."); continue; }
                if (!byEngine.TryGetValue(best.Behaviour, out var c))
                    byEngine[best.Behaviour] = c = new Charged { Engine = best, Kw = bestKw, BaseFuel = Raw.F(best.Behaviour, EbFuelPerRev) };
                c.Turbos.Add(t);
                turboOf[t] = c;
                Plugin.Verb($"Turbocharger linked to {best.Name} ({Mathf.Sqrt(bestD):0.00} m).");
            }
            foreach (var ic in v.OfKind(ModuleKind.Intercooler))
            {
                ModuleInfo best = null; float bestD = float.MaxValue;
                foreach (var t in turboOf.Keys)
                {
                    float d = (t.Component.transform.position - ic.Component.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = t; }
                }
                if (best == null) { Plugin.Verb("Intercooler: no linked turbocharger."); continue; }
                turboOf[best].Intercoolers.Add(ic);
                Plugin.Verb($"Intercooler linked to the turbocharger of {turboOf[best].Engine.Name}.");
            }
            foreach (var c in byEngine.Values)
                if (c.Engine.Vehicle == v) { c.Working = Working(c); EngineSoundChoice.Refresh(c.Engine.Behaviour); }
        }

        internal static void Forget(VehicleRecord v)
        {
            linked.Remove(v.Register.Pointer);
            List<IntPtr> dead = null;
            foreach (var kv in byEngine) if (kv.Value.Engine.Vehicle == v) (dead ??= new()).Add(kv.Key);
            if (dead != null) foreach (var k in dead) byEngine.Remove(k);
        }

        private static bool Working(Charged c)
        {
            foreach (var t in c.Turbos) if (t.Fraction > 0f) return true;
            return false;
        }

        private static float State(Charged c, out float destroyedShare, out float ic)
        {
            float have = 0f, total = 0f, dead = 0f, icHave = 0f;
            foreach (var t in c.Turbos)
            {
                float vol = Volume(t.Component?.TryCast<Radio>());
                total += vol;
                if (t.Fraction <= 0f) dead += vol;
                else have += vol * t.Performance;
            }
            foreach (var i in c.Intercoolers) icHave += Volume(i.Component?.TryCast<Radio>()) * i.Performance;
            destroyedShare = total > 0f ? dead / total : 0f;
            float k = Coverage(have, c.Kw);
            ic = IntercoolerCoverage(icHave, c.Kw, k);
            return k;
        }

        /// <summary>Engine torque multiplier from its turbos (1 without one).</summary>
        internal static float PowerFactor(ModuleInfo engine)
        {
            if (engine.Behaviour == IntPtr.Zero || !byEngine.TryGetValue(engine.Behaviour, out var c)) return 1f;
            float k = State(c, out float dead, out _);
            return PowerOf(k, dead);
        }

        /// <summary>Engine heat rating multiplier from its turbos and their intercoolers (1 without a turbo).</summary>
        internal static float HeatFactor(ModuleInfo engine)
        {
            if (engine.Behaviour == IntPtr.Zero || !byEngine.TryGetValue(engine.Behaviour, out var c)) return 1f;
            float k = State(c, out _, out float ic);
            return HeatOf(k, ic);
        }

        internal static bool HasWorkingTurbo(IntPtr engineBehaviour) =>
            byEngine.TryGetValue(engineBehaviour, out var c) && Working(c);

        /// <summary>Per vehicle tick: fuel use follows the boost; the engine sound follows the turbo's state.</summary>
        internal static void Tick(VehicleRecord v)
        {
            Link(v);
            foreach (var c in byEngine.Values)
            {
                if (c.Engine.Vehicle != v) continue;
                float k = State(c, out _, out _);
                Raw.F(c.Engine.Behaviour, EbFuelPerRev, c.BaseFuel * FuelOf(k));
                bool w = Working(c);
                if (w != c.Working) { c.Working = w; EngineSoundChoice.Refresh(c.Engine.Behaviour); }
            }
        }

        // ---- designer ----------------------------------------------------------------------------------------

        internal sealed class DesignLink
        {
            internal CombustionEngine Engine;
            internal EngineBlueprint Bp;
            internal float Kw, TurboVolume, IcVolume;
            internal readonly List<Radio> Turbos = new(), Intercoolers = new();
            internal float K => Coverage(TurboVolume, Kw);
            internal float Ic => IntercoolerCoverage(IcVolume, Kw, K);
        }

        private static bool Eligible(EngineBlueprint bp) => bp != null && Turbine.Get(bp) == null && !Cooling.IsRadial(bp);

        /// <summary>The vehicle's turbo links as the battle will make them (nearest by distance).</summary>
        internal static List<DesignLink> Design(VehicleObject any)
        {
            var engines = new List<DesignLink>();
            var turbos = new List<Radio>();
            var ics = new List<Radio>();
            foreach (var c in Cooling.Components(any))
            {
                var r = c.TryCast<Radio>();
                if (r != null)
                {
                    var k = Parts.Of(r)?.Kind;
                    if (k == ModuleKind.Turbo) turbos.Add(r);
                    else if (k == ModuleKind.Intercooler) ics.Add(r);
                    continue;
                }
                var ce = c.TryCast<CombustionEngine>();
                if (ce == null) continue;
                var bp = FuelTypes.EngineBp(ce);
                if (Eligible(bp)) engines.Add(new DesignLink { Engine = ce, Bp = bp, Kw = EngineOptions.PeakKw(bp) });
            }
            var linkOf = new Dictionary<IntPtr, DesignLink>();
            foreach (var t in turbos)
            {
                DesignLink best = null; float bestD = float.MaxValue;
                foreach (var e in engines)
                {
                    float d = (e.Engine.transform.position - t.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = e; }
                }
                if (best == null) continue;
                best.Turbos.Add(t);
                best.TurboVolume += Volume(t);
                linkOf[t.Pointer] = best;
            }
            foreach (var i in ics)
            {
                Radio best = null; float bestD = float.MaxValue;
                foreach (var t in turbos)
                {
                    if (!linkOf.ContainsKey(t.Pointer)) continue;
                    float d = (t.transform.position - i.transform.position).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = t; }
                }
                if (best == null) continue;
                var l = linkOf[best.Pointer];
                l.Intercoolers.Add(i);
                l.IcVolume += Volume(i);
            }
            return engines;
        }

        /// <summary>Heat multiplier of this engine on the vehicle in the designer (1 without a turbo).</summary>
        internal static float DesignHeat(List<DesignLink> links, CombustionEngine ce)
        {
            if (links == null || ce == null) return 1f;
            foreach (var l in links) if (l.Engine.Pointer == ce.Pointer) return HeatOf(l.K, l.Ic);
            return 1f;
        }

        internal static DesignLink LinkOf(List<DesignLink> links, Radio r, bool intercooler)
        {
            foreach (var l in links)
                foreach (var x in intercooler ? l.Intercoolers : l.Turbos)
                    if (x.Pointer == r.Pointer) return l;
            return null;
        }

        private static readonly Color Warn = new(0.9f, 0.45f, 0.35f, 1f);

        [HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static VehicleObjectEditor shown;
            private static float shownVolume = -1f;

            /// <summary>Every frame: redraws the open turbo / intercooler panel when its size changes.</summary>
            internal static void Tick()
            {
                if (shown == null) return;
                try
                {
                    var target = shown.target;
                    var k = Parts.OfGuid(target?.GUID)?.Kind;
                    if (k != ModuleKind.Turbo && k != ModuleKind.Intercooler) { shown = null; return; }
                    float vol = Volume(target.GetComponentInChildren<Radio>(true));
                    if (Mathf.Abs(vol - shownVolume) > 1e-5f) { shownVolume = vol; shown.RequestRedraw(); }
                }
                catch { shown = null; }
            }

            private static void Postfix(VehicleObjectEditor __instance, IGUILayout layout)
            {
                try
                {
                    var target = __instance.target;
                    var kind = Parts.OfGuid(target?.GUID)?.Kind;
                    if (layout == null || (kind != ModuleKind.Turbo && kind != ModuleKind.Intercooler)) return;
                    var r = target.GetComponentInChildren<Radio>(true);
                    shown = __instance; shownVolume = Volume(r);
                    var d = new IGUIElementDrawer(layout.Pointer);
                    bool ic = kind == ModuleKind.Intercooler;
                    var l = r == null ? null : LinkOf(Design(target), r, ic);
                    layout.BeginDropdown(ic ? "Intercooler" : "Turbocharger", true, null);
                    if (l == null)
                        d.InfoField(ic ? "Turbocharger: none" : "Engine: none", 1, Warn);
                    else
                    {
                        d.InfoField($"Engine: {FuelTypes.EngineName(l.Bp)}", 1);
                        if (ic)
                            d.InfoField($"Turbo heat removed: {l.Ic * 100f:F0}%", 1);
                        else
                        {
                            if (l.K < 1f) d.InfoField($"Boost: {l.K * 100f:F0}%", 1, Warn);
                            else d.InfoField("Boost: 100%", 1);
                            d.InfoField($"Power: +{PowerGain.Value * l.K * 100f:F0}%", 1);
                            d.InfoField($"Heat: +{(HeatOf(l.K, l.Ic) - 1f) * 100f:F0}%", 1);
                            d.InfoField($"Fuel use: +{FuelGain.Value * l.K * 100f:F0}%", 1);
                        }
                    }
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbocharger panel failed: {e.Message}"); }
            }
        }
    }
}
