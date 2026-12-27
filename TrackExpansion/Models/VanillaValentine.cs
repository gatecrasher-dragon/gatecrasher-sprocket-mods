using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Valentine sprocket

        /// <summary>valentineSprocketWheel (ValentineSprocket), to the vanilla mesh's size and proportions (993 mm over the
        /// tips, 210 mm wide; its maps: all painted steel). One toothed ring 30 mm thick, 20 trapezoid teeth, clamped
        /// between two flanged plates 35 mm thick on a 700 mm drum. The front plate: a rounded rim, a raised band with two
        /// drain plugs, a recessed hub with twelve sunk bolts, a turned groove round the centre nub; a bolt through the
        /// plates under every tooth. The back plate flat, with a small bearing cover.</summary>
        internal static readonly Gear.Spec ValentineSpec = new() { Name = "Valentine sprocket", Diameter = 2f * ValTipR, Width = 0.210f, Symmetry = 2, Toothed = true };

        internal static Gear.Mesh Valentine() => Valentine(180, false);

        internal const int ValTeeth = 20;
        internal const float ValTipR = 0.4966f, ValRootR = 0.439f, ValRingC = -0.005f, ValRingH = 0.015f, ValDrum = 0.350f;
        internal const float ValBack = -0.105f, ValBackIn = -0.070f, ValFrontIn = 0.060f, ValFront = 0.095f, ValFlange = 0.386f;

        /// <summary>`seg`: lathe segments (a multiple of 60).</summary>
        internal static Gear.Mesh Valentine(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;
            ValRing(m, light);

            // Back plate: the bearing cover, the flat back, the rounded rim, the plate's inner face, the drum to the ring.
            var back = Clean(Rounded(new[]
            {
                new Vector2(-0.101f, 0f), new Vector2(-0.101f, 0.060f), new Vector2(ValBack, 0.064f), new Vector2(ValBack, ValFlange),
                new Vector2(ValBackIn, ValFlange), new Vector2(ValBackIn, ValDrum), new Vector2(ValRingC - ValRingH, ValDrum),
            }, new[] { 0f, 0.003f, 0.002f, 0.008f, 0.004f, 0.004f, 0f }, bend));
            Gear.Lathe(m, back, seg);

            // Front: the drum from the ring, the plate's inner face, the rounded rim, the face, the raised band, the hub
            // recess, the groove and the centre nub.
            var front = Clean(Rounded(new[]
            {
                new Vector2(ValRingC + ValRingH, ValDrum), new Vector2(ValFrontIn, ValDrum), new Vector2(ValFrontIn, 0.375f),
                new Vector2(ValFront, 0.375f), new Vector2(ValFront, 0.300f), new Vector2(0.100f, 0.296f), new Vector2(0.100f, 0.234f),
                new Vector2(ValFront, 0.230f), new Vector2(ValFront, 0.196f), new Vector2(0.085f, 0.188f), new Vector2(0.085f, 0.058f),
                new Vector2(0.080f, 0.055f), new Vector2(0.080f, 0.043f), new Vector2(0.086f, 0.040f), new Vector2(0.090f, 0.024f),
                new Vector2(0.097f, 0.021f), new Vector2(0.103f, 0.012f), new Vector2(0.103f, 0f),
            }, new[] { 0f, 0.004f, 0.004f, 0.014f, 0.002f, 0.002f, 0.002f, 0.002f, 0.003f, 0.003f, 0.002f, 0.001f, 0.001f, 0.003f, 0.004f, 0.002f, 0.004f, 0f }, bend));
            Gear.Lathe(m, front, seg);

            // Two drain plugs on the raised band, square-socketed round plugs in a boss.
            double plugAt = -4.5 * Math.PI / 180.0;
            var plug = Clean(Rounded(new[]
            {
                new Vector2(0f, 0.030f), new Vector2(0.004f, 0.029f), new Vector2(0.005f, 0.024f), new Vector2(0.005f, 0.017f),
                new Vector2(0.001f, 0.015f), new Vector2(0.001f, 0f),
            }, new[] { 0f, 0.002f, 0.002f, 0.001f, 0.001f, 0f }, bend));
            Gear.Pattern(m, 2, one => Gear.Lathe(one, plug, light ? 16 : 32, new Vector3(0.100f, 0.265f, 0f)), plugAt);

            // Twelve sunk hub bolts; a bolt through the plates under every tooth.
            Gear.BoltCircle(m, 12, 0.160f, 0.085f, across: 0.028f, headH: 0.008f, washerR: 0.019f, washerH: 0.002f, phase: plugAt, studR: 0.006f, studH: 0.002f);
            Gear.BoltCircle(m, ValTeeth, 0.338f, ValFront, across: 0.024f, headH: 0.007f, washerR: 0.016f, washerH: 0.002f);
            return m;
        }

        /// <summary>The ring: a loft around the axle; its section at each angle runs up the back face, over the tooth (or the
        /// root between teeth) and down the front face, the bore hidden in the drum.</summary>
        private static void ValRing(Gear.Mesh m, bool light)
        {
            var polar = ValOutlinePolar(light);
            double S = 2.0 * Math.PI / ValTeeth;
            var angles = new List<double>(); var radii = new List<float>();
            for (int k = 0; k < ValTeeth; k++)
                for (int j = 0; j < polar.Count - 1; j++) { angles.Add(polar[j].A + k * S); radii.Add(polar[j].R); }
            const float b = 0.0015f, rIn = ValDrum - 0.005f;
            float c = ValRingC, H = ValRingH;
            Gear.Loft(m, angles, i =>
            {
                float R = radii[i];
                return new List<Vector2>
                {
                    new(c - H, rIn), new(c - H, R - b), new(c - H + b, R), new(c + H - b, R), new(c + H, R - b), new(c + H, rIn), new(c - H, rIn),
                };
            }, 35f);
        }

        /// <summary>One sector's outline as (angle, radius), gap centre to gap centre with the tooth on angle 0 (vanilla):
        /// the flat root, straight flanks from 4.5 degrees at the root to 2.38 at the tip.</summary>
        private static List<(double A, float R)> ValOutlinePolar(bool light)
        {
            Vector2 P(double r, double deg) { double a = deg * Math.PI / 180.0; return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            double[] deg = light ? new[] { -9.0, -6.75, -4.5, -2.38, 0.0, 2.38, 4.5, 6.75, 9.0 }
                                 : new[] { -9.0, -8.0, -7.0, -6.0, -5.25, -4.5, -2.38, -1.2, 0.0, 1.2, 2.38, 4.5, 5.25, 6.0, 7.0, 8.0, 9.0 };
            var pts = new List<Vector2>(); var rad = new List<float>();
            foreach (double d in deg)
            {
                double a = Math.Abs(d);
                pts.Add(P(a > 2.38 ? ValRootR : ValTipR, d));
                rad.Add(a == 4.5 ? 0.005f : a == 2.38 ? 0.0025f : 0f);
            }
            var o = Clean(Rounded(pts.ToArray(), rad.ToArray(), light ? 2 : 4));
            var polar = new List<(double, float)>();
            foreach (var q in o) polar.Add((Math.Atan2(q.Y, q.X), q.Length()));
            return polar;
        }

        private static List<(double A, float R)> valEdge;

        /// <summary>The ring's toothed edge: radius at angle a (radians), for the wear maps.</summary>
        internal static double ValOutlineR(double a)
        {
            valEdge ??= ValOutlinePolar(false);
            double S = 2.0 * Math.PI / ValTeeth, d = ((a % S) + S) % S;
            if (d > S / 2) d -= S;
            for (int i = 0; i + 1 < valEdge.Count; i++)
                if (d >= valEdge[i].A && d <= valEdge[i + 1].A)
                {
                    double t = (d - valEdge[i].A) / Math.Max(1e-9, valEdge[i + 1].A - valEdge[i].A);
                    return valEdge[i].R + (valEdge[i + 1].R - valEdge[i].R) * t;
                }
            return ValRootR;
        }
    }
}
