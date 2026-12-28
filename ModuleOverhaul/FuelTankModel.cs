using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Fuel tanks (System.Numerics only: compiled into the plugin and into Prerender), replacing the vanilla model:
    /// aluminium with a small bevel on every edge and a filler cap set down in a round recess. Two shapes: the box,
    /// and the wedge (the box cut along the diagonal of its side: full bottom and back, a slope from the top of the
    /// back to the front of the bottom, the filler on the slope).
    /// Built at the tank's real size, so the bevel and the cap never stretch: every size has the same vertices in the
    /// same order, and the maps baked for the reference size are reused. The edge bevels are welded seams: they carry
    /// the radiator's weld bead (Bake.WeldBead), u along the edge. y up, metres. Subs: 0 aluminium, 1 cap steel,
    /// 2 black, 3 weld bead.
    /// </summary>
    internal static class FuelTankModel
    {
        internal const int Alu = 0, Steel = 1, Black = 2, Weld = 3;
        internal const float Bevel = 0.006f, CapRecess = 0.036f, RecessDepth = 0.016f;
        private const int Segs = 32;

        /// <summary>The size the maps are baked at (the vanilla box tank's default).</summary>
        internal static readonly Vector3 Reference = new(1.0f, 0.5f, 1.0f);

        internal static Mesh Build() => Build(Reference);
        internal static Mesh BuildWedge() => BuildWedge(Reference);

        internal static Mesh Build(Vector3 size)
        {
            var m = new Mesh();
            float hx = Math.Max(0.01f, size.X * 0.5f), hy = Math.Max(0.01f, size.Y * 0.5f), hz = Math.Max(0.01f, size.Z * 0.5f);
            float b = Math.Min(Bevel, 0.25f * Math.Min(hx, Math.Min(hy, hz)));
            float ix = hx - b, iy = hy - b, iz = hz - b;
            Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
            m.Current = Alu;

            // Five plain faces.
            foreach (float s in new[] { -1f, 1f })
            {
                m.Flat(V(s * hx, -iy, -iz), V(s * hx, iy, -iz), V(s * hx, iy, iz), V(s * hx, -iy, iz), X * s);
                m.Flat(V(-ix, -iy, s * hz), V(ix, -iy, s * hz), V(ix, iy, s * hz), V(-ix, iy, s * hz), Z * s);
            }
            m.Flat(V(-ix, -hy, -iz), V(ix, -hy, -iz), V(ix, -hy, iz), V(-ix, -hy, iz), -Y);

            // Edge bevels (12) and corner facets (8).
            foreach (float s in new[] { -1f, 1f })
                foreach (float t in new[] { -1f, 1f })
                {
                    Bead(m, V(s * hx, t * iy, -iz), V(s * ix, t * hy, -iz), V(s * ix, t * hy, iz), V(s * hx, t * iy, iz), Vector3.Normalize(X * s + Y * t));
                    Bead(m, V(-ix, s * hy, t * iz), V(-ix, s * iy, t * hz), V(ix, s * iy, t * hz), V(ix, s * hy, t * iz), Vector3.Normalize(Y * s + Z * t));
                    Bead(m, V(s * hx, -iy, t * iz), V(s * ix, -iy, t * hz), V(s * ix, iy, t * hz), V(s * hx, iy, t * iz), Vector3.Normalize(X * s + Z * t));
                    foreach (float u in new[] { -1f, 1f })
                    {
                        Vector3 p = V(s * hx, t * iy, u * iz), q = V(s * ix, t * hy, u * iz), r = V(s * ix, t * iy, u * hz);
                        Bead(m, p, q, r, r, Vector3.Normalize(X * s + Y * t + Z * u));
                    }
                }

            // Top: the face round the filler recess, towards one end.
            CapFace(m, V(0f, hy, 0f), X, Z, Y, ix, iz, ix * 0.5f, hy);
            return FcsModel.Centred(m);
        }

        /// <summary>The wedge: a prism along x whose section (z, y) is the right triangle back-bottom, front-bottom, back-top.</summary>
        internal static Mesh BuildWedge(Vector3 size)
        {
            var m = new Mesh();
            float hx = Math.Max(0.01f, size.X * 0.5f), H = Math.Max(0.02f, size.Y), hz = Math.Max(0.01f, size.Z * 0.5f);
            float b = Math.Min(Bevel, 0.12f * Math.Min(hx * 2f, Math.Min(H, hz * 2f)));
            float ix = hx - b;
            Vector3 X = Vector3.UnitX;

            // Section corners (z, y); edge i runs from p[i] to p[i+1]: bottom, slope, back.
            var p = new[] { new Vector2(-hz, 0f), new Vector2(hz, 0f), new Vector2(-hz, H) };
            var d = new Vector2[3]; var n = new Vector2[3]; var len = new float[3];
            for (int i = 0; i < 3; i++)
            {
                var e = p[(i + 1) % 3] - p[i];
                len[i] = e.Length(); d[i] = e / len[i];
                n[i] = new Vector2(d[i].Y, -d[i].X);   // outward for this winding
            }
            // At each corner: how far along its two edges the bevel starts, and the end cap's corner (b in from both edges).
            var cut = new float[3]; var q = new Vector2[3];
            for (int i = 0; i < 3; i++)
            {
                int prev = (i + 2) % 3;
                float cos = Math.Clamp(Vector2.Dot(-d[prev], d[i]), -1f, 1f);
                float half = MathF.Acos(cos) * 0.5f;
                cut[i] = Math.Min(b / MathF.Tan(half), 0.3f * Math.Min(len[prev], len[i]));
                q[i] = p[i] + Vector2.Normalize(d[i] - d[prev]) * (b / MathF.Sin(half));
            }
            var a = new Vector2[3]; var z = new Vector2[3];   // edge i, clear of the bevels: from a[i] to z[i]
            for (int i = 0; i < 3; i++) { a[i] = p[i] + d[i] * cut[i]; z[i] = p[(i + 1) % 3] - d[i] * cut[(i + 1) % 3]; }
            Vector3 P(float x, Vector2 s) => new(x, s.Y, s.X);
            Vector3 N(Vector2 s) => new(0f, s.Y, s.X);

            m.Current = Alu;
            // Bottom and back, plain; the slope carries the filler.
            foreach (int i in new[] { 0, 2 })
                m.Flat(P(-ix, a[i]), P(ix, a[i]), P(ix, z[i]), P(-ix, z[i]), N(n[i]));
            var mid = (a[1] + z[1]) * 0.5f;
            CapFace(m, P(0f, mid), X, N(d[1]), N(n[1]), ix, (z[1] - a[1]).Length() * 0.5f, ix * 0.5f, 0.5f * Math.Min(H, hz * 2f));
            // Ends.
            foreach (float s in new[] { -1f, 1f })
                m.Flat(P(s * hx, q[0]), P(s * hx, q[1]), P(s * hx, q[2]), P(s * hx, q[2]), X * s);

            // Welded seams: the three long edges, the three edges of each end, and the corner facets.
            for (int i = 0; i < 3; i++)
            {
                int prev = (i + 2) % 3, next = (i + 1) % 3;
                Bead(m, P(-ix, z[prev]), P(-ix, a[i]), P(ix, a[i]), P(ix, z[prev]), Vector3.Normalize(N(n[prev]) + N(n[i])));
                foreach (float s in new[] { -1f, 1f })
                {
                    Bead(m, P(s * ix, a[i]), P(s * hx, q[i]), P(s * hx, q[next]), P(s * ix, z[i]), Vector3.Normalize(N(n[i]) + X * s));
                    Vector3 c0 = P(s * ix, z[prev]), c1 = P(s * ix, a[i]), c2 = P(s * hx, q[i]);
                    Bead(m, c0, c2, c1, c1, Vector3.Normalize(N(n[prev]) + N(n[i]) + X * s));
                }
            }
            return m;   // already centred on x and z with its bottom at 0; not re-centred, so it sits on its hitbox
        }

        /// <summary>
        /// A rectangular face (centre o, half sizes hu along u and hv along v, normal n) round a filler recess at cu along u,
        /// with the recess, the cap standing in it (its top below the face) and the cap's fold-down handle. The recess
        /// shrinks on a face too small for it.
        /// </summary>
        private static void CapFace(Mesh m, Vector3 o, Vector3 u, Vector3 v, Vector3 n, float hu, float hv, float cu, float maxDepth)
        {
            Vector3 At(float pu, float pv, float h) => o + u * pu + v * pv + n * h;
            float rc = Math.Min(CapRecess, 0.7f * Math.Min(hu - cu, hv));
            float k = rc / CapRecess, depth = Math.Min(RecessDepth * k, maxDepth);
            var angles = new List<float>();
            for (int i = 0; i < Segs; i++) angles.Add(i * MathF.PI * 2f / Segs);
            foreach (float su in new[] { -1f, 1f })
                foreach (float sv in new[] { -1f, 1f })
                {
                    float ang = MathF.Atan2(sv * hv, su * hu - cu);
                    angles.Add(ang < 0f ? ang + MathF.PI * 2f : ang);   // the corners, so the face reaches them exactly
                }
            angles.Sort();
            Vector3 Rim(float ang, bool outer)
            {
                float du = MathF.Cos(ang), dv = MathF.Sin(ang);
                if (!outer) return At(cu + du * rc, dv * rc, 0f);
                float tu = Math.Abs(du) < 1e-6f ? float.MaxValue : ((du > 0f ? hu : -hu) - cu) / du;
                float tv = Math.Abs(dv) < 1e-6f ? float.MaxValue : (dv > 0f ? hv : -hv) / dv;
                float t = Math.Min(tu, tv);
                return At(cu + du * t, dv * t, 0f);
            }
            m.Current = Alu;
            for (int i = 0; i < angles.Count; i++)
            {
                float a0 = angles[i], a1 = angles[(i + 1) % angles.Count];
                m.Flat(Rim(a0, false), Rim(a0, true), Rim(a1, true), Rim(a1, false), n);
            }

            // Recess wall and floor, then the cap.
            Vector3 c = At(cu, 0f, 0f);
            TurboModel.Cyl(m, Alu, c - n * depth, c, rc, rc, true, Segs);
            TurboModel.Ring(m, Alu, c - n * depth, n, 0f, rc, Segs);
            float capR = 0.026f * k, capTop = depth - 0.004f * k;
            TurboModel.Cyl(m, Steel, c - n * depth, c - n * (depth - capTop + 0.002f * k), capR, capR, false, Segs);
            TurboModel.Cyl(m, Steel, c - n * (depth - capTop + 0.002f * k), c - n * (depth - capTop), capR, capR - 0.002f * k, false, Segs);
            TurboModel.Ring(m, Steel, c - n * (depth - capTop), n, 0f, capR - 0.002f * k, Segs);
            // Fold-down handle across the cap.
            m.Current = Black;
            float h0 = -(depth - capTop), h1 = h0 + 0.003f * k, hl = 0.018f * k, hw = 0.003f * k;
            m.Flat(At(cu - hl, -hw, h1), At(cu + hl, -hw, h1), At(cu + hl, hw, h1), At(cu - hl, hw, h1), n);
            m.Flat(At(cu - hl, -hw, h0), At(cu + hl, -hw, h0), At(cu + hl, -hw, h1), At(cu - hl, -hw, h1), -v);
            m.Flat(At(cu - hl, hw, h0), At(cu + hl, hw, h0), At(cu + hl, hw, h1), At(cu - hl, hw, h1), v);
            m.Flat(At(cu - hl, -hw, h0), At(cu - hl, hw, h0), At(cu - hl, hw, h1), At(cu - hl, -hw, h1), -u);
            m.Flat(At(cu + hl, -hw, h0), At(cu + hl, hw, h0), At(cu + hl, hw, h1), At(cu + hl, -hw, h1), u);
            m.Current = Alu;
        }

        /// <summary>A welded seam: the quad a-b across the seam, b-c along it, mapped as a weld strip (u along, v across
        /// from 0 to the bead's width, whatever the bevel's own width).</summary>
        private static void Bead(Mesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            const float k = RadiatorModel.WeldScale, w = RadiatorModel.WeldW;
            float len = Math.Max(w, Vector3.Distance(b, c));
            m.Current = Weld;
            m.Quad(a, b, c, d, n, n, n, n, n, new[] { new Vector2(0f, 0f), new Vector2(0f, w) * k, new Vector2(len, w) * k, new Vector2(len, 0f) * k });
            m.Current = Alu;
        }

        private static Vector3 V(float x, float y, float z) => new(x, y, z);
    }
}
