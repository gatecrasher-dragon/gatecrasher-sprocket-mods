using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Ground paint and trees for a generated map, from the template's own terrain layers and tree prototypes.
    /// Both go straight into the tile's TerrainData through engine icalls (the interop wrappers need stripped span methods);
    /// TerrainRestore keeps the originals.
    /// </summary>
    internal static unsafe class Dressing
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ManagedSpanWrapper { public IntPtr Begin; public int Length; }

        /// <summary>UnityEngine.TreeInstance, 40 bytes.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct TreeInst
        {
            public Vector3 Position; // normalised to the tile
            public float WidthScale, HeightScale, Rotation;
            public uint Color, LightmapColor; // Color32
            public int PrototypeIndex;
            public float TemporaryDistance;
        }

        private static delegate* unmanaged<IntPtr, ManagedSpanWrapper*, byte, void> setTrees;
        private static delegate* unmanaged<IntPtr, int, int, int, int, ManagedSpanWrapper*, void> setAlpha;
        private static delegate* unmanaged<IntPtr, int, int, int, int, IntPtr> getAlpha;
        private static bool resolved, haveTrees, haveAlpha;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            IntPtr t = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::SetTreeInstances_Injected");
            IntPtr s = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_SetAlphamaps_Injected");
            IntPtr g = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_GetAlphamaps_Injected");
            if (t != IntPtr.Zero) { setTrees = (delegate* unmanaged<IntPtr, ManagedSpanWrapper*, byte, void>)t; haveTrees = true; }
            if (s != IntPtr.Zero && g != IntPtr.Zero)
            {
                setAlpha = (delegate* unmanaged<IntPtr, int, int, int, int, ManagedSpanWrapper*, void>)s;
                getAlpha = (delegate* unmanaged<IntPtr, int, int, int, int, IntPtr>)g;
                haveAlpha = true;
            }
            Plugin.Logger.LogInfo($"Generated map dressing: tree icall {(haveTrees ? "found" : "MISSING")}, alphamap icalls {(haveAlpha ? "found" : "MISSING")}.");
        }

        private static IntPtr Self(TerrainData td) => Marshal.ReadIntPtr(td.Pointer, 0x10);

        // ---------------------------------------------------------------- trees

        internal static TreeInst[] GetTrees(TerrainData td)
        {
            var arr = td.treeInstances; // a plain array getter; the per-tile copy is small
            int n = arr?.Length ?? 0;
            var result = new TreeInst[n];
            if (n == 0) return result;
            fixed (TreeInst* d = result)
                Buffer.MemoryCopy((void*)(arr.Pointer + 0x20), d, (long)n * sizeof(TreeInst), (long)n * sizeof(TreeInst));
            return result;
        }

        internal static bool SetTrees(TerrainData td, TreeInst[] trees)
        {
            Resolve();
            if (!haveTrees) return false;
            fixed (TreeInst* p = trees)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)p, Length = trees.Length };
                setTrees(Self(td), &span, 0);
            }
            return true;
        }

        /// <summary>
        /// Deep in a forest: trees with full woodland all round them for Forest interior depth metres (8 m cells, two
        /// or more trees each) switch to their interior variant (all levels, switched down and culled sooner). Trees at
        /// any gap - a field, a road, a path, a clearing - keep full detail, so the forest's visible faces never change.
        /// Returns how many were switched, of how many.
        /// </summary>
        internal static (int swapped, int total) ForestInterior(List<Terrain> tiles)
        {
            const float cell = 8f;
            int ring = Math.Max(1, (int)Math.Ceiling(Plugin.ForestInteriorDepth.Value / cell));
            var counts = new Dictionary<long, int>();
            long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
            var data = new List<(Terrain t, TreeInst[] trees)>();
            foreach (var t in tiles)
            {
                if (t == null) continue;
                var td = t.terrainData; var tps = td.treePrototypes;
                var trees = GetTrees(td);
                data.Add((t, trees));
                var tp = t.transform.position; var size = td.size;
                foreach (var tr in trees)
                {
                    if (tr.PrototypeIndex < 0 || tr.PrototypeIndex >= tps.Length || !TreeAssets.IsOurs(tps[tr.PrototypeIndex]?.prefab)) continue;
                    int cx = (int)Math.Floor((tp.x + tr.Position.x * size.x) / cell), cz = (int)Math.Floor((tp.z + tr.Position.z * size.z) / cell);
                    long k = Key(cx, cz); counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1;
                }
            }
            int swapped = 0, total = 0;
            foreach (var (t, trees) in data)
            {
                var td = t.terrainData; var tps = td.treePrototypes;
                var map = new Dictionary<int, int>();
                for (int i = 0; i < tps.Length; i++)
                {
                    var inner = TreeAssets.InteriorOf(tps[i]?.prefab);
                    if (inner == null) continue;
                    for (int j = 0; j < tps.Length; j++) if (tps[j]?.prefab == inner) map[i] = j;
                }
                if (map.Count == 0) continue;
                var tp = t.transform.position; var size = td.size;
                int changed = 0;
                for (int i = 0; i < trees.Length; i++)
                {
                    if (!map.TryGetValue(trees[i].PrototypeIndex, out int to)) continue;
                    total++;
                    int cx = (int)Math.Floor((tp.x + trees[i].Position.x * size.x) / cell), cz = (int)Math.Floor((tp.z + trees[i].Position.z * size.z) / cell);
                    int cells = 0, filled = 0, near = 0;
                    for (int dz = -ring; dz <= ring; dz++)
                        for (int dx = -ring; dx <= ring; dx++)
                        {
                            if (dx * dx + dz * dz > ring * ring) continue;
                            cells++; if (counts.TryGetValue(Key(cx + dx, cz + dz), out int n)) { filled++; near += n; }
                        }
                    // Deep: nearly every 8 m cell around holds a tree (a road, field or clearing leaves a run of empty ones) and
                    // the woodland is dense on average. Random single empty cells inside a forest do not count against it.
                    if (filled < cells * 0.9f || near < cells * 1.6f) continue;
                    trees[i].PrototypeIndex = to; changed++;
                }
                if (changed > 0 && SetTrees(td, trees)) swapped += changed;
            }
            return (swapped, total);
        }

        /// <summary>
        /// Dense forest off limits to the navmesh: an 8 m cell is blocked when it and all eight neighbours hold three or
        /// more of our trees, and it lies more than 12 m from any road. So a forest keeps a drivable rim (its edge cells
        /// fail the neighbour test), roads through it stay open, and so does any clearing or gap. Blocked cells merge into
        /// one box per row; the trunk blockers inside them go. Returns the blocked area in hectares.
        /// </summary>
        internal static float ForestNav(List<Terrain> tiles, Roads roads)
        {
            const float cell = 8f;
            var counts = new Dictionary<long, int>();
            long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
            float yLo = float.MaxValue, yHi = float.MinValue;
            foreach (var t in tiles)
            {
                if (t == null) continue;
                var td = t.terrainData; var tps = td.treePrototypes;
                var tp = t.transform.position; var size = td.size;
                yLo = Math.Min(yLo, tp.y); yHi = Math.Max(yHi, tp.y + size.y);
                foreach (var tr in GetTrees(td))
                {
                    if (tr.PrototypeIndex < 0 || tr.PrototypeIndex >= tps.Length || !TreeAssets.IsOurs(tps[tr.PrototypeIndex]?.prefab)) continue;
                    if (TreeAssets.LayerOf(tps[tr.PrototypeIndex].prefab) == "bush") continue;
                    int cx = (int)Math.Floor((tp.x + tr.Position.x * size.x) / cell), cz = (int)Math.Floor((tp.z + tr.Position.z * size.z) / cell);
                    long k = Key(cx, cz); counts[k] = counts.TryGetValue(k, out int n) ? n + 1 : 1;
                }
            }
            if (counts.Count == 0) return 0f;
            var blocked = new HashSet<long>();
            var rows = new SortedDictionary<int, List<int>>();
            foreach (var k in counts.Keys)
            {
                int x = (int)(k >> 32), z = (int)(uint)(k & 0xffffffff);
                bool ok = true;
                int filled = 0, sum = 0;
                for (int dz = -2; dz <= 2; dz++) for (int dx = -2; dx <= 2; dx++) if (counts.TryGetValue(Key(x + dx, z + dz), out int n)) { filled++; sum += n; }
                // A 40 m block that is nearly all woodland (a road or clearing empties a row of cells) and dense on average.
                ok = filled >= 23 && sum >= 25 * 2;
                if (!ok) continue;
                float wx = (x + 0.5f) * cell, wz = (z + 0.5f) * cell;
                if (roads != null && roads.Query(wx, wz, Roads.HalfWidth + Roads.Shoulder + 12f, out _, out _)) continue;
                if (Ways.Current != null && Ways.Current.Paths.Lines.Count > 0 && Ways.Current.Paths.Query(wx, wz, 10f, out _, out _)) continue; // forest paths stay drivable
                blocked.Add(k);
                if (!rows.TryGetValue(z, out var l)) rows[z] = l = new List<int>();
                l.Add(x);
            }
            float yC = (yLo + yHi) * 0.5f, yS = yHi - yLo + 40f;
            foreach (var (z, xs) in rows)
            {
                xs.Sort();
                for (int i = 0; i < xs.Count;)
                {
                    int j = i; while (j + 1 < xs.Count && xs[j + 1] == xs[j] + 1) j++;
                    float x0 = xs[i] * cell, x1 = (xs[j] + 1) * cell;
                    SlopeNav.ForestBlocks.Add((new Vector3((x0 + x1) * 0.5f, yC, (z + 0.5f) * cell), new Vector3(x1 - x0, yS, cell)));
                    i = j + 1;
                }
            }
            SlopeNav.Blockers.RemoveAll(b => blocked.Contains(Key((int)Math.Floor(b.p.x / cell), (int)Math.Floor(b.p.z / cell))));
            return blocked.Count * cell * cell / 10000f;
        }

        /// <summary>Indices of the tile's tree prototypes that are trees (not rocks), with whether each is a big one (layer 24).</summary>
        private static List<(int index, bool big, bool bush, bool conifer, bool pine)> TreeKinds(TerrainData td)
        {
            var list = new List<(int, bool, bool, bool, bool)>();
            var tps = td.treePrototypes;
            if (tps == null) return list;
            // Our own trees and bushes, where the tile has them (TreeAssets): only those are planted.
            for (int i = 0; i < tps.Length; i++) if (TreeAssets.IsOurs(tps[i]?.prefab) && !TreeAssets.IsInterior(tps[i].prefab)) { string ly = TreeAssets.LayerOf(tps[i].prefab), sp = TreeAssets.SpeciesOf(tps[i].prefab); list.Add((i, ly == "big", ly == "bush", sp == "Spruce" || sp == "Pine", sp == "Pine")); }
            if (list.Count > 0) return list;
            for (int i = 0; i < tps.Length; i++)
            {
                var pf = tps[i]?.prefab;
                if (pf == null) continue;
                string n = pf.name ?? "";
                if (n.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Stone", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                list.Add((i, pf.layer == 24, false, false, false));
            }
            return list;
        }

        /// <summary>Spawn points the trees keep clear of (set per map before painting).</summary>
        internal static List<(float x, float z)> TreeClear;
        private const float SpawnClear = 70f;

        /// <summary>Dense forest, 0..1: the forest floor set goes here, no grass grows on it, and trees are always planted
        /// thickly over it. forest is the biome-scaled forest weight PaintMeadow uses.</summary>
        internal static float ForestFloor(MapGen gen, float wx, float wz, float forest)
        {
            float ff = Smooth(0.45f, 0.85f, forest + (gen.Noise(wx, wz, 9f, 52.3f) - 0.5f) * 0.25f);
            if (ff <= 0f || TreeClear == null) return ff;
            float near = float.MaxValue;
            foreach (var s in TreeClear) { float dx = s.x - wx, dz = s.z - wz; near = Math.Min(near, dx * dx + dz * dz); }
            return ff * Smooth(SpawnClear + 2f, SpawnClear + 14f, (float)Math.Sqrt(near));
        }

        /// <summary>Wildflower drifts, 0..1: one noise field for the flowers and the bright green ground they grow on
        /// (a, b: the drift edge; the ground's is a little wider than the flowers').</summary>
        /// Drifts gather in some meadows and miss others (a slow region mask); a flowery minibiome lowers the drift edge
        /// (more and bigger drifts) instead of scaling density everywhere.
        internal static float FlowerDrift(MapGen gen, float wx, float wz, float forest, Mix mb, float a, float b)
        {
            float region = Smooth(0.42f, 0.6f, gen.Noise(wx, wz, 240f, 47.7f));
            if (region <= 0f) return 0f;
            float shift = Math.Clamp((mb.Flowers - 1f) * 0.06f, -0.08f, 0.05f);
            float n = gen.Noise(wx, wz, 70f, 13.1f) * 0.8f + gen.Noise(wx, wz, 25f, 71.9f) * 0.2f;
            return Smooth(a - shift, b - shift, n) * region * (1f - forest) * Math.Min(1f, mb.Flowers);
        }

        /// <summary>The forest weight PaintMeadow paints by, for a point.</summary>
        internal static float ForestPaint(MapGen gen, float wx, float wz)
        {
            var mb = Regions.At(wx, wz);
            return Smooth(mb.Lo - 0.03f, mb.Lo + 0.07f, gen.Forest(wx, wz)) * Math.Min(1f, mb.Max / 0.85f);
        }

        /// <summary>A random kind meeting the first test any kind meets (tests from strictest to loosest), else any kind.</summary>
        private static (int index, bool big, bool bush, bool conifer, bool pine) Pick(List<(int index, bool big, bool bush, bool conifer, bool pine)> kinds, System.Random rng,
            params Func<(int index, bool big, bool bush, bool conifer, bool pine), bool>[] tests)
        {
            foreach (var test in tests)
            {
                int n = 0;
                foreach (var k in kinds) if (test(k)) n++;
                if (n == 0) continue;
                int at = rng.Next(n);
                foreach (var k in kinds) if (test(k) && at-- == 0) return k;
            }
            return kinds[rng.Next(kinds.Count)];
        }

        /// <summary>
        /// Forest patches from noise plus a few lone trees. No trees on steep ground or near spawn points.
        /// Trunks inside the navmesh area become path blockers. Returns the number planted (-1: tile has no tree prototypes).
        /// </summary>
        /// <summary>Counts for the log: bushes planted, hedgerow border points found and hedgerow plants placed, conifers.</summary>
        internal static int BushCount, HedgeSpots, HedgeCount, ConiferCount;
        internal static int PlantTrees(MapGen gen, Terrain t, float[] heights, int res, List<(float x, float z)> spawns,
                                       (float x0, float z0, float x1, float z1) navArea, List<(Vector3 p, float r)> blockers, System.Random rng)
        {
            var td = t.terrainData;
            var kinds = TreeKinds(td);
            if (kinds.Count == 0) return -1;
            bool hasBush = kinds.Exists(k => k.bush);
            var tp = t.transform.position;
            var size = td.size;
            const float Cell = 9f, MaxSlope = 24f;
            var trees = new List<TreeInst>();
            int nx = (int)(size.x / Cell), nz = (int)(size.z / Cell);
            for (int cz = 0; cz < nz; cz++)
                for (int cx = 0; cx < nx; cx++)
                    // Dense forest (where the forest floor is painted) always gets a full stand: up to three trees a cell.
                    for (int a = 0, tries = 1; a < tries; a++)
                {
                    float wx = tp.x + (cx + 0.15f + 0.7f * (float)rng.NextDouble()) * Cell;
                    float wz = tp.z + (cz + 0.15f + 0.7f * (float)rng.NextDouble()) * Cell;
                    float f = gen.Forest(wx, wz);
                    var mb = Regions.At(wx, wz);
                    float p = mb.TreeChance(f);
                    float ff = ForestFloor(gen, wx, wz, ForestPaint(gen, wx, wz));
                    if (a == 0 && ff > 0.15f) tries = ff > 0.5f ? 3 : 2;
                    if (ff > 0.05f) p = Math.Max(p, 0.55f + 0.4f * ff);
                    if (rng.NextDouble() >= p) continue;
                    bool near = false;
                    foreach (var s in spawns) { float dx = s.x - wx, dz = s.z - wz; if (dx * dx + dz * dz < SpawnClear * SpawnClear) { near = true; break; } }
                    if (near) continue;
                    if (Roads.Current != null && Roads.Current.Query(wx, wz, Roads.HalfWidth + 5f, out _, out _)) continue;
                    if (Structures.Blocks(wx, wz, 1.5f)) continue;
                    if (mb.Farm > 0.02f && Farmland.At(gen, wx, wz, mb, out float fin, out _) != Farmland.Kind.None && fin > 1f) continue; // no trees in the fields
                    float u = (wx - tp.x) / size.x, v = (wz - tp.z) / size.z;
                    if (SlopeAt(heights, res, size, u, v) > MaxSlope) continue;
                    float h01 = Sample(heights, res, u, v);

                    // Forest interiors favour the big trees; edges and lone trees the smaller ones.
                    bool wantBig = rng.NextDouble() < mb.Big + 0.5 * Smooth(mb.Lo + 0.03f, mb.Lo + 0.15f, f);
                    // Bushes: a share of the small picks (the minibiome's Bush), where the tile has any.
                    bool wantBush = !wantBig && hasBush && rng.NextDouble() < mb.Bush;
                    // Conifers: the minibiome's share of the trees, and of those its share of pines (spruce otherwise).
                    bool wantCon = !wantBush && rng.NextDouble() < mb.Conifer, wantPine = wantCon && rng.NextDouble() < mb.Pine;
                    var pick = Pick(kinds, rng, k => k.big == wantBig && k.bush == wantBush && k.conifer == wantCon && k.pine == wantPine,
                                    k => k.big == wantBig && k.bush == wantBush && k.conifer == wantCon, k => k.big == wantBig && k.bush == wantBush, k => k.big == wantBig);
                    float scale = 0.8f + 0.45f * (float)rng.NextDouble();
                    trees.Add(new TreeInst
                    {
                        Position = new Vector3(u, h01, v),
                        WidthScale = scale * (0.9f + 0.2f * (float)rng.NextDouble()),
                        HeightScale = scale,
                        Rotation = (float)(rng.NextDouble() * Math.PI * 2),
                        Color = 0xFFFFFFFF, LightmapColor = 0xFFFFFFFF,
                        PrototypeIndex = pick.index,
                    });
                    if (pick.bush) BushCount++; if (pick.conifer) ConiferCount++;
                    // Navmesh: only big trunks block (a 1 m box; the 2.5 m agent radius keeps the hull clear). Bushes and small trees
                    // are destructible and a tank pushes through them, so sparse woodland stays drivable; dense forest is blocked
                    // as a whole in ForestNav.
                    if (pick.big && !pick.bush && wx >= navArea.x0 && wx <= navArea.x1 && wz >= navArea.z0 && wz <= navArea.z1)
                        blockers.Add((new Vector3(wx, tp.y + h01 * size.y, wz), 0.5f));
                }
            // Hedgerows along some long field borders: bushes every few metres, the odd young tree, a gap now and then.
            var bushes = kinds.FindAll(k => k.bush);
            var young = kinds.FindAll(k => !k.bush && !k.big && !k.conifer); // hedgerow trees: broadleaves
            if (bushes.Count > 0)
            {
                const float Step = 3.2f;
                int hx = (int)(size.x / Step), hz = (int)(size.z / Step);
                for (int cz = 0; cz < hz; cz++)
                    for (int cx = 0; cx < hx; cx++)
                    {
                        float wx = tp.x + (cx + 0.5f) * Step + ((float)rng.NextDouble() - 0.5f) * 1.2f;
                        float wz = tp.z + (cz + 0.5f) * Step + ((float)rng.NextDouble() - 0.5f) * 1.2f;
                        var mb = Regions.At(wx, wz);
                        if (mb.Farm <= 0.02f) continue;
                        if (Farmland.At(gen, wx, wz, mb, out float fin, out bool hedge) == Farmland.Kind.None || !hedge || fin > 1.6f) continue;
                        HedgeSpots++;
                        if (gen.Noise(wx, wz, 30f, 83.1f) < 0.3f || rng.NextDouble() > 0.75) continue; // gaps
                        bool near = false;
                        foreach (var s in spawns) { float dx = s.x - wx, dz = s.z - wz; if (dx * dx + dz * dz < SpawnClear * SpawnClear) { near = true; break; } }
                        if (near) continue;
                        if (Roads.Current != null && Roads.Current.Query(wx, wz, Roads.HalfWidth + 4f, out _, out _)) continue;
                        if (Structures.Blocks(wx, wz, 1.5f)) continue;
                        float u = (wx - tp.x) / size.x, v = (wz - tp.z) / size.z;
                        if (u < 0f || u > 1f || v < 0f || v > 1f || SlopeAt(heights, res, size, u, v) > MaxSlope) continue;
                        bool tree = young.Count > 0 && rng.NextDouble() < 0.08;
                        var pick = tree ? young[rng.Next(young.Count)] : bushes[rng.Next(bushes.Count)];
                        HedgeCount++;
                        float scale = 0.85f + 0.4f * (float)rng.NextDouble();
                        float h01 = Sample(heights, res, u, v);
                        trees.Add(new TreeInst
                        {
                            Position = new Vector3(u, h01, v),
                            WidthScale = scale * (0.9f + 0.25f * (float)rng.NextDouble()), HeightScale = scale,
                            Rotation = (float)(rng.NextDouble() * Math.PI * 2),
                            Color = 0xFFFFFFFF, LightmapColor = 0xFFFFFFFF,
                            PrototypeIndex = pick.index,
                        });
                        // Young hedgerow trees break like small trees: no navmesh blocker.
                    }
            }
            return SetTrees(td, trees.ToArray()) ? trees.Count : 0;
        }

        /// <summary>The template's per-tree NavMeshObstacles mark where its own trees stood; they would carve holes in open ground.</summary>
        internal static int ClearTreeObstacles()
        {
            int n = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnityEngine.AI.NavMeshObstacle>()))
            {
                var ob = o.TryCast<UnityEngine.AI.NavMeshObstacle>();
                if (ob == null || !ob.enabled) continue;
                if ((ob.gameObject.name ?? "").IndexOf("Tree", StringComparison.OrdinalIgnoreCase) < 0) continue;
                ob.enabled = false;
                n++;
            }
            return n;
        }

        // ---------------------------------------------------------------- ground paint

        internal static float[] GetAlphamaps(TerrainData td, out int r, out int layers)
        {
            Resolve();
            r = td.alphamapResolution; layers = td.alphamapLayers;
            if (!haveAlpha || layers == 0) return null;
            IntPtr arr = getAlpha(Self(td), 0, 0, r, r);
            if (arr == IntPtr.Zero) return null;
            var a = new float[r * r * layers];
            Marshal.Copy(arr + 0x20, a, 0, a.Length);
            return a;
        }

        internal static void SetAlphamaps(TerrainData td, float[] map, int r)
        {
            fixed (float* p = map)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)p, Length = map.Length };
                setAlpha(Self(td), 0, 0, r, r, &span);
            }
        }

        /// <summary>Ground layers by role, matched by name part. Meadow by default; the biome sets its own.</summary>
        internal struct GroundRoles { public string Base, Alt, Steep, Bare, Speck, Speck2, Road; public bool NoGrass; public float RoadMix; }
        internal static readonly GroundRoles Meadow = new GroundRoles { Base = "LightGrass", Alt = "DarkGrass", Steep = "RockyGrass", Bare = "Dirt", Speck = "SparseGrass", Speck2 = "Gravel", Road = "Dirt|Gravel" };
        internal static readonly GroundRoles Snow = new GroundRoles { Base = "SnowLayer", Alt = "WindsweptSnow", Steep = "WindsweptSnow", Bare = "SnowDirt", Speck = "", Speck2 = "", Road = "SnowDirt", NoGrass = true, RoadMix = 0.8f };
        internal static readonly GroundRoles Desert = new GroundRoles { Base = "Sand", Alt = "", Steep = "", Bare = "", Speck = "", Speck2 = "", Road = "Gravel|Rock|Dirt|Stone", NoGrass = true };

        internal static GroundRoles RolesFor(string biome) => (biome ?? "").Trim().ToLowerInvariant() switch { "snow" => Snow, "desert" => Desert, _ => Meadow };

        /// <summary>The wanted roles when the tile has their base layer, else whichever set it does have (a template override).</summary>
        internal static GroundRoles RolesMatching(TerrainData td, GroundRoles want)
        {
            var l = td.terrainLayers;
            if (l == null) return want;
            foreach (var r in new[] { want, Meadow, Snow, Desert }) if (Layer(l, r.Base) >= 0) return r;
            return want;
        }
        internal static GroundRoles Ground = Meadow;

        private static int Layer(TerrainLayer[] layers, string part)
        {
            if (string.IsNullOrEmpty(part)) return -1;
            for (int i = 0; i < layers.Length; i++)
                if (layers[i] != null && (layers[i].name ?? "").IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return i;
            return -1;
        }

        private static string LayerList(TerrainLayer[] tl) { var s = new List<string>(); foreach (var x in tl) s.Add(x?.name ?? "-"); return string.Join("/", s); }

        internal static int RoadTiles;
        internal static int TintedTiles, TintCount;

        /// <summary>Tiles without a road layer get one borrowed from a tile that has it (outer Railway tiles hold one to four).</summary>
        internal static int AddRoadLayers(List<Terrain> terrains)
        {
            TerrainLayer src = null;
            foreach (var t in terrains)
            {
                var tl = t.terrainData.terrainLayers;
                if (tl == null) continue;
                int i = RoadLayer(tl, Ground);
                if (i >= 0) { src = tl[i]; break; }
            }
            if (src == null) return 0;
            int added = 0;
            foreach (var t in terrains)
            {
                var td = t.terrainData;
                var tl = td.terrainLayers;
                if (tl == null || tl.Length == 0 || Layer(tl, Ground.Base) < 0 || RoadLayer(tl, Ground) >= 0) continue;
                var n = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TerrainLayer>(tl.Length + 1);
                for (int i = 0; i < tl.Length; i++) n[i] = tl[i];
                n[tl.Length] = src;
                td.terrainLayers = n;
                added++;
            }
            return added;
        }
        internal static readonly List<string> LayerNames = new();

        /// <summary>The first of the biome's road layers (names separated by |) that the tile has.</summary>
        internal static int RoadLayer(TerrainLayer[] tl, GroundRoles gr)
        {
            foreach (var n in (gr.Road ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)) { int i = Layer(tl, n); if (i >= 0) return i; }
            return -1;
        }

        /// <summary>True when the tile has the meadow ground layers (Railway, Fields).</summary>
        internal static bool HasMeadowLayers(TerrainData td)
        {
            var l = td.terrainLayers;
            return l != null && Layer(l, Ground.Base) >= 0;
        }

        /// <summary>A farm set's layer: added under its role name, or standing in a map layer's slot under that layer's name.</summary>
        internal static int FarmLayer(TerrainLayer[] tl, string role)
        {
            int i = Layer(tl, GroundTextures.AddedName(role));
            if (i < 0 && GroundTextures.InPlaceOf.TryGetValue(role, out string nm)) i = Layer(tl, nm);
            return i;
        }

        private static void Shift(float[] w, int from, int to, float frac)
        {
            if (from < 0 || to < 0 || from == to || frac <= 0f) return;
            float m = w[from] * Math.Min(1f, frac);
            w[from] -= m;
            w[to] += m;
        }

        /// <summary>
        /// Meadow ground: light and dark grass in broad patches, dark grass under forest, rocky grass on slopes, dirt on the
        /// steepest ground, sparse grass and gravel as rare patches. Returns false when the tile lacks the layers.
        /// </summary>
        internal static bool PaintMeadow(MapGen gen, Terrain t, float[] heights, int res)
        {
            var td = t.terrainData;
            var tl = td.terrainLayers;
            if (tl == null || !HasMeadowLayers(td)) return false; // outer tiles may hold only light grass: missing layers fall back to it
            if (GroundTextures.Prepare(t, true) > 0) tl = td.terrainLayers;
            Resolve();
            if (!haveAlpha) return false;
            var gr = Ground;
            int light = Layer(tl, gr.Base), dark = Layer(tl, gr.Alt), rocky = Layer(tl, gr.Steep),
                dirt = Layer(tl, gr.Bare), gravel = Layer(tl, gr.Speck2), sparse = Layer(tl, gr.Speck), road = RoadLayer(tl, gr);
            if (dark < 0) dark = light;
            int nBase = Layer(tl, GroundTextures.AddedName("Base")), nAlt = Layer(tl, GroundTextures.AddedName("Alt")), nSteep = Layer(tl, GroundTextures.AddedName("Steep")),
                nBare = Layer(tl, GroundTextures.AddedName("Bare")), nForest = Layer(tl, GroundTextures.AddedName("Forest")), nDitch = Layer(tl, GroundTextures.AddedName("Ditch"));
            // Farm sets may stand in the map's own light and dark grass slots (GroundTextures.InPlaceOf): then our Base and
            // Alt sets draw all the grass.
            int nField = FarmLayer(tl, "Field"), nStubble = FarmLayer(tl, "Stubble");
            if (light >= 0 && (light == nField || light == nStubble)) light = nBase >= 0 ? nBase : nAlt;
            if (dark >= 0 && (dark == nField || dark == nStubble)) dark = nAlt >= 0 ? nAlt : light;
            if (light < 0) return false;
            bool anyNew = nBase >= 0 || nAlt >= 0 || nSteep >= 0 || nBare >= 0 || nForest >= 0;
            var roads = Roads.Current;
            // Roads drawn as decals: the road layer is free (it may hold another set now); a narrower strip of bare
            // ground goes under the decal instead, so its ragged, faded edges show soil rather than lawn.
            bool decalRoads = Plugin.GenRoadDecals.Value;
            int nRoadBed = Layer(tl, GroundTextures.AddedName("RoadBed"));
            if (decalRoads) road = nRoadBed >= 0 ? nRoadBed : nBare >= 0 ? nBare : nDitch >= 0 ? nDitch : dirt >= 0 ? dirt : -1;
            if (road >= 0 && roads != null) RoadTiles++;
            if (LayerNames.Count < 6) LayerNames.Add(LayerList(tl));
            int r = td.alphamapResolution, L = td.alphamapLayers;
            var tp = t.transform.position;
            var size = td.size;
            var map = new float[r * r * L];
            var w = new float[L];
            for (int j = 0; j < r; j++)
                for (int i = 0; i < r; i++)
                {
                    float u = (i + 0.5f) / r, v = (j + 0.5f) / r;
                    float wx = tp.x + u * size.x, wz = tp.z + v * size.z;
                    float s = SlopeAt(heights, res, size, u, v);
                    var mb = Regions.At(wx, wz);
                    float forest = Smooth(mb.Lo - 0.03f, mb.Lo + 0.07f, gen.Forest(wx, wz)) * Math.Min(1f, mb.Max / 0.85f);
                    float mix = gen.Noise(wx, wz, 140f, 3.3f);
                    float speck = gen.Noise(wx, wz, 45f, 11.9f);
                    Array.Clear(w, 0, L);
                    float steep = rocky >= 0 ? Smooth(13f, 21f, s) : 0f;
                    float bare = dirt >= 0 ? Smooth(23f, 31f, s) : 0f;
                    // Road ditches: one consistent surface (darker grass), no slope rock or dirt patches on their walls.
                    float ditchK = 0f;
                    if (roads != null)
                    {
                        float outer = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf * 1.3f + 1.2f;
                        if (roads.Query(wx, wz, outer + 1.5f + Pulloff.Depth, out float dd0, out float lv0) && (dd0 = Math.Max(0f, dd0 - roads.Widen(wx, wz))) < outer + 1.5f) ditchK = (1f - Smooth(outer - 0.5f, outer + 1.5f, dd0)) * gen.DitchHill(wx, wz, lv0);
                    }
                    steep *= 1f - ditchK; bare *= 1f - ditchK;
                    if (Ways.Current != null) { float bk = Ways.Current.Bank(wx, wz); steep *= 1f - bk; bare *= 1f - bk; ditchK = Math.Max(ditchK, bk * 0.6f); } // grassy stream banks
                    float grass = Math.Max(0f, 1f - steep - bare);
                    float darkShare = Math.Clamp(Smooth(0.38f, 0.62f, mix) + forest * 0.8f + mb.Dark, 0f, 1f);
                    darkShare += (1f - darkShare) * 0.3f * ditchK;
                    w[light] += grass * (1f - darkShare);
                    w[dark] += grass * darkShare;
                    if (sparse >= 0) { float sp = Math.Min(0.9f, Smooth(0.66f - 0.08f * (mb.Sparse - 1f), 0.74f - 0.08f * (mb.Sparse - 1f), speck) * (1f - forest) * 0.7f * Math.Min(mb.Sparse, 1.3f)); w[sparse] += grass * sp; w[light] *= 1f - sp; }
                    if (gravel >= 0) { float g = Smooth(0.8f, 0.86f, speck) * 0.6f * (1f - ditchK); w[gravel] += g; }
                    if (rocky >= 0) w[rocky] += steep;
                    if (dirt >= 0) w[dirt] += bare;
                    int bareL = dirt >= 0 ? dirt : gravel;
                    if (mb.Bare > 0f && bareL >= 0) w[bareL] += Smooth(0.6f, 0.68f, gen.Noise(wx, wz, 28f, 17.3f)) * mb.Bare * grass * (1f - ditchK);
                    if (anyNew)
                    {
                        // The asset folder's added layers take over the minibiome's share, in patches at its edges.
                        float nf = Smooth(0.4f, 0.6f, mb.New + (gen.Noise(wx, wz, 70f, 23.7f) - 0.5f) * 0.6f);
                        if (nf > 0f)
                        {
                            if (nForest >= 0) Shift(w, dark, nForest, nf * forest);
                            // The olive set is the general meadow; the bright green only grows in the wildflower drifts (below).
                            Shift(w, light, nAlt >= 0 ? nAlt : nBase, nf);
                            Shift(w, dark, nAlt >= 0 ? nAlt : nBase, nf);
                            if (nBase >= 0 && nAlt >= 0) { float fl = FlowerDrift(gen, wx, wz, forest, mb, 0.54f, 0.7f); Shift(w, nAlt, nBase, fl * nf); Shift(w, light, nBase, fl * nf); }
                            Shift(w, rocky, nSteep, nf);
                            Shift(w, dirt, nBare, nf);
                        }
                    }
                    if (mb.Farm > 0.02f && (nField >= 0 || nStubble >= 0 || nBase >= 0))
                    {
                        // Farmland: each parcel's surface inside a grass margin, eased off on slopes nobody would plough.
                        var kind = Farmland.At(gen, wx, wz, mb, out float inside, out _);
                        int to = kind == Farmland.Kind.Ploughed ? nField : kind == Farmland.Kind.Stubble ? nStubble : kind == Farmland.Kind.Ley ? nBase : -1;
                        if (to >= 0)
                        {
                            float fk = Farmland.Cover(inside) * (1f - Smooth(9f, 15f, s)) * (1f - ditchK);
                            if (fk > 0f) foreach (int gl in new[] { light, dark, sparse, nBase, nAlt, dirt, nBare, gravel }) if (gl != to) Shift(w, gl, to, fk);
                            if (kind == Farmland.Kind.Ley && nAlt >= 0) Shift(w, nBase, nAlt, fk * 0.45f); // ley: lusher than the meadow, not lime
                        }
                    }
                    if (nForest >= 0)
                    {
                        // Dense forest: the forest floor set (needles, moss) under the canopy, wherever the trees are thick.
                        float ff = ForestFloor(gen, wx, wz, forest);
                        if (ff > 0f) foreach (int gl in new[] { light, dark, sparse, nBase, nAlt }) Shift(w, gl, nForest, ff);
                    }
                    if (nDitch >= 0 && ditchK > 0f)
                    {
                        // Ditch floors: the ditch set (mud, gravel) along the bottom, with a ragged edge up the walls.
                        float m = Math.Max(gen.DitchMud(wx, wz), Smooth(0.22f, 0.55f, gen.DitchFloor(wx, wz) + (gen.Noise(wx, wz, 3f, 41.7f) - 0.5f) * 0.3f));
                        if (m > 0f)
                        {
                            float tot = 0f;
                            for (int k = 0; k < L; k++) { tot += w[k]; w[k] *= 1f - m; }
                            w[nDitch] += m * tot;
                        }
                    }
                    if (Ways.Current != null)
                    {
                        // Watercourse beds in the ditch set (mud, stones); paths in bare earth.
                        float m = nDitch >= 0 ? Ways.Current.Mud(gen, wx, wz) : 0f;
                        if (m > 0f) { float tot = 0f; for (int k = 0; k < L; k++) { tot += w[k]; w[k] *= 1f - m; } w[nDitch] += m * tot; }
                        int trackL = nBare >= 0 ? nBare : dirt;
                        float tr = trackL >= 0 ? Ways.Current.Track(gen, wx, wz) : 0f;
                        if (tr > 0f) { float tot = 0f; for (int k = 0; k < L; k++) { tot += w[k]; w[k] *= 1f - tr; } w[trackL] += tr * tot; }
                    }
                    float sum = 0f;
                    for (int k = 0; k < L; k++) sum += w[k];
                    if (sum <= 0f) { w[light] = 1f; sum = 1f; }
                    if (road >= 0 && roads != null && roads.Query(wx, wz, Math.Max(Roads.HalfWidth + 2f, RoadDecals.Width * 0.5f + 1f) + Pulloff.Depth, out float rd, out _) && (rd = Math.Max(0f, rd - roads.Widen(wx, wz))) < Math.Max(Roads.HalfWidth + 2f, RoadDecals.Width * 0.5f + 1f))
                    {
                        float edge = (gen.Noise(wx, wz, 6f, 5.1f) - 0.5f) * 1.2f;
                        float rw = decalRoads && road == nRoadBed ? 1f - Smooth(RoadDecals.Width * 0.5f - 0.6f, RoadDecals.Width * 0.5f - 0.1f, rd)
                                 : decalRoads ? 1f - Smooth(Roads.HalfWidth - 1.6f, Roads.HalfWidth - 0.2f, rd + edge) : 1f - Smooth(Roads.HalfWidth - 0.8f, Roads.HalfWidth + 0.8f, rd + edge);
                        for (int k = 0; k < L; k++) w[k] *= 1f - rw;
                        float mixR = decalRoads && road == nRoadBed ? 1f : decalRoads ? 0.7f : gr.RoadMix > 0f ? gr.RoadMix : 1f;
                        w[road] += rw * sum * mixR;
                        w[dark] += rw * sum * (1f - mixR);
                    }
                    int b =(j * r + i) * L; // float[r (z), r (x), layers]
                    for (int k = 0; k < L; k++) map[b + k] = w[k] / sum;
                }
            GrassTint.Remember(td, map, r, L, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Distinct(new[] { light, dark, sparse, nBase, nAlt, nForest })));
            SetAlphamaps(td, map, r);
            return true;
        }

        // ---------------------------------------------------------------- grass and flowers (detail layers)

        private static delegate* unmanaged<IntPtr, int, int, int, int, int, ManagedSpanWrapper*, void> setDetail;
        private static delegate* unmanaged<IntPtr, int, int, int, int, int, IntPtr> getDetail;
        private static bool detailResolved, haveDetail;

        private static bool ResolveDetail()
        {
            if (detailResolved) return haveDetail;
            detailResolved = true;
            IntPtr s = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_SetDetailLayer_Injected");
            IntPtr g = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::GetDetailLayer_Injected");
            if (g == IntPtr.Zero) g = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_GetDetailLayer_Injected");
            if (s != IntPtr.Zero && g != IntPtr.Zero)
            {
                setDetail = (delegate* unmanaged<IntPtr, int, int, int, int, int, ManagedSpanWrapper*, void>)s;
                getDetail = (delegate* unmanaged<IntPtr, int, int, int, int, int, IntPtr>)g;
                haveDetail = true;
            }
            Plugin.Logger.LogInfo($"Generated map dressing: detail layer icalls {(haveDetail ? "found" : "MISSING")}.");
            return haveDetail;
        }

        /// <summary>Every detail layer of the tile, one byte per cell (densities are small numbers).</summary>
        internal static byte[][] GetDetails(TerrainData td, out int res)
        {
            res = td.detailResolution;
            int layers = td.detailPrototypes?.Length ?? 0;
            if (!ResolveDetail() || layers == 0) return null;
            var all = new byte[layers][];
            var tmp = new int[res * res];
            for (int l = 0; l < layers; l++)
            {
                IntPtr arr = getDetail(Self(td), 0, 0, res, res, l);
                if (arr == IntPtr.Zero) return null;
                Marshal.Copy(arr + 0x20, tmp, 0, tmp.Length);
                var b = new byte[tmp.Length];
                for (int i = 0; i < tmp.Length; i++) b[i] = (byte)Math.Clamp(tmp[i], 0, 255);
                all[l] = b;
            }
            return all;
        }

        internal static void SetDetail(TerrainData td, int layer, int[] cells, int res)
        {
            fixed (int* p = cells)
            {
                var span = new ManagedSpanWrapper { Begin = (IntPtr)p, Length = cells.Length };
                setDetail(Self(td), 0, 0, res, res, layer, &span);
            }
        }

        internal static void SetDetails(TerrainData td, byte[][] all, int res)
        {
            var tmp = new int[res * res];
            for (int l = 0; l < all.Length; l++)
            {
                for (int i = 0; i < tmp.Length; i++) tmp[i] = all[l][i];
                SetDetail(td, l, tmp, res);
            }
        }

        /// <summary>Typical density of each detail prototype (by prefab name) where the template planted it: the 90th
        /// percentile of its non-zero cells, highest over all tiles. Generated grass copies the template's thickness.</summary>
        internal static Dictionary<string, (int density, float cover)> GrassDensities(List<Terrain> terrains)
        {
            var result = new Dictionary<string, (int density, float cover)>();
            foreach (var t in terrains)
            {
                var td = t.terrainData;
                var orig = TerrainRestore.Details(td);
                var dps = td.detailPrototypes;
                if (orig == null || dps == null) continue;
                for (int l = 0; l < orig.Length && l < dps.Length; l++)
                {
                    var hist = new int[256];
                    int n = 0;
                    foreach (var v in orig[l]) if (v > 0) { hist[v]++; n++; }
                    if (n < 100) continue;
                    int target = (int)(n * 0.9f), acc = 0, p90 = 1;
                    for (int v = 1; v < 256; v++) { acc += hist[v]; if (acc >= target) { p90 = v; break; } }
                    string name = DetailName(dps[l]);
                    float cover = (float)n / orig[l].Length;
                    if (!result.TryGetValue(name, out var old) || cover > old.cover) result[name] = (Math.Max(p90, old.density), cover);
                }
            }
            // Flowers the template lists but hardly plants (Railway: goldenrod, poppy) get a default, so
            // the meadow has its flowers.
            var fallback = new List<string>();
            foreach (var t in terrains)
            {
                var dps = t.terrainData.detailPrototypes;
                if (dps == null) continue;
                foreach (var dp in dps)
                {
                    string name = DetailName(dp);
                    if (name.Length == 0 || dp.prototype == null || !dp.usePrototypeMesh) continue;
                    bool flower = name.IndexOf("grass", StringComparison.OrdinalIgnoreCase) < 0;
                    if (name.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!flower) continue; // the map's other grasses stay as it plants them (meadow_02 is a broad yellow leaf up close); our cards add the variety
                    var want = (density: 1, cover: 0.12f);
                    if (result.TryGetValue(name, out var have) && have.cover >= want.cover) continue;
                    result[name] = (Math.Max(have.density, want.density), Math.Max(have.cover, want.cover));
                    if (!fallback.Contains(name)) fallback.Add(name);
                }
            }
            if (fallback.Count > 0) Plugin.Logger.LogInfo("Generated map grass: default density for " + string.Join(", ", fallback) + " (the template hardly plants them).");
            return result;
        }

        /// <summary>Share of the map's own flowers kept, against our wildflower cards.</summary>
        private const float VanillaFlowers = 0.12f;

        private static string DetailName(DetailPrototype dp) => dp?.prototype?.name ?? dp?.prototypeTexture?.name ?? "";

        /// <summary>
        private static bool grassLogged;
        /// <summary>Debug, once per session: how the map's grass prototypes are drawn.</summary>
        private static void LogGrass(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<DetailPrototype> dps)
        {
            if (grassLogged) return;
            grassLogged = true;
            foreach (var dp in dps)
            {
                if (dp == null) continue;
                string mat = "-";
                try
                {
                    var mr = dp.prototype != null ? dp.prototype.GetComponentInChildren<MeshRenderer>() : null;
                    var m = mr != null ? mr.sharedMaterial : null;
                    if (m != null)
                    {
                        var props = new List<string>();
                        foreach (var n in m.GetTexturePropertyNames()) { var tx = m.GetTexture(n); if (tx != null) props.Add($"{n}={tx.name} {tx.width}"); }
                        foreach (var n in new[] { "_BaseColor", "_Color", "_TintColor", "_HealthyColor", "_DryColor" }) if (m.HasProperty(n)) props.Add($"{n}={m.GetColor(n)}");
                        mat = $"{m.shader.name} [{string.Join(", ", props)}] kw [{string.Join(",", m.shaderKeywords)}]";
                    }
                }
                catch (Exception e) { mat = e.Message; }
                Plugin.Logger.LogInfo($"Grass prototype {DetailName(dp)}: mesh {dp.usePrototypeMesh}, mode {dp.renderMode}, instanced {dp.useInstancing}, healthy {dp.healthyColor}, dry {dp.dryColor}, size {dp.minWidth}-{dp.maxWidth} x {dp.minHeight}-{dp.maxHeight}, material {mat}");
            }
        }

        /// Grass over the grassy ground (none on rock and dirt, thinner under trees), flowers in loose drifts.
        /// Each prototype keeps the template's own density. Returns false when the tile has no detail layers or nothing to copy.
        /// </summary>
        internal static bool PaintGrass(MapGen gen, Terrain t, float[] heights, int res, Dictionary<string, (int density, float cover)> density, System.Random rng)
        {
            var td = t.terrainData;
            var dps = td.detailPrototypes;
            if (dps == null || dps.Length == 0 || density.Count == 0 || !ResolveDetail()) return false;
            LogGrass(dps);
            int dr = td.detailResolution;
            var tp = t.transform.position;
            var size = td.size;
            const int G = 256; // coarse weight grid; cells inside one coarse cell share it, with per-cell dither
            int L = dps.Length;
            var grass = new float[G * G];
            var patch = new float[L][];
            var isFlower = new bool[L];
            var dens = new int[L];
            var cover = new float[L];
            for (int l = 0; l < L; l++)
            {
                string n = DetailName(dps[l]);
                if (density.TryGetValue(n, out var d)) { dens[l] = d.density; cover[l] = d.cover; }
                isFlower[l] = n.IndexOf("grass", StringComparison.OrdinalIgnoreCase) < 0;
                patch[l] = new float[G * G];
            }
            // Our own meadow cards: picked here so their grasses compete for ground with the map's.
            List<MeadowCards.Card> extra = null;
            if (GeneratedMap.OurAssets && HasMeadowLayers(td) && (Plugin.GenSkip.Value ?? "").IndexOf("nocards", StringComparison.OrdinalIgnoreCase) < 0) // debug: "nocards" leaves them out
            {
                try { extra = MeadowCards.Get(dps); } catch (Exception e) { Plugin.Logger.LogWarning("Meadow cards: " + e.Message); }
                if (extra != null && extra.Count == 0) extra = null;
            }
            int E = extra?.Count ?? 0;
            var cardW = new float[E][];
            for (int c = 0; c < E; c++) cardW[c] = new float[G * G];
            // The commonest grass gets a head start, so it stays the ground cover between the other kinds' patches.
            int main = -1;
            for (int l = 0; l < L; l++) if (!isFlower[l] && dens[l] > 0 && (main < 0 || cover[l] > cover[main])) main = l;
            var score = new float[L + E];
            for (int j = 0; j < G; j++)
                for (int i = 0; i < G; i++)
                {
                    float u = (i + 0.5f) / G, v = (j + 0.5f) / G;
                    float wx = tp.x + u * size.x, wz = tp.z + v * size.z;
                    float s = SlopeAt(heights, res, size, u, v);
                    var mb = Regions.At(wx, wz);
                    float forest = Smooth(mb.Lo + 0.03f, mb.Lo + 0.11f, gen.Forest(wx, wz)) * Math.Min(1f, mb.Max / 0.85f);
                    grass[j * G + i] = Math.Max(0f, 1f - Smooth(13f, 24f, s)) * (1f - 0.6f * forest) * mb.Grass
                        * (1f - Smooth(0.1f, 0.4f, ForestFloor(gen, wx, wz, ForestPaint(gen, wx, wz)))); // no grass on the forest floor
                    if (Structures.Blocks(wx, wz, 0.5f)) grass[j * G + i] = 0f;
                    // Farmland: bare ploughland, thin stubble, ley grass without flowers; full grass on the margins.
                    float farmFlower = 1f;
                    if (mb.Farm > 0.02f)
                    {
                        var fkind = Farmland.At(gen, wx, wz, mb, out float fin, out _);
                        if (fkind != Farmland.Kind.None)
                        {
                            float fk = Farmland.Cover(fin) * (1f - Smooth(9f, 15f, s));
                            grass[j * G + i] *= 1f - fk * (fkind == Farmland.Kind.Ploughed ? 1f : fkind == Farmland.Kind.Stubble ? 0.8f : 0.25f);
                            farmFlower = 1f - fk;
                        }
                    }
                    // Thick tufts and thin spots.
                    float thick = 0.3f + 1.2f * Smooth(0.3f, 0.7f, gen.Noise(wx, wz, 22f, 61.3f) * 0.75f + gen.Noise(wx, wz, 6f, 13.7f) * 0.25f);
                    // Grass kinds compete: each cell goes mostly to the kind whose own noise is highest, blended at the edges.
                    float best = float.MinValue;
                    for (int q = 0; q < L + E; q++)
                    {
                        bool flower = q < L ? isFlower[q] : extra[q - L].Flower;
                        if (flower || (q < L && dens[q] == 0)) { score[q] = float.MinValue; continue; }
                        float seed = q < L ? 2.7f + q * 4.3f : 31.7f + (q - L) * 7.9f;
                        score[q] = gen.Noise(wx, wz, 45f, seed) * 0.8f + gen.Noise(wx, wz, 11f, seed + 3.1f) * 0.2f + (q == main ? 0.12f : 0f);
                        best = Math.Max(best, score[q]);
                    }
                    float sum = 0f;
                    for (int q = 0; q < L + E; q++) { score[q] = score[q] == float.MinValue ? 0f : MathF.Exp(14f * (score[q] - best)); sum += score[q]; }
                    for (int q = 0; q < L + E; q++)
                    {
                        float share = sum > 0f ? score[q] / sum : 0f;
                        bool flower = q < L ? isFlower[q] : extra[q - L].Flower;
                        float seed = q < L ? 2.7f + q * 4.3f : 31.7f + (q - L) * 7.9f;
                        float w;
                        if (flower)
                        {
                            // Flowers: drifts of their own, and tight clusters inside them.
                            // Every kind (the map's too) has drifts of its own; clusters at 12 m, which the 4 m grid resolves.
                            float own = Smooth(0.45f, 0.65f, gen.Noise(wx, wz, 55f, seed));
                            float cluster = 3.2f * Smooth(0.56f, 0.72f, gen.Noise(wx, wz, 12f, seed + 9.4f));
                            w = FlowerDrift(gen, wx, wz, forest, mb, 0.6f, 0.74f) * own * cluster * farmFlower;
                            if (q < L) w *= VanillaFlowers; // the map's own flowers (goldenrod, poppy): a rare accent among our wildflowers
                        }
                        else w = Math.Min(1f, share * 1.3f) * thick;
                        if (q < L) patch[q][j * G + i] = w; else cardW[q - L][j * G + i] = w;
                    }
                }
            // Grass tinted to the ground: variants per tint, each cell takes one tint in proportion to the ground weights.
            GrassTint.Plan plan = null;
            if (Plugin.GenGrassTint.Value)
            {
                try { plan = GrassTint.Make(t, dps, isFlower); }
                catch (Exception e) { GrassTint.Notes.Add("tint: " + e.Message); plan = null; }
            }
            byte[] tintOf = null;
            int NL = L;
            if (plan != null)
            {
                var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<DetailPrototype>(plan.Protos.Length);
                for (int m = 0; m < plan.Protos.Length; m++) arr[m] = plan.Protos[m];
                td.detailPrototypes = arr;
                NL = plan.Protos.Length;
                var share = new float[plan.Tints];
                var shares = new float[G * G * plan.Tints];
                for (int j = 0; j < G; j++)
                    for (int i = 0; i < G; i++)
                        if (plan.Shares((i + 0.5f) / G, (j + 0.5f) / G, share)) Array.Copy(share, 0, shares, (j * G + i) * plan.Tints, plan.Tints);
                        else shares[(j * G + i) * plan.Tints] = 1f;
                tintOf = new byte[dr * dr];
                for (int y = 0; y < dr; y++)
                {
                    int gj = y * G / dr;
                    for (int x = 0; x < dr; x++)
                    {
                        int b0 = (gj * G + x * G / dr) * plan.Tints;
                        float pick = (float)rng.NextDouble(), acc = 0f;
                        int tt = plan.Tints - 1;
                        for (int q = 0; q < plan.Tints; q++) { acc += shares[b0 + q]; if (pick < acc) { tt = q; break; } }
                        tintOf[y * dr + x] = (byte)tt;
                    }
                }
                TintedTiles++;
                TintCount = Math.Max(TintCount, plan.Tints);
            }
            // Roads, per detail cell (the coarse grid is 4 m): clear of the paved surface by a card's reach (blades lean
            // about 0.7 m out from their root), thinning back in over the shoulder.
            float[] roadClear = null;
            if (Roads.Current != null || Ways.Current != null)
            {
                roadClear = new float[dr * dr];
                float edge = Plugin.GenRoadDecals.Value ? RoadDecals.Width * 0.5f : Roads.HalfWidth, r0 = edge + 0.8f, r1 = edge + 2.2f;
                for (int y = 0; y < dr; y++)
                    for (int x = 0; x < dr; x++)
                    {
                        float wx = tp.x + size.x * (x + 0.5f) / dr, wz = tp.z + size.z * (y + 0.5f) / dr;
                        roadClear[y * dr + x] = Roads.Current != null && Roads.Current.Query(wx, wz, r1 + Pulloff.Depth, out float gd, out _) ? Smooth(r0, r1, Math.Max(0f, gd - Roads.Current.Widen(wx, wz))) : 1f;
                        if (Ways.Current != null) roadClear[y * dr + x] *= Ways.Current.GrassKeep(gen, wx, wz);
                    }
            }
            // Wildflower drifts: each cell takes one colour from a slow noise field, dithered so drifts blend at their edges.
            byte[] flowerOf = null;
            if (plan?.Flower != null && Array.Exists(plan.Flower, c => c >= 0))
            {
                flowerOf = new byte[dr * dr];
                var fcs = GrassTint.FlowerColours;
                for (int y = 0; y < dr; y++)
                    for (int x = 0; x < dr; x++)
                    {
                        float wx = tp.x + size.x * (x + 0.5f) / dr, wz = tp.z + size.z * (y + 0.5f) / dr;
                        float q = gen.Noise(wx, wz, 28f, 91.3f) * 2.6f + gen.Noise(wx, wz, 9f, 17.9f) * 0.35f + ((float)rng.NextDouble() - 0.5f) * 0.12f;
                        q -= MathF.Floor(q);
                        int pick = fcs.Length - 1; float acc = 0f;
                        for (int c = 0; c < fcs.Length; c++) { acc += fcs[c].share; if (q < acc) { pick = c; break; } }
                        flowerOf[y * dr + x] = (byte)pick;
                    }
            }
            // Our meadow cards, appended after the map's types (after the tinting, so they keep their own colours).
            int extraAt = 0;
            if (extra != null)
            {
                var cur = td.detailPrototypes;
                extraAt = cur.Length;
                var all = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<DetailPrototype>(extraAt + extra.Count);
                for (int m = 0; m < extraAt; m++) all[m] = cur[m];
                for (int c = 0; c < extra.Count; c++) all[extraAt + c] = extra[c].Proto;
                td.detailPrototypes = all;
            }
            var cells = new int[dr * dr];
            var cardClock = System.Diagnostics.Stopwatch.StartNew(); long cardCount = 0;
            if (extra != null)
                for (int c = 0; c < extra.Count; c++)
                {
                    var card = extra[c];
                    var cw = cardW[c]; // weights from the grass pass above: competing patches, flower clusters
                    for (int y = 0; y < dr; y++)
                    {
                        int gj = y * G / dr;
                        for (int x = 0; x < dr; x++)
                        {
                            int k = gj * G + x * G / dr;
                            float want = card.Density * grass[k] * cw[k] * Plugin.GrassDensity.Value * Plugin.GrassDensityScale.Value * (roadClear != null ? roadClear[y * dr + x] : 1f);
                            int baseV = (int)want;
                            cells[y * dr + x] = baseV + (rng.NextDouble() < want - baseV ? 1 : 0);
                        }
                    }
                    foreach (var v in cells) cardCount += v;
                    SetDetail(td, extraAt + c, cells, dr);
                }
            if (extra != null) Plugin.Logger.LogInfo($"Meadow cards: {cardCount} on tile {t.name} in {cardClock.ElapsedMilliseconds} ms");
            for (int m = 0; m < NL; m++)
            {
                int l = plan != null ? plan.Orig[m] : m, tint = plan != null ? plan.Bucket[m] : -1, fcol = plan?.Flower != null ? plan.Flower[m] : -1;
                if (dens[l] == 0) { Array.Clear(cells, 0, cells.Length); SetDetail(td, m, cells, dr); continue; }
                for (int y = 0; y < dr; y++)
                {
                    int gj = y * G / dr;
                    for (int x = 0; x < dr; x++)
                    {
                        int gi = x * G / dr, k = gj * G + gi;
                        if (tint >= 0 && tintOf[y * dr + x] != tint) { cells[y * dr + x] = 0; continue; }
                        if (fcol >= 0 && flowerOf != null && flowerOf[y * dr + x] != fcol) { cells[y * dr + x] = 0; continue; }
                        if (roadClear != null && roadClear[y * dr + x] <= 0f) { cells[y * dr + x] = 0; continue; }
                        // Template coverage: the share of cells it planted with this prototype (patch noise averages about 0.5).
                        float want = dens[l] * grass[k] * patch[l][k] * (isFlower[l] ? 1.5f : Math.Min(1f, cover[l] * 2f)) * Plugin.GrassDensity.Value * Plugin.GrassDensityScale.Value * (roadClear != null ? roadClear[y * dr + x] : 1f);
                        int baseV = (int)want;
                        cells[y * dr + x] = baseV + (rng.NextDouble() < want - baseV ? 1 : 0);
                    }
                }
                SetDetail(td, m, cells, dr);
            }
            return true;
        }

        /// <summary>No grass at all (a donor without grass types, e.g. Taiga's snow).</summary>
        internal static void ClearGrass(TerrainData td)
        {
            int layers = td.detailPrototypes?.Length ?? 0;
            if (layers == 0 || !ResolveDetail()) return;
            int dr = td.detailResolution;
            var zero = new int[dr * dr];
            for (int l = 0; l < layers; l++) SetDetail(td, l, zero, dr);
        }

        // ---------------------------------------------------------------- helpers

        private static float Sample(float[] h, int res, float u, float v)
        {
            float fx = Math.Clamp(u, 0f, 1f) * (res - 1), fz = Math.Clamp(v, 0f, 1f) * (res - 1);
            int x0 = Math.Min((int)fx, res - 2), z0 = Math.Min((int)fz, res - 2);
            float tx = fx - x0, tz = fz - z0;
            float a = h[z0 * res + x0], b = h[z0 * res + x0 + 1], c = h[(z0 + 1) * res + x0], d = h[(z0 + 1) * res + x0 + 1];
            return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * tz;
        }

        /// <summary>Slope in degrees from the tile's heightmap, central differences over one heightmap cell.</summary>
        private static float SlopeAt(float[] h, int res, Vector3 size, float u, float v)
        {
            float du = 1f / (res - 1), dv = 1f / (res - 1);
            float hx = (Sample(h, res, u + du, v) - Sample(h, res, u - du, v)) * size.y / (2f * du * size.x);
            float hz = (Sample(h, res, u, v + dv) - Sample(h, res, u, v - dv)) * size.y / (2f * dv * size.z);
            return Mathf.Atan(Mathf.Sqrt(hx * hx + hz * hz)) * Mathf.Rad2Deg;
        }

        private static float Smooth(float e0, float e1, float x)
        {
            float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
