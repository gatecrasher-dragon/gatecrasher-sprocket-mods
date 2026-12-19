using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>What a tile looks like: whole, spent (cover gone; cover torn open; cover peeled back), or its blown-off cover.</summary>
    internal enum EraState { Intact, CoverGone, Torn, Peeled, Corners, Stripped, Half, LooseCover }

    /// <summary>
    /// ERA tiles built from references (System.Numerics only: plugin and Prerender). Origin at the bottom centre,
    /// +y out of the armour, x the tile's length, z its width. Sheet steel is modelled as real sheets (two faces and
    /// edges) so spent covers can bulge, tear and curl.
    /// Kontakt-1 (2-plate box, 1-plate wedge): a folded sheet cover (top, sides, stepped ends with corner seams,
    /// flange tabs) over a flat base plate whose lobed ends carry the bolts. Spent: the cover blown off (base,
    /// bolts and spacer bracket left), split across and curled up, or torn round three sides and peeled back.
    /// Kontakt-5: an inverted design: a thick flat cover plate on a rubber gasket over a pressed pan; two bolts at
    /// diagonal corners into poles under the plate. Options: no bolts, no poles. Spent: plate gone (pan, poles,
    /// sheared bolts), plate bowed and lifted at one end, plate bent up off its far bolt and twisted.
    /// Blazer: a shallow steel tray under a thin cover whose edges fold down over the tray; two corner bolts or none.
    /// Sub 0 paint, 1 dark (seams, gasket, holes), 2 soot (inside after functioning), 3 bare steel (torn edges), 4-6 scorch, light to heavy.
    /// </summary>
    internal static class EraKit
    {
        internal const int Paint = 0, Dark = 1, Soot = 2, Bare = 3, Scorch = 4;   // 4..6 scorch, light to heavy
        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static float Smooth(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }

        // ================================================================ surfaces

        private static Vector3[,] Normals(Vector3[,] G, bool flip)
        {
            int nu = G.GetLength(0), nv = G.GetLength(1);
            var N = new Vector3[nu, nv];
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    Vector3 du = G[Math.Min(i + 1, nu - 1), j] - G[Math.Max(i - 1, 0), j];
                    Vector3 dv = G[i, Math.Min(j + 1, nv - 1)] - G[i, Math.Max(j - 1, 0)];
                    var n = Vector3.Cross(du, dv);
                    if (n.LengthSquared() < 1e-16f) n = Vector3.Cross(G[nu - 1, j] - G[0, j], G[i, nv - 1] - G[i, 0]);
                    n = n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY;
                    N[i, j] = flip ? -n : n;
                }
            return N;
        }

        private static void Tri(Mesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
        {
            var f = Vector3.Cross(b - a, c - a);
            if (f.LengthSquared() < 1e-15f) return;
            var o = na + nb + nc;
            if (o.LengthSquared() < 1e-12f) o = f;
            m.Tri(a, b, c, na, nb, nc, o, null, null, null);
        }

        /// <summary>A triangle with given uv (metres), for a sheet unrolled on its own flat pattern.</summary>
        private static void Tri(Mesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector2? ua, Vector2? ub, Vector2? uc)
        {
            var f = Vector3.Cross(b - a, c - a);
            if (f.LengthSquared() < 1e-15f) return;
            var o = na + nb + nc;
            if (o.LengthSquared() < 1e-12f) o = f;
            m.Tri(a, b, c, na, nb, nc, o, ua, ub, uc);
        }

        private static void Surface(Mesh m, Vector3[,] G, Vector3[,] N, int sub)
        {
            m.Current = sub;
            int nu = G.GetLength(0), nv = G.GetLength(1);
            for (int i = 0; i < nu - 1; i++)
                for (int j = 0; j < nv - 1; j++)
                {
                    Tri(m, G[i, j], G[i + 1, j], G[i + 1, j + 1], N[i, j], N[i + 1, j], N[i + 1, j + 1]);
                    Tri(m, G[i, j], G[i + 1, j + 1], G[i, j + 1], N[i, j], N[i + 1, j + 1], N[i, j + 1]);
                }
        }

        private static void Surface(Mesh m, Vector3[,] G, bool flip, int sub) => Surface(m, G, Normals(G, flip), sub);

        /// <summary>
        /// A sheet: G is its outer face (normals out with flip as given), t its thickness inward; edges closed. keep, when
        /// given, keeps only the cells whose four corners pass it: the sheet is torn there, its torn edges bare steel.
        /// </summary>
        private static void Sheet(Mesh m, Vector3[,] G, bool flip, float t, int outer, int inner, int edge, Func<Vector3, bool> keep = null, bool[,] mask = null, int cut = Bare, Vector2[,] uv = null)
        {
            Vector2? U(int i, int j) => uv == null ? null : uv[i, j];
            var N = Normals(G, flip);
            int nu = G.GetLength(0), nv = G.GetLength(1);
            var I = new Vector3[nu, nv];
            for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++) I[i, j] = G[i, j] - N[i, j] * t;
            var ok = new bool[nu, nv];
            for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++) ok[i, j] = mask != null ? mask[i, j] : keep == null || keep(G[i, j]);
            var q = new bool[nu - 1, nv - 1];
            for (int i = 0; i < nu - 1; i++) for (int j = 0; j < nv - 1; j++) q[i, j] = ok[i, j] && ok[i + 1, j] && ok[i + 1, j + 1] && ok[i, j + 1];
            for (int i = 0; i < nu - 1; i++)
                for (int j = 0; j < nv - 1; j++)
                {
                    if (!q[i, j]) continue;
                    m.Current = outer;
                    Tri(m, G[i, j], G[i + 1, j], G[i + 1, j + 1], N[i, j], N[i + 1, j], N[i + 1, j + 1], U(i, j), U(i + 1, j), U(i + 1, j + 1));
                    Tri(m, G[i, j], G[i + 1, j + 1], G[i, j + 1], N[i, j], N[i + 1, j + 1], N[i, j + 1], U(i, j), U(i + 1, j + 1), U(i, j + 1));
                    m.Current = inner;
                    Tri(m, I[i, j], I[i + 1, j], I[i + 1, j + 1], -N[i, j], -N[i + 1, j], -N[i + 1, j + 1], U(i, j), U(i + 1, j), U(i + 1, j + 1));
                    Tri(m, I[i, j], I[i + 1, j + 1], I[i, j + 1], -N[i, j], -N[i + 1, j + 1], -N[i, j + 1], U(i, j), U(i + 1, j + 1), U(i, j + 1));
                    var c = (G[i, j] + G[i + 1, j] + G[i + 1, j + 1] + G[i, j + 1]) * 0.25f;
                    var n = N[i, j];
                    // sides: (corner a, corner b, neighbour cell)
                    var sides = new[] { (i, j, i + 1, j, i, j - 1), (i, j + 1, i + 1, j + 1, i, j + 1), (i, j, i, j + 1, i - 1, j), (i + 1, j, i + 1, j + 1, i + 1, j) };
                    foreach (var (ai, aj, bi, bj, ni, nj) in sides)
                    {
                        bool border = ni < 0 || nj < 0 || ni >= nu - 1 || nj >= nv - 1;
                        if (!border && q[ni, nj]) continue;
                        Vector3 a = G[ai, aj], b = G[bi, bj];
                        var e = (a + b) * 0.5f - c; e -= n * Vector3.Dot(e, n);
                        if (e.LengthSquared() < 1e-14f) continue;
                        e = Vector3.Normalize(e);
                        m.Current = border ? edge : cut;
                        Tri(m, a, b, I[bi, bj], e, e, e); Tri(m, a, I[bi, bj], I[ai, aj], e, e, e);
                    }
                }
        }

        /// <summary>Samples over spans (from, to, steps), joined without repeating the shared ends.</summary>
        private static float[] Seq(params (float from, float to, int n)[] spans)
        {
            var l = new List<float>();
            foreach (var (from, to, n) in spans)
                for (int i = l.Count == 0 ? 0 : 1; i <= n; i++) l.Add(from + (to - from) * i / n);
            return l.ToArray();
        }

        /// <summary>
        /// Rounded-rectangle mapping: (a, b) inside the core rectangle stays at profile distance 0; outside it, the
        /// profile at distance e (the larger overshoot) is laid out from the nearest core point along the overshoot,
        /// so the corners come out as quarter turns. prof(e) gives (outward, y).
        /// </summary>
        private static Vector3 RR(float a, float b, float A, float Bc, Func<float, Vector2> prof)
        {
            float ca = Math.Clamp(a, -A, A), cb = Math.Clamp(b, -Bc, Bc), da = a - ca, db = b - cb;
            float e = Math.Max(Math.Abs(da), Math.Abs(db));
            var pr = prof(e);
            float len = MathF.Sqrt(da * da + db * db);
            if (len < 1e-9f) return P(ca, pr.Y, cb);
            return P(ca + da / len * pr.X, pr.Y, cb + db / len * pr.X);
        }

        /// <summary>An edge rolled down over radius r, then straight down to depth (y relative, &lt;= 0).</summary>
        private static Vector2 RollDown(float e, float r, float depth)
        {
            float q = r * MathF.PI * 0.5f;
            if (e <= q) { float th = e / r; return new Vector2(r * MathF.Sin(th), -r * (1f - MathF.Cos(th))); }
            return new Vector2(r, -r - Math.Min(e - q, Math.Max(0f, depth - r)));
        }

        /// <summary>Smooth pseudo-random crumple, about -1..1.</summary>
        private static float Wave(Vector3 p, int seed)
        {
            float s = 0f; uint h = (uint)seed * 2654435761u + 17u;
            for (int k = 0; k < 7; k++)
            {
                h = h * 1664525u + 1013904223u; float a = (h >> 8) / 16777216f * 6.2832f;
                h = h * 1664525u + 1013904223u; float ph = (h >> 8) / 16777216f * 6.2832f;
                h = h * 1664525u + 1013904223u; float f = 30f + (h >> 8) / 16777216f * 85f;
                var d = new Vector3(MathF.Cos(a), 0.35f * MathF.Sin(ph * 1.7f), MathF.Sin(a));
                s += MathF.Sin(Vector3.Dot(p, d) * f + ph) / (1f + 0.45f * k);
            }
            return s / 2.6f;
        }

        private static float Jag(float t, int seed) =>
            0.0045f * MathF.Sin(t * 95f + seed) + 0.0028f * MathF.Sin(t * 260f + 2.3f * seed) + 0.0008f * MathF.Sin(t * 380f + 3.7f * seed);

        private static void Box(Mesh m, int sub, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            m.Current = sub;
            B.Box(m, P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)));
        }

        /// <summary>Appends part (built about the origin facing +y) at o, turned so +y lies along n.</summary>
        private static void Place(Mesh m, Mesh part, Vector3 o, Vector3 n)
        {
            n = Vector3.Normalize(n);
            var tz = Vector3.UnitZ - n * Vector3.Dot(Vector3.UnitZ, n);
            tz = tz.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(tz);
            var tx = Vector3.Cross(n, tz);
            var rot = new Matrix4x4(tx.X, tx.Y, tx.Z, 0, n.X, n.Y, n.Z, 0, tz.X, tz.Y, tz.Z, 0, 0, 0, 0, 1);
            PanelKit.AppendTurned(m, part, rot, o);
        }

        /// <summary>A hole torn round a bolt that pulled through: a dark ragged disc with a bare rim.</summary>
        private static Mesh TornHole(float r)
        {
            var h = new Mesh();
            h.Current = Bare; B.YDisc(h, Vector2.Zero, r * 0.85f, r * 1.25f, 0.0002f, 20);
            h.Current = Dark; B.YDisc(h, Vector2.Zero, 0f, r * 0.85f, 0.0003f, 20);
            return h;
        }

        /// <summary>Places part on the deformed surface D at the undeformed surface point p0.</summary>
        private static void OnSurface(Mesh m, Mesh part, Func<Vector3, Vector3> D, Vector3 p0)
        {
            var p = D(p0);
            var tx = D(p0 + new Vector3(0.002f, 0f, 0f)) - p; var tz = D(p0 + new Vector3(0f, 0f, 0.002f)) - p;
            var n = Vector3.Cross(tz, tx);
            Place(m, part, p, n.LengthSquared() > 1e-14f ? n : Vector3.UnitY);
        }

        // ================================================================ thin covers (Kontakt-1 shell top, Blazer)

        /// <summary>
        /// The top of a thin sheet cover: a rounded rectangle whose edges roll down over R and on to Depth, on a top
        /// height Top(x). Builds it whole, split across and curled up, or torn round three sides and peeled back.
        /// </summary>
        private sealed class Cover
        {
            internal float HL, HW, R, Depth, T;     // half length (x), half width (z), roll radius, rim depth, sheet
            internal Func<float, float> Top = _ => 0f;
            float Ac => HL - R; float Bc => HW - R;
            float Ext => R * MathF.PI * 0.5f + Math.Max(0f, Depth - R);
            int ExtN => Depth > R * 1.5f ? 9 : 5;

            Vector3 Point(float a, float b)
            {
                var r = RR(a, b, Ac, Bc, e => RollDown(e, R, Depth));
                return P(r.X, Top(r.X) + r.Y, r.Z);
            }

            internal Vector3 Bulge(Vector3 p, float amp, int seed, float crumple)
            {
                float u = p.X / HL, v = p.Z / HW;
                float w = Math.Max(0f, 1f - u * u) * Math.Max(0f, 1f - v * v);
                float n = Wave(p, seed);
                return p + new Vector3(0.3f * Wave(p, seed + 5) * crumple * (0.3f + w), amp * w + n * crumple * (0.25f + w), 0.3f * Wave(p, seed + 11) * crumple * (0.3f + w));
            }

            static Vector3 Turn(Vector3 q, Vector3 hp, float phi)
            {
                float vx = q.X - hp.X, vy = q.Y - hp.Y, c = MathF.Cos(phi), s = MathF.Sin(phi);
                return P(hp.X + vx * c - vy * s, hp.Y + vx * s + vy * c, q.Z);
            }

            Vector3[,] Grid(float[] a, float[] b, Func<Vector3, Vector3> D)
            {
                var G = new Vector3[a.Length, b.Length];
                for (int i = 0; i < a.Length; i++) for (int j = 0; j < b.Length; j++) G[i, j] = D(Point(a[i], b[j]));
                return G;
            }

            Vector3[,] Grid(int nu, int nv, Func<int, int, Vector2> ab, Func<Vector3, Vector3> D)
            {
                var G = new Vector3[nu, nv];
                for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++) { var v = ab(i, j); G[i, j] = D(Point(v.X, v.Y)); }
                return G;
            }

            float[] AxisA(int n) => Seq((-(Ac + Ext), -Ac, ExtN), (-Ac, Ac, n), (Ac, Ac + Ext, ExtN));
            float[] AxisB(int n) => Seq((-(Bc + Ext), -Bc, ExtN), (-Bc, Bc, n), (Bc, Bc + Ext, ExtN));

            /// <summary>The whole cover; D deforms it (identity when intact). Returns D for placing parts on it.</summary>
            internal void Whole(Mesh m, Func<Vector3, Vector3> D, int inner, int edge, int nA, int nB, Func<Vector3, bool> keep = null, Func<Vector3, bool> keepU = null)
            {
                var U = Grid(AxisA(nA), AxisB(nB), p => p);
                int nu = U.GetLength(0), nv = U.GetLength(1);
                var G = new Vector3[nu, nv]; bool[,] mask = keepU == null ? null : new bool[nu, nv];
                for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++) { G[i, j] = D(U[i, j]); if (mask != null) mask[i, j] = keepU(U[i, j]); }
                Sheet(m, G, true, T, Paint, inner, edge, keep, mask);
            }

            /// <summary>Split across near the middle; each half curls up and back from a hinge line.</summary>
            internal void Torn(Mesh m, int seed, int nA, int nB)
            {
                float[] b = AxisB(nB);
                foreach (int s in new[] { -1, 1 })
                {
                    Vector3 D(Vector3 p)
                    {
                        var q = Bulge(p, 0.30f * HW, seed + s, 0.0045f);
                        float h = 0.55f * HL, d = h - s * p.X;
                        if (d <= 0f) return q;
                        float zf = Math.Max(0f, 1f - (p.Z / HW) * (p.Z / HW));
                        var hp = Bulge(P(s * h, Top(s * h), p.Z), 0.30f * HW, seed + s, 0.0045f);
                        float th = 1.5f * MathF.Pow(d / h, 1.15f) * (0.3f + 0.7f * MathF.Sqrt(zf)) * (1f + 0.12f * Wave(P(0, 0, p.Z), seed + 3));
                        return Turn(q, hp, -s * th);
                    }
                    var G = Grid(nA / 2 + ExtN + 1, b.Length, (i, j) =>
                    {
                        float tear = Jag(b[j], seed) + s * 0.0015f;
                        var row = Seq((s > 0 ? tear : -(Ac + Ext), s > 0 ? Ac : -Ac, s > 0 ? nA / 2 : ExtN), (s > 0 ? Ac : -Ac, s > 0 ? Ac + Ext : tear, s > 0 ? ExtN : nA / 2));
                        return new Vector2(row[i], b[j]);
                    }, D);
                    Sheet(m, G, true, T, Paint, Soot, Bare);
                }
            }

            /// <summary>Torn round three sides at the -x end and peeled back over a hinge line.</summary>
            internal void Peeled(Mesh m, int seed, int nA, int nB)
            {
                float hx = 0.25f * Ac, inset = Math.Min(0.010f, 0.2f * Bc);
                Vector3 Bul(Vector3 p) => Bulge(p, 0.12f * HW, seed, 0.003f);
                Vector3 Peel(Vector3 p)
                {
                    var q = Bul(p);
                    float d = hx - p.X;
                    if (d <= 0f) return q;
                    var hp = Bul(P(hx, Top(hx), p.Z));
                    float th = 1.15f * Smooth(d / (0.3f * HL)) * (1f + 0.2f * p.Z / HW) + 0.15f * d / HL;
                    return Turn(q, hp, -th);
                }
                float JA(float b) => Math.Abs(Jag(b, seed + 1)) * 0.8f;
                float J1(float a) => Math.Abs(Jag(a, seed + 2)) * 0.8f;
                float J2(float a) => Math.Abs(Jag(a, seed + 3)) * 0.8f;
                float lo(float a) => -Bc + inset + J1(a);
                float hi(float a) => Bc - inset - J2(a);

                // the rest of the cover, from the hinge on
                Sheet(m, Grid(Seq((hx, Ac, nA / 2), (Ac, Ac + Ext, ExtN)), AxisB(nB), Peel), true, T, Paint, Soot, Bare);
                // side strips
                float[] aS = Seq((-(Ac + Ext), -Ac, ExtN), (-Ac, hx, nA / 2));
                Sheet(m, Grid(aS.Length, ExtN + 4, (i, j) => new Vector2(aS[i], Seq((-(Bc + Ext), -Bc, ExtN), (-Bc, lo(aS[i]), 3))[j]), Bul), true, T, Paint, Soot, Bare);
                Sheet(m, Grid(aS.Length, ExtN + 4, (i, j) => new Vector2(aS[i], Seq((hi(aS[i]), Bc, 3), (Bc, Bc + Ext, ExtN))[j]), Bul), true, T, Paint, Soot, Bare);
                // end strip
                float b0 = lo(-Ac), b1 = hi(-Ac);
                Sheet(m, Grid(ExtN + 4, nB, (i, j) => { float b = b0 + (b1 - b0) * j / (nB - 1); return new Vector2(Seq((-(Ac + Ext), -Ac, ExtN), (-Ac, -Ac + inset + JA(b), 3))[i], b); }, Bul), true, T, Paint, Soot, Bare);
                // the flap
                int fu = nA / 2 + 6, fv = nB;
                Sheet(m, Grid(fu, fv, (i, j) =>
                {
                    float v = j / (float)(fv - 1), bApprox = b0 + (b1 - b0) * v;
                    float a0 = -Ac + inset + JA(bApprox), a = a0 + (hx - a0) * i / (fu - 1);
                    return new Vector2(a, lo(a) + (hi(a) - lo(a)) * v);
                }, Peel), true, T, Paint, Soot, Bare);
            }
        }

        // ================================================================ Kontakt-1

        /// <summary>Ear-clips a simple polygon (x, z) into triangles (index triples).</summary>
        private static List<(int, int, int)> EarClip(IReadOnlyList<Vector2> p)
        {
            var res = new List<(int, int, int)>();
            var idx = new List<int>(); for (int i = 0; i < p.Count; i++) idx.Add(i);
            float area = 0f; for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; area += a.X * b.Y - b.X * a.Y; }
            float sg = MathF.Sign(area);
            static float Cr(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            int guard = 0;
            while (idx.Count > 3 && guard++ < 100000)
            {
                bool cut = false;
                for (int k = 0; k < idx.Count; k++)
                {
                    int ia = idx[(k + idx.Count - 1) % idx.Count], ib = idx[k], ic = idx[(k + 1) % idx.Count];
                    Vector2 a = p[ia], b = p[ib], c = p[ic];
                    float cr = Cr(a, b, c) * sg;
                    if (cr <= 1e-12f) continue;
                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        var q = p[j];
                        if (Cr(a, b, q) * sg >= 0f && Cr(b, c, q) * sg >= 0f && Cr(c, a, q) * sg >= 0f) { inside = true; break; }
                    }
                    if (inside) continue;
                    res.Add((ia, ib, ic)); idx.RemoveAt(k); cut = true; break;
                }
                if (!cut) break;
            }
            if (idx.Count == 3) res.Add((idx[0], idx[1], idx[2]));
            return res;
        }

        /// <summary>A flat plate cut to outline poly (x, z), from y0 up to y1; cut edges the same finish.</summary>
        private static void Slab(Mesh m, IReadOnlyList<Vector2> poly, float y0, float y1, int sub, Func<Vector3, Vector3> D = null)
        {
            m.Current = sub;
            // Deformed: positions through D, normals carried along it.
            void T3(Vector3 a, Vector3 b, Vector3 c, Vector3 n)
            {
                if (D == null) { Tri(m, a, b, c, n, n, n); return; }
                Vector3 N(Vector3 p) { var q = D(p + n * 0.0005f) - D(p); return q.LengthSquared() > 1e-16f ? Vector3.Normalize(q) : n; }
                Tri(m, D(a), D(b), D(c), N(a), N(b), N(c));
            }
            foreach (var (a, b, c) in EarClip(poly))
            {
                T3(P(poly[a].X, y1, poly[a].Y), P(poly[b].X, y1, poly[b].Y), P(poly[c].X, y1, poly[c].Y), Vector3.UnitY);
                T3(P(poly[a].X, y0, poly[a].Y), P(poly[b].X, y0, poly[b].Y), P(poly[c].X, y0, poly[c].Y), -Vector3.UnitY);
            }
            float area = 0f; for (int i = 0; i < poly.Count; i++) { var a = poly[i]; var b = poly[(i + 1) % poly.Count]; area += a.X * b.Y - b.X * a.Y; }
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                var d = b - a; if (d.LengthSquared() < 1e-14f) continue;
                var n2 = Vector2.Normalize(new Vector2(d.Y, -d.X)) * MathF.Sign(area);
                var n = new Vector3(n2.X, 0f, n2.Y);
                T3(P(a.X, y0, a.Y), P(b.X, y0, b.Y), P(b.X, y1, b.Y), n);
                T3(P(a.X, y0, a.Y), P(b.X, y1, b.Y), P(a.X, y1, a.Y), n);
            }
        }

        private sealed class K1
        {
            // Base plate 3 mm, cover sheet 2 mm. The cover's long sides stand on the base plate; its end walls are
            // stepped out near the foot and turned out into a flange lying on the base plate's end.
            internal const float W = 0.148f, Xo = 0.1575f, XLow = 0.134f, Step = 0.009f, XUp = XLow - Step;
            internal const float Tb = 0.003f, Tc = 0.002f, R = 0.007f, Rf = 0.003f, Gap = 0.0018f, Rh = 0.0042f;
            // The end outline: chamfered corners, a scallop each side, a U-slot in the middle for the bolt.
            internal const float Ch = 0.005f, Zs = 0.036f, Rs = 0.0075f, Rsl = 0.0042f, Dslot = 0.0135f;
            internal readonly float HN, HP;
            internal K1(int plates) { HP = 0.065f; HN = plates >= 2 ? 0.065f : 0.034f; }
            internal float A => XUp - R;
            internal float Top(float x) => HN + (HP - HN) * Math.Clamp((x + A) / (2f * A), 0f, 1f);
            internal static float XEnd(float y, float he)
            {
                float ya = 0.30f * he, yb = ya + Step;
                return XLow - Step * Smooth((y - ya) / (yb - ya));
            }

            /// <summary>The +x end's outline from z = -hf to +hf.</summary>
            internal static List<Vector2> EndEdge(float hf)
            {
                var l = new List<Vector2> { new(Xo - Ch, -hf), new(Xo, -hf + Ch) };
                void Scallop(float zc)
                {
                    const int n = 14;
                    for (int k = 0; k <= n; k++) { float th = MathF.PI * k / n; l.Add(new Vector2(Xo - Rs * MathF.Sin(th), zc - Rs * MathF.Cos(th))); }
                }
                Scallop(-Zs);
                float cx = Xo - Dslot + Rsl;
                l.Add(new Vector2(Xo, -Rsl));
                for (int k = 0; k <= 14; k++) { float an = -MathF.PI * 0.5f - MathF.PI * k / 14f; l.Add(new Vector2(cx + Rsl * MathF.Cos(an), Rsl * MathF.Sin(an))); }
                l.Add(new Vector2(Xo, Rsl));
                Scallop(Zs);
                l.Add(new Vector2(Xo, hf - Ch)); l.Add(new Vector2(Xo - Ch, hf));
                return l;
            }
        }

        /// <summary>The flat base plate: a rectangle with the notched outline at both ends.</summary>
        private static void K1Base(Mesh m)
        {
            float hw = K1.W * 0.5f;
            var e = K1.EndEdge(hw);
            var poly = new List<Vector2>(e);
            for (int i = 0; i < e.Count; i++) poly.Add(new Vector2(-e[i].X, -e[i].Y));
            Slab(m, poly, 0f, K1.Tb, Paint);
        }

        /// <summary>
        /// The cover, folded from one sheet: the top's edges bent down round R into four walls that do not meet at the
        /// corners, a slit up each corner ending in a drilled relief hole in the top; the end walls stepped out near
        /// the foot and turned out into a flange matching the base plate's end, a U-slot in it for the bolt.
        /// </summary>
        private static void K1Cover(Mesh m, K1 k, Func<Vector3, Vector3> D = null, float tearAt = -1f, int inner = Paint)
        {
            D ??= p => p;
            float hw = K1.W * 0.5f, a = k.A, b = hw - K1.R, arc = K1.R * MathF.PI * 0.5f, hf = hw - K1.Gap;

            // ---- the whole cover, one folded sheet on its flat pattern (s along the length, w across) ----
            // |s| <= a top, then the end bend, then down the stepped end wall and its foot bend (by arc length);
            // |w| <= b top, then the side bend, then down the side wall. The corners between bends are cut away
            // (the slit), a relief hole drilled where the slits meet the top.
            const int nb = 8, nWall = 16, nFoot = 5, nSide = 8;
            float ds = arc / nb, Dref = 0.05f;
            var prof = new List<Vector2>[2]; var cum = new List<float>[2];
            foreach (int e in new[] { -1, 1 })
            {
                int ix = e > 0 ? 1 : 0; float he = e > 0 ? k.HP : k.HN, y1 = k.Top(e * a) - K1.R, y0 = K1.Tb + K1.Tc + K1.Rf;
                var p = new List<Vector2>();
                for (int j = 0; j <= nWall; j++) { float y = y1 + (y0 - y1) * j / nWall; p.Add(new Vector2(K1.XEnd(y, he), y)); }
                for (int j = 1; j <= nFoot; j++) { float ph = MathF.PI * 0.5f * j / nFoot; p.Add(new Vector2(K1.XLow + K1.Rf - K1.Rf * MathF.Cos(ph), y0 - K1.Rf * MathF.Sin(ph))); }
                var c = new List<float> { 0f };
                for (int j = 1; j < p.Count; j++) c.Add(c[j - 1] + (p[j] - p[j - 1]).Length());
                prof[ix] = p; cum[ix] = c;
            }
            Vector2 Prof(int e, float L)
            {
                var p = prof[e > 0 ? 1 : 0]; var c = cum[e > 0 ? 1 : 0];
                for (int j = 1; j < p.Count; j++)
                    if (L <= c[j] + 1e-7f) { float f = (L - c[j - 1]) / Math.Max(1e-9f, c[j] - c[j - 1]); return Vector2.Lerp(p[j - 1], p[j], Math.Clamp(f, 0f, 1f)); }
                return p[^1];
            }

            var S = new List<float>();
            for (int j = cum[0].Count - 1; j >= 1; j--) S.Add(-(a + arc + cum[0][j]));
            S.AddRange(Seq((-a - arc, -a, nb), (-a, -a + 0.009f, 6), (-a + 0.009f, a - 0.009f, 30), (a - 0.009f, a, 6), (a, a + arc, nb)));
            for (int j = 1; j < cum[1].Count; j++) S.Add(a + arc + cum[1][j]);
            var Wl = new List<float>();
            for (int j = nSide; j >= 1; j--) Wl.Add(-(b + arc + Dref * j / nSide));
            Wl.AddRange(Seq((-b - arc, -b, nb), (-b, -b + 0.009f, 6), (-b + 0.009f, b - 0.009f, 14), (b - 0.009f, b, 6), (b, b + arc, nb)));
            for (int j = 1; j <= nSide; j++) Wl.Add(b + arc + Dref * j / nSide);

            Vector3 Map(float sd, float wd)
            {
                float ss = Math.Abs(sd), ww = Math.Abs(wd); int es = sd < 0f ? -1 : 1, ew = wd < 0f ? -1 : 1;
                float he = es > 0 ? k.HP : k.HN, y1 = k.Top(es * a) - K1.R;
                if (ss <= a + 1e-7f)
                {
                    float ty = k.Top(sd);
                    if (ww <= b) return P(sd, ty, wd);
                    if (ww <= b + arc) { float pw = (ww - b) / K1.R; return P(sd, ty - K1.R + K1.R * MathF.Cos(pw), ew * (b + K1.R * MathF.Sin(pw))); }
                    float t = (ww - b - arc) / Dref; return P(sd, ty - K1.R - t * (ty - K1.R - K1.Tb), ew * hw);
                }
                if (ss <= a + arc + 1e-7f)
                {
                    float ps = (ss - a) / K1.R;
                    if (ww <= b) return P(es * (a + K1.R * MathF.Sin(ps)), y1 + K1.R * MathF.Cos(ps), wd);
                    if (ww < b + arc) { float pw = (ww - b) / K1.R; return P(es * (a + K1.R * MathF.Sin(ps)), y1 + K1.R * MathF.Cos(ps) * MathF.Cos(pw), ew * (b + K1.R * MathF.Sin(pw))); }
                    float t = (ww - b - arc) / Dref, y = y1 - t * (y1 - K1.Tb), f = Math.Min(1f, (ss - a) / (arc - ds));
                    return P(es * (a + f * (K1.XEnd(y, he) - K1.Gap - a)), y, ew * hw);
                }
                var q = Prof(es, ss - a - arc);
                if (ww <= b) return P(es * q.X, q.Y, wd);
                float g = Math.Min(1f, (ww - b) / (arc - ds));
                return P(es * q.X, q.Y, ew * (b + g * (hf - b)));
            }

            int ns = S.Count, nw = Wl.Count;
            float TearLine(float w, int e) => a + arc + tearAt + 0.0035f + 0.7f * Jag(w * 1.3f, e < 0 ? 11 : 17) + 0.002f * Wave(P(w * 3f, 0f, e), 19);
            var G = new Vector3[ns, nw]; var ok = new bool[ns, nw]; var UVd = new Vector2[ns, nw];
            const float cell = 0.0015f;
            for (int i = 0; i < ns; i++)
                for (int j = 0; j < nw; j++)
                {
                    float s = S[i], w = Wl[j], ss = Math.Abs(s), ww = Math.Abs(w);
                    bool keep = !(ss > a + 1e-6f && ss < a + arc - 1e-6f && ww > b + 1e-6f && ww < b + arc - 1e-6f)
                             && !(ss >= a + arc - 1e-6f && ww >= b + arc - 1e-6f);
                    // Torn off at the end bends: only the end walls below a ragged line are left. The row just inside
                    // the line is pulled onto it, so the tear is a ragged curve, not a staircase of cells.
                    if (tearAt >= 0f)
                    {
                        float tl = TearLine(w, s < 0f ? -1 : 1);
                        if (ss < tl)
                        {
                            // Rows up to two inside the line fold onto it, so neighbouring columns meet along the tear.
                            bool edgeRow = false;
                            for (int st = 1; st <= 2; st++) { int o = s < 0f ? i - st : i + st; if (o >= 0 && o < ns && Math.Abs(S[o]) >= tl && Math.Sign(S[o]) == Math.Sign(s)) edgeRow = true; }
                            if (edgeRow) { s = MathF.CopySign(tl, s); ss = tl; } else keep = false;
                        }
                    }
                    if (ss <= a + arc + 1e-6f && ww <= b + arc + 1e-6f)
                    {
                        var c = new Vector2(s < 0f ? -a : a, w < 0f ? -b : b);
                        var d = new Vector2(s, w) - c; float dl = d.Length(), f = K1.Rh - dl;
                        if (f > 0.7f * cell) keep = false;
                        else if (f > -0.5f * cell && dl > 1e-7f) { var q = c + d / dl * K1.Rh; s = q.X; w = q.Y; }
                    }
                    ok[i, j] = keep;
                    G[i, j] = D(Map(s, w)); UVd[i, j] = new Vector2(s, w);
                }
            Sheet(m, G, true, K1.Tc, Paint, inner, Paint, null, ok, tearAt >= 0f ? Bare : Paint, UVd);

            var hole = new Mesh(); hole.Current = Dark; B.YDisc(hole, Vector2.Zero, 0f, 0.0022f, 0.00005f, 20);
            foreach (int e in new[] { -1, 1 })
            {
                // The flange, cut to the base plate's end outline.
                var fl = K1.EndEdge(hf);
                fl.Add(new Vector2(K1.XLow + K1.Rf, hf)); fl.Add(new Vector2(K1.XLow + K1.Rf, -hf));
                if (e < 0) for (int i = 0; i < fl.Count; i++) fl[i] = new Vector2(-fl[i].X, fl[i].Y);
                Slab(m, fl, K1.Tb, K1.Tb + K1.Tc, Paint, D);
                foreach (float zh in new[] { -0.058f, 0.058f })
                    OnSurface(m, hole, D, P(e * (K1.Xo - 0.0075f), K1.Tb + K1.Tc, zh));
            }
        }

        /// <summary>A light scorch on the base plate where the charge went off under the cover.</summary>
        private static void K1Scorch(Mesh m)
        {
            // Three nested blotches, light to heavy, each a little higher, so the soot fades out toward the edge.
            const int n = 96;
            float[] size = { 1f, 0.72f, 0.45f };
            for (int l = 0; l < 3; l++)
            {
                var c = P(0.004f, K1.Tb + 0.00008f * (l + 1), -0.003f);
                m.Current = Scorch + l;
                for (int i = 0; i < n; i++)
                {
                    Vector3 Rim(int k)
                    {
                        float th = 2f * MathF.PI * k / n;
                        float r = size[l] * (1f + 0.16f * MathF.Sin(3f * th + 1f + l) + 0.10f * MathF.Sin(7f * th + 2f + 2f * l)
                                  + 0.07f * MathF.Sin(13f * th + 0.5f + 3f * l) + 0.04f * MathF.Sin(23f * th + l));
                        return c + new Vector3(0.11f * r * MathF.Cos(th), 0f, 0.05f * r * MathF.Sin(th));
                    }
                    Tri(m, c, Rim(i), Rim(i + 1), Vector3.UnitY, Vector3.UnitY, Vector3.UnitY);
                }
            }
        }

        /// <summary>
        /// The end walls' bend outward: each turns about its foot, more the higher up and the nearer the middle, as
        /// the blast pushed it away.
        /// </summary>
        private static Vector3 SplayEnds(Vector3 p)
        {
            int e = p.X < 0f ? -1 : 1;
            float px = e * (K1.XLow - 0.002f), py = K1.Tb + K1.Tc + K1.Rf, h = Math.Max(0f, p.Y - py);
            float mid = 1f - MathF.Pow(Math.Clamp(p.Z / (K1.W * 0.5f), -1f, 1f), 2f);
            float th = e * 0.8f * MathF.Pow(Math.Min(1f, h / 0.04f), 1.1f) * (0.75f + 0.45f * mid) * (1f + 0.12f * Wave(P(0f, 0f, p.Z), 23));
            float vx = p.X - px, vy = p.Y - py, c = MathF.Cos(th), s = MathF.Sin(th);
            var q = P(px + vx * c + vy * s, py - vx * s + vy * c, p.Z);
            return q + new Vector3(e * 0.0015f * Wave(p, 29) * Math.Min(1f, h / 0.02f), 0f, 0f);
        }

        /// <summary>
        /// The cover lifted off its far bolt and swung up about its pinned end (+x), bending along its whole length,
        /// the top bulged by the blast and the sides bowed out; the sheet stays whole.
        /// </summary>
        private static Func<Vector3, Vector3> HingeUp(K1 k) => p0 =>
        {
            float hw = K1.W * 0.5f, u = Math.Clamp((p0.X + K1.XLow) / (2f * K1.XLow), 0f, 1f);
            float v = Math.Clamp(p0.Z / hw, -1f, 1f), hh = Math.Clamp((p0.Y - K1.Tb) / Math.Max(0.02f, k.Top(p0.X) - K1.Tb), 0f, 1f);
            // The blast's bulge: the top up, the sides out, most in the middle.
            float mid = MathF.Sin(MathF.PI * u) * (1f - v * v);
            var p = p0 + new Vector3(0f, 0.013f * mid * hh * hh, MathF.Sign(p0.Z) * 0.009f * MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.PI * hh))
                       + new Vector3(0.0012f, 0.0018f, 0.0012f) * Wave(p0, 31) * hh;
            // The swing: about the pinned flange's bend, more the farther along the sheet from it.
            float px = K1.XLow + K1.Rf, py = K1.Tb + K1.Tc;
            float d = Math.Max(0f, (px - p.X) + 0.6f * Math.Max(0f, p.Y - py));
            float th = 0.95f * MathF.Pow(Math.Clamp(d / (2f * K1.XLow + 0.04f), 0f, 1.2f), 0.85f) * (1f + 0.08f * v);
            float vx = p.X - px, vy = p.Y - py, c = MathF.Cos(th), s = MathF.Sin(th);
            return P(px + vx * c + vy * s, py - vx * s + vy * c, p.Z);
        };

        /// <summary>The cover blown off whole: bulged by the blast, crumpled a little.</summary>
        private static Vector3 Blown(Vector3 p0)
        {
            float hw = K1.W * 0.5f, u = Math.Clamp((p0.X + K1.XLow) / (2f * K1.XLow), 0f, 1f), v = Math.Clamp(p0.Z / hw, -1f, 1f);
            float hh = Math.Clamp((p0.Y - K1.Tb) / 0.06f, 0f, 1f), mid = MathF.Sin(MathF.PI * u) * (1f - v * v);
            return p0 + new Vector3(MathF.Sign(p0.X) * 0.006f * hh * (1f - v * v), 0.016f * mid * hh * hh, MathF.Sign(p0.Z) * 0.01f * MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.PI * hh))
                      + new Vector3(0.0015f, 0.002f, 0.0015f) * Wave(p0, 37) * hh;
        }

        /// <summary>The bolt in each end's U-slot, through the cover's flange into the base plate.</summary>
        private static void K1Bolts(Mesh m)
        {
            foreach (int e in new[] { -1, 1 })
                EraModel.Bolt(m, e * (K1.Xo - K1.Dslot + K1.Rsl), 0f, K1.Tb + K1.Tc, 0.0042f);
        }

        /// <summary>
        /// Kontakt-1: plates 2 = the box, 1 = the wedge. A flat steel base plate, the folded cover over it, a bolt at
        /// each end in the U-slot of the cover's flange. Spent: CoverGone, the base plate alone, lightly scorched;
        /// Torn, the cover torn off at both end bends, the end walls left on their bolted flanges and bent outward;
        /// Peeled, the cover whole but bent and swung up about its pinned (+x) end, slipped off the other bolt;
        /// LooseCover, the blown-off cover on its own.
        /// </summary>
        internal static Mesh Kontakt1(int plates, EraState s)
        {
            var k = new K1(plates);
            var m = new Mesh();
            if (s == EraState.LooseCover) { K1Cover(m, k, Blown, -1f, Soot); return m; }
            K1Base(m);
            if (s != EraState.Intact) K1Scorch(m);
            switch (s)
            {
                case EraState.CoverGone: return m;
                case EraState.Torn: K1Cover(m, k, SplayEnds, 0f, Soot); break;
                case EraState.Peeled: K1Cover(m, k, HingeUp(k), -1f, Soot); break;
                default: K1Cover(m, k); break;
            }
            K1Bolts(m);
            return m;
        }

        /// <summary>Kontakt-1: the cover's top height (m) at x along the tile (the wedge slopes from -x low to +x high).</summary>
        internal static float Kontakt1Top(int plates, float x) => new K1(plates).Top(x);

        /// <summary>The parts apart, for the preview: base plate or cover alone.</summary>
        internal static Mesh Kontakt1Part(int plates, bool cover)
        {
            var m = new Mesh();
            if (cover) K1Cover(m, new K1(plates)); else K1Base(m);
            return m;
        }

        // ================================================================ Kontakt-5

        /// <summary>
        /// Kontakt-5 at length L (x) and width W (z); height fixed. bolted: two bolts at diagonal corners into poles under
        /// the plate; unbolted tiles have neither (and sit 10 mm lower).
        /// </summary>
        internal static Mesh Kontakt5(float L, float W, bool bolted, EraState s)
        {
            var m = new Mesh();
            bool poles = bolted, bolts = bolted;   // no bolts, no poles
            const float depth = 0.040f, t = 0.003f, tp = 0.015f, gas = 0.003f, rb = 0.010f, rf = 0.003f, fw = 0.008f, insetX = 0.045f, insetZ = 0.012f, rp = 0.002f;
            float yb = poles ? 0.010f : 0f, yfTop = yb + depth, yfOut = yfTop - t, yp0 = yfTop + gas, yp1 = yp0 + tp;
            bool spent = s != EraState.Intact;
            var boltsAt = new[] { new Vector2(-L / 2 + 0.022f, W / 2 - 0.022f), new Vector2(L / 2 - 0.022f, -W / 2 + 0.022f) };
            float hl = L * 0.5f, hw = W * 0.5f;

            if (s != EraState.LooseCover)
            {
                // The pan: bottom, rounded walls, a flange out under the gasket.
                float lt = L * 0.5f - insetX, wt = W * 0.5f - insetZ, A = lt - rb, Bc = wt - rb;
                float q1 = rb * MathF.PI * 0.5f, lv = (yfOut - rf) - (yb + rb), q2 = rf * MathF.PI * 0.5f, ext = q1 + lv + q2 + fw;
                Vector2 Prof(float e)
                {
                    if (e <= q1) { float th = e / rb; return new Vector2(rb * MathF.Sin(th), yb + rb * (1f - MathF.Cos(th))); }
                    e -= q1;
                    if (e <= lv) return new Vector2(rb, yb + rb + e);
                    e -= lv;
                    if (e <= q2) { float ph = e / rf; return new Vector2(rb + rf - rf * MathF.Cos(ph), yfOut - rf + rf * MathF.Sin(ph)); }
                    return new Vector2(rb + rf + Math.Min(e - q2, fw), yfOut);
                }
                float bulge = s switch { EraState.Torn => 0.008f, EraState.Peeled => 0.011f, EraState.CoverGone => 0.005f, _ => 0f };
                Vector3 Pan(Vector3 p)
                {
                    if (bulge <= 0f) return p;
                    float h = Math.Clamp((p.Y - yb) / depth, 0f, 1f);
                    var dir = new Vector2(p.X / Math.Max(lt, 1e-3f), p.Z / Math.Max(wt, 1e-3f));
                    if (dir.LengthSquared() < 1e-6f) return p;
                    dir = Vector2.Normalize(dir) * bulge * MathF.Sin(MathF.PI * h);
                    var q = p + new Vector3(dir.X, 0.0015f * Wave(p, 27) * h, dir.Y);
                    if (s == EraState.Peeled && p.X > lt - rb && p.Y > yfOut - 0.002f) q.Y += (p.X - (lt - rb)) * 0.5f; // flange bent up
                    return q;
                }
                float[] a = Seq((-(A + ext), -A, 30), (-A, A, Math.Max(8, (int)(A * 160f))), (A, A + ext, 30));
                float[] b = Seq((-(Bc + ext), -Bc, 30), (-Bc, Bc, Math.Max(6, (int)(Bc * 160f))), (Bc, Bc + ext, 30));
                var G = new Vector3[a.Length, b.Length];
                for (int i = 0; i < a.Length; i++) for (int j = 0; j < b.Length; j++) G[i, j] = Pan(RR(a[i], b[j], A, Bc, Prof));
                Sheet(m, G, false, t, Paint, spent ? Soot : Paint, Paint);

                if (poles)
                    foreach (var c in boltsAt)
                    {
                        m.Current = Paint;
                        B.YCylinder(m, c, 0.0145f, 0.0145f, 0f, 0.002f, 32);
                        B.YCylinder(m, c, 0.0145f, 0.0105f, 0.002f, 0.009f, 32);
                        B.YCylinder(m, c, 0.0105f, 0.0105f, 0.009f, yfTop, 32);
                    }
                if (s is EraState.Intact or EraState.Torn or EraState.Peeled) Box(m, Dark, -hl - 0.001f, yfTop, -hw - 0.001f, hl + 0.001f, yp0, hw + 0.001f); // gasket
            }

            if (s == EraState.CoverGone)
            {
                if (poles)
                    foreach (var c in boltsAt)
                    {
                        m.Current = Bare;
                        B.YCylinder(m, c, 0.0055f, 0.0055f, yfTop, yfTop + 0.014f, 16); B.YDisc(m, c, 0f, 0.0055f, yfTop + 0.014f, 16);
                    }
                return m;
            }

            // ---- the cover plate ----

            Func<Vector3, Vector3> D = s switch
            {
                EraState.Torn => p =>
                {
                    float u = p.X / hl, v = p.Z / hw, w = Math.Max(0f, 1f - u * u) * Math.Max(0f, 1f - v * v);
                    float lift = 0.05f * MathF.Pow(Smooth((p.X + hl - 0.05f) / (L - 0.05f)), 1.5f);
                    return p + new Vector3(0f, 0.032f * w + lift + 0.0015f * Wave(p, 21), 0f);
                },
                EraState.Peeled => p =>
                {
                    float u = p.X / hl, v = p.Z / hw, w = Math.Max(0f, 1f - u * u) * Math.Max(0f, 1f - v * v);
                    var q = p + new Vector3(0f, 0.03f * w + 0.0015f * Wave(p, 23), 0f);
                    float h = -hl + 0.06f, d = q.X - h;
                    if (d <= 0f) return q;
                    float th = 0.7f * Smooth(d / 0.12f) * (1f + 0.35f * p.Z / hw);
                    float vx = q.X - h, vy = q.Y - yp1, c = MathF.Cos(th), sn = MathF.Sin(th);
                    return P(h + vx * c - vy * sn, yp1 + vx * sn + vy * c, q.Z);
                },
                EraState.LooseCover => p =>
                {
                    float u = p.X / hl, v = p.Z / hw, w = Math.Max(0f, 1f - u * u) * Math.Max(0f, 1f - v * v);
                    return p + new Vector3(0f, 0.025f * w + 0.015f * u * v + 0.0015f * Wave(p, 25), 0f);
                },
                _ => p => p,
            };
            {
                float A = hl - rp, Bc = hw - rp, ext = rp * MathF.PI * 0.5f + tp - rp;
                int nA = Math.Max(10, (int)(L * 140f)), nB = Math.Max(6, (int)(W * 140f));
                float[] a = Seq((-(A + ext), -A, 8), (-A, A, nA), (A, A + ext, 8));
                float[] b = Seq((-(Bc + ext), -Bc, 8), (-Bc, Bc, nB), (Bc, Bc + ext, 8));
                var top = new Vector3[a.Length, b.Length];
                for (int i = 0; i < a.Length; i++) for (int j = 0; j < b.Length; j++) { var r = RR(a[i], b[j], A, Bc, e => RollDown(e, rp, tp)); top[i, j] = D(P(r.X, yp1 + r.Y, r.Z)); }
                Surface(m, top, true, Paint);
                float[] a2 = Seq((-(A + rp), -A, 2), (-A, A, nA), (A, A + rp, 2)), b2 = Seq((-(Bc + rp), -Bc, 2), (-Bc, Bc, nB), (Bc, Bc + rp, 2));
                var bot = new Vector3[a2.Length, b2.Length];
                for (int i = 0; i < a2.Length; i++) for (int j = 0; j < b2.Length; j++) { var r = RR(a2[i], b2[j], A, Bc, e => new Vector2(Math.Min(e, rp), 0f)); bot[i, j] = D(P(r.X, yp0, r.Z)); }
                Surface(m, bot, false, spent ? Soot : Paint);
            }

            if (bolts)
                for (int k = 0; k < 2; k++)
                {
                    var c = boltsAt[k];
                    bool held = s == EraState.Intact || k == 0 && s != EraState.LooseCover;
                    if (held) { var p = D(P(c.X, yp1, c.Y)); EraModel.Bolt(m, p.X, p.Z, p.Y, 0.0075f); continue; }
                    OnSurface(m, TornHole(0.0085f), D, P(c.X, yp1, c.Y));
                    if (s != EraState.LooseCover)
                    {
                        m.Current = Bare;
                        B.YCylinder(m, c, 0.0055f, 0.0055f, yfTop, yp0 + 0.012f, 16); B.YDisc(m, c, 0f, 0.0055f, yp0 + 0.012f, 16);
                    }
                }
            return m;
        }

        /// <summary>
        /// Kontakt-5, six-sided: a long hexagonal plate (corners cut at both ends) on two poles, a bolt through each end
        /// into its pole. L, W resize; height is fixed. Functioned, only the poles are left, each bent away from the
        /// blast, the bolts sheared off on top.
        /// </summary>
        internal static Mesh Kontakt5Hex(float L, float W, EraState s)
        {
            var m = new Mesh();
            const float tp = 0.015f, yp0 = 0.053f, yp1 = yp0 + tp;
            float hl = L * 0.5f, hw = W * 0.5f, cut = Math.Min(0.7f * hw, 0.2f * hl);
            var boltsAt = new[] { new Vector2(-hl + 0.032f, 0f), new Vector2(hl - 0.032f, 0f) };

            // Poles: upright when whole, bent away from the middle when spent, a sheared bolt stub on top.
            if (s != EraState.LooseCover)
                foreach (var c in boltsAt)
                {
                    var pole = new Mesh();
                    pole.Current = Paint;
                    B.YCylinder(pole, Vector2.Zero, 0.0145f, 0.0145f, 0f, 0.002f, 32);
                    B.YCylinder(pole, Vector2.Zero, 0.0145f, 0.0105f, 0.002f, 0.009f, 32);
                    B.YCylinder(pole, Vector2.Zero, 0.0105f, 0.0105f, 0.009f, yp0, 32);
                    if (s != EraState.Intact)
                    {
                        B.YDisc(pole, Vector2.Zero, 0.0055f, 0.0105f, yp0, 32);
                        pole.Current = Bare;
                        B.YCylinder(pole, Vector2.Zero, 0.0055f, 0.0055f, yp0, yp0 + 0.011f, 16);
                        B.YDisc(pole, Vector2.Zero, 0f, 0.0055f, yp0 + 0.011f, 16);
                    }
                    float tilt = s == EraState.Intact ? 0f : 0.16f;
                    var n = Vector3.Normalize(new Vector3(MathF.Sign(c.X) * MathF.Sin(tilt), MathF.Cos(tilt), 0.25f * MathF.Sin(tilt)));
                    Place(m, pole, P(c.X, 0f, c.Y), n);
                }
            if (s != EraState.Intact && s != EraState.LooseCover) return m;

            // The plate: a hexagon swept out from its centre (deformable), bolts at the ends.
            var outline = new List<Vector2> { new(hl, 0f), new(hl - cut, hw), new(-hl + cut, hw), new(-hl, 0f), new(-hl + cut, -hw), new(hl - cut, -hw) };
            float per = 0f; for (int i = 0; i < 6; i++) per += (outline[(i + 1) % 6] - outline[i]).Length();
            int nP = Math.Max(72, (int)(per * 260f)), nR = 18;
            Vector2 At(float t)
            {
                float d = t * per;
                for (int i = 0; i < 6; i++)
                {
                    var a = outline[i]; var b = outline[(i + 1) % 6]; float len = (b - a).Length();
                    if (d <= len) return a + (b - a) * (d / len);
                    d -= len;
                }
                return outline[0];
            }
            Func<Vector3, Vector3> D = s == EraState.LooseCover
                ? p => { float u = p.X / hl, v = p.Z / hw, w = Math.Max(0f, 1f - u * u) * Math.Max(0f, 1f - v * v); return p + new Vector3(0f, 0.022f * w + 0.012f * u * v + 0.0015f * Wave(p, 29), 0f); }
                : p => p;
            const int gx = 96, gz = 28;
            var G = new Vector3[gx + 1, gz + 1];
            for (int i = 0; i <= gx; i++)
                for (int j = 0; j <= gz; j++)
                {
                    float x = -hl + 2f * hl * i / gx, half = hw * Math.Min(1f, (hl - Math.Abs(x)) / cut);
                    G[i, j] = D(P(x, yp1, -half + 2f * half * j / gz));
                }
            Sheet(m, G, true, tp, Paint, s == EraState.LooseCover ? Soot : Paint, Paint);
            foreach (var c in boltsAt)
            {
                if (s == EraState.LooseCover) OnSurface(m, TornHole(0.0085f), D, P(c.X, yp1, c.Y));
                else EraModel.Bolt(m, c.X, c.Y, yp1, 0.0075f);
            }
            return m;
        }

        // ================================================================ Blazer

        /// <summary>Blazer at length L (x) and width W (z), fixed height: a tray under a folded-edge cover, a bolt in each corner or none.</summary>
        internal static Mesh Blazer(float L, float W, bool bolts, EraState s)
        {
            var m = new Mesh();
            const float H = 0.035f, t = 0.002f, rim = 0.010f, r = 0.003f, rb = 0.003f, gap = 0.0005f;
            float hl = L * 0.5f, hw = W * 0.5f;
            bool spent = s != EraState.Intact;
            var boltsAt = new[] { new Vector2(-hl + 0.02f, hw - 0.02f), new Vector2(hl - 0.02f, hw - 0.02f), new Vector2(-hl + 0.02f, -hw + 0.02f), new Vector2(hl - 0.02f, -hw + 0.02f) };

            if (s != EraState.LooseCover)
            {
                float lt = hl - t - gap, wt = hw - t - gap, A = lt - rb, Bc = wt - rb, q = rb * MathF.PI * 0.5f, lv = H - t - rb, ext = q + lv;
                Vector2 Prof(float e)
                {
                    if (e <= q) { float th = e / rb; return new Vector2(rb * MathF.Sin(th), rb * (1f - MathF.Cos(th))); }
                    return new Vector2(rb, rb + Math.Min(e - q, lv - 0.0005f));
                }
                float bulge = s switch { EraState.Torn => 0.006f, EraState.Peeled => 0.008f, EraState.Corners => 0.007f, EraState.CoverGone => 0.004f, _ => 0f };
                float[] a = Seq((-(A + ext), -A, 12), (-A, A, Math.Max(8, (int)(A * 120f))), (A, A + ext, 12));
                float[] b = Seq((-(Bc + ext), -Bc, 12), (-Bc, Bc, Math.Max(8, (int)(Bc * 120f))), (Bc, Bc + ext, 12));
                var G = new Vector3[a.Length, b.Length];
                for (int i = 0; i < a.Length; i++)
                    for (int j = 0; j < b.Length; j++)
                    {
                        var p = RR(a[i], b[j], A, Bc, Prof);
                        if (bulge > 0f)
                        {
                            var dir = new Vector2(p.X / lt, p.Z / wt);
                            if (dir.LengthSquared() > 1e-6f) { dir = Vector2.Normalize(dir) * bulge * MathF.Sin(MathF.PI * Math.Clamp(p.Y / H, 0f, 1f)); p += new Vector3(dir.X, 0f, dir.Y); }
                        }
                        G[i, j] = p;
                    }
                Sheet(m, G, false, t, Paint, spent ? Soot : Paint, Paint);
                if (s == EraState.CoverGone)
                {
                    if (bolts)
                        foreach (var c in boltsAt)
                        {
                            m.Current = Bare;
                            B.YCylinder(m, c, 0.004f, 0.004f, t, t + 0.012f, 16); B.YDisc(m, c, 0f, 0.004f, t + 0.012f, 16);
                        }
                    return m;
                }
            }

            var cover = new Cover { HL = hl, HW = hw, R = r, Depth = rim, T = t, Top = _ => H };
            int nA = Math.Max(24, (int)(L * 220f)), nB = Math.Max(24, (int)(W * 220f));
            Func<Vector3, Vector3> D = p => p;
            switch (s)
            {
                case EraState.Intact: cover.Whole(m, D, Paint, Paint, nA, nB); break;
                case EraState.LooseCover: D = p => cover.Bulge(p, 0.12f * Math.Min(hl, hw), 51, 0.003f); cover.Whole(m, D, Soot, Bare, nA, nB); break;
                case EraState.Torn: cover.Torn(m, 31, nA, nB); break;
                case EraState.Peeled: cover.Peeled(m, 37, nA, nB); break;
                case EraState.Corners:
                {
                    // Only the bolted corners are left, each bent up away from its bolt.
                    Vector2 Nearest(Vector3 p) => new(p.X < 0 ? -hl : hl, p.Z < 0 ? -hw : hw);
                    float rk = Math.Min(0.05f, 0.4f * Math.Min(hl, hw));
                    D = p =>
                    {
                        var c = Nearest(p); float d = new Vector2(p.X - c.X, p.Z - c.Y).Length();
                        return p + new Vector3(0f, 0.3f * Math.Max(0f, d - 0.02f) + 0.002f * Wave(p, 73), 0f);
                    };
                    var kept = new Func<Vector3, bool>(p => { var c = Nearest(p); return new Vector2(p.X - c.X, p.Z - c.Y).Length() < rk + 0.012f * Wave(P(p.X, 0f, p.Z), 74); });
                    cover.Whole(m, D, Soot, Paint, nA * 2, nB * 2, kept);
                    break;
                }
            }
            if (bolts)
                foreach (var c in boltsAt)
                {
                    if (s == EraState.LooseCover) OnSurface(m, TornHole(0.005f), D, P(c.X, H, c.Y));
                    else if (s == EraState.Peeled && c.X < 0f) { m.Current = Bare; B.YCylinder(m, c, 0.004f, 0.004f, H - 0.004f, H + 0.004f, 16); B.YDisc(m, c, 0f, 0.004f, H + 0.004f, 16); }
                    else { var p = D(P(c.X, H, c.Y)); EraModel.Bolt(m, p.X, p.Z, p.Y, 0.0045f); }
                }
            return m;
        }
    }
}
