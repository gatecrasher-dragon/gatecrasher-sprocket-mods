using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Generated road network. Nodes are the spawn groups plus a few waypoints and map exits; edges are a minimum spanning
    /// tree plus a few loops, each routed by A* over the terrain (grade-penalised, merging into roads already laid, which
    /// makes T-junctions). Each road gets a smoothed height profile; MapGen.Height blends the terrain to it, so the
    /// heightmap, spawns, trees and navmesh all see the same levelled road bed.
    /// </summary>
    internal sealed partial class Roads
    {
        public static Roads Current;

        public const float HalfWidth = 3.5f, Shoulder = 14f, Step = 4f;
        public const float DitchDepth = 0.5f, DitchOffset = 1.9f, DitchHalf = 1.5f, DitchEndFade = 18f;
        public const float Raise = 0.18f; // road surface above the verge (MapGen); the gravel border slopes down from it
        public const int NavArea = 12;
        public float BaseY;

        public readonly List<Vector2[]> Lines = new();
        public readonly List<float[]> Levels = new(); // road surface, metres above the map's base level, per point
        private readonly Dictionary<long, List<int>> buckets = new();
        private const float Bucket = 32f;

        public float Length
        {
            get { float n = 0f; foreach (var l in Lines) n += (l.Length - 1) * Step; return n; }
        }

        // ---------------------------------------------------------------- query

        /// <summary>Distance to the nearest road centreline within reach, and the road level there.</summary>
        /// <summary>Set by Query: the nearest centreline point, and how far along the road it is from that road's nearer end.</summary>
        public Vector2 LastPoint;
        public float LastEndDist;
        public int LastLine, LastSeg; public float LastT;

        public bool Query(float x, float z, float reach, out float dist, out float level)
        {
            dist = float.MaxValue; level = 0f;
            int bx0 = (int)Math.Floor((x - reach) / Bucket), bx1 = (int)Math.Floor((x + reach) / Bucket);
            int bz0 = (int)Math.Floor((z - reach) / Bucket), bz1 = (int)Math.Floor((z + reach) / Bucket);
            float best = reach * reach;
            bool found = false;
            for (int bz = bz0; bz <= bz1; bz++)
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    if (!buckets.TryGetValue(Key(bx, bz), out var list)) continue;
                    foreach (int id in list)
                    {
                        int li = id >> 16, si = id & 0xFFFF;
                        var p = Lines[li];
                        Vector2 a = p[si], b = p[si + 1];
                        float abx = b.x - a.x, abz = b.y - a.y;
                        float len2 = abx * abx + abz * abz;
                        float t = len2 > 1e-6f ? Math.Clamp(((x - a.x) * abx + (z - a.y) * abz) / len2, 0f, 1f) : 0f;
                        float px = a.x + abx * t - x, pz = a.y + abz * t - z;
                        float d2 = px * px + pz * pz;
                        if (d2 >= best) continue;
                        best = d2; found = true;
                        LastPoint = new Vector2(a.x + abx * t, a.y + abz * t);
                        LastEndDist = Math.Min((si + t) * Step, (p.Length - 1 - si - t) * Step);
                        LastLine = li; LastSeg = si; LastT = t;
                        var lv = Levels[li];
                        level = lv[si] + (lv[si + 1] - lv[si]) * t;
                    }
                }
            if (found) dist = (float)Math.Sqrt(best);
            return found;
        }

        private static long Key(int bx, int bz) => ((long)bx << 32) ^ (uint)bz;

        internal void Add(Vector2[] pts, float[] lv)
        {
            int li = Lines.Count;
            Lines.Add(pts);
            Levels.Add(lv);
            float pad = HalfWidth + Shoulder;
            for (int s = 0; s + 1 < pts.Length; s++)
            {
                Vector2 a = pts[s], b = pts[s + 1];
                int bx0 = (int)Math.Floor((Math.Min(a.x, b.x) - pad) / Bucket), bx1 = (int)Math.Floor((Math.Max(a.x, b.x) + pad) / Bucket);
                int bz0 = (int)Math.Floor((Math.Min(a.y, b.y) - pad) / Bucket), bz1 = (int)Math.Floor((Math.Max(a.y, b.y) + pad) / Bucket);
                for (int bz = bz0; bz <= bz1; bz++)
                    for (int bx = bx0; bx <= bx1; bx++)
                    {
                        long k = Key(bx, bz);
                        if (!buckets.TryGetValue(k, out var l)) buckets[k] = l = new List<int>();
                        l.Add((li << 16) | s);
                    }
            }
        }

        // ---------------------------------------------------------------- build

        private const float Cell = 10f;

        public static Roads Build(MapGen gen, (float x0, float z0, float x1, float z1) area, List<(float x, float z)> spawns, System.Random rng, out string report)
        {
            var r = new Roads();
            float x0 = area.x0 + 20f, z0 = area.z0 + 20f, x1 = area.x1 - 20f, z1 = area.z1 - 20f;
            int nx = Math.Max(4, (int)((x1 - x0) / Cell) + 1), nz = Math.Max(4, (int)((z1 - z0) / Cell) + 1);
            var h = new float[nx * nz];
            var wander = new float[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float wx = x0 + i * Cell, wz = z0 + j * Cell;
                    h[j * nx + i] = gen.BaseHeight(wx, wz);
                    wander[j * nx + i] = gen.Noise(wx, wz, 160f, 21.7f);
                }

            // Nodes: spawn groups (single-link within 150 m), waypoints on gentle ground, exits on the area edge.
            var nodes = new List<Vector2>();
            var groupOf = new int[spawns.Count];
            for (int a = 0; a < spawns.Count; a++) groupOf[a] = a;
            int Find(int a) { while (groupOf[a] != a) a = groupOf[a] = groupOf[groupOf[a]]; return a; }
            for (int a = 0; a < spawns.Count; a++)
                for (int b = a + 1; b < spawns.Count; b++)
                {
                    float dx = spawns[a].x - spawns[b].x, dz = spawns[a].z - spawns[b].z;
                    if (dx * dx + dz * dz < 150f * 150f) groupOf[Find(a)] = Find(b);
                }
            var sums = new Dictionary<int, (float x, float z, int n)>();
            for (int a = 0; a < spawns.Count; a++)
            {
                int g = Find(a);
                sums.TryGetValue(g, out var s);
                sums[g] = (s.x + spawns[a].x, s.z + spawns[a].z, s.n + 1);
            }
            foreach (var s in sums.Values)
            {
                var c = new Vector2(Math.Clamp(s.x / s.n, x0, x1), Math.Clamp(s.z / s.n, z0, z1));
                nodes.Add(c);
            }
            int spawnNodes = nodes.Count;
            float km2 = (x1 - x0) * (z1 - z0) / 1e6f;
            float dens = Math.Clamp(Plugin.GenRoadDensity?.Value ?? 1f, 0.25f, 2f);   // 1 = the original network
            int waypoints = Math.Clamp((int)Math.Round(km2 * 1.5f * dens), dens >= 1f ? 2 : 1, (int)Math.Round(10f * Math.Max(1f, dens) * Math.Max(1f, km2 / 16f)));   // the cap grows past a 4 km map
            for (int w = 0; w < waypoints; w++)
            {
                Vector2 best = default; float bestScore = float.MaxValue;
                for (int tries = 0; tries < 12; tries++)
                {
                    var p = new Vector2(x0 + 120f + (float)rng.NextDouble() * Math.Max(1f, x1 - x0 - 240f), z0 + 120f + (float)rng.NextDouble() * Math.Max(1f, z1 - z0 - 240f));
                    float near = float.MaxValue;
                    foreach (var n in nodes) near = Math.Min(near, (n - p).magnitude);
                    float slope = Math.Abs(gen.BaseHeight(p.x + 10f, p.y) - gen.BaseHeight(p.x - 10f, p.y)) + Math.Abs(gen.BaseHeight(p.x, p.y + 10f) - gen.BaseHeight(p.x, p.y - 10f));
                    float score = slope * 20f - Math.Min(near, 500f);
                    if (score < bestScore) { bestScore = score; best = p; }
                }
                nodes.Add(best);
            }
            int exits = Math.Max(1, (int)Math.Round((km2 > 2.5f ? 3 : 2) * dens));
            var exitNodes = new List<Vector2>();
            for (int e = 0; e < exits; e++)
            {
                float t = (float)rng.NextDouble();
                int side = (e + rng.Next(4)) % 4;
                exitNodes.Add(side switch
                {
                    0 => new Vector2(x0 + t * (x1 - x0), z0),
                    1 => new Vector2(x0 + t * (x1 - x0), z1),
                    2 => new Vector2(x0, z0 + t * (z1 - z0)),
                    _ => new Vector2(x1, z0 + t * (z1 - z0)),
                });
            }

            // Edges: minimum spanning tree over spawn groups and waypoints, a few loops, then each exit to its nearest node.
            var edges = new List<(int a, int b)>();
            int N = nodes.Count;
            var inTree = new bool[N];
            var bestD = new float[N];
            var from = new int[N];
            for (int i = 0; i < N; i++) { bestD[i] = float.MaxValue; from[i] = -1; }
            if (N > 0) bestD[0] = 0f;
            for (int k = 0; k < N; k++)
            {
                int u = -1;
                for (int i = 0; i < N; i++) if (!inTree[i] && (u < 0 || bestD[i] < bestD[u])) u = i;
                inTree[u] = true;
                if (from[u] >= 0) edges.Add((from[u], u));
                for (int i = 0; i < N; i++)
                {
                    float d = (nodes[i] - nodes[u]).magnitude;
                    if (!inTree[i] && d < bestD[i]) { bestD[i] = d; from[i] = u; }
                }
            }
            var extra = new List<(float d, int a, int b)>();
            for (int a = 0; a < N; a++)
                for (int b = a + 1; b < N; b++)
                    if (!edges.Contains((a, b)) && !edges.Contains((b, a))) extra.Add(((nodes[a] - nodes[b]).magnitude, a, b));
            extra.Sort((p, q) => p.d.CompareTo(q.d));
            int loops = (int)Math.Round(Math.Max(1, N / 4) * dens);
            for (int k = 0; k < Math.Min(loops, extra.Count); k++) edges.Add((extra[k].a, extra[k].b));

            // Route in the order the tree grew from the first spawn group, each link from its new node towards the network: every
            // road a route can merge into is already connected to the rest, so merging never strands a piece. Loops come last.
            var routes = new List<(Vector2 a, Vector2 b)>();
            foreach (var (a, b) in edges) routes.Add((nodes[b], nodes[a]));
            foreach (var e in exitNodes)
            {
                int best = 0;
                for (int i = 1; i < N; i++) if ((nodes[i] - e).sqrMagnitude < (nodes[best] - e).sqrMagnitude) best = i;
                if (N > 0) routes.Add((e, nodes[best]));
            }

            var roadId = new int[nx * nz]; // 0: none, else road index + 1
            int routed = 0, failed = 0;
            foreach (var (a, b) in routes)
            {
                var cells = AStar(h, wander, roadId, nx, nz, x0, z0, a, b);
                if (cells == null || cells.Count < 2) { failed++; continue; }
                var pts = new List<Vector2>(cells.Count);
                foreach (int c in cells) pts.Add(new Vector2(x0 + (c % nx) * Cell, z0 + (c / nx) * Cell));
                pts[0] = Clamp(a, x0, z0, x1, z1);
                bool joined = roadId[cells[^1]] != 0;
                if (!joined) pts[^1] = Clamp(b, x0, z0, x1, z1);
                // A junction: run on to the other road's centreline, so the two beds meet and neither ditch crosses the mouth.
                else if (r.Query(pts[^1].x, pts[^1].y, Cell * 2.5f, out _, out _)) pts.Add(r.LastPoint);
                // The grid path zigzags at 45°: drop the staircase, round the corners, then relax the line so bends
                // become sweeping curves (ends stay put, so junctions still meet the other road).
                var line = Resample(Chaikin(Chaikin(Chaikin(Simplify(pts, Cell * 0.7f)))), Step);
                line = Resample(new List<Vector2>(Relax(line, 24, joined ? 2 : 1)), Step);
                if (line.Length < 2) { failed++; continue; }
                var lv = Profile(gen, line);
                // Ends that meet a road already laid take its level, eased in over 80 m.
                PinEnd(r, lv, line, 0, 1);
                PinEnd(r, lv, line, line.Length - 1, -1);
                r.Add(line, lv);
                foreach (var p in line)
                {
                    int ci = (int)Math.Round((p.x - x0) / Cell), cj = (int)Math.Round((p.y - z0) / Cell);
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int ii = ci + di, jj = cj + dj;
                            if (ii >= 0 && jj >= 0 && ii < nx && jj < nz && roadId[jj * nx + ii] == 0) roadId[jj * nx + ii] = r.Lines.Count;
                        }
                }
                routed++;
            }
            var ends = new List<string>();
            foreach (var (a, b) in routes) ends.Add($"({a.x:0},{a.y:0})-({b.x:0},{b.y:0})");
            foreach (var l in r.Lines) ends.Add($"[{l[0].x:0},{l[0].y:0} to {l[^1].x:0},{l[^1].y:0} {l.Length * Step:0} m]");
            Plugin.Logger.LogInfo("Roads debug: " + string.Join(" ", ends));
            report = $"{r.Lines.Count} roads, {r.Length / 1000f:0.0} km: {spawnNodes} spawn groups, {waypoints} waypoints, {exitNodes.Count} exits, {edges.Count} links ({routed} routed, {failed} failed)";
            return r;
        }

        private static Vector2 Clamp(Vector2 p, float x0, float z0, float x1, float z1) => new(Math.Clamp(p.x, x0, x1), Math.Clamp(p.y, z0, z1));

        private static void PinEnd(Roads r, float[] lv, Vector2[] line, int end, int dir)
        {
            if (!r.Query(line[end].x, line[end].y, HalfWidth + 2f, out _, out float target)) return;
            float delta = target - lv[end];
            int span = (int)(80f / Step);
            for (int k = 0; k <= span; k++)
            {
                int i = end + dir * k;
                if (i < 0 || i >= lv.Length) break;
                float w = 1f - (float)k / span;
                lv[i] += delta * w * w * (3f - 2f * w);
            }
        }

        /// <summary>Terrain level along the line, smoothed over about 60 m so the road rides the hills gently.</summary>
        private static float[] Profile(MapGen gen, Vector2[] line)
        {
            int n = line.Length;
            var lv = new float[n];
            for (int i = 0; i < n; i++) lv[i] = gen.BaseHeight(line[i].x, line[i].y);
            var tmp = new float[n];
            const int R = 8; // +-32 m
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    float s = 0f; int c = 0;
                    for (int k = Math.Max(0, i - R); k <= Math.Min(n - 1, i + R); k++) { s += lv[k]; c++; }
                    tmp[i] = s / c;
                }
                Array.Copy(tmp, lv, n);
            }
            return lv;
        }

        /// <summary>Ramer–Douglas–Peucker: keeps the points that matter for the route's shape.</summary>
        internal static List<Vector2> Simplify(List<Vector2> p, float eps)
        {
            if (p.Count < 3) return p;
            var keep = new bool[p.Count];
            keep[0] = keep[^1] = true;
            var stack = new Stack<(int a, int b)>();
            stack.Push((0, p.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                float best = -1f; int bi = -1;
                var ab = p[b] - p[a];
                float len = ab.magnitude;
                for (int i = a + 1; i < b; i++)
                {
                    float d = len < 1e-4f ? (p[i] - p[a]).magnitude : Math.Abs(ab.x * (p[i].y - p[a].y) - ab.y * (p[i].x - p[a].x)) / len;
                    if (d > best) { best = d; bi = i; }
                }
                if (bi >= 0 && best > eps) { keep[bi] = true; stack.Push((a, bi)); stack.Push((bi, b)); }
            }
            var o = new List<Vector2>();
            for (int i = 0; i < p.Count; i++) if (keep[i]) o.Add(p[i]);
            return o;
        }

        /// <summary>Laplacian relaxation: each point moves halfway to its neighbours' midpoint; the first and last
        /// <paramref name="pin"/> points stay.</summary>
        internal static Vector2[] Relax(Vector2[] p, int iterations, int pin)
        {
            var a = (Vector2[])p.Clone();
            var b = new Vector2[a.Length];
            for (int it = 0; it < iterations; it++)
            {
                for (int i = 0; i < a.Length; i++)
                    b[i] = i < pin || i >= a.Length - pin ? a[i] : Vector2.Lerp(a[i], (a[i - 1] + a[i + 1]) * 0.5f, 0.5f);
                (a, b) = (b, a);
            }
            return a;
        }

        internal static List<Vector2> Chaikin(List<Vector2> p)
        {
            if (p.Count < 3) return p;
            var o = new List<Vector2>(p.Count * 2) { p[0] };
            for (int i = 0; i + 1 < p.Count; i++)
            {
                o.Add(Vector2.Lerp(p[i], p[i + 1], 0.25f));
                o.Add(Vector2.Lerp(p[i], p[i + 1], 0.75f));
            }
            o.Add(p[^1]);
            return o;
        }

        internal static Vector2[] Resample(List<Vector2> p, float step)
        {
            var o = new List<Vector2> { p[0] };
            float carry = 0f;
            for (int i = 0; i + 1 < p.Count; i++)
            {
                Vector2 a = p[i], b = p[i + 1];
                float len = (b - a).magnitude;
                float t = step - carry;
                while (t <= len) { o.Add(Vector2.Lerp(a, b, t / len)); t += step; }
                carry = len - (t - step);
            }
            if ((o[^1] - p[^1]).magnitude > step * 0.3f) o.Add(p[^1]);
            return o.ToArray();
        }

        /// <summary>8-way A* over the coarse grid. Steep grades cost dearly; roads already laid are cheap and end the search.</summary>
        private static List<int> AStar(float[] h, float[] wander, int[] roadId, int nx, int nz, float x0, float z0, Vector2 a, Vector2 b)
        {
            int Idx(Vector2 p) => Math.Clamp((int)Math.Round((p.y - z0) / Cell), 0, nz - 1) * nx + Math.Clamp((int)Math.Round((p.x - x0) / Cell), 0, nx - 1);
            int s = Idx(a), g = Idx(b);
            int gx = g % nx, gz = g / nx, sx = s % nx, sz = s / nx;
            // Roads at the start are where this one leaves from: no discount along them and no merging into them.
            var own = new HashSet<int>();
            for (int dj = -4; dj <= 4; dj++)
                for (int di = -4; di <= 4; di++)
                {
                    int ii = sx + di, jj = sz + dj;
                    if (ii >= 0 && jj >= 0 && ii < nx && jj < nz && roadId[jj * nx + ii] != 0) own.Add(roadId[jj * nx + ii]);
                }
            bool Other(int cell) => roadId[cell] != 0 && !own.Contains(roadId[cell]);
            var cost = new float[nx * nz];
            var prev = new int[nx * nz];
            for (int i = 0; i < cost.Length; i++) { cost[i] = float.MaxValue; prev[i] = -1; }
            var open = new PriorityQueue<int, float>();
            cost[s] = 0f;
            open.Enqueue(s, 0f);
            int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (open.TryDequeue(out int c, out float pri))
            {
                int cx = c % nx, cz = c / nx;
                if (c == g) return Trace(prev, c);
                // Merge: a road already laid, away from the start's own neighbourhood, ends the route (a junction).
                if (Other(c)) return Trace(prev, c);
                float hc = pri - Heur(cx, cz, gx, gz);
                if (hc > cost[c] + 0.01f) continue;
                for (int k = 0; k < 8; k++)
                {
                    int ix = cx + dx[k], iz = cz + dz[k];
                    if (ix < 0 || iz < 0 || ix >= nx || iz >= nz) continue;
                    int n = iz * nx + ix;
                    float len = k < 4 ? Cell : Cell * 1.4142f;
                    float grade = Math.Abs(h[n] - h[c]) / len;
                    float step = len * (1f + (grade / 0.05f) * (grade / 0.05f) * 1.5f + wander[n] * 0.6f);
                    if (grade > 0.14f) step += len * 40f;
                    if (Other(n)) step *= 0.35f;
                    float nc = cost[c] + step;
                    if (nc >= cost[n]) continue;
                    cost[n] = nc; prev[n] = c;
                    open.Enqueue(n, nc + Heur(ix, iz, gx, gz));
                }
            }
            return null;
        }

        private static float Heur(int x, int z, int gx, int gz)
        {
            float dx = x - gx, dz = z - gz;
            return (float)Math.Sqrt(dx * dx + dz * dz) * Cell * 0.35f; // below the cheapest step (merged road), so admissible
        }

        private static List<int> Trace(int[] prev, int c)
        {
            var o = new List<int>();
            for (; c >= 0; c = prev[c]) o.Add(c);
            o.Reverse();
            return o;
        }

        // ---------------------------------------------------------------- navmesh

        /// <summary>One box per ~12 m of road, marking it as the road area.</summary>
        public IEnumerable<(Vector3 centre, Quaternion rot, Vector3 size)> NavBoxes(float baseY)
        {
            foreach (var (line, lv) in Zip())
                for (int i = 0; i + 3 < line.Length; i += 3)
                {
                    Vector2 a = line[i], b = line[i + 3];
                    var d = b - a;
                    float len = d.magnitude;
                    if (len < 0.5f) continue;
                    var mid = (a + b) * 0.5f;
                    float y = baseY + (lv[i] + lv[i + 3]) * 0.5f;
                    yield return (new Vector3(mid.x, y, mid.y), Quaternion.LookRotation(new Vector3(d.x, 0f, d.y)), new Vector3(HalfWidth * 2f + 1f, 8f, len + 2f));
                }
        }

        private IEnumerable<(Vector2[] line, float[] lv)> Zip()
        {
            for (int i = 0; i < Lines.Count; i++) yield return (Lines[i], Levels[i]);
        }
    }
}
