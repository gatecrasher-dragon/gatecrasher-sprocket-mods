using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// 2S3 Akatsiya track (design\2s3.md, refs design\reference\2s3): single pin, one-piece cast links. Width 482 mm and
    /// 115 links over 14.375 m of track (Wikipedia), so a 125 mm pitch. The knuckles interleave: each link carries the
    /// centre and both end knuckles on its front pin and two knuckles between them on its rear pin; the body is notched
    /// round the neighbours' knuckles. The ground face is a rim round three deep pockets; the single guide horn stands in
    /// the middle of the running face. Made with the cast-shape modeller (Cast.cs), every joint filleted. Metres.
    /// </summary>
    internal static class S2S3
    {
        private const int Steel = 2;

        internal const float LinkPitch = 0.125f, LinkWidth = 0.482f;
        private const float PinR = 0.011f, BossR = 0.024f, EndBossR = 0.026f;
        // Knuckle spans across the belt (x ≥ 0 half): front pin centre and end, rear pin between them; 3 mm gaps.
        private const float CentreOut = 0.052f, RearIn = 0.055f, RearOut = 0.150f, EndIn = 0.153f, EndOut = 0.233f;
        private const float BodyOut = 0.198f;                        // the pocketed body's end
        private const float Notch = 0.031f;                          // notch depth from a pin line, for a neighbour's knuckle
        private const float PadTop = 0.024f;                          // the running face, flush with the boss tops
        private const float Ground = 0.036f;                          // the rim's ground face below the pin line
        private const float Floor = 0.002f;                           // pocket floors below the pin line: 34 mm deep

        internal const float LinkPinHeight = PadTop;
        internal const float LinkHornTip = PadTop + 0.085f;
        internal const float LinkThickness = PadTop + Ground;
        internal const float LinkToothLength = LinkHornTip - PadTop;

        private const float CastStep = 0.00125f;

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            int round = light ? 10 : 32;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(LinkField, new Vector3(0f, -Ground - 0.0063f, -LinkPitch - 0.0354f), new Vector3(EndOut + 0.006f, LinkHornTip + 0.006f, 0.035f),
                                     CastStep, light ? 1600 : 9000, Steel, light ? 0.0008f : 0.00012f, light ? 0.80f : 0.978f);
            m.Append(body, Matrix4x4.Identity);

            // The pin, on the front pin line, with a washer and a domed head at each end (the same both sides).
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0005f, 0f), new(0.0005f, PinR), new(EndOut, PinR), new(EndOut, 0.016f), new(EndOut + 0.003f, 0.016f), new(EndOut + 0.003f, 0.012f),
            };
            int n = light ? 2 : 8;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(EndOut + 0.003f + (LinkWidth / 2f - EndOut - 0.003f) * (float)Math.Sin(a), 0.012f * (float)Math.Cos(a)));
            }
            Gear.Lathe(half, prof, round, centre: Vector3.Zero);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);

            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, LinkPitch / 2f) * Matrix4x4.CreateRotationZ(MathF.PI) * Matrix4x4.CreateRotationY(MathF.PI));   // turned end for end: it ran backwards in game (user, 2026-12-28)
            return game;
        }

        private static readonly Vector2[] HornOutline = Horn();

        /// <summary>The casting over x ≥ 0 (build frame: +y toward the wheels, the front pin at z = 0, the rear at -LinkPitch).</summary>
        private static float LinkField(Vector3 p)
        {
            const float P = LinkPitch;
            float yMid = (PadTop - Ground) / 2f, yHalf = (PadTop + Ground) / 2f;
            // The body: its plan outline (notched round the neighbours' knuckles) between the running face and the rim.
            float slab = MathF.Abs(p.Y - yMid) - yHalf;
            float s = -Cast.Union(-Plan(p.X, p.Z), -slab, 0.008f);   // smooth intersection: rounded edges

            // Deep pockets in the ground face: the body's own outline inset by the rim, walls sloping in toward the
            // floor. The inner walls slant (RibFront, RibRear), so the centre pocket narrows from the front pin
            // to the rear and no two walls are parallel (user, 2026-12-22). The knuckles
            // go back in afterward, so the pockets run up to them.
            if (p.Y < -Floor + 0.02f)
            {
                float depth = MathF.Max(p.Y + Ground, 0f);
                float pocket = Plan(p.X, p.Z) + 0.007f + depth * 0.45f;
                float rib = Segment(p.X, p.Z, RibFront, RibRear) - (0.006f + depth * 0.45f);
                pocket = Cast.Cut(pocket, rib, 0.006f);
                pocket = -Cast.Union(-pocket, -(p.Y + Floor), 0.006f);
                s = Cast.Cut(s, pocket, 0.003f);
            }

            // The end braces (refs): an angled web on the ground face of each end arm, from the body out under the end
            // knuckle, its edge falling from the rim's face to the knuckle.
            {
                var bp = new Vector2(p.X, p.Z); var ab = BraceOut - BraceIn;
                float t = Math.Clamp(Vector2.Dot(bp - BraceIn, ab) / ab.LengthSquared(), 0f, 1f);
                float edge = -Ground + t * (Ground - EndBossR + 0.006f);
                float web = MathF.Max(Vector2.Distance(bp, BraceIn + ab * t) - 0.007f, edge - p.Y);
                web = MathF.Max(web, p.Y);
                s = Cast.Union(s, web, 0.008f);
            }

            // The knuckles, filleted into the body.
            float k = MathF.Min(Cast.CylX(p, -0.01f, CentreOut, 0f, 0f, BossR, 0.004f), Cast.CylX(p, EndIn, EndOut, 0f, 0f, EndBossR, 0.004f));
            k = MathF.Min(k, Cast.CylX(p, RearIn, RearOut, 0f, -P, BossR, 0.004f));
            s = Cast.Union(s, k, 0.008f);

            // The guide horn in the middle of the running face.
            return Cast.Union(s, Cast.PrismX(p, HornOutline, -0.014f, 0.014f, 0.003f), 0.010f);
        }

        /// <summary>The body's outline in plan (x, z), as a distance: the box between the pins, notched round the
        /// neighbours' knuckles (at the front their rear knuckle, at the rear their centre and end knuckles).</summary>
        private static float Plan(float x, float z)
        {
            const float P = LinkPitch, deep = 0.06f;
            var q = new Vector3(x, 0f, z);
            float s = Cast.Box(q, new Vector3(0f, 0f, -P / 2f), new Vector3(BodyOut, 1f, P / 2f), 0f);
            // The ends taper: the body's rear corner is cut back on the diagonal toward the end knuckle, an arm out to it.
            var a = EndTaperRear; var d = Vector2.Normalize(EndTaperFront - a);
            float side = (x - a.X) * d.Y - (z - a.Y) * d.X;            // > 0 outside the taper
            s = Cast.Cut(s, -side, 0.012f);
            s = Cast.Cut(s, Cast.Box(q, new Vector3((CentreOut + EndIn) / 2f, 0f, -Notch + deep), new Vector3((EndIn - CentreOut) / 2f, 1f, deep), 0f), 0.012f);
            s = Cast.Cut(s, Cast.Box(q, new Vector3(0f, 0f, -P + Notch - deep), new Vector3(RearIn, 1f, deep), 0f), 0.012f);
            return Cast.Cut(s, Cast.Box(q, new Vector3(RearOut + 0.1f, 0f, -P + Notch - deep), new Vector3(0.1f, 1f, deep), 0f), 0.012f);
        }

        // The inner wall (plan x, z), run through the whole body: the centre pocket is wide at the front pin and narrows
        // toward the rear, between the neighbour's centre knuckle and this link's rear knuckles; each side pocket
        // widens toward the rear over its rear knuckle (refs, user 2026-12-22).
        private static readonly Vector2 RibFront = new(0.100f, 0.020f), RibRear = new(0.044f, -LinkPitch - 0.020f);
        // The end taper's line: from the rear notch's outer wall out to the body's end beside the end knuckle.
        private static readonly Vector2 EndTaperRear = new(0.172f, -LinkPitch + Notch), EndTaperFront = new(BodyOut, -0.040f);

        // The end brace's line (plan x, z): from the end arm's inner corner out to the end knuckle's outer end.
        private static readonly Vector2 BraceIn = new(0.178f, -0.072f), BraceOut = new(0.228f, -0.008f);

        private static float Segment(float x, float z, Vector2 a, Vector2 b)
        {
            var p = new Vector2(x, z); var ab = b - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>The horn's outline in (z, y): a broad foot on the running face, flanks tapering to a round tip.</summary>
        private static Vector2[] Horn()
        {
            float zc = -LinkPitch / 2f, seat = PadTop - 0.006f, baseHalf = 0.032f, tipR = 0.010f;
            float slope = MathF.Atan2(LinkHornTip - seat, baseHalf - tipR);
            var horn = new List<Vector2> { new(zc + baseHalf, seat) };
            horn.AddRange(Gear.Arc(new Vector2(zc, LinkHornTip - tipR), tipR, Math.PI / 2 - slope, Math.PI / 2 + slope, 8));
            horn.Add(new Vector2(zc - baseHalf, seat));
            return horn.ToArray();
        }
    }
}
