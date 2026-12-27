using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Spoked road wheel

        /// <summary>spokedRoadwheel (SpokedRoadwheel), built to the vanilla model's form: a deep 120 mm rubber tyre between
        /// the flanges of a steel rim band; a web ring under the band carrying six broad spokes, cast as a dished disc 40 mm
        /// thick with six rounded windows, set deep at the back (user), curving out a little to the rim (user) and in to a flat mounting ring, a curved step between its edge and the rim (user); ten bolts
        /// hold it to a small hub drum with a domed cap (user).</summary>
        internal static readonly Gear.Spec SpokedSpec = new() { Name = "Spoked road wheel", Diameter = 1.000f, Width = 0.200f, Symmetry = 2 };

        internal static Gear.Mesh SpokedWheel() => SpokedWheel(240, false);

        /// <summary>The spoked disc's front face, set deep (user: the spoked dish at the back, as usual): 10 mm in front of
        /// the mid plane at the hub (r 0.150), sweeping back to its deepest, 50 mm behind it, three quarters of the way out,
        /// then curving gently out again to meet the web (r 0.335) about 43 mm behind it (user: curve out to the rim).</summary>
        internal static float SpokeFront(float r) { float s = (r - SpokeIn) / (SpokeOut - SpokeIn); return 0.010f - 0.060f * DishC * (s - s * s / 1.5f); }
        /// <summary>The front face's slope, dx/dr.</summary>
        internal static float SpokeSlope(float r) { float s = (r - SpokeIn) / (SpokeOut - SpokeIn); return -0.060f * DishC * (1f - s / 0.75f) / (SpokeOut - SpokeIn); }
        private const float DishC = 1f / 0.375f;
        private const float SpokeT = 0.040f, SpokeIn = 0.150f, SpokeOut = 0.335f;
        /// <summary>The curved step on the web's front face between the dish's edge and the rim band (user): it stands
        /// 20 mm forward of the dish edge, at r 0.349.</summary>
        internal const float StepX = 0.020f, StepR = 0.349f;

        /// <summary>`seg`: lathe segments (a multiple of 12). `light`: far-LOD build.</summary>
        internal static Gear.Mesh SpokedWheel(int seg, bool light)
        {
            const float H = 0.100f, R = 0.500f, Bore = 0.380f, Flange = 0.392f, In = 0.094f, Band = 0.366f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: 120 mm deep, sitting between the rim's flanges and over their tops, its faces sloping in to rounded
            // shoulders.
            var t = Rounded(new[]
            {
                new Vector2(-In, Bore), new Vector2(-In, Flange), new Vector2(-0.0995f, Flange + 0.001f), new Vector2(-0.092f, R),
                new Vector2(0.092f, R), new Vector2(0.0995f, Flange + 0.001f), new Vector2(In, Flange), new Vector2(In, Bore),
            }, new[] { 0f, 0f, 0.002f, 0.016f, 0.016f, 0.002f, 0f, 0f }, light ? 3 : 5);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The rim: the web's back face, the band's underside, the back flange, under the tyre, the front flange, the
            // band's underside and the web's front face, down to the spoked disc.
            var w = Rounded(new[]
            {
                new Vector2(SpokeFront(SpokeOut) - SpokeT, SpokeOut), new Vector2(SpokeFront(SpokeOut) - SpokeT, Band), new Vector2(-H, Band),
                new Vector2(-H, Flange), new Vector2(-In, Flange), new Vector2(-In, Bore), new Vector2(In, Bore), new Vector2(In, Flange),
                new Vector2(H, Flange), new Vector2(H, Band), new Vector2(SpokeFront(SpokeOut) + StepX, Band),
                new Vector2(SpokeFront(SpokeOut) + StepX, StepR), new Vector2(SpokeFront(SpokeOut), StepR), new Vector2(SpokeFront(SpokeOut), SpokeOut),
            }, new[] { 0f, 0.012f, 0.003f, 0.004f, 0f, 0f, 0f, 0f, 0.004f, 0.003f, 0.008f, 0.007f, 0.007f, 0f }, bend);
            Gear.Lathe(m, Clean(w), seg);

            // The spokes: a dished disc with six rounded windows.
            int edge = light ? 4 : 10, band = light ? 2 : 4;
            Gear.Perforated(m, 6, SpokeWindow(), SpokeIn,
                new Gear.DiscFace { X = SpokeFront, Slope = SpokeSlope, ROut = SpokeOut, Facing = 1 },
                new Gear.DiscFace { X = r => SpokeFront(r) - SpokeT, Slope = SpokeSlope, ROut = SpokeOut, Facing = -1 },
                seg / 6, edge, band);

            // The wheel's centre (user: a smaller hub, the wheel bolted to it by ten bolts): the spoked disc runs in to a flat
            // mounting ring, bolted to a small hub drum that stands forward with a domed cap. Behind, the drum back to a
            // shallow recess round its cap.
            var hb = Rounded(new[]
            {
                new Vector2(-0.097f, 0f), new Vector2(-0.097f, 0.080f), new Vector2(-H, 0.083f), new Vector2(-H, 0.092f),
                new Vector2(SpokeFront(SpokeIn) - SpokeT, 0.092f), new Vector2(SpokeFront(SpokeIn) - SpokeT, SpokeIn),
            }, new[] { 0f, 0.002f, 0.002f, 0.006f, 0.006f, 0f }, bend);
            Gear.Lathe(m, Clean(hb), seg);
            var hf = Rounded(new[]
            {
                new Vector2(SpokeFront(SpokeIn), SpokeIn), new Vector2(SpokeFront(SpokeIn), 0.088f), new Vector2(0.068f, 0.088f),
                new Vector2(0.068f, 0.076f), new Vector2(0.080f, 0.076f), new Vector2(0.080f, 0.068f),
            }, new[] { 0f, 0.005f, 0.005f, 0.002f, 0.004f, 0f }, bend);
            hf.AddRange(Spline(new[] { new Vector2(0.080f, 0.068f), new Vector2(0.087f, 0.055f), new Vector2(0.093f, 0.036f),
                                       new Vector2(0.096f, 0.018f), new Vector2(0.097f, 0f) }, light ? 2 : 5));
            Gear.Lathe(m, Clean(hf), seg);

            // Ten bolts round the mounting ring, holding the wheel to the hub.
            Gear.BoltCircle(m, 10, 0.121f, SpokeFront(SpokeIn), across: 0.026f, headH: 0.016f, washerR: 0.018f, washerH: 0.003f, phase: Math.PI / 10,
                            studR: 0.008f, studH: 0.008f);
            return m;
        }

        /// <summary>The window between two spokes, for <see cref="Gear.Perforated"/>: a nearly straight inner edge at r 0.19,
        /// sides parallel to the spokes (32 mm off their centre lines at the hub, 40 mm at the rim), and an outer edge
        /// rounding out to r 0.318; every corner rounded.</summary>
        private static Func<double, double, Vector2> SpokeWindow()
        {
            double half = Math.PI / 6;                                         // the spokes at +-30 degrees from the window
            Vector2 Side(float r, float hw, int s) { double a = s * (half - Math.Asin(hw / r)); return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            Vector2 il = Side(0.205f, 0.032f, 1), ir = Side(0.205f, 0.032f, -1), ol = Side(0.290f, 0.040f, 1), or = Side(0.290f, 0.040f, -1);
            Vector2 im = new(il.X, 0f), om = new(0.318f, 0f);
            var outline = Rounded(new[] { im, il, ol, om, or, ir, im }, new[] { 0f, 0.020f, 0.022f, 0.080f, 0.022f, 0.020f, 0f }, 10);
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
