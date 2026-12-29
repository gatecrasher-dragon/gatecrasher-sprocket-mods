using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Stereoscopic rangefinder model (System.Numerics only: compiled into the plugin and into Prerender).
    /// Two optic heads joined by a pipe, along x (the baseline). Each head is a sideways cylinder (axis along x) with a
    /// chamfered window cut in its front (+z), a hood over it, and a forward-facing lens behind it. The pipe is thinner
    /// than the heads. Part frame: origin at the bottom centre, y up, z forward, metres. The baseline B is the overall
    /// length; the heads keep their size and only the pipe stretches.
    /// Triangles face outward by Vector3.Cross(b - a, c - a) (Unity's front face).
    /// </summary>
    internal static class StereoModel
    {
        internal const float R = 0.10f;          // head radius
        internal const float HeadLength = 0.24f;
        internal const float SlotWidth = 0.08f;  // window, along x
        internal const float SlotHeight = 0.12f; // window, taller than wide
        internal const float SlotChamfer = 0.02f; // 45 degree corners of the window
        internal const float Wall = 0.015f;      // head wall thickness
        internal const float LensRadius = 0.036f, GlassRadius = 0.028f, LensFace = 0.08f; // forward lens barrel, glass inside its retaining ring
        internal const float SeamWidth = 0.012f, SeamHeight = 0.003f, CollarRadius = 0.062f, CollarLength = 0.02f;
        internal const float PipeRadius = 0.05f;
        internal const float HoodReach = 0.045f, HoodThick = 0.01f, HoodOverhang = 0.012f, HoodBend = 0.018f; // visor over the window
        internal const float Bevel = 0.012f; // 45 degree chamfer on each head's outer end edge
        internal const float WindowShift = 0.02f, CapLength = 0.022f, GrooveWidth = 0.008f, GrooveDepth = 0.004f; // window towards the end; groove marking off the end cap
        internal const float InwardExtension = 0.25f; // housing carried on inward past the head, so sloped armour leaves no gap
        internal const float MinPipe = 0.12f;
        internal const int Segments = 64;
        internal const float MinBaseline = 2f * (HeadLength + InwardExtension) + MinPipe, MaxBaseline = 3.0f, DefaultBaseline = 1.2f;

        internal sealed class Mesh
        {
            internal readonly List<Vector3> P = new(), N = new();
            internal readonly List<Vector2> UV = new();          // metres
            internal readonly List<int> T = new(), Sub = new();   // Sub: per triangle, 0 outer (structure paint), 1 inner (breech paint), 2 optic glass
            internal int Current;                                 // material group of the triangles being added
            /// <summary>Where each piece of an assembled model starts (vertex, triangle index) and what it is:
            /// 0 input, 1 gear section, 2 output (the low end, or the only one), 3 output at the high end.</summary>
            internal readonly List<(int V, int T, int Kind)> Marks = new();
            internal void Mark(int kind) => Marks.Add((P.Count, T.Count, kind));
            /// <summary>Planes z = const where stacked pieces butt (engine kits). The bake takes occlusion a little inside
            /// such a plane: in the kit a piece's neighbour is not the piece it will sit against in the game.</summary>
            internal float[] JointZ;

            /// <summary>Adds a triangle facing along `outward` (vertex normals given).</summary>
            internal void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector3 outward,
                              Vector2? ua = null, Vector2? ub = null, Vector2? uc = null)
            {
                Vector2 pa = ua ?? Planar(a, outward), pb = ub ?? Planar(b, outward), pc = uc ?? Planar(c, outward);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { (b, c) = (c, b); (nb, nc) = (nc, nb); (pb, pc) = (pc, pb); }
                int i = P.Count;
                P.Add(a); P.Add(b); P.Add(c); N.Add(na); N.Add(nb); N.Add(nc); UV.Add(pa); UV.Add(pb); UV.Add(pc);
                T.Add(i); T.Add(i + 1); T.Add(i + 2);
                Sub.Add(Current);
            }

            /// <summary>Appends another mesh, scaled about the origin then moved by o.</summary>
            internal void Append(Mesh other, float s, Vector3 o)
            {
                int b = P.Count;
                foreach (var p in other.P) P.Add(p * s + o);
                N.AddRange(other.N);
                foreach (var u in other.UV) UV.Add(u * s);
                foreach (var i in other.T) T.Add(i + b);
                Sub.AddRange(other.Sub);
            }

            /// <summary>Planar uv on the two axes across the face's main direction.</summary>
            private static Vector2 Planar(Vector3 p, Vector3 n)
            {
                Vector3 a = Vector3.Abs(n);
                if (a.X >= a.Y && a.X >= a.Z) return new Vector2(p.Z, p.Y);
                if (a.Y >= a.Z) return new Vector2(p.X, p.Z);
                return new Vector2(p.X, p.Y);
            }

            /// <summary>Quad a-b-c-d (in order round its edge) facing along `outward`.</summary>
            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector3 outward,
                               Vector2[] uv = null)
            {
                Tri(a, b, c, na, nb, nc, outward, uv?[0], uv?[1], uv?[2]);
                Tri(a, c, d, na, nc, nd, outward, uv?[0], uv?[2], uv?[3]);
            }

            internal void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n) => Quad(a, b, c, d, n, n, n, n, n);
        }

        /// <summary>Radial direction at angle t (0 = +z front, +90 deg = +y up) around the x axis.</summary>
        private static Vector3 Dir(float t) => new(0f, MathF.Sin(t), MathF.Cos(t));

        private static Vector3 On(float x, float r, float t) => new Vector3(x, R, 0f) + Dir(t) * r;

        internal static Mesh Build(float baseline)
        {
            float b = Math.Clamp(baseline, MinBaseline, MaxBaseline);
            var m = new Mesh();
            float headCentre = b * 0.5f - HeadLength * 0.5f;
            float ext = Extension(b);
            Head(m, -headCentre, -1f, ext);
            Head(m, headCentre, 1f, ext);
            float pipeEnd = b * 0.5f - HeadLength - ext;
            Cylinder(m, -pipeEnd, pipeEnd, PipeRadius, 0f, MathF.PI * 2f, true, Segments);
            return m;
        }

        /// <summary>How far each housing runs on inward: the full extension, less on a short baseline (the pipe keeps MinPipe).</summary>
        internal static float Extension(float baseline) => Math.Clamp(baseline * 0.5f - HeadLength - MinPipe * 0.5f, 0f, InwardExtension);

        /// <summary>One head centred at x = cx; side = -1 left, +1 right (its outer end faces that way). The housing runs on
        /// `ext` further inward than the head.</summary>
        private static void Head(Mesh m, float cx, float side, float ext)
        {
            float h = SlotHeight * 0.5f, w = SlotWidth * 0.5f, c = SlotChamfer, ri = R - Wall;
            float a = MathF.Asin(h / R), ai = MathF.Asin(h / ri);
            float x0 = cx - HeadLength * 0.5f - (side > 0 ? ext : 0f), x1 = cx + HeadLength * 0.5f + (side < 0 ? ext : 0f);
            float wc = cx + side * WindowShift;                 // the window sits towards the end cap
            float s0 = wc - w, s1 = wc + w;

            // Housing: the window's band (front, between -a and +a) is left out across s0..s1, then filled back at its corners.
            var ring = Ring(a);
            float c0 = side < 0 ? x0 + Bevel : x0, c1 = side > 0 ? x1 - Bevel : x1; // the chamfer takes the outer end
            // The end cap is a separate piece: a V-groove runs round the housing CapLength in from the outer end.
            float g = side > 0 ? x1 - CapLength : x0 + CapLength, g0 = g - GrooveWidth * 0.5f, g1 = g + GrooveWidth * 0.5f;
            if (side > 0) { Cylinder(m, c0, s0, R, ring); Cylinder(m, s1, g0, R, ring); Cylinder(m, g1, c1, R, ring); }
            else { Cylinder(m, c0, g0, R, ring); Cylinder(m, g1, s0, R, ring); Cylinder(m, s1, c1, R, ring); }
            Cone(m, g0, R, g, R - GrooveDepth);
            Cone(m, g, R - GrooveDepth, g1, R);
            for (int i = 0; i < ring.Count - 1; i++)
                if (!Within(ring[i], ring[i + 1], a)) Strip(m, s0, s1, R, ring[i], ring[i + 1], true);
            Corners(m, wc, w, h, c, R, true);

            // End caps: a chamfered outer end, and an annulus round the pipe at the inner end.
            float outerX = side > 0 ? x1 : x0, innerX = side > 0 ? x0 : x1;
            float edgeX = side > 0 ? c1 : c0;
            for (int i = 0; i < Segments; i++)
            {
                float t0 = -MathF.PI + 2f * MathF.PI * i / Segments, t1 = -MathF.PI + 2f * MathF.PI * (i + 1) / Segments;
                Vector3 n0 = Vector3.Normalize(new Vector3(side, 0f, 0f) + Dir(t0)), n1 = Vector3.Normalize(new Vector3(side, 0f, 0f) + Dir(t1));
                m.Quad(On(edgeX, R, t0), On(outerX, R - Bevel, t0), On(outerX, R - Bevel, t1), On(edgeX, R, t1), n0, n0, n1, n1, Vector3.Normalize(n0 + n1));
            }
            Disc(m, outerX, 0f, R - Bevel, new Vector3(side, 0f, 0f));
            Disc(m, innerX, PipeRadius, R, new Vector3(-side, 0f, 0f));

            // Window walls: the cut through the wall along the chamfered outline, from the inner skin to the outer.
            var outline = new Vector2[]
            {
                new(-w, -h + c), new(-w, h - c), new(-w + c, h), new(w - c, h),
                new(w, h - c), new(w, -h + c), new(w - c, -h), new(-w + c, -h),
            };
            for (int e = 0; e < outline.Length; e++)
            {
                Vector2 pa = outline[e], pb = outline[(e + 1) % outline.Length];
                Vector2 d = Vector2.Normalize(pb - pa), inward2 = new(d.Y, -d.X); // the outline runs clockwise seen from the front
                if (Vector2.Dot(inward2, -(pa + pb)) < 0f) inward2 = -inward2;
                var n = new Vector3(inward2.X, inward2.Y, 0f);
                const int k = 6;
                for (int j = 0; j < k; j++)
                {
                    Vector2 p0 = Vector2.Lerp(pa, pb, (float)j / k), p1 = Vector2.Lerp(pa, pb, (float)(j + 1) / k);
                    m.Flat(new Vector3(wc + p0.X, R + p0.Y, Z(ri, p0.Y)), new Vector3(wc + p0.X, R + p0.Y, Z(R, p0.Y)),
                           new Vector3(wc + p1.X, R + p1.Y, Z(R, p1.Y)), new Vector3(wc + p1.X, R + p1.Y, Z(ri, p1.Y)), n);
                }
            }

            // Hardware: a seam band where the head meets its extension, a collar round the pipe, and bolts on both ends.
            float seam = cx - side * HeadLength * 0.5f;
            Cylinder(m, seam - SeamWidth * 0.5f, seam + SeamWidth * 0.5f, R + SeamHeight, -MathF.PI, MathF.PI, true, Segments);
            Disc(m, seam - SeamWidth * 0.5f, R - 0.002f, R + SeamHeight, -Vector3.UnitX);
            Disc(m, seam + SeamWidth * 0.5f, R - 0.002f, R + SeamHeight, Vector3.UnitX);
            float collarEnd = innerX - side * CollarLength;
            Cylinder(m, Math.Min(innerX, collarEnd), Math.Max(innerX, collarEnd), CollarRadius, -MathF.PI, MathF.PI, true, Segments);
            Disc(m, collarEnd, PipeRadius, CollarRadius, new Vector3(-side, 0f, 0f));
            for (int i = 0; i < 6; i++)
            {
                float t = MathF.PI / 6f + MathF.PI / 3f * i;
                Bolt(m, outerX, side, R + MathF.Sin(t) * 0.058f, MathF.Cos(t) * 0.058f, 0.0065f);
                Bolt(m, innerX, -side, R + MathF.Sin(t) * 0.081f, MathF.Cos(t) * 0.081f, 0.0055f);
            }

            // Hood: one bent shroud, visor across the top and cheeks down the sides with rounded bends between them,
            // seen from the front an upside-down U. Its front edge is bevelled all the way round; the cheeks' front edge
            // slopes back into the housing.
            {
                float t = HoodThick, ro = HoodBend, rin = ro - t, bev = t * 0.6f;
                float hx0 = s0 - HoodOverhang, hx1 = s1 + HoodOverhang;
                float yTop = R + h + t, yc = yTop - ro, z1 = R + HoodReach;
                float yb = R - h * 0.5f, zb = Z(R, yb - R) + 0.001f;
                const int bend = 10;
                var path = new List<(Vector2 p, Vector2 n)> { (new(hx0 + t, yb), new(-1f, 0f)), (new(hx0 + t, yc), new(-1f, 0f)) };
                for (int k = 1; k < bend; k++)
                {
                    float th = MathF.PI - MathF.PI * 0.5f * k / bend; var n = new Vector2(MathF.Cos(th), MathF.Sin(th));
                    path.Add((new Vector2(hx0 + ro, yc) + n * rin, n));
                }
                path.Add((new(hx0 + ro, yTop - t), Vector2.UnitY));
                path.Add((new(hx1 - ro, yTop - t), Vector2.UnitY));
                for (int k = 1; k < bend; k++)
                {
                    float th = MathF.PI * 0.5f - MathF.PI * 0.5f * k / bend; var n = new Vector2(MathF.Cos(th), MathF.Sin(th));
                    path.Add((new Vector2(hx1 - ro, yc) + n * rin, n));
                }
                path.Add((new(hx1 - t, yc), Vector2.UnitX));
                path.Add((new(hx1 - t, yb), Vector2.UnitX));

                float ZF(float y) => y >= yc - 1e-5f ? z1 : zb + (z1 - zb) * (y - yb) / (yc - yb);
                Vector3[] Profile((Vector2 p, Vector2 n) s)
                {
                    Vector2 o = s.p + s.n * t;
                    float zf = ZF(s.p.Y), zback = Z(R, MathF.Max(s.p.Y, o.Y) - R) - 0.012f;
                    return new[]
                    {
                        new Vector3(s.p.X, s.p.Y, zback), new Vector3(s.p.X, s.p.Y, zf),
                        new Vector3(s.p.X + s.n.X * (t - bev), s.p.Y + s.n.Y * (t - bev), zf),
                        new Vector3(o.X, o.Y, zf - bev), new Vector3(o.X, o.Y, zback),
                    };
                }
                for (int i = 0; i < path.Count - 1; i++)
                {
                    Vector3[] pa = Profile(path[i]), pb = Profile(path[i + 1]);
                    Vector3 na = new(path[i].n.X, path[i].n.Y, 0f), nb = new(path[i + 1].n.X, path[i + 1].n.Y, 0f);
                    m.Quad(pa[0], pb[0], pb[1], pa[1], -na, -nb, -nb, -na, -Vector3.Normalize(na + nb));          // inside
                    m.Quad(pa[3], pb[3], pb[4], pa[4], na, nb, nb, na, Vector3.Normalize(na + nb));               // outside
                    Vector3 Face(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 toward)
                    {
                        var f = Vector3.Normalize(Vector3.Cross(p1 - p0, p2 - p0));
                        return Vector3.Dot(f, toward) < 0f ? -f : f;
                    }
                    var nf = Face(pa[1], pb[1], pa[2], Vector3.UnitZ);
                    m.Flat(pa[1], pb[1], pb[2], pa[2], nf);                                                       // front edge
                    var nbv = Face(pa[2], pb[2], pa[3], Vector3.Normalize(na + nb) + Vector3.UnitZ);
                    m.Flat(pa[2], pb[2], pb[3], pa[3], nbv);                                                      // bevel
                }
                foreach (var end in new[] { path[0], path[^1] })
                {
                    var pr = Profile(end);
                    for (int i = 1; i < pr.Length - 1; i++) m.Tri(pr[0], pr[i], pr[i + 1], -Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY);
                }
            }

            // Inside, behind the window: the wall's inner skin and the cavity's ends (breech paint), and the lens.
            m.Current = 1;
            var inner = Ring(ai);
            for (int i = 0; i < inner.Count - 1; i++)
                if (!Within(inner[i], inner[i + 1], ai)) Strip(m, s0, s1, ri, inner[i], inner[i + 1], false);
            Corners(m, wc, w, h, c, ri, false);
            Disc(m, s0, 0f, ri, Vector3.UnitX);
            Disc(m, s1, 0f, ri, -Vector3.UnitX);

            // Lens: a stepped barrel facing forward (+z), a retaining ring at its front, and a domed glass face inside the ring.
            {
                var centre = new Vector2(wc, R);
                float step = LensFace - 0.03f, front = LensFace + 0.004f;
                m.Current = 1;
                ZCylinder(m, centre, LensRadius - 0.006f, 0f, step);
                ZRing(m, centre, LensRadius - 0.006f, LensRadius, step);
                ZCylinder(m, centre, LensRadius, step, front);
                ZRing(m, centre, GlassRadius, LensRadius, front);
                ZCylinder(m, centre, GlassRadius, LensFace, front, false);
                m.Current = 2;
                float d = 0.005f, rc = (GlassRadius * GlassRadius + d * d) / (2f * d), apex = LensFace + d;
                var sc = new Vector3(wc, R, apex - rc);
                float phiMax = MathF.Asin(GlassRadius / rc);
                const int rings = 5;
                for (int j = 0; j < rings; j++)
                {
                    float p0 = phiMax * j / rings, p1 = phiMax * (j + 1) / rings;
                    for (int i = 0; i < Segments; i++)
                    {
                        float t0 = 2f * MathF.PI * i / Segments, t1 = 2f * MathF.PI * (i + 1) / Segments;
                        Vector3 D(float p, float t) => new(MathF.Sin(p) * MathF.Cos(t), MathF.Sin(p) * MathF.Sin(t), MathF.Cos(p));
                        Vector3 q0 = D(p0, t0), q1 = D(p1, t0), q2 = D(p1, t1), q3 = D(p0, t1);
                        m.Quad(sc + q0 * rc, sc + q1 * rc, sc + q2 * rc, sc + q3 * rc, q0, q1, q2, q3, Vector3.Normalize(q0 + q1 + q2 + q3));
                    }
                }
            }
            m.Current = 0;
        }

        /// <summary>A hex bolt head on a face across x at `x`, standing out towards `dir` (+-1), centred at (y, z).</summary>
        private static void Bolt(Mesh m, float x, float dir, float y, float z, float size)
        {
            var hex = new Vector2[6];
            for (int i = 0; i < 6; i++) hex[i] = new Vector2(y + MathF.Cos(MathF.PI / 3f * i) * size, z + MathF.Sin(MathF.PI / 3f * i) * size);
            float h = size * 0.7f;
            Prism(m, dir > 0 ? x - 0.001f : x - h, dir > 0 ? x + h : x + 0.001f, hex);
        }

        /// <summary>A flat-shaded prism along x from xa to xb; `poly` is a convex outline in (y, z).</summary>
        private static void Prism(Mesh m, float xa, float xb, Vector2[] poly)
        {
            var c = Vector2.Zero;
            foreach (var p in poly) c += p;
            c /= poly.Length;
            Vector3 A(Vector2 p, float x) => new(x, p.X, p.Y);
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 p = poly[i], q = poly[(i + 1) % poly.Length], dd = q - p;
                var perp = new Vector2(dd.Y, -dd.X);
                if (Vector2.Dot(perp, (p + q) * 0.5f - c) < 0f) perp = -perp;
                var n = Vector3.Normalize(new Vector3(0f, perp.X, perp.Y));
                m.Flat(A(p, xa), A(q, xa), A(q, xb), A(p, xb), n);
                m.Tri(A(c, xa), A(p, xa), A(q, xa), -Vector3.UnitX, -Vector3.UnitX, -Vector3.UnitX, -Vector3.UnitX);
                m.Tri(A(c, xb), A(p, xb), A(q, xb), Vector3.UnitX, Vector3.UnitX, Vector3.UnitX, Vector3.UnitX);
            }
        }

        /// <summary>A smooth cylinder along z round (centre.X, centre.Y) from z0 to z1.</summary>
        internal static void ZCylinder(Mesh m, Vector2 centre, float r, float z0, float z1, bool outward = true)
        {
            for (int i = 0; i < Segments; i++)
            {
                float t0 = 2f * MathF.PI * i / Segments, t1 = 2f * MathF.PI * (i + 1) / Segments;
                Vector3 r0 = new(MathF.Cos(t0), MathF.Sin(t0), 0f), r1 = new(MathF.Cos(t1), MathF.Sin(t1), 0f), o = new(centre.X, centre.Y, 0f);
                Vector3 n0 = outward ? r0 : -r0, n1 = outward ? r1 : -r1;
                m.Quad(o + r0 * r + Vector3.UnitZ * z0, o + r1 * r + Vector3.UnitZ * z0, o + r1 * r + Vector3.UnitZ * z1, o + r0 * r + Vector3.UnitZ * z1,
                       n0, n1, n1, n0, Vector3.Normalize(n0 + n1));
            }
        }

        /// <summary>A flat ring facing +z at z, between radii r0 and r1.</summary>
        internal static void ZRing(Mesh m, Vector2 centre, float r0, float r1, float z)
        {
            for (int i = 0; i < Segments; i++)
            {
                float t0 = 2f * MathF.PI * i / Segments, t1 = 2f * MathF.PI * (i + 1) / Segments;
                Vector3 d0 = new(MathF.Cos(t0), MathF.Sin(t0), 0f), d1 = new(MathF.Cos(t1), MathF.Sin(t1), 0f), o = new(centre.X, centre.Y, z);
                m.Flat(o + d0 * r0, o + d0 * r1, o + d1 * r1, o + d1 * r0, Vector3.UnitZ);
            }
        }

        /// <summary>A smooth cone round the x axis from radius ra at xa to rb at xb, facing out.</summary>
        private static void Cone(Mesh m, float xa, float ra, float xb, float rb)
        {
            float slope = (ra - rb) / (xb - xa); // normal leans along x by this much per unit radial
            for (int i = 0; i < Segments; i++)
            {
                float t0 = -MathF.PI + 2f * MathF.PI * i / Segments, t1 = -MathF.PI + 2f * MathF.PI * (i + 1) / Segments;
                Vector3 n0 = Vector3.Normalize(Dir(t0) + new Vector3(slope, 0f, 0f)), n1 = Vector3.Normalize(Dir(t1) + new Vector3(slope, 0f, 0f));
                m.Quad(On(xa, ra, t0), On(xb, rb, t0), On(xb, rb, t1), On(xa, ra, t1), n0, n0, n1, n1, Vector3.Normalize(n0 + n1));
            }
        }

        private static bool Within(float t0, float t1, float lim) => t0 >= -lim - 1e-5f && t1 <= lim + 1e-5f;

        /// <summary>Depth of the cylinder of radius r at height y above its axis (front side).</summary>
        private static float Z(float r, float y) => MathF.Sqrt(MathF.Max(0f, r * r - y * y));

        /// <summary>Fills the four corners of the window band on the cylinder of radius r, outside the chamfers.</summary>
        private static void Corners(Mesh m, float cx, float w, float h, float c, float r, bool outward)
        {
            const int k = 6;
            foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in new[] { -1f, 1f })
                for (int j = 0; j < k; j++)
                {
                    float d0 = c * j / k, d1 = c * (j + 1) / k;                  // distance into the chamfer
                    float y0 = sy * (h - c + d0), y1 = sy * (h - c + d1);
                    Vector3 S(float u, float y) => new(cx + sx * u, R + y, Z(r, y));
                    Vector3 Nm(float y) { var n = new Vector3(0f, y, Z(r, y)) / r; return outward ? n : -n; }
                    m.Quad(S(w - d0, y0), S(w, y0), S(w, y1), S(w - d1, y1), Nm(y0), Nm(y0), Nm(y1), Nm(y1), Nm((y0 + y1) * 0.5f));
                }
        }

        /// <summary>An axis-aligned box, flat shaded.</summary>
        private static void Box(Mesh m, Vector3 lo, Vector3 hi)
        {
            Vector3 P(float x, float y, float z) => new(x, y, z);
            m.Flat(P(lo.X, hi.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(hi.X, hi.Y, hi.Z), P(lo.X, hi.Y, hi.Z), Vector3.UnitY);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(hi.X, lo.Y, lo.Z), P(hi.X, lo.Y, hi.Z), P(lo.X, lo.Y, hi.Z), -Vector3.UnitY);
            m.Flat(P(lo.X, lo.Y, hi.Z), P(hi.X, lo.Y, hi.Z), P(hi.X, hi.Y, hi.Z), P(lo.X, hi.Y, hi.Z), Vector3.UnitZ);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(hi.X, lo.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(lo.X, hi.Y, lo.Z), -Vector3.UnitZ);
            m.Flat(P(hi.X, lo.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(hi.X, hi.Y, hi.Z), P(hi.X, lo.Y, hi.Z), Vector3.UnitX);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(lo.X, hi.Y, lo.Z), P(lo.X, hi.Y, hi.Z), P(lo.X, lo.Y, hi.Z), -Vector3.UnitX);
        }

        /// <summary>A flat face across x at `x`, facing n: the ring between radii r0 and r1 for y within +-hy of the axis, front side.</summary>
        private static void Band(Mesh m, float x, Vector3 n, float hy, float r0, float r1)
        {
            const int k = 8;
            for (int j = 0; j < k; j++)
            {
                float y0 = -hy + 2f * hy * j / k, y1 = -hy + 2f * hy * (j + 1) / k;
                float i0 = MathF.Sqrt(r0 * r0 - y0 * y0), i1 = MathF.Sqrt(r0 * r0 - y1 * y1);
                float o0 = MathF.Sqrt(r1 * r1 - y0 * y0), o1 = MathF.Sqrt(r1 * r1 - y1 * y1);
                m.Flat(new Vector3(x, R + y0, i0), new Vector3(x, R + y0, o0), new Vector3(x, R + y1, o1), new Vector3(x, R + y1, i1), n);
            }
        }

        /// <summary>Angles round the circle from -pi to pi with each +-limit included (edges that must fall on a vertex).</summary>
        private static List<float> Ring(params float[] limits)
        {
            var list = new List<float>();
            for (int i = 0; i <= Segments; i++) list.Add(-MathF.PI + 2f * MathF.PI * i / Segments);
            foreach (float limit in limits) { list.Add(-limit); list.Add(limit); }
            list.Sort();
            for (int i = list.Count - 1; i > 0; i--) if (list[i] - list[i - 1] < 1e-4f) list.RemoveAt(i);
            return list;
        }

        private static void Cylinder(Mesh m, float x0, float x1, float r, List<float> ring)
        {
            for (int i = 0; i < ring.Count - 1; i++) Strip(m, x0, x1, r, ring[i], ring[i + 1], true);
        }

        private static void Cylinder(Mesh m, float x0, float x1, float r, float t0, float t1, bool outward, int segments)
        {
            for (int i = 0; i < segments; i++)
                Strip(m, x0, x1, r, t0 + (t1 - t0) * i / segments, t0 + (t1 - t0) * (i + 1) / segments, outward);
        }

        /// <summary>One smooth-shaded face of a cylinder round the x axis, between two angles.</summary>
        private static void Strip(Mesh m, float x0, float x1, float r, float t0, float t1, bool outward)
        {
            Vector3 n0 = Dir(t0), n1 = Dir(t1);
            if (!outward) { n0 = -n0; n1 = -n1; }
            Vector2[] uv = { new(x0, r * t0), new(x1, r * t0), new(x1, r * t1), new(x0, r * t1) };
            m.Quad(On(x0, r, t0), On(x1, r, t0), On(x1, r, t1), On(x0, r, t1), n0, n0, n1, n1, Vector3.Normalize(n0 + n1), uv);
        }

        /// <summary>A flat ring (or disc when r0 = 0) across the x axis at x, facing n.</summary>
        private static void Disc(Mesh m, float x, float r0, float r1, Vector3 n)
        {
            for (int i = 0; i < Segments; i++)
            {
                float t0 = -MathF.PI + 2f * MathF.PI * i / Segments, t1 = -MathF.PI + 2f * MathF.PI * (i + 1) / Segments;
                if (r0 <= 0f) m.Tri(new Vector3(x, R, 0f), On(x, r1, t0), On(x, r1, t1), n, n, n, n);
                else m.Flat(On(x, r0, t0), On(x, r1, t0), On(x, r1, t1), On(x, r0, t1), n);
            }
        }
    }
}
