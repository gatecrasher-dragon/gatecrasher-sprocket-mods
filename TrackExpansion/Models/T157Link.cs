using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// M2 Bradley T157I "Bigfoot" track (design\bradley.md; ref design\reference\bradley\t157i-exploded-isogroup.jpg,
    /// ISO Group's exploded T157I shoe; 152.4 mm pitch, 533.4 mm wide, 180.7 mm high from the pad to the horn tip).
    /// Single pin, rubber bushed. The shoe is an open cast frame: on the front edge two long knuckle tubes with a gap at
    /// the centre; on the rear edge a centre knuckle and a square end block at each end (the pin's nuts sit on them);
    /// rails at the ends join the edges. Neighbours interleave: one link's rear centre knuckle in the next one's front
    /// gap, its end blocks outboard of the next one's front tubes. The guide horn stands on the rear centre knuckle.
    /// The Bigfoot pad: a thick rubber block on a steel backing plate filling the frame's opening, held by a stud with a
    /// nut in front of the horn; its ground face a T (a wide block and a tab toward the pin edge; user's photo, t157i-ground-face.jpg). The end legs are deep and slanted, a window through each. Metres.
    /// </summary>
    internal static class T157
    {
        private const int Rubber = 1, Steel = 2;

        internal const float LinkPitch = 0.1524f, LinkWidth = 0.5334f;
        private const float KnR = 0.030f, PinR = 0.015f;                  // knuckle and pin radii
        private const float FrontIn = 0.050f, FrontOut = 0.205f;          // the front tubes (|x|)
        private const float RearCentre = 0.044f;                          // the rear centre knuckle (|x| up to)
        private const float BlockIn = 0.211f, BlockOut = 0.255f;          // the rear end blocks (|x|)
        private const float Opening = 0.183f;                             // the frame's opening, |x| up to
        private const float PadTop = KnR;                                 // the running face: the tubes' tops
        private const float PlateTop = -0.026f, PlateBot = -0.034f;       // the pad's steel backing plate
        private const float HornTip = 0.110f;                             // above the pin line
        private const float PadBot = HornTip - 0.1807f;                   // the pad's ground face (180.7 mm overall)
        private const float HornHalf = 0.016f;

        internal const float LinkPinHeight = PadTop;
        internal const float LinkHornTip = HornTip;
        internal const float LinkGrouser = -PadBot;
        internal const float LinkThickness = PadTop - PadBot;
        internal const float LinkToothLength = HornTip - PadTop;

        private const float CastStep = 0.00125f;
        private const float Zr = -LinkPitch;                              // the rear edge (the pin's line)

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            var m = new Gear.Mesh();
            // Sampling boxes kept off the grid planes of the flat faces (design\2s3.md).
            var shoe = Cast.Mirrored(ShoeField, new Vector3(0f, -0.0503f, Zr - 0.0384f), new Vector3(BlockOut + 0.0033f, HornTip + 0.0063f, 0.0367f),
                                     CastStep, light ? 1800 : 9000, Steel, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(shoe, Matrix4x4.Identity);
            var pad = Cast.Mirrored(PadField, new Vector3(0f, PadBot - 0.0043f, -0.1587f), new Vector3(0.1863f, PlateBot + 0.0043f, -0.0187f),
                                    CastStep, light ? 500 : 2400, Rubber, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(pad, Matrix4x4.Identity);

            int round = light ? 10 : 32;
            var half = new Gear.Mesh { Current = Steel };
            // The pin along the rear edge, the full width, a nut on each end block.
            Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, PinR), new(BlockOut, PinR), new(BlockOut, 0f) }, round / 2, centre: new Vector3(0f, 0f, Zr));
            Gear.Bolt(half, new Vector3(BlockOut, 0f, Zr), across: 0.028f, headH: LinkWidth / 2f - BlockOut, washerR: 0f, washerH: 0f);
            // Rubber bushings showing at both faces of the front tubes.
            half.Current = Rubber;
            Gear.Lathe(half, new List<Vector2> { new(FrontOut - 0.001f, KnR - 0.007f), new(FrontOut + 0.002f, KnR - 0.007f), new(FrontOut + 0.003f, KnR - 0.008f), new(FrontOut + 0.003f, PinR) }, round);
            var inner = new List<Vector2> { new(FrontIn + 0.001f, KnR - 0.007f), new(FrontIn - 0.002f, KnR - 0.007f), new(FrontIn - 0.003f, KnR - 0.008f), new(FrontIn - 0.003f, PinR) };
            inner.Reverse();
            Gear.Lathe(half, inner, round);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);

            // The pad's stud nut, on the deck in front of the horn (between the wheels) (on the axis: not mirrored).
            var nut = new Gear.Mesh { Current = Steel };
            Gear.Bolt(nut, Vector3.Zero, across: 0.030f, headH: 0.020f, washerR: 0.022f, washerH: light ? 0f : 0.003f, studR: 0.009f, studH: light ? 0f : 0.008f);
            m.Append(nut, Matrix4x4.CreateRotationZ(MathF.PI / 2f) * Matrix4x4.CreateTranslation(0f, PadTop, -0.068f));

            // To the game's frame: running face at y = 0, ground side up, the link centred on its pitch.
            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, LinkPitch / 2f) * Matrix4x4.CreateRotationZ(MathF.PI));
            return game;
        }

        private static readonly Vector2[] HornOutline = Horn();

        /// <summary>The shoe frame, +x half (mirrored), with the pad's backing plate cast in.</summary>
        private static float ShoeField(Vector3 p)
        {
            // Front tubes; rear centre knuckle and end blocks.
            // Knuckles flattened on top (user: the inside face flat, so the road wheels roll smoothly): a 36 mm
            // round cut off at the running face, leaving a 40 mm flat.
            float s = Cast.CylX(p, FrontIn, FrontOut, 0f, 0f, KnR + 0.006f, 0.004f);
            s = MathF.Min(s, Cast.CylX(p, -0.010f, RearCentre, 0f, Zr, KnR + 0.006f, 0.004f));
            s = MathF.Min(s, Cast.Box(p, new Vector3(0.5f * (BlockIn + BlockOut), 0f, Zr), new Vector3(0.5f * (BlockOut - BlockIn), KnR, KnR + 0.002f), 0.008f));
            // The end legs (user's photo, t157i-ground-face.jpg): deep, down to the ground side, their outer faces
            // slanting from the end blocks in to the front tubes' ends, a rectangular window through each: the sprocket tooth slot (user).
            float leg = Cast.Box(p, new Vector3(0.5f * (Opening + BlockOut) - 0.001f, -0.007f, 0.5f * Zr), new Vector3(0.5f * (BlockOut - Opening) + 0.001f, 0.037f, 0.5f * LinkPitch), 0.005f);
            float slant = (p.X - (FrontOut + 0.018f + (BlockOut - FrontOut - 0.018f) * Math.Clamp(-p.Z / LinkPitch, 0f, 1f))) * 0.93f;
            leg = MathF.Max(leg, slant);
            s = Cast.Union(s, leg, 0.010f);
            // The rear centre knuckle reaches forward into the opening as the horn's seat.
            s = Cast.Union(s, Cast.Box(p, new Vector3(0f, -0.004f, Zr + 0.030f), new Vector3(RearCentre, 0.020f, 0.032f), 0.005f), 0.010f);
            // The pad's backing plate across the opening (a T: the tab toward the pin edge, under the centre knuckle).
            float plate = Cast.Box(p, new Vector3(0f, 0.5f * (PlateTop + PlateBot), -0.076f), new Vector3(Opening + 0.003f, 0.5f * (PlateTop - PlateBot), 0.048f), 0.002f);
            plate = MathF.Min(plate, Cast.Box(p, new Vector3(0f, 0.5f * (PlateTop + PlateBot) - 0.004f, Zr + 0.022f), new Vector3(0.075f, 0.5f * (PlateTop - PlateBot), 0.016f), 0.002f));
            s = Cast.Union(s, plate, 0.004f);
            // The deck: the opening closed on the wheel side, flush with the knuckles' flats, clear of the neighbours'
            // knuckles at both edges.
            s = MathF.Min(s, Cast.Box(p, new Vector3(0.100f, 0.5f * (PadTop + PlateTop), 0.5f * Zr), new Vector3(0.115f, 0.5f * (PadTop - PlateTop), 0.5f * LinkPitch - 0.034f), 0.003f));
            // Everything cut flat at the running face (no fillet swells above it); the tooth slots cut through; then the horn.
            s = MathF.Max(s, p.Y - PadTop);
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.2085f, 0f, 0.5f * Zr - 0.0005f), new Vector3(0.0135f, 0.080f, 0.0415f), 0f), 0.004f);
            // The guide horn on the rear centre knuckle.
            s = Cast.Union(s, Cast.PrismX(p, HornOutline, -HornHalf, HornHalf, 0.004f), 0.010f);
            return s;
        }

        /// <summary>The rubber pad, +x half: a thick block under the backing plate, its ground face a T: the wide block
        /// across the opening and a tab toward the pin edge; every edge well rounded.</summary>
        private static float PadField(Vector3 p)
        {
            float yc = 0.5f * (PadBot + PlateBot), yh = 0.5f * (PlateBot - PadBot) + 0.001f;
            float block = Cast.Box(p, new Vector3(0f, yc, -0.076f), new Vector3(0.180f, yh, 0.048f), 0.010f);
            float tongue = Cast.Box(p, new Vector3(0f, yc - 0.002f, Zr + 0.022f), new Vector3(0.075f, yh - 0.002f, 0.020f), 0.008f);
            return Cast.Union(block, tongue, 0.010f);
        }

        /// <summary>The horn's outline in (z, y): a broad foot on the rear knuckle, flanks tapering to a round tip.</summary>
        private static Vector2[] Horn()
        {
            float seat = 0.010f, zc = Zr + 0.022f, baseHalf = 0.040f, tipR = 0.013f;
            float slope = MathF.Atan2(HornTip - seat, baseHalf - tipR);
            var horn = new List<Vector2> { new(zc + baseHalf, seat) };
            horn.AddRange(Gear.Arc(new Vector2(zc, HornTip - tipR), tipR, Math.PI / 2 - slope, Math.PI / 2 + slope, 8));
            horn.Add(new Vector2(zc - baseHalf, seat));
            return horn.ToArray();
        }
    }
}
