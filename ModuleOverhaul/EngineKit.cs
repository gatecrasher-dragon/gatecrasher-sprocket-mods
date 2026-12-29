using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The engine models' primitives at the module fidelity standard: round parts are turned at 48 segments with
    /// their rims broken by a chamfer, boxes have every edge and corner chamfered, hex heads are crowned and sit on
    /// a washer. Same call shapes as the plain primitives they replace (BatteryModel.Tube/Box, RadiatorModel.OBox),
    /// so a model changes its look by calling these instead.
    /// </summary>
    internal static class EngineKit
    {
        private static (Vector3 U, Vector3 W) Frame(Vector3 axis)
        {
            var u = Vector3.Normalize(Vector3.Cross(axis, Math.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            return (u, Vector3.Cross(axis, u));
        }

        /// <summary>Segments for a round part of this radius.</summary>
        private static int Segments(float r, int asked) =>
            asked <= 8 ? asked : r >= 0.012f ? Math.Max(asked, 48) : r >= 0.005f ? Math.Max(asked, 24) : Math.Max(asked, 16);

        /// <summary>
        /// A straight tube (r0 at a to r1 at b), ends capped. Six or eight sides stay a prism (hex stock); anything
        /// rounder is turned, and a cylinder thick enough gets its two rims chamfered.
        /// </summary>
        internal static void Tube(Mesh m, Vector3 a, Vector3 b, float r0, int n, float r1 = -1f, bool sealA = false, bool sealB = false)
        {
            if (r1 < 0f) r1 = r0;
            float len = Vector3.Distance(a, b);
            if (n <= 8 || len < 1e-6f) { B.Tube(m, a, b, r0, n, r1); return; }
            float rMax = Math.Max(r0, r1), rMin = Math.Min(r0, r1);
            int seg = Segments(rMax, n);
            float c = Math.Min(0.004f, Math.Min(rMin * 0.14f, len * 0.22f));
            bool chamfer = rMin >= 0.008f && c >= 0.0008f;
            var axis = (b - a) / len;
            var (u, w) = Frame(axis);
            // The profile: distance along the axis, radius.
            Span<Vector2> prof = stackalloc Vector2[4];
            int count = 0;
            {
                float slope = (r1 - r0) / len;
                bool ca = chamfer && !sealA, cb = chamfer && !sealB;
                if (ca) { prof[count++] = new Vector2(0f, r0 - c); prof[count++] = new Vector2(c, r0 + slope * c); }
                else prof[count++] = new Vector2(0f, r0);
                if (cb) { prof[count++] = new Vector2(len - c, r1 - slope * c); prof[count++] = new Vector2(len, r1 - c); }
                else prof[count++] = new Vector2(len, r1);
            }
            for (int i = 0; i < seg; i++)
            {
                float t0 = 2f * MathF.PI * i / seg, t1 = 2f * MathF.PI * (i + 1) / seg;
                var d0 = u * MathF.Cos(t0) + w * MathF.Sin(t0);
                var d1 = u * MathF.Cos(t1) + w * MathF.Sin(t1);
                var mid = Vector3.Normalize(d0 + d1);
                for (int k = 0; k + 1 < count; k++)
                {
                    Vector2 p = prof[k], q = prof[k + 1];
                    float run = q.X - p.X, rise = q.Y - p.Y;
                    // The face's normal in the (radial, axis) plane: turned a quarter from its direction.
                    float nl = MathF.Sqrt(run * run + rise * rise);
                    float nr = run / nl, na = -rise / nl;
                    Vector3 n0 = Vector3.Normalize(d0 * nr + axis * na), n1 = Vector3.Normalize(d1 * nr + axis * na);
                    m.Quad(a + axis * p.X + d0 * p.Y, a + axis * p.X + d1 * p.Y, a + axis * q.X + d1 * q.Y, a + axis * q.X + d0 * q.Y,
                           n0, n1, n1, n0, Vector3.Normalize(mid * nr + axis * na));
                }
                float ra = prof[0].Y, rb = prof[count - 1].Y;
                if (ra > 1e-5f && !sealA) m.Tri(a, a + d0 * ra, a + d1 * ra, -axis, -axis, -axis, -axis);
                if (rb > 1e-5f && !sealB) m.Tri(b, b + d0 * rb, b + d1 * rb, axis, axis, axis, axis);
            }
        }

        /// <summary>An axis-aligned box with its edges and corners chamfered. A face named in `sealedFaces` (bit
        /// 2·axis for the low side, 2·axis + 1 for the high side) butts against another part: it stays whole and the
        /// edges round it stay sharp, so two pieces meeting there make one unbroken surface.</summary>
        internal static void Box(Mesh m, Vector3 lo, Vector3 hi, int sealedFaces = 0)
        {
            var c = (lo + hi) * 0.5f; var h = (hi - lo) * 0.5f;
            OBox(m, c, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, MathF.Abs(h.X), MathF.Abs(h.Y), MathF.Abs(h.Z), sealedFaces);
        }

        /// <summary>A box on three unit axes, half sizes hx, hy, hz, edges and corners chamfered (see Box for
        /// `sealedFaces`). A box too thin for a chamfer (a strap, a plate edge) stays plain.</summary>
        internal static void OBox(Mesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float hx, float hy, float hz, int sealedFaces = 0)
        {
            float least = Math.Min(hx, Math.Min(hy, hz)) * 2f;
            float k = Math.Min(0.005f, least * 0.16f);
            if (k < 0.0007f) { RadiatorModel.OBox(m, c, ax, ay, az, hx, hy, hz); return; }
            var A = new[] { ax, ay, az };
            var H = new[] { hx, hy, hz };
            bool Free(int axis, float side) => (sealedFaces & (1 << (axis * 2 + (side > 0f ? 1 : 0)))) == 0;
            // A point of the box: per axis its side and how far in from that side's face it sits.
            Vector3 V(int i, float si, float di, int j, float sj, float dj, int l, float sl, float dl) =>
                c + A[i] * (si * (H[i] - di)) + A[j] * (sj * (H[j] - dj)) + A[l] * (sl * (H[l] - dl));
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3, l = (i + 2) % 3;
                foreach (float s in new[] { 1f, -1f })
                {
                    bool fi = Free(i, s);
                    // The face across axis i: drawn in from each neighbouring face it shares a chamfered edge with.
                    float In(int axis, float side) => fi && Free(axis, side) ? k : 0f;
                    m.Flat(V(i, s, 0, j, -1, In(j, -1), l, -1, In(l, -1)), V(i, s, 0, j, 1, In(j, 1), l, -1, In(l, -1)),
                           V(i, s, 0, j, 1, In(j, 1), l, 1, In(l, 1)), V(i, s, 0, j, -1, In(j, -1), l, 1, In(l, 1)), A[i] * s);
                    // The edge between this face and each face across axis j, running along l.
                    foreach (float t in new[] { 1f, -1f })
                    {
                        if (!fi || !Free(j, t)) continue;
                        float e0 = Free(l, -1) ? k : 0f, e1 = Free(l, 1) ? k : 0f;
                        var en = Vector3.Normalize(A[i] * s + A[j] * t);
                        m.Flat(V(i, s, 0, j, t, k, l, -1, e0), V(i, s, 0, j, t, k, l, 1, e1), V(i, s, k, j, t, 0, l, 1, e1), V(i, s, k, j, t, 0, l, -1, e0), en);
                    }
                }
            }
            foreach (float sx in new[] { 1f, -1f }) foreach (float sy in new[] { 1f, -1f }) foreach (float sz in new[] { 1f, -1f })
            {
                if (!Free(0, sx) || !Free(1, sy) || !Free(2, sz)) continue;
                var n = Vector3.Normalize(ax * sx + ay * sy + az * sz);
                m.Tri(V(0, sx, 0, 1, sy, k, 2, sz, k), V(0, sx, k, 1, sy, 0, 2, sz, k), V(0, sx, k, 1, sy, k, 2, sz, 0), n, n, n, n);
            }
        }

        /// <summary>A hex head or nut standing h from `at` along n, r across its corners: the top third is crowned
        /// (the corners broken, as a turned hex is).</summary>
        internal static void Hex(Mesh m, Vector3 at, Vector3 n, float r, float h)
        {
            float crown = h * 0.3f;
            B.Tube(m, at, at + n * (h - crown), r, 6);
            B.Tube(m, at + n * (h - crown), at + n * h, r, 6, r * 0.84f);
        }

        /// <summary>A hex bolt head on its washer: the washer turned with a broken rim, the head crowned, the bolt's
        /// end standing proud of it.</summary>
        internal static void Bolt(Mesh m, Vector3 at, Vector3 n, float r)
        {
            Tube(m, at, at + n * (r * 0.3f), r * 1.75f, 24);
            Hex(m, at + n * (r * 0.3f), n, r, r * 0.8f);
            Tube(m, at + n * (r * 1.1f), at + n * (r * 1.22f), r * 0.5f, 12);
        }

        // ---- shaped parts: rounded outlines, extrusions, turned profiles, swept tubes -----------------------------

        /// <summary>A rectangle outline with its four corners rounded.</summary>
        internal static Vector2[] RoundRect(float x0, float y0, float x1, float y1, float r, int segs = 6) =>
            Rounded(new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) }, new[] { r }, segs);

        /// <summary>A closed outline through the corners, each rounded to its radius (the last radius repeats).</summary>
        internal static Vector2[] Rounded(Vector2[] c, float[] r, int segs = 6)
        {
            var o = new System.Collections.Generic.List<Vector2>();
            int n = c.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = c[i], d1 = c[(i + n - 1) % n] - p, d2 = c[(i + 1) % n] - p;
                float rad = r == null || r.Length == 0 ? 0f : r[Math.Min(i, r.Length - 1)];
                float l1 = d1.Length(), l2 = d2.Length();
                d1 /= l1; d2 /= l2;
                float half = MathF.Acos(Math.Clamp(Vector2.Dot(d1, d2), -1f, 1f)) * 0.5f;
                if (rad <= 0f || half > 1.55f || half < 0.05f) { o.Add(p); continue; }
                float dist = Math.Min(rad / MathF.Tan(half), Math.Min(l1, l2) * 0.48f);
                float rr = dist * MathF.Tan(half);
                var centre = p + Vector2.Normalize(d1 + d2) * (rr / MathF.Sin(half));
                Vector2 v1 = p + d1 * dist - centre, v2 = p + d2 * dist - centre;
                float a1 = MathF.Atan2(v1.Y, v1.X), da = MathF.Atan2(v2.Y, v2.X) - a1;
                while (da > MathF.PI) da -= 2f * MathF.PI;
                while (da < -MathF.PI) da += 2f * MathF.PI;
                for (int k = 0; k <= segs; k++)
                {
                    float a = a1 + da * k / segs;
                    o.Add(centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * rr);
                }
            }
            return o.ToArray();
        }

        /// <summary>Points every `spacing` (about) round a closed outline.</summary>
        internal static Vector2[] Along(Vector2[] outline, float spacing)
        {
            float total = 0f;
            for (int i = 0; i < outline.Length; i++) total += Vector2.Distance(outline[i], outline[(i + 1) % outline.Length]);
            int count = Math.Max(3, (int)MathF.Round(total / spacing));
            var o = new Vector2[count];
            float step = total / count, want = step * 0.5f, run = 0f;
            int k = 0;
            for (int i = 0; i < outline.Length && k < count; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
                float len = Vector2.Distance(a, b);
                while (k < count && want <= run + len) { o[k++] = Vector2.Lerp(a, b, len < 1e-6f ? 0f : (want - run) / len); want += step; }
                run += len;
            }
            while (k < count) o[k++] = outline[0];
            return o;
        }

        /// <summary>The outline (in the ax, ay plane through o) extruded along az from z0 to z1, both ends capped and
        /// each end's rim broken by its bevel (0: left sharp). Round parts of the outline shade smooth.</summary>
        internal static void Prism(Mesh m, Vector3 o, Vector3 ax, Vector3 ay, Vector3 az, Vector2[] outline, float z0, float z1,
                                   float bevel0 = 0f, float bevel1 = 0f, bool cap0 = true, bool cap1 = true, Func<Vector2, Vector2, bool> open = null)
        {
            int n = outline.Length;
            float area = 0f;
            var mid = Vector2.Zero;
            for (int i = 0; i < n; i++) { var a = outline[i]; var b = outline[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; mid += a; }
            mid /= n;
            float sign = area >= 0f ? 1f : -1f;
            var en = new Vector2[n];   // edge i (vertex i to i + 1): its outward normal
            for (int i = 0; i < n; i++)
            {
                var d = outline[(i + 1) % n] - outline[i];
                en[i] = d.LengthSquared() < 1e-12f ? Vector2.Zero : Vector2.Normalize(new Vector2(d.Y, -d.X)) * sign;
            }
            var skip = new bool[n];   // an edge left open: it butts against the next piece
            for (int i = 0; i < n; i++) skip[i] = open != null && open(outline[i], outline[(i + 1) % n]);
            var vn = new Vector2[n];
            var smooth = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 p = en[(i + n - 1) % n], q = en[i];
                var s = p + q;
                vn[i] = s.LengthSquared() < 1e-9f ? q : Vector2.Normalize(s);
                smooth[i] = Vector2.Dot(p, q) > 0.75f;
                if (skip[(i + n - 1) % n]) { vn[i] = q; smooth[i] = false; } else if (skip[i]) { vn[i] = p; smooth[i] = false; }
            }
            Vector3 At(Vector2 p, float z) => o + ax * p.X + ay * p.Y + az * z;
            Vector3 Dir(Vector2 d) => ax * d.X + ay * d.Y;
            Vector2 Inset(int i, float by) => outline[i] - vn[i] * by;
            float s0 = Math.Min(z0, z1), s1 = Math.Max(z0, z1);
            if (z0 > z1) { (bevel0, bevel1) = (bevel1, bevel0); (cap0, cap1) = (cap1, cap0); }
            float lim = (s1 - s0) * 0.45f;
            bevel0 = Math.Min(bevel0, lim); bevel1 = Math.Min(bevel1, lim);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                if (en[i] == Vector2.Zero) continue;
                Vector3 ni = Dir(smooth[i] ? vn[i] : en[i]), nj = Dir(smooth[j] ? vn[j] : en[i]), nf = Dir(en[i]);
                if (!skip[i]) m.Quad(At(outline[i], s0 + bevel0), At(outline[j], s0 + bevel0), At(outline[j], s1 - bevel1), At(outline[i], s1 - bevel1), ni, nj, nj, ni, nf);
                if (bevel0 > 0f && !skip[i])
                {
                    Vector3 bi = Vector3.Normalize(ni - az), bj = Vector3.Normalize(nj - az);
                    m.Quad(At(Inset(i, bevel0), s0), At(Inset(j, bevel0), s0), At(outline[j], s0 + bevel0), At(outline[i], s0 + bevel0), bi, bj, bj, bi, Vector3.Normalize(nf - az));
                }
                if (bevel1 > 0f && !skip[i])
                {
                    Vector3 bi = Vector3.Normalize(ni + az), bj = Vector3.Normalize(nj + az);
                    m.Quad(At(outline[i], s1 - bevel1), At(outline[j], s1 - bevel1), At(Inset(j, bevel1), s1), At(Inset(i, bevel1), s1), bi, bj, bj, bi, Vector3.Normalize(nf + az));
                }
                if (cap0) m.Tri(At(mid, s0), At(Inset(i, bevel0), s0), At(Inset(j, bevel0), s0), -az, -az, -az, -az);
                if (cap1) m.Tri(At(mid, s1), At(Inset(i, bevel1), s1), At(Inset(j, bevel1), s1), az, az, az, az);
            }
        }

        /// <summary>A turned part: the profile (x along the axis from a, y the radius) swept round, ends capped. Gentle
        /// turns in the profile shade smooth, corners stay crisp.</summary>
        internal static void Lathe(Mesh m, Vector3 a, Vector3 axis, Vector2[] prof, int segs = 48)
        {
            axis = Vector3.Normalize(axis);
            var (u, w) = Frame(axis);
            int n = prof.Length;
            var sn = new Vector2[n - 1];   // segment normal: (along the axis, radial)
            for (int k = 0; k + 1 < n; k++)
            {
                var d = prof[k + 1] - prof[k];
                sn[k] = d.LengthSquared() < 1e-12f ? new Vector2(0f, 1f) : Vector2.Normalize(new Vector2(-d.Y, d.X));
            }
            Vector2 VN(int k, int seg)   // the normal at profile point k as segment `seg` sees it
            {
                int other = k == seg ? seg - 1 : seg + 1;
                if (other < 0 || other >= n - 1 || Vector2.Dot(sn[seg], sn[other]) < 0.8f) return sn[seg];
                return Vector2.Normalize(sn[seg] + sn[other]);
            }
            for (int i = 0; i < segs; i++)
            {
                float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                Vector3 d0 = u * MathF.Cos(t0) + w * MathF.Sin(t0), d1 = u * MathF.Cos(t1) + w * MathF.Sin(t1), dm = Vector3.Normalize(d0 + d1);
                for (int k = 0; k + 1 < n; k++)
                {
                    Vector2 p = prof[k], q = prof[k + 1], np = VN(k, k), nq = VN(k + 1, k);
                    if (p.Y < 1e-5f && q.Y < 1e-5f) continue;
                    Vector3 N(Vector2 v, Vector3 d) => Vector3.Normalize(axis * v.X + d * v.Y);
                    m.Quad(a + axis * p.X + d0 * p.Y, a + axis * p.X + d1 * p.Y, a + axis * q.X + d1 * q.Y, a + axis * q.X + d0 * q.Y,
                           N(np, d0), N(np, d1), N(nq, d1), N(nq, d0), N(sn[k], dm));
                }
                Vector2 f = prof[0], l = prof[n - 1];
                if (f.Y > 1e-5f) m.Tri(a + axis * f.X, a + axis * f.X + d0 * f.Y, a + axis * f.X + d1 * f.Y, -axis, -axis, -axis, -axis);
                if (l.Y > 1e-5f) m.Tri(a + axis * l.X, a + axis * l.X + d0 * l.Y, a + axis * l.X + d1 * l.Y, axis, axis, axis, axis);
            }
        }

        /// <summary>The path through the points with every corner rounded to `radius`.</summary>
        internal static System.Collections.Generic.List<Vector3> Bend(float radius, int segs, params Vector3[] p)
        {
            var o = new System.Collections.Generic.List<Vector3> { p[0] };
            for (int i = 1; i + 1 < p.Length; i++)
            {
                Vector3 d1 = p[i - 1] - p[i], d2 = p[i + 1] - p[i];
                float l1 = d1.Length(), l2 = d2.Length();
                float dist = Math.Min(radius, Math.Min(l1, l2) * 0.48f);
                Vector3 s = p[i] + d1 / l1 * dist, e = p[i] + d2 / l2 * dist;
                for (int k = 0; k <= segs; k++)
                {
                    float t = (float)k / segs;
                    o.Add(s * ((1 - t) * (1 - t)) + p[i] * (2f * t * (1 - t)) + e * (t * t));
                }
            }
            o.Add(p[^1]);
            return o;
        }

        /// <summary>A round tube along the path, smooth through its bends, ends capped.</summary>
        internal static void Sweep(Mesh m, System.Collections.Generic.IReadOnlyList<Vector3> p, float r, int sides = 20)
        {
            int n = p.Count;
            var tan = new Vector3[n];
            for (int i = 0; i < n; i++) tan[i] = Vector3.Normalize(p[Math.Min(i + 1, n - 1)] - p[Math.Max(i - 1, 0)]);
            var (u, _) = Frame(tan[0]);
            var ring = new Vector3[n][];
            for (int i = 0; i < n; i++)
            {
                u = Vector3.Normalize(u - tan[i] * Vector3.Dot(u, tan[i]));
                var w = Vector3.Cross(tan[i], u);
                ring[i] = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float a = 2f * MathF.PI * k / sides;
                    ring[i][k] = u * MathF.Cos(a) + w * MathF.Sin(a);
                }
            }
            for (int i = 0; i + 1 < n; i++)
                for (int k = 0; k < sides; k++)
                {
                    int k1 = (k + 1) % sides;
                    m.Quad(p[i] + ring[i][k] * r, p[i] + ring[i][k1] * r, p[i + 1] + ring[i + 1][k1] * r, p[i + 1] + ring[i + 1][k] * r,
                           ring[i][k], ring[i][k1], ring[i + 1][k1], ring[i + 1][k], Vector3.Normalize(ring[i][k] + ring[i][k1]));
                }
            for (int k = 0; k < sides; k++)
            {
                int k1 = (k + 1) % sides;
                m.Tri(p[0], p[0] + ring[0][k] * r, p[0] + ring[0][k1] * r, -tan[0], -tan[0], -tan[0], -tan[0]);
                m.Tri(p[n - 1], p[n - 1] + ring[n - 1][k] * r, p[n - 1] + ring[n - 1][k1] * r, tan[n - 1], tan[n - 1], tan[n - 1], tan[n - 1]);
            }
        }

        /// <summary>A cast box: its broad face round-cornered, the edges of that face broken. A strip or plate too
        /// slight for that keeps plain chamfers.</summary>
        internal static void CastOBox(Mesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float hx, float hy, float hz)
        {
            var A = new[] { ax, ay, az };
            var H = new[] { hx, hy, hz };
            int k = hx <= hy && hx <= hz ? 0 : hy <= hz ? 1 : 2, i = (k + 1) % 3, j = (k + 2) % 3;
            float least = Math.Min(H[i], H[j]);
            if (H[k] < 0.004f || least < 0.008f) { OBox(m, c, ax, ay, az, hx, hy, hz); return; }
            float r = Math.Min(0.022f, least * 0.35f), b = Math.Min(0.006f, H[k] * 0.3f);
            Prism(m, c, A[i], A[j], A[k], RoundRect(-H[i], -H[j], H[i], H[j], r, 5), -H[k], H[k], b, b);
        }

        internal static void CastBox(Mesh m, Vector3 lo, Vector3 hi)
        {
            var c = (lo + hi) * 0.5f; var h = (hi - lo) * 0.5f;
            CastOBox(m, c, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, MathF.Abs(h.X), MathF.Abs(h.Y), MathF.Abs(h.Z));
        }

        /// <summary>A walled ring: between two outlines of the same point count (inner inside outer, in the ax, ay
        /// plane through o), from z0 to z1 along az; both rims flat.</summary>
        internal static void PrismRing(Mesh m, Vector3 o, Vector3 ax, Vector3 ay, Vector3 az, Vector2[] outer, Vector2[] inner, float z0, float z1)
        {
            int n = outer.Length;
            Vector3 At(Vector2 p, float z) => o + ax * p.X + ay * p.Y + az * z;
            Vector3 N(int i) { var d = outer[i] - inner[i]; return Vector3.Normalize(ax * d.X + ay * d.Y); }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                if (Vector2.DistanceSquared(outer[i], outer[j]) < 1e-12f) continue;
                Vector3 ni = N(i), nj = N(j), nm = Vector3.Normalize(ni + nj);
                m.Quad(At(outer[i], z0), At(outer[j], z0), At(outer[j], z1), At(outer[i], z1), ni, nj, nj, ni, nm);
                m.Quad(At(inner[i], z0), At(inner[j], z0), At(inner[j], z1), At(inner[i], z1), -ni, -nj, -nj, -ni, -nm);
                m.Flat(At(outer[i], z1), At(outer[j], z1), At(inner[j], z1), At(inner[i], z1), az);
                m.Flat(At(outer[i], z0), At(outer[j], z0), At(inner[j], z0), At(inner[i], z0), -az);
            }
        }

        /// <summary>The outline extruded from z0 (left open: it butts against another part) to z1, where the end is
        /// rounded over with radius r and closed.</summary>
        internal static void PrismRound(Mesh m, Vector3 o, Vector3 ax, Vector3 ay, Vector3 az, Vector2[] outline, float z0, float z1, float r, int steps = 6)
        {
            int n = outline.Length;
            float area = 0f;
            var mid = Vector2.Zero;
            for (int i = 0; i < n; i++) { var a = outline[i]; var b = outline[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; mid += a; }
            mid /= n;
            float sign = area >= 0f ? 1f : -1f, dir = z1 >= z0 ? 1f : -1f;
            r = Math.Min(r, MathF.Abs(z1 - z0));
            var en = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var d = outline[(i + 1) % n] - outline[i];
                en[i] = d.LengthSquared() < 1e-12f ? Vector2.Zero : Vector2.Normalize(new Vector2(d.Y, -d.X)) * sign;
            }
            var vn = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var s = en[(i + n - 1) % n] + en[i];
                vn[i] = s.LengthSquared() < 1e-9f ? en[i] : Vector2.Normalize(s);
            }
            Vector3 At(Vector2 p, float z) => o + ax * p.X + ay * p.Y + az * z;
            Vector3 Dir(Vector2 d) => ax * d.X + ay * d.Y;
            float zs = z1 - dir * r;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                if (en[i] == Vector2.Zero) continue;
                Vector3 ni = Dir(vn[i]), nj = Dir(vn[j]), nf = Dir(en[i]);
                if (MathF.Abs(zs - z0) > 1e-5f) m.Quad(At(outline[i], z0), At(outline[j], z0), At(outline[j], zs), At(outline[i], zs), ni, nj, nj, ni, nf);
                for (int k = 0; k < steps; k++)
                {
                    float a0 = k * MathF.PI * 0.5f / steps, a1 = (k + 1) * MathF.PI * 0.5f / steps;
                    float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0), c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);
                    Vector3 up = az * dir;
                    m.Quad(At(outline[i] - vn[i] * (r * (1f - c0)), zs + dir * r * s0), At(outline[j] - vn[j] * (r * (1f - c0)), zs + dir * r * s0),
                           At(outline[j] - vn[j] * (r * (1f - c1)), zs + dir * r * s1), At(outline[i] - vn[i] * (r * (1f - c1)), zs + dir * r * s1),
                           Vector3.Normalize(ni * c0 + up * s0), Vector3.Normalize(nj * c0 + up * s0), Vector3.Normalize(nj * c1 + up * s1), Vector3.Normalize(ni * c1 + up * s1),
                           Vector3.Normalize(nf * (c0 + c1) + up * (s0 + s1)));
                }
                m.Tri(At(mid, z1), At(outline[i] - vn[i] * r, z1), At(outline[j] - vn[j] * r, z1), az * dir, az * dir, az * dir, az * dir);
            }
        }
    }
}
