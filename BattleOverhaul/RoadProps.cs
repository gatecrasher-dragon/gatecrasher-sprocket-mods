using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Sprocket.Gameplay;
using Sprocket.TreeDestruction;
using UnityEngine;
using UnityEngine.Rendering;

namespace BattleOverhaul
{
    /// <summary>
    /// Roadside props along the generated roads, from the biome's asset folder (Pole, Guardrail, GuardrailEnd,
    /// GuardrailPost, GuardrailBent, Post; made by Prerender's roadprops mode):
    ///   - telephone lines along some roads, 45 m apart, with four wires between neighbours; each pole is a copy of the
    ///     map's smallest destructible tree with the pole in place of the tree, so tanks bend and snap it the same way,
    ///     and the wires of a knocked pole drop;
    ///   - guardrails where the ground falls away beside the road (embankments), with sloped ends;
    ///   - white delineator posts every 50 m on both sides where there is no guardrail.
    /// Guardrails and posts are soft obstacles, like the game's wooden fences: a tank drives through, and they turn into
    /// their wreck (the folded section, a flattened post).
    /// </summary>
    internal static class RoadProps
    {
        public static readonly string[] Kinds = { "Pole", "Guardrail", "GuardrailEnd", "GuardrailPost", "GuardrailBent", "Post" };
        public const string Marker = "BO road ";    // name prefix; SlopeNav leaves these out of the navmesh
        private const int SoftLayer = 14;

        public static string Report = "";
        /// <summary>Debug camera target: the middle of the first guardrail run placed, and the run's direction.</summary>
        public static Vector3? FirstRail; public static Vector3 FirstRailDir; private static bool firstIsBay; // the debug camera prefers a pull-off
        private static GameObject holder;
        private static readonly Dictionary<string, GameObject> templates = new();

