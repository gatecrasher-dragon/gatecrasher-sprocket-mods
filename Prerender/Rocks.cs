using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Prerender.Road;
using Geo = Prerender.Road.RoadProps.Geo;

namespace Prerender.Rocks
{
    // Scanned boulders from Poly Haven (CC0): the glTF proxy mesh reduced by quadric edge collapse (UV seams and open
    // edges kept, so the scan's own textures still fit), a coarser copy as the collider, and the three scans' maps
    // packed into one atlas (RockAtlas). The colour is pulled toward a cool grey so they sit in a central European meadow.
    //   MeadowRock_0n.obj, MeadowRock_0n_col.obj
    // Run: dotnet run -c Release -- <out folder> rocks <BattleOverhaul\AssetSource folder> [preview folder]
    internal static class RockGen
    {
        sealed record Scan(string Id, string File, float Size, int Tris);

        static readonly Scan[] Scans =
        {
            new("boulder_01", "MeadowRock_01", 2.1f, 2600),
            new("namaqualand_boulder_03", "MeadowRock_02", 1.7f, 2200),
            new("namaqualand_boulder_04", "MeadowRock_03", 2.4f, 2600),
        };

        // ------------------------------------------------------------------ glTF

        static Geo LoadGltf(string path)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            var bin = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path), r.GetProperty("buffers")[0].GetProperty("uri").GetString()));
            var prim = r.GetProperty("meshes")[0].GetProperty("primitives")[0];
            var acc = r.GetProperty("accessors"); var views = r.GetProperty("bufferViews");
            (int off, int count, int comp, int stride) Acc(int i)
            {
                var a = acc[i]; var v = views[a.GetProperty("bufferView").GetInt32()];
                int off = (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
                return (off, a.GetProperty("count").GetInt32(), a.GetProperty("componentType").GetInt32(), v.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : 0);
            }
            var at = prim.GetProperty("attributes");
            var (po, pc, _, ps) = Acc(at.GetProperty("POSITION").GetInt32());
            var (no, _, _, ns) = Acc(at.GetProperty("NORMAL").GetInt32());
            var (uo, _, _, us) = Acc(at.GetProperty("TEXCOORD_0").GetInt32());
            var (io, ic, icomp, _) = Acc(prim.GetProperty("indices").GetInt32());
            float F(int o) => BitConverter.ToSingle(bin, o);
            var g = new Geo(); g.Use("rock");
            for (int i = 0; i < pc; i++)
            {
                int p = po + i * (ps == 0 ? 12 : ps), n = no + i * (ns == 0 ? 12 : ns), u = uo + i * (us == 0 ? 8 : us);
                // glTF is right-handed: x mirrored into Unity's frame; image v runs down.
                g.V(new Vector3(-F(p), F(p + 4), F(p + 8)), new Vector3(-F(n), F(n + 4), F(n + 8)), new Vector2(F(u), 1f - F(u + 4)));
            }
            int Idx(int k) => icomp == 5125 ? (int)BitConverter.ToUInt32(bin, io + k * 4) : icomp == 5123 ? BitConverter.ToUInt16(bin, io + k * 2) : bin[io + k];
            for (int k = 0; k < ic; k += 3)
            {
                int a = Idx(k), b = Idx(k + 1), c = Idx(k + 2);
                g.Tri(a, b, c, Vector3.Normalize(g.N[a] + g.N[b] + g.N[c] + new Vector3(0, 1e-6f, 0)));
            }
            return g;
        }

        // ------------------------------------------------------------------ quadric decimation

        struct Q
        {
            public double a, b, c, d, e, f, g, h, i, j; // symmetric 4x4: aa ab ac ad / bb bc bd / cc cd / dd
            public static Q Plane(double x, double y, double z, double w) => new Q { a = x * x, b = x * y, c = x * z, d = x * w, e = y * y, f = y * z, g = y * w, h = z * z, i = z * w, j = w * w };
            public static Q operator +(Q p, Q q) => new Q { a = p.a + q.a, b = p.b + q.b, c = p.c + q.c, d = p.d + q.d, e = p.e + q.e, f = p.f + q.f, g = p.g + q.g, h = p.h + q.h, i = p.i + q.i, j = p.j + q.j };
            public double Err(Vector3 v) { double x = v.X, y = v.Y, z = v.Z; return a * x * x + 2 * b * x * y + 2 * c * x * z + 2 * d * x + e * y * y + 2 * f * y * z + 2 * g * y + h * z * z + 2 * i * z + j; }
        }

        sealed class Tri { public int[] V = new int[3]; public double[] Err = new double[4]; public bool Dead, Dirty; public Vector3 N; }

        /// <summary>Garland and Heckbert's edge collapse, in the iterative form (threshold rising each pass). Vertices on
        /// an open edge (the mesh border and every UV seam, where the vertices are split) never move.</summary>
        static Geo Decimate(Geo src, int target)
        {
            var P = new List<Vector3>(src.P); var N = new List<Vector3>(src.N); var UV = new List<Vector2>(src.UV);
            var tris = new List<Tri>();
            foreach (var t in src.Tris) for (int k = 0; k < t.Count; k += 3) tris.Add(new Tri { V = new[] { t[k], t[k + 1], t[k + 2] } });
            int nv = P.Count;
            var q = new Q[nv]; var border = new bool[nv];
            var refs = new List<(int t, int k)>[nv];
            void BuildRefs()
            {
                for (int v = 0; v < nv; v++) refs[v] = new List<(int, int)>();
                for (int t = 0; t < tris.Count; t++) if (!tris[t].Dead) for (int k = 0; k < 3; k++) refs[tris[t].V[k]].Add((t, k));
            }
            BuildRefs();
            // Open edges: an edge used by one triangle only.
            var edgeUse = new Dictionary<long, int>();
            long Key(int x, int y) => x < y ? ((long)x << 32) | (uint)y : ((long)y << 32) | (uint)x;
            foreach (var t in tris) for (int k = 0; k < 3; k++) { var kk = Key(t.V[k], t.V[(k + 1) % 3]); edgeUse[kk] = edgeUse.TryGetValue(kk, out int c) ? c + 1 : 1; }
            foreach (var t in tris) for (int k = 0; k < 3; k++) if (edgeUse[Key(t.V[k], t.V[(k + 1) % 3])] == 1) { border[t.V[k]] = true; border[t.V[(k + 1) % 3]] = true; }
            foreach (var t in tris)
            {
                var n = Vector3.Cross(P[t.V[1]] - P[t.V[0]], P[t.V[2]] - P[t.V[0]]);
                if (n.LengthSquared() > 0) n = Vector3.Normalize(n);
                t.N = n;
                var pl = Q.Plane(n.X, n.Y, n.Z, -Vector3.Dot(n, P[t.V[0]]));
                for (int k = 0; k < 3; k++) q[t.V[k]] = q[t.V[k]] + pl;
            }
            double EdgeErr(int a, int b, out Vector3 at)
            {
                var qq = q[a] + q[b];
                // Solve for the point of least error; fall back to the ends or the middle.
                double det = Det(qq.a, qq.b, qq.c, qq.b, qq.e, qq.f, qq.c, qq.f, qq.h);
                if (Math.Abs(det) > 1e-12)
                {
                    at = new Vector3(
                        (float)(-1 / det * Det(qq.d, qq.b, qq.c, qq.g, qq.e, qq.f, qq.i, qq.f, qq.h)),
                        (float)(1 / det * Det(qq.a, qq.d, qq.c, qq.b, qq.g, qq.f, qq.c, qq.i, qq.h)),
                        (float)(-1 / det * Det(qq.a, qq.b, qq.d, qq.b, qq.e, qq.g, qq.c, qq.f, qq.i)));
                    // Keep it near the edge, or flat regions throw it far away.
                    var mid = (P[a] + P[b]) / 2;
                    if (Vector3.Distance(at, mid) < Vector3.Distance(P[a], P[b]) * 1.5f) return qq.Err(at);
                }
                var cand = new[] { P[a], P[b], (P[a] + P[b]) / 2 };
                double best = double.MaxValue; at = cand[2];
                foreach (var c in cand) { double e = qq.Err(c); if (e < best) { best = e; at = c; } }
                return best;
            }
            static double Det(double a, double b, double c, double d, double e, double f, double g, double h, double i) => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            void TriErr(Tri t) { for (int k = 0; k < 3; k++) t.Err[k] = EdgeErr(t.V[k], t.V[(k + 1) % 3], out _); t.Err[3] = Math.Min(t.Err[0], Math.Min(t.Err[1], t.Err[2])); }
            foreach (var t in tris) TriErr(t);
            bool Flips(Vector3 p, int i0, int i1, bool[] deleted, List<(int t, int k)> r)
            {
                for (int x = 0; x < r.Count; x++)
                {
                    var t = tris[r[x].t]; if (t.Dead) continue;
                    int s = r[x].k, id1 = t.V[(s + 1) % 3], id2 = t.V[(s + 2) % 3];
                    if (id1 == i1 || id2 == i1) { deleted[x] = true; continue; }
                    var d1 = Vector3.Normalize(P[id1] - p); var d2 = Vector3.Normalize(P[id2] - p);
                    if (MathF.Abs(Vector3.Dot(d1, d2)) > 0.999f) return true;
                    var n = Vector3.Normalize(Vector3.Cross(d1, d2));
                    deleted[x] = false;
                    if (Vector3.Dot(n, t.N) < 0.2f) return true;
                }
                return false;
            }
            int alive = tris.Count;
            for (int iter = 0; iter < 120 && alive > target; iter++)
            {
                if (iter % 5 == 0) { tris.RemoveAll(t => t.Dead); BuildRefs(); }
                foreach (var t in tris) t.Dirty = false;
                double threshold = 1e-9 * Math.Pow(iter + 3, 7);
                for (int ti = 0; ti < tris.Count && alive > target; ti++)
                {
                    var t = tris[ti];
                    if (t.Dead || t.Dirty || t.Err[3] > threshold) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        if (t.Err[k] > threshold) continue;
                        int i0 = t.V[k], i1 = t.V[(k + 1) % 3];
                        if (border[i0] || border[i1]) continue;
                        EdgeErr(i0, i1, out var p);
                        var del0 = new bool[refs[i0].Count]; var del1 = new bool[refs[i1].Count];
                        if (Flips(p, i0, i1, del0, refs[i0]) || Flips(p, i1, i0, del1, refs[i1])) continue;
                        // Collapse i1 into i0 at p; uv and normal follow p along the edge.
                        var e = P[i1] - P[i0]; float s = e.LengthSquared() > 0 ? Math.Clamp(Vector3.Dot(p - P[i0], e) / e.LengthSquared(), 0f, 1f) : 0f;
                        UV[i0] = Vector2.Lerp(UV[i0], UV[i1], s); N[i0] = Vector3.Normalize(Vector3.Lerp(N[i0], N[i1], s));
                        P[i0] = p; q[i0] = q[i0] + q[i1];
                        var merged = new List<(int, int)>();
                        void Update(int vi, bool[] del)
                        {
                            var r = refs[vi];
                            for (int x = 0; x < r.Count; x++)
                            {
                                var tt = tris[r[x].t]; if (tt.Dead) continue;
                                if (del[x]) { tt.Dead = true; alive--; continue; }
                                tt.V[r[x].k] = i0; tt.Dirty = true;
                                var n = Vector3.Cross(P[tt.V[1]] - P[tt.V[0]], P[tt.V[2]] - P[tt.V[0]]);
                                if (n.LengthSquared() > 0) tt.N = Vector3.Normalize(n);
                                TriErr(tt);
                                merged.Add(r[x]);
                            }
                        }
                        Update(i0, del0); Update(i1, del1);
                        refs[i0] = merged; refs[i1] = new List<(int, int)>();
                        break;
                    }
                }
            }
            // Compact.
            var o = new Geo(); o.Use(src.Mats[0]);
            var map = new Dictionary<int, int>();
            int Map(int v) { if (!map.TryGetValue(v, out int m)) { m = o.V(P[v], N[v], UV[v]); map[v] = m; } return m; }
            foreach (var t in tris) if (!t.Dead) { o.Tris[0].Add(Map(t.V[0])); o.Tris[0].Add(Map(t.V[1])); o.Tris[0].Add(Map(t.V[2])); }
            return o;
        }

        /// <summary>One vertex per (position, uv), or per position alone (keepUv false, for colliders); normals averaged.</summary>
        static Geo Weld(Geo g, bool keepUv)
        {
            var o = new Geo(); o.Use(g.Mats[0]);
            var map = new Dictionary<(int, int, int, int, int), int>();
            var sum = new List<Vector3>();
            var remap = new int[g.P.Count];
            for (int i = 0; i < g.P.Count; i++)
            {
                var p = g.P[i]; var uv = keepUv ? g.UV[i] : Vector2.Zero;
                var key = ((int)MathF.Round(p.X * 1e5f), (int)MathF.Round(p.Y * 1e5f), (int)MathF.Round(p.Z * 1e5f), (int)MathF.Round(uv.X * 1e4f), (int)MathF.Round(uv.Y * 1e4f));
                if (!map.TryGetValue(key, out int m)) { m = o.V(p, g.N[i], uv); map[key] = m; sum.Add(Vector3.Zero); }
                sum[m] += g.N[i]; remap[i] = m;
            }
            for (int i = 0; i < o.N.Count; i++) if (sum[i].LengthSquared() > 0) o.N[i] = Vector3.Normalize(sum[i]);
            foreach (var t in g.Tris) for (int k = 0; k < t.Count; k += 3)
                {
                    int a = remap[t[k]], b = remap[t[k + 1]], c = remap[t[k + 2]];
                    if (a == b || b == c || a == c) continue;
                    o.Tris[0].Add(a); o.Tris[0].Add(b); o.Tris[0].Add(c);
                }
            return o;
        }

        /// <summary>Centred on its footprint, resting on y = 0, its longest side scaled to size.</summary>
        static void Normalise(Geo g, float size, Geo also)
        {
            var (mn, mx) = g.Bounds();
            float s = size / MathF.Max(mx.X - mn.X, mx.Z - mn.Z);
            var c = new Vector3((mn.X + mx.X) / 2, mn.Y, (mn.Z + mx.Z) / 2);
            for (int i = 0; i < g.P.Count; i++) g.P[i] = (g.P[i] - c) * s;
            for (int i = 0; i < also.P.Count; i++) also.P[i] = (also.P[i] - c) * s;
        }

        // ------------------------------------------------------------------ run

        static Bitmap Mask(string armPath)
        {
            // glTF ARM (R occlusion, G roughness, B metal) to the HDRP mask (R metal, G occlusion, B detail, A smoothness).
            using var arm = new Bitmap(armPath);
            var b = new Bitmap(arm.Width, arm.Height, PixelFormat.Format32bppArgb);
            var src = RoadProps.Bytes(arm.Clone(new Rectangle(0, 0, arm.Width, arm.Height), PixelFormat.Format32bppArgb));
            var dst = new byte[src.Length];
            for (int i = 0; i < src.Length; i += 4)
            {
                byte ao = src[i + 2], rough = src[i + 1], metal = src[i];
                dst[i + 2] = metal; dst[i + 1] = ao; dst[i] = 0; dst[i + 3] = (byte)(255 - rough);
            }
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(dst, 0, d.Scan0, dst.Length); b.UnlockBits(d);
            return b;
        }

        static Bitmap Graded(string path, float sat, Vector3 tint)
        {
            using var src = new Bitmap(path);
            var bytes = RoadProps.Bytes(src.Clone(new Rectangle(0, 0, src.Width, src.Height), PixelFormat.Format32bppArgb));
            for (int i = 0; i < bytes.Length; i += 4)
            {
                float b = bytes[i] / 255f, g = bytes[i + 1] / 255f, r = bytes[i + 2] / 255f, l = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                r = (l + (r - l) * sat) * tint.X; g = (l + (g - l) * sat) * tint.Y; b = (l + (b - l) * sat) * tint.Z;
                bytes[i] = (byte)Math.Clamp(b * 255, 0, 255); bytes[i + 1] = (byte)Math.Clamp(g * 255, 0, 255); bytes[i + 2] = (byte)Math.Clamp(r * 255, 0, 255);
            }
            var o = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            var d = o.LockBits(new Rectangle(0, 0, o.Width, o.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(bytes, 0, d.Scan0, bytes.Length); o.UnlockBits(d);
            return o;
        }

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var atlas = new Atlases.Atlas("RockAtlas", 2048);
            var built = new List<(string file, Geo g, Geo col)>();
            foreach (var s in Scans)
            {
                string dir = Path.Combine(src, "PolyHaven", "models", s.Id);
                string name = "rock_" + s.Id;
                using (var col = Graded(Path.Combine(dir, s.Id + "_diff_2k.png"), s.Id.StartsWith("nama") ? 0.45f : 0.75f, s.Id.StartsWith("nama") ? new Vector3(0.88f, 0.9f, 0.92f) : new Vector3(0.95f, 0.96f, 0.97f)))
                using (var nor = new Bitmap(Path.Combine(dir, s.Id + "_nor_gl_2k.png")))
                using (var msk = Mask(Path.Combine(dir, s.Id + "_arm_2k.png")))
                    atlas.AddMaps(name, 1024, col, nor, msk, false);
                var full = LoadGltf(Path.Combine(dir, s.Id + "_1k.gltf"));
                full.Mats[0] = name;
                var low = Decimate(Weld(full, true), s.Tris);
                var coll = Decimate(Weld(full, false), 260);
                Normalise(low, s.Size, coll);
                built.Add((s.File, low, coll));
                Console.WriteLine($"{s.File} ({s.Id}): {full.Tris[0].Count / 3} -> {low.Tris[0].Count / 3} tris, collider {coll.Tris[0].Count / 3}");
            }
            atlas.Pack();
            atlas.Write(outDir);
            var baked = new List<(string, Geo)>();
            foreach (var (file, g, col) in built)
            {
                var b = atlas.Bake(g);
                b.WriteObj(Path.Combine(outDir, file + ".obj"), file + ".mtl");
                atlas.WriteMtl(Path.Combine(outDir, file + ".mtl"));
                col.WriteObj(Path.Combine(outDir, file + "_col.obj"), file + ".mtl");
                baked.Add((file, b));
            }
            File.WriteAllText(Path.Combine(outDir, "Rocks.txt"), "Scanned boulders, Poly Haven CC0 1.0: boulder_01, namaqualand_boulder_03, namaqualand_boulder_04 (reduced by Prerender rocks).\r\n");
            if (preview == null) return;
            Directory.CreateDirectory(preview);
            var mats = new List<Lit.LitMaterial> { atlas.Lit(outDir, 2048) }; var index = new Dictionary<string, int> { ["atlas"] = 0 };
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("8fa3b5"), bottom = V.Hex("4b5560");
            foreach (var (file, g) in baked)
            {
                var (mn, mx) = g.Bounds(); var size = mx - mn;
                cells.Add((file, $"{size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m, {g.Tris[0].Count / 3} tris", Lit.LitRenderer.Render(g.ToLit(index), mats, new Lit.LitView(new Vector3(-0.8f, 0.45f, -0.6f)), 460, 460, top, bottom)));
                cells.Add((file + " back", "", Lit.LitRenderer.Render(g.ToLit(index), mats, new Lit.LitView(new Vector3(0.8f, 0.3f, 0.6f)), 460, 460, top, bottom)));
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "rocks.png"), "Boulders (Poly Haven scans, reduced, one atlas)", cells, 2);
        }
    }
}
