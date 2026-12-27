using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------ BT track link

        /// <summary>btTrackBeltSegmentModel (meshes btTrackHorn, alternating with btTrackBlank), in the vanilla meshes' own
        /// frame and size: 1.04 wide, pitch 0.70 (the part's 700). Game frame: the running face at y = 0, the ground side +y,
        /// the horn toward -y; the pin at y = 0.075, z = +0.35, the next link's at z = -0.35. The Christie track: a broad cast
        /// plate, a raised bar along each edge, two front knuckles, three rear (one in the middle); a diamond boss each side
        /// on the ground face; the guide horn link and the plain link alternate, the plain one with a window in the middle.
        /// Detail sizes: one real mm is 1.04/260 (260 mm track).</summary>
        internal const float BtWidth = 1.040f, BtPitch = 0.700f;

        private const float BtMm = 1.04f / 260f;
        private const float BtPinY = 0.075f, BtPinZ = 0.350f, BtKnuckleR = 0.075f, BtPinR = 0.028f, BtGap = 0.006f;

        internal static Gear.Mesh BtHornLink() => BtLink(true, false);
        internal static Gear.Mesh BtBlankLink() => BtLink(false, false);
        internal static Gear.Mesh BtHornLink(bool light) => BtLink(true, light);
        internal static Gear.Mesh BtBlankLink(bool light) => BtLink(false, light);

        internal static Gear.Mesh BtLink(bool horn, bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * BtMm;
            var m = new Gear.Mesh();
            Func<Vector3, float> field = horn ? p => BtField(p, true) : p => BtField(p, false);
            var body = Cast.Mirrored(field, new Vector3(0f, (horn ? -0.300f : 0f) - 0.0031f, -0.425f - 0.0029f), new Vector3(0.52f + 0.0027f, 0.150f + 0.0033f, 0.425f + 0.0021f),
                                     h, light ? 3200 : 11000, Steel, light ? 0.0006f : 0.00046f, light ? 0.90f : 0.978f);
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.52f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the front knuckles (and the next link's rear ones), a domed head each end.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0.0005f, 0f), new(0.0005f, BtPinR), new(0.500f, BtPinR), new(0.500f, 0.040f), new(0.504f, 0.040f) };
            int n = light ? 2 : 6;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.504f + (0.5195f - 0.504f) * (float)Math.Sin(a), 0.040f * (float)Math.Cos(a)));
            }
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, BtPinY, BtPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The edge bars' section (z, y) at the front; the rear's is its mirror in z.</summary>
        private static readonly Vector2[] BtBarSection = { new(0.215f, 0f), new(0.290f, 0f), new(0.290f, 0.150f), new(0.250f, 0.150f), new(0.215f, 0.080f) };
        /// <summary>The horn: side (z, y) and front (x, y) outlines.</summary>
        private static readonly Vector2[] BtHornSide =
        {
            new(-0.235f, 0.02f), new(0.235f, 0.02f), new(0.220f, -0.060f), new(0.185f, -0.165f), new(0.135f, -0.235f), new(0.075f, -0.278f),
            new(0f, -0.300f), new(-0.075f, -0.278f), new(-0.135f, -0.235f), new(-0.185f, -0.165f), new(-0.220f, -0.060f),
        };
        private static readonly Vector2[] BtHornFront = { new(-0.046f, 0.02f), new(0.046f, 0.02f), new(0.026f, -0.300f), new(-0.026f, -0.300f) };

        /// <summary>The casting over x ≥ 0 (game frame).</summary>
        private static float BtField(Vector3 p, bool horn)
        {
            float mm = BtMm, ax = p.X;
            // The plate: a broad casting, its ground face flat.
            float plate = Cast.Box(p, new Vector3(0f, 0.0375f, 0f), new Vector3(0.52f, 0.0375f, 0.255f), 3f * mm);
            // The edge bars across the full width, front and rear.
            float bars = MathF.Min(Cast.PrismX(p, BtBarSection, -0.52f, 0.52f, 3f * mm),
                                   Cast.PrismX(new Vector3(p.X, p.Y, -p.Z), BtBarSection, -0.52f, 0.52f, 3f * mm));
            float s = Cast.Union(plate, bars, 6f * mm);

            // The knuckles: two at the front, three behind (the middle one across the centre line).
            float k = Cast.CylX(p, 0.100f + BtGap, 0.300f - BtGap, BtPinY, BtPinZ, BtKnuckleR, 5f * mm);
            k = MathF.Min(k, Cast.CylX(p, -0.100f + BtGap, 0.100f - BtGap, BtPinY, -BtPinZ, BtKnuckleR, 5f * mm));
            k = MathF.Min(k, Cast.CylX(p, 0.300f + BtGap, 0.700f, BtPinY, -BtPinZ, BtKnuckleR, 5f * mm));
            s = Cast.Union(s, k, 8f * mm);

            // A diamond boss each side on the ground face.
            var d = new Vector3((ax - 0.300f + p.Z) * 0.7071f, p.Y, (p.Z - ax + 0.300f) * 0.7071f);
            float diamond = Cast.Box(d, new Vector3(0f, 0.080f, 0f), new Vector3(0.030f, 0.020f, 0.030f), 3f * mm);
            s = Cast.Union(s, diamond, 5f * mm);
            // Shallow cored recesses on the ground face either side of the boss.
            foreach (float cx in new[] { 0.150f, 0.430f })
                s = Cast.Cut(s, Cast.Box(p, new Vector3(cx, 0.085f, -0.02f), new Vector3(0.055f, 0.022f, 0.120f), 10f * mm), 3f * mm);

            if (horn)
            {
                // The guide horn, tapering in both views, a shallow cored pocket in each face.
                float hs = Cast.PrismX(p, BtHornSide, -0.1f, 0.1f, 5f * mm);
                float hf = Cast.PrismZ(p, BtHornFront, -0.3f, 0.3f, 4f * mm);
                float hornField = -Cast.Union(-hs, -hf, 5f * mm);
                hornField = Cast.Cut(hornField, Cast.Box(p, new Vector3(0.040f, -0.150f, 0f), new Vector3(0.012f, 0.070f, 0.110f), 12f * mm), 3f * mm);
                s = Cast.Union(s, hornField, 14f * mm);
            }
            else
            {
                // The window through the middle, its top edges chamfered into a funnel.
                s = Cast.Cut(s, Cast.Box(p, new Vector3(0f, 0.04f, 0f), new Vector3(0.072f, 0.12f, 0.125f), 4f * mm), 2f * mm);
                s = Cast.Cut(s, Cast.Box(p, new Vector3(0f, 0.11f, 0f), new Vector3(0.105f, 0.06f, 0.165f), 20f * mm), 4f * mm);
            }

            // Flush: the running face back to its plane, the ends to the width.
            s = -Cast.Union(-s, horn ? MathF.Max(p.Y, 0.12f - ax) : p.Y, 1.5f * mm);
            s = -Cast.Union(-s, 0.52f - ax, 1.5f * mm);

            // The bores; a counterbore for the pin heads at the outer rear knuckles' ends.
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, BtPinY, BtPinZ, BtPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, BtPinY, -BtPinZ, BtPinR + 0.0015f, 0f));
            return s;
        }
    }
}
