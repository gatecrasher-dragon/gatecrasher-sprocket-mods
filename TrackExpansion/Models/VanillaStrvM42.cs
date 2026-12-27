using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Strv m/42 sprocket

        /// <summary>strvM42SprocketWheel (Strvm42Sprocket), to the vanilla mesh's size and proportions (830 mm over the
        /// tips, 204 mm wide; its maps: all painted steel). Two toothed rings 23 mm thick, 25 pointed teeth each tapering to
        /// 9 mm at the tips. The back ring carries a pressed dish deep into the hub; the front ring sits on fifteen spokes
        /// off the skirt of a domed front cap, which has a bolted centre boss.</summary>
        internal static readonly Gear.Spec StrvSpec = new() { Name = "Strv m/42 sprocket", Diameter = 2f * StrvTipR, Width = 0.204f, Symmetry = 5, Toothed = true };

        internal static Gear.Mesh StrvM42() => StrvM42(150, false);

        internal const int StrvTeeth = 25;
        internal const float StrvTipR = 0.4151f, StrvBaseR = 0.3649f, StrvGapR = 0.3567f, StrvRingH = 0.0115f, StrvTipH = 0.0045f;
        internal const float StrvBackC = -0.0905f, StrvFrontC = 0.0540f, StrvBackBore = 0.300f, StrvFrontBore = 0.310f;
        internal const float StrvSkirt = 0.255f, StrvDishT = 0.008f;

        /// <summary>The dish's back surface: x at radius r (from the back ring's inner edge in to the hub).</summary>
        internal static float StrvDishX(float r) => (StrvBackC - StrvRingH) + (StrvBackBore + 0.012f - r) * 0.42f;

        /// <summary>`seg`: lathe segments (a multiple of 75).</summary>
        internal static Gear.Mesh StrvM42(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;
            StrvRing(m, StrvBackC, 0.280f, light);   // its inner edge overlaps the dish: a flange
            StrvRing(m, StrvFrontC, StrvFrontBore, light);

            // Back: the bearing cover in the hub, the dish's back surface out to the back ring.
            float hubR = 0.100f;
            var back = Clean(Rounded(new[]
            {
                new Vector2(0.004f, 0f), new Vector2(0.004f, 0.045f), new Vector2(StrvDishX(hubR) - 0.004f, 0.050f), new Vector2(StrvDishX(hubR) - 0.004f, hubR - 0.004f),
                new Vector2(StrvDishX(hubR), hubR), new Vector2(StrvBackC - StrvRingH, StrvBackBore + 0.012f),
            }, new[] { 0f, 0.003f, 0.002f, 0.003f, 0.012f, 0f }, bend));
            Gear.Lathe(m, back, seg);

            // Front: the dish's front surface from the back ring in to the cap's skirt, the skirt, the dome, its flat top
            // and the centre boss.
            float x0 = StrvBackC + StrvRingH, rStart = StrvBackBore + 0.012f - (2f * StrvRingH - StrvDishT / 0.92f) / 0.42f;
            var front = Clean(Rounded(new[]
            {
                new Vector2(x0, rStart), new Vector2(StrvDishX(StrvSkirt) + StrvDishT / 0.92f, StrvSkirt), new Vector2(0.024f, StrvSkirt),
                new Vector2(0.060f, 0.205f), new Vector2(0.080f, 0.150f), new Vector2(0.093f, 0.100f), new Vector2(0.094f, 0.060f),
                new Vector2(0.096f, 0.056f), new Vector2(0.096f, 0.050f), new Vector2(0.101f, 0.046f), new Vector2(0.102f, 0.020f),
                new Vector2(0.102f, 0f),
            }, new[] { 0f, 0.008f, 0.010f, 0.030f, 0.030f, 0.012f, 0.002f, 0.001f, 0.001f, 0.004f, 0.006f, 0f }, bend));
            Gear.Lathe(m, front, seg);

            // Fifteen spokes from the skirt to the front ring.
            var spoke = Clean(Rounded(new[]
            {
                new Vector2(0.012f, 0.240f), new Vector2(0.036f, 0.240f), new Vector2(0.050f, 0.300f), new Vector2(0.052f, 0.338f),
                new Vector2(-0.002f, 0.338f), new Vector2(0.003f, 0.300f),
            }, new[] { 0f, 0f, 0.020f, 0f, 0f, 0.015f }, bend));
            var s = new Gear.Mesh { Current = Paint };
            Gear.Extrude(s, spoke, -0.022f, 0.022f);
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 2f);
            Gear.Pattern(m, 15, one => one.Append(s, turn), 2.0 * Math.PI / 30.0);

            // Five bolts round the centre boss.
            Gear.BoltCircle(m, 5, 0.074f, 0.094f, across: 0.020f, headH: 0.0065f, washerR: 0.0135f, washerH: 0.0015f);
            return m;
        }

        /// <summary>One toothed ring centred on x = c, its bore at rIn: a loft around the axle, teeth tapering from the
        /// base circle to the tips.</summary>
        private static void StrvRing(Gear.Mesh m, float c, float rIn, bool light)
        {
            var polar = StrvOutlinePolar(light);
            double S = 2.0 * Math.PI / StrvTeeth;
            var angles = new List<double>(); var radii = new List<float>();
            for (int k = 0; k < StrvTeeth; k++)
                for (int j = 0; j < polar.Count - 1; j++) { angles.Add(polar[j].A + k * S); radii.Add(polar[j].R); }
            const float b = 0.0015f;
            float H = StrvRingH;
            float Xf(float r) => r <= StrvBaseR ? H : H - (H - StrvTipH) * (r - StrvBaseR) / (StrvTipR - StrvBaseR);
            Gear.Loft(m, angles, i =>
            {
                float R = radii[i], rb = MathF.Min(StrvBaseR, R - b);
                return new List<Vector2>
                {
                    new(c - H + b, rIn), new(c - H, rIn + b), new(c - H, rb), new(c - Xf(R - b), R - b), new(c - Xf(R) + b, R),
                    new(c + Xf(R) - b, R), new(c + Xf(R - b), R - b), new(c + H, rb), new(c + H, rIn + b), new(c + H - b, rIn),
                    new(c - H + b, rIn),
                };
            }, 35f);
        }

        /// <summary>One sector's outline as (angle, radius), gap centre to gap centre with the tooth on angle 0 (vanilla):
        /// the V gap rounded at its root, straight flanks, a rounded point.</summary>
        private static List<(double A, float R)> StrvOutlinePolar(bool light)
        {
            Vector2 P(double r, double deg) { double a = deg * Math.PI / 180.0; return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            double[] deg = { -7.2, -4.67, -1.32, 0.0, 1.32, 4.67, 7.2 };
            var pts = new List<Vector2>(); var rad = new List<float>();
            foreach (double d in deg)
            {
                double a = Math.Abs(d);
                pts.Add(P(a >= 7.2 ? StrvGapR : a >= 4.67 ? StrvBaseR : a >= 1.32 ? 0.4091 : StrvTipR, d));
                rad.Add(a >= 7.2 ? 0f : a >= 4.67 ? 0.008f : a >= 1.32 ? 0.004f : 0f);
            }
            var o = Clean(Rounded(pts.ToArray(), rad.ToArray(), light ? 2 : 5));
            var polar = new List<(double, float)>();
            foreach (var q in o) polar.Add((Math.Atan2(q.Y, q.X), q.Length()));
            return polar;
        }

        private static List<(double A, float R)> strvEdge;

        /// <summary>The rings' toothed edge: radius at angle a (radians), for the wear maps.</summary>
        internal static double StrvOutlineR(double a)
        {
            strvEdge ??= StrvOutlinePolar(false);
            double S = 2.0 * Math.PI / StrvTeeth, d = ((a % S) + S) % S;
            if (d > S / 2) d -= S;
            for (int i = 0; i + 1 < strvEdge.Count; i++)
                if (d >= strvEdge[i].A && d <= strvEdge[i + 1].A)
                {
                    double t = (d - strvEdge[i].A) / Math.Max(1e-9, strvEdge[i + 1].A - strvEdge[i].A);
                    return strvEdge[i].R + (strvEdge[i + 1].R - strvEdge[i].R) * t;
                }
            return StrvGapR;
        }
    }
}
