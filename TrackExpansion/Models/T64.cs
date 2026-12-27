using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T-64 running gear (design\t64.md). Metres, axle on X, +x is the wheel's outer face. No published sizes: every
    /// size is an estimate from the reference photos (design\reference\t64), to be corrected on review.
    /// </summary>
    internal static partial class T64
    {
        // Sub numbers shared by every running-gear model: 0 painted metal, 1 rubber, 2 bare steel.
        private const int Paint = 0, Rubber = 1, Steel = 2;

        // ------------------------------------------------------------------------------------------ road wheel

        /// <summary>
        /// Road wheel: 550 mm, one disc of the dual pair (the game pairs and turns it), 110 mm wide. Read from the cutaway
        /// (ref 02): the tyre is a steel channel open toward the axle, a tread band with a flange hanging in at each face.
        /// A rubber ring sits inside each flange, clamped by the disc; none of it shows: the assembled wheel reads
        /// as one solid steel wheel with a deep square groove (user, 2026-12-22). Inside the groove a conical wall falls to the flat face deep in the
        /// cup (ref 06), with 10 pressed teardrop pockets pointing at the hub, a six-lobed bolt plate with 6 bolts and a
        /// flat round cap.
        /// </summary>
        internal static readonly Gear.Spec RoadWheelSpec = new() { Name = "T-64 road wheel", Diameter = 0.550f, Width = 0.110f, Symmetry = 2 };

        internal const int Pockets = 10;
        private const float WR = 0.275f, WH = 0.055f;                    // tyre radius, half width
        private const float FlangeIn = 0.236f;                            // the flanges' inner edge (their bore)
        private const float FaceOut = 0.182f, FaceIn = 0.096f;            // the flat face (pockets) between these radii
        private const float FaceXOut = 0.020f, FaceXIn = 0.016f;

        internal static Gear.Mesh RoadWheel() => RoadWheel(240, false);

        /// <summary>`seg`: segments around (a multiple of 30: 10 pockets, 6 lobes). `light`: the far-LOD build.</summary>
        internal static Gear.Mesh RoadWheel(int seg, bool light)
        {
            var m = new Gear.Mesh();
            int steps = light ? 2 : 6;

            // The tyre: inner flange face, rounded shoulder, tread, rounded shoulder, outer flange face, the flange's bore.
            m.Current = Paint;
            var tyre = new List<Vector2> { new(-WH, FlangeIn) };
            tyre.AddRange(Round(new Vector2(-WH + 0.014f, WR - 0.014f), 0.014f, Math.PI, Math.PI / 2, steps));
            tyre.AddRange(Round(new Vector2(WH - 0.014f, WR - 0.014f), 0.014f, Math.PI / 2, 0, steps));
            tyre.Add(new Vector2(WH, FlangeIn));
            Gear.Lathe(m, tyre, seg);

            // Outer face, one solid steel piece as the assembled wheel reads (user, 2026-12-22): the tyre's face, a deep
            // square groove, then the conical wall down into the cup and the flat face's outer ring.
            m.Current = Paint;
            Gear.Lathe(m, GrooveAndWall(1f), seg);
            PocketDish(m, seg, light ? 16 : 48, FaceOut, FaceXOut, FaceIn, FaceXIn);

            // The bolt plate: six shallow lobes, 4 mm proud, one bolt on each; the round cap in its middle.
            const double Core = 0.082, BoltAt = 0.080, Lobe = 0.016, Fillet = 0.004;
            Gear.Lathe(m, new List<Vector2> { new(FaceXIn, FaceIn), new(FaceXIn, 0.060f) }, seg);       // face, under the plate
            Gear.LobedLathe(m, new List<Vector3>
            {
                new(FaceXIn, 0.082f, 1f), new(FaceXIn + 0.004f, 0.082f, 1f), new(FaceXIn + 0.004f, 0.082f, 1f),
                new(FaceXIn + 0.004f, 0.080f, 1f), new(FaceXIn + 0.004f, 0.062f, 0f),
            }, a => Gear.LobedRadius(a, Core, 6, BoltAt, Lobe, Fillet), Core, seg);
            float px = FaceXIn + 0.004f;
            Gear.Lathe(m, new List<Vector2>
            {
                new(px, 0.062f), new(px, 0.060f), new(px + 0.002f, 0.058f), new(px + 0.008f, 0.058f), new(px + 0.010f, 0.056f),   // cap rim
                new(px + 0.010f, 0.050f), new(px + 0.010f, 0.050f), new(px + 0.008f, 0.048f), new(px + 0.008f, 0.046f),            // groove
                new(px + 0.008f, 0.046f), new(px + 0.011f, 0.043f), new(px + 0.011f, 0.012f),                                     // flat cap
                new(px + 0.011f, 0.012f), new(px + 0.015f, 0.010f), new(px + 0.015f, 0f),                                       // plug
            }, seg);
            Gear.BoltCircle(m, 6, (float)BoltAt, px, across: 0.017f, headH: 0.010f, washerR: 0.012f, washerH: light ? 0f : 0.002f);

            // Back face: the inner disc's lip and wall, a plain face, the bearing boss.
            var back = GrooveAndWall(-1f);
            back.Add(new Vector2(-0.018f, FaceOut - 0.004f));
            back.Add(new Vector2(-0.014f, 0.096f)); back.Add(new Vector2(-0.014f, 0.096f));
            back.Add(new Vector2(-0.014f, 0.074f)); back.Add(new Vector2(-0.050f, 0.074f)); back.Add(new Vector2(-0.054f, 0.070f)); back.Add(new Vector2(-0.054f, 0f));
            back.Reverse();
            Gear.Lathe(m, Clean(back), seg);
            return m;
        }

        /// <summary>One face's outer section, walking from the tyre inward (side +1 the outer face, -1 the inner face,
        /// mirrored): the tyre's face ends at the groove; the groove, 26 mm deep and 14 mm wide, square-sided; the ring
        /// between groove and cup; the conical wall down to the flat face.</summary>
        private static List<Vector2> GrooveAndWall(float side)
        {
            var p = new List<Vector2>
            {
                new(WH, FlangeIn), new(WH - 0.026f, FlangeIn), new(WH - 0.026f, 0.222f), new(0.050f, 0.222f),
                new(0.050f, 0.212f), new(0.046f, 0.206f), new(0.024f, 0.188f), new(0.021f, 0.184f),
            };
            if (side > 0f) p.Add(new Vector2(FaceXOut, FaceOut));
            for (int i = 0; i < p.Count; i++) p[i] = new Vector2(p[i].X * side, p[i].Y);
            return p;
        }

        /// <summary>A quarter (or any) arc of a round edge in the (x, r) profile plane, from angle a0 to a1.</summary>
        private static IEnumerable<Vector2> Round(Vector2 c, float rad, double a0, double a1, int steps)
        {
            for (int i = 0; i <= steps; i++)
            {
                double a = a0 + (a1 - a0) * i / steps;
                yield return c + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * rad;
            }
        }

        /// <summary>Drops consecutive points closer than 0.05 mm (arc joins), so no zero-length edges reach the lathe.</summary>
        private static List<Vector2> Clean(List<Vector2> p)
        {
            var o = new List<Vector2>();
            foreach (var q in p) if (o.Count == 0 || Vector2.Distance(o[^1], q) > 5e-5f) o.Add(q);
            return o;
        }

        /// <summary>The flat face between radii rOut (at x = xOut) and rIn (at x = xIn), with the pockets pressed into
        /// it. A height field over (r, angle): exact copies every 36 degrees, plain at both edges.</summary>
        private static void PocketDish(Gear.Mesh m, int seg, int rings, float rOut, float xOut, float rIn, float xIn)
        {
            float X(float r, double a)
            {
                float t = (r - rIn) / (rOut - rIn);
                return xIn + (xOut - xIn) * t - 0.008f * PocketDepth(r, a);
            }
            Vector3 S(float r, double a) => Gear.At(X(r, a), r, a);
            Vector3 Nrm(float r, double a)
            {
                const float e = 1e-4f;
                var dr = S(r + e, a) - S(r - e, a);
                var da = S(r, a + e / r) - S(r, a - e / r);
                var n = Vector3.Normalize(Vector3.Cross(dr, da));
                return n.X < 0f ? -n : n;
            }
            for (int i = 0; i < rings; i++)
            {
                float r0 = rIn + (rOut - rIn) * i / rings, r1 = rIn + (rOut - rIn) * (i + 1) / rings;
                for (int j = 0; j < seg; j++)
                {
                    double a0 = Gear.Angle(j, seg), a1 = Gear.Angle(j + 1, seg);
                    Vector3 A = S(r0, a0), B = S(r0, a1), C = S(r1, a1), D = S(r1, a0);
                    Vector3 nA = Nrm(r0, a0), nB = Nrm(r0, a1), nC = Nrm(r1, a1), nD = Nrm(r1, a0);
                    Vector2 U(Vector3 p) => new(p.Z, p.Y);
                    var o = Vector3.Normalize(nA + nB + nC + nD);
                    m.Tri(A, B, C, nA, nB, nC, U(A), U(B), U(C), o);
                    m.Tri(A, C, D, nA, nC, nD, U(A), U(C), U(D), o);
                }
            }
        }

        /// <summary>0 on the face, 1 at the bottom of a pocket. Each pocket is a teardrop: a round outer end (20 mm
        /// radius) tapering to a small round end (8 mm) toward the hub, centred on a multiple of 36 degrees, with a soft
        /// 10 mm shoulder.</summary>
        internal static float PocketDepth(float r, double a)
        {
            double s = 2.0 * Math.PI / Pockets;
            double d = a - s * Math.Round(a / s);
            float t = MathF.Abs((float)(r * Math.Sin(d))), rr = (float)(r * Math.Cos(d));
            const float Big = 0.020f, Small = 0.008f, Outer = 0.156f, Len = 0.038f;   // outer circle centre, centre spacing
            // Uneven capsule, local y running from the big end's centre toward the hub.
            float px = t, py = Outer - rr;
            float b = (Big - Small) / Len, aa = MathF.Sqrt(1f - b * b);
            float k = -b * px + aa * py;
            float sdf = k < 0f ? MathF.Sqrt(px * px + py * py) - Big
                      : k > aa * Len ? MathF.Sqrt(px * px + (py - Len) * (py - Len)) - Small
                      : aa * px + b * py - Big;
            float u = Math.Clamp((0.005f - sdf) / 0.010f, 0f, 1f);
            return u * u * (3f - 2f * u);
        }

        // ------------------------------------------------------------------------------------------ sprocket

        /// <summary>Drive sprocket (refs 05, 06): 12 teeth on two bolted toothed rings, 630 mm over the tips. Each tooth
        /// tapers from a broad root to a rounded tip; the gaps between are U-shaped, with a bolt in the solid ring under
        /// each gap. The rings sit on a dished body: a conical wall from the rings down to a flat web with six round
        /// lightening holes, and a hub with 8 bolts and a cap.</summary>
        internal const int Teeth = 12;
        internal const float TipR = 0.316f, RingIn = 0.196f, PitchR = 0.2647f;
        private const float RingOut1 = 0.150f, RingOut0 = 0.126f;   // the outer ring between these x (inner ring mirrored)
        private const float Chamfer = 0.003f;

        internal static readonly Gear.Spec SprocketSpec = new() { Name = "T-64 drive sprocket", Diameter = 2f * TipR, Width = 0.330f, Symmetry = 2, Toothed = true };

        /// <summary>Signed distance (metres, negative inside) to the toothed ring's outline in its plane, for a point at
        /// radius r and angle a: the solid ring out to 248 mm, plus a tooth on every multiple of 30 degrees (a tapered
        /// capsule: 36 mm round at its root, 15 mm round at its tip), joined with 8 mm fillets.</summary>
        private static double ToothField(double r, double a)
        {
            double s = 2.0 * Math.PI / Teeth;
            double d = a - s * Math.Round(a / s);
            double px = Math.Abs(r * Math.Sin(d)), py = r * Math.Cos(d);
            double ring = r - 0.248;
            // The tooth: uneven capsule from (0, 0.252) radius 0.036 to (0, TipR - 0.015) radius 0.015.
            const double R1 = 0.036, R2 = 0.015, Y1 = 0.252;
            double h = TipR - R2 - Y1, b = (R1 - R2) / h, aa = Math.Sqrt(1 - b * b), qy = py - Y1;
            double k = -b * px + aa * qy;
            double tooth = k < 0 ? Math.Sqrt(px * px + qy * qy) - R1
                         : k > aa * h ? Math.Sqrt(px * px + (qy - h) * (qy - h)) - R2
                         : aa * px + b * qy - R1;
            const double F = 0.008;                                    // smooth union: the fillets at the tooth roots
            double hh = Math.Clamp(0.5 + 0.5 * (tooth - ring) / F, 0, 1);
            return tooth * (1 - hh) + ring * hh - F * hh * (1 - hh);
        }

        /// <summary>The outline radius at angle a (the ring is star-shaped about the axle).</summary>
        internal static double SprocketOutline(double a)
        {
            double lo = 0.200, hi = TipR + 0.002;
            for (int i = 0; i < 40; i++) { double mid = (lo + hi) / 2; if (ToothField(mid, a) < 0) lo = mid; else hi = mid; }
            return (lo + hi) / 2;
        }

        internal static Gear.Mesh Sprocket() => Sprocket(240, 60, false);

        /// <summary>`seg`: lathe segments (a multiple of 24). `k`: outline samples per tooth sector.</summary>
        internal static Gear.Mesh Sprocket(int seg, int k, bool light)
        {
            var m = new Gear.Mesh();
            m.Current = Paint;
            ToothRing(m, RingOut0, RingOut1, k);
            ToothRing(m, -RingOut1, -RingOut0, k);
            // The drum the rings sit on, between them.
            Gear.Lathe(m, new List<Vector2> { new(-RingOut0, 0.206f), new(RingOut0, 0.206f) }, seg);
            // The dish: from inside the outer ring, a conical wall down to the web; the web's back; the inner ring's back.
            Gear.Lathe(m, new List<Vector2>
            {
                new(RingOut1, RingIn), new(RingOut1, RingIn), new(0.144f, 0.190f), new(0.090f, 0.150f), new(0.084f, 0.142f), new(0.080f, 0.140f),
            }, seg);
            Web(m, 0.064f, 0.080f, 0.140f, light ? 6 : 16);
            Gear.Lathe(m, new List<Vector2> { new(0.064f, 0.140f), new(0.070f, 0.150f), new(0.120f, 0.196f), new(-RingOut0, 0.196f), new(-RingOut1, RingIn) }, seg);
            // Hub: the boss through the web, a flange with 8 bolts, the cap with a centre bolt.
            Gear.Lathe(m, new List<Vector2> { new(-0.100f, 0f), new(-0.100f, 0.060f), new(-0.096f, 0.066f), new(0.064f, 0.066f) }, seg);
            Gear.Lathe(m, new List<Vector2>
            {
                new(0.080f, 0.104f), new(0.098f, 0.104f), new(0.100f, 0.102f), new(0.100f, 0.054f),   // flange
                new(0.100f, 0.054f), new(0.112f, 0.054f), new(0.114f, 0.052f), new(0.114f, 0.030f),   // cap
                new(0.114f, 0.030f), new(0.118f, 0.030f), new(0.120f, 0.028f), new(0.120f, 0f),       // cap boss
            }, seg);
            Gear.BoltCircle(m, 8, 0.080f, 0.100f, across: 0.019f, headH: 0.011f, washerR: 0.013f, washerH: light ? 0f : 0.002f, phase: Math.PI / 8);
            Gear.Bolt(m, new Vector3(0.120f, 0f, 0f), across: 0.024f, headH: 0.012f, washerR: 0f, washerH: 0f);
            // Ring bolts: one under every gap, heads on the outer face, nuts on the inside; the inner ring mirrored.
            double half = Math.PI / Teeth;
            foreach (var (x, f) in new[] { (RingOut1, 1), (RingOut0, -1), (-RingOut1, -1), (-RingOut0, 1) })
            {
                bool head = f * x > 0;
                Gear.BoltCircle(m, Teeth, 0.226f, x, across: 0.022f, headH: 0.012f, washerR: head ? 0.016f : 0f, washerH: head && !light ? 0.003f : 0f,
                                facing: f, phase: half, studR: 0.0065f, studH: head || light ? 0f : 0.006f);
            }
            return m;
        }

        /// <summary>One toothed ring between faces x0 and x1: 12 identical sectors, each centred on a tooth, with a
        /// chamfer round both faces' edges.</summary>
        private static void ToothRing(Gear.Mesh m, float x0, float x1, int K)
        {
            double S = 2.0 * Math.PI / Teeth;
            Gear.Pattern(m, Teeth, one =>
            {
                var ang = new double[K + 1];
                var o = new double[K + 1];
                for (int i = 0; i <= K; i++) { ang[i] = -S / 2 + S * i / K; o[i] = SprocketOutline(ang[i]); }
                Vector3 P(float x, double r, double a) => Gear.At(x, (float)r, a);
                Vector3 EdgeN(int i)
                {
                    double a = ang[i], e = 1e-4;
                    Vector3 q0 = P(0f, SprocketOutline(a - e), a - e), q1 = P(0f, SprocketOutline(a + e), a + e);
                    var tng = q1 - q0;
                    var n = Vector3.Normalize(new Vector3(0f, tng.Z, -tng.Y));
                    return Vector3.Dot(n, P(0f, 1f, a)) < 0f ? -n : n;
                }
                // Inset outline for the faces: along the edge normal by the chamfer.
                Vector3 In(float x, int i) => P(x, o[i], ang[i]) - EdgeN(i) * Chamfer;
                for (int i = 0; i < K; i++)
                {
                    int j = i + 1;
                    Vector2 U(Vector3 p) => new(p.Z, p.Y);
                    foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                    {
                        var n = new Vector3(s, 0f, 0f);
                        Vector3 A = P(x, RingIn, ang[i]), B = P(x, RingIn, ang[j]), C = In(x, j), D = In(x, i);
                        one.Tri(A, B, C, n, n, n, U(A), U(B), U(C), n);
                        one.Tri(A, C, D, n, n, n, U(A), U(C), U(D), n);
                        // The chamfer, from the face's inset edge out to the edge band.
                        float xe = x - s * Chamfer;
                        Vector3 ni = Vector3.Normalize(EdgeN(i) + n), nj = Vector3.Normalize(EdgeN(j) + n);
                        Vector3 E = P(xe, o[i], ang[i]), F = P(xe, o[j], ang[j]);
                        float ui = (float)(ang[i] * o[i]), uj = (float)(ang[j] * o[j]);
                        one.Tri(D, C, F, ni, nj, nj, new Vector2(ui, 0f), new Vector2(uj, 0f), new Vector2(uj, Chamfer), Vector3.Normalize(ni + nj));
                        one.Tri(D, F, E, ni, nj, ni, new Vector2(ui, 0f), new Vector2(uj, Chamfer), new Vector2(ui, Chamfer), Vector3.Normalize(ni + nj));
                    }
                    // The edge band (tooth faces).
                    Vector3 na = EdgeN(i), nb = EdgeN(j);
                    float ua = (float)(ang[i] * o[i]), ub = (float)(ang[j] * o[j]);
                    float xa = x0 + Chamfer, xb = x1 - Chamfer;
                    Vector3 G = P(xa, o[i], ang[i]), Hh = P(xa, o[j], ang[j]), I = P(xb, o[j], ang[j]), J = P(xb, o[i], ang[i]);
                    one.Tri(G, Hh, I, na, nb, nb, new Vector2(ua, xa), new Vector2(ub, xa), new Vector2(ub, xb), Vector3.Normalize(na + nb));
                    one.Tri(G, I, J, na, nb, na, new Vector2(ua, xa), new Vector2(ub, xb), new Vector2(ua, xb), Vector3.Normalize(na + nb));
                }
            });
        }

        /// <summary>The flat web between x0 and x1, from the hub boss (66 mm) out to rOut, with six round lightening
        /// holes. Six sectors centred on the spokes; each carries half of each neighbouring hole, so its outline is a
        /// simple polygon.</summary>
        private static void Web(Gear.Mesh m, float x0, float x1, float rOut, int arc)
        {
            const int Holes = 6;
            const float RIn = 0.066f, HoleAt = 0.104f, HoleR = 0.026f;
            double S = 2.0 * Math.PI / Holes;
            Gear.Pattern(m, Holes, one =>
            {
                Vector2 Pol(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                // Half of the hole centred on the sector edge at angle ac, on this sector's side, from its inner point
                // (nearest the axle) round to its outer point.
                List<Vector2> HalfHole(double ac, int side)
                {
                    var c = Pol(HoleAt, ac);
                    var radial = Pol(1.0, ac);
                    var tang = new Vector2(-radial.Y, radial.X) * -side;   // toward this sector
                    var o = new List<Vector2>();
                    for (int i = 0; i <= 2 * arc; i++)
                    {
                        double t = Math.PI * i / (2 * arc);                // from -radial round through tang to +radial
                        o.Add(c + (-radial * (float)Math.Cos(t) + tang * (float)Math.Sin(t)) * HoleR);
                    }
                    return o;
                }
                var poly = new List<Vector2>();
                for (int i = 0; i <= arc; i++) poly.Add(Pol(RIn, -S / 2 + S * i / arc));
                poly.AddRange(HalfHole(S / 2, +1));
                for (int i = 0; i <= arc; i++) poly.Add(Pol(rOut, S / 2 - S * i / arc));
                var other = HalfHole(-S / 2, -1); other.Reverse();
                poly.AddRange(other);

                Vector3 V(float x, Vector2 p) => new(x, p.X, p.Y);
                foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                {
                    var nn = new Vector3(s, 0f, 0f);
                    foreach (var (a, b, c) in Gear.EarClip(poly)) one.Tri(V(x, a), V(x, b), V(x, c), nn, nn, nn, new Vector2(a.Y, a.X), new Vector2(b.Y, b.X), new Vector2(c.Y, c.X), nn);
                }
                // The holes' walls face their axes.
                foreach (var (ac, side) in new[] { (S / 2, 1), (-S / 2, -1) })
                {
                    var pts = HalfHole(ac, side);
                    var c = Pol(HoleAt, ac);
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        var a = pts[i]; var b = pts[i + 1];
                        Vector3 na = V(0f, Vector2.Normalize(c - a)), nb = V(0f, Vector2.Normalize(c - b));
                        float ua = HoleR * i, ub = HoleR * (i + 1);
                        one.Tri(V(x0, a), V(x0, b), V(x1, b), na, nb, nb, new Vector2(ua, x0), new Vector2(ub, x0), new Vector2(ub, x1), Vector3.Normalize(na + nb));
                        one.Tri(V(x0, a), V(x1, b), V(x1, a), na, nb, na, new Vector2(ua, x0), new Vector2(ub, x1), new Vector2(ua, x1), Vector3.Normalize(na + nb));
                    }
                }
            });
        }
    }
}
