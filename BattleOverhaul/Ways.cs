using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Paths, creeks and streams: line networks kept in the road code's containers (Roads: centrelines, a level per point,
    /// bucketed queries), each with its own routing and cross-section.
    /// - Paths: narrow dirt tracks from a road into the woods and out to another road. Levelled lightly into the ground,
    ///   painted with the bare-earth set, grass and trees kept off.
    /// - Streams and creeks: channels cut downhill from high ground to the map edge or into another watercourse. The bed
    ///   level only ever falls; the banks run out at about 1 in 2.2, so tanks ford them. Streams carry a water surface;
    ///   creeks are dry, muddy beds.
    /// Shaping order (MapGen.Height): paths, then water channels (a creek cuts through a path: a ford), then roads (a road
    /// fills a channel: a culvert).
    /// </summary>
    internal sealed class Ways
    {
        public static Ways Current;

        public readonly Roads Paths = new(), Creeks = new(), Streams = new();
        public float BaseY;

        public const float PathHalf = 1.4f, PathShoulder = 3f;
        public const float CreekHalf = 1.1f, CreekDepth = 0.9f, CreekBank = 3.2f;
        public const float StreamHalf = 2.2f, StreamDepth = 1.4f, StreamBank = 4.5f, WaterDepth = 0.55f;
        private const float MaxReach = 18f, SpringFade = 70f, BankSlope = 2.2f;
        private const float Cell = 10f;

        // ---------------------------------------------------------------- shape

        /// <summary>The terrain with paths levelled in and channels cut (before roads).</summary>
        public float Shape(MapGen gen, float x, float z, float h)
        {
            if (Paths.Lines.Count > 0 && Paths.Query(x, z, PathHalf + PathShoulder, out float pd, out float pl))
            {
                float w = 1f - Smooth(PathHalf, PathHalf + PathShoulder, pd);
                h += (pl - h) * w * 0.9f;
                h -= 0.07f * (1f - Smooth(PathHalf * 0.4f, PathHalf, pd)); // worn a little below the verge
            }
            h = Cut(gen, Streams, StreamHalf, StreamBank, x, z, h);
            h = Cut(gen, Creeks, CreekHalf, CreekBank, x, z, h);
            return h;
        }

        private static float Cut(MapGen gen, Roads net, float half0, float bank0, float x, float z, float h)
        {
            if (net.Lines.Count == 0 || !net.Query(x, z, MaxReach, out float d, out float bed)) return h;
            float spring = Smooth(0f, SpringFade, net.LastSeg * Roads.Step + net.LastT * Roads.Step);
            if (spring <= 0f) return h;
            // Width wanders along the course; the bed is a shallow U.
            float half = half0 * (0.75f + 0.5f * gen.Noise(x, z, 45f, 61.3f));
            float cut = h - bed;
            if (cut <= 0f) return h;
            float bank = Math.Max(bank0, cut * BankSlope);
            float floor = bed - 0.18f * (1f - Smooth(0f, half, d));
            float target = floor + (h - floor) * Smooth(half, half + bank, d);
            if (target >= h) return h;
            return h + (target - h) * spring;
        }

        /// <summary>1 on a watercourse's banks (out to where its cut runs out), for the painter: grass there, not slope dirt.</summary>
        public float Bank(float x, float z)
        {
            float k = 0f;
            if (Streams.Lines.Count > 0 && Streams.Query(x, z, MaxReach, out float sd, out _)) k = Math.Max(k, 1f - Smooth(MaxReach - 5f, MaxReach, sd));
            if (Creeks.Lines.Count > 0 && Creeks.Query(x, z, MaxReach - 4f, out float cd, out _)) k = Math.Max(k, 1f - Smooth(MaxReach - 9f, MaxReach - 4f, cd));
            return k;
        }

        /// <summary>Over a stream's water (not its dry spring, not where a road crosses): true, with the surface's world
        /// height. Tanks and shells ask this.</summary>
        public bool WaterAt(float x, float z, out float surfaceY)
        {
            surfaceY = 0f;
            if (Streams.Lines.Count == 0 || !Streams.Query(x, z, StreamHalf * 1.25f + 2.5f, out _, out float bed)) return false;
            if (Streams.LastSeg * Roads.Step < SpringFade) return false;
            surfaceY = BaseY + bed + WaterDepth;
            var r = Roads.Current;
            if (r != null && r.Query(x, z, Roads.HalfWidth + Roads.Shoulder * 0.7f, out _, out _)) return false;
            return true;
        }

        /// <summary>Mud of a watercourse bed and its lower banks (0..1, ragged), for the ditch ground set.</summary>
        public float Mud(MapGen gen, float x, float z)
        {
            float m = 0f;
            foreach (var (net, half) in new[] { (Streams, StreamHalf), (Creeks, CreekHalf) })
            {
                if (net.Lines.Count == 0 || !net.Query(x, z, half * 1.25f + 3f, out float d, out _)) continue;
                float edge = half * (0.75f + 0.5f * gen.Noise(x, z, 45f, 61.3f)) + (net == Streams ? 0.9f : 0.35f) + (gen.Noise(x, z, 3f, 27.1f) - 0.5f) * 0.7f;
                float spring = Smooth(0f, SpringFade * 0.6f, net.LastSeg * Roads.Step);
                m = Math.Max(m, (1f - Smooth(edge - 0.4f, edge + 0.4f, d)) * spring);
            }
            return m;
        }

        /// <summary>A path's trodden earth (0..1, ragged edge).</summary>
        public float Track(MapGen gen, float x, float z)
        {
            if (Paths.Lines.Count == 0 || !Paths.Query(x, z, PathHalf + 1.5f, out float d, out _)) return 0f;
            float edge = PathHalf + (gen.Noise(x, z, 4f, 33.7f) - 0.5f) * 0.9f;
            // A grassy strip down the middle in places.
            float crown = (1f - Smooth(0.15f, 0.45f, d)) * Smooth(0.55f, 0.7f, gen.Noise(x, z, 25f, 9.9f)) * 0.7f;
            return (1f - Smooth(edge - 0.35f, edge + 0.35f, d)) * (1f - crown);
        }

        /// <summary>Grass kept here (1 = all): none on a path or a watercourse bed, thinning towards them.</summary>
        public float GrassKeep(MapGen gen, float x, float z)
        {
            float k = 1f;
            if (Paths.Lines.Count > 0 && Paths.Query(x, z, PathHalf + 0.8f, out float pd, out _)) k = Math.Min(k, Smooth(PathHalf - 0.6f, PathHalf + 0.8f, pd));
            if (Streams.Lines.Count > 0 && Streams.Query(x, z, StreamHalf * 1.25f + 1.5f, out float sd, out _)) k = Math.Min(k, Smooth(StreamHalf * 1.25f, StreamHalf * 1.25f + 1.5f, sd));
            if (Creeks.Lines.Count > 0 && Creeks.Query(x, z, CreekHalf * 1.25f + 1f, out float cd, out _)) k = Math.Min(k, 0.25f + 0.75f * Smooth(CreekHalf * 0.8f, CreekHalf * 1.25f + 1f, cd));
            return k;
        }

        /// <summary>Inside a path or a watercourse bed, plus pad (trees, rocks and buildings keep off).</summary>
        public bool Near(float x, float z, float pad)
        {
            if (Paths.Lines.Count > 0 && Paths.Query(x, z, PathHalf + 0.5f + pad, out _, out _)) return true;
            if (Streams.Lines.Count > 0 && Streams.Query(x, z, StreamHalf * 1.25f + 1.5f + pad, out _, out _)) return true;
            if (Creeks.Lines.Count > 0 && Creeks.Query(x, z, CreekHalf * 1.25f + 1f + pad, out _, out _)) return true;
            return false;
        }

        // ---------------------------------------------------------------- build

        public static Ways Build(MapGen gen, Roads roads, (float x0, float z0, float x1, float z1) area, List<(float x, float z)> spawns, System.Random rng, out string report)
        {
            var w = new Ways();
            float x0 = area.x0 + 10f, z0 = area.z0 + 10f, x1 = area.x1 - 10f, z1 = area.z1 - 10f;
            int nx = Math.Max(4, (int)((x1 - x0) / Cell) + 1), nz = Math.Max(4, (int)((z1 - z0) / Cell) + 1);
            var g = new Grid { nx = nx, nz = nz, x0 = x0, z0 = z0, h = new float[nx * nz], wander = new float[nx * nz], forest = new float[nx * nz], road = new bool[nx * nz], spawn = new bool[nx * nz] };
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float wx = x0 + i * Cell, wz = z0 + j * Cell; int c = j * nx + i;
                    g.h[c] = gen.BaseHeight(wx, wz);
                    g.wander[c] = gen.Noise(wx, wz, 120f, 47.3f);
                    g.forest[c] = Dressing.ForestPaint(gen, wx, wz);
                    g.road[c] = roads != null && roads.Query(wx, wz, Roads.HalfWidth + 6f, out _, out _);
                    foreach (var s in spawns) { float dx = s.x - wx, dz = s.z - wz; if (dx * dx + dz * dz < 110f * 110f) { g.spawn[c] = true; break; } }
                }
            float km2 = (x1 - x0) * (z1 - z0) / 1e6f;

            // Water first: streams, then creeks (which may run into a stream).
            var water = new int[nx * nz]; // 0 none, 1 stream, 2 creek
            int nS = Math.Clamp((int)Math.Round(km2 * Plugin.StreamsPerKm2.Value), 0, 6);
            int nC = Math.Clamp((int)Math.Round(km2 * Plugin.CreeksPerKm2.Value), 0, 10);
            var sources = new List<Vector2>();
            int sOk = 0, cOk = 0;
            for (int k = 0; k < nS + nC; k++)
            {
                bool stream = k < nS;
                var src = Source(gen, g, sources, rng, stream);
                if (src == null) continue;
                sources.Add(src.Value);
                var cells = Flow(g, water, src.Value);
                if (cells == null || cells.Count < 12) continue;
                var line = Smooth(g, cells, src.Value, 3);
                if (line.Length < 8) continue;
                var net = stream ? w.Streams : w.Creeks;
                net.Add(line, BedLevels(gen, line, stream ? StreamHalf : CreekHalf, stream ? StreamDepth : CreekDepth));
                Mark(g, water, line, stream ? 1 : 2);
                if (stream) sOk++; else cOk++;
            }

            // Paths: from a road into the woods, then on to another road (or the nearest track).
            float pd = Math.Clamp(Plugin.GenRoadDensity?.Value ?? 1f, 0.25f, 2f);
            int nP = Math.Clamp((int)Math.Round(km2 * Plugin.PathsPerKm2.Value * pd), 0, (int)Math.Round(12f * Math.Max(1f, pd) * Math.Max(1f, km2 / 16f))), pOk = 0;
            var pathMark = new int[nx * nz];
            for (int k = 0; k < nP; k++)
            {
                Vector2? start = null;
                if (roads != null && roads.Lines.Count > 0)
                {
                    var rl = roads.Lines[rng.Next(roads.Lines.Count)];
                    if (rl.Length > 30) start = rl[15 + rng.Next(rl.Length - 30)];
                }
                if (start == null && spawns.Count > 0) { var s = spawns[rng.Next(spawns.Count)]; start = new Vector2(s.x, s.z); }
                if (start == null) continue;
                // The wood to go through: the most forested of a few points 250-700 m away.
                Vector2 mid = default; float best = -1f;
                for (int t = 0; t < 24; t++)
                {
                    float ang = (float)(rng.NextDouble() * Math.PI * 2), r = 250f + (float)rng.NextDouble() * 450f;
                    var p = start.Value + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * r;
                    if (p.x < x0 + 40f || p.x > x1 - 40f || p.y < z0 + 40f || p.y > z1 - 40f) continue;
                    float f = Dressing.ForestPaint(gen, p.x, p.y) + (float)rng.NextDouble() * 0.2f;
                    if (f > best) { best = f; mid = p; }
                }
                if (best < 0.4f) continue;
                var leg1 = PathRoute(g, pathMark, start.Value, mid, false);
                if (leg1 == null || leg1.Count < 6) continue;
                // On beyond the wood: away from where it came in, to the nearest road or track.
                var dir = (mid - start.Value).normalized;
                var leg2 = PathRoute(g, pathMark, mid, mid + dir * 500f, true);
                var cells = new List<int>(leg1);
                if (leg2 != null && leg2.Count > 1) cells.AddRange(leg2.GetRange(1, leg2.Count - 1));
                var line = Smooth(g, cells, start.Value, 2);
                if (line.Length < 8) continue;
                w.Paths.Add(line, PathLevels(gen, line));
                Mark(g, pathMark, line, 1);
                pOk++;
            }
            report = $"{sOk} streams ({w.Streams.Length / 1000f:0.0} km), {cOk} creeks ({w.Creeks.Length / 1000f:0.0} km), {pOk} paths ({w.Paths.Length / 1000f:0.0} km)";
            return w;
        }

        private sealed class Grid { public int nx, nz; public float x0, z0; public float[] h, wander, forest; public bool[] road, spawn; }

        private static int Idx(Grid g, Vector2 p) => Math.Clamp((int)Math.Round((p.y - g.z0) / Cell), 0, g.nz - 1) * g.nx + Math.Clamp((int)Math.Round((p.x - g.x0) / Cell), 0, g.nx - 1);

        /// <summary>High ground away from spawns and other sources (streams from the highest, creeks from lesser hills).</summary>
        private static Vector2? Source(MapGen gen, Grid g, List<Vector2> others, System.Random rng, bool stream)
        {
            Vector2? best = null; float bestS = float.MinValue;
            for (int t = 0; t < 60; t++)
            {
                int i = 5 + rng.Next(g.nx - 10), j = 5 + rng.Next(g.nz - 10);
                int c = j * g.nx + i;
                if (g.spawn[c] || g.road[c]) continue;
                var p = new Vector2(g.x0 + i * Cell, g.z0 + j * Cell);
                float near = float.MaxValue;
                foreach (var o in others) near = Math.Min(near, (o - p).magnitude);
                if (near < (stream ? 450f : 300f)) continue;
                int ed = Math.Min(Math.Min(i, g.nx - 1 - i), Math.Min(j, g.nz - 1 - j));
                float s = g.h[c] * (stream ? 1f : 0.5f) + Math.Min(near, 800f) * 0.01f + Math.Min(ed * Cell, 700f) * (stream ? 0.03f : 0.012f) + (float)rng.NextDouble() * 4f; // inland: a long course
                if (s > bestS) { bestS = s; best = p; }
            }
            return best;
        }

        /// <summary>Downhill to the map edge or into another watercourse: climbing is dear, spawns are avoided, roads are
        /// crossed squarely (a culvert), the course wanders.</summary>
        private static List<int> Flow(Grid g, int[] water, Vector2 src)
        {
            int nx = g.nx, nz = g.nz, s = Idx(g, src);
            var cost = new float[nx * nz]; var prev = new int[nx * nz];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.MaxValue; prev[i] = -1; }
            var open = new PriorityQueue<int, float>();
            cost[s] = 0f; open.Enqueue(s, 0f);
            int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (open.TryDequeue(out int c, out float pri))
            {
                if (pri > cost[c] + 0.01f) continue;
                int cx = c % nx, cz = c / nx;
                bool edge = cx == 0 || cz == 0 || cx == nx - 1 || cz == nz - 1;
                if ((edge || (water[c] != 0 && cost[c] > 200f)) && c != s) return Trace(prev, c);
                for (int k = 0; k < 8; k++)
                {
                    int ix = cx + dx[k], iz = cz + dz[k];
                    if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) continue;
                    int n = iz * nx + ix;
                    float len = k < 4 ? Cell : Cell * 1.4142f;
                    float rise = g.h[n] - g.h[c];
                    float step = len * (1f + g.wander[n] * 1.2f) + Math.Max(0f, rise) * 250f + Math.Max(0f, -rise) * 2f;
                    if (g.spawn[n]) step += len * 30f;
                    if (g.road[n]) step += len * 4f;
                    float nc = cost[c] + step;
                    if (nc >= cost[n]) continue;
                    cost[n] = nc; prev[n] = c; open.Enqueue(n, nc);
                }
            }
            return null;
        }

        /// <summary>A* for a path: gentle grades, through woodland gladly, roads crossed rather than followed. With
        /// toNetwork, the route ends at the first road or track it meets past 120 m (or at the goal).</summary>
        private static List<int> PathRoute(Grid g, int[] paths, Vector2 a, Vector2 b, bool toNetwork)
        {
            int nx = g.nx, nz = g.nz, s = Idx(g, a), gl = Idx(g, b);
            int gx = gl % nx, gz = gl / nx;
            var cost = new float[nx * nz]; var prev = new int[nx * nz];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.MaxValue; prev[i] = -1; }
            var open = new PriorityQueue<int, float>();
            cost[s] = 0f; open.Enqueue(s, 0f);
            int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
            float H(int ix, int iz) { float ex = ix - gx, ez = iz - gz; return (float)Math.Sqrt(ex * ex + ez * ez) * Cell * 0.5f; }
            while (open.TryDequeue(out int c, out float pri))
            {
                int cx = c % nx, cz = c / nx;
                if (pri - H(cx, cz) > cost[c] + 0.01f) continue;
                if (c == gl) return Trace(prev, c);
                if (toNetwork && cost[c] > 120f && (g.road[c] || paths[c] != 0)) return Trace(prev, c);
                for (int k = 0; k < 8; k++)
                {
                    int ix = cx + dx[k], iz = cz + dz[k];
                    if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) continue;
                    int n = iz * nx + ix;
                    float len = k < 4 ? Cell : Cell * 1.4142f;
                    float grade = Math.Abs(g.h[n] - g.h[c]) / len;
                    float step = len * (1f + (grade / 0.08f) * (grade / 0.08f) + g.wander[n] * 0.8f) * (1f - 0.45f * g.forest[n]);
                    if (grade > 0.25f) step += len * 30f;
                    if (g.spawn[n]) step += len * 10f;
                    if (g.road[n] && !g.road[c]) step += len * 2f;
                    float nc = cost[c] + step;
                    if (nc >= cost[n]) continue;
                    cost[n] = nc; prev[n] = c; open.Enqueue(n, nc + H(ix, iz));
                }
            }
            return null;
        }

        private static List<int> Trace(int[] prev, int c)
        {
            var o = new List<int>();
            for (; c >= 0; c = prev[c]) o.Add(c);
            o.Reverse();
            return o;
        }

        private static Vector2[] Smooth(Grid g, List<int> cells, Vector2 first, int chaikin)
        {
            var pts = new List<Vector2>(cells.Count);
            foreach (int c in cells) pts.Add(new Vector2(g.x0 + (c % g.nx) * Cell, g.z0 + (c / g.nx) * Cell));
            pts[0] = first;
            pts = Roads.Simplify(pts, Cell * 0.6f);
            for (int i = 0; i < chaikin; i++) pts = Roads.Chaikin(pts);
            var line = Roads.Resample(pts, Roads.Step);
            return line.Length < 3 ? line : Roads.Resample(new List<Vector2>(Roads.Relax(line, 8, 1)), Roads.Step);
        }

        private static void Mark(Grid g, int[] grid, Vector2[] line, int v)
        {
            foreach (var p in line)
            {
                int c = Idx(g, p);
                if (grid[c] == 0) grid[c] = v;
            }
        }

        /// <summary>The bed: the lowest ground across the channel, never rising downstream, then the channel's depth.</summary>
        private static float[] BedLevels(MapGen gen, Vector2[] line, float half, float depth)
        {
            int n = line.Length;
            var lv = new float[n];
            float run = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var t = (line[Math.Min(i + 1, n - 1)] - line[Math.Max(i - 1, 0)]).normalized;
                var nrm = new Vector2(-t.y, t.x) * (half + 2f);
                float m = Math.Min(gen.BaseHeight(line[i].x, line[i].y), Math.Min(gen.BaseHeight(line[i].x + nrm.x, line[i].y + nrm.y), gen.BaseHeight(line[i].x - nrm.x, line[i].y - nrm.y)));
                run = Math.Min(run, m);
                lv[i] = run;
            }
            // Smoothed (a box filter keeps a falling profile falling), then sunk by the channel's depth.
            var tmp = new float[n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++) { float s = 0f; int c = 0; for (int k = Math.Max(0, i - 3); k <= Math.Min(n - 1, i + 3); k++) { s += lv[k]; c++; } tmp[i] = s / c; }
                Array.Copy(tmp, lv, n);
            }
            for (int i = 0; i < n; i++) lv[i] -= depth;
            return lv;
        }

        private static float[] PathLevels(MapGen gen, Vector2[] line)
        {
            int n = line.Length;
            var lv = new float[n];
            for (int i = 0; i < n; i++) lv[i] = gen.BaseHeight(line[i].x, line[i].y);
            var tmp = new float[n];
            for (int i = 0; i < n; i++) { float s = 0f; int c = 0; for (int k = Math.Max(0, i - 3); k <= Math.Min(n - 1, i + 3); k++) { s += lv[k]; c++; } tmp[i] = s / c; }
            return tmp;
        }

        // ---------------------------------------------------------------- water

        private static Material waterMat;

        /// <summary>Water surfaces along the streams: a ribbon per stretch, WaterDepth above the bed, cut where a road
        /// crosses (the road fills the channel there) and where the spring is still too shallow.</summary>
        public int SpawnWater(MapGen gen, float baseY, Roads roads, Transform parent)
        {
            pieces.Clear();
            if (Streams.Lines.Count == 0) return 0;
            if (waterMat == null)
            {
                var lit = Shader.Find("HDRP/Lit");
                if (lit == null) return 0;
                // HDRP/Lit with normal + mask (+ detail) maps: the combination our prop materials (AssetFolder) use and that
                // draws; normal + detail without a mask map drew with no normals at all (the stream looked like glass).
                waterMat = new Material(lit);
                waterMat.name = "BattleOverhaul stream water"; waterMat.hideFlags = HideFlags.DontUnloadUnusedAsset;
                // Neutral masks for whatever maps the donor used: mask map (metallic 0, AO 1, detail mask 1, smoothness 1),
                // no emission, no height.
                if (waterMat.HasProperty("_MaskMap")) waterMat.SetTexture("_MaskMap", Tex(new[] { new Color32(0, 255, 255, 255), new Color32(0, 255, 255, 255), new Color32(0, 255, 255, 255), new Color32(0, 255, 255, 255) }, 2, "BattleOverhaul water mask"));
                foreach (var p in new[] { "_EmissiveColorMap", "_HeightMap", "_BentNormalMap", "_CoatMaskMap", "_SpecularColorMap", "_ThicknessMap", "_AnisotropyMap", "_IridescenceMaskMap" })
                    if (waterMat.HasProperty(p)) waterMat.SetTexture(p, null);
                if (waterMat.HasProperty("_EmissiveColor")) waterMat.SetColor("_EmissiveColor", Color.black);
                if (waterMat.HasProperty("_MetallicRemapMin")) { waterMat.SetFloat("_MetallicRemapMin", 0f); waterMat.SetFloat("_MetallicRemapMax", 0f); }
                if (waterMat.HasProperty("_SmoothnessRemapMin")) { waterMat.SetFloat("_SmoothnessRemapMin", 0.9f); waterMat.SetFloat("_SmoothnessRemapMax", 0.9f); }
                if (waterMat.HasProperty("_AORemapMin")) { waterMat.SetFloat("_AORemapMin", 1f); waterMat.SetFloat("_AORemapMax", 1f); }
                waterMat.SetColor("_BaseColor", new Color(0.065f, 0.07f, 0.048f)); // a meadow stream: a little silt, brown-green
                if (waterMat.HasProperty("_Smoothness")) waterMat.SetFloat("_Smoothness", 0.9f);
                if (waterMat.HasProperty("_Metallic")) waterMat.SetFloat("_Metallic", 0f);
                try { SetupFlow(waterMat); } catch (Exception e) { FlowNote = "ripples failed: " + e.Message; }
                waterMat.EnableKeyword("_MASKMAP");
            }
            int made = 0;
            foreach (var (li, run) in WaterRuns(roads)) { Ribbon(gen, Streams.Lines[li], Streams.Levels[li], run, baseY, parent); made++; }
            return made;
        }

        /// <summary>One cross-section of the water: its level (above the map base) and how far out each edge meets the bank
        /// (along +n and -n). The level drops where a bank is lower than the stream's, so the water never floats.</summary>
        private static void Row(MapGen gen, Vector2[] line, float[] lv, int i, out Vector2 n, out float wl, out float dA, out float dB)
        {
            var t = (line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)]).normalized;
            n = new Vector2(-t.y, t.x);
            wl = lv[i] + WaterDepth;
            float topL = float.MinValue, topR = float.MinValue;
            for (float dd = StreamHalf; dd <= MaxReach; dd += 1f)
            {
                topL = Math.Max(topL, gen.Height(line[i].x + n.x * dd, line[i].y + n.y * dd));
                topR = Math.Max(topR, gen.Height(line[i].x - n.x * dd, line[i].y - n.y * dd));
            }
            wl = Math.Min(wl, Math.Min(topL, topR) - 0.15f);
            float w = wl; var p = line[i]; var nn = n;
            float Edge(float sgn)
            {
                for (float dd = 0.25f; dd <= MaxReach; dd += 0.25f)
                    if (gen.Height(p.x + nn.x * dd * sgn, p.y + nn.y * dd * sgn) >= w) return dd;
                return MaxReach;
            }
            dA = Edge(1f); dB = Edge(-1f);
        }

        /// <summary>The stretches of each stream that carry water: past the spring, off the roads.</summary>
        private IEnumerable<(int li, List<int> run)> WaterRuns(Roads roads)
        {
            for (int li = 0; li < Streams.Lines.Count; li++)
            {
                var line = Streams.Lines[li];
                var run = new List<int>();
                for (int i = 0; i <= line.Length; i++)
                {
                    bool ok = i < line.Length && i * Roads.Step > SpringFade
                              && !(roads != null && roads.Query(line[i].x, line[i].y, Roads.HalfWidth + Roads.Shoulder * 0.7f, out _, out _));
                    if (ok) { run.Add(i); continue; }
                    if (run.Count >= 3) yield return (li, new List<int>(run));
                    run.Clear();
                }
            }
        }

        /// <summary>The waterlines along both banks of every watered stretch (world XZ, smoothed) with the water level at
        /// each point (above the map base), for the bank mud.</summary>
        public List<(Vector2[] pts, float[] level)> Waterlines(MapGen gen, Roads roads)
        {
            var o = new List<(Vector2[], float[])>();
            foreach (var (li, run) in WaterRuns(roads))
            {
                var line = Streams.Lines[li]; var lv = Streams.Levels[li];
                var a = new Vector2[run.Count]; var b = new Vector2[run.Count];
                var da = new float[run.Count]; var db = new float[run.Count]; var ns = new Vector2[run.Count]; var wls = new float[run.Count];
                for (int k = 0; k < run.Count; k++) { Row(gen, line, lv, run[k], out ns[k], out wls[k], out da[k], out db[k]); }
                // The edge distances jump a little cell to cell: smooth them so the strip runs clean.
                for (int pass = 0; pass < 6; pass++)
                    for (int k = 1; k + 1 < run.Count; k++) { da[k] = (da[k - 1] + 2f * da[k] + da[k + 1]) * 0.25f; db[k] = (db[k - 1] + 2f * db[k] + db[k + 1]) * 0.25f; }
                for (int k = 0; k < run.Count; k++) { a[k] = line[run[k]] + ns[k] * da[k]; b[k] = line[run[k]] - ns[k] * db[k]; }
                o.Add((a, wls)); o.Add((b, wls));
            }
            return o;
        }

        private const int Across = 7;      // vertices across the water: room for waves to roll and the edges to lap
        private const int ChunkRows = 40;  // rows per mesh (160 m): only the stretches near the camera are animated

        private sealed class WaterPiece
        {
            public Mesh Mesh; public Vector3 Centre; public float Radius;
            public Vector3[] Rest; public float[] Along, Side;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> Buf;
        }
        private static readonly List<WaterPiece> pieces = new();

        private void Ribbon(MapGen gen, Vector2[] line, float[] lv, List<int> run, float baseY, Transform parent)
        {
            // Each row: the water level and both edges, found where the banks rise through it.
            var rowA = new List<Vector3>(); var rowB = new List<Vector3>(); var rowS = new List<float>();
            foreach (int i in run)
            {
                // Each edge tucked 0.6 m into the bank past the waterline, so lapping never shows a gap.
                Row(gen, line, lv, i, out var n, out float wl, out float dA, out float dB);
                float y = baseY + wl;
                var a = line[i] + n * (dA + 0.6f); var b = line[i] - n * (dB + 0.6f);
                rowA.Add(new Vector3(a.x, y, a.y)); rowB.Add(new Vector3(b.x, y, b.y)); rowS.Add(i * Roads.Step);
            }
            for (int r0 = 0; r0 < rowA.Count - 1; r0 += ChunkRows)
            {
                int r1 = Math.Min(rowA.Count - 1, r0 + ChunkRows);
                var v = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
                var along = new List<float>(); var side = new List<float>();
                for (int r = r0; r <= r1; r++)
                {
                    for (int c = 0; c < Across; c++)
                    {
                        float u = (float)c / (Across - 1);
                        v.Add(Vector3.Lerp(rowA[r], rowB[r], u)); nrm.Add(Vector3.up);
                        uv.Add(new Vector2(u, rowS[r] * 0.1f));
                        along.Add(rowS[r]); side.Add(u * 2f - 1f);
                    }
                    if (r > r0)
                    {
                        int s1 = (r - r0) * Across, s0 = s1 - Across;
                        for (int c = 0; c + 1 < Across; c++)
                        {
                            tri.Add(s0 + c); tri.Add(s1 + c); tri.Add(s0 + c + 1);
                            tri.Add(s0 + c + 1); tri.Add(s1 + c); tri.Add(s1 + c + 1);
                        }
                    }
                }
                var mesh = new Mesh { name = "BattleOverhaul stream" };
                mesh.MarkDynamic();
                var rest = v.ToArray();
                mesh.vertices = rest; mesh.normals = nrm.ToArray(); mesh.uv = uv.ToArray(); mesh.triangles = tri.ToArray();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                var bnd = mesh.bounds; bnd.Expand(new Vector3(0f, 0.6f, 0f)); mesh.bounds = bnd; // waves stay inside it
                var go = new GameObject(RoadProps.Marker + "stream water"); // the marker keeps it out of the navmesh
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = waterMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pieces.Add(new WaterPiece { Mesh = mesh, Centre = bnd.center, Radius = bnd.extents.magnitude, Rest = rest, Along = along.ToArray(), Side = side.ToArray(), Buf = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(rest.Length) });
            }
        }

        /// <summary>The water's surface moves: two trains of waves running downstream, and a slosh that grows towards
        /// the banks, so the waterline creeps up and down them. Only pieces within 300 m of the camera are touched.</summary>
        private static void Waves(float t)
        {
            var cam = Camera.main;
            if (cam == null || pieces.Count == 0) return;
            var cp = cam.transform.position;
            foreach (var p in pieces)
            {
                if (p.Mesh == null) continue;
                if ((p.Centre - cp).magnitude - p.Radius > 300f) continue;
                var rest = p.Rest;
                for (int k = 0; k < rest.Length; k++)
                {
                    float s = p.Along[k], u = p.Side[k], au = Math.Abs(u);
                    float y = 0.035f * Mathf.Sin(0.85f * s - 2.1f * t + 1.2f * u)
                            + 0.016f * Mathf.Sin(2.3f * s - 3.4f * t - 2.1f * u)
                            + 0.05f * au * au * au * Mathf.Sin(4.6f * t + 0.55f * s + (u > 0f ? 0f : 1.9f)); // lapping at the banks
                    var r = rest[k];
                    p.Buf[k] = new Vector3(r.x, r.y + y, r.z);
                }
                p.Mesh.vertices = p.Buf;
            }
        }

        // ---------------------------------------------------------------- moving water

        private static Texture2D rippleN, rippleD, whiteTex;

        /// <summary>
        /// Tileable water normals from a wave spectrum (the FFT method used for film and game water): random waves with a
        /// spectrum that peaks at peakCycles per tile, damped above maxCycles, inverse-transformed into exact surface
        /// slopes. The texture's v runs downstream. streaks &gt; 0 puts the energy into waves whose crests run with the
        /// current (the long flow lines on moving water); streaks &lt; 0 into crests across it (chop riding the flow).
        /// </summary>
        private static Color32[] RippleNormals(int n, int seed, float peakCycles, float maxCycles, float streaks, float slopeRms, bool detailPacked)
        {
            var rng = new System.Random(seed);
            double G() { double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble(); return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2); }
            var sxr = new double[n * n]; var sxi = new double[n * n]; var syr = new double[n * n]; var syi = new double[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int kx = i <= n / 2 ? i : i - n, ky = j <= n / 2 ? j : j - n;
                    double k = Math.Sqrt(kx * kx + ky * ky);
                    if (k < 1.0) continue;
                    double across = Math.Abs(kx) / k, along = Math.Abs(ky) / k;
                    double dir = streaks >= 0 ? 0.04 + Math.Pow(across, streaks) : 0.25 + Math.Pow(along, -streaks);
                    double p = Math.Exp(-1.25 * Math.Pow(peakCycles / k, 2)) / Math.Pow(k, 4) * dir * Math.Exp(-Math.Pow(k / maxCycles, 2));
                    double amp = Math.Sqrt(p), hr = G() * amp, hi = G() * amp;
                    // Slope = i k h.
                    sxr[j * n + i] = -kx * hi; sxi[j * n + i] = kx * hr;
                    syr[j * n + i] = -ky * hi; syi[j * n + i] = ky * hr;
                }
            Fft2(sxr, sxi, n); Fft2(syr, syi, n);
            double ss = 0; for (int i = 0; i < n * n; i++) ss += sxr[i] * sxr[i] + syr[i] * syr[i];
            double scale = slopeRms / Math.Max(1e-12, Math.Sqrt(ss / (n * n)));
            var o = new Color32[n * n];
            for (int i = 0; i < n * n; i++)
            {
                var v = new Vector3((float)(-sxr[i] * scale), (float)(-syr[i] * scale), 1f).normalized;
                byte nx = (byte)(v.x * 127.5f + 127.5f), ny = (byte)(v.y * 127.5f + 127.5f);
                // Detail map: R albedo (0.5 = none), G normal y, B smoothness (0.5 = none), A normal x.
                o[i] = detailPacked ? new Color32(128, ny, 128, nx) : new Color32(nx, ny, (byte)(v.z * 127.5f + 127.5f), 255);
            }
            return o;
        }

        /// <summary>In-place 2D FFT (n a power of two): rows, then columns.</summary>
        private static void Fft2(double[] re, double[] im, int n)
        {
            var r = new double[n]; var m = new double[n];
            for (int y = 0; y < n; y++)
            {
                Array.Copy(re, y * n, r, 0, n); Array.Copy(im, y * n, m, 0, n);
                Fft(r, m); Array.Copy(r, 0, re, y * n, n); Array.Copy(m, 0, im, y * n, n);
            }
            for (int x = 0; x < n; x++)
            {
                for (int y = 0; y < n; y++) { r[y] = re[y * n + x]; m[y] = im[y * n + x]; }
                Fft(r, m);
                for (int y = 0; y < n; y++) { re[y * n + x] = r[y]; im[y * n + x] = m[y]; }
            }
        }

        private static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double a = 2 * Math.PI / len; double wr = Math.Cos(a), wi = Math.Sin(a);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int p = i + k, q = p + len / 2;
                        double tr = re[q] * cr - im[q] * ci, ti = re[q] * ci + im[q] * cr;
                        re[q] = re[p] - tr; im[q] = im[p] - ti; re[p] += tr; im[p] += ti;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
        }

        private static Texture2D Tex(Color32[] px, int n, string name)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.DontUnloadUnusedAsset };
            t.SetPixels32(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(px));
            t.Apply(true);
            return t;
        }

        private static void SetupFlow(Material m)
        {
            rippleN ??= Tex(RippleNormals(512, 811, 3f, 11f, 24f, 0.16f, false), 512, "BattleOverhaul ripples");
            rippleD ??= Tex(RippleNormals(256, 977, 6f, 15f, -2f, 0.1f, true), 256, "BattleOverhaul ripple detail");
            whiteTex ??= Tex(new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) }, 2, "BattleOverhaul white");
            if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", whiteTex);
            if (m.HasProperty("_NormalMap")) { m.SetTexture("_NormalMap", rippleN); m.EnableKeyword("_NORMALMAP"); m.EnableKeyword("_NORMALMAP_TANGENT_SPACE"); }
            if (m.HasProperty("_NormalScale")) m.SetFloat("_NormalScale", 0.5f);
            if (m.HasProperty("_DetailMap")) { m.SetTexture("_DetailMap", rippleD); m.EnableKeyword("_DETAIL_MAP"); }
            if (m.HasProperty("_DetailNormalScale")) m.SetFloat("_DetailNormalScale", 0.6f);
            if (m.HasProperty("_DetailAlbedoScale")) m.SetFloat("_DetailAlbedoScale", 0f);
            if (m.HasProperty("_DetailSmoothnessScale")) m.SetFloat("_DetailSmoothnessScale", 0f);
            FlowNote = $"ripples: normal {(m.HasProperty("_NormalMap") ? "on" : "none")}, detail {(m.HasProperty("_DetailMap") ? "on" : "none")}";
        }

        public static string FlowNote = "";

        /// <summary>Per frame (HouseDamage.Update): the two ripple layers drift downstream at different speeds (the ribbon's
        /// v runs from source to mouth, one unit per 10 m), the detail layer slightly across too, so the surface never
        /// reads as one sliding sheet.</summary>
        public static void Tick()
        {
            if (waterMat == null || Current == null) return;
            float t = Time.time;
            // Main: 2.8 m ripples moving 0.45 m/s. Detail: 1.6 m ripples at 0.3 m/s with a slow sideways sway.
            waterMat.SetVector("_BaseColorMap_ST", new Vector4(0.9f, 10f / 5.5f, 0f, -t * 0.45f / 5.5f));
            waterMat.SetVector("_DetailMap_ST", new Vector4(1.5f, 10f / 3.2f, Mathf.Sin(t * 0.21f) * 0.08f, -t * 0.3f / 3.2f));
            Waves(t);
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