        public static void Spawn(MapGen gen, float baseY, string biome, List<Terrain> terrains, System.Random rng)
        {
            Report = "";
            FirstRail = null; firstIsBay = false;
            PoleLines.Begin(gen, baseY);
            var roads = Roads.Current;
            if (roads == null || roads.Lines.Count == 0) return;
            var notes = new List<string>();
            var assets = AssetFolder.For(biome);
            FolderAsset A(string kind) => assets.Find(a => string.Equals(a.Kind, kind, StringComparison.OrdinalIgnoreCase));
            var pole = A("Pole"); var rail = A("Guardrail"); var end = A("GuardrailEnd"); var rpost = A("GuardrailPost"); var bent = A("GuardrailBent"); var post = A("Post");
            if (pole == null && rail == null && post == null) return;
            Holder();

            var parent = new GameObject("BattleOverhaul road props");
            float edge = Plugin.GenRoadDecals.Value ? RoadDecals.Width * 0.5f : Roads.HalfWidth;
            int nPoles = 0, nSpans = 0, nRail = 0, nPosts = 0, nBays = 0;
            var railSides = new HashSet<long>(); // (line, point, side) covered by guardrail

            // Templates: the pole on a copy of the map's smallest destructible tree; soft-obstacle rails and posts.
            GameObject poleT = pole != null ? PoleTemplate(pole, terrains, notes) : null;
            GameObject railT = rail != null ? SoftTemplate("rail", rail, bent, notes) : null;
            GameObject endT = end != null ? SoftTemplate("end", end, bent, notes) : null;
            GameObject rpostT = rpost != null ? SoftTemplate("rpost", rpost, null, notes) : null;
            GameObject postT = post != null ? SoftTemplate("post", post, null, notes) : null;

            float maxFall = 0f;
            for (int li = 0; li < roads.Lines.Count; li++)
            {
                var line = roads.Lines[li]; var lev = roads.Levels[li];
                if (line.Length < 4) continue;
                float lineLen = (line.Length - 1) * Roads.Step;

                // ---- guardrails: where the ground beside the road drops more than Guardrail drop (2 m) within 9 m of the edge
                if (railT != null)
                    foreach (int side in new[] { -1, 1 })
                    {
                        var drop = new bool[line.Length];
                        for (int i = 0; i < line.Length; i++)
                        {
                            var (p, n) = Frame(line, i);
                            // The steepest fall across the verge: the road builder grades a shoulder, so look out to 9 m.
                            float fall = 0f; Vector2 q = p;
                            foreach (float d in new[] { 3f, 5f, 7f, 9f })
                            {
                                var qd = p + n * side * (edge + d);
                                float f = lev[i] - gen.Height(qd.x, qd.y);
                                if (f > fall) { fall = f; q = qd; }
                            }
                            if (fall > maxFall) maxFall = fall;
                            drop[i] = fall > Plugin.GuardrailDrop.Value && !NearOther(roads, li, q, edge + 4f) && roads.Extra(li, i * Roads.Step, side) <= 0f;
                        }
                        // Runs of at least Guardrail min run points (5, about 16 m), grown by two points at each end.
                        int s0 = -1;
                        for (int i = 0; i <= line.Length; i++)
                        {
                            bool on = i < line.Length && drop[i];
                            if (on && s0 < 0) s0 = i;
                            if (!on && s0 >= 0)
                            {
                                int a = Math.Max(0, s0 - 2), b = Math.Min(line.Length - 1, i + 1);
                                if (i - s0 >= Plugin.GuardrailRun.Value && b - a >= 6)
                                {
                                    nRail += Guardrail(gen, baseY, roads, li, a, b, side, edge + 0.7f, railT, endT, rpostT, parent.transform);
                                    for (int k = a; k <= b; k++) railSides.Add(((long)li << 32) | ((long)k << 1) | (side > 0 ? 1L : 0L));
                                }
                                s0 = -1;
                            }
                        }
                    }

                // ---- pull-offs: a guardrail along each bay's outer edge, tapers included
                if (railT != null)
                    foreach (var po in roads.Pulloffs)
                    {
                        if (po.Line != li) continue;
                        var pts = new List<Vector3>();
                        for (float s = po.S0; s <= po.S1 + 0.01f; s += 2f)
                        {
                            float fi = Math.Min(s / Roads.Step, line.Length - 1.001f);
                            int i = (int)fi; float t = fi - i;
                            var (p, nrm) = Frame(line, i);
                            var p2 = Vector2.Lerp(line[i], line[i + 1], t);
                            var q = p2 + nrm * po.Side * (edge + 0.7f + po.Extra(s));
                            float y = baseY + gen.Height(q.x, q.y);
                            pts.Add(new Vector3(q.x, y, q.y));
                        }
                        if (!firstIsBay) { FirstRail = null; firstIsBay = true; }
                        if (pts.Count >= 3) { nRail += RailAlong(pts, po.Side, railT, endT, rpostT, parent.transform); nBays++; }
                        for (int k = (int)(po.S0 / Roads.Step); k <= Math.Min(line.Length - 1, (int)(po.S1 / Roads.Step) + 1); k++)
                            railSides.Add(((long)li << 32) | ((long)k << 1) | (po.Side > 0 ? 1L : 0L));
                    }

                // ---- delineators: both sides every 50 m, not where a guardrail is, not at junctions
                if (postT != null)
                    for (float d = 25f; d < lineLen - 10f; d += 50f)
                    {
                        int i = Math.Min(line.Length - 2, (int)(d / Roads.Step));
                        foreach (int side in new[] { -1, 1 })
                        {
                            if (railSides.Contains(((long)li << 32) | ((long)i << 1) | (side > 0 ? 1L : 0L))) continue;
                            var (p, n) = Frame(line, i);
                            var q = p + n * side * (edge + 0.75f);
                            if (NearOther(roads, li, q, edge + 2f) || Structures.Blocks(q.x, q.y, 1f)) continue;
                            var t = Tangent(line, i) * side; // the long reflector faces the traffic on its side
                            float y = baseY + Math.Max(gen.Height(q.x, q.y), lev[i] - 0.25f);
                            Place(postT, new Vector3(q.x, y, q.y), Quaternion.LookRotation(new Vector3(t.x, 0f, t.y)), parent.transform, "post");
                            nPosts++;
                        }
                    }

                // ---- telephone line along about half the longer roads, on one side
                if (poleT != null && lineLen >= 300f && rng.NextDouble() < 0.55)
                {
                    int side = rng.NextDouble() < 0.5 ? -1 : 1;
                    PoleLines.Pole prev = null; Vector3 prevPos = default;
                    for (float d = 20f; d < lineLen - 15f; d += 42f + (float)rng.NextDouble() * 8f)
                    {
                        int i = Math.Min(line.Length - 2, (int)(d / Roads.Step));
                        var (p, n) = Frame(line, i);
                        var q = p + n * side * (edge + 4.5f);
                        float slope = SlopeDeg(gen, q.x, q.y);
                        if (slope > 22f || NearOther(roads, li, q, edge + 5f) || Structures.Blocks(q.x, q.y, 2f) || railSides.Contains(((long)li << 32) | ((long)i << 1) | (side > 0 ? 1L : 0L)))
                        { prev = null; continue; }
                        var t = Tangent(line, i);
                        var pos = new Vector3(q.x, baseY + gen.Height(q.x, q.y), q.y);
                        var rot = Quaternion.LookRotation(new Vector3(t.x, 0f, t.y)) * Quaternion.Euler(0f, (float)(rng.NextDouble() - 0.5) * 4f, 0f);
                        var go = Place(poleT, pos, rot, parent.transform, "pole");
                        nPoles++;
                        var here = PoleLines.AddPole(go);
                        if (prev != null && Vector3.Distance(prevPos, pos) < 70f && PoleLines.AddSpan(prev, here, parent.transform) != null) nSpans++;
                        prev = here; prevPos = pos;
                    }
                }
            }
            Report = $"{nPoles} poles ({nSpans} wire spans), {nRail} guardrail pieces (steepest verge {maxFall:0.0} m; {nBays} pull-offs railed), {nPosts} posts{(notes.Count > 0 ? "; " + string.Join("; ", notes) : "")}";
            Plugin.Logger.LogInfo("Road props: " + Report);
        }

