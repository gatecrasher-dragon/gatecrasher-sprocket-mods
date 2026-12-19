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
        /// <summary>Particle rate and smoke richness (0 clean, 1 thick black) the effect will use.</summary>
        public float Rate, Richness;
        /// <summary>Rate change per second (positive while the engine opens up).</summary>
        public float RateRise;
        /// <summary>Heat haze shown up close.</summary>
        public bool HeatHaze;
    }

    /// <summary>Emission look of an engine type: scales and floors on the vanilla values, then an optional hook.</summary>
    public sealed class EmissionProfile
    {
        public float RateScale = 1f, RateFloor, RichnessScale = 1f, RichnessFloor;
        /// <summary>Extra richness per unit of rate rise per second (a diesel's black puff on throttle-up).</summary>
        public float ThrottlePuff;
        /// <summary>Seconds the puff takes to clear.</summary>
        public float PuffClear = 1f;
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
            Register("piston/diesel", new EmissionProfile { RateScale = 1.3f, RichnessScale = 2.2f, RichnessFloor = 0.3f, ThrottlePuff = 1.6f, PuffClear = 2.2f });
            Register("piston/gasoline/two-stroke", new EmissionProfile { RateScale = 2.1f, RichnessScale = 1.7f, RichnessFloor = 0.55f });
            Register("piston/high-octane/two-stroke", new EmissionProfile { RateScale = 1.9f, RichnessScale = 1.4f, RichnessFloor = 0.45f });
            Register("piston/diesel/two-stroke", new EmissionProfile { RateScale = 1.9f, RichnessScale = 2.6f, RichnessFloor = 0.5f, ThrottlePuff = 2f, PuffClear = 2.5f });
            Register("turbine", new EmissionProfile { RateScale = 0.45f, RichnessScale = 0f, HeatHaze = true });
        }

        // ExhaustEffects: rigidbody 0x20, output (ExhaustOutputInfo) 0x28, producer (EngineBehaviour) 0x30.
        // ExhaustOutputInfo: Rate 0x10, Speed 0x14, Richness 0x18, LOD 0x1C.
        private const int ModOutput = 0x28, ModProducer = 0x30, OutRate = 0x10, OutRichness = 0x18;

        private sealed class State { public float LastRate, Puff, LastTime = -1f; public string Key; public EmissionProfile Profile; }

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
                        if (rise > 0f) st.Puff = Mathf.Max(st.Puff, Mathf.Clamp01(rise * p.ThrottlePuff * 0.1f));
                    }

                    var e = scratch;
                    e.Type = st.Key;
                    e.Rate = Mathf.Max(rate * p.RateScale, p.RateFloor);
                    e.Richness = Mathf.Clamp01(Mathf.Max(richness * p.RichnessScale, p.RichnessFloor) + st.Puff);
                    e.RateRise = rise;
                    e.HeatHaze = p.HeatHaze;
                    if (p.Hook != null)
                        try { p.Hook(e); } catch (Exception x) { Plugin.Logger.LogError($"Emission hook '{st.Key}' failed: {x.Message}"); }
                    Raw.F(output, OutRate, Mathf.Max(0f, e.Rate));
                    Raw.F(output, OutRichness, Mathf.Clamp01(e.Richness));
                    if (e.HeatHaze) haze.Add(output); else haze.Remove(output);
                }
                catch (Exception x) { Plugin.Logger.LogError($"Engine emission failed: {x.Message}"); }
            }
        }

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
