using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------ Centred (Valentine) link

        /// <summary>centredTrackBeltSegment (mesh CenteredTrack), in the vanilla mesh's own frame and size: 1.0 wide, pitch
        /// 0.38 (the part's 380). Game frame: the running face at y = 0, the ground side +y, the horns toward -y; the pin at
        /// y = 0.06, z = -0.19, the next link's at z = +0.19. The Valentine's cast single-pin link, built to the vanilla
        /// proportions (user: base it on the vanilla model): a plate with a raised ground block, square ends, two cross
        /// bars on the ground face with cored pockets between; twin guide horns either side of the centre line, the road
        /// wheels running between them; two knuckles at the back, three at the front; a hex-headed pin. Its maps: bare steel.
        /// Detail sizes: one real mm is 1/356 (14 in track).</summary>
        internal const float CentredWidth = 1.000f, CentredPitch = 0.380f;

        private const float CtMm = 1f / 356f;
        private const float CtPinY = 0.060f, CtPinZ = -0.190f, CtKnuckleR = 0.040f, CtPinR = 0.017f, CtGap = 0.004f;

        internal static Gear.Mesh CentredLink() => CentredLink(false);

        internal static Gear.Mesh CentredLink(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * CtMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(CtField, new Vector3(0f, -0.180f - 0.0031f, -0.230f - 0.0029f), new Vector3(0.5f + 0.0027f, 0.110f + 0.0033f, 0.230f + 0.0021f),
                                     h, light ? 2800 : 10000, Steel, light ? 0.0005f : 0.00040f, light ? 0.90f : 0.978f);
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.5f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the back knuckles (and the next link's front ones), a hex head at each end.
            var half = new Gear.Mesh { Current = Steel };
            Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, CtPinR), new(0.352f, CtPinR), new(0.352f, 0f) }, round, centre: new Vector3(0f, CtPinY, CtPinZ));
            var head = new Gear.Mesh { Current = Steel };
            var hp = new List<Vector2> { new(0.351f, 0f), new(0.351f, 0.029f), new(0.371f, 0.029f), new(0.376f, 0.022f), new(0.376f, 0f) };
            Gear.Lathe(head, hp, 6, centre: new Vector3(0f, CtPinY, CtPinZ));
            half.Append(head, Matrix4x4.Identity);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>A horn: front (x, y) outline (x ≥ 0 side, the inner face steep, the outer flared) and side (z, y).</summary>
        private static readonly Vector2[] CtHornFront =
        {
            new(0.098f, 0.020f), new(0.302f, 0.020f), new(0.300f, 0f), new(0.250f, -0.022f), new(0.218f, -0.050f), new(0.196f, -0.085f), new(0.180f, -0.125f),
            new(0.167f, -0.180f), new(0.136f, -0.180f), new(0.130f, -0.125f), new(0.124f, -0.070f), new(0.113f, -0.028f), new(0.100f, 0f),
        };
        private static readonly Vector2[] CtHornSide =
        {
            new(-0.100f, 0.020f), new(0.100f, 0.020f), new(0.096f, -0.060f), new(0.088f, -0.110f), new(0.070f, -0.155f), new(0.042f, -0.180f),
            new(-0.042f, -0.180f), new(-0.070f, -0.155f), new(-0.088f, -0.110f), new(-0.096f, -0.060f),
        };

        /// <summary>The casting over x ≥ 0 (game frame).</summary>
        private static float CtField(Vector3 p)
        {
            float mm = CtMm, ax = p.X;
            // The plate, full width, its corners eased; the ground block on it, full width and square-ended (user: no
            // diagonal cuts at the ends).
            float plate = Cast.Box(p, new Vector3(0f, 0.035f, 0f), new Vector3(0.5f, 0.035f, 0.150f), 9f * mm);
            float block = Cast.Box(p, new Vector3(0f, 0.070f, 0f), new Vector3(0.5f, 0.040f, 0.150f), 11f * mm);
            float s = Cast.Union(plate, block, 6f * mm);

            // Cored pockets on the ground face between the two cross bars (z ±0.11..0.15): one in the middle, one each side
            // skewed with the casting's draft, leaving cross webs at x ≈ 0.05 and 0.25, and one in each solid end.
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0f, 0.126f, 0f), new Vector3(0.036f, 0.044f, 0.104f), 8f * mm), 5f * mm);
            var sk = new Vector3(ax - 0.165f - p.Z * 0.12f, p.Y, p.Z);
            s = Cast.Cut(s, Cast.Box(sk, new Vector3(0f, 0.126f, 0f), new Vector3(0.068f, 0.044f, 0.104f), 8f * mm), 5f * mm);
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.300f, 0.126f, 0f), new Vector3(0.022f, 0.034f, 0.080f), 8f * mm), 4f * mm);
            // Both outer ends of the ground face shaved down by a pocket's depth, outboard of the end pockets.
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.500f, 0.132f, 0f), new Vector3(0.150f, 0.050f, 0.300f), 0f), 8f * mm);

            // The knuckles: at the back (the pin's end, z = -0.19) one in the middle and one at each side; at the front two
            // between them, taking the next link's pin.
            float k = Cast.CylX(p, -0.080f + CtGap, 0.080f - CtGap, CtPinY, CtPinZ, CtKnuckleR, 7f * mm);
            k = MathF.Min(k, Cast.CylX(p, 0.240f + CtGap, 0.350f, CtPinY, CtPinZ, CtKnuckleR, 7f * mm));
            k = MathF.Min(k, Cast.CylX(p, 0.080f + CtGap, 0.240f - CtGap, CtPinY, -CtPinZ, CtKnuckleR, 7f * mm));
            s = Cast.Union(s, k, 9f * mm);

            // The guide horn, tapering in both views, a cored pocket in each side face.
            float hf = Cast.PrismZ(p, CtHornFront, -0.2f, 0.2f, 9f * mm);
            float hs = Cast.PrismX(p, CtHornSide, 0f, 0.4f, 9f * mm);
            float horn = -Cast.Union(-hf, -hs, 9f * mm);
            var hz = new Vector3(ax, p.Y, MathF.Abs(p.Z));
            horn = Cast.Cut(horn, Cast.Box(hz, new Vector3(0.158f, -0.090f, 0.100f), new Vector3(0.022f, 0.034f, 0.030f), 6f * mm), 4f * mm);
            s = Cast.Union(s, horn, 12f * mm);

            // Flush: the running face back to its plane outside the horns, the ends to the width.
            s = -Cast.Union(-s, MathF.Max(p.Y, MathF.Min(ax - 0.09f, 0.31f - ax)), 1.5f * mm);
            s = -Cast.Union(-s, 0.5f - ax, 1.5f * mm);

            // The bores.
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, CtPinY, CtPinZ, CtPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, CtPinY, -CtPinZ, CtPinR + 0.0015f, 0f));
            return s;
        }
    }
}
