using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// Cast-shape modeller (design\style-guide.md, "Cast forms"). A casting is one solid described as a signed distance
    /// field (metres, negative inside): rounded primitives merged with smooth unions, so every joint gets a fillet and
    /// every edge a radius, as poured metal does. The field is meshed by surface nets on a uniform grid, each vertex
    /// projected onto the true surface, then reduced by quadric edge collapse (new vertices projected back onto the
    /// surface) to the triangle count asked for. Normals come from the field's gradient.
    ///
    /// Mirror-symmetric parts are meshed as their +x half, open on the plane x = 0 (seam vertices pinned to it, never
    /// moved by the reduction), and mirrored, so the two halves match exactly.
    /// </summary>
    internal static class Cast
    {
        // ------------------------------------------------------------------------------------------ primitives

        private static float Sq(float v) => v * v;

        /// <summary>A box of half-size h about c, every edge rounded with radius r (the outer size stays h).</summary>
        internal static float Box(Vector3 p, Vector3 c, Vector3 h, float r)
        {
            var q = Vector3.Abs(p - c) - h + new Vector3(r);
            return Vector3.Max(q, Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f) - r;
        }

        /// <summary>A cylinder along x from x0 to x1, axis at (y, z), radius R, its end edges rounded with r.</summary>
        internal static float CylX(Vector3 p, float x0, float x1, float y, float z, float R, float r)
        {
            float d = new Vector2(p.Y - y, p.Z - z).Length() - R + r;
            float dx = MathF.Abs(p.X - (x0 + x1) * 0.5f) - ((x1 - x0) * 0.5f - r);
            return MathF.Sqrt(Sq(MathF.Max(d, 0f)) + Sq(MathF.Max(dx, 0f))) + MathF.Min(MathF.Max(d, dx), 0f) - r;
        }

        /// <summary>An endless cylinder along y, axis at (x, z): for holes.</summary>
        internal static float CylY(Vector3 p, float x, float z, float R) => new Vector2(p.X - x, p.Z - z).Length() - R;

        /// <summary>Signed distance to a simple polygon in the plane.</summary>
        internal static float Poly(Vector2 p, Vector2[] v)
        {
            float d = Vector2.DistanceSquared(p, v[0]), s = 1f;
            for (int i = 0, j = v.Length - 1; i < v.Length; j = i, i++)
            {
                Vector2 e = v[j] - v[i], w = p - v[i];
                var b = w - e * Math.Clamp(Vector2.Dot(w, e) / Vector2.Dot(e, e), 0f, 1f);
                d = MathF.Min(d, b.LengthSquared());
                bool c1 = p.Y >= v[i].Y, c2 = p.Y < v[j].Y, c3 = e.X * w.Y > e.Y * w.X;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * MathF.Sqrt(d);
        }

        /// <summary>A (z, y) outline run across x from x0 to x1, every edge and outline corner rounded with r (the outer size stays the
        /// outline's).</summary>
        internal static float PrismX(Vector3 p, Vector2[] zy, float x0, float x1, float r)
        {
            float d = Poly(new Vector2(p.Z, p.Y), Inset(zy, r));
            float dx = MathF.Abs(p.X - (x0 + x1) * 0.5f) - ((x1 - x0) * 0.5f - r);
            return MathF.Sqrt(Sq(MathF.Max(d, 0f)) + Sq(MathF.Max(dx, 0f))) + MathF.Min(MathF.Max(d, dx), 0f) - r;
        }

        /// <summary>An (x, y) section run along z from z0 to z1, every edge rounded with r.</summary>
        internal static float PrismZ(Vector3 p, Vector2[] xy, float z0, float z1, float r)
        {
            float d = Poly(new Vector2(p.X, p.Y), Inset(xy, r));
            float dz = MathF.Abs(p.Z - (z0 + z1) * 0.5f) - ((z1 - z0) * 0.5f - r);
            return MathF.Sqrt(Sq(MathF.Max(d, 0f)) + Sq(MathF.Max(dz, 0f))) + MathF.Min(MathF.Max(d, dz), 0f) - r;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Vector2[], float), Vector2[]> Insets = new();

        /// <summary>The outline moved in by r (mitred corners), cached per outline: a prism is this inset grown back by r,
        /// which rounds every corner of the outline with radius r as well as the edges at its ends.</summary>
        private static Vector2[] Inset(Vector2[] o, float r) => r <= 0f ? o : Insets.GetOrAdd((o, r), key =>
        {
            var (v, rr) = key;
            int n = v.Length;
            float area = 0f;
            for (int i = 0; i < n; i++) { var a = v[i]; var b = v[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; }
            float wind = area > 0f ? 1f : -1f;
            var en = new Vector2[n];
            for (int i = 0; i < n; i++) { var d = v[(i + 1) % n] - v[i]; en[i] = Vector2.Normalize(new Vector2(d.Y, -d.X) * wind); }
            var o2 = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var e0 = en[(i - 1 + n) % n]; var e1 = en[i];
                var m = Vector2.Normalize(e0 + e1);
                o2[i] = v[i] - m * (rr / MathF.Max(Vector2.Dot(m, e1), 0.3f));
            }
            return o2;
        });

        /// <summary>Smooth union: a fillet of about k where the two meet.</summary>
        internal static float Union(float a, float b, float k)
        {
            float h = MathF.Max(k - MathF.Abs(a - b), 0f) / k;
            return MathF.Min(a, b) - h * h * k * 0.25f;
        }

        /// <summary>Smooth subtraction of b from a: the cut's edge rounded by about k.</summary>
        internal static float Cut(float a, float b, float k) => -Union(-a, b, k);

        /// <summary>Distance to an axis-aligned bound, for skipping a casting's field far from it.</summary>
        internal static float Bound(Vector3 p, Vector3 lo, Vector3 hi)
        {
            var q = Vector3.Max(lo - p, p - hi);
            return Vector3.Max(q, Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0f);
        }

        // ------------------------------------------------------------------------------------------ meshing

        /// <summary>An indexed surface: positions, triangles (3 per face, outward winding), seam vertices.</summary>
        internal sealed class Surface
        {
            internal List<Vector3> P = new();
            internal List<int> T = new();
            internal List<bool> Seam = new();
            internal List<bool> SeamY = new();   // pinned to y = 0 (quartered parts)
            internal int Triangles => T.Count / 3;
        }

        private static Vector3 Grad(Func<Vector3, float> f, Vector3 p, float e) => new(
            f(p + new Vector3(e, 0, 0)) - f(p - new Vector3(e, 0, 0)),
            f(p + new Vector3(0, e, 0)) - f(p - new Vector3(0, e, 0)),
            f(p + new Vector3(0, 0, e)) - f(p - new Vector3(0, 0, e)));

        /// <summary>Moves p onto the surface along the gradient (a few Newton steps), within `reach` of where it started;
        /// seam points stay on x = 0.</summary>
        private static Vector3 Project(Func<Vector3, float> f, Vector3 p, float e, float reach, bool seam, bool seamY = false)
        {
            var start = p;
            for (int it = 0; it < 4; it++)
            {
                float v = f(p);
                var g = Grad(f, p, e) / (2f * e);
                if (seam) g.X = 0f;
                if (seamY) g.Y = 0f;
                float gg = g.LengthSquared();
                if (gg < 1e-12f) break;
                p -= g * (v / gg);
                if (seam) p.X = 0f;
                if (seamY) p.Y = 0f;
                if (MathF.Abs(v) < 1e-7f) break;
            }
            var d = p - start;
            if (d.Length() > reach) p = start + Vector3.Normalize(d) * reach;
            return p;
        }

        /// <summary>
        /// Surface nets over the box lo..hi at spacing h. With seamX, lo.X must be 0: the surface is cut open on x = 0
        /// for mirroring (the field must be symmetric across it).
        /// </summary>
        internal static Surface Contour(Func<Vector3, float> f, Vector3 lo, Vector3 hi, float h, bool seamX, bool seamY = false)
        {
            int nx = (int)MathF.Ceiling((hi.X - lo.X) / h) + 1, ny = (int)MathF.Ceiling((hi.Y - lo.Y) / h) + 1, nz = (int)MathF.Ceiling((hi.Z - lo.Z) / h) + 1;
            var v = new float[nx * ny * nz];
            int Id(int i, int j, int k) => (i * ny + j) * nz + k;
            Vector3 At(int i, int j, int k) => new(lo.X + i * h, lo.Y + j * h, lo.Z + k * h);
            Parallel.For(0, nx, i => { for (int j = 0; j < ny; j++) for (int k = 0; k < nz; k++) v[Id(i, j, k)] = f(At(i, j, k)); });

            int cx = nx - 1, cy = ny - 1, cz = nz - 1;
            int Cid(int i, int j, int k) => (i * cy + j) * cz + k;
            var cell = new int[cx * cy * cz];
            Array.Fill(cell, -1);
            var corner = new (int, int, int)[] { (0, 0, 0), (1, 0, 0), (0, 1, 0), (1, 1, 0), (0, 0, 1), (1, 0, 1), (0, 1, 1), (1, 1, 1) };
            var edges = new (int, int)[] { (0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7) };
            var s = new Surface();
            var cv = new float[8];
            var cp = new Vector3[8];
            float e = h * 0.05f;
            for (int i = 0; i < cx; i++)
                for (int j = 0; j < cy; j++)
                    for (int k = 0; k < cz; k++)
                    {
                        int neg = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            var (di, dj, dk) = corner[c];
                            cv[c] = v[Id(i + di, j + dj, k + dk)];
                            if (cv[c] < 0f) neg++;
                        }
                        if (neg == 0 || neg == 8) continue;
                        for (int c = 0; c < 8; c++) { var (di, dj, dk) = corner[c]; cp[c] = At(i + di, j + dj, k + dk); }
                        var sum = Vector3.Zero; int n = 0;
                        foreach (var (a, b) in edges)
                        {
                            if ((cv[a] < 0f) == (cv[b] < 0f)) continue;
                            float t = cv[a] / (cv[a] - cv[b]);
                            sum += cp[a] + (cp[b] - cp[a]) * t; n++;
                        }
                        var p = sum / n;
                        // A seam cell: the surface crosses its face on x = 0.
                        bool seam = seamX && i == 0 && !((cv[0] < 0f) == (cv[2] < 0f) && (cv[0] < 0f) == (cv[4] < 0f) && (cv[0] < 0f) == (cv[6] < 0f));
                        // And on y = 0 (quartered parts).
                        bool sy = seamY && j == 0 && !((cv[0] < 0f) == (cv[1] < 0f) && (cv[0] < 0f) == (cv[4] < 0f) && (cv[0] < 0f) == (cv[5] < 0f));
                        if (seam) p.X = 0f;
                        if (sy) p.Y = 0f;
                        p = Project(f, p, e, h * 1.5f, seam, sy);
                        cell[Cid(i, j, k)] = s.P.Count;
                        s.P.Add(p); s.Seam.Add(seam); s.SeamY.Add(sy);
                    }

            void Quad(int c0, int c1, int c2, int c3, Vector3 outward)
            {
                int a = cell[c0], b = cell[c1], c = cell[c2], d = cell[c3];
                if (a < 0 || b < 0 || c < 0 || d < 0) return;
                // Split along the shorter diagonal.
                if (Vector3.DistanceSquared(s.P[a], s.P[c]) <= Vector3.DistanceSquared(s.P[b], s.P[d])) { Add(a, b, c); Add(a, c, d); }
                else { Add(a, b, d); Add(b, c, d); }
                void Add(int x, int y, int z)
                {
                    if (Vector3.Dot(Vector3.Cross(s.P[y] - s.P[x], s.P[z] - s.P[x]), outward) < 0f) (y, z) = (z, y);
                    s.T.Add(x); s.T.Add(y); s.T.Add(z);
                }
            }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                    {
                        bool inA = v[Id(i, j, k)] < 0f;
                        if (i + 1 < nx && inA != (v[Id(i + 1, j, k)] < 0f) && j >= 1 && k >= 1 && j < cy && k < cz)
                            Quad(Cid(i, j - 1, k - 1), Cid(i, j, k - 1), Cid(i, j, k), Cid(i, j - 1, k), Vector3.UnitX * (inA ? 1f : -1f));
                        if (j + 1 < ny && inA != (v[Id(i, j + 1, k)] < 0f) && i >= 1 && k >= 1 && i < cx && k < cz)
                            Quad(Cid(i - 1, j, k - 1), Cid(i, j, k - 1), Cid(i, j, k), Cid(i - 1, j, k), Vector3.UnitY * (inA ? 1f : -1f));
                        if (k + 1 < nz && inA != (v[Id(i, j, k + 1)] < 0f) && i >= 1 && j >= 1 && i < cx && j < cy)
                            Quad(Cid(i - 1, j - 1, k), Cid(i, j - 1, k), Cid(i, j, k), Cid(i - 1, j, k), Vector3.UnitZ * (inA ? 1f : -1f));
                    }
            return s;
        }

        // ------------------------------------------------------------------------------------------ reduction

        private struct Quadric
        {
            internal double A2, AB, AC, AD, B2, BC, BD, C2, CD, D2;
            internal static Quadric Plane(Vector3 n, float d, double w) => new()
            {
                A2 = w * n.X * n.X, AB = w * n.X * n.Y, AC = w * n.X * n.Z, AD = w * n.X * d, B2 = w * n.Y * n.Y,
                BC = w * n.Y * n.Z, BD = w * n.Y * d, C2 = w * n.Z * n.Z, CD = w * n.Z * d, D2 = w * d * d,
            };
            public static Quadric operator +(Quadric a, Quadric b) => new()
            {
                A2 = a.A2 + b.A2, AB = a.AB + b.AB, AC = a.AC + b.AC, AD = a.AD + b.AD, B2 = a.B2 + b.B2,
                BC = a.BC + b.BC, BD = a.BD + b.BD, C2 = a.C2 + b.C2, CD = a.CD + b.CD, D2 = a.D2 + b.D2,
            };
            internal double Error(Vector3 p)
            {
                double x = p.X, y = p.Y, z = p.Z;
                return A2 * x * x + 2 * AB * x * y + 2 * AC * x * z + 2 * AD * x + B2 * y * y + 2 * BC * y * z + 2 * BD * y + C2 * z * z + 2 * CD * z + D2;
            }
        }

        /// <summary>Quadric edge collapse down to `target` triangles. Seam vertices never move; a new vertex is projected
        /// back onto the field's surface. Collapses that would fold a triangle over or pinch the surface are refused.</summary>
        internal static Surface Reduce(Surface src, int target, Func<Vector3, float> f, float h, float tolerance, float normalLimit, float maxEdge = 0f)
        {
            var P = new List<Vector3>(src.P);
            var seam = src.Seam.ToArray();
            for (int i = 0; i < seam.Length && i < src.SeamY.Count; i++) seam[i] |= src.SeamY[i];   // pinned either way
            int nv = P.Count, nf = src.Triangles;
            var F = src.T.ToArray();
            var dead = new bool[nf];
            var gone = new bool[nv];
            var ver = new int[nv];
            var vf = new List<int>[nv];
            for (int i = 0; i < nv; i++) vf[i] = new List<int>(8);
            for (int t = 0; t < nf; t++) for (int c = 0; c < 3; c++) vf[F[3 * t + c]].Add(t);
            var Q = new Quadric[nv];
            for (int t = 0; t < nf; t++)
            {
                Vector3 a = P[F[3 * t]], b = P[F[3 * t + 1]], c = P[F[3 * t + 2]];
                var cr = Vector3.Cross(b - a, c - a);
                float len = cr.Length();
                if (len < 1e-14f) continue;
                var n = cr / len;
                var q = Quadric.Plane(n, -Vector3.Dot(n, a), len * 0.5);
                for (int k = 0; k < 3; k++) Q[F[3 * t + k]] += q;
            }
            float e = h * 0.05f;
            // Relax first: each vertex slides along the surface toward its neighbours' centre and is projected back,
            // evening out the surface-nets jitter so rows along rounded edges line up and can be collapsed.
            for (int it = 0; it < 4; it++)
            {
                var np = new Vector3[nv];
                for (int i = 0; i < nv; i++)
                {
                    if (seam[i] || vf[i].Count == 0) { np[i] = P[i]; continue; }
                    var sum = Vector3.Zero; int cnt = 0;
                    foreach (int t in vf[i]) for (int c = 0; c < 3; c++) { int x = F[3 * t + c]; if (x != i) { sum += P[x]; cnt++; } }
                    var g0 = Grad(f, P[i], e);
                    var n0 = g0.LengthSquared() > 0f ? Vector3.Normalize(g0) : Vector3.UnitY;
                    var mv = sum / cnt - P[i];
                    mv -= n0 * Vector3.Dot(mv, n0);
                    np[i] = Project(f, P[i] + mv * 0.5f, e, h, false);
                }
                for (int i = 0; i < nv; i++) P[i] = np[i];
            }
            var Nv = new Vector3[nv];
            for (int i = 0; i < nv; i++) { var g0 = Grad(f, P[i], e); Nv[i] = g0.LengthSquared() > 0f ? Vector3.Normalize(g0) : Vector3.UnitY; }
            var heap = new PriorityQueue<(int Keep, int Drop, int VK, int VD, Vector3 Pos), double>();

            void Push(int a, int b)
            {
                if (seam[a] && seam[b]) return;
                int keep = a, drop = b;
                if (seam[b]) { keep = b; drop = a; }
                Vector3 pos;
                var q = Q[a] + Q[b];
                if (seam[keep]) pos = P[keep];
                else
                {
                    // Solve for the quadric's minimum; fall back to the midpoint if it is ill-conditioned or far off.
                    double a11 = q.A2, a12 = q.AB, a13 = q.AC, a22 = q.B2, a23 = q.BC, a33 = q.C2;
                    double det = a11 * (a22 * a33 - a23 * a23) - a12 * (a12 * a33 - a23 * a13) + a13 * (a12 * a23 - a22 * a13);
                    double tr = a11 + a22 + a33;
                    var mid = (P[a] + P[b]) * 0.5f;
                    pos = mid;
                    if (Math.Abs(det) > 1e-9 * tr * tr * tr)
                    {
                        double bx = -q.AD, by = -q.BD, bz = -q.CD;
                        double x = (bx * (a22 * a33 - a23 * a23) - a12 * (by * a33 - a23 * bz) + a13 * (by * a23 - a22 * bz)) / det;
                        double y = (a11 * (by * a33 - a23 * bz) - bx * (a12 * a33 - a23 * a13) + a13 * (a12 * bz - by * a13)) / det;
                        double z = (a11 * (a22 * bz - by * a23) - a12 * (a12 * bz - by * a13) + bx * (a12 * a23 - a22 * a13)) / det;
                        var opt = new Vector3((float)x, (float)y, (float)z);
                        if (Vector3.Distance(opt, mid) < Vector3.Distance(P[a], P[b])) pos = opt;
                    }
                    pos = Project(f, pos, e, Vector3.Distance(P[a], P[b]), false);
                }
                heap.Enqueue((keep, drop, ver[keep], ver[drop], pos), q.Error(pos));
            }

            var seen = new HashSet<long>();
            for (int t = 0; t < nf; t++)
                for (int c = 0; c < 3; c++)
                {
                    int a = F[3 * t + c], b = F[3 * t + (c + 1) % 3];
                    long key = Math.Min(a, b) * (long)nv + Math.Max(a, b);
                    if (seen.Add(key)) Push(a, b);
                }

            int live = nf;
            var na = new HashSet<int>();
            while (live > target && heap.TryDequeue(out var cand, out _))
            {
                int k = cand.Keep, d = cand.Drop;
                if (gone[k] || gone[d] || ver[k] != cand.VK || ver[d] != cand.VD) continue;
                // Faces on the edge, and the link condition: the two ends share no neighbour but those faces' tips.
                int shared = 0;
                foreach (int t in vf[d]) if (!dead[t] && (F[3 * t] == k || F[3 * t + 1] == k || F[3 * t + 2] == k)) shared++;
                if (shared == 0) continue;
                na.Clear();
                foreach (int t in vf[k]) if (!dead[t]) for (int c = 0; c < 3; c++) na.Add(F[3 * t + c]);
                int common = 0;
                var nd = new HashSet<int>();
                foreach (int t in vf[d]) if (!dead[t]) for (int c = 0; c < 3; c++) nd.Add(F[3 * t + c]);
                foreach (int x in nd) if (x != k && x != d && na.Contains(x)) common++;
                if (common != shared) continue;
                // Try the computed point first; if it fails the checks, collapse onto either end instead (keeps
                // feature lines, such as where a flat meets a rounded edge, in place).
                var tries = new List<(int Keep, int Drop, Vector3 Pos)> { (k, d, cand.Pos), (k, d, P[k]) };
                if (!seam[k]) tries.Add((d, k, P[d]));   // never drop a seam vertex
                bool done = false;
                foreach (var (kk, dd, pos) in tries)
                {
                    var gp = Grad(f, pos, e);
                    var nPos = gp.LengthSquared() > 0f ? Vector3.Normalize(gp) : Vector3.UnitY;
                    if (!Valid(kk, dd, pos, nPos)) continue;
                    Collapse(kk, dd, pos, nPos);
                    done = true;
                    break;
                }
                if (!done) continue;
            }

            // No triangle may fold over or turn into a needle; each must stay on the true surface (centre and edge
            // midpoints within the tolerance), and the surface normal at each corner must stay within the normal limit
            // of the face's own, so a triangle never spans a flat and a curve (that smears the shading). Long thin
            // strips are allowed: they are the right layout along a straight rounded edge.
            bool Valid(int k, int d, Vector3 pos, Vector3 nPos)
            {
                foreach (var (v0, other) in new[] { (k, d), (d, k) })
                    foreach (int t in vf[v0])
                    {
                        if (dead[t]) continue;
                        int i0 = F[3 * t], i1 = F[3 * t + 1], i2 = F[3 * t + 2];
                        if (i0 == other || i1 == other || i2 == other) continue;
                        Vector3 p0 = P[i0], p1 = P[i1], p2 = P[i2];
                        var before = Vector3.Cross(p1 - p0, p2 - p0);
                        if (i0 == v0) p0 = pos; else if (i1 == v0) p1 = pos; else p2 = pos;
                        var after = Vector3.Cross(p1 - p0, p2 - p0);
                        float la = after.Length(), lb = before.Length();
                        if (la < 1e-12f || Vector3.Dot(before, after) < 0.8f * la * lb) return false;
                        float le = MathF.Max(Vector3.DistanceSquared(p0, p1), MathF.Max(Vector3.DistanceSquared(p1, p2), Vector3.DistanceSquared(p2, p0)));
                        if (la < 0.004f * le) return false;
                        if (maxEdge > 0f && le > maxEdge * maxEdge) return false;   // no needles across wide curves (they streak)
                        var fnA = after / la;
                        foreach (var q in new[] { (p0 + p1 + p2) / 3f, (p0 + p1) * 0.5f, (p1 + p2) * 0.5f, (p2 + p0) * 0.5f })
                            if (MathF.Abs(f(q)) > tolerance) return false;
                        // The worst corner normal against the face, after and before: past the limit only if no worse.
                        var fnB = before / MathF.Max(lb, 1e-20f);
                        float worstA = 1f, worstB = 1f;
                        foreach (int vi in new[] { i0, i1, i2 })
                        {
                            worstA = MathF.Min(worstA, Vector3.Dot(vi == v0 ? nPos : Nv[vi], fnA));
                            worstB = MathF.Min(worstB, Vector3.Dot(Nv[vi], fnB));
                        }
                        if (worstA < normalLimit && (worstA < worstB - 0.005f || worstA < normalLimit - 0.25f)) return false;
                    }
                return true;
            }

            // Collapses d into k at pos, then re-queues the edges round k and the ring edges between its neighbours
            // (a collapse refused before may pass now that the area round it has changed).
            void Collapse(int k, int d, Vector3 pos, Vector3 nPos)
            {
                P[k] = pos;
                Nv[k] = nPos;
                Q[k] = Q[k] + Q[d];
                foreach (int t in vf[d])
                {
                    if (dead[t]) continue;
                    if (F[3 * t] == k || F[3 * t + 1] == k || F[3 * t + 2] == k) { dead[t] = true; live--; continue; }
                    for (int c = 0; c < 3; c++) if (F[3 * t + c] == d) F[3 * t + c] = k;
                    vf[k].Add(t);
                }
                gone[d] = true;
                ver[k]++;
                vf[k].RemoveAll(t => dead[t]);
                var nbr = new HashSet<int>();
                foreach (int t in vf[k]) for (int c = 0; c < 3; c++) { int x = F[3 * t + c]; if (x != k) nbr.Add(x); }
                foreach (int x in nbr) Push(k, x);
                foreach (int t in vf[k])
                {
                    int a = F[3 * t], b = F[3 * t + 1], c = F[3 * t + 2];
                    int u = a == k ? b : a, w = a == k ? c : b == k ? c : b;
                    Push(Math.Min(u, w), Math.Max(u, w));
                }
            }

            var o = new Surface();
            var map = new int[nv];
            Array.Fill(map, -1);
            for (int t = 0; t < nf; t++)
            {
                if (dead[t]) continue;
                for (int c = 0; c < 3; c++)
                {
                    int x = F[3 * t + c];
                    if (map[x] < 0) { map[x] = o.P.Count; o.P.Add(P[x]); o.Seam.Add(src.Seam[x]); o.SeamY.Add(x < src.SeamY.Count && src.SeamY[x]); }
                    o.T.Add(map[x]);
                }
            }
            return o;
        }

        /// <summary>The surface as kit triangles: normals from the field, UVs planar in metres on each face's dominant
        /// axis (the bake unwraps it).</summary>
        internal static Gear.Mesh ToMesh(Surface s, Func<Vector3, float> f, float h, int sub)
        {
            var m = new Gear.Mesh { Current = sub };
            float e = h * 0.05f;
            var n = new Vector3[s.P.Count];
            for (int i = 0; i < n.Length; i++)
            {
                var g = Grad(f, s.P[i], e);
                if (s.Seam[i]) g.X = 0f;
                if (i < s.SeamY.Count && s.SeamY[i]) g.Y = 0f;
                n[i] = g.LengthSquared() > 0f ? Vector3.Normalize(g) : Vector3.UnitY;
            }
            for (int t = 0; t < s.Triangles; t++)
            {
                int a = s.T[3 * t], b = s.T[3 * t + 1], c = s.T[3 * t + 2];
                Vector3 A = s.P[a], B = s.P[b], C = s.P[c];
                var fn = Vector3.Cross(B - A, C - A);
                var an = Vector3.Abs(fn);
                Vector2 U(Vector3 p) => an.X >= an.Y && an.X >= an.Z ? new(p.Z, p.Y) : an.Y >= an.Z ? new(p.X, p.Z) : new(p.X, p.Y);
                m.Tri(A, B, C, n[a], n[b], n[c], U(A), U(B), U(C), fn);
            }
            return m;
        }

        /// <summary>One casting, mirror-symmetric across x = 0: meshed as its +x half within lo..hi (lo.X = 0) at spacing h,
        /// reduced to `halfTriangles`, mirrored. `field` is evaluated at |x|.</summary>
        internal static Gear.Mesh Mirrored(Func<Vector3, float> field, Vector3 lo, Vector3 hi, float h, int halfTriangles, int sub, float tolerance = 0.0001f, float normalLimit = 0.978f, float maxEdge = 0f)
        {
            float F(Vector3 p) => field(new Vector3(MathF.Abs(p.X), p.Y, p.Z));
            var s = Contour(F, lo, hi, h, true);
            if (s.Triangles > halfTriangles) s = Reduce(s, halfTriangles, F, h, tolerance, normalLimit, maxEdge);
            var half = ToMesh(s, F, h, sub);
            var m = new Gear.Mesh();
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>One casting symmetric across both x = 0 and y = 0 (so also under a half turn about z): meshed as its
        /// x, y ≥ 0 quarter within lo..hi (lo.X = lo.Y = 0), reduced to `quarterTriangles`, mirrored to the other three.
        /// `field` is evaluated at (|x|, |y|, z). Wheels: put the axle on z.</summary>
        internal static Gear.Mesh Quartered(Func<Vector3, float> field, Vector3 lo, Vector3 hi, float h, int quarterTriangles, int sub, float tolerance = 0.0001f, float normalLimit = 0.978f, float maxEdge = 0f)
        {
            float F(Vector3 p) => field(new Vector3(MathF.Abs(p.X), MathF.Abs(p.Y), p.Z));
            var s = Contour(F, lo, hi, h, true, true);
            if (s.Triangles > quarterTriangles) s = Reduce(s, quarterTriangles, F, h, tolerance, normalLimit, maxEdge);
            var quarter = ToMesh(s, F, h, sub);
            var half = new Gear.Mesh();
            half.Append(quarter, Matrix4x4.Identity);
            half.AppendMirrorX(quarter);
            var m = new Gear.Mesh();
            m.Append(half, Matrix4x4.Identity);
            m.Append(half, Matrix4x4.CreateRotationZ(MathF.PI));   // the y < 0 half: the x mirror turned half round
            return m;
        }
    }
}
