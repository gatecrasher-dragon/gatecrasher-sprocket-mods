using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Tiger I sprocket

        /// <summary>tigerISprocketWheel (Sprocket00), to the vanilla mesh's size and proportions (1000 x 200 mm; its maps:
        /// all painted steel). Two toothed rings 20 mm thick, 20 teeth each, tapering to 10 mm at the tips, bolted with a
        /// bolt under every tooth. The back ring carries a pressed cone 10 mm thick down to the hub; the front ring sits on
        /// ten spokes off the hub drum. The hub: a raised bolt ring with five counterbored bolts, a domed centre with the round
        /// axle cap; on the back, a stepped bearing cap with a grease plug.</summary>
        internal static readonly Gear.Spec TigerISpec = new() { Name = "Tiger I sprocket", Diameter = 1.000f, Width = 0.200f, Symmetry = 5, Toothed = true };

        internal static Gear.Mesh TigerI() => TigerI(180, false);

        /// <summary>Tiger II sprocket (user, 2026-12-23: a copy of the Tiger I, design altered slightly after a Tiger II
        /// sprocket photo): 18 teeth, two ring bolts per tooth, six broad spokes, twelve hub bolts on a flat raised ring round a
        /// hex axle nut. Same size, cone and rings as the Tiger I.</summary>
        internal static readonly Gear.Spec TigerIISpec = new() { Name = "Tiger II sprocket", Diameter = 1.000f, Width = 0.200f, Symmetry = 6, Toothed = true };

        internal static Gear.Mesh TigerII() => TigerII(180, false);

        /// <summary>`seg`: lathe segments (a multiple of 18).</summary>
        internal static Gear.Mesh TigerII(int seg, bool light) => TigerBuild(seg, light, true);

        internal const int Tiger2Teeth = 18;

        internal const int TigerTeeth = 20;
        internal const float TigerTipR = 0.500f, TigerRootR = 0.448f, TigerRingH = 0.010f, TigerTipH = 0.005f;
        internal const float TigerBackC = -0.084f, TigerFrontC = 0.076f, TigerBackBore = 0.366f, TigerFrontBore = 0.339f;
        internal const float TigerConeSlope = 0.5f, TigerConeT = 0.0112f, TigerDrum = 0.198f;

        /// <summary>The cone's back surface: x at radius r.</summary>
        internal static float TigerConeX(float r) => (TigerBackC - TigerRingH) + (TigerBackBore - r) * TigerConeSlope;

        /// <summary>`seg`: lathe segments (a multiple of 60). `light`: far-LOD build.</summary>
        internal static Gear.Mesh TigerI(int seg, bool light) => TigerBuild(seg, light, false);

        private static Gear.Mesh TigerBuild(int seg, bool light, bool two)
        {
            int teeth = two ? Tiger2Teeth : TigerTeeth;
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;
            float coneFrontAtRing = TigerBackBore - (TigerRingH * 2f - TigerConeT) / TigerConeSlope; // where the cone's front leaves the ring

            TigerRing(m, TigerBackC, TigerBackBore, coneFrontAtRing, light, teeth);
            TigerRing(m, TigerFrontC, TigerFrontBore, TigerFrontBore, light, teeth);

            // Back: the grease plug, the bearing cap, the hub's back face, the cone out to the back ring.
            var back = Rounded(new[]
            {
                new Vector2(-0.015f, 0f), new Vector2(-0.015f, 0.012f), new Vector2(-0.012f, 0.015f), new Vector2(-0.012f, 0.058f),
                new Vector2(-0.006f, 0.060f), new Vector2(-0.006f, 0.150f), new Vector2(-0.001f, 0.155f), new Vector2(-0.001f, 0.180f),
                new Vector2(TigerConeX(TigerBackBore), TigerBackBore),
            }, new[] { 0f, 0.002f, 0.001f, 0.003f, 0.002f, 0.003f, 0.002f, 0.010f, 0f }, bend);
            Gear.Lathe(m, Clean(back), seg);

            // Front: the cone's front face from the back ring in to the hub drum, the drum, the hub face, the boss, the dome.
            float drumX = TigerConeX(TigerDrum) + TigerConeT;
            var front = Rounded(new[]
            {
                new Vector2(TigerBackC + TigerRingH, coneFrontAtRing), new Vector2(drumX, TigerDrum), new Vector2(0.064f, TigerDrum),
                new Vector2(0.064f, 0.165f), new Vector2(0.079f, 0.165f), new Vector2(0.079f, 0.079f), new Vector2(0.084f, 0.050f),
                new Vector2(0.087f, 0.036f), new Vector2(0.087f, 0f),
            }, new[] { 0f, 0.010f, 0.004f, 0.003f, 0.002f, 0.003f, 0.010f, 0.002f, 0f }, bend);
            Gear.Lathe(m, Clean(front), seg);

            if (two) { TigerIIHub(m, seg, light, bend); return m; }

            // The raised bolt ring: five counterbores to the boss face, its edges.
            int edge = light ? 3 : 8, band = light ? 1 : 2;
            Gear.Perforated(m, 5, Gear.RoundHole(0.120f, 0.028f), 0.085f,
                new Gear.DiscFace { X = _ => 0.086f, Slope = _ => 0f, ROut = 0.155f, Facing = 1 },
                new Gear.DiscFace { X = _ => 0.079f, Slope = _ => 0f, ROut = 0.155f, Facing = -1 },
                seg / 5, edge, band, -48.0 * Math.PI / 180.0);
            Gear.Lathe(m, new List<Vector2> { new(0.079f, 0.155f), new(0.086f, 0.155f) }, seg);
            Gear.Lathe(m, new List<Vector2> { new(0.086f, 0.085f), new(0.079f, 0.085f) }, seg);

            // Ten spokes from the hub drum to the front ring.
            var spoke = TigerSpoke(light);
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 2f);
            Gear.Pattern(m, 10, one => one.Append(spoke, turn), -14.0 * Math.PI / 180.0);

            // Bolts: five in the counterbores, the axle nut, one under every tooth on both rings (heads front, nuts back).
            Gear.BoltCircle(m, 5, 0.120f, 0.079f, across: 0.034f, headH: 0.010f, washerR: 0.024f, washerH: 0.002f, phase: -12.0 * Math.PI / 180.0, studR: 0.007f, studH: 0.003f);
            // The axle cap (round: a hex would break the 5-fold layout).
            Gear.Lathe(m, Clean(Rounded(new[] { new Vector2(0.087f, 0.032f), new Vector2(0.096f, 0.031f), new Vector2(0.097f, 0.021f), new Vector2(0.100f, 0.012f), new Vector2(0.100f, 0f) },
                new[] { 0f, 0.002f, 0.003f, 0.004f, 0f }, bend)), seg);
            Gear.BoltCircle(m, TigerTeeth, 0.402f, TigerFrontC + TigerRingH, across: 0.030f, headH: 0.008f, washerR: 0.019f, washerH: 0.002f);
            Gear.BoltCircle(m, TigerTeeth, 0.402f, TigerBackC - TigerRingH, across: 0.030f, headH: 0.0045f, washerR: 0.019f, washerH: 0.0015f, facing: -1);
            return m;
        }

        /// <summary>The Tiger II front: six broad spokes, a flat raised ring with twelve bolts, the hex axle nut, two ring
        /// bolts per tooth on both rings.</summary>
        private static void TigerIIHub(Gear.Mesh m, int seg, bool light, int bend)
        {
            Gear.Lathe(m, Clean(Rounded(new[] { new Vector2(0.079f, 0.165f), new Vector2(0.086f, 0.160f), new Vector2(0.086f, 0.082f), new Vector2(0.079f, 0.078f) },
                new[] { 0f, 0.003f, 0.003f, 0f }, bend)), seg);
            var spoke = TigerSpoke(light, 0.032f);
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 2f);
            Gear.Pattern(m, 6, one => one.Append(spoke, turn), Math.PI / 6.0);
            Gear.BoltCircle(m, 12, 0.121f, 0.086f, across: 0.026f, headH: 0.009f, washerR: 0.018f, washerH: 0.002f, studR: 0.006f, studH: 0.003f);
            Gear.BoltCircle(m, 1, 0f, 0.087f, across: 0.056f, headH: 0.008f, washerR: 0.034f, washerH: 0.002f, studR: 0.014f, studH: 0.003f);
            double half = Math.PI / Tiger2Teeth;
            Gear.BoltCircle(m, 2 * Tiger2Teeth, 0.398f, TigerFrontC + TigerRingH, across: 0.025f, headH: 0.007f, washerR: 0.016f, washerH: 0.002f, phase: half / 2);
            Gear.BoltCircle(m, 2 * Tiger2Teeth, 0.398f, TigerBackC - TigerRingH, across: 0.025f, headH: 0.0045f, washerR: 0.016f, washerH: 0.0015f, facing: -1, phase: half / 2);
        }

        /// <summary>One spoke: its (axial, radial) side outline extruded 38 mm wide, standing on angle 0. Its back runs to the
        /// sprocket's middle plane at the hub drum (user), thin where it runs into the front ring.</summary>
        private static Gear.Mesh TigerSpoke(bool light, float halfWidth = 0.019f)
        {
            var s = new Gear.Mesh { Current = Paint };
            var outline = Rounded(new[]
            {
                new Vector2(0.064f, 0.190f), new Vector2(0.069f, 0.224f), new Vector2(0.081f, 0.313f), new Vector2(0.084f, 0.360f),
                new Vector2(0.068f, 0.360f), new Vector2(0.068f, 0.314f), new Vector2(0.030f, 0.262f), new Vector2(0f, 0.232f),
                new Vector2(0f, 0.190f),
            }, new[] { 0f, 0.020f, 0.020f, 0f, 0f, 0.020f, 0.025f, 0.012f, 0f }, light ? 2 : 5);
            Gear.Extrude(s, Clean(outline), -halfWidth, halfWidth);
            return s;
        }

        /// <summary>One toothed ring centred on x = c: a loft around the axle whose section at each angle runs up the back
        /// face, over the tooth (tapering from the root to the tip) and down the front face. The back face's inner edge is
        /// at `rInBack`, the front face's at `rInFront`.</summary>
        private static void TigerRing(Gear.Mesh m, float c, float rInBack, float rInFront, bool light, int teeth)
        {
            var polar = TigerOutlinePolar(light, teeth);
            double S = 2.0 * Math.PI / teeth;
            var angles = new List<double>(); var radii = new List<float>();
            for (int k = 0; k < teeth; k++)
                for (int j = 0; j < polar.Count - 1; j++) { angles.Add(polar[j].A + k * S + S / 2); radii.Add(polar[j].R); }
            // Angles run from 0 up; shift so the first tooth is centred on 0.
            for (int i = 0; i < angles.Count; i++) angles[i] -= S / 2;
            const float b = 0.0015f;
            float H = TigerRingH;
            float Xf(float r) => r <= TigerRootR ? H : H - (H - TigerTipH) * (r - TigerRootR) / (TigerTipR - TigerRootR);
            Gear.Loft(m, angles, i =>
            {
                float R = radii[i], rb = MathF.Min(TigerRootR, R - b);
                var p = new List<Vector2>
                {
                    new(c - H + b, rInBack), new(c - H, rInBack + b), new(c - H, rb), new(c - Xf(R - b), R - b),
                    new(c - Xf(R) + b, R), new(c + Xf(R) - b, R), new(c + Xf(R - b), R - b), new(c + H, rb),
                    new(c + H, rInFront + b), new(c + H - b, rInFront), new(c - H + b, rInBack),
                };
                return p;
            }, 35f);
        }

        /// <summary>One sector's outline as (angle, radius), gap centre to gap centre with the tooth on angle 0 (vanilla):
        /// the root circle, the straight flanks from 4 degrees at the root to 2.06 at r 493 mm, the chamfered tip.</summary>
        private static List<(double A, float R)> TigerOutlinePolar(bool light, int teeth)
        {
            double sc = 20.0 / teeth; // angular widths scale with the pitch
            Vector2 P(double r, double deg) { double a = deg * Math.PI / 180.0; return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            double[] deg = light ? new[] { -9.0, -6.5, -4.0, -2.06, -1.37, 0.0, 1.37, 2.06, 4.0, 6.5, 9.0 }
                                 : new[] { -9.0, -8.0, -7.0, -6.0, -5.0, -4.0, -2.06, -1.37, 0.0, 1.37, 2.06, 4.0, 5.0, 6.0, 7.0, 8.0, 9.0 };
            var pts = new List<Vector2>(); var rad = new List<float>();
            foreach (double d in deg)
            {
                double a = Math.Abs(d);
                double r = a >= 4.0 ? TigerRootR : a >= 2.06 ? 0.4932 : TigerTipR;
                pts.Add(P(r, d * sc));
                rad.Add(a == 4.0 ? 0.006f : a == 2.06 ? 0.003f : a == 1.37 ? 0.0015f : 0f);
            }
            var o = Clean(Rounded(pts.ToArray(), rad.ToArray(), light ? 2 : 4));
            var polar = new List<(double, float)>();
            foreach (var q in o)
            {
                double a = Math.Atan2(q.Y, q.X);
                // Keep the root circle exact between samples.
                float r = q.Length();
                polar.Add((a, r));
            }
            return polar;
        }

        private static List<(double A, float R)> tigerEdge, tiger2Edge;

        /// <summary>The rings' toothed edge: radius at angle a (radians), for the wear maps.</summary>
        internal static double TigerOutlineR(double a, bool two = false)
        {
            tigerEdge ??= TigerOutlinePolar(false, TigerTeeth);
            tiger2Edge ??= TigerOutlinePolar(false, Tiger2Teeth);
            var e = two ? tiger2Edge : tigerEdge;
            double S = 2.0 * Math.PI / (two ? Tiger2Teeth : TigerTeeth), d = ((a % S) + S) % S;
            if (d > S / 2) d -= S;
            for (int i = 0; i + 1 < e.Count; i++)
                if (d >= e[i].A && d <= e[i + 1].A)
                {
                    double t = (d - e[i].A) / Math.Max(1e-9, e[i + 1].A - e[i].A);
                    return e[i].R + (e[i + 1].R - e[i].R) * t;
                }
            return TigerRootR;
        }
    }
}
