using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// M2 Bradley T161 track (design\bradley.md; refs design\reference\bradley\t161-shoe-ps748.jpg, the PS 748 track
    /// chart's T161 shoe, and t161-kit-ground-face.jpg): double pin, rubber bushed, Diehl type. Two cast shoe blocks side
    /// by side on the two pins, a gap between them for the centre connector. Each block: a flat raised running face on
    /// the wheel side with a lower step at its outer end (the pad bolt's nut on it), and a rounded-rectangle rubber pad
    /// on the ground side. Binocular end connectors at both edges and a centre connector carrying the guide horn join
    /// this link's rear pin to the next link's front pin; each end connector has a wedge bolt (nut on the wheel side).
    /// No published sizes: pitch and width as the T157I (152.4 x 533.4 mm) until a source turns up. Metres.
    /// </summary>
    internal static class T161
    {
        private const int Rubber = 1, Steel = 2;

        internal const float LinkPitch = 0.1524f, LinkWidth = 0.5334f;
        private const float PinGap = 0.084f;                              // the shoe's front pin to its rear pin
        private const float TubeR = 0.025f, PinR = 0.012f, BushR = 0.018f, EyeR = 0.025f;
        private const float ShoeIn = 0.040f, ShoeOut = 0.224f;            // each shoe block (|x|)
        private const float CentreHalf = 0.034f;                          // the centre connector (|x| up to)
        private const float EndIn = 0.228f, EndOut = 0.256f;              // the end connectors (|x|)
        private const float StepIn = 0.192f, StepTop = 0.018f;            // the lower step at the block's outer end
        private const float PadTop = 0.030f;                              // the running face
        private const float HoldBot = -0.022f, PadBot = -0.052f;          // the pad holder's and the rubber pad's ground faces
        private const float HornTip = 0.112f;

        internal const float LinkPinHeight = PadTop;
        internal const float LinkHornTip = HornTip;
        internal const float LinkGrouser = -PadBot;
        internal const float LinkThickness = PadTop - PadBot;
        internal const float LinkToothLength = HornTip - PadTop;

        private const float CastStep = 0.00125f;
        private const float Zc = -PinGap / 2f;                            // the shoe's middle
        private const float Zj = -(PinGap + LinkPitch) / 2f;              // the connectors' middle

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            int round = light ? 10 : 32;
            var m = new Gear.Mesh();
            // Sampling boxes kept off the grid planes of the flat faces (design\2s3.md).
            var cast = Cast.Mirrored(LinkField, new Vector3(0f, HoldBot - 0.0083f, -LinkPitch - 0.0313f), new Vector3(EndOut + 0.0033f, HornTip + 0.0063f, 0.0307f),
                                     CastStep, light ? 1800 : 9000, Steel, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(cast, Matrix4x4.Identity);
            var pad = Cast.Mirrored(PadField, new Vector3(0f, PadBot - 0.0043f, -PinGap - 0.0313f), new Vector3(ShoeOut + 0.0033f, HoldBot + 0.0063f, 0.0307f),
                                    CastStep, light ? 600 : 2600, Rubber, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(pad, Matrix4x4.Identity);

            var half = new Gear.Mesh { Current = Steel };
            foreach (float z in new[] { 0f, -PinGap })
                Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, PinR), new(LinkWidth / 2f - 0.0015f, PinR), new(LinkWidth / 2f, PinR - 0.0015f), new(LinkWidth / 2f, 0f) }, round / 2,
                           centre: new Vector3(0f, 0f, z));
            // Rubber bushings showing at both ends of each shoe block's tubes.
            half.Current = Rubber;
            foreach (float z in new[] { 0f, -PinGap })
            {
                Gear.Lathe(half, new List<Vector2> { new(ShoeOut, BushR), new(ShoeOut + 0.002f, BushR), new(ShoeOut + 0.003f, BushR - 0.001f), new(ShoeOut + 0.003f, PinR) }, round, centre: new Vector3(0f, 0f, z));
                var inner = new List<Vector2> { new(ShoeIn, BushR), new(ShoeIn - 0.002f, BushR), new(ShoeIn - 0.003f, BushR - 0.001f), new(ShoeIn - 0.003f, PinR) };
                inner.Reverse();
                Gear.Lathe(half, inner, round, centre: new Vector3(0f, 0f, z));
            }
            half.Current = Steel;
            // The end connector's wedge bolt: nut on the wheel side, a round cap on the ground side.
            Upright(half, new Vector3((EndIn + EndOut) / 2f, EyeR * 0.78f, Zj), nut: !light);
            Cap(half, new Vector3((EndIn + EndOut) / 2f, -EyeR * 0.78f, Zj), light);
            // The pad bolt's nut on the block's outer step.
            Upright(half, new Vector3(0.5f * (StepIn + ShoeOut) - 0.002f, StepTop, Zc), nut: !light);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);

            // To the game's frame: running face at y = 0, ground side up, the link centred on its pitch.
            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, PinGap / 2f) * Matrix4x4.CreateRotationZ(MathF.PI));   // the shoe centred on its two pins: the hinges fall mid-connector (user, 2026-12-29)
            return game;
        }

        private static readonly Vector2[] Dog = DogBone(-PinGap, -LinkPitch, EyeR, 12).ToArray();
        private static readonly Vector2[] HornOutline = Horn();

        private static float LinkField(Vector3 p) => MathF.Min(ShoeField(p), MathF.Min(EndField(p), CentreField(p)));

        /// <summary>One shoe block, +x half: the tubes, the web, the raised running face with its outer step, the pad
        /// holder.</summary>
        private static float ShoeField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(ShoeIn - 0.004f, HoldBot - 0.004f, -PinGap - TubeR - 0.004f), new Vector3(ShoeOut + 0.004f, PadTop + 0.004f, TubeR + 0.004f));
            if (bound > 0.006f) return bound;
            float tubes = MathF.Min(Cast.CylX(p, ShoeIn, ShoeOut, 0f, 0f, TubeR, 0.003f), Cast.CylX(p, ShoeIn, ShoeOut, 0f, -PinGap, TubeR, 0.003f));
            float web = Cast.Box(p, new Vector3(0.5f * (ShoeIn + ShoeOut), 0.004f, Zc), new Vector3(0.5f * (ShoeOut - ShoeIn), 0.012f, 0.5f * PinGap), 0.003f);
            float s = Cast.Union(tubes, web, 0.008f);
            // The raised running face, and the lower step at the outer end.
            float top = Cast.Box(p, new Vector3(0.5f * (ShoeIn + StepIn), 0.5f * PadTop + 0.002f, Zc), new Vector3(0.5f * (StepIn - ShoeIn), 0.5f * PadTop - 0.002f, 0.5f * PinGap + TubeR - 0.002f), 0.004f);
            float step = Cast.Box(p, new Vector3(0.5f * (StepIn + ShoeOut), 0.5f * StepTop + 0.002f, Zc), new Vector3(0.5f * (ShoeOut - StepIn), 0.5f * StepTop - 0.002f, 0.5f * PinGap + TubeR - 0.004f), 0.004f);
            s = Cast.Union(s, MathF.Min(top, step), 0.006f);
            // The pad holder under the block.
            float hold = Cast.Box(p, new Vector3(0.5f * (ShoeIn + ShoeOut), 0.5f * HoldBot, Zc), new Vector3(0.5f * (ShoeOut - ShoeIn), -0.5f * HoldBot, 0.5f * PinGap + TubeR - 0.004f), 0.004f);
            s = Cast.Union(s, hold, 0.006f);
            return MathF.Max(s, p.Y - PadTop);                             // flat at the running face
        }

        /// <summary>The end connector, +x half: a binocular link from this shoe's rear pin to the next one's front pin.</summary>
        private static float EndField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(EndIn, -EyeR, -LinkPitch - EyeR), new Vector3(EndOut, EyeR, -PinGap + EyeR));
            if (bound > 0.004f) return bound;
            return Cast.PrismX(p, Dog, EndIn, EndOut, 0.003f);
        }

        /// <summary>The centre connector, +x half: the same binocular shape across the middle, the guide horn on it.</summary>
        private static float CentreField(Vector3 p)
        {
            float bound = Cast.Bound(p, new Vector3(-0.001f, -EyeR, -LinkPitch - EyeR), new Vector3(CentreHalf, HornTip, -PinGap + EyeR));
            if (bound > 0.004f) return bound;
            float s = Cast.PrismX(p, Dog, -CentreHalf, CentreHalf, 0.004f);
            float horn = Cast.PrismX(p, HornOutline, -0.016f, 0.016f, 0.004f);
            return Cast.Union(s, horn, 0.010f);
        }

        /// <summary>The rubber pad, +x half: a rounded rectangle under each shoe block, its edges well rounded.</summary>
        private static float PadField(Vector3 p) =>
            Cast.Box(p, new Vector3(0.5f * (ShoeIn + ShoeOut) + 0.001f, 0.5f * (PadBot + HoldBot), Zc), new Vector3(0.5f * (ShoeOut - ShoeIn) - 0.006f, 0.5f * (HoldBot - PadBot) + 0.002f, 0.5f * PinGap + TubeR - 0.008f), 0.010f);

        /// <summary>The horn's outline in (z, y): a broad foot on the centre connector, flanks tapering to a round tip.</summary>
        private static Vector2[] Horn()
        {
            float seat = EyeR * 0.6f, baseHalf = 0.040f, tipR = 0.012f;
            float slope = MathF.Atan2(HornTip - seat, baseHalf - tipR);
            var horn = new List<Vector2> { new(Zj + baseHalf, seat) };
            horn.AddRange(Gear.Arc(new Vector2(Zj, HornTip - tipR), tipR, Math.PI / 2 - slope, Math.PI / 2 + slope, 8));
            horn.Add(new Vector2(Zj - baseHalf, seat));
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
            Gear.Bolt(b, Vector3.Zero, across: 0.019f, headH: nut ? 0.011f : 0.008f, washerR: 0f, washerH: 0f, studR: nut ? 0.006f : 0f, studH: nut ? 0.005f : 0f);
            m.Append(b, Matrix4x4.CreateRotationZ(MathF.PI / 2f) * Matrix4x4.CreateTranslation(p));
        }
    }
}
