using System;
using System.Collections.Generic;
using Sprocket.Vehicles.Weapons;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace AmmoOverhaul
{
    /// <summary>
    /// Parallax impact marks: decals whose shader (Sprocket/ParallaxDecal, HDRP's decal shader with a parallax
    /// occlusion march) shows holes, craters and gouges with depth while staying flat. Materials come from the
    /// parallaxmarks bundle (UnityAssets, MarkMaker). Penetrations get one when "Shell penetrations" is Parallax marks;
    /// stopped shells and ricochets get one unless it is Game default. Each replaces the vanilla mark of its hit.
    /// </summary>
    internal static class ParallaxMarks
    {
        private const int MaxMarks = 300;

        private static readonly Dictionary<string, Material> mats = new();
        private static bool loadTried, loadedOk;
        private static DecalProjector template;
        private static readonly List<GameObject> live = new();
        private struct Recent { public Vector3 Pos; public float Time, Radius; }
        private static readonly List<Recent> recent = new();
        private static readonly System.Random rng = new();

        /// <summary>Marks the designer's penetration replay made: taken away when it ends or restarts.</summary>
        private static readonly List<GameObject> replayMarks = new();

        internal static void ReplayClear()
        {
            foreach (var g in replayMarks) if (g != null) UnityEngine.Object.Destroy(g);
            replayMarks.Clear();
        }

        internal static void Install() => ShellEffects.EventRaised += OnEvent;

        private static readonly string[] Names =
        {
            "kinetic_pen", "sub_pen", "apfsds_pen", "heat_pen", "he_pen", "kinetic_stop", "heat_stop", "he_stop", "gouge",
            "ring_kinetic", "ring_sub", "ring_rod", "ring_heat", "ring_he",
        };

        private static bool Load()
        {
            if (loadTried) return loadedOk;
            loadTried = true;
            foreach (var n in Names)
            {
                var m = Bundles.Load<Material>("parallaxmarks", n + ".mat");
                if (m != null) mats[n] = m;
            }
            loadedOk = mats.Count > 0;
            try
            {
                foreach (var m in Resources.FindObjectsOfTypeAll<ProjectileImpactMark>())
                    if (m != null && m.decalProjector != null) { template = m.decalProjector; break; }
            }
            catch { }
            Plugin.Logger.LogInfo($"Parallax marks loaded: {mats.Count} of {Names.Length}{(mats.TryGetValue("gouge", out var g) && g.shader != null ? $", shader {g.shader.name} supported {g.shader.isSupported}" : "")}.");
            return loadedOk;
        }

        private static string Family(string label) => (label ?? "").ToUpperInvariant() switch
        {
            "APCR" or "APDS" => "sub",
            "APFSDS" => "rod",
            "HEAT" or "HEAT-FS" => "heat",
            "HE" => "he",
            _ => "kinetic",
        };

        internal static void OnEvent(ShellEventInfo info)
        {
            var style = PenetrationHoles.HoleStyle?.Value ?? PenetrationHoles.Style.RealHoles;
            ModuleOverhaulLink.EraDiag("mark", info, $"style {style}");
            if (style == PenetrationHoles.Style.Vanilla) return;
            if (info.Parent == null) return;
            bool pen = info.Event == ShellEvent.Penetration;
            if (pen && style != PenetrationHoles.Style.Parallax) return;
            if (!pen && info.Event != ShellEvent.NonPenetration && info.Event != ShellEvent.Ricochet && info.Event != ShellEvent.EdgeGlance) return;
            try
            {
                if (!Load()) return;
                string fam = Family(info.AmmoType);
                float cal = Math.Max(5f, info.CalibreMm) / 1000f;
                string name; float half; bool along = false;
                if (pen)
                {
                    (name, half) = PenOf(info.AmmoType, info.CalibreMm, info.PenetratorMm);
                }
                else if (info.Event == ShellEvent.NonPenetration)
                {
                    float pm = Math.Max(2f, info.PenetratorMm > 0f ? info.PenetratorMm : info.CalibreMm) / 1000f;
                    (name, half) = fam switch
                    {
                        "heat" => ("heat_stop", cal * 0.9f),
                        "he" => ("he_stop", cal * 1.2f),
                        _ => ("kinetic_stop", pm * 0.55f / 0.42f),
                    };
                }
                else { name = "gouge"; half = Math.Max(2f, info.PenetratorMm > 0f ? info.PenetratorMm : info.CalibreMm) / 1000f * 1.6f; along = true; }
                if (!mats.TryGetValue(name, out var mat)) return;

                // one mark per hit (the game can raise several events for one strike)
                float now = Time.time;
                recent.RemoveAll(r => now - r.Time > 0.3f);
                foreach (var r in recent) if ((r.Pos - info.Position).sqrMagnitude < r.Radius * r.Radius) return;
                recent.Add(new Recent { Pos = info.Position, Time = now, Radius = half });

                Vector3 d = info.Velocity.sqrMagnitude > 1e-4f ? info.Velocity.normalized : -info.Normal.normalized;
                var parent = info.Parent.gameObject.activeInHierarchy ? info.Parent : info.Parent.root;   // never under a hidden object
                Place(mat, half, info.Position, info.Normal, d, along, parent);
                ModuleOverhaulLink.EraDiag("mark", info, $"placed '{name}' {half * 2000f:0} mm");
            }
            catch (Exception e) { Plugin.Verb($"Parallax mark failed: {e.Message}"); }
        }

        /// <summary>The scorch an ERA tile leaves on the plate it sat on (its base face, <paramref name="up"/> out of the plate):
        /// shallow, so it marks the plate and the foot of the spent tile, not the rest of it.</summary>
        internal static void EraScorch(Vector3 at, Vector3 up, Vector3 size, Transform parent)
        {
            try
            {
                if (!Load() || parent == null || !mats.TryGetValue("he_stop", out var mat)) return;
                Place(mat, (size.x + size.z) * 0.45f, at, up, -up, false, parent, 0.012f, 0.03f, false);
            }
            catch (Exception e) { Plugin.Verb($"ERA scorch failed: {e.Message}"); }
        }

        private static (string, float) PenOf(string ammo, float calibreMm, float penetratorMm)
        {
            var shape = PenetrationHoles.ShapeOf(ammo, calibreMm, penetratorMm);
            return Family(ammo) switch
            {
                "sub" => ("sub_pen", shape.Entry / 0.24f),
                "rod" => ("apfsds_pen", shape.Entry / 0.45f),
                "heat" => ("heat_pen", shape.Entry / 0.3f),
                "he" => ("he_pen", shape.Entry / 0.42f),
                _ => ("kinetic_pen", shape.Entry / 0.36f),
            };
        }

        // Parallax holes standing in for a real one: shown only while the cut renderer is not drawn (the game shows a
        // lower level of detail, which is never cut), or always when nothing could be cut.
        private static readonly List<(GameObject Go, Renderer Cut)> standIns = new();

        /// <summary>A parallax penetration hole on one face of a plate, for Real holes: <paramref name="cut"/> is the renderer
        /// that has the real hole (the mark hides while it is drawn), or null when nothing was cut.</summary>
        internal static void PenMark(string ammo, float calibreMm, float penetratorMm, Vector3 at, Vector3 outOfFace, Vector3 dir, Transform parent, Renderer cut)
        {
            try
            {
                if (!Load() || parent == null) return;
                var (name, half) = PenOf(ammo, calibreMm, penetratorMm);
                if (!mats.TryGetValue(name, out var mat)) return;
                var go = Place(mat, half, at, outOfFace, dir, false, parent);
                if (cut != null) { standIns.Add((go, cut)); go.SetActive(!cut.enabled); }
            }
            catch (Exception e) { Plugin.Verb($"Parallax stand-in hole failed: {e.Message}"); }
        }

        /// <summary>The marked surround of a real (cut) hole, on the face the shell went in or came out of. False when
        /// the parallax marks are not loaded (the caller falls back to its flat decal).</summary>
        private const float RingScale = 1.0f;

        internal static bool HoleRing(string ammoType, PenetrationHoles.Shape shape, Vector3 at, Vector3 outOfFace, Vector3 dir, Transform parent, bool exitFace = false)
        {
            try
            {
                if (!Load()) return false;
                var (name, share) = Family(ammoType) switch
                {
                    "sub" => ("ring_sub", 0.2f),
                    "rod" => ("ring_rod", 0.19f),
                    "heat" => ("ring_heat", 0.11f),
                    "he" => ("ring_he", 0.35f),
                    _ => ("ring_kinetic", 0.27f),
                };
                if (!mats.TryGetValue(name, out var mat)) return false;
                // The mark's blank centre (a plain circle, 0.9 of its marked edge: MarkMaker.HoleCut) sits 1.5 mm inside the cut hole,
                // so the marking runs right up to the hole and over the raised lip; its torn edge lands just past the hole.
                float edge = exitFace ? Math.Max(shape.Exit, 0.004f) : Math.Max(shape.Entry, 0.004f);
                Place(mat, (edge - 0.0015f) / (share * 0.9f) * RingScale, at, outOfFace, dir, false, parent);
                return true;
            }
            catch (Exception e) { Plugin.Verb($"Hole ring failed: {e.Message}"); return false; }
        }

        private static GameObject Place(Material mat, float half, Vector3 at, Vector3 normal, Vector3 d, bool along, Transform parent,
                                        float front = 0.04f, float back = 0.05f, bool hideVanilla = true)
        {
            {
                Vector3 n = normal.sqrMagnitude > 1e-8f ? normal.normalized : -d;   // out of the face
                if (Vector3.Dot(n, d) > 0f) n = -n;
                Vector3 f = -n;
                Vector3 t = Vector3.ProjectOnPlane(d, n);
                if (!along || t.sqrMagnitude < 1e-4f)
                    t = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, n) * Vector3.ProjectOnPlane(Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward, n);
                t.Normalize();
                Vector3 up = Vector3.Cross(f, t);          // so the decal's x (the mark's length) runs along t

                var go = new GameObject("AO_ParallaxMark") { hideFlags = HideFlags.DontSave };
                go.SetActive(false);   // shown once the projector has its material (no null-material warning per mark)
                go.transform.SetParent(parent, true);
                go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(f, up));
                var proj = go.AddComponent<DecalProjector>();
                proj.material = mat;
                // by default 4 cm in front, 5 cm behind: just the face, never what is behind the plate
                proj.size = new Vector3(half * 2f, half * 2f, front + back);
                proj.pivot = new Vector3(0f, 0f, (back - front) * 0.5f);
                if (template != null)
                {
                    try { proj.decalLayerMask = template.decalLayerMask; } catch { }
                    try { proj.drawDistance = template.drawDistance; proj.fadeScale = template.fadeScale; } catch { }
                }
                proj.startAngleFade = 60f; proj.endAngleFade = 80f;   // keep off faces turned away from the hit
                go.SetActive(true);
                live.Add(go);
                if (PenetrationHoles.ReplayMode) replayMarks.Add(go);
                while (live.Count > MaxMarks) { if (live[0] != null) UnityEngine.Object.Destroy(live[0]); live.RemoveAt(0); }
                if (hideVanilla && !PenetrationHoles.ReplayMode) ShellEffectsAccess.HideVanillaMark();
                return go;
            }
        }

        /// <summary>Drops marks whose vehicle is gone.</summary>
        internal static void Tick()
        {
            for (int i = standIns.Count - 1; i >= 0; i--)
            {
                var (go, cut) = standIns[i];
                if (go == null) { standIns.RemoveAt(i); continue; }
                bool show = cut == null || !cut.enabled || !cut.gameObject.activeInHierarchy;
                if (go.activeSelf != show) go.SetActive(show);
            }
            if (live.Count == 0 || Time.frameCount % 120 != 0) return;
            live.RemoveAll(g => g == null);
        }
    }
}
