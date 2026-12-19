using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.SettingConfiguration;
using Sprocket.UI;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Real shell penetrations (Options > Graphics): a penetration cuts a see-through hole in the rendered
    /// armour mesh. Visual only; the damage model is a separate structure and is never touched.
    ///
    /// The hole is a frustum along the shot (entry and exit radius from the shell type and penetrator size),
    /// bounded front and back by the plate's own faces along the shot line. Each triangle is cut against it
    /// (triangle minus a convex region = convex pieces); new vertices take every attribute by barycentric
    /// interpolation from the triangle they lie on, so surface shading is unchanged. Wherever a cut adds a
    /// vertex on an original edge, every other triangle on that edge gets the same vertex, so there are no
    /// T-junctions (cracks or sparkles) on complex structures. Normals are never recalculated. The hole wall
    /// follows each ring line from where it enters the mesh to where it leaves; a ring line that misses the
    /// mesh (hole over a plate edge) leaves that part of the wall open, as the plate's edge faces are notched.
    /// </summary>
    internal static class PenetrationHoles
    {
        internal enum Style { RealHoles, Parallax, Vanilla }
        internal static readonly string[] StyleNames = { "Real holes", "Parallax marks", "Game default" };
        internal static ConfigEntry<Style> HoleStyle;
        internal static bool Enabled => HoleStyle != null && HoleStyle.Value == Style.RealHoles;
        internal static ConfigEntry<int> MaxPerVehicle;

        internal static void Bind(ConfigFile cfg)
        {
            HoleStyle = cfg.Bind("Real penetrations", "Shell penetrations", Style.RealHoles, "");
            MaxPerVehicle = cfg.Bind("Real penetrations", "Holes per vehicle", 60, "After this many, penetrations only leave the usual mark.");
        }

        internal static void Install() => ShellEffects.EventRaised += OnEvent;

        // ---- hole shapes -------------------------------------------------------------------------------

        internal struct Shape
        {
            public float Entry, Exit;   // radius (m)
            public int Sides;
            public float Jitter;        // radius jitter (share), small sides only (keeps the ring convex)
            public float LipWidth, LipHeight;      // entry lip, shares of the entry radius
            public int Petals;                     // exit petals (0 none) ...
            public float PetalLength, PetalBelow;  // ... length (share of exit radius), only when thickness < this x hole diameter
            public string Decal;                   // decal look: kinetic, sub, rod, heat, he
        }

        /// <summary>Hole of a shell type. Full-calibre kinetic rounds share one shape whatever their filler or caps.</summary>
        internal static Shape ShapeOf(string type, float calibreMm, float penetratorMm)
        {
            float c = Math.Max(5f, calibreMm) / 1000f, p = Math.Max(2f, penetratorMm) / 1000f;
            switch ((type ?? "").ToUpperInvariant())
            {
                case "APCR":                     // the core goes through; the soft body breaks up on the face
                    return new Shape { Entry = 0.58f * p, Exit = 0.55f * p, Sides = 24, LipWidth = 0.28f, LipHeight = 0.06f, Petals = 4, PetalLength = 0.45f, PetalBelow = 0.5f, Decal = "sub" };
                case "APDS":
                    return new Shape { Entry = 0.62f * p, Exit = 0.56f * p, Sides = 24, LipWidth = 0.3f, LipHeight = 0.07f, Petals = 4, PetalLength = 0.45f, PetalBelow = 0.5f, Decal = "sub" };
                case "APFSDS":                   // a long rod erodes a crater wider than itself, narrowing inside
                    return new Shape { Entry = 0.85f * p, Exit = 0.6f * p, Sides = 24, LipWidth = 0.6f, LipHeight = 0.18f, Petals = 4, PetalLength = 0.5f, PetalBelow = 0.6f, Decal = "rod" };
                case "HEAT":
                case "HEAT-FS":                  // the jet: a cratered entry tapering to a narrow channel
                    return new Shape { Entry = 0.24f * c, Exit = 0.07f * c, Sides = 20, LipWidth = 0.8f, LipHeight = 0.1f, Decal = "heat" };
                case "HE":                       // a blast breach: wide, rough, little taper
                    return new Shape { Entry = 0.9f * c, Exit = 0.78f * c, Sides = 12, Jitter = 0.12f, LipWidth = 0.15f, LipHeight = 0.04f, Petals = 5, PetalLength = 0.8f, PetalBelow = 0.8f, Decal = "he" };
                default:                         // AP, APHE, APC, APC-HE, APCBC, APCBC-HE
                    return new Shape { Entry = 0.53f * c, Exit = 0.56f * c, Sides = 28, LipWidth = 0.35f, LipHeight = 0.08f, Petals = 4, PetalLength = 0.5f, PetalBelow = 0.5f, Decal = "kinetic" };
            }
        }

        // ---- events ------------------------------------------------------------------------------------

        /// <summary>The last hole cut and when (the impact effects put exit-side effects at its exit).</summary>
        internal static (Cutter.HoleInfo Hole, float Time)? LastHole;

        private struct Recent { public Vector3 Pos; public float Time, Radius; }
        private static readonly List<Recent> recent = new();
        private static readonly Dictionary<int, int> holesOf = new();          // vehicle root instance id -> holes
        private static readonly List<(MeshFilter filter, Mesh mesh)> owned = new();
        private static readonly HashSet<IntPtr> ownedMeshes = new();
        private static readonly System.Random rng = new();

        /// <summary>The designer's penetration replay is cutting: no part detaching, no hole effects, no per-vehicle cap, and
        /// every mesh copied is remembered so the replay can give the plates their own meshes back.</summary>
        internal static bool ReplayMode;
        private static readonly List<(MeshFilter Filter, Mesh Original, Mesh Copy)> replayOwned = new();

        /// <summary>The replay ended or restarted: the cut plates get their own meshes back.</summary>
        internal static void ReplayRestore()
        {
            if (replayOwned.Count == 0) return;
            foreach (var (f, orig, copy) in replayOwned)
            {
                try { if (f != null && copy != null && f.sharedMesh == copy) f.sharedMesh = orig; } catch { }
                if (copy == null) continue;
                ownedMeshes.Remove(copy.Pointer);
                owned.RemoveAll(o => o.mesh == copy);
                UnityEngine.Object.Destroy(copy);
            }
            replayOwned.Clear();
        }

        internal static void OnEvent(ShellEventInfo info)
        {
            if (info.Event == ShellEvent.Penetration) ModuleOverhaulLink.EraDiag("hole", info, $"style {HoleStyle?.Value}, root '{(info.Parent != null ? info.Parent.root.name : "none")}'");
            if (info.Event != ShellEvent.Penetration || HoleStyle == null || HoleStyle.Value == Style.Vanilla) return;
            try
            {
                var root = info.Parent != null ? info.Parent.root : null;
                if (root == null) return;
                if (!Enabled)
                {
                    // Parallax marks: the entry mark is ParallaxMarks' own; the further plates are marked from here.
                    lastEntry = (root, info.AmmoType, info.CalibreMm, info.PenetratorMm, Time.time, info.Position);
                    return;
                }
                var shape = ShapeOf(info.AmmoType, info.CalibreMm, info.PenetratorMm);
                float now = Time.time;
                recent.RemoveAll(r => now - r.Time > 0.3f);
                foreach (var r in recent)
                    if ((r.Pos - info.Position).sqrMagnitude < r.Radius * r.Radius) return;
                recent.Add(new Recent { Pos = info.Position, Time = now, Radius = Math.Max(shape.Entry, 0.01f) });

                int id = root.GetInstanceID();
                holesOf.TryGetValue(id, out int n);
                if (!ReplayMode && n >= MaxPerVehicle.Value) return;

                Vector3 d = info.Velocity.sqrMagnitude > 1e-4f ? info.Velocity.normalized
                          : info.Normal.sqrMagnitude > 1e-6f ? -info.Normal.normalized : Vector3.zero;
                if (d == Vector3.zero) return;

                lastEntry = (root, info.AmmoType, info.CalibreMm, info.PenetratorMm, now, info.Position);   // further plates are cut even if this one is not
                var fails = new System.Text.StringBuilder();
                Prune();
                bool any = false;
                Cutter.HoleInfo first = default;
                MeshRenderer firstRenderer = null;
                float spin = (float)rng.NextDouble() * Mathf.PI * 2f;              // one shape for every LOD
                var renderers = root.GetComponentsInChildren<MeshRenderer>(false);
                float reach = Math.Max(shape.Entry, shape.Exit) * (1f + shape.LipWidth) + 0.05f;
                foreach (var mr in renderers)
                {
                    var mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                    if (mf == null || !Near(mr, mf, info.Position, reach) || IsEraLook(mr)) continue;
                    try
                    {
                        bool cutOk; Cutter.HoleInfo hole;
                        using (Hitch.Time($"hole cut {mr.name}")) cutOk = Cutter.Cut(mf, info.Position, d, shape, spin, out hole);
                        if (!cutOk) { if (fails.Length < 600) fails.Append($" {mr.name} '{mf.sharedMesh?.name}': {Cutter.Fail};"); continue; }
                        if (!any) { first = hole; firstRenderer = mr; }
                        any = true;
                    }
                    catch (Exception e) { Plugin.Verb($"Penetration hole failed on {mr.name}: {e.Message}"); }
                }
                if (reported < 4) { reported++; Report(root, info.Position, reach); }
                ModuleOverhaulLink.EraDiag("hole", info, any ? $"cut, first in '{firstRenderer?.name}'" : $"nothing cut:{fails}");
                if (!any) { Plugin.Verb($"Real hole: nothing cut ({renderers.Length} renderers on {root.name}, none readable within {reach:0.00} m).{fails}");
                    ParallaxMarks.PenMark(info.AmmoType, info.CalibreMm, info.PenetratorMm, info.Position, info.Normal, d, info.Parent, null);
                    return; }
                if (!ReplayMode) holesOf[id] = n + 1;
                Plugin.Verb($"Real hole: {info.AmmoType} {shape.Entry * 2000f:0} mm in {first.Thickness * 1000f:0} mm plate on {root.name} ({n + 1} on this vehicle).");
                LastHole = (first, now);
                if (shadingReported < 10) { shadingReported++; ReportShading(firstRenderer, root); DumpHole(firstRenderer, first.Entry, reach * 1.5f, shadingReported); }
                lastEntry = (root, info.AmmoType, info.CalibreMm, info.PenetratorMm, now, info.Position);
                if (!ReplayMode) try { PartDestruction.OnHole(root, first, shape, d, info); }
                catch (Exception e) { Plugin.Verb($"Detaching parts failed: {e.Message}"); }
                if (ReplayMode) { if (ParallaxMarks.HoleRing(info.AmmoType, shape, first.Entry, first.Normal, d, firstRenderer.transform)) ParallaxMarks.HoleRing(info.AmmoType, shape, first.Exit, -first.Normal, -d, firstRenderer.transform, true); }   // the marked surround only (no debris)
                else try { HoleEffects.OnHole(info, shape, first, d, firstRenderer, root); }
                catch (Exception e) { Plugin.Verb($"Penetration hole effects failed: {e.Message}"); }
                ParallaxMarks.PenMark(info.AmmoType, info.CalibreMm, info.PenetratorMm, first.Entry, first.Normal, d, firstRenderer.transform, firstRenderer);
                ParallaxMarks.PenMark(info.AmmoType, info.CalibreMm, info.PenetratorMm, first.Exit, -first.Normal, -d, firstRenderer.transform, firstRenderer);
            }
            catch (Exception e) { Plugin.Verb($"Penetration hole failed: {e.Message}"); }
        }

        private static int reported;
        private static int shadingReported;

        /// <summary>Writes the triangles around a hole (positions, normals, tangents, one group per submesh) to
        /// BepInEx\cache\AmmoOverhaul\holes as OBJ, to see how the cut is shaded (diagnostic).</summary>
        private static void DumpHole(MeshRenderer mr, Vector3 centre, float radius, int k)
        {
            try
            {
                var mesh = mr.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || !mesh.isReadable) return;
                var tf = mr.transform;
                Vector3 c = tf.InverseTransformPoint(centre);
                float r = radius / Math.Max(1e-4f, tf.lossyScale.x);
                var pos = mesh.vertices; var nrm = mesh.normals; var tan = mesh.tangents;
                var sb = new System.Text.StringBuilder($"# hole {k} on {tf.root.name} '{mr.name}', local centre {c.x:0.####} {c.y:0.####} {c.z:0.####}\n");
                var map = new Dictionary<int, int>();
                var faces = new System.Text.StringBuilder();
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    faces.Append($"g sub{s}\n");
                    var tris = mesh.GetTriangles(s);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        Vector3 m = (pos[tris[t]] + pos[tris[t + 1]] + pos[tris[t + 2]]) / 3f;
                        if ((m - c).sqrMagnitude > r * r) continue;
                        faces.Append('f');
                        for (int j = 0; j < 3; j++)
                        {
                            int v = tris[t + j];
                            if (!map.TryGetValue(v, out int o)) { o = map.Count + 1; map[v] = o; }
                            faces.Append($" {o}//{o}");
                        }
                        faces.Append('\n');
                    }
                }
                var order = new int[map.Count];
                foreach (var kv in map) order[kv.Value - 1] = kv.Key;
                foreach (int v in order)
                {
                    Vector3 p = pos[v] - c;
                    sb.Append($"v {p.x:0.######} {p.y:0.######} {p.z:0.######}\n");
                }
                foreach (int v in order)
                {
                    Vector3 n = nrm.Length == pos.Length ? nrm[v] : Vector3.zero;
                    sb.Append($"vn {n.x:0.####} {n.y:0.####} {n.z:0.####}\n");
                }
                if (tan.Length == pos.Length) foreach (int v in order) sb.Append($"# vt4 {tan[v].x:0.####} {tan[v].y:0.####} {tan[v].z:0.####} {tan[v].w:0}\n");
                sb.Append(faces);
                string dir = System.IO.Path.Combine(BepInEx.Paths.CachePath, "AmmoOverhaul", "holes");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, $"hole_{k}.obj");
                System.IO.File.WriteAllText(file, sb.ToString());
                Plugin.Logger.LogInfo($"Real hole mesh written: hole_{k}.obj ({map.Count} vertices).");
            }
            catch (Exception e) { Plugin.Logger.LogInfo($"Real hole mesh dump failed: {e.Message}"); }
        }

        /// <summary>How the cut plate is shaded (diagnostic): whether its mesh carries normals and what its material
        /// says, to find what the game's "edge smoothing" switches.</summary>
        private static void ReportShading(MeshRenderer mr, Transform root)
        {
            try
            {
                var mesh = mr.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || !mesh.isReadable) { Plugin.Logger.LogInfo($"Real hole shading on {root?.name}: mesh not readable."); return; }
                var pos = mesh.vertices; var nrm = mesh.normals; var tris = mesh.triangles;
                int curved = 0, faces = 0;
                // A vertex whose normal leans off its own triangle's face is smoothed; flat-shaded plates have none.
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    Vector3 g = Vector3.Cross(pos[tris[t + 1]] - pos[tris[t]], pos[tris[t + 2]] - pos[tris[t]]);
                    if (g.sqrMagnitude < 1e-12f || nrm.Length != pos.Length) continue;
                    g.Normalize();
                    for (int k = 0; k < 3; k++) { faces++; if (Vector3.Angle(g, nrm[tris[t + k]]) > 2f) curved++; }
                }
                Plugin.Logger.LogInfo($"Real hole shading on {root?.name} '{mr.name}': {pos.Length} vertices, {tris.Length / 3} triangles, normals {nrm.Length == pos.Length}, " +
                    $"tangents {mesh.tangents.Length == pos.Length}, colours {mesh.colors.Length == pos.Length}; {(faces > 0 ? 100f * curved / faces : 0f):0.#}% of corners smoothed (after the cut).");
            }
            catch (Exception e) { Plugin.Logger.LogInfo($"Real hole shading report failed: {e.Message}"); }
        }

        /// <summary>Only the most detailed level of a part is cut: the lower levels (LOD1 and down, the low-detail plate, the
        /// shadow proxies, merged meshes) show a parallax hole instead (ParallaxMarks.PenMark), switched on with them.</summary>
        private static bool TopDetail(Renderer r)
        {
            string n = r.name;
            if (n.Contains("LowDetail") || n.Contains("Shadow") || n.Contains("Combined")) return false;
            int i = n.IndexOf("LOD", StringComparison.Ordinal);
            return i < 0 || i + 3 >= n.Length || n[i + 3] == '0' || !char.IsDigit(n[i + 3]);
        }

        /// <summary>Whether a renderer's mesh is within reach of a point. Every level of detail is cut (the switched-off ones
        /// too, or the hole comes and goes as the game swaps them), so this goes by the mesh bounds: a switched-off
        /// renderer's own bounds are not kept up to date. Combined (merged) meshes cannot be read and are skipped.</summary>
        private static readonly Dictionary<IntPtr, bool> eraLook = new();

        /// <summary>An ERA tile's model (Module Overhaul's, on the tile's part): never cut. The tile swaps to its spent model on
        /// the same hit, and cutting its ~60k-vertex model stalled the game for most of a second.</summary>
        private static bool IsEraLook(MeshRenderer mr)
        {
            if (eraLook.TryGetValue(mr.Pointer, out bool known)) return known;
            bool era = false;
            try
            {
                // The tile's part (a radio underneath) is the model's parent, or a few levels up for the game's own LODs.
                var t = mr.transform.parent;
                for (int up = 0; up < 3 && t != null && !era; up++, t = t.parent)
                    foreach (var c in t.GetComponents<MonoBehaviour>())
                        if (c != null && ModuleOverhaulLink.EraBox(c, out _, out _, out _, out _, out _)) { era = true; break; }
            }
            catch { }
            if (eraLook.Count > 4096) eraLook.Clear();
            eraLook[mr.Pointer] = era;
            return era;
        }

        private static bool Near(MeshRenderer mr, MeshFilter mf, Vector3 at, float reach)
        {
            if (!TopDetail(mr)) return false;
            if (mr.enabled) return mr.bounds.SqrDistance(at) <= reach * reach;
            var mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable) return false;
            var b = mesh.bounds;
            var tf = mf.transform;
            Vector3 s = tf.lossyScale;
            float scale = Math.Max(Math.Abs(s.x), Math.Max(Math.Abs(s.y), Math.Abs(s.z)));
            float r = b.extents.magnitude * scale + reach;
            return (tf.TransformPoint(b.center) - at).sqrMagnitude <= r * r;
        }

        // ---- holes in plates after the first (the shell's path through the vehicle, from the penetration simulation) ----

        private static readonly List<(Vector3 Start, Vector3 End, float Time)> exitQueue = new();
        private static (Transform Root, string Ammo, float Calibre, float Penetrator, float Time, Vector3 Pos)? lastEntry;
        private static Vector3 firstPlateStart;   // where the simulation says the first plate starts (its own space), to check the frame

        /// <summary>Plates the shell went through after the first one; cut on the next tick, once the entry hole is known.</summary>
        internal static void QueueExits(List<(Vector3 Start, Vector3 End)> plates, Vector3 firstStart)
        {
            if (HoleStyle == null || HoleStyle.Value == Style.Vanilla) return;
            firstPlateStart = firstStart;
            foreach (var p in plates) exitQueue.Add((p.Start, p.End, Time.time));
            Plugin.Verb($"Real hole: {plates.Count} further plate(s) on the shell's path.");
        }

        internal static void Tick()
        {
            try { CutExits(); } catch (Exception e) { Plugin.Verb($"Exit holes failed: {e.Message}"); }
        }

        private static void CutExits()
        {
            if (exitQueue.Count == 0) return;
            float now = Time.time;
            if (lastEntry == null || now - lastEntry.Value.Time > 0.5f)
            {
                exitQueue.RemoveAll(q => now - q.Time > 0.5f);     // wait a moment for the entry hole
                return;
            }
            var e = lastEntry.Value;
            var items = exitQueue.ToArray();
            exitQueue.Clear();
            if (e.Root == null) return;
            var shape = ShapeOf(e.Ammo, e.Calibre, e.Penetrator);
            int id = e.Root.GetInstanceID();
            // The simulation's path is in the vehicle's own space (its root): the first plate's start lands on the entry hit.
            Plugin.Verb($"Real hole: path frame check: first plate starts {(e.Root.TransformPoint(firstPlateStart) - e.Pos).magnitude * 1000f:0} mm from the entry hit in vehicle space, {(firstPlateStart - e.Pos).magnitude * 1000f:0} mm as world.");
            bool local = (e.Root.TransformPoint(firstPlateStart) - e.Pos).sqrMagnitude <= (firstPlateStart - e.Pos).sqrMagnitude;
            foreach (var (rawStart, rawEnd, _) in items)
            {
                Vector3 start = local ? e.Root.TransformPoint(rawStart) : rawStart, end = local ? e.Root.TransformPoint(rawEnd) : rawEnd;
                Vector3 d = end - start;
                if (d.sqrMagnitude < 1e-8f) continue;
                d.Normalize();
                if (!Enabled)
                {
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, start, -d, d, e.Root, null);
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, end, d, -d, e.Root, null);
                    continue;
                }
                holesOf.TryGetValue(id, out int n);
                if (n >= MaxPerVehicle.Value) return;
                Prune();
                var fails = new System.Text.StringBuilder();
                bool any = false;
                Cutter.HoleInfo first = default;
                MeshRenderer firstRenderer = null;
                float spin = (float)rng.NextDouble() * Mathf.PI * 2f;
                float reach = Math.Max(shape.Entry, shape.Exit) * (1f + shape.LipWidth) + 0.05f;
                foreach (var mr in e.Root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    var mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                    if (mf == null || !Near(mr, mf, start, reach) || IsEraLook(mr)) continue;
                    try
                    {
                        if (!Cutter.Cut(mf, start, d, shape, spin, out var hole)) { fails.Append($" {mr.name}: {Cutter.Fail};"); continue; }
                        if (!any) { first = hole; firstRenderer = mr; }
                        any = true;
                    }
                    catch (Exception ex) { Plugin.Verb($"Exit hole failed on {mr.name}: {ex.Message}"); }
                }
                if (!any) { Plugin.Verb($"Real hole: further plate at {start} not cut:{(fails.Length > 0 ? fails.ToString() : " no mesh there")}");
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, start, -d, d, e.Root, null);
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, end, d, -d, e.Root, null);
                    continue; }
                holesOf[id] = n + 1;
                Plugin.Verb($"Real hole: {e.Ammo} through a further {first.Thickness * 1000f:0} mm plate on {e.Root.name}.");
                try
                {
                    if (ParallaxMarks.HoleRing(e.Ammo, shape, first.Entry, first.Normal, d, firstRenderer.transform))
                        ParallaxMarks.HoleRing(e.Ammo, shape, first.Exit, -first.Normal, -d, firstRenderer.transform, true);
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, first.Entry, first.Normal, d, firstRenderer.transform, firstRenderer);
                    ParallaxMarks.PenMark(e.Ammo, e.Calibre, e.Penetrator, first.Exit, -first.Normal, -d, firstRenderer.transform, firstRenderer);
                }
                catch { }
            }
        }

        /// <summary>Every renderer near a hole and how it draws: to find which one shows the plate (diagnostic, first holes only).</summary>
        private static void Report(Transform root, Vector3 at, float reach)
        {
            try
            {
                var sb = new System.Text.StringBuilder($"Real hole renderers near the hit on {root.name}:");
                int listed = 0, total = 0;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    total++;
                    if (r.bounds.SqrDistance(at) > (reach + 0.3f) * (reach + 0.3f) || listed >= 16) continue;
                    listed++;
                    var mf = r.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    var smr = r.TryCast<SkinnedMeshRenderer>();
                    if (smr != null) mesh = smr.sharedMesh;
                    sb.Append($"\n    {r.GetIl2CppType().Name} '{Path(r.transform, root)}' enabled {r.enabled} active {r.gameObject.activeInHierarchy} visible {r.isVisible} shadows {r.shadowCastingMode} off {r.forceRenderingOff} layer {r.gameObject.layer} mesh '{(mesh != null ? mesh.name : "-")}' readable {(mesh != null && mesh.isReadable)} tris {(mesh != null && mesh.isReadable ? mesh.triangles.Length / 3 : 0)} mats {string.Join(",", System.Linq.Enumerable.Select(r.sharedMaterials, m => m != null ? m.name : "-"))}");
                }
                sb.Append($"\n    ({listed} near of {total} renderers on the vehicle)");
                Plugin.Logger.LogInfo(sb.ToString());
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Real hole report failed: {e.Message}"); }
        }

        private static string Path(Transform t, Transform root)
        {
            string p = t.name;
            for (var x = t.parent; x != null && x != root && p.Length < 160; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        /// <summary>The mesh copy this filter draws (made on its first hole), so shared meshes are never changed.</summary>
        internal static Mesh Own(MeshFilter mf, Mesh mesh)
        {
            if (ownedMeshes.Contains(mesh.Pointer)) return mesh;
            var copy = UnityEngine.Object.Instantiate(mesh);
            copy.name = mesh.name + " (holes)";
            mf.sharedMesh = copy;
            owned.Add((mf, copy));
            if (ReplayMode) replayOwned.Add((mf, mesh, copy));
            ownedMeshes.Add(copy.Pointer);
            return copy;
        }

        private static void Prune()
        {
            for (int i = owned.Count - 1; i >= 0; i--)
            {
                var (f, m) = owned[i];
                if (f != null && f.sharedMesh == m) continue;
                owned.RemoveAt(i);
                if (m == null) continue;
                ownedMeshes.Remove(m.Pointer);
                UnityEngine.Object.Destroy(m);
            }
            if (holesOf.Count > 512) holesOf.Clear();
        }

        // ---- Options > Graphics ------------------------------------------------------------------------

        [HarmonyPatch(typeof(GraphicsSettingsMenu), nameof(GraphicsSettingsMenu.DisplayGUI))]
        internal static class GraphicsSettingsPatch
        {
            private static UnityEngine.Events.UnityAction<int> onPick;
            private static GraphicsSettingsMenu lastMenu;

            private static void Postfix(GraphicsSettingsMenu __instance, IGUILayout layout)
            {
                try
                {
                    if (layout == null || HoleStyle == null) return;
                    lastMenu = __instance;
                    onPick ??= DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i =>
                    {
                        HoleStyle.Value = (Style)Math.Clamp(i, 0, StyleNames.Length - 1);
                        try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                    }));
                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    drawer.Header("Ammo Overhaul");
                    drawer.Dropdown("Shell penetrations", GuiUtil.Options(StyleNames), (int)HoleStyle.Value, onPick, null);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Ammo Overhaul graphics options row failed: {e.Message}"); }
            }
        }
    }

    /// <summary>The mesh cut (see <see cref="PenetrationHoles"/>). All geometry is in the mesh's local space.</summary>
    internal static class Cutter
    {
        private const float MaxDepth = 0.8f, Back = 0.3f, Margin = 0.004f, Eps = 1e-6f, OnEdge = 1e-5f;
        private const int MaxCutTriangles = 4000;
        /// <summary>Why the last Cut returned false (log only).</summary>
        internal static string Fail = "";

        private struct Plane { public Vector3 N; public float C; public float F(Vector3 x) => Vector3.Dot(N, x) - C; }

        /// <summary>A polygon vertex: position and barycentric weights on its source triangle.</summary>
        private struct PV { public Vector3 P; public Vector3 B; }

        private struct Hit { public float T; public int Tri; public Vector3 B; }

        /// <summary>Where a hole went: entry and exit centres, entry surface normal (towards the shooter), all world.</summary>
        internal struct HoleInfo { public Vector3 Entry, Exit, Normal; public float Thickness; }

        internal static bool Cut(MeshFilter mf, Vector3 worldPos, Vector3 worldDir, PenetrationHoles.Shape shape, float spin, out HoleInfo hole)
        {
            hole = default;
            var mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable) { Fail = "not readable"; return false; }
            var tf = mf.transform;

            // Mesh data.
            var vSrc = mesh.vertices;
            int vCount = vSrc.Length;
            if (vCount == 0) { Fail = "empty"; return false; }
            var pos = new Vector3[vCount];
            for (int i = 0; i < vCount; i++) pos[i] = vSrc[i];
            int subs = mesh.subMeshCount;
            var tris = new int[subs][];
            for (int s = 0; s < subs; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) { Fail = "not triangles"; return false; }
                var t = mesh.GetTriangles(s);
                tris[s] = new int[t.Length];
                for (int i = 0; i < t.Length; i++) tris[s][i] = t[i];
            }

            // Shot line in local space; t is world metres along the shot from O.
            Vector3 O = worldPos - worldDir * Back;
            Vector3 lo = tf.InverseTransformPoint(O), ld = tf.InverseTransformPoint(O + worldDir) - lo;

            var centre = RayAll(pos, tris, lo, ld, Back + MaxDepth);
            if (centre.Count == 0 || centre[0].T > Back + 0.3f) { Fail = centre.Count == 0 ? "shot line misses" : $"first face {(centre[0].T - Back) * 1000f:0} mm past the hit"; return false; }      // the shot did not meet this mesh here
            float tE = centre[0].T, tX = -1f;
            foreach (var h in centre) if (h.T > tE + 1e-4f) { tX = h.T; break; }
            if (tX < 0f || tX - tE > MaxDepth) tX = tE + 0.01f;

            // Ring (world), frustum side planes and slab (local).
            Vector3 u = Vector3.Cross(worldDir, Mathf.Abs(worldDir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(worldDir, u);
            int n = Math.Clamp(shape.Sides, 3, 32);
            var radial = new Vector3[n];
            var scale = new float[n];
            var jr = new System.Random(unchecked((int)(spin * 1e6f)));
            for (int k = 0; k < n; k++)
            {
                float a = spin + k * Mathf.PI * 2f / n;
                radial[k] = Mathf.Cos(a) * u + Mathf.Sin(a) * w;
                scale[k] = n <= 8 && shape.Jitter > 0f ? 1f - shape.Jitter * (float)jr.NextDouble() : 1f;
            }
            Vector3 cE = O + worldDir * tE, cX = O + worldDir * tX;
            Vector3 E(int k) => cE + radial[k % n] * shape.Entry * scale[k % n];
            Vector3 X(int k) => cX + radial[k % n] * shape.Exit * scale[k % n];

            // Ring lines: where each one enters and leaves the mesh (null = off the plate: edge clip).
            var wallIn = new Hit?[n];
            var wallOut = new Hit?[n];
            float tMin = tE, tMax = tX;
            for (int k = 0; k < n; k++)
            {
                Vector3 a = E(k), b = X(k), dir = (b - a).sqrMagnitude > 1e-12f ? (b - a).normalized : worldDir;
                Vector3 ro = a - dir * Back;
                Vector3 rlo = tf.InverseTransformPoint(ro), rld = tf.InverseTransformPoint(ro + dir) - rlo;
                var hits = RayAll(pos, tris, rlo, rld, Back + MaxDepth);
                if (hits.Count == 0 || hits[0].T > Back + 0.1f) continue;
                Hit first = hits[0];
                Hit? second = null;
                foreach (var h in hits) if (h.T > first.T + 1e-4f) { second = h; break; }
                if (second == null || second.Value.T - first.T > (tX - tE) * 3f + 0.05f) continue;
                wallIn[k] = first; wallOut[k] = second;
                float along0 = Vector3.Dot(ro + dir * first.T - O, worldDir), along1 = Vector3.Dot(ro + dir * second.Value.T - O, worldDir);
                tMin = Math.Min(tMin, along0); tMax = Math.Max(tMax, along1);
            }

            Vector3 axisLocal = tf.InverseTransformPoint(cE);
            var planes = new List<Plane>(n + 2);
            for (int k = 0; k < n; k++)
                planes.Add(PlaneOf(tf.InverseTransformPoint(E(k)), tf.InverseTransformPoint(E(k + 1)), tf.InverseTransformPoint(X(k)), axisLocal));
            Vector3 f0 = O + worldDir * (tMin - Margin), b0 = O + worldDir * (tMax + Margin), mid = tf.InverseTransformPoint((f0 + b0) * 0.5f);
            planes.Add(PlaneOf(tf.InverseTransformPoint(f0), tf.InverseTransformPoint(f0 + u), tf.InverseTransformPoint(f0 + w), mid));
            planes.Add(PlaneOf(tf.InverseTransformPoint(b0), tf.InverseTransformPoint(b0 + u), tf.InverseTransformPoint(b0 + w), mid));

            // Cut pass: pieces of every triangle the region touches.
            var pieces = new Dictionary<(int s, int t), List<List<PV>>>();
            int cutCount = 0;
            for (int s = 0; s < subs; s++)
            {
                var tl = tris[s];
                for (int t = 0; t + 2 < tl.Length; t += 3)
                {
                    Vector3 p0 = pos[tl[t]], p1 = pos[tl[t + 1]], p2 = pos[tl[t + 2]];
                    bool outside = false, inside = true;
                    foreach (var pl in planes)
                    {
                        float a = pl.F(p0), b = pl.F(p1), c = pl.F(p2);
                        if (a > Eps && b > Eps && c > Eps) { outside = true; break; }
                        if (a > Eps || b > Eps || c > Eps) inside = false;
                    }
                    if (outside) continue;
                    if (++cutCount > MaxCutTriangles) { Fail = "too many triangles"; return false; }
                    var list = new List<List<PV>>();
                    if (!inside)
                    {
                        var tri = new List<PV> { new PV { P = p0, B = new Vector3(1, 0, 0) }, new PV { P = p1, B = new Vector3(0, 1, 0) }, new PV { P = p2, B = new Vector3(0, 0, 1) } };
                        for (int j = 0; j < planes.Count; j++)
                        {
                            var poly = tri;
                            for (int i = 0; i < j && poly.Count >= 3; i++) poly = Clip(poly, planes[i], true);
                            if (poly.Count < 3) continue;
                            poly = Clip(poly, planes[j], false);
                            if (poly.Count >= 3 && Area(poly) > 1e-12f) list.Add(poly);
                        }
                    }
                    pieces[(s, t)] = list;
                }
            }
            if (pieces.Count == 0) { Fail = "no triangles in the hole"; return false; }

            // Edge vertices the cut added, by original edge (positions, so hard-edge duplicates match).
            var edgePoints = new Dictionary<(Vector3Int, Vector3Int), List<float>>();
            foreach (var kv in pieces)
            {
                var tl = tris[kv.Key.s]; int t = kv.Key.t;
                foreach (var poly in kv.Value)
                    foreach (var v in poly)
                        for (int z = 0; z < 3; z++)
                        {
                            if (v.B[z] > OnEdge) continue;
                            int ia = tl[t + (z + 1) % 3], ib = tl[t + (z + 2) % 3];
                            float wa = v.B[(z + 1) % 3], wb = v.B[(z + 2) % 3];
                            if (wa < OnEdge || wb < OnEdge) continue;          // a corner
                            var (key, flip) = EdgeKey(pos[ia], pos[ib]);
                            float along = wb / (wa + wb);
                            AddPoint(edgePoints, key, flip ? 1f - along : along);
                        }
            }

            // Rebuild: attributes, triangles.
            var attr = new Attributes(mesh, vCount);
            var newTris = new List<int>[subs];
            for (int s = 0; s < subs; s++)
            {
                var tl = tris[s];
                var outL = newTris[s] = new List<int>(tl.Length + 64);
                for (int t = 0; t + 2 < tl.Length; t += 3)
                {
                    int i0 = tl[t], i1 = tl[t + 1], i2 = tl[t + 2];
                    bool cut = pieces.TryGetValue((s, t), out var polys);
                    if (!cut)
                    {
                        if (edgePoints.Count == 0 || !TouchesPoints(edgePoints, pos[i0], pos[i1], pos[i2]))
                        { outL.Add(i0); outL.Add(i1); outL.Add(i2); continue; }
                        polys = new List<List<PV>> { new() {
                            new PV { P = pos[i0], B = new Vector3(1, 0, 0) }, new PV { P = pos[i1], B = new Vector3(0, 1, 0) }, new PV { P = pos[i2], B = new Vector3(0, 0, 1) } } };
                    }
                    var emitter = new TriEmitter(i0, i1, i2, pos, attr, edgePoints);
                    // Every vertex of this triangle's pieces, so pieces meeting inside the triangle share them too.
                    var all = new List<Vector3>();
                    foreach (var poly in polys) foreach (var v in poly) all.Add(v.B);
                    foreach (var poly in polys)
                    {
                        var full = InsertOnSegments(InsertEdgePoints(poly, edgePoints, pos[i0], pos[i1], pos[i2]), all);
                        emitter.Emit(full, outL);
                    }
                }
            }

            // Hole wall: ring segments whose both ring lines met the mesh.
            var wallSub = new List<int>[subs];
            for (int k = 0; k < n; k++)
            {
                int k1 = (k + 1) % n;
                if (wallIn[k] == null || wallIn[k1] == null || wallOut[k] == null || wallOut[k1] == null) continue;
                int sIn = SubOf(tris, wallIn[k].Value.Tri);
                var sk = WallVertex(wallIn[k].Value, tris, attr, radial[k], tf, pos);
                var sk1 = WallVertex(wallIn[k1].Value, tris, attr, radial[k1], tf, pos);
                var tk = WallVertex(wallOut[k].Value, tris, attr, radial[k], tf, pos);
                var tk1 = WallVertex(wallOut[k1].Value, tris, attr, radial[k1], tf, pos);
                {
                    var (ws, wt) = Locate(tris, wallIn[k].Value.Tri);
                    float per = attr.UvPerMetre(tris[ws][wt], tris[ws][wt + 1], tris[ws][wt + 2]);
                    if (per > 0f)
                    {
                        attr.WallUV(tk, sk, (attr.Pos[tk] - attr.Pos[sk]).magnitude, per);
                        attr.WallUV(tk1, sk1, (attr.Pos[tk1] - attr.Pos[sk1]).magnitude, per);
                    }
                }
                Vector3 inward = tf.InverseTransformDirection(-(radial[k] + radial[k1])).normalized;
                Vector3 g = Vector3.Cross(attr.Pos[sk1] - attr.Pos[sk], attr.Pos[tk1] - attr.Pos[sk]);
                var l = newTris[sIn];
                if (Vector3.Dot(g, inward) >= 0f) { l.Add(sk); l.Add(sk1); l.Add(tk1); l.Add(sk); l.Add(tk1); l.Add(tk); }
                else { l.Add(sk); l.Add(tk1); l.Add(sk1); l.Add(sk); l.Add(tk); l.Add(tk1); }
            }

            float thick = tX - tE;
            Vector3 ldN = ld.normalized;
            AddLip(shape, n, wallIn, tris, pos, attr, tf, radial, ldN, newTris);
            if (shape.Petals > 0 && thick < shape.PetalBelow * 2f * shape.Exit)
                AddPetals(shape, n, wallOut, tris, pos, attr, tf, radial, worldDir, ldN, newTris, spin);

            var cs = Surface(centre[0], tris, pos);
            Vector3 cn = tf.TransformDirection(cs.n).normalized;
            if (Vector3.Dot(cn, worldDir) > 0f) cn = -cn;
            hole = new HoleInfo { Entry = cE, Exit = cX, Normal = cn, Thickness = thick };

            var target = PenetrationHoles.Own(mf, mesh);
            attr.Write(target);
            for (int s = 0; s < subs; s++) target.SetTriangles(newTris[s].ToArray(), s, false);
            target.RecalculateBounds();
            return true;
        }

        // ---- rim -----------------------------------------------------------------------------------------

        private struct Surf { public Vector3 p, n; public int i0, i1, i2; public Vector3 b; public int sub; }

        /// <summary>Point, geometric normal and source triangle of a ray hit (local space).</summary>
        private static Surf Surface(Hit h, int[][] tris, Vector3[] pos)
        {
            var (s, t) = Locate(tris, h.Tri);
            var tl = tris[s];
            int i0 = tl[t], i1 = tl[t + 1], i2 = tl[t + 2];
            Vector3 a = pos[i0], b = pos[i1], c = pos[i2];
            return new Surf
            {
                p = a * h.B.x + b * h.B.y + c * h.B.z,
                n = Vector3.Cross(b - a, c - a).normalized,
                i0 = i0, i1 = i1, i2 = i2, b = h.B, sub = s,
            };
        }

        private static int RimVertex(Surf s, Vector3 p, Vector3 normal, Attributes attr)
        {
            int v = attr.AddInterpolated(s.i0, s.i1, s.i2, s.b, p);
            attr.ProjectUV(v, s.i0, s.i1, s.i2, p);
            attr.SetNormal(v, normal);
            return v;
        }

        private static void Quad(List<int> l, int a, int b, int c, int d, Attributes attr, Vector3 facing)
        {
            Vector3 g = Vector3.Cross(attr.Pos[b] - attr.Pos[a], attr.Pos[c] - attr.Pos[a]);
            if (Vector3.Dot(g, facing) >= 0f) { l.Add(a); l.Add(b); l.Add(c); l.Add(a); l.Add(c); l.Add(d); }
            else { l.Add(a); l.Add(c); l.Add(b); l.Add(a); l.Add(d); l.Add(c); }
        }

        /// <summary>
        /// Entry lip: a raised, torn crest around the hole. Two bands per ring segment (inner slope from the hole edge
        /// up to the crest, outer slope back down to the plate), smooth around the ring, creased at the crest.
        /// </summary>
        private static void AddLip(PenetrationHoles.Shape shape, int n, Hit?[] wallIn, int[][] tris, Vector3[] pos, Attributes attr,
            Transform tf, Vector3[] radial, Vector3 ldN, List<int>[] newTris)
        {
            if (shape.LipWidth <= 0f || shape.LipHeight <= 0f) return;
            var s = new Surf?[n];
            var edge = new Vector3[n]; var crest = new Vector3[n]; var foot = new Vector3[n]; var up = new Vector3[n];
            var rng = new System.Random(n * 7919 + (int)(shape.Entry * 1e5f));
            for (int k = 0; k < n; k++)
            {
                if (wallIn[k] == null) continue;
                var sf = Surface(wallIn[k].Value, tris, pos);
                if (Vector3.Dot(sf.n, ldN) > 0f) sf.n = -sf.n;
                s[k] = sf;
                Vector3 worldN = tf.TransformDirection(sf.n).normalized;
                float rough = 0.75f + 0.5f * (float)rng.NextDouble();               // torn, uneven crest
                Vector3 out3 = tf.InverseTransformVector(radial[k] * shape.LipWidth * shape.Entry * rough);
                out3 -= sf.n * Vector3.Dot(out3, sf.n);
                up[k] = sf.n;
                edge[k] = sf.p;
                crest[k] = sf.p + out3 * 0.35f + tf.InverseTransformVector(worldN * shape.LipHeight * shape.Entry * rough);
                foot[k] = sf.p + out3;
            }
            for (int k = 0; k < n; k++)
            {
                int k1 = (k + 1) % n;
                if (s[k] == null || s[k1] == null) continue;
                Vector3 facing = (up[k] + up[k1]).normalized;
                Vector3 tanK = Tangent(edge, s, k, n), tanK1 = Tangent(edge, s, k1, n);
                Vector3 nIn(int i, Vector3 tan) => Orient(Vector3.Cross(tan, crest[i] - edge[i]), up[i]);
                Vector3 nOut(int i, Vector3 tan) => Orient(Vector3.Cross(tan, foot[i] - crest[i]), up[i]);
                var l = newTris[s[k].Value.sub];
                int a = RimVertex(s[k].Value, edge[k], nIn(k, tanK), attr), b = RimVertex(s[k1].Value, edge[k1], nIn(k1, tanK1), attr);
                int c = RimVertex(s[k1].Value, crest[k1], nIn(k1, tanK1), attr), d = RimVertex(s[k].Value, crest[k], nIn(k, tanK), attr);
                Quad(l, a, b, c, d, attr, facing);
                a = RimVertex(s[k].Value, crest[k], nOut(k, tanK), attr); b = RimVertex(s[k1].Value, crest[k1], nOut(k1, tanK1), attr);
                // the foot takes the face's own normal, so the lip shades into the plate with no crease along its (polygonal) outline
                c = RimVertex(s[k1].Value, foot[k1], up[k1], attr); d = RimVertex(s[k].Value, foot[k], up[k], attr);
                Quad(l, a, b, c, d, attr, facing);
            }
        }

        private static Vector3 Tangent(Vector3[] ring, Surf?[] ok, int k, int n)
        {
            int prev = (k + n - 1) % n, next = (k + 1) % n;
            Vector3 a = ok[prev] != null ? ring[prev] : ring[k], b = ok[next] != null ? ring[next] : ring[k];
            return b - a;
        }

        private static Vector3 Orient(Vector3 v, Vector3 toward)
        {
            if (v.sqrMagnitude < 1e-20f) return toward;
            v.Normalize();
            return Vector3.Dot(v, toward) < 0f ? -v : v;
        }

        /// <summary>
        /// Exit petals on thin plates: the metal around the exit torn into a few tongues and bent outward along the
        /// shot. Each petal is a two-sided fan from the exit rim to a tip, with a gap segment between petals.
        /// </summary>
        private static void AddPetals(PenetrationHoles.Shape shape, int n, Hit?[] wallOut, int[][] tris, Vector3[] pos, Attributes attr,
            Transform tf, Vector3[] radial, Vector3 worldDir, Vector3 ldN, List<int>[] newTris, float spin)
        {
            int count = Math.Clamp(shape.Petals, 2, n / 2);
            var rng = new System.Random(unchecked((int)(spin * 7e5f)) + 3);
            for (int p = 0; p < count; p++)
            {
                int ks = p * n / count, ke = (p + 1) * n / count - 1;
                if (ke - ks < 1) continue;
                bool ok = true;
                for (int k = ks; k <= ke; k++) if (wallOut[k % n] == null) { ok = false; break; }
                if (!ok) continue;
                var ring = new Surf[ke - ks + 1];
                Vector3 mid = Vector3.zero, rad = Vector3.zero;
                for (int k = ks; k <= ke; k++)
                {
                    ring[k - ks] = Surface(wallOut[k % n].Value, tris, pos);
                    mid += ring[k - ks].p; rad += radial[k % n];
                }
                mid /= ring.Length;
                float len = shape.PetalLength * shape.Exit * (0.75f + 0.5f * (float)rng.NextDouble());
                Vector3 tipWorld = tf.TransformPoint(mid) + worldDir * len * 0.75f + rad.normalized * len * 0.55f;
                Vector3 tip = tf.InverseTransformPoint(tipWorld);
                var l = newTris[ring[0].sub];
                for (int i = 0; i + 1 < ring.Length; i++)
                {
                    Vector3 a = ring[i].p, b = ring[i + 1].p;
                    Vector3 nf = Vector3.Cross(b - a, tip - a);
                    if (nf.sqrMagnitude < 1e-20f) continue;
                    nf.Normalize();
                    if (Vector3.Dot(nf, ldN) < 0f) nf = -nf;                            // front side faces out of the back face
                    foreach (var side in new[] { nf, -nf })
                    {
                        int va = RimVertex(ring[i], a, side, attr), vb = RimVertex(ring[i + 1], b, side, attr);
                        int vt = RimVertex(ring[ring.Length / 2], tip, side, attr);
                        Vector3 g = Vector3.Cross(attr.Pos[vb] - attr.Pos[va], attr.Pos[vt] - attr.Pos[va]);
                        if (Vector3.Dot(g, side) >= 0f) { l.Add(va); l.Add(vb); l.Add(vt); }
                        else { l.Add(va); l.Add(vt); l.Add(vb); }
                    }
                }
            }
        }

        // ---- geometry ----------------------------------------------------------------------------------

        /// <summary>Plane through a, b, c with <paramref name="inside"/> on its negative side.</summary>
        private static Plane PlaneOf(Vector3 a, Vector3 b, Vector3 c, Vector3 inside)
        {
            var nrm = Vector3.Cross(b - a, c - a);
            if (nrm.sqrMagnitude < 1e-20f) nrm = a - inside;
            nrm.Normalize();
            var p = new Plane { N = nrm, C = Vector3.Dot(nrm, a) };
            if (p.F(inside) > 0f) { p.N = -p.N; p.C = -p.C; }
            return p;
        }

        /// <summary>Sutherland-Hodgman against one plane: keeps the negative side (inside) or the positive side.</summary>
        private static List<PV> Clip(List<PV> poly, Plane pl, bool keepInside)
        {
            var res = new List<PV>(poly.Count + 2);
            float sgn = keepInside ? 1f : -1f;
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float fa = sgn * pl.F(a.P), fb = sgn * pl.F(b.P);
                bool ina = fa <= 0f, inb = fb <= 0f;
                if (ina) res.Add(a);
                if (ina != inb)
                {
                    float t = fa / (fa - fb);
                    res.Add(new PV { P = Vector3.LerpUnclamped(a.P, b.P, t), B = Vector3.LerpUnclamped(a.B, b.B, t) });
                }
            }
            return res;
        }

        private static float Area(List<PV> poly)
        {
            Vector3 s = Vector3.zero;
            for (int i = 1; i + 1 < poly.Count; i++) s += Vector3.Cross(poly[i].P - poly[0].P, poly[i + 1].P - poly[0].P);
            return s.magnitude * 0.5f;
        }

        /// <summary>Every triangle hit along a ray (t = world metres when <paramref name="d"/> is one world metre in local space).</summary>
        private static List<Hit> RayAll(Vector3[] pos, int[][] tris, Vector3 o, Vector3 d, float maxT)
        {
            var hits = new List<Hit>();
            int baseIndex = 0;
            for (int s = 0; s < tris.Length; s++)
            {
                var tl = tris[s];
                for (int t = 0; t + 2 < tl.Length; t += 3)
                {
                    Vector3 a = pos[tl[t]], b = pos[tl[t + 1]], c = pos[tl[t + 2]];
                    Vector3 e1 = b - a, e2 = c - a, pv = Vector3.Cross(d, e2);
                    float det = Vector3.Dot(e1, pv);
                    if (Math.Abs(det) < 1e-12f) continue;
                    float inv = 1f / det;
                    Vector3 tv = o - a;
                    float bu = Vector3.Dot(tv, pv) * inv;
                    if (bu < 0f || bu > 1f) continue;
                    Vector3 q = Vector3.Cross(tv, e1);
                    float bv = Vector3.Dot(d, q) * inv;
                    if (bv < 0f || bu + bv > 1f) continue;
                    float tt = Vector3.Dot(e2, q) * inv;
                    if (tt < 0f || tt > maxT) continue;
                    hits.Add(new Hit { T = tt, Tri = baseIndex + t, B = new Vector3(1f - bu - bv, bu, bv) });
                }
                baseIndex += tl.Length;
            }
            hits.Sort((x, y) => x.T.CompareTo(y.T));
            return hits;
        }

        private static int SubOf(int[][] tris, int flat)
        {
            for (int s = 0; s < tris.Length; s++) { if (flat < tris[s].Length) return s; flat -= tris[s].Length; }
            return 0;
        }

        private static (int s, int t) Locate(int[][] tris, int flat)
        {
            for (int s = 0; s < tris.Length; s++) { if (flat < tris[s].Length) return (s, flat); flat -= tris[s].Length; }
            return (0, 0);
        }

        // ---- shared-edge vertices (no T-junctions) -------------------------------------------------------

        private static Vector3Int Q(Vector3 p) => new(Mathf.RoundToInt(p.x * 1e5f), Mathf.RoundToInt(p.y * 1e5f), Mathf.RoundToInt(p.z * 1e5f));

        private static ((Vector3Int, Vector3Int) key, bool flip) EdgeKey(Vector3 a, Vector3 b)
        {
            Vector3Int qa = Q(a), qb = Q(b);
            bool flip = qa.x > qb.x || (qa.x == qb.x && (qa.y > qb.y || (qa.y == qb.y && qa.z > qb.z)));
            return flip ? ((qb, qa), true) : ((qa, qb), false);
        }

        private static void AddPoint(Dictionary<(Vector3Int, Vector3Int), List<float>> map, (Vector3Int, Vector3Int) key, float t)
        {
            if (!map.TryGetValue(key, out var l)) map[key] = l = new List<float>();
            foreach (var x in l) if (Math.Abs(x - t) < 1e-4f) return;
            l.Add(t);
        }

        private static bool TouchesPoints(Dictionary<(Vector3Int, Vector3Int), List<float>> map, Vector3 a, Vector3 b, Vector3 c) =>
            map.ContainsKey(EdgeKey(a, b).key) || map.ContainsKey(EdgeKey(b, c).key) || map.ContainsKey(EdgeKey(c, a).key);

        /// <summary>Adds, along each polygon edge that lies on an original triangle edge, the points other triangles put there.</summary>
        private static List<PV> InsertEdgePoints(List<PV> poly, Dictionary<(Vector3Int, Vector3Int), List<float>> map, Vector3 p0, Vector3 p1, Vector3 p2)
        {
            if (map.Count == 0) return poly;
            var corners = new[] { p0, p1, p2 };
            var res = new List<PV>(poly.Count + 4);
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                res.Add(a);
                for (int z = 0; z < 3; z++)
                {
                    if (a.B[z] > OnEdge || b.B[z] > OnEdge) continue;              // both on the edge opposite corner z
                    int ia = (z + 1) % 3, ib = (z + 2) % 3;
                    var (key, flip) = EdgeKey(corners[ia], corners[ib]);
                    if (!map.TryGetValue(key, out var pts)) break;
                    float ta = Along(a.B, ia, ib), tb = Along(b.B, ia, ib);
                    var between = new List<float>();
                    foreach (var x in pts)
                    {
                        float local = flip ? 1f - x : x;
                        if (local > Math.Min(ta, tb) + 1e-4f && local < Math.Max(ta, tb) - 1e-4f) between.Add(local);
                    }
                    if (between.Count == 0) break;
                    between.Sort();
                    if (tb < ta) between.Reverse();
                    foreach (var tt in between)
                    {
                        var bary = Vector3.zero; bary[ia] = 1f - tt; bary[ib] = tt;
                        res.Add(new PV { P = corners[ia] * (1f - tt) + corners[ib] * tt, B = bary });
                    }
                    break;
                }
            }
            return res;
        }

        private static float Along(Vector3 bary, int ia, int ib)
        {
            float s = bary[ia] + bary[ib];
            return s > 1e-9f ? bary[ib] / s : 0f;
        }

        /// <summary>Adds to each polygon edge any of <paramref name="candidates"/> (barycentric) lying on it, in order.</summary>
        private static List<PV> InsertOnSegments(List<PV> poly, List<Vector3> candidates)
        {
            var res = new List<PV>(poly.Count + 4);
            var between = new List<(float t, Vector3 b)>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                res.Add(a);
                Vector3 ab = b.B - a.B;
                float len2 = ab.sqrMagnitude;
                if (len2 < 1e-12f) continue;
                between.Clear();
                foreach (var c in candidates)
                {
                    float t = Vector3.Dot(c - a.B, ab) / len2;
                    if (t <= 1e-4f || t >= 1f - 1e-4f) continue;
                    if ((a.B + ab * t - c).sqrMagnitude > 1e-10f) continue;
                    bool dup = false;
                    foreach (var x in between) if (Math.Abs(x.t - t) < 1e-4f) { dup = true; break; }
                    if (!dup) between.Add((t, c));
                }
                if (between.Count == 0) continue;
                between.Sort((x, y) => x.t.CompareTo(y.t));
                foreach (var x in between) res.Add(new PV { P = a.P + (b.P - a.P) * x.t, B = x.b });
            }
            return res;
        }

        /// <summary>
        /// Turns one source triangle's polygons into mesh triangles. A vertex on an original edge is snapped to the
        /// edge's shared parameter and placed from the edge's ends in a fixed order, so every triangle on that edge
        /// (hard-edge duplicates included) gets the bit-identical position; interior vertices are shared through a
        /// cache. Attributes come from the triangle's own three vertices.
        /// </summary>
        private sealed class TriEmitter
        {
            private readonly int[] idx;
            private readonly Vector3[] p;
            private readonly Attributes attr;
            private readonly Dictionary<(Vector3Int, Vector3Int), List<float>> edges;
            private readonly Dictionary<Vector3Int, int> cache = new();

            internal TriEmitter(int i0, int i1, int i2, Vector3[] pos, Attributes attr, Dictionary<(Vector3Int, Vector3Int), List<float>> edges)
            {
                idx = new[] { i0, i1, i2 };
                p = new[] { pos[i0], pos[i1], pos[i2] };
                this.attr = attr;
                this.edges = edges;
            }

            private int Vert(Vector3 b)
            {
                for (int z = 0; z < 3; z++) if (b[z] > 1f - OnEdge) return idx[z];
                Vector3 at;
                int zero = b.x <= OnEdge ? 0 : b.y <= OnEdge ? 1 : b.z <= OnEdge ? 2 : -1;
                if (zero >= 0)
                {
                    int ia = (zero + 1) % 3, ib = (zero + 2) % 3;
                    float along = Along(b, ia, ib);
                    var (key, flip) = EdgeKey(p[ia], p[ib]);
                    float tc = flip ? 1f - along : along;
                    if (edges.TryGetValue(key, out var pts))
                        foreach (var x in pts) if (Math.Abs(x - tc) < 1e-4f) { tc = x; break; }
                    Vector3 first = flip ? p[ib] : p[ia], second = flip ? p[ia] : p[ib];
                    at = first + (second - first) * tc;
                    along = flip ? 1f - tc : tc;
                    b = Vector3.zero; b[ia] = 1f - along; b[ib] = along;
                }
                else at = p[0] * b.x + p[1] * b.y + p[2] * b.z;
                var q = new Vector3Int(Mathf.RoundToInt(b.x * 1e6f), Mathf.RoundToInt(b.y * 1e6f), Mathf.RoundToInt(b.z * 1e6f));
                if (cache.TryGetValue(q, out int v)) return v;
                v = attr.AddInterpolated(idx[0], idx[1], idx[2], b, at);
                cache[q] = v;
                return v;
            }

            /// <summary>Convex polygon: one triangle, or a fan from its centre (no slivers from collinear points).</summary>
            internal void Emit(List<PV> poly, List<int> outL)
            {
                var ids = new List<int>(poly.Count);
                var bs = new List<Vector3>(poly.Count);
                foreach (var v in poly)
                {
                    int i = Vert(v.B);
                    if (ids.Count > 0 && ids[ids.Count - 1] == i) continue;
                    ids.Add(i); bs.Add(v.B);
                }
                if (ids.Count > 1 && ids[0] == ids[ids.Count - 1]) { ids.RemoveAt(ids.Count - 1); bs.RemoveAt(bs.Count - 1); }
                if (ids.Count < 3) return;
                if (ids.Count == 3) { outL.Add(ids[0]); outL.Add(ids[1]); outL.Add(ids[2]); return; }
                Vector3 cb = Vector3.zero;
                foreach (var b in bs) cb += b;
                int centre = Vert(cb / bs.Count);
                for (int i = 0; i < ids.Count; i++)
                {
                    outL.Add(centre); outL.Add(ids[i]); outL.Add(ids[(i + 1) % ids.Count]);
                }
            }
        }

        private static int WallVertex(Hit h, int[][] tris, Attributes attr, Vector3 radialWorld, Transform tf, Vector3[] pos)
        {
            var (s, t) = Locate(tris, h.Tri);
            var tl = tris[s];
            int i0 = tl[t], i1 = tl[t + 1], i2 = tl[t + 2];
            Vector3 p = pos[i0] * h.B.x + pos[i1] * h.B.y + pos[i2] * h.B.z;
            int v = attr.AddInterpolated(i0, i1, i2, h.B, p);
            attr.SetNormal(v, tf.InverseTransformDirection(-radialWorld).normalized);
            return v;
        }

        // ---- vertex attributes -------------------------------------------------------------------------

        /// <summary>Every vertex attribute of the mesh, grown by barycentric interpolation.</summary>
        private sealed class Attributes
        {
            internal readonly List<Vector3> Pos, Nrm;
            private readonly List<Vector4> tan;
            private readonly List<Color> col;
            private readonly List<Vector4>[] uv = new List<Vector4>[8];
            private readonly int[] uvDim = new int[8];

            internal Attributes(Mesh m, int count)
            {
                Pos = Read3(m.vertices, count);
                var n = m.normals; Nrm = n.Length == count ? Read3(n, count) : null;
                var t = m.tangents;
                if (t.Length == count) { tan = new List<Vector4>(count + 64); for (int i = 0; i < count; i++) tan.Add(t[i]); }
                var c = m.colors;
                if (c.Length == count) { col = new List<Color>(count + 64); for (int i = 0; i < count; i++) col.Add(c[i]); }
                for (int ch = 0; ch < 8; ch++)
                {
                    var va = (UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + ch);
                    if (!m.HasVertexAttribute(va)) continue;
                    uvDim[ch] = m.GetVertexAttributeDimension(va);
                    var l = new Il2CppSystem.Collections.Generic.List<Vector4>();
                    m.GetUVs(ch, l);
                    if (l.Count != count) continue;
                    uv[ch] = new List<Vector4>(count + 64);
                    for (int i = 0; i < count; i++) uv[ch].Add(l[i]);
                }
            }

            private static List<Vector3> Read3(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> a, int count)
            {
                var l = new List<Vector3>(count + 64);
                for (int i = 0; i < count; i++) l.Add(a[i]);
                return l;
            }

            internal int AddInterpolated(int a, int b, int c, Vector3 w, Vector3 p)
            {
                Pos.Add(p);
                if (Nrm != null) Nrm.Add((Nrm[a] * w.x + Nrm[b] * w.y + Nrm[c] * w.z).normalized);
                if (tan != null)
                {
                    var t = tan[a] * w.x + tan[b] * w.y + tan[c] * w.z;
                    var t3 = new Vector3(t.x, t.y, t.z).normalized;
                    tan.Add(new Vector4(t3.x, t3.y, t3.z, tan[a].w));
                }
                if (col != null) col.Add(col[a] * w.x + col[b] * w.y + col[c] * w.z);
                for (int ch = 0; ch < 8; ch++)
                    if (uv[ch] != null) uv[ch].Add(uv[ch][a] * w.x + uv[ch][b] * w.y + uv[ch][c] * w.z);
                return Pos.Count - 1;
            }

            /// <summary>Sets a new vertex's normal, and turns its tangent (interpolated from the plate face, so lying in the face)
            /// square to it: a wall normal also lies in the face, and a tangent along it collapses the shading frame.</summary>
            /// <summary>Texture coordinates of a new vertex off its source triangle (a raised lip, a petal): the plate's mapping is
            /// flat over a face, so the point, laid onto the triangle's plane, is mapped by the same rule (extrapolated past
            /// its corners). Interpolating at the hole edge instead gave the whole lip one texel per ring step.</summary>
            internal void ProjectUV(int v, int a, int b, int c, Vector3 p)
            {
                Vector3 pa = Pos[a], e1 = Pos[b] - pa, e2 = Pos[c] - pa, d = p - pa;
                float d11 = Vector3.Dot(e1, e1), d12 = Vector3.Dot(e1, e2), d22 = Vector3.Dot(e2, e2);
                float d1 = Vector3.Dot(d, e1), d2 = Vector3.Dot(d, e2), den = d11 * d22 - d12 * d12;
                if (Math.Abs(den) < 1e-20f) return;
                float wb = (d22 * d1 - d12 * d2) / den, wc = (d11 * d2 - d12 * d1) / den, wa = 1f - wb - wc;
                for (int ch = 0; ch < 8; ch++)
                    if (uv[ch] != null) uv[ch][v] = uv[ch][a] * wa + uv[ch][b] * wb + uv[ch][c] * wc;
            }

            /// <summary>Texture units per metre on a triangle (channel 0), to lay the texture down a hole wall.</summary>
            internal float UvPerMetre(int a, int b, int c)
            {
                if (uv[0] == null) return 0f;
                float s = 0f; int k = 0;
                foreach (int o in new[] { b, c })
                {
                    float dp = (Pos[o] - Pos[a]).magnitude;
                    if (dp < 1e-6f) continue;
                    Vector4 du = uv[0][o] - uv[0][a];
                    s += new Vector2(du.x, du.y).magnitude / dp; k++;
                }
                return k > 0 ? s / k : 0f;
            }

            /// <summary>A hole wall's far vertex: the near vertex's texture coordinates moved down the wall by its depth, so the
            /// wall shows the plate's texture at its own scale (the far face's own mapping would squash it into a line).</summary>
            internal void WallUV(int v, int from, float depthM, float perMetre)
            {
                for (int ch = 0; ch < 8; ch++)
                    if (uv[ch] != null) uv[ch][v] = uv[ch][from] + new Vector4(0f, depthM * perMetre, 0f, 0f);
            }

            internal void SetNormal(int v, Vector3 n)
            {
                if (Nrm != null) Nrm[v] = n;
                if (tan == null) return;
                Vector4 t4 = tan[v];
                Vector3 t = new Vector3(t4.x, t4.y, t4.z);
                t -= n * Vector3.Dot(n, t);
                if (t.sqrMagnitude < 1e-6f) t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right);
                t.Normalize();
                tan[v] = new Vector4(t.x, t.y, t.z, t4.w < 0f ? -1f : 1f);
            }

            internal void Write(Mesh m)
            {
                if (Pos.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = Pos.ToArray();
                if (Nrm != null) m.normals = Nrm.ToArray();
                if (tan != null) m.tangents = tan.ToArray();
                if (col != null) m.colors = col.ToArray();
                for (int ch = 0; ch < 8; ch++)
                {
                    if (uv[ch] == null) continue;
                    var l = new Il2CppSystem.Collections.Generic.List<Vector4>(uv[ch].Count);
                    foreach (var x in uv[ch]) l.Add(x);
                    m.SetUVs(ch, l);
                }
            }
        }
    }
}
