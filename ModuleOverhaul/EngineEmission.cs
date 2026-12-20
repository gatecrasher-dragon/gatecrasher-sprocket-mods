using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles.Exhausts;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>Exhaust emission of one exhaust this frame, as the engine type's hook sees it.</summary>
    public sealed class ExhaustEmission
    {
        /// <summary>Engine sound/emission type key (see EngineSound).</summary>
        public string Type;
        /// <summary>Particle rate and smoke richness the effect will use, both 0 to 1 as vanilla sends them (rate: RPM over
        /// 0.9 x max RPM; richness: fuel burn fraction). The smoke graph is only fed values in that range.</summary>
        public float Rate, Richness;
        /// <summary>Rate change per second (positive while the engine opens up).</summary>
        public float RateRise;
        /// <summary>Heat haze shown up close.</summary>
        public bool HeatHaze;
    }

    /// <summary>Emission look of an engine type: scales and floors on the vanilla values, then an optional hook.</summary>
    public sealed class EmissionProfile
    {
        /// <summary>Strength on the vanilla 0-1 value: 1 - (1 - x)^scale. Above 1 pushes toward the full-throttle plume, below
        /// 1 thins it, 0 clears it; the result never leaves 0-1. Floors are the least the value can be.</summary>
        public float RateScale = 1f, RateFloor, RichnessScale = 1f, RichnessFloor;
        /// <summary>Black puff on throttle-up: extra richness per unit of relative rate rise per second (rise / rate).</summary>
        public float ThrottlePuff;
        /// <summary>Seconds the puff takes to clear.</summary>
        public float PuffClear = 1f;
        /// <summary>How far a full puff pushes the rate toward 1, so the cloud grows as well as darkens.</summary>
        public float PuffRate;
        /// <summary>Heat haze at all near distances, not only the closest.</summary>
        public bool HeatHaze;
        /// <summary>Runs last each frame; may change anything in the emission.</summary>
        public Action<ExhaustEmission> Hook;
    }

    /// <summary>
    /// Engine-type hooks on the exhaust effect. The vanilla exhaust module (ExhaustEffects.Update) copies the
    /// engine's exhaust rate and fuel-burn richness into its output each frame; a postfix reshapes them by the
    /// engine's type key (EngineSound keys, with the same shorter-key fallback). The effect's heat-haze toggle is
    /// forced on for types that ask for it. Types with no profile keep the vanilla smoke.
    /// </summary>
    internal static class EngineEmission
    {
        private static readonly Dictionary<string, EmissionProfile> profiles = new(StringComparer.OrdinalIgnoreCase);

        internal static void Register(string key, EmissionProfile p)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (p == null) profiles.Remove(key); else profiles[key] = p;
            resolved.Clear();
        }

        private static readonly Dictionary<string, EmissionProfile> resolved = new(StringComparer.OrdinalIgnoreCase);

        private static EmissionProfile Resolve(string key)
        {
            if (resolved.TryGetValue(key, out var r)) return r;
            EmissionProfile found = null;
            for (string k = key; !string.IsNullOrEmpty(k); k = k.Contains('/') ? k.Substring(0, k.LastIndexOf('/')) : null)
                if (profiles.TryGetValue(k, out found)) break;
            resolved[key] = found;
            return found;
        }

        internal static void RegisterDefaults()
        {
            // Gasoline four-stroke is the vanilla smoke; every other type is set well apart from it.
            Register("piston/high-octane", new EmissionProfile { RateScale = 0.8f, RichnessScale = 0.45f });
            Register("piston/diesel", new EmissionProfile { RateScale = 2.5f, RichnessScale = 3f, RichnessFloor = 0.55f, ThrottlePuff = 4f, PuffClear = 3f, PuffRate = 0.8f });
            Register("piston/gasoline/two-stroke", new EmissionProfile { RateScale = 2.1f, RichnessScale = 1.7f, RichnessFloor = 0.55f });
            Register("piston/high-octane/two-stroke", new EmissionProfile { RateScale = 1.9f, RichnessScale = 1.4f, RichnessFloor = 0.45f });
            Register("piston/diesel/two-stroke", new EmissionProfile { RateScale = 3f, RichnessScale = 3.5f, RichnessFloor = 0.65f, ThrottlePuff = 4.5f, PuffClear = 3.2f, PuffRate = 0.9f });
            Register("turbine", new EmissionProfile { RateScale = 0.45f, RichnessScale = 0f, HeatHaze = true });
        }

        // ExhaustEffects: rigidbody 0x20, output (ExhaustOutputInfo) 0x28, producer (EngineBehaviour) 0x30.
        // ExhaustOutputInfo: Rate 0x10, Speed 0x14, Richness 0x18, LOD 0x1C.
        private const int ModOutput = 0x28, ModProducer = 0x30, OutRate = 0x10, OutRichness = 0x18;

        private sealed class State { public float LastRate, Puff, LastTime = -1f, LastLog = -10f; public string Key; public EmissionProfile Profile; }

        private static readonly Dictionary<IntPtr, State> states = new();          // output -> state
        private static readonly ExhaustEmission scratch = new();

        [HarmonyPatch(typeof(ExhaustEffects), nameof(ExhaustEffects.Update))]
        internal static class UpdatePatch
        {
            private static void Postfix(ExhaustEffects __instance)
            {
                try
                {
                    IntPtr output = Raw.P(__instance.Pointer, ModOutput);
                    if (output == IntPtr.Zero) return;
                    if (!states.TryGetValue(output, out var st))
                    {
                        string key = EngineSound.TypeOfBehaviour(Raw.P(__instance.Pointer, ModProducer));
                        if (key == null) return;
                        if (states.Count > 1024) states.Clear();
                        st = new State { Key = key, Profile = Resolve(key) };
                        states[output] = st;
                    }
                    var p = st.Profile;
                    if (p == null) return;

                    float now = Time.time, rate = Raw.F(output, OutRate), richness = Raw.F(output, OutRichness);
                    float dt = st.LastTime < 0f ? 0f : now - st.LastTime;
                    float rise = dt > 1e-4f ? (rate - st.LastRate) / dt : 0f;
                    st.LastRate = rate; st.LastTime = now;
                    if (p.ThrottlePuff > 0f)
                    {
                        if (dt > 0f) st.Puff *= Mathf.Exp(-dt / Mathf.Max(0.05f, p.PuffClear));
                        float rel = rise / Mathf.Max(rate, 1e-3f);
                        if (rel > 0.3f) st.Puff = Mathf.Max(st.Puff, Mathf.Clamp01(rel * p.ThrottlePuff * 0.1f));   // above rate jitter
                    }

                    var e = scratch;
                    e.Type = st.Key;
                    float r1 = Mathf.Max(Boost(rate, p.RateScale), p.RateFloor);
                    e.Rate = r1 + (1f - r1) * Mathf.Clamp01(st.Puff * p.PuffRate);
                    e.Richness = Mathf.Clamp01(Mathf.Max(Boost(richness, p.RichnessScale), p.RichnessFloor) + st.Puff);
                    e.RateRise = rise;
                    e.HeatHaze = p.HeatHaze;
                    if (p.Hook != null)
                        try { p.Hook(e); } catch (Exception x) { Plugin.Logger.LogError($"Emission hook '{st.Key}' failed: {x.Message}"); }
                    if (now - st.LastLog > 2f) { st.LastLog = now; Plugin.Verb($"Exhaust {st.Key}: rate {rate:0.00} -> {Mathf.Clamp01(e.Rate):0.00}, richness {richness:0.00} -> {Mathf.Clamp01(e.Richness):0.00}, puff {st.Puff:0.00}."); }
                    Raw.F(output, OutRate, Mathf.Clamp01(e.Rate));
                    Raw.F(output, OutRichness, Mathf.Clamp01(e.Richness));
                    if (e.HeatHaze) haze.Add(output); else haze.Remove(output);
                }
                catch (Exception x) { Plugin.Logger.LogError($"Engine emission failed: {x.Message}"); }
            }
        }

        /// <summary>1 - (1 - x)^s on a 0-1 value: s above 1 raises it toward 1, below 1 lowers it, 0 gives 0.</summary>
        private static float Boost(float x, float s) => s <= 0f ? 0f : 1f - Mathf.Pow(1f - Mathf.Clamp01(x), s);

        private static readonly HashSet<IntPtr> haze = new();
        private static readonly Dictionary<string, int> propIds = new();

        [HarmonyPatch(typeof(ExhaustEffect), nameof(ExhaustEffect.EffectUpdate))]
        internal static class EffectPatch
        {
            private static void Postfix(ExhaustEffect __instance)
            {
                if (haze.Count == 0) return;
                try
                {
                    var info = __instance.info;
                    if (info == null || !haze.Contains(info.Pointer) || info.LOD > 1) return;
                    var vfx = __instance.visualEffect;
                    string name = __instance.distortionTogglePropertyReference;
                    if (vfx == null || string.IsNullOrEmpty(name)) return;
                    if (!propIds.TryGetValue(name, out int id)) propIds[name] = id = Shader.PropertyToID(name);
                    vfx.SetBool(id, true);
                }
                catch (Exception x) { Plugin.Logger.LogError($"Exhaust haze failed: {x.Message}"); }
            }
        }

        internal static void Prune()
        {
            if (haze.Count > 1024) haze.Clear();
        }
    }
}