        // ------------------------------------------------------------------ geometry helpers

        private static (Vector2 p, Vector2 n) Frame(Vector2[] line, int i)
        {
            var t = Tangent(line, i);
            return (line[i], new Vector2(-t.y, t.x));
        }

        private static Vector2 Tangent(Vector2[] line, int i)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(line.Length - 1, i + 1);
            var t = line[b] - line[a];
            return t.sqrMagnitude > 1e-6f ? t.normalized : Vector2.right;
        }

        /// <summary>Another road's centreline within reach (junctions, crossings).</summary>
        private static bool NearOther(Roads roads, int li, Vector2 q, float reach)
            => roads.Query(q.x, q.y, reach, out _, out _) && roads.LastLine != li;

        private static float SlopeDeg(MapGen gen, float x, float z)
        {
            float hx = (gen.Height(x + 1f, z) - gen.Height(x - 1f, z)) * 0.5f, hz = (gen.Height(x, z + 1f) - gen.Height(x, z - 1f)) * 0.5f;
            return Mathf.Atan(Mathf.Sqrt(hx * hx + hz * hz)) * Mathf.Rad2Deg;
        }

        // ------------------------------------------------------------------ guardrail runs

        /// <summary>A run from point a to b on one side: 4 m sections on a line offset from the centre, a sloped end at
        /// each end and a post closing the last joint. Sections face the road with their -x side.</summary>
        private static int Guardrail(MapGen gen, float baseY, Roads roads, int li, int a, int b, int side, float off,
            GameObject railT, GameObject endT, GameObject rpostT, Transform parent)
        {
            var line = roads.Lines[li]; var lev = roads.Levels[li];
            // The offset polyline, walked so that the road lies on the sections' -x side.
            var pts = new List<Vector3>();
            for (int i = a; i <= b; i++)
            {
                var (p, n) = Frame(line, i);
                var q = p + n * side * off;
                pts.Add(new Vector3(q.x, baseY + gen.Height(q.x, q.y), q.y)); // the ground there: roads bank up to 5 degrees
            }
            return RailAlong(pts, side, railT, endT, rpostT, parent);
        }

