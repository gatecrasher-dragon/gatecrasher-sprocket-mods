using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Comet sprocket

        /// <summary>cometSprocketWheel (Sprocket01), to the vanilla mesh's proportions (its maps: all painted steel). Two
        /// toothed plates 19 mm thick, 20 trapezoid teeth with flat gap floors, a round rivet under every tooth on each
        /// outer face; between them a pressed double cone, each cone pierced by eight oval holes, meeting at the hub; the hub
        /// with eight nuts each side, a raised bearing ring and a boss with a round grease plug.</summary>
        internal static readonly Gear.Spec CometSpec = new() { Name = "Comet sprocket", Diameter = 1.000f, Width = 0.200f, Symmetry = 4, Toothed = true };

        internal static Gear.Mesh Comet() => Comet(160, false);

        internal const int CometTeeth = 20;
        internal const float CometTipR = 0.500f, CometRootR = 0.4323f, CometBore = 0.335f, CometPlate = 0.094f, CometPlateT = 0.019f;
        internal const float CometHub = 0.026f, CometHubR = 0.215f, CometConeSlope = 0.5167f, CometConeT = 0.013f;

        /// <summary>The cones' outer surface: x at radius r (front side), straight from the hub to the plate.</summary>
        internal static float CometConeX(float r) => CometHub + (r - CometHubR) * CometConeSlope;

        /// <summary>`seg`: lathe segments (a multiple of 40). `light`: far-LOD build.</summary>
        internal static Gear.Mesh Comet(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;

            // The toothed plates.
            CometRing(m, CometPlate - CometPlateT, CometPlate, light);
            CometRing(m, -CometPlate, -CometPlate + CometPlateT, light);

            // Each plate's bore wall where the cone leaves it.
            Gear.Lathe(m, new List<Vector2> { new(CometPlate, CometBore), new(CometConeX(CometBore), CometBore) }, seg);
            Gear.Lathe(m, new List<Vector2> { new(-CometConeX(CometBore), CometBore), new(-CometPlate, CometBore) }, seg);

            // The pressed cones, eight oval holes in each.
            int n = seg / 8, edge = light ? 3 : 8, band = light ? 1 : 3;
            var hole = CometHole();
            Gear.Perforated(m, 8, hole, CometHubR,
                new Gear.DiscFace { X = r => CometConeX(r), Slope = _ => CometConeSlope, ROut = CometBore, Facing = 1 },
                new Gear.DiscFace { X = r => CometConeX(r) - CometConeT, Slope = _ => CometConeSlope, ROut = CometBore, Facing = -1 },
                n, edge, band);
            Gear.Perforated(m, 8, hole, CometHubR,
                new Gear.DiscFace { X = r => -(CometConeX(r) - CometConeT), Slope = _ => -CometConeSlope, ROut = CometBore, Facing = 1 },
                new Gear.DiscFace { X = r => -CometConeX(r), Slope = _ => -CometConeSlope, ROut = CometBore, Facing = -1 },
                n, edge, band);

            // The hub's rim between the cones, inside the sprocket.
            float xi = CometHub - CometConeT;
            Gear.Lathe(m, new List<Vector2> { new(-xi, CometHubR), new(xi, CometHubR) }, seg);

            // The hub's front (user: more detail): the flat face carrying the hub bolts; the hub barrel standing 14 mm proud,
            // its face with a turned groove; the dust cap's flange on it; the cap's drum up to a rounded shoulder; the crowned
            // top with a stamped ring; the grease nipple's boss and the nipple.
            var front = Rounded(new[]
            {
                new Vector2(CometHub, CometHubR), new Vector2(CometHub, 0.142f), new Vector2(0.040f, 0.136f), new Vector2(0.040f, 0.122f),
                new Vector2(0.0385f, 0.120f), new Vector2(0.0385f, 0.116f), new Vector2(0.040f, 0.114f), new Vector2(0.040f, 0.110f),
                new Vector2(0.046f, 0.110f), new Vector2(0.046f, 0.084f), new Vector2(0.048f, 0.080f), new Vector2(0.066f, 0.075f),
                new Vector2(0.068f, 0.048f), new Vector2(0.065f, 0.045f), new Vector2(0.065f, 0.038f), new Vector2(0.068f, 0.035f),
                new Vector2(0.069f, 0.016f), new Vector2(0.074f, 0.015f), new Vector2(0.074f, 0.007f), new Vector2(0.079f, 0.006f),
                new Vector2(0.079f, 0f),
            }, new[]
            {
                0f, 0.004f, 0.003f, 0.001f, 0.0008f, 0.0008f, 0.001f, 0.002f, 0.002f, 0.002f, 0.002f, 0.009f,
                0.002f, 0.0012f, 0.0012f, 0.002f, 0.002f, 0.0015f, 0.001f, 0.002f, 0f,
            }, bend);
            Gear.Lathe(m, Clean(front), seg);
            // The hub's back: the barrel's back end and a bearing cap on the flat face.
            var back = Rounded(new[]
            {
                new Vector2(-0.048f, 0f), new Vector2(-0.048f, 0.050f), new Vector2(-0.042f, 0.058f), new Vector2(-0.042f, 0.072f),
                new Vector2(-0.038f, 0.076f), new Vector2(-0.038f, 0.126f), new Vector2(-CometHub, 0.140f), new Vector2(-CometHub, CometHubR),
            }, new[] { 0f, 0.004f, 0.002f, 0.002f, 0.002f, 0.003f, 0.004f, 0f }, bend);
            Gear.Lathe(m, Clean(back), seg);

            // Eight hub bolts round the barrel, heads on the front and nuts on the back; eight bolts holding the dust cap;
            // a rivet under every tooth.
            Gear.BoltCircle(m, 8, 0.170f, CometHub, across: 0.032f, headH: 0.014f, washerR: 0.022f, washerH: 0.002f, studR: 0.008f, studH: 0.004f);
            Gear.BoltCircle(m, 8, 0.170f, -CometHub, across: 0.032f, headH: 0.014f, washerR: 0.022f, washerH: 0.002f, facing: -1, studR: 0.008f, studH: 0.005f);
            Gear.BoltCircle(m, 8, 0.0965f, 0.046f, across: 0.016f, headH: 0.008f, washerR: 0.0105f, washerH: 0.0015f, phase: Math.PI / 8, studR: 0.004f, studH: 0.002f);
            CometRivets(m, CometPlate, 1f, light);
            CometRivets(m, -CometPlate, -1f, light);
            return m;
        }


        /// <summary>The plates' toothed edge: its radius at angle a (radians), the flanks straight in angle (wear maps).</summary>
        internal static double CometOutlineR(double a)
        {
            double S = 360.0 / CometTeeth, d = Math.Abs(((a * 180.0 / Math.PI) % S + S) % S);
            if (d > S / 2) d = S - d;
            if (d <= 1.59) return CometTipR;
            if (d >= 4.5) return CometRootR;
            return CometTipR + (CometRootR - CometTipR) * (d - 1.59) / (4.5 - 1.59);
        }
        /// <summary>The oval holes: 64 mm across the cone's slope by 100 mm round it, centred at r 0.275.</summary>
        private static Func<double, double, Vector2> CometHole() => (ac, t) =>
        {
            const double at = 0.275, ar = 0.030, aT = 0.050;
            var u = new Vector2((float)Math.Cos(ac), (float)Math.Sin(ac));
            var v = new Vector2(-u.Y, u.X);
            return u * (float)(at + ar * Math.Cos(t)) + v * (float)(aT * Math.Sin(t));
        };

        /// <summary>One sector's tooth outline in the plate's plane, gap centre to gap centre, the tooth centred on angle 0:
        /// a flat gap floor, a rounded root, a straight flank, a flat tip with rounded corners.</summary>
        private static List<Vector2> CometOutline(bool light)
        {
            Vector2 P(double r, double deg) { double a = deg * Math.PI / 180.0; return new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a))); }
            double[] deg = { -9.0, -7.5, -6.0, -4.5, -1.59, -0.8, 0.0, 0.8, 1.59, 4.5, 6.0, 7.5, 9.0 };
            double[] rad = { CometRootR, CometRootR, CometRootR, CometRootR, CometTipR, CometTipR, CometTipR, CometTipR, CometTipR, CometRootR, CometRootR, CometRootR, CometRootR };
            var pts = new Vector2[deg.Length];
            for (int i = 0; i < deg.Length; i++) pts[i] = P(rad[i], deg[i]);
            return Clean(Rounded(pts, new[] { 0f, 0f, 0f, 0.012f, 0.006f, 0f, 0f, 0f, 0.006f, 0.012f, 0f, 0f, 0f }, light ? 2 : 5));
        }

        /// <summary>One toothed plate between faces x0 and x1.</summary>
        private static void CometRing(Gear.Mesh m, float x0, float x1, bool light) => ToothPlate(m, x0, x1, CometTeeth, CometOutline(light), CometBore, light);

        /// <summary>One toothed plate between faces x0 and x1: `teeth` sectors, each with `outline` (gap centre to gap centre,
        /// the tooth on angle 0), the plate's bore at radius `bore`.</summary>
        private static void ToothPlate(Gear.Mesh m, float x0, float x1, int teeth, List<Vector2> outline, float bore, bool light)
        {
            double S = 2.0 * Math.PI / teeth;
            Gear.Pattern(m, teeth, one =>
            {
                var o = outline;
                var poly = new List<Vector2>();
                int bn = light ? 3 : 6;
                for (int j = 0; j <= bn; j++) { double a = -S / 2 + S * j / bn; poly.Add(new((float)(bore * Math.Cos(a)), (float)(bore * Math.Sin(a)))); }
                for (int i = o.Count - 1; i >= 0; i--) poly.Add(o[i]);
                var tris = Gear.EarClip(poly);
                Vector3 V(float x, Vector2 p) => new(x, p.X, p.Y);
                foreach (var (x, s) in new[] { (x0, -1f), (x1, 1f) })
                {
                    var nn = Vector3.UnitX * s;
                    foreach (var (a, b, c) in tris)
                        one.Tri(V(x, a), V(x, b), V(x, c), nn, nn, nn, a, b, c, nn);
                }
                // The edge band: the tooth faces and gap floors, normals in the plate's plane.
                Vector3 N(int i)
                {
                    var t = o[Math.Min(i + 1, o.Count - 1)] - o[Math.Max(i - 1, 0)];
                    var nv = Vector3.Normalize(new Vector3(0f, t.Y, -t.X));
                    return Vector3.Dot(nv, V(0f, o[i])) < 0f ? -nv : nv;
                }
                float u = 0f;
                for (int i = 0; i + 1 < o.Count; i++)
                {
                    Vector3 na = N(i), nb = N(i + 1);
                    float u1 = u + Vector2.Distance(o[i], o[i + 1]);
                    var ow = Vector3.Normalize(na + nb);
                    one.Tri(V(x0, o[i]), V(x0, o[i + 1]), V(x1, o[i + 1]), na, nb, nb, new(u, 0f), new(u1, 0f), new(u1, x1 - x0), ow);
                    one.Tri(V(x0, o[i]), V(x1, o[i + 1]), V(x1, o[i]), na, nb, na, new(u, 0f), new(u1, x1 - x0), new(u, x1 - x0), ow);
                    u = u1;
                }
            });
        }

        /// <summary>A round rivet head under every tooth on a plate's outer face at x, facing s.</summary>
        private static void CometRivets(Gear.Mesh m, float x, float s, bool light)
        {
            var head = new Gear.Mesh { Current = Paint };
            int k = light ? 3 : 6;
            var p = new List<Vector2> { new(0f, 0.0095f) };
            for (int i = 1; i <= k; i++) { double a = 0.5 * Math.PI * i / k; p.Add(new Vector2(0.006f * (float)Math.Sin(a), 0.0095f * (float)Math.Cos(a))); }
            if (s < 0f) Gear.Flip(p);
            Gear.Lathe(head, p, light ? 8 : 16);
            for (int t = 0; t < CometTeeth; t++)
            {
                double a = 2.0 * Math.PI * t / CometTeeth;
                m.Append(head, Matrix4x4.CreateTranslation(x, 0.360f * (float)Math.Cos(a), 0.360f * (float)Math.Sin(a)));
            }
        }
    }
}
