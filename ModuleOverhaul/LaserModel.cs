using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// External laser rangefinder module (System.Numerics only: compiled into the plugin and into Prerender).
    /// A plain box with its two top edges (running front to back) rounded. The front (+z) has an oblong recess with a
    /// small raised rim round it; two lenses sit just inside. The back panel is set in behind a rim and bolted.
    /// Part frame: origin at the bottom centre, y up, z forward, metres. Sub 0 housing paint, 1 inside (breech paint),
    /// 2 lens glass.
    /// </summary>
    internal static class LaserModel
    {
        internal const float W = 0.24f, H = 0.18f, D = 0.32f;      // box: width (x), height (y), depth (z)
        internal const float TopRadius = 0.032f;                   // rounded top edges
        internal const float SlotW = 0.16f, SlotH = 0.08f, SlotY = 0.10f, SlotDepth = 0.010f; // oblong recess on the front
        internal const float RimWidth = 0.008f, RimHeight = 0.007f;                         // raised rim round it
        internal const float LensX = 0.04f, LensRadius = 0.031f, GlassRadius = 0.024f;
        internal const float BackRim = 0.012f, BackRecess = 0.005f;                        // back panel set in behind a rim
        /// <summary>The lenses' glass plane (where each dome sits).</summary>
        internal const float GlassZ = D * 0.5f - SlotDepth + 0.003f;
        private const int ArcSteps = 16, StadiumSteps = 32, Segments = 64;

        internal static Mesh Build()
        {
            var m = new Mesh();
            float zf = D * 0.5f, zb = -D * 0.5f;

            // Body: the rounded profile carried from back to front.
            var (prof, pn, smooth) = Profile(W, H, TopRadius, 0f);
            Walls(m, prof, pn, smooth, zb, zf, true);

            // Front face round the rim; the rim; the recess and its floor (inside paint); the lenses.
            var c = new Vector2(0f, SlotY);
            var (slot, sn) = Stadium(c, SlotW * 0.5f - SlotH * 0.5f, SlotH * 0.5f);
            var (rim, rn) = Stadium(c, SlotW * 0.5f - SlotH * 0.5f, SlotH * 0.5f + RimWidth);
            Face(m, prof, rim, c, zf, Vector3.UnitZ);
            Walls(m, rim, rn, null, zf, zf + RimHeight, true);
            Face(m, rim, slot, c, zf + RimHeight, Vector3.UnitZ);
            float floor = zf - SlotDepth;
            m.Current = 1;
            Walls(m, slot, sn, null, floor, zf + RimHeight, false);
            Fan(m, slot, c, floor, Vector3.UnitZ);
            foreach (float sx in new[] { -1f, 1f })
            {
                var lc = new Vector2(sx * LensX, SlotY);
                float top = floor + 0.006f, seat = floor + 0.003f;
                m.Current = 1;
                StereoModel.ZCylinder(m, lc, LensRadius, floor, top);
                StereoModel.ZRing(m, lc, GlassRadius, LensRadius, top);
                StereoModel.ZCylinder(m, lc, GlassRadius, seat, top, false);
                m.Current = 2;
                Dome(m, lc, GlassRadius, seat, 0.003f);
            }
            m.Current = 0;

            // Back: a rim, the panel set in behind it, and bolts.
            var (inset, inN, inSmooth) = Profile(W - 2f * BackRim, H - 2f * BackRim, TopRadius - BackRim * 0.5f, BackRim);
            var bc = new Vector2(0f, H * 0.5f);
            Face(m, prof, inset, bc, zb, -Vector3.UnitZ);
            Walls(m, inset, inN, inSmooth, zb, zb + BackRecess, false);
            Fan(m, inset, bc, zb + BackRecess, -Vector3.UnitZ);
            foreach (float bx in new[] { -W * 0.36f, 0f, W * 0.36f })
                foreach (float by in new[] { 0.035f, H - 0.045f })
                    Bolt(m, new Vector2(bx, by), zb + BackRecess, 0.008f);
            return m;
        }

        /// <summary>The box outline in (x, y), anticlockwise, bottom at y0: square bottom corners, rounded top ones.
        /// Returns each vertex's normal and whether it lies on a curve.</summary>
        private static (List<Vector2>, List<Vector2>, List<bool>) Profile(float w, float h, float r, float y0)
        {
            var p = new List<Vector2>(); var n = new List<Vector2>(); var s = new List<bool>();
            float hw = w * 0.5f;
            p.Add(new(-hw, y0)); n.Add(new(0f, -1f)); s.Add(false);
            p.Add(new(hw, y0)); n.Add(new(0f, -1f)); s.Add(false);
            void Arc(Vector2 centre, float from, float to)
            {
                for (int i = 0; i <= ArcSteps; i++)
                {
                    float t = from + (to - from) * i / ArcSteps;
                    var d = new Vector2(MathF.Cos(t), MathF.Sin(t));
                    p.Add(centre + d * r); n.Add(d); s.Add(true);
                }
            }
            Arc(new(hw - r, y0 + h - r), 0f, MathF.PI * 0.5f);
            Arc(new(-hw + r, y0 + h - r), MathF.PI * 0.5f, MathF.PI);
            return (p, n, s);
        }

        /// <summary>An oblong (two half circles joined by straights) round c, anticlockwise, with outward normals.</summary>
        private static (List<Vector2>, List<Vector2>) Stadium(Vector2 c, float half, float r)
        {
            var p = new List<Vector2>(); var n = new List<Vector2>();
            for (int i = 0; i <= StadiumSteps; i++)
            {
                float t = -MathF.PI * 0.5f + MathF.PI * i / StadiumSteps;
                var d = new Vector2(MathF.Cos(t), MathF.Sin(t));
                p.Add(c + new Vector2(half, 0f) + d * r); n.Add(d);
            }
            for (int i = 0; i <= StadiumSteps; i++)
            {
                float t = MathF.PI * 0.5f + MathF.PI * i / StadiumSteps;
                var d = new Vector2(MathF.Cos(t), MathF.Sin(t));
                p.Add(c - new Vector2(half, 0f) + d * r); n.Add(d);
            }
            return (p, n);
        }

        /// <summary>A closed outline carried along z from z0 to z1; facing out (or in). Curved vertices shade smoothly.</summary>
        private static void Walls(Mesh m, List<Vector2> p, List<Vector2> n, List<bool> smooth, float z0, float z1, bool outward)
        {
            float sg = outward ? 1f : -1f;
            for (int i = 0; i < p.Count; i++)
            {
                int j = (i + 1) % p.Count;
                Vector2 a = p[i], b = p[j];
                if (Vector2.DistanceSquared(a, b) < 1e-12f) continue;
                Vector2 e = Vector2.Normalize(b - a), flat = new(e.Y, -e.X); // right of an anticlockwise edge: outward
                bool soft = smooth == null || (smooth[i] && smooth[j]);
                Vector2 na = soft ? n[i] : flat, nb = soft ? n[j] : flat;
                Vector3 A(Vector2 v) => new(v.X * sg, v.Y * sg, 0f);
                m.Quad(new Vector3(a.X, a.Y, z0), new Vector3(b.X, b.Y, z0), new Vector3(b.X, b.Y, z1), new Vector3(a.X, a.Y, z1),
                       A(na), A(nb), A(nb), A(na), A(Vector2.Normalize(na + nb)));
            }
        }

        /// <summary>The flat face at z between an outer and an inner convex outline, both round c.</summary>
        private static void Face(Mesh m, List<Vector2> outer, List<Vector2> inner, Vector2 c, float z, Vector3 normal)
        {
            var angles = new List<float>();
            for (int i = 0; i < 128; i++) angles.Add(MathF.PI * 2f * i / 128);
            foreach (var v in outer) angles.Add(Angle(v - c));
            foreach (var v in inner) angles.Add(Angle(v - c));
            angles.Sort();
            for (int i = angles.Count - 1; i > 0; i--) if (angles[i] - angles[i - 1] < 1e-5f) angles.RemoveAt(i);
            for (int i = 0; i < angles.Count; i++)
            {
                float t0 = angles[i], t1 = i + 1 < angles.Count ? angles[i + 1] : angles[0] + MathF.PI * 2f;
                Vector2 o0 = Hit(outer, c, t0), o1 = Hit(outer, c, t1), i0 = Hit(inner, c, t0), i1 = Hit(inner, c, t1);
                m.Flat(new Vector3(i0.X, i0.Y, z), new Vector3(o0.X, o0.Y, z), new Vector3(o1.X, o1.Y, z), new Vector3(i1.X, i1.Y, z), normal);
            }
        }

        private static void Fan(Mesh m, List<Vector2> p, Vector2 c, float z, Vector3 normal)
        {
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 a = p[i], b = p[(i + 1) % p.Count];
                m.Tri(new Vector3(c.X, c.Y, z), new Vector3(a.X, a.Y, z), new Vector3(b.X, b.Y, z), normal, normal, normal, normal);
            }
        }

        private static float Angle(Vector2 d) { float a = MathF.Atan2(d.Y, d.X); return a < 0f ? a + MathF.PI * 2f : a; }

        /// <summary>Where a ray from c at angle t leaves a convex outline.</summary>
        private static Vector2 Hit(List<Vector2> p, Vector2 c, float t)
        {
            var d = new Vector2(MathF.Cos(t), MathF.Sin(t));
            float best = float.MaxValue;
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 a = p[i], e = p[(i + 1) % p.Count] - a;
                float den = d.X * e.Y - d.Y * e.X;
                if (MathF.Abs(den) < 1e-9f) continue;
                Vector2 ac = a - c;
                float tt = (ac.X * e.Y - ac.Y * e.X) / den, s = (ac.X * d.Y - ac.Y * d.X) / den;
                if (tt > 1e-7f && s >= -1e-5f && s <= 1f + 1e-5f && tt < best) best = tt;
            }
            return best == float.MaxValue ? c : c + d * best;
        }

        /// <summary>A glass dome of base radius r on the plane z = z0, rising d towards +z.</summary>
        private static void Dome(Mesh m, Vector2 c, float r, float z0, float d)
        {
            float rc = (r * r + d * d) / (2f * d);
            var sc = new Vector3(c.X, c.Y, z0 + d - rc);
            float phiMax = MathF.Asin(r / rc);
            const int rings = 5;
            for (int j = 0; j < rings; j++)
            {
                float p0 = phiMax * j / rings, p1 = phiMax * (j + 1) / rings;
                for (int i = 0; i < Segments; i++)
                {
                    float t0 = 2f * MathF.PI * i / Segments, t1 = 2f * MathF.PI * (i + 1) / Segments;
                    Vector3 Dir(float p, float t) => new(MathF.Sin(p) * MathF.Cos(t), MathF.Sin(p) * MathF.Sin(t), MathF.Cos(p));
                    Vector3 q0 = Dir(p0, t0), q1 = Dir(p1, t0), q2 = Dir(p1, t1), q3 = Dir(p0, t1);
                    m.Quad(sc + q0 * rc, sc + q1 * rc, sc + q2 * rc, sc + q3 * rc, q0, q1, q2, q3, Vector3.Normalize(q0 + q1 + q2 + q3));
                }
            }
        }

        /// <summary>A hex bolt head on the back panel (at z), standing out towards -z.</summary>
        private static void Bolt(Mesh m, Vector2 c, float z, float size)
        {
            float h = size * 0.6f, z1 = z - h, za = z + 0.001f;
            var v = new Vector2[6];
            for (int i = 0; i < 6; i++) v[i] = c + new Vector2(MathF.Cos(MathF.PI / 3f * i), MathF.Sin(MathF.PI / 3f * i)) * size;
            for (int i = 0; i < 6; i++)
            {
                Vector2 a = v[i], b = v[(i + 1) % 6], mid = (a + b) * 0.5f - c;
                var n = Vector3.Normalize(new Vector3(mid.X, mid.Y, 0f));
                m.Flat(new Vector3(a.X, a.Y, za), new Vector3(b.X, b.Y, za), new Vector3(b.X, b.Y, z1), new Vector3(a.X, a.Y, z1), n);
                m.Tri(new Vector3(c.X, c.Y, z1), new Vector3(a.X, a.Y, z1), new Vector3(b.X, b.Y, z1), -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ);
            }
        }
    }
}