        /// <summary>A guardrail along this polyline (in road order; the road on the side's inside).</summary>
        private static int RailAlong(List<Vector3> pts, int side, GameObject railT, GameObject endT, GameObject rpostT, Transform parent)
        {
            // Local +x = right of travel; the road must be on the left (-x): with n = left normal, side +1 is left of the
            // road, so the road is on the rail's right: walk that side backwards.
            if (side > 0) pts.Reverse();
            if (FirstRail == null && pts.Count >= 2) { FirstRail = pts[pts.Count / 2]; FirstRailDir = (pts[pts.Count - 1] - pts[0]).normalized; }
            // Resample every 4 m along the polyline.
            var joints = new List<Vector3> { pts[0] };
            float acc = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                var p0 = pts[i - 1]; var p1 = pts[i];
                float seg = Vector3.Distance(new Vector3(p0.x, 0, p0.z), new Vector3(p1.x, 0, p1.z));
                float t0 = 0f;
                while (acc + seg - t0 >= 4f)
                {
                    float need = 4f - acc;
                    t0 += need;
                    joints.Add(Vector3.Lerp(p0, p1, t0 / seg));
                    acc = 0f;
                }
                acc += seg - t0;
            }
            if (joints.Count < 3) return 0;
            int made = 0;
            for (int i = 0; i + 1 < joints.Count; i++) { Section(railT, joints[i], joints[i + 1], parent, false); made++; }
            if (endT != null)
            {
                // Start: an end piece running back from the first joint, mirrored so it still turns away from the road.
                var j0 = joints[0]; var dir0 = joints[1] - joints[0];
                Section(endT, j0, j0 - dir0, parent, true); made++;
                var jn = joints[^1]; var dirn = joints[^1] - joints[^2];
                Section(endT, jn, jn + dirn, parent, false); made++;
            }
            if (rpostT != null) { Section(rpostT, joints[^1], joints[^1] + (joints[^1] - joints[^2]), parent, false); made++; }
            return made;
        }

        private static void Section(GameObject t, Vector3 from, Vector3 to, Transform parent, bool mirror)
        {
            var d = to - from;
            var rot = Quaternion.LookRotation(d.normalized, Vector3.up);
            var go = Place(t, from, rot, parent, "rail");
            if (mirror) go.transform.localScale = new Vector3(-1f, 1f, 1f);
        }

        private static GameObject Place(GameObject t, Vector3 pos, Quaternion rot, Transform parent, string what)
        {
            var go = UnityEngine.Object.Instantiate(t, pos, rot, parent);
            go.name = Marker + what;
            go.SetActive(true);
            return go;
        }

        // ------------------------------------------------------------------ templates

        /// <summary>The smallest destructible tree of the tiles, with its look replaced by the pole: it keeps the tree's
        /// bending and breaking set-up (DestructableTree, capsule, layer).</summary>
        private static GameObject PoleTemplate(FolderAsset pole, List<Terrain> terrains, List<string> notes)
        {
            if (templates.TryGetValue("pole", out var have) && have != null) return have;
            GameObject best = null; float bestH = float.MaxValue;
            foreach (var t in terrains)
            {
                var tps = t.terrainData.treePrototypes;
                if (tps == null) continue;
                foreach (var tp in tps)
                {
                    var pf = tp?.prefab;
                    if (pf == null || pf.GetComponentInChildren<DestructableTree>(true) == null) continue;
                    float h = 0f;
                    foreach (var r in pf.GetComponentsInChildren<Renderer>(true)) h = Math.Max(h, r.bounds.size.y);
                    if (h > 1.5f && h < bestH) { bestH = h; best = pf; }
                }
            }
            if (best == null) { notes.Add("no destructible tree to copy for the poles"); return null; }
            var go = UnityEngine.Object.Instantiate(best, holder.transform);
            go.name = "pole template (from " + best.name + ")";
            // Strip the tree's look.
            foreach (var lg in go.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(lg);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { var mf = r.GetComponent<MeshFilter>(); UnityEngine.Object.DestroyImmediate(r); if (mf != null) UnityEngine.Object.DestroyImmediate(mf); }
            // The pole's look, as a child.
            var look = new GameObject("pole");
            look.transform.SetParent(go.transform, false);
            look.layer = go.layer;
            look.AddComponent<MeshFilter>().sharedMesh = pole.Prefab.GetComponent<MeshFilter>().sharedMesh;
            look.AddComponent<MeshRenderer>().sharedMaterials = pole.Prefab.GetComponent<MeshRenderer>().sharedMaterials;
            // The broken halves (the asset's @base and @top pieces): the stump waits hidden on the pole; the top is
            // made when it breaks.
            var baseT = pole.Prefab.transform.Find("base"); var topT = pole.Prefab.transform.Find("top");
            if (baseT != null && topT != null)
            {
                var stump = new GameObject("stump");
                stump.transform.SetParent(go.transform, false);
                stump.layer = go.layer;
                stump.AddComponent<MeshFilter>().sharedMesh = baseT.GetComponent<MeshFilter>().sharedMesh;
                stump.AddComponent<MeshRenderer>().sharedMaterials = baseT.GetComponent<MeshRenderer>().sharedMaterials;
                stump.SetActive(false);
                PoleLines.SetTop(topT.GetComponent<MeshFilter>().sharedMesh, topT.GetComponent<MeshRenderer>().sharedMaterials);
            }
            else notes.Add("pole has no @base/@top pieces: it cannot break");
            var cap = go.GetComponentInChildren<CapsuleCollider>(true);
            if (cap != null) { cap.direction = 1; cap.radius = 0.16f; cap.height = 8.4f; cap.center = new Vector3(0f, 4.2f, 0f); }
            var dt = go.GetComponentInChildren<DestructableTree>(true);
            if (dt != null)
            {
                // A pole is heavier and stiffer than the sapling it copies, but a tank still snaps it.
                dt.mass = Math.Max(dt.mass * 6f, 60f);
                dt.maxBendBackForce = Math.Max(dt.maxBendBackForce * 6f, 3000f);
                dt.knockEffect = null; // no leaves from a pole
            }
            notes.Add($"poles on {best.name} (mass {dt?.mass:0}, bend {dt?.maxBendBackForce:0}, layer {go.layer})");
            templates["pole"] = go;
            return go;
        }

        /// <summary>A soft obstacle like the game's wooden fence: trigger box on layer 14, swapped for its wreck when a
        /// vehicle enters it. The wreck is the bent model if there is one, else the same model knocked flat.</summary>
        private static void Holder() { if (holder == null) { holder = new GameObject("BattleOverhaul road prop templates"); holder.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(holder); } }

        /// <summary>A soft obstacle of an asset for other placers (fences, haystacks): turns into the wreck asset, or lies flat.</summary>
        internal static GameObject Soft(FolderAsset a, FolderAsset wreck) { Holder(); return SoftTemplate("asset " + a.Name, a, wreck, new List<string>()); }

        private static GameObject SoftTemplate(string key, FolderAsset a, FolderAsset wreckOf, List<string> notes)
        {
            if (templates.TryGetValue(key, out var have) && have != null) return have;
            var go = UnityEngine.Object.Instantiate(a.Prefab, holder.transform);
            go.name = key + " template";
            go.layer = SoftLayer;
            foreach (var c in go.GetComponents<Collider>()) UnityEngine.Object.DestroyImmediate(c);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            var size = a.Size; var centre = a.Centre;
            // Kept short of the neighbours, so one wreck does not set off the next.
            if (size.z > 1f) size.z -= 0.6f;
            size.y = Math.Max(size.y, 1.2f);
            box.size = size; box.center = centre;
            var soft = go.AddComponent<SoftObstacle>();
            soft.destructionPrefab = Wreck(key, wreckOf ?? a, wreckOf == null);
            templates[key] = go;
            return go;
        }

        /// <summary>The wreck: no collider, no physics, just the look (bent section, or the model lying flat).</summary>
        private static GameObject Wreck(string key, FolderAsset a, bool knockFlat)
        {
            var go = new GameObject(key + " wreck");
            go.transform.SetParent(holder.transform, false);
            var look = new GameObject("look");
            look.transform.SetParent(go.transform, false);
            look.AddComponent<MeshFilter>().sharedMesh = a.Prefab.GetComponent<MeshFilter>().sharedMesh;
            look.AddComponent<MeshRenderer>().sharedMaterials = a.Prefab.GetComponent<MeshRenderer>().sharedMaterials;
            if (knockFlat) { look.transform.localRotation = Quaternion.Euler(0f, 0f, -82f); look.transform.localPosition = new Vector3(0.05f, 0.08f, 0f); }
            return go;
        }

    }
}
