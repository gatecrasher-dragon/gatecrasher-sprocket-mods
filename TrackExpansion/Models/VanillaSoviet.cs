using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------- Soviet link

        /// <summary>sovietTrackSegment ("Late Soviet"), rebuilt from scratch after the IS-2's track (user, 2026-12-28;
        /// design\vanilla\soviet-ref-is2-kit.webp, soviet-ref-is2-parts-inner/ground.webp), to the vanilla part's
        /// proportions: 1.0 wide, pitch 0.21. Game frame: the running face at y = 0, the ground side +y, the horn toward
        /// -y; pins at z = ±0.105, y = 0.042. One steel casting, an open frame: round knuckle tubes on both pin lines, a
        /// thin plate between them, thin walls closing scooped pockets, a through window for the sprocket each side, and
        /// a faceted grouser block at each end with the plate running on past it as a thin lip. Every other link carries
        /// the tall guide tooth; the plain link (the part's alternating mesh) is the same single casting without it.
        /// Detail sizes: one real mm is 1/500 (a 500 mm track).</summary>
        internal const float SovietWidth = 1.000f, SovietPitch = 0.210f;

        private const float SvMm = 1f / 500f;
        private const float SvPinY = 0.042f, SvPinZ = 0.105f, SvTubeR = 0.037f, SvPinR = 0.019f;

        /// <summary>The plate (y SvPlate0..SvPlate1, z within ±SvBody: clear of the neighbours' tubes); the walls' tops.</summary>
        private const float SvPlate0 = 0.006f, SvPlate1 = 0.024f, SvBody = 0.060f, SvWall = 0.066f, SvWallT = 0.0075f;

        /// <summary>Knuckle tubes over x ≥ 0. Front line (z +): two; back line (z −): the centre, one beside the window, the outer.
        /// Each front tube sits in a gap of the next link's back line with 6 mm (3/500) either side.</summary>
        private static readonly (float A, float B)[] SvFront = { (0.100f, 0.228f), (0.336f, 0.400f) };
        private static readonly (float A, float B)[] SvBack = { (-0.094f, 0.094f), (0.234f, 0.330f), (0.406f, 0.482f) };

        /// <summary>The walls across the link (x), the sprocket's window between the last two, the grouser block outboard.</summary>
        private const float SvRibC = 0.094f, SvRibW = 0.222f, SvRibO = 0.342f, SvWinZ = 0.036f;

        internal static Gear.Mesh SovietLink() => SovietLink(false);
        internal static Gear.Mesh SovietPlainLink() => SovietLink(false, false);

        /// <summary>The link; `horn`: the guide tooth (every other link carries one).</summary>
        internal static Gear.Mesh SovietLink(bool light, bool horn = true)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 0.8f * SvMm;
            var m = new Gear.Mesh();
            Func<Vector3, float> f = horn ? SvField : p => SvBodyField(p, false);
            var body = Cast.Mirrored(f, new Vector3(0f, horn ? -0.135f : -0.010f, -0.160f), new Vector3(0.515f, 0.100f, 0.160f),
                                     h, light ? 3000 : 14000, Steel, light ? 0.0004f : 0.00012f, light ? 0.90f : 0.985f);
            m.Append(body, Matrix4x4.Identity);

            // The pin on the back line, through every tube on it: a flat round head past the outer tube.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0005f, 0f), new(0.0005f, SvPinR), new(0.484f, SvPinR), new(0.484f, 0.028f), new(0.494f, 0.028f), new(0.4975f, 0.025f),
                new(0.500f, 0.018f), new(0.500f, 0f),
            };
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, SvPinY, -SvPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>A rounded box from y0 to y1 whose sides slope inward toward the top by `draft` per unit height.</summary>
        private static float SvBlock(Vector3 p, float x0, float x1, float y0, float y1, float z0, float z1, float r, float draft)
        {
            float d = MathF.Max(p.Y - y0, 0f) * draft;
            float dx = MathF.Abs(p.X - (x0 + x1) / 2) - (x1 - x0) / 2 + d + r;
            float dz = MathF.Abs(p.Z - (z0 + z1) / 2) - (z1 - z0) / 2 + d + r;
            float dy = MathF.Abs(p.Y - (y0 + y1) / 2) - (y1 - y0) / 2 + r;
            var q = new Vector3(MathF.Max(dx, 0f), MathF.Max(dy, 0f), MathF.Max(dz, 0f));
            return (q.Length() + MathF.Min(MathF.Max(dx, MathF.Max(dy, dz)), 0f) - r) / MathF.Sqrt(1f + draft * draft);
        }

        /// <summary>The link with its guide tooth, over x ≥ 0.</summary>
        private static float SvField(Vector3 p) => SvBodyField(p, true);

        /// <summary>The link over x ≥ 0: a thin open casting; scoops are large fillets between floor and walls.</summary>
        private static float SvBodyField(Vector3 p, bool withHorn)
        {
            float mm = SvMm, ax = p.X;

            // The plate, out to a thin lip past the grouser block.
            float plate = Cast.Box(p, new Vector3(0f, (SvPlate0 + SvPlate1) / 2, 0f), new Vector3(0.494f, (SvPlate1 - SvPlate0) / 2, SvBody), 4f * mm);

            // The walls: across the link at the centre pocket, beside the window either side, and along both edges.
            float walls = float.MaxValue;
            // The centre pocket is a trapezoid: its walls splay from narrow at the front pin to wide at the back.
            var pc = new Vector3(p.X + 0.42f * p.Z, p.Y, p.Z);
            walls = MathF.Min(walls, SvBlock(pc, SvRibC - SvWallT, SvRibC + SvWallT, SvPlate0, SvWall, -SvBody, SvBody, 2.5f * mm, 0.05f) * 0.92f);
            foreach (float x in new[] { SvRibW, SvRibO })
                walls = MathF.Min(walls, SvBlock(p, x - SvWallT, x + SvWallT, SvPlate0, SvWall, -SvBody, SvBody, 2.5f * mm, 0.05f));
            foreach (float z in new[] { SvBody - SvWallT, -SvBody + SvWallT })
                walls = MathF.Min(walls, SvBlock(p, -SvRibO, SvRibO, SvPlate0, SvWall - 0.010f, z - SvWallT, z + SvWallT, 2.5f * mm, 0.05f));

            // The pockets scoop: a large fillet where the plate meets the walls.
            float s = Cast.Union(plate, walls, 14f * mm);

            // The knuckle tubes, rounded at their ends, webbed into the plate.
            float tubes = float.MaxValue;
            foreach (var (a, b) in SvFront) tubes = MathF.Min(tubes, Cast.CylX(p, a, b, SvPinY, SvPinZ, SvTubeR, 3f * mm));
            foreach (var (a, b) in SvBack) tubes = MathF.Min(tubes, Cast.CylX(p, a, b, SvPinY, -SvPinZ, SvTubeR, 3f * mm));
            // Each tube cast into the plate's edge on a web as wide as itself.
            foreach (var (a, b) in SvFront) tubes = MathF.Min(tubes, Cast.Box(p, new Vector3((a + b) / 2, 0.030f, 0.080f), new Vector3((b - a) / 2 - 0.001f, 0.024f, 0.026f), 4f * mm));
            foreach (var (a, b) in SvBack) tubes = MathF.Min(tubes, Cast.Box(p, new Vector3((a + b) / 2, 0.030f, -0.080f), new Vector3((b - a) / 2 - 0.001f, 0.024f, 0.026f), 4f * mm));
            s = Cast.Union(s, tubes, 8f * mm);

            // The grouser block at the end: a flat top, faceted slopes down to the plate.
            s = Cast.Union(s, SvBlock(p, SvRibO + 0.004f, 0.470f, SvPlate0, 0.064f, -SvBody + 0.002f, SvBody - 0.002f, 4f * mm, 0.32f), 5f * mm);

            // The sprocket's window, right through between its two walls.
            s = Cast.Cut(s, Cast.Box(p, new Vector3((SvRibW + SvRibO) / 2, 0.05f, 0f), new Vector3((SvRibO - SvRibW) / 2 - SvWallT, 0.12f, SvWinZ), 3f * mm), 2f * mm);

            // The guide tooth on the running side: tall, tapering to a rounded tip, filleted into the plate.
            float horn = float.MaxValue;
            if (withHorn)
            {
                float tt = Math.Clamp(-p.Y / 0.124f, 0f, 1f);
                float hw = 0.036f - 0.020f * tt, hz = 0.046f - 0.028f * tt, cr = MathF.Min(0.012f + 0.006f * tt, MathF.Min(hw, hz) - 0.0005f);
                float hx = ax - hw + cr, hzz = MathF.Abs(p.Z + 0.006f * tt) - hz + cr;
                var q = new Vector2(MathF.Max(hx, 0f), MathF.Max(hzz, 0f));
                horn = (q.Length() + MathF.Min(MathF.Max(hx, hzz), 0f) - cr) * 0.9f;
                horn = -Cast.Union(-horn, -(-0.1165f - p.Y), 8f * mm);
                horn = MathF.Max(horn, p.Y - 0.02f);
                s = Cast.Union(s, horn, 10f * mm);
            }

            // Nothing past the running face but the tooth.
            s = MathF.Max(s, MathF.Min(-p.Y, horn + 0.001f));

            // The pins' bores, their mouths eased.
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, SvPinY, SvPinZ, SvPinR + 0.0015f, 0f), 1.5f * mm);
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, SvPinY, -SvPinZ, SvPinR + 0.0015f, 0f), 1.5f * mm);
            return s;
        }
    }
}
