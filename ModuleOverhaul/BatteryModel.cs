using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Battery module (System.Numerics only: compiled into the plugin and into Prerender). Lead-acid batteries, each in a
    /// aluminium frame. Three fixed-size variants: one battery, two side by side, two stacked; in the two-battery parts
    /// a jumper cable joins the batteries and the two free terminals run to a small junction box in the frame corner.
    /// A battery: grey plastic case with rounded vertical corners and raised ribs under an overhanging lid, two steel
    /// terminal posts on bosses, a row of vent caps, a black carry handle on each end.
    /// Part frame: origin at the bottom centre, y up, z forward, metres.
    /// Sub 0 grey plastic, 1 black (breech Black), 2 steel (breech Steel), 3 aluminium, 4 red.
    /// </summary>
    internal static class BatteryModel
    {
        internal const float W = 0.36f, D = 0.22f, CaseH = 0.215f, Corner = 0.012f;   // case: length (x), depth (z), height
        internal const float LidOver = 0.004f, LidH = 0.015f;
        internal const float TerminalX = 0.145f, BossR = 0.022f, BossH = 0.006f, PostR0 = 0.011f, PostR1 = 0.009f, PostH = 0.018f;
        internal const int Vents = 6;
        internal const float VentPitch = 0.04f, VentR = 0.013f, VentH = 0.01f;
        internal const float HandleY = 0.17f, HandleHalf = 0.06f, HandleOut = 0.016f, HandleR = 0.006f;
        internal const int Ribs = 7;
        internal const float RibPitch = 0.045f, RibW = 0.006f, Rib = 0.002f, RibFoot = 0.015f, BandDrop = 0.02f;
        internal const int Plastic = 0, Black = 1, Steel = 2, Aluminium = 3;
        // Frame: angle section of side F, thickness T; clearances round the battery.
        internal const float F = 0.025f, T = 0.004f, Gap = 0.006f, Headroom = 0.012f;
        internal const float CellX = W + 2f * (HandleOut + HandleR + Gap + F), CellZ = D + 2f * (LidOver + Gap + F);
        internal const float CellY = T + CaseH + LidH + BossH + PostH + Headroom + T;
        private const int CornerSteps = 6, Segments = 24;

        internal enum Variant { Single, Pair, Stacked }

        internal static int Batteries(Variant v) => v == Variant.Single ? 1 : 2;

        // Unframed parts (single, pair): the batteries, the cables over them, and the junction box on the floor at the
        // -x end. The pair's batteries stand PairGap apart.
        internal const float PairGap = 0.012f, OpenX = 2f * 0.229f, OpenY = 0.256f, OpenZ = D + 2f * LidOver;

        /// <summary>The part's box (metres): one battery, two side by side (along z), or two stacked in a frame.</summary>
        internal static Vector3 Size(Variant v) => v switch
        {
            Variant.Pair => new Vector3(OpenX, OpenY, 2f * OpenZ + PairGap),
            Variant.Stacked => new Vector3(CellX, 2f * CellY, CellZ),
            _ => new Vector3(OpenX, OpenY, OpenZ),
        };

        // Cables: 13 mm rubber-covered leads. Each leaves its terminal clamp sideways through a crimped lug, runs at clamp
        // height (just clear of the vents) with rounded bends, out past the battery end where the frame corner leaves room,
        // then to a junction box fixed in the frame's -x, +z top corner. Positive leads carry a red sleeve; long upright
        // runs are clipped to the corner posts.
        internal const float CableR = 0.0065f, Bend = 0.045f, Sag = 0.006f;
        internal const float PostTop = CaseH + LidH + BossH + PostH, ClampY = PostTop - 0.006f, Run = ClampY;
        internal const float ClampR = PostR1 + 0.004f, ClampH = 0.012f, BarrelFrom = 0.022f, BarrelTo = 0.042f;
        internal const float BoxW = 0.043f, BoxD = 0.07f, BoxH = 0.05f, BoxGap = 0.03f, FloorBoxD = 0.06f, FloorBoxH = 0.06f;
        internal const int Red = 4;
        private static readonly float[] Lanes = { -0.193f, -0.215f }; // x of the cables' runs past the battery end

        /// <summary>The whole module, in the part frame.</summary>
        internal static Mesh Build(Variant v)
        {
            var m = new Mesh();
            var size = Size(v);
            float hx = size.X * 0.5f, hz = size.Z * 0.5f;
            if (v == Variant.Stacked) Frame(m, hx, hz, size.Y);

            // Batteries: (offset, flipped). A flipped battery's + post is at -x, so a jumper between two batteries
            // stays short and straight.
            var bats = v switch
            {
                Variant.Pair => new[] { (new Vector3(0f, 0f, -(OpenZ + PairGap) * 0.5f), false), (new Vector3(0f, 0f, (OpenZ + PairGap) * 0.5f), true) },
                Variant.Stacked => new[] { (Vector3.Zero, false), (new Vector3(0f, CellY, 0f), true) },
                _ => new[] { (Vector3.Zero, false) },
            };
            var one = new Mesh();
            Battery(one, 0f);
            foreach (var (o, _) in bats) m.Append(one, 1f, o);

            // Junction box: in the stack, in the top level's corner against both corner-post plates; otherwise on the
            // floor at the -x end, beside the handle.
            float top = bats[bats.Length - 1].Item1.Y;
            float bx1, bx0, bz1, bz0, by1, by0;
            if (v == Variant.Stacked)
            {
                bx1 = -hx + T; bx0 = bx1 + BoxW; bz1 = hz - T; bz0 = bz1 - BoxD;
                by1 = top + Run - BoxGap; by0 = by1 - BoxH;
            }
            else
            {
                bx1 = -hx; bx0 = bx1 + BoxW; bz1 = hz; bz0 = bz1 - FloorBoxD;
                by0 = 0f; by1 = FloorBoxH;
            }
            float zc = (bz0 + bz1) * 0.5f;
            JunctionBox(m, new Vector3(bx1, by0, bz0), new Vector3(bx0, by1, bz1));

            var mx = -Vector3.UnitX; var px = Vector3.UnitX; var mz = -Vector3.UnitZ; var pzv = Vector3.UnitZ;
            switch (v)
            {
                case Variant.Single:
                {
                    // − straight out to the inner lane; + leaves towards the back, crosses on its own line to the outer one.
                    ToBox(m, P(-TerminalX, 0f, 0f), mx, false, 0f, Lanes[0], zc, by0, by1);
                    ToBox(m, P(TerminalX, 0f, 0f), mz, true, -0.075f, Lanes[1], zc, by0, by1);
                    break;
                }
                case Variant.Pair:
                {
                    float za = bats[0].Item1.Z, zb = bats[1].Item1.Z;
                    // Jumper: A + to B − (both at +x), straight across between the two lugs.
                    var a = P(TerminalX, 0f, za); var b = P(TerminalX, 0f, zb);
                    Clamp(m, a, pzv, true); Clamp(m, b, mz, false);
                    Cable(m, new[] { Lead(a, pzv), Lead(b, mz) }, true, false);
                    // A − and B + (both at -x) to the box; the far battery takes the outer lane.
                    ToBox(m, P(-TerminalX, 0f, zb), mx, true, zb, Lanes[0], zc, by0, by1);
                    ToBox(m, P(-TerminalX, 0f, za), mx, false, za, Lanes[1], zc, by0, by1);
                    break;
                }
                case Variant.Stacked:
                {
                    // Jumper: lower + back and out past the +x end (clear of the handles), up, and in to upper −.
                    float riseX = 0.215f, riseZ = -0.09f;
                    var a = P(TerminalX, 0f, 0f); var b = P(TerminalX, CellY, 0f);
                    Clamp(m, a, mz, true); Clamp(m, b, mz, false);
                    var pts = new[]
                    {
                        Lead(a, mz), P(TerminalX, Run, riseZ), P(riseX, Run, riseZ),
                        P(riseX, CellY + Run, riseZ), P(TerminalX, CellY + Run, riseZ), Lead(b, mz),
                    };
                    Cable(m, pts, true, false);
                    Clips(m, P(riseX, Run, riseZ), P(riseX, CellY + Run, riseZ), -Vector3.UnitZ, -hz + T);
                    // Upper + drops into the box from above; lower − rises into it from below, clipped to the corner post.
                    ToBox(m, P(-TerminalX, CellY, 0f), mx, true, 0f, Lanes[0], zc, by0, by1);
                    ToBox(m, P(-TerminalX, 0f, 0f), mx, false, 0f, Lanes[1], zc, by0, by1);
                    Clips(m, P(Lanes[1], Run, zc), P(Lanes[1], by0, zc), Vector3.UnitZ, hz - T);
                    break;
                }
            }
            return m;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        /// <summary>Where a lead leaves its lug: post (battery floor height) plus the lug's reach.</summary>
        private static Vector3 Lead(Vector3 post, Vector3 dir) => new Vector3(post.X, post.Y + ClampY, post.Z) + dir * BarrelTo;

        /// <summary>A lead from a post to the junction box: out of the lug, onto its own line z if it has to cross the
        /// battery, out to its lane past the battery end, along to the box and into it (from above, or from below).</summary>
        private static void ToBox(Mesh m, Vector3 post, Vector3 dir, bool plus, float lineZ, float laneX, float zc, float by0, float by1)
        {
            float run = post.Y + Run;
            Clamp(m, post, dir, plus);
            var pts = new List<Vector3> { Lead(post, dir) };
            if (Math.Abs(lineZ - post.Z) > 1e-5f) pts.Add(P(post.X, run, lineZ));
            pts.Add(P(laneX, run, lineZ));
            pts.Add(P(laneX, run, zc));
            bool above = run > by1;
            pts.Add(P(laneX, above ? by1 + 0.006f : by0 - 0.006f, zc));
            Cable(m, pts, plus, true);
            // A gland with a hex nut where it enters the box.
            m.Current = Steel;
            float gy = above ? by1 : by0 - 0.007f;
            YCylinder(m, new Vector2(laneX, zc), CableR + 0.005f, CableR + 0.005f, gy, gy + 0.004f, 6);
            YDisc(m, new Vector2(laneX, zc), CableR + 0.0015f, CableR + 0.005f, gy + 0.004f, 6);
            float dy = above ? 0.004f : 0f;
            YCylinder(m, new Vector2(laneX, zc), CableR + 0.0028f, CableR + 0.0018f, gy + dy, gy + dy + 0.003f);
            m.Current = Black;
        }

        /// <summary>A split clamp round the post: the ring, the tongue out towards the lead, the pinch bolt and nut
        /// across the split behind it, and the crimped lug barrel the lead goes into.</summary>
        private static void Clamp(Mesh m, Vector3 post, Vector3 dir, bool plus)
        {
            m.Current = Steel;
            float y0 = post.Y + ClampY - ClampH * 0.5f, y1 = y0 + ClampH, yc = post.Y + ClampY;
            var c = new Vector2(post.X, post.Z);
            YCylinder(m, c, ClampR, ClampR, y0, y1);
            YDisc(m, c, PostR1, ClampR, y1);
            var side = Vector3.Cross(Vector3.UnitY, dir);
            var o = new Vector3(post.X, yc, post.Z);
            // Tongue.
            BoxAlong(m, o + dir * (ClampR * 0.5f), o + dir * BarrelFrom, side, 0.012f, 0.007f);
            // Pinch bolt across the back of the ring, a head one end and a nut the other.
            var back = o - dir * (ClampR + 0.003f);
            Tube(m, back - side * 0.013f, back + side * 0.013f, 0.0025f, 10);
            Tube(m, back - side * 0.016f, back - side * 0.012f, 0.0048f, 6);
            Tube(m, back + side * 0.012f, back + side * 0.0165f, 0.0048f, 6);
            // Lug barrel, crimped: full, a narrower crimp band, full, then a short taper to the lead.
            var bf = o + dir * BarrelFrom;
            float br = CableR + 0.0018f;
            Tube(m, bf, bf + dir * 0.006f, br, 14);
            Tube(m, bf + dir * 0.006f, bf + dir * 0.012f, br - 0.0008f, 14);
            Tube(m, bf + dir * 0.012f, bf + dir * 0.017f, br, 14);
            Tube(m, bf + dir * 0.017f, bf + dir * (BarrelTo - BarrelFrom), br, 14, CableR + 0.0004f);
            m.Current = Black;
        }

        /// <summary>A lead along a polyline, bends rounded; a red sleeve next to the lug on a positive lead (the start),
        /// and at the end too when it runs between two posts.</summary>
        private static void Cable(Mesh m, IList<Vector3> pts, bool plus, bool toBox)
        {
            var path = Rounded(pts);
            m.Current = Black;
            Sweep(m, path, CableR);
            if (!plus) return;
            m.Current = Red;
            Sweep(m, Part(path, 0f, 0.03f), CableR + 0.0009f);
            m.Current = Black;
        }

        /// <summary>The polyline with each corner replaced by a wide arc (as wide as the legs allow: a leg between two
        /// corners shares itself between them), then a gentle sag along each long level span.</summary>
        internal static List<Vector3> Rounded(IList<Vector3> pts)
        {
            var o = new List<Vector3> { pts[0] };
            float used = 0f; // of the leg arriving at the current corner, taken by the previous corner
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i - 1], b = pts[i], c = pts[i + 1];
                float la = Vector3.Distance(a, b), lc = Vector3.Distance(b, c);
                var d1 = (b - a) / la; var d2 = (c - b) / lc;
                float cos = Math.Clamp(Vector3.Dot(d1, d2), -1f, 1f);
                if (cos > 0.9999f) { o.Add(b); used = 0f; continue; }
                float nextShare = i + 2 < pts.Count ? 0.5f : 0.9f;
                float t = Math.Min(Bend * MathF.Tan(MathF.Acos(cos) * 0.5f), Math.Min(0.95f * la - used, nextShare * lc));
                t = Math.Max(t, 0f);
                Vector3 t1 = b - d1 * t, t2 = b + d2 * t;
                const int n = 14;
                for (int k = 0; k <= n; k++)
                {
                    float s = k / (float)n;
                    o.Add((1 - s) * (1 - s) * t1 + 2 * s * (1 - s) * b + s * s * t2);
                }
                used = t;
            }
            o.Add(pts[pts.Count - 1]);

            // Sag: a long level span dips in the middle (zero slope at both ends, so it meets the arcs smoothly).
            var s2 = new List<Vector3> { o[0] };
            for (int i = 0; i + 1 < o.Count; i++)
            {
                Vector3 a = o[i], b = o[i + 1];
                float len = Vector3.Distance(a, b);
                if (len > 0.12f && Math.Abs(b.Y - a.Y) < 1e-4f)
                {
                    float sag = Math.Min(Sag, len * 0.03f);
                    const int n = 16;
                    for (int k = 1; k <= n; k++)
                    {
                        float s = k / (float)n, w = MathF.Sin(MathF.PI * s);
                        s2.Add(Vector3.Lerp(a, b, s) - Vector3.UnitY * sag * w * w);
                    }
                }
                else s2.Add(b);
            }
            return s2;
        }

        /// <summary>The stretch of a path from distance d0 to d1 along it.</summary>
        private static List<Vector3> Part(List<Vector3> path, float d0, float d1)
        {
            var o = new List<Vector3>();
            float at = 0f;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                float l = Vector3.Distance(path[i], path[i + 1]);
                if (l < 1e-7f) continue;
                float s0 = Math.Max(d0, at), s1 = Math.Min(d1, at + l);
                if (s1 > s0)
                {
                    var p0 = Vector3.Lerp(path[i], path[i + 1], (s0 - at) / l);
                    if (o.Count == 0 || Vector3.Distance(o[o.Count - 1], p0) > 1e-6f) o.Add(p0);
                    o.Add(Vector3.Lerp(path[i], path[i + 1], (s1 - at) / l));
                }
                at += l;
                if (at >= d1) break;
            }
            return o;
        }

        /// <summary>A tube swept along a path (rotation-minimising frames), both ends capped.</summary>
        internal static void Sweep(Mesh m, List<Vector3> path, float r, int n = 14)
        {
            var pts = new List<Vector3>();
            foreach (var p in path) if (pts.Count == 0 || Vector3.Distance(pts[pts.Count - 1], p) > 1e-6f) pts.Add(p);
            if (pts.Count < 2) return;
            var tan = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[Math.Max(0, i - 1)]; var b = pts[Math.Min(pts.Count - 1, i + 1)];
                tan[i] = Vector3.Normalize(b - a);
            }
            var u = Vector3.Normalize(Vector3.Cross(tan[0], Math.Abs(tan[0].Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            Vector3[] prev = null;
            for (int i = 0; i < pts.Count; i++)
            {
                u = Vector3.Normalize(u - tan[i] * Vector3.Dot(u, tan[i]));
                var w = Vector3.Cross(tan[i], u);
                var ring = new Vector3[n];
                for (int k = 0; k < n; k++)
                {
                    float t = 2f * MathF.PI * k / n;
                    ring[k] = u * MathF.Cos(t) + w * MathF.Sin(t);
                }
                if (prev != null)
                    for (int k = 0; k < n; k++)
                    {
                        int k1 = (k + 1) % n;
                        Vector3 n0 = prev[k], n1 = prev[k1], n2 = ring[k1], n3 = ring[k];
                        m.Quad(pts[i - 1] + n0 * r, pts[i - 1] + n1 * r, pts[i] + n2 * r, pts[i] + n3 * r, n0, n1, n2, n3, Vector3.Normalize(n0 + n1 + n2 + n3));
                    }
                if (i == 0 || i == pts.Count - 1)
                {
                    var cap = i == 0 ? -tan[0] : tan[i];
                    for (int k = 0; k < n; k++) m.Tri(pts[i], pts[i] + ring[k] * r, pts[i] + ring[(k + 1) % n] * r, cap, cap, cap, cap);
                }
                prev = ring;
            }
        }

        /// <summary>A straight tube (r0 at a to r1 at b), ends capped; n sides (6 = hex).</summary>
        internal static void Tube(Mesh m, Vector3 a, Vector3 b, float r0, int n, float r1 = -1f)
        {
            if (r1 < 0f) r1 = r0;
            var axis = Vector3.Normalize(b - a);
            var u = Vector3.Normalize(Vector3.Cross(axis, Math.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var w = Vector3.Cross(axis, u);
            float slope = (r0 - r1) / Vector3.Distance(a, b);
            for (int i = 0; i < n; i++)
            {
                float t0 = 2f * MathF.PI * i / n, t1 = 2f * MathF.PI * (i + 1) / n;
                var d0 = u * MathF.Cos(t0) + w * MathF.Sin(t0);
                var d1 = u * MathF.Cos(t1) + w * MathF.Sin(t1);
                Vector3 n0 = Vector3.Normalize(d0 + axis * slope), n1 = Vector3.Normalize(d1 + axis * slope);
                if (n <= 8) { n0 = n1 = Vector3.Normalize(d0 + d1); }
                m.Quad(a + d0 * r0, a + d1 * r0, b + d1 * r1, b + d0 * r1, n0, n1, n1, n0, Vector3.Normalize(d0 + d1));
                m.Tri(a, a + d0 * r0, a + d1 * r0, -axis, -axis, -axis, -axis);
                m.Tri(b, b + d0 * r1, b + d1 * r1, axis, axis, axis, axis);
            }
        }

        /// <summary>A box from a to b (its long axis), `width` across along side, `height` along y.</summary>
        private static void BoxAlong(Mesh m, Vector3 a, Vector3 b, Vector3 side, float width, float height)
        {
            var lo = Vector3.Min(a, b) - Vector3.Abs(side) * width * 0.5f - Vector3.UnitY * height * 0.5f;
            var hi = Vector3.Max(a, b) + Vector3.Abs(side) * width * 0.5f + Vector3.UnitY * height * 0.5f;
            Box(m, lo, hi);
        }

        /// <summary>P-clips along an upright run, each a band round the lead and a strap to the corner-post plate at
        /// `plane` (a z), towards `toward`.</summary>
        private static void Clips(Mesh m, Vector3 a, Vector3 b, Vector3 toward, float plane)
        {
            float len = Vector3.Distance(a, b);
            int count = Math.Max(1, (int)(len / 0.13f));
            m.Current = Steel;
            for (int i = 1; i <= count; i++)
            {
                var c = Vector3.Lerp(a, b, i / (count + 1f));
                Tube(m, c - Vector3.UnitY * 0.005f, c + Vector3.UnitY * 0.005f, CableR + 0.0014f, 14);
                float z0 = c.Z + toward.Z * (CableR + 0.0005f);
                Box(m, new Vector3(c.X - 0.0012f, c.Y - 0.005f, Math.Min(z0, plane)), new Vector3(c.X + 0.0012f, c.Y + 0.005f, Math.Max(z0, plane)));
                // The screw into the plate.
                float zs = plane - toward.Z * 0.0015f;
                Tube(m, new Vector3(c.X, c.Y, zs), new Vector3(c.X, c.Y, zs - toward.Z * 0.003f), 0.0035f, 12);
            }
            m.Current = Black;
        }

        /// <summary>The junction box: a black body under a lid with a lip and four screws, a plate on its face, and two
        /// mounting bolts through the corner post.</summary>
        private static void JunctionBox(Mesh m, Vector3 lo, Vector3 hi)
        {
            const float lip = 0.002f, lidH = 0.008f;
            m.Current = Black;
            Box(m, lo, new Vector3(hi.X, hi.Y - lidH, hi.Z));
            Box(m, new Vector3(lo.X - lip, hi.Y - lidH, lo.Z - lip), new Vector3(hi.X + lip, hi.Y, hi.Z + lip));
            m.Current = Steel;
            foreach (float fx in new[] { 0.22f, 0.78f })
                foreach (float fz in new[] { 0.15f, 0.85f })
                {
                    var c = new Vector2(lo.X + (hi.X - lo.X) * fx, lo.Z + (hi.Z - lo.Z) * fz);
                    YCylinder(m, c, 0.0035f, 0.0035f, hi.Y, hi.Y + 0.0015f);
                    YDisc(m, c, 0f, 0.0035f, hi.Y + 0.0015f);
                }
            // Plate on the +x face.
            m.Current = Aluminium;
            float ym = (lo.Y + hi.Y - lidH) * 0.5f, zm = (lo.Z + hi.Z) * 0.5f;
            Box(m, new Vector3(hi.X, ym - 0.011f, zm - 0.022f), new Vector3(hi.X + 0.0012f, ym + 0.011f, zm + 0.022f));
            // Mounting bolt heads on the inside of the box's -x wall, through the post plate.
            m.Current = Steel;
            foreach (float fz in new[] { 0.25f, 0.75f })
            {
                var c = new Vector3(lo.X, ym, lo.Z + (hi.Z - lo.Z) * fz);
                Tube(m, c - Vector3.UnitX * 0.0035f, c - Vector3.UnitX * 0.0005f, 0.004f, 6);
            }
        }

        /// <summary>The stack's aluminium frame: four corner posts of angle section, top rails holding the lid down, rails
        /// along both sides at mid height, and on them a lipped tray the upper battery stands in (short of the ends, so the
        /// cables pass it).</summary>
        private static void Frame(Mesh m, float hx, float hz, float height)
        {
            m.Current = Aluminium;
            var levels = new[] { CellY, height };
            foreach (float top in levels)
            {
                bool mid = top < height - 1e-4f;
                float y = top - T;
                foreach (float sz in new[] { -1f, 1f })
                {
                    Box(m, new Vector3(-hx, y, sz > 0 ? hz - F : -hz), new Vector3(hx, top, sz > 0 ? hz : -hz + F));
                    Box(m, new Vector3(-hx, top - F, sz > 0 ? hz - T : -hz), new Vector3(hx, top - T, sz > 0 ? hz : -hz + T));
                }
                if (mid)
                {
                    // The tray: a sheet across the rails, a lip round it, and two stiffening ribs underneath.
                    const float tx = W * 0.5f + LidOver + 0.003f, lipH = 0.016f, lipT = 0.002f;
                    float tz = hz - T;
                    Box(m, new Vector3(-tx, y, -tz), new Vector3(tx, top, tz));
                    foreach (float sx in new[] { -1f, 1f })
                        Box(m, new Vector3(sx > 0 ? tx - lipT : -tx, top, -tz), new Vector3(sx > 0 ? tx : -tx + lipT, top + lipH, tz));
                    foreach (float sz in new[] { -1f, 1f })
                        Box(m, new Vector3(-tx, top, sz > 0 ? hz - F - lipT : -hz + F), new Vector3(tx, top + lipH, sz > 0 ? hz - F : -hz + F + lipT));
                    foreach (float x in new[] { -W * 0.25f, W * 0.25f })
                        Box(m, new Vector3(x - 0.004f, y - 0.012f, -tz + F), new Vector3(x + 0.004f, y, tz - F));
                    continue;
                }
                foreach (float sx in new[] { -1f, 1f })
                    Box(m, new Vector3(sx > 0 ? hx - F : -hx, y, -hz + F), new Vector3(sx > 0 ? hx : -hx + F, top, hz - F));
            }
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    float x0 = sx > 0 ? hx - F : -hx, x1 = sx > 0 ? hx : -hx + F, z0 = sz > 0 ? hz - F : -hz, z1 = sz > 0 ? hz : -hz + F;
                    float xt0 = sx > 0 ? hx - T : -hx, xt1 = sx > 0 ? hx : -hx + T, zt0 = sz > 0 ? hz - T : -hz, zt1 = sz > 0 ? hz : -hz + T;
                    Box(m, new Vector3(xt0, 0f, z0), new Vector3(xt1, height - T, z1));
                    Box(m, new Vector3(x0, 0f, zt0), new Vector3(x1, height - T, zt1));
                }
        }

        private static void Battery(Mesh m, float floor)
        {
            m.Current = Plastic;
            float bottom = floor, lidY = floor + CaseH, top = lidY + LidH;

            // Case and lid.
            var body = Rounded(W, D, Corner);
            var lid = Rounded(W + 2f * LidOver, D + 2f * LidOver, Corner + LidOver);
            Walls(m, body, bottom, lidY);
            Cap(m, body, bottom, false);
            Walls(m, lid, lidY, top);
            Ring(m, lid, body, lidY);   // the lid's underside round the case
            Cap(m, lid, top, true);

            // Raised ribs: upright ones along both long sides, a band round the case under the lid, and a pair
            // either side of each handle.
            float bandY = lidY - BandDrop;
            for (int i = 0; i < Ribs; i++)
            {
                float x = (i - (Ribs - 1) * 0.5f) * RibPitch;
                foreach (float sz in new[] { -1f, 1f })
                {
                    float z0 = sz * D * 0.5f, z1 = sz * (D * 0.5f + Rib);
                    Box(m, new Vector3(x - RibW * 0.5f, bottom + RibFoot, Math.Min(z0, z1)), new Vector3(x + RibW * 0.5f, bandY - RibW, Math.Max(z0, z1)));
                }
            }
            foreach (float sz in new[] { -1f, 1f })
            {
                float z0 = sz * D * 0.5f, z1 = sz * (D * 0.5f + Rib);
                Box(m, new Vector3(-W * 0.5f + Corner, bandY - RibW, Math.Min(z0, z1)), new Vector3(W * 0.5f - Corner, bandY, Math.Max(z0, z1)));
            }
            foreach (float sx in new[] { -1f, 1f })
            {
                float x0 = sx * W * 0.5f, x1 = sx * (W * 0.5f + Rib);
                Box(m, new Vector3(Math.Min(x0, x1), bandY - RibW, -D * 0.5f + Corner), new Vector3(Math.Max(x0, x1), bandY, D * 0.5f - Corner));
                foreach (float sz in new[] { -1f, 1f })
                {
                    float z = sz * (HandleHalf + 0.03f);
                    Box(m, new Vector3(Math.Min(x0, x1), bottom + RibFoot, z - RibW * 0.5f), new Vector3(Math.Max(x0, x1), bandY - RibW, z + RibW * 0.5f));
                }
            }

            // Terminals: a boss on the lid, then a lead post.
            foreach (float sx in new[] { -1f, 1f })
            {
                var c = new Vector2(sx * TerminalX, 0f);
                m.Current = Plastic;
                YCylinder(m, c, BossR, BossR, top, top + BossH);
                YDisc(m, c, PostR0, BossR, top + BossH);
                m.Current = Steel;
                YCylinder(m, c, PostR0, PostR1, top + BossH, top + BossH + PostH);
                YDisc(m, c, 0f, PostR1, top + BossH + PostH);
            }

            // Vent caps in a row between the terminals.
            m.Current = Plastic;
            for (int i = 0; i < Vents; i++)
            {
                var c = new Vector2((i - (Vents - 1) * 0.5f) * VentPitch, 0f);
                YCylinder(m, c, VentR, VentR, top, top + VentH);
                YDisc(m, c, 0f, VentR, top + VentH);
            }

            // Carry handles: a bar along z on two blocks standing off each end.
            m.Current = Black;
            float hy = floor + HandleY;
            foreach (float sx in new[] { -1f, 1f })
            {
                float wall = sx * W * 0.5f, bar = sx * (W * 0.5f + HandleOut);
                StereoModel.ZCylinder(m, new Vector2(bar, hy), HandleR, -HandleHalf - HandleR, HandleHalf + HandleR);
                foreach (float sz in new[] { -1f, 1f })
                {
                    float z = sz * HandleHalf;
                    Box(m, new Vector3(Math.Min(wall, bar), hy - 0.012f, z - 0.008f), new Vector3(Math.Max(wall, bar), hy + 0.012f, z + 0.008f));
                }
                foreach (float sz in new[] { -1f, 1f }) // bar ends
                {
                    float z = sz * (HandleHalf + HandleR);
                    for (int i = 0; i < Segments; i++)
                    {
                        float t0 = 2f * MathF.PI * i / Segments, t1 = 2f * MathF.PI * (i + 1) / Segments;
                        var o = new Vector3(bar, hy, z);
                        var n = new Vector3(0f, 0f, sz);
                        m.Tri(o, o + new Vector3(MathF.Cos(t0), MathF.Sin(t0), 0f) * HandleR, o + new Vector3(MathF.Cos(t1), MathF.Sin(t1), 0f) * HandleR, n, n, n, n);
                    }
                }
            }
        }

        /// <summary>A rectangle in (x, z) with rounded corners, anticlockwise seen from above, with outward normals.</summary>
        private static List<(Vector2 P, Vector2 N)> Rounded(float w, float d, float r)
        {
            var list = new List<(Vector2, Vector2)>();
            float hx = w * 0.5f - r, hz = d * 0.5f - r;
            var centres = new[] { new Vector2(hx, hz), new Vector2(-hx, hz), new Vector2(-hx, -hz), new Vector2(hx, -hz) };
            for (int k = 0; k < 4; k++)
                for (int i = 0; i <= CornerSteps; i++)
                {
                    float t = MathF.PI * 0.5f * k + MathF.PI * 0.5f * i / CornerSteps;
                    var n = new Vector2(MathF.Cos(t), MathF.Sin(t));
                    list.Add((centres[k] + n * r, n));
                }
            return list;
        }

        private static Vector3 At(Vector2 p, float y) => new(p.X, y, p.Y);

        private static void Walls(Mesh m, List<(Vector2 P, Vector2 N)> o, float y0, float y1)
        {
            for (int i = 0; i < o.Count; i++)
            {
                var a = o[i]; var b = o[(i + 1) % o.Count];
                if (Vector2.DistanceSquared(a.P, b.P) < 1e-12f) continue;
                Vector3 na = new(a.N.X, 0f, a.N.Y), nb = new(b.N.X, 0f, b.N.Y);
                m.Quad(At(a.P, y0), At(b.P, y0), At(b.P, y1), At(a.P, y1), na, nb, nb, na, Vector3.Normalize(na + nb));
            }
        }

        private static void Cap(Mesh m, List<(Vector2 P, Vector2 N)> o, float y, bool up)
        {
            var n = up ? Vector3.UnitY : -Vector3.UnitY;
            for (int i = 0; i < o.Count; i++)
                m.Tri(new Vector3(0f, y, 0f), At(o[i].P, y), At(o[(i + 1) % o.Count].P, y), n, n, n, n);
        }

        /// <summary>The flat ring between two outlines with matching vertices, facing down.</summary>
        private static void Ring(Mesh m, List<(Vector2 P, Vector2 N)> outer, List<(Vector2 P, Vector2 N)> inner, float y)
        {
            var n = -Vector3.UnitY;
            for (int i = 0; i < outer.Count; i++)
            {
                int j = (i + 1) % outer.Count;
                m.Flat(At(inner[i].P, y), At(outer[i].P, y), At(outer[j].P, y), At(inner[j].P, y), n);
            }
        }

        /// <summary>A vertical cylinder (or cone) round (c.X, c.Y) in (x, z), from y0 (radius r0) to y1 (radius r1).</summary>
        internal static void YCylinder(Mesh m, Vector2 c, float r0, float r1, float y0, float y1, int segs = Segments)
        {
            float slope = (r0 - r1) / (y1 - y0);
            for (int i = 0; i < segs; i++)
            {
                float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                Vector3 d0 = new(MathF.Cos(t0), 0f, MathF.Sin(t0)), d1 = new(MathF.Cos(t1), 0f, MathF.Sin(t1)), o = new(c.X, 0f, c.Y);
                Vector3 n0 = Vector3.Normalize(d0 + Vector3.UnitY * slope), n1 = Vector3.Normalize(d1 + Vector3.UnitY * slope);
                m.Quad(o + d0 * r0 + Vector3.UnitY * y0, o + d1 * r0 + Vector3.UnitY * y0, o + d1 * r1 + Vector3.UnitY * y1, o + d0 * r1 + Vector3.UnitY * y1,
                       n0, n1, n1, n0, Vector3.Normalize(n0 + n1));
            }
        }

        /// <summary>A flat ring (a disc when r0 = 0) facing up at y.</summary>
        internal static void YDisc(Mesh m, Vector2 c, float r0, float r1, float y, int segs = Segments)
        {
            var n = Vector3.UnitY;
            for (int i = 0; i < segs; i++)
            {
                float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                Vector3 d0 = new(MathF.Cos(t0), 0f, MathF.Sin(t0)), d1 = new(MathF.Cos(t1), 0f, MathF.Sin(t1)), o = new(c.X, y, c.Y);
                if (r0 <= 0f) m.Tri(o, o + d0 * r1, o + d1 * r1, n, n, n, n);
                else m.Flat(o + d0 * r0, o + d0 * r1, o + d1 * r1, o + d1 * r0, n);
            }
        }

        internal static void Box(Mesh m, Vector3 lo, Vector3 hi)
        {
            Vector3 P(float x, float y, float z) => new(x, y, z);
            m.Flat(P(lo.X, hi.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(hi.X, hi.Y, hi.Z), P(lo.X, hi.Y, hi.Z), Vector3.UnitY);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(hi.X, lo.Y, lo.Z), P(hi.X, lo.Y, hi.Z), P(lo.X, lo.Y, hi.Z), -Vector3.UnitY);
            m.Flat(P(lo.X, lo.Y, hi.Z), P(hi.X, lo.Y, hi.Z), P(hi.X, hi.Y, hi.Z), P(lo.X, hi.Y, hi.Z), Vector3.UnitZ);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(hi.X, lo.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(lo.X, hi.Y, lo.Z), -Vector3.UnitZ);
            m.Flat(P(hi.X, lo.Y, lo.Z), P(hi.X, hi.Y, lo.Z), P(hi.X, hi.Y, hi.Z), P(hi.X, lo.Y, hi.Z), Vector3.UnitX);
            m.Flat(P(lo.X, lo.Y, lo.Z), P(lo.X, hi.Y, lo.Z), P(lo.X, hi.Y, hi.Z), P(lo.X, lo.Y, hi.Z), -Vector3.UnitX);
        }
    }
}
