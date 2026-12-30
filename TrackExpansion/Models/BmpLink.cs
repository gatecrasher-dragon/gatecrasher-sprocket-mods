using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// BMP-1 track (design\bmp.md, refs design\reference\bmp): double pin with rubber-bushed pins, as the T-64 (user:
    /// "not unlike T-64, but double toothed"). The cast shoe is two pin tubes joined by a web, a raised running pad on
    /// the wheel side between two guide horns that stand near the shoe's ends (their outer faces hollowed), and a channel
    /// between the tubes on the ground side, with a bar grouser along each tube and a lug across both at each end. Binocular end
    /// connectors on both sides, each with a wedge bolt (nut on the wheel side, cap on the ground side). Width 300 mm
    /// (Soviet manual via HMVF); the pitch is estimated from the references. Metres.
    /// </summary>
    internal static class Bmp
    {
        private const int Rubber = 1, Steel = 2;

        internal const float LinkPitch = 0.100f, LinkWidth = 0.300f;
        private const float PinGap = 0.056f;                         // the shoe's front pin to its rear pin
        private const float TubeR = 0.019f, PinR = 0.009f, BushR = 0.014f, EyeR = 0.019f;
        private const float ShoeOut = 0.118f, EndIn = 0.122f, EndOut = 0.1475f;   // eye rings out to 150 mm
        private const float PadTop = 0.023f;                          // the running pad, 4 mm above the tube tops
        private const float HornIn = 0.089f, HornOut = 0.111f;        // the horns across the belt

        internal const float LinkPinHeight = PadTop;
        internal const float LinkHornTip = 0.095f;
        internal const float LinkGrouser = 0.027f;                    // grouser face below the pin line
        internal const float LinkThickness = PadTop + LinkGrouser;
        internal const float LinkToothLength = LinkHornTip - PadTop;

        private const float CastStep = 0.00125f;

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            int round = light ? 10 : 32;
            float zJoint = -(PinGap + LinkPitch) / 2f;
            var m = new Gear.Mesh();
            // Sampling box kept off the grid planes of the flat faces (design\2s3.md).
            var cast = Cast.Mirrored(LinkField, new Vector3(0f, -0.0313f, -LinkPitch - 0.0254f), new Vector3(EndOut + 0.006f, LinkHornTip + 0.006f, 0.0247f),
                                     CastStep, light ? 1400 : 8000, Steel, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(cast, Matrix4x4.Identity);

            var half = new Gear.Mesh { Current = Steel };
            foreach (float z in new[] { 0f, -PinGap })
                Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, PinR), new(LinkWidth / 2f - 0.0015f, PinR), new(LinkWidth / 2f, PinR - 0.0015f), new(LinkWidth / 2f, 0f) }, round / 2,
                           centre: new Vector3(0f, 0f, z));
            half.Current = Rubber;
            foreach (float z in new[] { 0f, -PinGap })
                Gear.Lathe(half, new List<Vector2> { new(ShoeOut, BushR), new(ShoeOut + 0.002f, BushR), new(ShoeOut + 0.003f, BushR - 0.001f), new(ShoeOut + 0.003f, PinR) }, round, centre: new Vector3(0f, 0f, z));
            half.Current = Steel;
            // The end connector's wedge bolt: nut on the wheel side, a round cap on the ground side.
            Upright(half, new Vector3((EndIn + EndOut) / 2f, EyeR * 0.78f, zJoint), nut: !light);
            Cap(half, new Vector3((EndIn + EndOut) / 2f, -EyeR * 0.78f, zJoint), light);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);

            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, PinGap / 2f) * Matrix4x4.CreateRotationZ(MathF.PI));   // the shoe centred on its two pins: the hinges fall mid-connector (user, 2026-12-29)
            return game;
        }

        private static readonly Vector2[] Dog = DogBone(-PinGap, -LinkPitch, EyeR, 12).ToArray();
        private static readonly Vector2[] HornOutline = Horn();

        private static float LinkField(Vector3 p) => MathF.Min(ShoeField(p), EndField(p));

        private static float ShoeField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(0f, -0.030f, -PinGap - 0.024f), new Vector3(ShoeOut + 0.003f, LinkHornTip + 0.002f, 0.024f));
            if (bound > 0.004f) return bound;
            float zc = -PinGap / 2f;
            float tubes = MathF.Min(Cast.CylX(p, -0.01f, ShoeOut, 0f, 0f, TubeR, 0.004f), Cast.CylX(p, -0.01f, ShoeOut, 0f, -PinGap, TubeR, 0.004f));
            float web = Cast.Box(p, new Vector3(0f, 0.004f, zc), new Vector3(ShoeOut - 0.004f, 0.010f, PinGap / 2f), 0.003f);   // ground side 6 mm above the pin line
            float s = Cast.Union(tubes, web, 0.010f);
            // The running pad between the horns.
            s = Cast.Union(s, Cast.Box(p, new Vector3(0f, PadTop - 0.006f, zc), new Vector3(0.080f, 0.006f, PinGap / 2f + 0.010f), 0.004f), 0.006f);
            // Ground side: a bar grouser along each tube, and a lug across both tubes at each end.
            foreach (float z in new[] { 0f, -PinGap })
                s = Cast.Union(s, Cast.Box(p, new Vector3(0f, -LinkGrouser + 0.006f, z), new Vector3(0.050f, 0.006f, 0.008f), 0.003f), 0.008f);
            s = Cast.Union(s, Cast.Box(p, new Vector3(0.105f, -LinkGrouser + 0.008f, zc), new Vector3(0.007f, 0.008f, PinGap / 2f + 0.012f), 0.003f), 0.008f);
            // The horns, their outer faces hollowed.
            float horn = Cast.PrismX(p, HornOutline, HornIn, HornOut, 0.004f);
            horn = Cast.Cut(horn, Cast.Box(p, new Vector3(HornOut + 0.002f, 0.046f, zc), new Vector3(0.005f, 0.020f, 0.014f), 0.004f), 0.003f);
            return Cast.Union(s, horn, 0.010f);
        }

        private static float EndField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(EndIn, -EyeR, -LinkPitch - EyeR), new Vector3(EndOut, EyeR, -PinGap + EyeR));
            if (bound > 0.004f) return bound;
            float s = Cast.PrismX(p, Dog, EndIn, EndOut, 0.003f);
            foreach (float z in new[] { -PinGap, -LinkPitch })
                s = Cast.Union(s, Cast.CylX(p, EndOut - 0.005f, EndOut + 0.0025f, 0f, z, 0.014f, 0.0015f), 0.003f);
            return s;
        }

        /// <summary>The horn's outline in (z, y): a broad foot over both tubes, flanks tapering to a round tip.</summary>
        private static Vector2[] Horn()
        {
            float zc = -PinGap / 2f, seat = 0.012f, baseHalf = 0.036f, tipR = 0.011f;
            float slope = MathF.Atan2(LinkHornTip - seat, baseHalf - tipR);
            var horn = new List<Vector2> { new(zc + baseHalf, seat) };
            horn.AddRange(Gear.Arc(new Vector2(zc, LinkHornTip - tipR), tipR, Math.PI / 2 - slope, Math.PI / 2 + slope, 8));
            horn.Add(new Vector2(zc - baseHalf, seat));
            return horn.ToArray();
        }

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

        private static void Cap(Gear.Mesh m, Vector3 p, bool light)
        {
            var c = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0f, 0.0095f), new(0.003f, 0.0095f) };
            int n = light ? 2 : 8;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.003f + 0.003f * (float)Math.Sin(a), 0.0095f * (float)Math.Cos(a)));
            }
            Gear.Lathe(c, prof, light ? 10 : 32);
            m.Append(c, Matrix4x4.CreateRotationZ(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(p));
        }

        private static void Upright(Gear.Mesh m, Vector3 p, bool nut)
        {
            var b = new Gear.Mesh { Current = Steel };
            Gear.Bolt(b, Vector3.Zero, across: 0.017f, headH: nut ? 0.011f : 0.008f, washerR: 0f, washerH: 0f, studR: nut ? 0.0055f : 0f, studH: nut ? 0.005f : 0f);
            m.Append(b, Matrix4x4.CreateRotationZ(MathF.PI / 2f) * Matrix4x4.CreateTranslation(p));
        }
    }
}
