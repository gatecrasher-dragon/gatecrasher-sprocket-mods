using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace PlateFixes
{
    /// <summary>
    /// Cleans the mesh a boolean cut leaves behind. A cutter that crosses a plate close to an existing corner makes a new
    /// point a fraction of a millimetre from it; the two stay separate and a sliver face sits between them (zero area,
    /// three faces on one edge, neighbours that disagree on their outside). The game then picks and highlights that
    /// structure wrongly.
    /// The clean-up merges each new point into a point within the weld distance (an original point stays where it was;
    /// two original points are never merged), drops the faces that collapse, and renumbers vertices, edges, the faces'
    /// thicken edge indices ("te": 16 bits a corner, into the edge list) and the rivet nodes' faces.
    /// Plain data only (the blueprint's mesh JSON), so it runs outside the game as well.
    /// </summary>
    internal static class CutCleanup
    {
        internal struct Report { public int Welded, Faces, Corners, Vertices, Edges, Rivets; public bool Any => Welded + Faces + Corners > 0; }

        private static double D(JsonNode n) => double.Parse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
        private static int I(JsonNode n) => (int)Math.Round(D(n));
        private static ulong U(JsonNode n)
        {
            string s = n?.ToJsonString() ?? "0";
            if (ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong u)) return u;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return unchecked((ulong)l);
            return (ulong)D(n);
        }

        /// <summary>The positions of a mesh, as a set: what counts as "already there" for the next clean-up.</summary>
        internal static HashSet<(float, float, float)> Positions(JsonObject meshData)
        {
            var set = new HashSet<(float, float, float)>();
            var v = meshData?["mesh"]?["vertices"]?.AsArray();
            if (v == null) return set;
            for (int i = 0; i + 2 < v.Count; i += 3) set.Add(((float)D(v[i]), (float)D(v[i + 1]), (float)D(v[i + 2])));
            return set;
        }

        private sealed class Face
        {
            public List<int> V = new(); public List<JsonNode> T = new(); public List<byte> Mode = new(); public List<ushort> Edge = new();
            public JsonObject Source; public bool Trimmed; public int Old;
        }

        internal static Report Clean(JsonObject meshData, HashSet<(float, float, float)> before, double weld)
        {
            var report = new Report();
            var mesh = meshData?["mesh"]?.AsObject();
            if (mesh == null || weld <= 0) return report;
            var vj = mesh["vertices"].AsArray();
            int nv = vj.Count / 3;
            var p = new double[nv * 3];
            for (int i = 0; i < nv * 3; i++) p[i] = D(vj[i]);
            var old = new bool[nv];
            for (int i = 0; i < nv; i++) old[i] = before != null && before.Contains(((float)p[3 * i], (float)p[3 * i + 1], (float)p[3 * i + 2]));

            // ---- weld: a new point joins a point within reach; an original point is the one that stays
            var to = Enumerable.Range(0, nv).ToArray();
            int Root(int i) { while (to[i] != i) i = to[i] = to[to[i]]; return i; }
            var order = Enumerable.Range(0, nv).OrderBy(i => p[3 * i]).ToArray();
            double w2 = weld * weld;
            for (int a = 0; a < nv; a++)
            {
                int i = order[a];
                for (int b = a + 1; b < nv; b++)
                {
                    int k = order[b];
                    double dx = p[3 * k] - p[3 * i];
                    if (dx > weld) break;
                    if (old[i] && old[k]) continue;
                    double dy = p[3 * k + 1] - p[3 * i + 1], dz = p[3 * k + 2] - p[3 * i + 2];
                    if (dx * dx + dy * dy + dz * dz > w2) continue;
                    int ri = Root(i), rk = Root(k);
                    if (ri == rk) continue;
                    if (old[ri] && old[rk]) continue;   // would pull two original points together through a new one
                    int keep = old[ri] ? ri : old[rk] ? rk : Math.Min(ri, rk), gone = keep == ri ? rk : ri;
                    to[gone] = keep;
                    report.Welded++;
                }
            }

            // ---- faces
            var fj = mesh["faces"].AsArray();
            var ej = mesh["edges"].AsArray();
            int ne = ej.Count / 2;
            var faces = new List<Face>();
            var seen = new HashSet<string>();
            var faceMap = new int[fj.Count];
            for (int fi = 0; fi < fj.Count; fi++)
            {
                faceMap[fi] = -1;
                var src = fj[fi].AsObject();
                var v = src["v"].AsArray(); var t = src["t"].AsArray();
                ulong tm = U(src["tm"]), te = U(src["te"]);
                var f = new Face { Source = src, Old = fi };
                for (int c = 0; c < v.Count; c++)
                {
                    int r = Root(I(v[c]));
                    if (f.V.Count > 0 && f.V[^1] == r) { f.Trimmed = true; continue; }
                    f.V.Add(r); f.T.Add(t[c]);
                    f.Mode.Add(c < 4 ? (byte)(tm >> (8 * c)) : (byte)0);
                    f.Edge.Add(c < 4 ? (ushort)(te >> (16 * c)) : (ushort)0);
                }
                if (f.V.Count > 1 && f.V[0] == f.V[^1])
                {
                    int last = f.V.Count - 1;
                    f.V.RemoveAt(last); f.T.RemoveAt(last); f.Mode.RemoveAt(last); f.Edge.RemoveAt(last); f.Trimmed = true;
                }
                if (f.V.Count < 3 || f.V.Distinct().Count() != f.V.Count || Area(f.V, p) < 1e-8) { report.Faces++; continue; }
                string key = string.Join(",", f.V.OrderBy(x => x));
                if (!seen.Add(key)) { report.Faces++; continue; }
                if (f.Trimmed) report.Corners++;
                faceMap[fi] = faces.Count;
                faces.Add(f);
            }
            if (!report.Any) return report;

            // ---- vertices in use, renumbered
            var used = new bool[nv];
            foreach (var f in faces) foreach (int i in f.V) used[i] = true;
            var vmap = new int[nv];
            var vout = new JsonArray();
            int nn = 0;
            for (int i = 0; i < nv; i++)
            {
                if (!used[i]) { vmap[i] = -1; continue; }
                vmap[i] = nn++;
                for (int c = 0; c < 3; c++) vout.Add(JsonNode.Parse(vj[3 * i + c].ToJsonString()));
            }
            report.Vertices = nv - nn;

            // ---- edges: each old edge still on a face keeps its flag and its order; duplicates fold into the first
            static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
            var need = new HashSet<(int, int)>();
            foreach (var f in faces) for (int c = 0; c < f.V.Count; c++) need.Add(Key(f.V[c], f.V[(c + 1) % f.V.Count]));
            var flagsIn = mesh["edgeFlags"]?.AsArray();
            var eout = new JsonArray(); var flagsOut = new JsonArray();
            var index = new Dictionary<(int, int), int>();
            var emap = new int[ne];
            var oldKey = new (int, int)[ne];
            for (int i = 0; i < ne; i++)
            {
                int a = Root(I(ej[2 * i])), b = Root(I(ej[2 * i + 1]));
                var k = oldKey[i] = Key(a, b);
                if (a == b || !need.Contains(k)) { emap[i] = -1; continue; }
                if (index.TryGetValue(k, out int have)) { emap[i] = have; continue; }
                emap[i] = index[k] = eout.Count / 2;
                eout.Add(vmap[a]); eout.Add(vmap[b]);
                flagsOut.Add(flagsIn != null && i < flagsIn.Count ? JsonNode.Parse(flagsIn[i].ToJsonString()) : 0);
            }
            foreach (var k in need)
            {
                if (index.ContainsKey(k)) continue;
                index[k] = eout.Count / 2;
                eout.Add(vmap[k.Item1]); eout.Add(vmap[k.Item2]); flagsOut.Add(0);
            }
            report.Edges = ne - eout.Count / 2;

            // ---- faces out
            var fout = new JsonArray();
            foreach (var f in faces)
            {
                var o = new JsonObject();
                o["v"] = new JsonArray(f.V.Select(i => (JsonNode)vmap[i]).ToArray());
                o["t"] = new JsonArray(f.T.Select(x => JsonNode.Parse(x.ToJsonString())).ToArray());
                ulong tm = 0, te = 0;
                for (int c = 0; c < f.V.Count && c < 4; c++)
                {
                    tm |= (ulong)f.Mode[c] << (8 * c);
                    int e = f.Edge[c];
                    int moved = e < ne ? emap[e] : -1;
                    // An edge that went: the corner falls back to its own leading edge when it pointed at a real one.
                    if (moved < 0 && e != 0 && e < ne) moved = index.TryGetValue(Key(f.V[c], f.V[(c + 1) % f.V.Count]), out int own) ? own : 0;
                    if (moved < 0) moved = 0;
                    te |= (ulong)(ushort)moved << (16 * c);
                }
                o["tm"] = tm;
                o["te"] = te;
                fout.Add(o);
            }

            // ---- rivets follow their face; one on a dropped or re-cornered face goes
            var nodes = meshData["rivets"]?["nodes"]?.AsArray();
            if (nodes != null && nodes.Count > 0)
            {
                var keep = new List<JsonObject>(); var nodeMap = new int[nodes.Count];
                for (int i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i].AsObject();
                    int face = n["face"] != null ? I(n["face"]) : -1;
                    int now = face >= 0 && face < faceMap.Length ? faceMap[face] : -1;
                    if (now < 0 || faces[now].Trimmed) { nodeMap[i] = -1; report.Rivets++; continue; }
                    nodeMap[i] = keep.Count;
                    var copy = JsonNode.Parse(n.ToJsonString()).AsObject();
                    copy["face"] = now;
                    keep.Add(copy);
                }
                foreach (var n in keep)
                    foreach (string link in new[] { "next", "prev" })
                    {
                        if (n[link] == null) continue;
                        int at = I(n[link]);
                        n[link] = at >= 0 && at < nodeMap.Length ? nodeMap[at] : -1;
                    }
                meshData["rivets"]["nodes"] = new JsonArray(keep.Cast<JsonNode>().ToArray());
            }

            mesh["vertices"] = vout;
            mesh["edges"] = eout;
            mesh["edgeFlags"] = flagsOut;
            mesh["faces"] = fout;
            return report;
        }

        private static double Area(List<int> v, double[] p)
        {
            double area = 0;
            int o = v[0];
            for (int i = 1; i + 1 < v.Count; i++)
            {
                int b = v[i], c = v[i + 1];
                double ux = p[3 * b] - p[3 * o], uy = p[3 * b + 1] - p[3 * o + 1], uz = p[3 * b + 2] - p[3 * o + 2];
                double wx = p[3 * c] - p[3 * o], wy = p[3 * c + 1] - p[3 * o + 1], wz = p[3 * c + 2] - p[3 * o + 2];
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                area += Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
            }
            return area;
        }
    }
}
