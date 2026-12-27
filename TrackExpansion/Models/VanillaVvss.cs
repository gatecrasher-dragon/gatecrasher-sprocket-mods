using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ VVSS road wheel

        /// <summary>vvssRoadwheel (VvssRoadwheel), built to the vanilla mesh's proportions: the small open-spoke bogie wheel.
        /// A tapered rubber tyre (shared rubber) between two 8 mm steel flanges on a rim base; a thin web 6 mm thick on the
        /// mid plane with five parallel-sided spokes 57 mm wide and five rounded windows; a fin along each spoke's centre on
        /// both faces, lowest mid-spoke and rising into the hub drum and the rim; a hub drum through the web and a tube
        /// running out to the faces, closed by a raised cap (user: no hole in the hub).</summary>
        internal static readonly Gear.Spec VvssSpec = new() { Name = "VVSS road wheel", Diameter = 0.560f, Width = 0.243f, Symmetry = 5, MirrorX = true };

        internal static Gear.Mesh VvssWheel() => VvssWheel(200, false);

        internal const float VvT = 0.003f, VvIn = 0.086f, VvBase = 0.2035f, VvSpokeHw = 0.0285f, VvWinIn = 0.095f, VvWinOut = 0.180f;
        internal const float VvFlange = 0.1215f, VvFlangeIn = 0.1115f, VvFlangeR = 0.228f, VvTyreX = 0.114f;

        /// <summary>`seg`: lathe segments (a multiple of 10). `light`: far-LOD build.</summary>
        internal static Gear.Mesh VvssWheel(int seg, bool light)
        {
            const float R = 0.280f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: its faces taper from the flanges (r 0.228) in to the tread (vanilla), corners rounded.
            var t = Rounded(new[]
            {
                new Vector2(-VvTyreX, 0.209f), new Vector2(-VvTyreX, VvFlangeR), new Vector2(-0.1015f, R), new Vector2(0.1015f, R),
                new Vector2(VvTyreX, VvFlangeR), new Vector2(VvTyreX, 0.209f),
            }, new[] { 0f, 0.004f, 0.007f, 0.007f, 0.004f, 0f }, light ? 2 : 3);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The rim, each side: the flange's top, outer face and underside, a step down to the rim base's bore, the bore in
            // to the web.
            var rim = Rounded(new[]
            {
                new Vector2(VvTyreX - 0.0005f, VvFlangeR), new Vector2(VvFlange, VvFlangeR), new Vector2(VvFlange, 0.210f),
                new Vector2(VvFlangeIn, 0.210f), new Vector2(VvFlangeIn, 0.2005f), new Vector2(0.0955f, 0.2025f), new Vector2(VvT, VvBase),
            }, new[] { 0f, 0.003f, 0.003f, 0.002f, 0.003f, 0.004f, 0f }, bend);
            rim = Clean(rim);
            Gear.Lathe(m, rim, seg);
            var rimBack = new List<Vector2>(rim); Gear.Flip(rimBack);
            Gear.Lathe(m, rimBack, seg);

            // The web: five spokes, five windows.
            Gear.Perforated(m, 5, VvssWindow(), VvIn,
                new Gear.DiscFace { X = _ => VvT, Slope = _ => 0f, ROut = VvBase + 0.001f, Facing = 1 },
                new Gear.DiscFace { X = _ => -VvT, Slope = _ => 0f, ROut = VvBase + 0.001f, Facing = -1 },
                seg / 5, light ? 4 : 10, light ? 2 : 4);

            // The spoke fins, front and back (vanilla: lowest mid-spoke, rising into the drum and the rim base).
            int st = light ? 8 : 22, arc = light ? 2 : 5;
            var fins = new Gear.Mesh { Current = Paint };
            Gear.Pattern(fins, 5, one => Rib(one, new[] { (0.088f, 0.0765f), (0.120f, 0.0650f), (0.147f, 0.0650f), (0.176f, 0.0770f), (0.2035f, 0.0960f) },
                                              0.0090f, 0.0070f, st, arc, false, _ => VvT));
            m.Append(fins, Matrix4x4.Identity);
            m.AppendMirrorX(fins);

            // The hub, each side: the drum, its face, the tube out to the wheel's face, the tube's end closed by a raised
            // cap (user: no hole).
            var hub = Rounded(new[]
            {
                new Vector2(0f, 0.091f), new Vector2(0.076f, 0.091f), new Vector2(0.076f, 0.068f), new Vector2(0.1175f, 0.068f),
                new Vector2(0.1175f, 0.049f), new Vector2(0.1205f, 0.046f), new Vector2(0.1205f, 0f),
            }, new[] { 0f, 0.004f, 0.004f, 0.003f, 0.0015f, 0.0015f, 0f }, bend);
            hub = Clean(hub);
            Gear.Lathe(m, hub, seg);
            var hubBack = new List<Vector2>(hub); Gear.Flip(hubBack);
            Gear.Lathe(m, hubBack, seg);
            return m;
        }

        /// <summary>The window between two spokes: its inner edge a chord against the drum, its sides 28.5 mm off the spokes'
        /// centre lines, its outer edge an arc at r 0.180; rounded corners.</summary>
        private static Func<double, double, Vector2> VvssWindow()
        {
            double half = Math.PI / 5;
            Vector2 Side(float r, int s) { double a = s * (half - Math.Asin(VvSpokeHw / r)); return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            Vector2 il = Side(0.103f, 1), ir = Side(0.103f, -1), ol = Side(0.168f, 1), or = Side(0.168f, -1);
            Vector2 im = new(VvWinIn, 0f), om = new(VvWinOut, 0f);
            var outline = Rounded(new[] { im, il, ol, om, or, ir, im }, new[] { 0f, 0.014f, 0.016f, 0.10f, 0.016f, 0.014f, 0f }, 10);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var q in outline) { lo = MathF.Min(lo, q.X); hi = MathF.Max(hi, q.X); }
            Vector2 c = new((lo + hi) / 2f, 0f);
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
