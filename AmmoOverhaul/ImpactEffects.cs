using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using ImpactFxShared;
using UnityEngine;
using UnityEngine.VFX;

namespace AmmoOverhaul
{
    /// <summary>
    /// Sparks, flashes and dust per shell type and outcome, on top of the vanilla effects. The effects are VFX Graph
    /// assets in the impactfx bundle (built in ..\UnityAssets, embedded); the recipes and the player are
    /// ImpactFxShared.cs, the same code the Unity preview runs.
    /// </summary>
    internal static class ImpactEffects
    {
        internal static ConfigEntry<bool> Enabled, Lights;

        private static VisualEffectAsset sparks, smoke;
        private static bool loadTried;
        private static readonly List<Emitter> live = new();
        private const int MaxEmitters = 160, MaxLights = 8;

        internal static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("Impact effects", "Shell impact effects", true, "");
            Lights = cfg.Bind("Impact effects", "Impact flash lights", true, "");
        }

        internal static void Install()
        {
            ShellEffects.EventRaised += OnEvent;
            // Ours replace the game's particles on armour (not on terrain: the vanilla dirt stays). Kept on if loading failed.
            ShellEffects.AddSuppression((_, evt) =>
                Enabled != null && Enabled.Value && !(loadTried && sparks == null && smoke == null) &&
                evt != ShellEvent.EnvironmentImpact ? VanillaEffectParts.Visual : VanillaEffectParts.None);
        }

        private static bool Load()
        {
            if (sparks != null && smoke != null) return true;
            if (loadTried) return false;
            loadTried = true;
            try
            {
                sparks = Bundles.Load<VisualEffectAsset>("impactfx", "Sparks.vfx"); smoke = Bundles.Load<VisualEffectAsset>("impactfx", "Smoke.vfx");
                Plugin.Logger.LogInfo($"Impact effects loaded (sparks {sparks != null}, smoke {smoke != null}).");
                return sparks != null || smoke != null;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Impact effects failed to load: {e.Message}"); return false; }
        }

        private static Outcome? OutcomeOf(ShellEvent e) => e switch
        {
            ShellEvent.Penetration => Outcome.Penetration,
            ShellEvent.NonPenetration => Outcome.Stopped,
            ShellEvent.Ricochet or ShellEvent.EdgeGlance => Outcome.Glance,
            ShellEvent.Explosion => Outcome.Burst,
            _ => null,   // ArmourHit comes with one of the above; terrain keeps the vanilla dirt
        };

        internal static void OnEvent(ShellEventInfo info)
        {
            ModuleOverhaulLink.Hook();
            if (Enabled == null || !Enabled.Value) return;
            var outcome = OutcomeOf(info.Event);
            if (outcome == null) return;
            try
            {
                var recipe = Recipes.Of(Recipes.FamilyOf(info.AmmoType), outcome.Value);
                ModuleOverhaulLink.EraDiag("impact effect", info, $"recipe {(recipe != null ? "found" : "none")}, loaded {Load()}");
                if (recipe == null || !Load()) return;

                Vector3 d = info.Velocity.sqrMagnitude > 1e-4f ? info.Velocity.normalized : -info.Normal.normalized;
                if (d.sqrMagnitude < 0.5f) d = Vector3.down;
                Vector3 n = info.Normal.sqrMagnitude > 1e-8f ? info.Normal.normalized : -d;   // out of the face, towards the shooter
                if (Vector3.Dot(n, d) > 0f) n = -n;
                float now = Time.time, thickness = 0.04f;
                if (PenetrationHoles.LastHole is { } h && now - h.Time < 0.05f && (h.Hole.Entry - info.Position).sqrMagnitude < 0.25f)
                    thickness = Math.Max(0.005f, Vector3.Dot(h.Hole.Exit - info.Position, d));
                float mm = info.PenetratorMm > 0f ? Math.Max(info.PenetratorMm, info.CalibreMm * 0.5f) : info.CalibreMm;
                var hit = new Hit { Point = info.Position, Normal = n, Dir = d, Thickness = thickness, Scale = Math.Max(5f, mm) / 75f };

                int lights = 0;
                foreach (var e in live) if (e.Light != null && e.Light.enabled) lights++;
                var made = Player.Play(recipe, hit, sparks, smoke, null, now, Lights.Value && lights < MaxLights);
                ModuleOverhaulLink.EraDiag("impact effect", info, $"{made.Count} emitter(s) at {hit.Point.x:0.000},{hit.Point.y:0.000},{hit.Point.z:0.000}, dir {d}, normal {n}");
                live.AddRange(made);
                if (checks < 6) foreach (var m in made) if (m.Vfx != null && checks < 6) { checks++; watch.Add((m, now)); }
                while (live.Count > MaxEmitters) { live[0].Dispose(); live.RemoveAt(0); }
            }
            catch (Exception e) { Plugin.Verb($"Impact effect failed: {e.Message}"); }
        }

        private static int checks;
        private static readonly List<(Emitter, float)> watch = new();

        internal static void Tick()
        {
            for (int i = watch.Count - 1; i >= 0; i--)
            {
                var (m, at) = watch[i];
                if (Time.time - at < 0.12f) continue;
                watch.RemoveAt(i);
                try
                {
                    var v = m.Vfx;
                    if (v == null) { Plugin.Logger.LogInfo("Impact effect check: gone before the check."); continue; }
                    var cam = Camera.main;
                    var r = m.Go.GetComponent<Renderer>();
                    string game = "none found";
                    foreach (var o in UnityEngine.Object.FindObjectsOfType<VisualEffect>())
                        if (o != null && !o.name.StartsWith("AO ") && o.visualEffectAsset != null)
                        { game = $"'{o.visualEffectAsset.name}' alive {o.aliveParticleCount} awake {o.HasAnySystemAwake()}"; break; }
                    Plugin.Logger.LogInfo($"Impact effect check: game effect for comparison: {game}; ours awake {v.HasAnySystemAwake()}, pause {v.pause}, play rate {v.playRate}, initial event {v.initialEventName}.");
                    Plugin.Logger.LogInfo($"Impact effect check: '{m.Go.name}' alive particles {v.aliveParticleCount}, culled {v.culled}, enabled {v.enabled}, " +
                        $"asset {(v.visualEffectAsset != null ? v.visualEffectAsset.name : "none")}, has Spawn Rate {v.HasFloat(Player.SpawnRate)}, has Burst {v.HasVector2("Burst Count Min/Max")}, " +
                        $"renderer {(r != null ? $"{r.enabled} layer {m.Go.layer} visible {r.isVisible}" : "none")}, camera {(cam != null ? $"{cam.name} at {Vector3.Distance(cam.transform.position, m.Go.transform.position):0} m, sees layer {((cam.cullingMask >> m.Go.layer) & 1) == 1}" : "none")}.");
                }
                catch (Exception e) { Plugin.Logger.LogInfo($"Impact effect check failed: {e.Message}"); }
            }
            if (live.Count == 0) return;
            float now = Time.time;
            for (int i = live.Count - 1; i >= 0; i--)
            {
                bool keep;
                try { keep = live[i].Update(now); } catch { keep = false; }
                if (!keep) { live[i].Dispose(); live.RemoveAt(i); }
            }
        }
    }
}
