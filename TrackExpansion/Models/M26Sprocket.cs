using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// M26 drive sprocket (design\m26-pershing.md). Sizes from the manual diagram (photo 07), details from the model
    /// (photo 08) (user, 2026-12-19: the model's details are right, its sizes are not; the diagram the reverse).
    /// Tooth ring: M46 style (photo 03, user 2026-12-19): narrow round-tipped teeth, wide U gaps, a bolt at each
    /// tooth and a lightening cut between each pair of bolts.
    /// Metres, axle on X, +x the outer face.
    ///
    /// Two toothed rings (the sprocket plates proper), 13 teeth each, for the T80E1's 6 in pitch: pitch circle 636.9 mm.
    /// Each is a separate plate bolted flat to a flange on the drum; its lightening cuts show the flange (user photo,
    /// 2026-12-19). The rings sit at the
    /// track's outer edges, where the teeth meet the end connectors. Each ring: a flat plate, 13 evenly spaced
    /// teeth with round-bottomed gaps and straight flanks, a round lightening hole under every gap and a bolt under
    /// every tooth. Between the rings: a hollow barrel with six windows behind the outer ring, a bolted disc, the
    /// drum with its double flange, and the inner flange.
    /// </summary>
    internal static partial class M26
    {
        private const int Teeth = 13;
        private const float PitchR = 0.3184f;   // 152.4 / (2 sin(180/13)) mm
        private const float TipR = 0.362f;      // tooth tips
        private const float RootRad = 0.040f;   // gap bottom radius: wide U gaps, M46 style (photo 03)
        private const float Flank = 24f;        // flank angle from the gap centre line, degrees: tapered teeth
        private const float TipFillet = 0.050f; // rounds the tooth tip
        private const float RingIn = 0.200f;    // ring bore
        private const float BoltAt = 0.222f;    // plate bolts, one under each tooth, close to the bore so they catch the flange
        // Lightening holes: round, under each gap, between the bolts (a slot of zero length is a circle).
        private const float HoleAt = 0.245f, SlotHalfLen = 0f, SlotHalfW = 0.019f, HoleBandIn = 0.214f, HoleBandOut = 0.274f;
        private const float FlangeR = 0.240f;   // flange behind each plate: the plate sits on it
        private const float UHalfW = 0.018f, UEnd = 0.246f; // U cuts: half width; centre of the round end (top at 0.264)
        private const float RingT = 0.025f;     // ring plate thickness
        private const float RingOut0 = 0.243f, RingOut1 = 0.268f; // outer ring faces; the inner ring is its mirror
        private const float Chamfer = 0.0025f;

        internal static readonly Gear.Spec SprocketSpec = new() { Name = "M26 drive sprocket", Diameter = 2f * TipR, Width = 0.568f, Symmetry = 1, Toothed = true };

        // Tooth gaps: cut with circular marks only, several overlapping into an odd lobed shape (user photo,
        // 2026-12-19): a deep round bottom for the connector, a pair of side lobes above it, a pair of mouth lobes
        // at the tips. (centre radius, sideways offset at that radius, circle radius), metres.
        private static readonly (double r, double off, double rad)[] GapMarks =
        {
            (PitchR, 0.0, 0.030),
            (PitchR + 0.022, 0.034, 0.022),
            (TipR + 0.006, 0.050, 0.022),
        };

        /// <summary>The plate's outer edge: radius at angle a, the tip circle less the gap marks. Gaps centred on
        /// multiples of 360/13 degrees; every mark is mirrored across its gap's centre line.</summary>
        internal static double SprocketOutline(double a)
        {
            double s = 2.0 * Math.PI / Teeth;
            double t = Math.IEEERemainder(a, s);
            double entry = TipR;
            foreach (var (r, off, rad) in GapMarks)
                foreach (double side in off == 0.0 ? new[] { 0.0 } : new[] { -1.0, 1.0 })
                {
                    double ac = side * off / r;            // the mark's centre angle
                    double q = r * Math.Sin(t - ac);
                    if (Math.Abs(q) > rad) continue;
                    double e = r * Math.Cos(t - ac) - Math.Sqrt(rad * rad - q * q);
                    if (e < entry) entry = e;
                }
            return entry;
        }

        internal static Gear.Mesh Sprocket() => Sprocket(156, 64, false);

        /// <summary>The sprocket design. `seg`: lathe segments (a multiple of 13 and 6; 156 at full detail). `k`: samples
        /// along each tooth sector's outline. `light`: the low-triangle build for far LODs (no washers or stud ends,
        /// coarser cuts).</summary>
        internal static Gear.Mesh Sprocket(int seg, int k, bool light)
        {
            var m = new Gear.Mesh();
            int Seg = seg; // lathe parts: a multiple of 13 and 6
            float wh = light ? 0f : 1f; // washers and stud ends: none in the light build
            m.Current = Paint;
            Ring(m, RingOut0, RingOut1, k, light);
            Ring(m, -RingOut1, -RingOut0, k, light);

            // Body, inner end to outer end (outward-facing walk; repeat a point for a hard edge).
            Gear.Lathe(m, new List<Vector2>
            {
                // Inner flange: the inner plate sits on its face; the flange shows inside the plate's bore and cuts.
                new(-RingOut0, 0f), new(-RingOut0, FlangeR - 0.003f), new(-RingOut0 + 0.003f, FlangeR),
                new(-0.228f, FlangeR), new(-0.228f, 0.200f),      // flange edge, back face
                new(-0.030f, 0.200f),                             // the drum
                new(-0.030f, 0.245f), new(-0.018f, 0.245f), new(-0.018f, 0.214f), // double flange: first disc
                new(-0.006f, 0.214f),                             // the gap between the discs
                new(-0.006f, 0.245f), new(0.006f, 0.245f), new(0.006f, 0.200f), // second disc
                new(0.130f, 0.200f),                              // the drum
                new(0.130f, 0.262f), new(0.145f, 0.262f), new(0.145f, 0.185f), // the bolted disc: back, edge, face
            }, Seg);
            // The barrel behind the outer ring: a thin wall with six windows. Solid bands at both ends.
            const float B0 = 0.145f, W0 = 0.160f, W1 = 0.228f, B1 = RingOut0, BOut = 0.185f, BIn = 0.170f;
            Gear.Lathe(m, new List<Vector2> { new(B0, BOut), new(W0, BOut), new(W0, BIn), new(B0 + 0.004f, BIn) }, Seg);
            // Outer flange: the outer plate sits on its face, bolted through near the plate's bore; the flange
            // shows inside the bore and the cuts (user, 2026-12-19).
            Gear.Lathe(m, new List<Vector2>
            {
                new(W1, BOut), new(W1, FlangeR - 0.003f), new(W1 + 0.003f, FlangeR), new(B1, FlangeR),
                new(B1, BIn + 0.010f), new(B1, BIn + 0.010f), new(B1 - 0.010f, BIn), new(B1 - 0.010f, BIn), new(W1, BIn), // hard-edged bevel into the bore
            }, Seg);
            // Spokes between the windows: 6 x (Seg/12) segments of wall, windows the other half.
            int per = Seg / 6, spoke = per / 2;
            Gear.Pattern(m, 6, one =>
            {
                int f = -spoke / 2, t = spoke - spoke / 2;
                Gear.Lathe(one, new List<Vector2> { new(W0, BOut), new(W1, BOut) }, Seg, from: Seg + f, to: Seg + t);
                Gear.Lathe(one, new List<Vector2> { new(W1, BIn), new(W0, BIn) }, Seg, from: Seg + f, to: Seg + t);
                // The spoke's two sides (window edges).
                foreach (int side in new[] { f, t })
                {
                    double a = Gear.Angle(side, Seg);
                    Vector3 p00 = Gear.At(W0, BIn, a), p01 = Gear.At(W0, BOut, a), p11 = Gear.At(W1, BOut, a), p10 = Gear.At(W1, BIn, a);
                    var tangent = new Vector3(0f, -(float)Math.Sin(a), (float)Math.Cos(a));
                    Quad(one, p00, p01, p11, p10, side == f ? -tangent : tangent);
                }
            });
            // The end wall inside the barrel, with the axle nut and its bolt circle.
            Gear.Lathe(m, new List<Vector2> { new(B0 + 0.004f, BIn), new(B0 + 0.004f, 0f) }, Seg);
            Gear.Bolt(m, new Vector3(B0 + 0.004f, 0f, 0f), across: 0.085f, headH: 0.030f, washerR: 0.062f, washerH: 0.006f, studR: 0.020f, studH: 0.012f * wh);
            Gear.BoltCircle(m, 12, 0.118f, B0 + 0.004f, across: 0.022f, headH: 0.013f, washerR: 0.015f, washerH: 0.002f * wh, studR: 0.006f, studH: 0.006f * wh);

            // Bolts: through each ring under every tooth (heads out on the outer ring, nuts out on the inner ring),
            // and on the bolted disc.
            double half = Math.PI / Teeth;
            Gear.BoltCircle(m, Teeth, BoltAt, RingOut1, across: 0.022f, headH: 0.013f, washerR: 0.016f, washerH: 0.003f * wh, phase: half);
            Gear.BoltCircle(m, Teeth, BoltAt, -RingOut1, across: 0.022f, headH: 0.013f, washerR: 0.016f, washerH: 0.003f * wh, facing: -1, phase: half,
                            studR: 0.0065f, studH: 0.0f);
            // Nuts on the flanges' back faces.
            Gear.BoltCircle(m, Teeth, BoltAt, W1, across: 0.022f, headH: 0.014f, washerR: 0f, washerH: 0f, facing: -1, phase: half, studR: 0.0065f, studH: 0.006f * wh);
            Gear.BoltCircle(m, Teeth, BoltAt, -0.228f, across: 0.022f, headH: 0.014f, washerR: 0f, washerH: 0f, phase: half, studR: 0.0065f, studH: 0.006f * wh);
            Gear.BoltCircle(m, Teeth, 0.232f, 0.145f, across: 0.022f, headH: 0.013f, washerR: 0.015f, washerH: 0.002f * wh, studR: 0.006f, studH: 0.006f * wh, phase: half);
            return m;
        }
        /// <summary>Where a ray from the slot centre c, in direction u ((radial, along), plate plane), leaves the
        /// slot: a radial stadium, half-length SlotHalfLen between the end centres, half-width SlotHalfW.</summary>
        private static Vector2 SlotEdge(Vector2 c, Vector2 u)
        {
            float Sdf(float t)
            {
                var p = c + u * t;
                float k = Math.Clamp(p.X - HoleAt, -SlotHalfLen, SlotHalfLen);
                return Vector2.Distance(p, new Vector2(HoleAt + k, 0f)) - SlotHalfW;
            }
            float lo = 0f, hi = SlotHalfLen + SlotHalfW + 0.001f;
            for (int i = 0; i < 40; i++) { float mid = (lo + hi) / 2f; if (Sdf(mid) < 0f) lo = mid; else hi = mid; }
            return c + u * ((lo + hi) / 2f);
        }


        /// <summary>One toothed ring between faces x0 and x1: 13 identical sectors, each centred on a gap, with the
        /// U-shaped cut under the gap, open at the bore.</summary>
        private static void Ring(Gear.Mesh m, float x0, float x1, int K, bool light)
        {
            // K: samples along each sector's arcs (64 at full detail: the gap marks meet in sharp corners)
            const int L = 6;   // samples along the hole patch's side edges
            double S = 2.0 * Math.PI / Teeth;
            Gear.Pattern(m, Teeth, one =>
            {
                var ang = new double[K + 1];
                for (int i = 0; i <= K; i++) ang[i] = -S / 2 + S * i / K;
                Vector3 P(float x, double r, double a) => Gear.At(x, (float)r, a);
                var px = Vector3.UnitX;
                void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 n) =>
                    one.Tri(a, b, c, n, n, n, new Vector2(a.Z, a.Y), new Vector2(b.Z, b.Y), new Vector2(c.Z, c.Y), n);
                void Q(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector3 o, float v0, float v1, float u0, float u1)
                {
                    one.Tri(a, b, c, na, nb, nc, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), o);
                    one.Tri(a, c, d, na, nc, nd, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u0, v1), o);
                }
                // In-plane outward normal of the outline.
                Vector3 EdgeN(double a)
                {
                    const double e = 1e-4;
                    Vector3 q0 = P(0f, SprocketOutline(a - e), a - e), q1 = P(0f, SprocketOutline(a + e), a + e);
                    var tng = q1 - q0;
                    var n = Vector3.Normalize(new Vector3(0f, tng.Z, -tng.Y));
                    return Vector3.Dot(n, P(0f, 1f, a)) < 0f ? -n : n;
                }
                for (int i = 0; i < K; i++)
                {
                    double a = ang[i], b = ang[i + 1];
                    double oa = SprocketOutline(a), ob = SprocketOutline(b);
                    float ua = (float)(a * oa), ub = (float)(b * ob);
                    Vector3 na = EdgeN(a), nb = EdgeN(b);
                    foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                    {
                        // Chamfer from the face out to the edge band.
                        var fn = px * s;
                        float xe = x - s * Chamfer;
                        Vector3 ca = Vector3.Normalize(na + fn), cb = Vector3.Normalize(nb + fn);
                        Q(P(x, oa - Chamfer, a), P(x, ob - Chamfer, b), P(xe, ob, b), P(xe, oa, a), ca, cb, cb, ca, Vector3.Normalize(ca + cb), 0f, Chamfer, ua, ub);
                    }
                    // The edge band (the tooth faces the track meets).
                    Q(P(x0 + Chamfer, oa, a), P(x0 + Chamfer, ob, b), P(x1 - Chamfer, ob, b), P(x1 - Chamfer, oa, a), na, nb, nb, na, Vector3.Normalize(na + nb), 0f, x1 - x0, ua, ub);
                }

                // The U cut under the gap: open at the bore, straight sides, a round end (user, 2026-12-19).
                int BoreN = light ? 3 : 8, SideN = light ? 2 : 4, EndN = light ? 4 : 10;
                double aw = Math.Asin(UHalfW / RingIn);
                float yBore = (float)(RingIn * Math.Cos(aw));
                var u = new List<(Vector2 p, Vector2 n)>(); // the cut's edge, from the -z side round to the +z side, with wall normals into the cut
                for (int j = 0; j <= SideN; j++) u.Add((new Vector2(yBore + (UEnd - yBore) * j / SideN, -UHalfW), new Vector2(0f, 1f)));
                for (int j = 1; j < EndN; j++)
                {
                    double t = -Math.PI / 2 + Math.PI * j / EndN;
                    var d = new Vector2((float)Math.Cos(t), (float)Math.Sin(t));
                    u.Add((new Vector2(UEnd, 0f) + d * UHalfW, -d));
                }
                for (int j = SideN; j >= 0; j--) u.Add((new Vector2(yBore + (UEnd - yBore) * j / SideN, UHalfW), new Vector2(0f, -1f)));

                // Face outline of one sector: bore to the cut, round the cut, bore on, out the sector edge, back
                // along the tooth outline, in the other sector edge.
                Vector2 Pt(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                var poly = new List<Vector2>();
                var boreL = new List<double>(); var boreR = new List<double>();
                for (int j = 0; j <= BoreN; j++) { boreL.Add(-S / 2 + (S / 2 - aw) * j / BoreN); boreR.Add(aw + (S / 2 - aw) * j / BoreN); }
                foreach (var a in boreL.Take(BoreN)) poly.Add(Pt(RingIn, a));
                foreach (var (p, _) in u) poly.Add(p);
                foreach (var a in boreR.Skip(1)) poly.Add(Pt(RingIn, a));
                for (int i = K - 1; i >= 1; i--) poly.Add(Pt(SprocketOutline(ang[i]) - Chamfer, ang[i]));
                poly.Insert(poly.Count - (K - 1), Pt(SprocketOutline(S / 2) - Chamfer, S / 2));
                poly.Add(Pt(SprocketOutline(-S / 2) - Chamfer, -S / 2));
                Vector3 V(float x, Vector2 p) => new(x, p.X, p.Y);
                var tris = Gear.EarClip(poly);
                foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                    foreach (var (ta, tb, tc) in tris) Face(V(x, ta), V(x, tb), V(x, tc), px * s);
                // The bore either side of the cut.
                foreach (var side in new[] { boreL, boreR })
                    for (int j = 0; j < BoreN; j++)
                    {
                        double a = side[j], b = side[j + 1];
                        Vector3 ia = -P(0f, 1f, a), ib = -P(0f, 1f, b);
                        Q(P(x0, RingIn, a), P(x0, RingIn, b), P(x1, RingIn, b), P(x1, RingIn, a), ia, ib, ib, ia, Vector3.Normalize(ia + ib), 0f, x1 - x0, (float)(a * RingIn), (float)(b * RingIn));
                    }
                // The cut's wall.
                for (int j = 0; j + 1 < u.Count; j++)
                {
                    var (p0, n0) = u[j]; var (p1, n1) = u[j + 1];
                    Vector3 N0 = V(0f, n0), N1 = V(0f, n1);
                    if (j == SideN - 1 || j == u.Count - SideN - 1) { } // tangent joins: shared normals are already equal
                    Q(V(x0, p0), V(x0, p1), V(x1, p1), V(x1, p0), N0, N1, N1, N0, Vector3.Normalize(N0 + N1), 0f, x1 - x0, 0f, 0f);
                }
            });
        }
    }
}
