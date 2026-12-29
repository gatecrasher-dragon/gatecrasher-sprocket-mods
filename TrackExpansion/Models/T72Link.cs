using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>T-72 track (design\reference\t72-link-ref*.webp, t72-sprocket-photo.webp; user 2026-12-28): single pin,
    /// 580 mm wide, pitch 137 mm. One solid steel casting per link, in the game frame (the running face at y = 0, the ground
    /// side +y, the horn toward -y; pins at z = ±pitch/2). From above the link is a trapezoid: the back pin line runs the
    /// full width out to a boss round the pin's end; the front edge is shorter and the ends are cut back on the angle
    /// between them, so a sprocket tooth seats there behind the next link's boss (the T-72's sprocket drives on those
    /// bosses, outside the link). The thickness slopes from the pins, where the knuckles end round about them, down to the
    /// middle; raised grousers along both long edges and the angled ends, and two short cross ribs, stand on that sloped
    /// face. No holes through it. The running side is flat, with the tall flat-sided guide horn on every link.</summary>
    internal static partial class T72
    {
        internal const float LinkWidth = 0.580f, LinkPitch = 0.137f;
        private const int Steel = 2;
        private const float Mm = 0.001f;

        private const float PinY = 0.025f, PinZ = LinkPitch / 2f, TubeR = 0.025f, PinR = 0.011f;

        /// <summary>The section's top at the pins (the knuckles' crown) and mid-pitch; the line the body keeps inside where
        /// the neighbours' knuckles sit; the grousers' height above the face and base width.</summary>
        private const float TopPin = PinY + TubeR, TopMid = 0.018f, Gap = PinZ - TubeR - 0.0035f, GTop = 0.056f, GrouserW = 0.016f;

        /// <summary>The trapezoid's ends: x at the back edge (full width) and at the front edge.</summary>
        private const float EndBack = 0.276f, EndFront = 0.214f;

        internal const float LinkPinHeight = PinY, LinkThickness = GTop, LinkHornTip = 0.092f;

        /// <summary>Knuckles over x ≥ 0, each in a 6 mm-clear gap of the next link's other line. The back line carries the
        /// pin and the outer knuckle that ends in the boss the sprocket drives on.</summary>
        private static readonly (float A, float B)[] Front = { (0.056f, 0.134f) };
        private static readonly (float A, float B)[] Back = { (-0.050f, 0.050f), (0.140f, EndBack) };

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        internal static Gear.Mesh TrackLink(bool light)
        {
            int round = light ? 10 : 28;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(Field, new Vector3(0f, -0.100f, -0.100f), new Vector3(0.285f, 0.066f, 0.100f),
                                     light ? 1.6f * Mm : 0.8f * Mm, light ? 2600 : 13000, Steel, light ? 0.0004f : 0.00010f, light ? 0.90f : 0.982f);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the back line, a round cap on each end with a raised boss and a hex nut in it.
            var half = new Gear.Mesh { Current = Steel };
            Gear.Lathe(half, new List<Vector2>
            {
                new(0.0005f, 0f), new(0.0005f, PinR), new(0.2805f, PinR), new(0.2805f, 0.0235f), new(0.2815f, 0.0245f),
                new(0.2865f, 0.0245f), new(0.2875f, 0.0225f), new(0.2875f, 0.0150f), new(0.2880f, 0.0140f), new(0.2900f, 0.0140f),
                new(0.2900f, 0f),
            }, round, centre: new Vector3(0f, PinY, -PinZ));
            Gear.Lathe(half, new List<Vector2> { new(0.2878f, 0f), new(0.2878f, 0.0085f), new(0.2898f, 0.0085f), new(0.2900f, 0.0075f), new(0.2900f, 0f) },
                       6, centre: new Vector3(0f, PinY, -PinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        private static float RoundBox(float dx, float dy, float dz, float r)
        {
            dx += r; dy += r; dz += r;
            var q = new Vector3(MathF.Max(dx, 0f), MathF.Max(dy, 0f), MathF.Max(dz, 0f));
            return q.Length() + MathF.Min(MathF.Max(dx, MathF.Max(dy, dz)), 0f) - r;
        }

        /// <summary>The ground face at z: thickest at the pins, sloping down to the middle.</summary>
        private static float Top(float z) => TopMid + (TopPin - TopMid) * Math.Clamp(MathF.Abs(z) / PinZ, 0f, 1f);

        /// <summary>Signed distance past the angled end in plan: the line from (EndBack, -PinZ) to (EndFront, Gap).</summary>
        private static float EndCut(float x, float z)
        {
            var n = Vector2.Normalize(new Vector2(Gap + PinZ, EndBack - EndFront));
            return Vector2.Dot(new Vector2(x - EndBack, z + PinZ), n);
        }

        /// <summary>The solid under the sloped face, over x span a..b and z span z0..z1, the angled end applied.</summary>
        private static float Slab(Vector3 p, float a, float b, float z0, float z1, float r)
        {
            float dx = MathF.Max(MathF.Abs(p.X - (a + b) / 2) - (b - a) / 2, EndCut(p.X, p.Z));
            float dz = MathF.Abs(p.Z - (z0 + z1) / 2) - (z1 - z0) / 2;
            float dy = MathF.Max(-0.006f - p.Y, (p.Y - Top(p.Z)) * 0.95f);
            return RoundBox(dx, dy, dz, r);
        }

        /// <summary>The link over x ≥ 0.</summary>
        private static float Field(Vector3 p)
        {
            // The trapezoid between the gap lines, and the knuckles' lobes out to each pin line, ending round on the tubes.
            float s = Slab(p, -EndBack, EndBack, -Gap, Gap, 3f * Mm);
            foreach (var (a, b) in Front)
            {
                s = Cast.Union(s, Slab(p, a, b, 0f, PinZ, 3f * Mm), 4f * Mm);
                s = Cast.Union(s, Cast.CylX(p, a, b, PinY, PinZ, TubeR, 2.5f * Mm), 4f * Mm);
            }
            foreach (var (a, b) in Back)
            {
                // The back line is the trapezoid's long edge: its knuckles run out past the angled end to the boss.
                float dx = MathF.Max(MathF.Abs(p.X - (a + b) / 2) - (b - a) / 2, EndCut(p.X, p.Z)), dz = MathF.Abs(p.Z + PinZ / 2) - PinZ / 2;
                float dy = MathF.Max(-0.006f - p.Y, (p.Y - Top(p.Z)) * 0.95f);
                s = Cast.Union(s, RoundBox(dx, dy, dz, 3f * Mm), 4f * Mm);
                s = Cast.Union(s, Cast.CylX(p, a, b, PinY, -PinZ, TubeR, 2.5f * Mm), 4f * Mm);
            }
            s = MathF.Max(s, MathF.Abs(p.Z) - PinZ - TubeR);
            // The grousers: a raised frame that braces the link and walls its pockets. Their tops run level at GTop, so
            // over the sloped face they stand tallest in the middle. Long edges and the angled end make the outline; cross
            // ribs and diagonal braces truss it, a V under the horn and a triangle in the outer bay; the middle bay is left open.
            float g = float.MaxValue;
            void Rib(Vector2 a, Vector2 b, float top, float w)
            {
                var q = new Vector2(p.X, p.Z); var ab = b - a;
                float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
                var c = a + ab * t;
                float d = (q - c).Length() - w / 2 + MathF.Max(top - p.Y, 0f) * 0.12f;   // drafted, broad at the root
                float dy = MathF.Max(-0.006f - p.Y, p.Y - top);
                const float r = 2.5f * Mm;
                g = MathF.Min(g, new Vector2(MathF.Max(d + r, 0f), MathF.Max(dy + r, 0f)).Length() + MathF.Min(MathF.Max(d, dy) + r, 0f) - r);
            }
            // One grouser loop round the castellated outline (user's sketch, 2026-12-28): out over each of the link's own
            // knuckle housings, in across the gaps where the neighbours' sit, round the angled ends. It stands only just
            // proud of the housings; inside it the face falls away, so the pockets are deepest in the middle. Two cross walls
            // divide them.
            float zf = Gap - GrouserW / 2 - 0.002f, zo = PinZ - 0.017f;
            float xeF = EndFront - 0.007f;
            void Path(params Vector2[] pts) { for (int i = 0; i + 1 < pts.Length; i++) Rib(pts[i], pts[i + 1], GTop, GrouserW); }
            Path(new(0f, zf), new(0.036f, zf), new(0.062f, zo), new(0.128f, zo), new(0.154f, zf), new(xeF, zf));          // front edge
            Path(new(0f, -zo), new(0.034f, -zo), new(0.060f, -zf), new(0.130f, -zf), new(0.156f, -zo), new(0.256f, -zo)); // back edge
            Path(new(0.256f, -zo), new(xeF, zf));                                                                          // the angled end
            Rib(new(0.050f, -zf), new(0.050f, zf), GTop - 0.004f, GrouserW * 0.8f);
            Rib(new(0.140f, -zf), new(0.140f, zf), GTop - 0.004f, GrouserW * 0.8f);
            s = Cast.Union(s, g, 7f * Mm);

            // The guide horn on every link: flat-sided, long along the track and thin across it, tapering to a rounded top.
            float tt = Math.Clamp(-p.Y / LinkHornTip, 0f, 1f);
            float hx = p.X - (0.017f - 0.005f * tt), hz = MathF.Abs(p.Z) - (0.046f - 0.026f * tt);
            float horn = RoundBox(hx, -0.5f, hz, 3f * Mm) * 0.95f;
            horn = -Cast.Union(-horn, -(-LinkHornTip - p.Y), 6f * Mm);
            horn = MathF.Max(horn, p.Y - 0.010f);
            s = Cast.Union(s, horn, 7f * Mm);

            // Nothing past the running face but the horn.
            s = MathF.Max(s, MathF.Min(-p.Y, horn + 0.0005f));

            // The pin bores.
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, PinY, PinZ, PinR + 0.001f, 0f), 1f * Mm);
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, PinY, -PinZ, PinR + 0.001f, 0f), 1f * Mm);
            return s;
        }
    }
}
