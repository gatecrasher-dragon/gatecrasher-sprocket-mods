using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------ Mark IV link

        /// <summary>markIVTrackSegment (mesh MKIVTrackSegment), to the vanilla mesh's proportions: 0.999 wide, pitch 0.504.
        /// Game frame: the running face at y = 0, the ground side +y; the pins at y = 0.0675, z = ±0.252 (the vanilla
        /// mesh sits 50 mm off its pins in z; ours is centred on them, as the game pivots the links). The WWI rhomboid's
        /// track: a rolled steel shoe across the full width, its leading edge curled up into a bead, riveted (two rows of
        /// four snap heads) to two pairs of side links underneath: inner links ending in a round boss at the front pin, a
        /// spacer bush beside it; outer links ending in a round boss at the back pin, a flanged foot along the bottom for the
        /// hull's rollers. Each pin carries a head inside and a hex nut outside. Bare steel.
        /// Detail sizes: one real mm is 1/520 (20.5 in shoe).</summary>
        internal const float MarkIVWidth = 0.999f, MarkIVPitch = 0.504f;

        private const float MkMm = 1f / 520f;
        private const float MkPinY = 0.0675f, MkPinZ = 0.252f, MkBossR = 0.0675f, MkPinR = 0.019f;
        private const float MkInX0 = 0.096f, MkInX1 = 0.138f, MkOutX0 = 0.203f, MkOutX1 = 0.266f;
        private const float MkPlateLo = 0.133f, MkPlateHi = 0.149f;

        internal static Gear.Mesh MarkIVLink() => MarkIVLink(false);

        internal static Gear.Mesh MarkIVLink(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * MkMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(MkField, new Vector3(0f, -0.0031f, -0.325f - 0.0029f), new Vector3(0.4995f + 0.0027f, 0.209f + 0.0033f, 0.322f + 0.0021f),
                                     h, light ? 3000 : 11000, Steel, light ? 0.0005f : 0.00035f, light ? 0.90f : 0.978f);
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.4995f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the outer link's boss and the previous link's inner link and bush: a round head inside,
            // a hex nut and the pin's end outside.
            var half = new Gear.Mesh { Current = Steel };
            var c = new Vector3(0f, MkPinY, -MkPinZ);
            int n = light ? 2 : 5;
            var prof = new List<Vector2> { new(0.074f, 0f) };
            for (int i = 0; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.090f - 0.016f * (float)Math.Cos(a), 0.016f + 0.014f * (float)Math.Sin(a)));
            }
            prof.AddRange(new[] { new Vector2(0.094f, 0.030f), new Vector2(0.094f, MkPinR), new Vector2(0.290f, MkPinR), new Vector2(0.296f, 0.013f), new Vector2(0.296f, 0f) });
            Gear.Lathe(half, prof, round, centre: c);
            var nut = new Gear.Mesh { Current = Steel };
            Gear.Lathe(nut, new List<Vector2> { new(0.2655f, 0f), new(0.2655f, 0.032f), new(0.280f, 0.032f), new(0.284f, 0.026f), new(0.284f, 0f) }, 6, centre: c);
            half.Append(nut, Matrix4x4.Identity);

            // Snap rivet heads on the shoe, two rows of four (separate turned heads: a smooth union streaks the flat shoe).
            var rivet = new Gear.Mesh { Current = Steel };
            var rp = new List<Vector2> { new(MkPlateHi - 0.002f, 0f), new(MkPlateHi - 0.002f, 0.024f) };
            int rn = light ? 3 : 7;
            for (int i = 1; i <= rn; i++)
            {
                double a = Math.PI / 2 * i / rn;
                rp.Add(new Vector2(MkPlateHi + 0.015f * (float)Math.Sin(a), 0.001f + 0.023f * (float)Math.Cos(a)));
            }
            rp.Add(new Vector2(MkPlateHi + 0.015f, 0f));
            Gear.Lathe(rivet, rp, light ? 10 : 20, centre: Vector3.Zero);
            foreach (float rx in new[] { 0.100f, 0.370f })
                foreach (float rz in new[] { -0.114f, 0.073f })
                    half.Append(rivet, Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(rx, 0f, rz));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The shoe's section (z, y): flat plate, its leading edge (-z) curled up into a rounded bead.</summary>
        private static readonly Vector2[] MkShoe =
        {
            new(0.250f, MkPlateLo), new(0.250f, MkPlateHi), new(-0.150f, MkPlateHi), new(-0.200f, 0.160f), new(-0.236f, 0.188f),
            new(-0.266f, 0.205f), new(-0.292f, 0.208f), new(-0.312f, 0.198f), new(-0.323f, 0.180f), new(-0.322f, 0.160f),
            new(-0.300f, 0.156f), new(-0.268f, 0.160f), new(-0.236f, 0.152f), new(-0.205f, 0.140f), new(-0.180f, MkPlateLo),
        };

        /// <summary>The casting/forging over x ≥ 0 (game frame).</summary>
        private static float MkField(Vector3 p)
        {
            float mm = MkMm, ax = p.X;
            // The shoe, its bead's top corners eased off toward the ends.
            float shoe = Cast.PrismX(p, MkShoe, -0.4995f, 0.4995f, 3f * mm);
            float limit = 0.208f - MathF.Max(ax - 0.43f, 0f) * 0.4f;
            shoe = Cast.Cut(shoe, limit - p.Y, 6f * mm);
            float s = shoe;

            // The inner links: from behind the shoe's middle to a round boss at the front pin.
            float inner = Cast.Box(p, new Vector3((MkInX0 + MkInX1) / 2, 0.0675f, 0.050f), new Vector3((MkInX1 - MkInX0) / 2, 0.0675f, 0.202f), 5f * mm);
            float innerBoss = Cast.CylX(p, MkInX0, MkInX1, MkPinY, MkPinZ, MkBossR, 5f * mm);
            inner = MathF.Min(inner, innerBoss);
            // A shallow cored panel in the inner link's inner face.
            inner = Cast.Cut(inner, Cast.Box(p, new Vector3(MkInX0, 0.068f, 0.030f), new Vector3(0.006f, 0.040f, 0.130f), 8f * mm), 2f * mm);
            s = Cast.Union(s, inner, 6f * mm);
            // The spacer bush beside it, tapering toward the inner link.
            float bush = Cast.CylX(p, MkInX1 - 0.004f, MkOutX0 - 0.003f, MkPinY, MkPinZ, 0.036f, 3f * mm);
            bush = MathF.Max(bush, Vector3.Distance(new Vector3(0f, p.Y, p.Z), new Vector3(0f, MkPinY, MkPinZ)) - (0.030f + 0.08f * (ax - MkInX1)));
            s = Cast.Union(s, bush, 4f * mm);

            // The outer links: a round boss at the back pin, a flanged foot along the bottom.
            float outer = Cast.Box(p, new Vector3((MkOutX0 + MkOutX1) / 2, 0.0675f, -0.055f), new Vector3((MkOutX1 - MkOutX0) / 2, 0.0675f, 0.197f), 5f * mm);
            outer = MathF.Min(outer, Cast.CylX(p, MkOutX0, MkOutX1, MkPinY, -MkPinZ, MkBossR, 5f * mm));
            float foot = Cast.Box(p, new Vector3((MkOutX0 + MkOutX1) / 2, 0.0095f, -0.040f), new Vector3((MkOutX1 - MkOutX0) / 2 + 0.008f, 0.0095f, 0.172f), 4f * mm);
            outer = Cast.Union(outer, foot, 4f * mm);
            // A shallow cored panel in the outer link's outer face.
            outer = Cast.Cut(outer, Cast.Box(p, new Vector3(MkOutX1, 0.078f, -0.020f), new Vector3(0.006f, 0.036f, 0.120f), 8f * mm), 2f * mm);
            s = Cast.Union(s, outer, 6f * mm);

            // Flush: the running face, the ends to the width.
            s = -Cast.Union(-s, p.Y, 1.5f * mm);
            s = -Cast.Union(-s, 0.4995f - ax, 1.5f * mm);

            // The bores.
            s = MathF.Max(s, -Cast.CylX(p, 0.05f, 0.35f, MkPinY, MkPinZ, MkPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(p, 0.05f, 0.35f, MkPinY, -MkPinZ, MkPinR + 0.0015f, 0f));
            return s;
        }
    }
}
