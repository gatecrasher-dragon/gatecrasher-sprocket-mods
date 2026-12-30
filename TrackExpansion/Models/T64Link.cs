using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class T64
    {
        // T-64 track (refs 03, 04, link-clay-35..37): double pin with rubber-bushed pins. Three castings per link, made
        // with the cast-shape modeller (Cast.cs) so every joint is filleted and every edge rounded (user, 2026-12-22):
        //  - the shoe: pin bosses front and rear; a plate between them, swept up into the bosses, with a round hole; along
        //    both ends a raised rail with a flared lip, its top dipping between ends that stand up as ears past the bosses;
        //    on the ground side a C grouser bridging the body (long bar under the front boss, wall along the inner end, short
        //    bar under the rear boss) and a small grouser under the rear boss toward the outer end (user, ref 38);
        //  - the end connector: binocular, raised rings round the pin ends;
        //  - the centre connector with the single guide horn.
        // Pins, rubber bushes and the wedge bolts are separate parts, as on the real track. The track reads aggressive, all
        // gripping edges (user). Faked as one game link per shoe, as the T80E1 (design\m26-pershing.md): the shoe plus the
        // connectors on its rear pin.
        internal const float LinkPitch = 0.137f, LinkWidth = 0.540f;
        private const float PinGap = 0.087f;                       // the shoe's own front pin to its rear pin
        private const float BossR = 0.024f, PinR = 0.012f, EyeR = 0.022f, BushR = 0.0175f;
        private const float NotchHalf = 0.036f, ShoeOut = 0.228f, EndIn = 0.233f, EndOut = 0.266f;
        private const float HoleR = 0.016f;
        private const float PadTop = 0.032f;                        // the running face: the rail tops

        internal const float LinkPinHeight = PadTop;
        internal const float LinkHornTip = 0.110f;
        internal const float LinkGrouser = 0.040f;                   // grouser face below the pin line
        internal const float LinkThickness = PadTop + LinkGrouser;
        internal const float LinkToothLength = LinkHornTip - PadTop;

        private const float CastStep = 0.00125f;                     // the modeller's grid: 1.25 mm

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            int round = light ? 10 : 32;
            float zJoint = -(PinGap + LinkPitch) / 2f;
            var m = new Gear.Mesh();

            // The castings, meshed as one mirrored field (they never touch, so each stays its own solid).
            var shoe = Cast.Mirrored(LinkField, new Vector3(0f, -0.046f, -0.166f), new Vector3(0.272f, 0.114f, 0.045f), CastStep,
                                     light ? 1800 : 11000, Steel, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(shoe, Matrix4x4.Identity);

            var half = new Gear.Mesh { Current = Steel };
            // The pins, out to the end connectors' faces.
            foreach (float z in new[] { 0f, -PinGap })
                Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, PinR), new(LinkWidth / 2f - 0.0015f, PinR), new(LinkWidth / 2f, PinR - 0.0015f), new(LinkWidth / 2f, 0f) }, round / 2,
                           centre: new Vector3(0f, 0f, z));
            // Rubber bushes showing at both ends of each boss.
            half.Current = Rubber;
            foreach (float z in new[] { 0f, -PinGap })
            {
                Gear.Lathe(half, new List<Vector2> { new(ShoeOut, BushR), new(ShoeOut + 0.002f, BushR), new(ShoeOut + 0.003f, BushR - 0.001f), new(ShoeOut + 0.003f, PinR) }, round, centre: new Vector3(0f, 0f, z));
                Gear.Lathe(half, new List<Vector2> { new(NotchHalf - 0.003f, PinR), new(NotchHalf - 0.003f, BushR - 0.001f), new(NotchHalf - 0.002f, BushR), new(NotchHalf, BushR) }, round, centre: new Vector3(0f, 0f, z));
            }
            half.Current = Steel;
            // The end connector's wedge bolt.
            // No bolt heads on the ground face: a round cap there, the nut on the wheel side (user, 2026-12-22).
            Upright(half, new Vector3((EndIn + EndOut) / 2f, EyeR * 0.78f, zJoint), 1, nut: !light);
            Cap(half, new Vector3((EndIn + EndOut) / 2f, -EyeR * 0.78f, zJoint), light);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            Cap(m, new Vector3(0f, -EyeR * 0.78f, zJoint), light);   // the centre bolt's nut is under the horn

            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, PinGap / 2f) * Matrix4x4.CreateRotationZ(MathF.PI));   // the shoe centred on its two pins: the hinges fall mid-connector (user, 2026-12-29)
            return game;
        }

        private static readonly Vector2[] Dog = DogBone(-PinGap, -LinkPitch, EyeR, 12).ToArray();
        private static readonly Vector2[] HornOutline = Horn();
        // Grouser sections: a bar under a pin boss (z, y), and the C's wall bridging the bosses at the shoe's inner end (x, y).
        private static Vector2[] PinBar(float z) => new Vector2[] { new(z - 0.020f, -0.006f), new(z + 0.020f, -0.006f), new(z + 0.009f, -LinkGrouser), new(z - 0.009f, -LinkGrouser) };
        private static readonly Vector2[] FrontBar = PinBar(0f), RearBar = PinBar(-PinGap);
        private static readonly Vector2[] Wall =
        {
            new(NotchHalf + 0.001f, -0.006f), new(NotchHalf + 0.026f, -0.006f), new(NotchHalf + 0.017f, -LinkGrouser), new(NotchHalf + 0.001f, -LinkGrouser),
        };

        /// <summary>The link's castings as one field over x ≥ 0 (build frame: +y toward the wheels, the shoe's pins at
        /// z = 0 and z = -PinGap).</summary>
        private static float LinkField(Vector3 p) => MathF.Min(ShoeField(p), MathF.Min(EndField(p), CentreField(p)));

        private static float ShoeField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(0.030f, -0.044f, -0.110f), new Vector3(0.232f, 0.036f, 0.024f));
            if (bound > 0.004f) return bound;
            float zc = -PinGap / 2f, xc = (NotchHalf + ShoeOut) / 2f;
            float bosses = MathF.Min(Cast.CylX(p, NotchHalf, ShoeOut, 0f, 0f, BossR, 0.005f), Cast.CylX(p, NotchHalf, ShoeOut, 0f, -PinGap, BossR, 0.005f));
            float plate = Cast.Box(p, new Vector3(xc, 0.002f, zc), new Vector3(0.090f, 0.012f, 0.034f), 0.004f);   // wheel side at 14 mm
            float s = Cast.Union(bosses, plate, 0.012f);                                   // the plate sweeps up into the bosses
            foreach (var (x, lipX, lipH) in new[] { (NotchHalf + 0.009f, NotchHalf + 0.010f, 0.013f), (ShoeOut - 0.009f, ShoeOut - 0.011f, 0.012f) })
            {
                float rail = Cast.Box(p, new Vector3(x, 0.010f, zc), new Vector3(0.009f, 0.022f, 0.0615f), 0.004f);
                float lip = Cast.Box(p, new Vector3(lipX, 0.028f, zc), new Vector3(lipH, 0.004f, 0.0615f), 0.002f);
                s = Cast.Union(s, Cast.Union(rail, lip, 0.004f), 0.016f);                        // big curved walls inside the rails
            }
            // The rail tops dip between their ends, which stand up as ears over the bosses.
            s = Cast.Cut(s, Cast.CylX(p, 0.020f, 0.250f, PadTop + 0.077f, zc, 0.083f, 0f), 0.004f);   // 6 mm dip
            // Grousers on the strong parts of the casting (user, 2026-12-22, ref link-clay-38): a C bridging the body, its
            // long bar under the front boss, its wall along the inner end, its short bar under the rear boss; and a small
            // grouser under the rear boss toward the outer end. The middle stays clear round the hole.
            float c = Cast.PrismX(p, FrontBar, NotchHalf + 0.001f, xc, 0.005f);   // out to the hole's centreline (user)
            c = Cast.Union(c, Cast.PrismZ(p, Wall, -PinGap, 0f, 0.005f), 0.010f);
            c = Cast.Union(c, Cast.PrismX(p, RearBar, NotchHalf + 0.001f, NotchHalf + 0.080f, 0.005f), 0.010f);
            s = Cast.Union(s, c, 0.008f);
            // The C's wall is turned out between the bars: a round scoop across its ground face (user, 2026-12-22).
            s = Cast.Cut(s, Cast.CylX(p, NotchHalf - 0.006f, NotchHalf + 0.032f, -LinkGrouser + 0.012f - 0.029f, zc, 0.029f, 0f), 0.004f);
            s = Cast.Union(s, Cast.PrismX(p, RearBar, ShoeOut - 0.075f, ShoeOut - 0.020f, 0.005f), 0.008f);
            return Cast.Cut(s, Cast.CylY(p, xc, zc, HoleR), 0.007f);   // a wide round edge on the hole
        }

        private static float EndField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(EndIn, -EyeR, -LinkPitch - EyeR), new Vector3(0.270f, EyeR, -PinGap + EyeR));
            if (bound > 0.004f) return bound;
            float s = Cast.PrismX(p, Dog, EndIn, EndOut, 0.003f);
            foreach (float z in new[] { -PinGap, -LinkPitch })
                s = Cast.Union(s, Cast.CylX(p, EndOut - 0.006f, EndOut + 0.003f, 0f, z, 0.017f, 0.0015f), 0.003f);
            return s;
        }

        private static float CentreField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(-0.031f, -EyeR, -LinkPitch - EyeR), new Vector3(0.031f, LinkHornTip, -PinGap + EyeR));
            if (bound > 0.004f) return bound;
            return Cast.Union(Cast.PrismX(p, Dog, -0.030f, 0.030f, 0.003f), Cast.PrismX(p, HornOutline, -0.016f, 0.016f, 0.003f), 0.010f);
        }

        /// <summary>The guide horn's outline in (z, y): a broad foot inside the centre connector, flanks tapering to a
        /// round tip.</summary>
        private static Vector2[] Horn()
        {
            float zJoint = -(PinGap + LinkPitch) / 2f, seat = 0.008f, baseHalf = 0.036f, tipR = 0.012f;
            float slope = MathF.Atan2(LinkHornTip - seat, baseHalf - tipR);
            var horn = new List<Vector2> { new(zJoint + baseHalf, seat) };
            horn.AddRange(Gear.Arc(new Vector2(zJoint, LinkHornTip - tipR), tipR, Math.PI / 2 - slope, Math.PI / 2 + slope, 8));   // tangent to both flanks
            horn.Add(new Vector2(zJoint - baseHalf, seat));
            return horn.ToArray();
        }

        /// <summary>A binocular connector's outline in (z, y): eyes round the two pins and a waist between them.</summary>
        private static List<Vector2> DogBone(float zFront, float zBack, float r, int arc)
        {
            var o = new List<Vector2>();
            double h = Math.PI / 2;
            float mid = (zFront + zBack) / 2f, waist = r * 0.78f;
            o.AddRange(Gear.Arc(new Vector2(zFront, 0f), r, -h, h, arc));
            o.Add(new Vector2(mid, waist));
            o.AddRange(Gear.Arc(new Vector2(zBack, 0f), r, h, 3 * h, arc));
            o.Add(new Vector2(mid, -waist));
            return o;
        }

        /// <summary>A round cap on the ground face over a bolt end: a short drum with a domed top, facing -y.</summary>
        private static void Cap(Gear.Mesh m, Vector3 p, bool light)
        {
            var c = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0f, 0.0105f), new(0.0035f, 0.0105f) };
            prof.AddRange(Dome(light));
            Gear.Lathe(c, prof, light ? 10 : 32);
            m.Append(c, Matrix4x4.CreateRotationZ(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(p));
        }

        /// <summary>The cap's dome in (x, r): from the drum's top edge, a low spherical crown 3.5 mm high.</summary>
        private static IEnumerable<Vector2> Dome(bool light)
        {
            int n = light ? 2 : 8;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                yield return new Vector2(0.0035f + 0.0035f * (float)Math.Sin(a), 0.0105f * (float)Math.Cos(a));
            }
        }

        /// <summary>A bolt standing along y (facing +1: head up toward the wheels, -1: down toward the ground).</summary>
        private static void Upright(Gear.Mesh m, Vector3 p, int facing, bool nut = false)
        {
            var b = new Gear.Mesh { Current = Steel };
            Gear.Bolt(b, Vector3.Zero, across: 0.020f, headH: nut ? 0.013f : 0.010f, washerR: 0f, washerH: 0f, studR: nut ? 0.0065f : 0f, studH: nut ? 0.005f : 0f);
            var rot = Matrix4x4.CreateRotationZ(facing > 0 ? MathF.PI / 2f : -MathF.PI / 2f);
            m.Append(b, rot * Matrix4x4.CreateTranslation(p));
        }
    }
}
