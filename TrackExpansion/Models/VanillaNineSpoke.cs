using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Nine-spoke wheel

        /// <summary>spokedWheel (Idler00), built to the vanilla model's form: all steel, no rubber. A painted steel tyre 32 mm thick (user: no rubber, so a thin rim)
        /// 198 mm wide over a rim band; nine cast spokes, widening toward the rim, set deep (dish rule) and curving out a
        /// little to the rim; a hub with nine bolts round a boss and a round axle cap.</summary>
        internal static readonly Gear.Spec NineSpokeSpec = new() { Name = "Spoked wheel", Diameter = 1.000f, Width = 0.198f, Symmetry = 9 };

        internal static Gear.Mesh NineSpokeWheel() => NineSpokeWheel(216, false);

        private const float NsT = 0.052f, NsIn = 0.150f, NsOut = 0.393f;

        /// <summary>The spokes' front face: 10 mm in front of the mid plane at the hub (r 0.150), back to its deepest 42 mm
        /// behind it three quarters of the way out, curving out again to meet the rim (r 0.393) 36 mm behind it.</summary>
        internal static float NineSpokeFront(float r) { float s = (r - NsIn) / (NsOut - NsIn); return 0.010f - 0.0518f * DishC * (s - s * s / 1.5f); }
        private static float NineSpokeSlope(float r) { float s = (r - NsIn) / (NsOut - NsIn); return -0.0518f * DishC * (1f - s / 0.75f) / (NsOut - NsIn); }

        /// <summary>`seg`: lathe segments (a multiple of 9). `light`: far-LOD build.</summary>
        internal static Gear.Mesh NineSpokeWheel(int seg, bool light)
        {
            const float H = 0.099f, R = 0.500f, Lip = 0.468f, Band = 0.432f, Face = 0.076f, Cove = 0.030f;
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 3 : 8;
            float back = NineSpokeFront(NsOut) - NsT, front = NineSpokeFront(NsOut);

            // The tyre and rim, one steel ring: the rim's back face, the tyre's back face, the tread, the tyre's front face
            // and its lip, the rim's front face, the band's underside.
            var w = Rounded(new[]
            {
                new Vector2(back, NsOut), new Vector2(back, Lip), new Vector2(-H, Lip), new Vector2(-H, R), new Vector2(H, R),
                new Vector2(H, Lip), new Vector2(Face, Lip), new Vector2(Face, Band), new Vector2(front + Cove, Band),
            }, new[] { 0f, 0.004f, 0.002f, 0.012f, 0.012f, 0.002f, 0.004f, 0.006f, 0f }, light ? 3 : 5);
            // The step from the band down to the spokes (user: curved): a 30 mm cove, then the flange the spokes are cast into.
            int cs = light ? 5 : 14;
            for (int i = 1; i <= cs; i++)
            {
                double a = 0.5 * Math.PI * i / cs;
                w.Add(new Vector2(front + Cove - Cove * (float)Math.Sin(a), Band - Cove + Cove * (float)Math.Cos(a)));
            }
            w.Add(new Vector2(front, NsOut));
            Gear.Lathe(m, Clean(w), seg);

            // The spokes: a deep cast disc 52 mm thick with nine windows.
            int edge = light ? 4 : 10, band = light ? 2 : 4;
            Gear.Perforated(m, 9, NineSpokeWindow(), NsIn,
                new Gear.DiscFace { X = NineSpokeFront, Slope = NineSpokeSlope, ROut = NsOut, Facing = 1 },
                new Gear.DiscFace { X = r => NineSpokeFront(r) - NsT, Slope = NineSpokeSlope, ROut = NsOut, Facing = -1 },
                seg / 9, edge, band);

            // The hub. Behind: a short drum to a flat back face with a shallow recess at the centre.
            var hb = Rounded(new[]
            {
                new Vector2(-0.074f, 0f), new Vector2(-0.074f, 0.052f), new Vector2(-0.082f, 0.058f), new Vector2(-0.082f, NsIn),
                new Vector2(NineSpokeFront(NsIn) - NsT, NsIn),
            }, new[] { 0f, 0.003f, 0.003f, 0.006f, 0f }, bend);
            Gear.Lathe(m, Clean(hb), seg);
            // In front: a chamfer up to the bolt face, a boss, and the round axle cap with its bore.
            var hf = Rounded(new[]
            {
                new Vector2(NineSpokeFront(NsIn), NsIn), new Vector2(0.034f, 0.124f), new Vector2(0.040f, 0.120f),
                new Vector2(0.040f, 0.050f), new Vector2(0.076f, 0.050f), new Vector2(0.078f, 0.034f), new Vector2(0.097f, 0.032f),
                new Vector2(0.099f, 0.024f), new Vector2(0.099f, 0.015f), new Vector2(0.088f, 0.015f), new Vector2(0.088f, 0f),
            }, new[] { 0f, 0.006f, 0.004f, 0.005f, 0.004f, 0.003f, 0.003f, 0.002f, 0.001f, 0.001f, 0f }, bend);
            Gear.Lathe(m, Clean(hf), seg);

            // Nine bolts on the hub face, one on each spoke's line.
            Gear.BoltCircle(m, 9, 0.088f, 0.040f, across: 0.028f, headH: 0.018f, washerR: 0.020f, washerH: 0.004f,
                            studR: 0.008f, studH: 0.009f);
            return m;
        }

        /// <summary>The window between two of the nine spokes: a nearly straight inner edge at r 0.170, sides parallel to the
        /// spokes (16 mm off their centre lines near the hub, 27 mm at the rim), the outer edge rounding out to r 0.383.</summary>
        private static Func<double, double, Vector2> NineSpokeWindow()
        {
            double half = Math.PI / 9;
            Vector2 Side(float r, float hw, int s) { double a = s * (half - Math.Asin(hw / r)); return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            Vector2 il = Side(0.176f, 0.016f, 1), ir = Side(0.176f, 0.016f, -1), ol = Side(0.352f, 0.027f, 1), or = Side(0.352f, 0.027f, -1);
            Vector2 im = new(0.170f, 0f), om = new(0.383f, 0f);
            var outline = Rounded(new[] { im, il, ol, om, or, ir, im }, new[] { 0f, 0.010f, 0.014f, 0.060f, 0.014f, 0.010f, 0f }, 10);
            Vector2 c = new((im.X + om.X) / 2f, 0f);
            return (ac, t) =>
            {
                var d = new Vector2((float)Math.Cos(t), (float)Math.Sin(t));
                float best = float.MaxValue;
                for (int i = 0; i + 1 < outline.Count; i++)
                {
                    Vector2 a = outline[i] - c, e = outline[i + 1] - outline[i];
                    float den = d.X * e.Y - d.Y * e.X;
                    if (MathF.Abs(den) < 1e-12f) continue;
                    float s = (a.X * e.Y - a.Y * e.X) / den, u = (a.X * d.Y - a.Y * d.X) / den;
                    if (s > 0f && u >= -1e-6f && u <= 1f + 1e-6f && s < best) best = s;
                }
                var p = c + d * best;
                float ca = (float)Math.Cos(ac), sa = (float)Math.Sin(ac);
                return new Vector2(p.X * ca - p.Y * sa, p.X * sa + p.Y * ca);
            };
        }
    }
}
