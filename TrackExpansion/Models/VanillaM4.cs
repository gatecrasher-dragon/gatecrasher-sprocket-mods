using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ M4 sprocket

        /// <summary>m4SprocketWheel (Sprocket_M4), to the vanilla mesh's size and proportions (727 mm over the tips, 465 mm
        /// wide; its maps: all painted steel). Two toothed rings 39 mm thick on a 300 mm drum, 13 teeth each: a pointed tip,
        /// a shoulder, and a round U gap for the track's pins; a bolt under every tooth on each ring's outer face. The back
        /// end of the drum is a flat cap with a turned groove. The front hub: a raised lip round a recessed face with eight
        /// nuts, and the axle nut in the bore.</summary>
        internal static readonly Gear.Spec M4SprocketSpec = new() { Name = "M4 sprocket", Diameter = 2f * M4TipR, Width = 0.465f, Symmetry = 1, Toothed = true };

        internal static Gear.Mesh M4Sprocket() => M4Sprocket(208, false);

        internal const int M4Teeth = 13;
        internal const float M4TipR = 0.3636f, M4GapC = 0.2863f, M4GapRad = 0.0247f, M4Drum = 0.150f, M4FrontBore = 0.192f;
        internal const float M4Back = -0.2325f, M4RingB0 = -0.2025f, M4RingB1 = -0.1635f, M4RingF0 = 0.1795f, M4RingF1 = 0.2185f;

        /// <summary>`seg`: lathe segments (a multiple of 13 and 8). `light`: far-LOD build.</summary>
        internal static Gear.Mesh M4Sprocket(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;
            var o = M4Outline(light);
            ToothPlate(m, M4RingB0, M4RingB1, M4Teeth, o, M4Drum, light);
            ToothPlate(m, M4RingF0, M4RingF1, M4Teeth, o, M4FrontBore, light);

            // The back cap and the drum to the front ring's inner face.
            var back = Rounded(new[]
            {
                new Vector2(M4Back, 0f), new Vector2(M4Back, 0.083f), new Vector2(M4Back + 0.0025f, 0.086f), new Vector2(M4Back + 0.0025f, 0.092f),
                new Vector2(M4Back, 0.095f), new Vector2(M4Back, M4Drum), new Vector2(M4RingB0, M4Drum),
            }, new[] { 0f, 0.001f, 0.001f, 0.001f, 0.001f, 0.005f, 0f }, bend);
            Gear.Lathe(m, Clean(back), seg);
            Gear.Lathe(m, new List<Vector2> { new(M4RingB1, M4Drum), new(M4RingF0, M4Drum), new(M4RingF0, M4FrontBore) }, seg);

            // The front hub: the raised lip, its inner wall down to the recessed face, a lip round the bore, the bore.
            var front = Rounded(new[]
            {
                new Vector2(M4RingF1, M4FrontBore), new Vector2(0.2265f, 0.190f), new Vector2(0.2265f, 0.175f), new Vector2(0.2035f, 0.168f),
                new Vector2(0.2005f, 0.150f), new Vector2(0.2005f, 0.086f), new Vector2(0.2040f, 0.083f), new Vector2(0.2040f, 0.073f),
                new Vector2(0.1875f, 0.068f), new Vector2(0.1875f, 0f),
            }, new[] { 0f, 0.003f, 0.003f, 0.006f, 0.004f, 0.001f, 0.0015f, 0.0015f, 0.003f, 0f }, bend);
            Gear.Lathe(m, Clean(front), seg);

            // Eight nuts on the recessed face; the axle nut; a bolt under every tooth on both rings.
            Gear.BoltCircle(m, 8, 0.108f, 0.2005f, across: 0.031f, headH: 0.0225f, washerR: 0.021f, washerH: 0.002f, phase: Math.PI / 8, studR: 0.008f, studH: 0.0065f);
            Gear.BoltCircle(m, 1, 0f, 0.1875f, across: 0.058f, headH: 0.012f, washerR: 0.040f, washerH: 0.002f, studR: 0.016f, studH: 0.004f);
            Gear.BoltCircle(m, M4Teeth, 0.226f, M4RingF1, across: 0.022f, headH: 0.0105f, washerR: 0.0155f, washerH: 0.002f, studR: 0.006f, studH: 0.0015f);
            Gear.BoltCircle(m, M4Teeth, 0.226f, M4RingB0, across: 0.022f, headH: 0.010f, washerR: 0.0155f, washerH: 0.002f, facing: -1, studR: 0.006f, studH: 0.0015f);
            return m;
        }


        private static (double A, double R)[] m4Edge;

        /// <summary>The rings' toothed edge: its radius at angle a (radians), from the outline (wear maps).</summary>
        internal static double M4OutlineR(double a)
        {
            if (m4Edge == null)
            {
                var o = M4Outline(false);
                m4Edge = new (double, double)[o.Count];
                for (int i = 0; i < o.Count; i++) m4Edge[i] = (Math.Atan2(o[i].Y, o[i].X), o[i].Length());
            }
            double S = 2.0 * Math.PI / M4Teeth, d = ((a % S) + S) % S;
            if (d > S / 2) d -= S;
            for (int i = 0; i + 1 < m4Edge.Length; i++)
                if (d >= m4Edge[i].A && d <= m4Edge[i + 1].A)
                {
                    double t = (d - m4Edge[i].A) / Math.Max(1e-9, m4Edge[i + 1].A - m4Edge[i].A);
                    return m4Edge[i].R + (m4Edge[i + 1].R - m4Edge[i].R) * t;
                }
            return M4TipR;
        }
        /// <summary>One sector's outline, gap centre to gap centre with the tooth on angle 0 (vanilla): the round U gap
        /// (a 24.7 mm circle centred at r 286.3 mm), a short wall up to the shoulder, the shoulder, the flank, the pointed tip.</summary>
        private static List<Vector2> M4Outline(bool light)
        {
            double S = 2.0 * Math.PI / M4Teeth, g = -S / 2;
            var u = new Vector2((float)Math.Cos(g), (float)Math.Sin(g));
            var v = new Vector2(-u.Y, u.X);
            var c = u * M4GapC;
            Vector2 Arc(double f) => c + (-u * (float)Math.Cos(f) + v * (float)Math.Sin(f)) * M4GapRad;
            // The arc ends where it reaches r 0.2834 (vanilla).
            double lo = 0, hi = Math.PI;
            for (int i = 0; i < 50; i++) { double mid = (lo + hi) / 2; if (Arc(mid).Length() < 0.2834f) lo = mid; else hi = mid; }
            int k = light ? 4 : 10;
            Vector2 P(double r, double deg) { double a = deg * Math.PI / 180.0; return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            var half = new List<Vector2>(); var rad = new List<float>();
            for (int i = 0; i <= k; i++) { half.Add(Arc(lo * i / k)); rad.Add(0f); }
            rad[^1] = 0.002f;
            half.Add(P(0.3006, -8.41)); rad.Add(0.003f);
            half.Add(P(0.3083, -4.60)); rad.Add(0.004f);
            half.Add(P(0.3546, -1.74)); rad.Add(0.003f);
            half.Add(P(M4TipR, -0.41)); rad.Add(0.002f);
            // Mirror across angle 0 for the other half (the tip's centre point once).
            var pts = new List<Vector2>(half); var radii = new List<float>(rad);
            pts.Add(P(M4TipR, 0.0)); radii.Add(0f);
            for (int i = half.Count - 1; i >= 0; i--) { pts.Add(new Vector2(half[i].X, -half[i].Y)); radii.Add(rad[i]); }
            return Clean(Rounded(pts.ToArray(), radii.ToArray(), light ? 2 : 4));
        }
    }
}
