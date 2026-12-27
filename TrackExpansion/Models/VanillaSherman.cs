using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------ Sherman link

        /// <summary>shermanTrackSegment (mesh TrackSegment01), to the vanilla mesh's proportions: 1.0 wide, pitch 0.25. Game
        /// frame: the running face at y = 0, the ground side +y, the horns toward -y; centred on the joint (the vanilla mesh
        /// sits 31 mm off it). The Sherman's rubber chevron track (T48 type; the vanilla maps make the block non-metal): a
        /// rubber block moulded round two pins (z = ±0.0625, y = 0.051), a raised chevron across its ground face; at each
        /// end a steel binocular end connector on this block's back pin and the previous block's front one, held by a
        /// wedge and bolt, a guide horn under it. Block: our shared rubber; connectors, horns, pins: track steel.
        /// Detail sizes: one real mm is 1/421 (16 9/16 in track).</summary>
        internal const float ShermanWidth = 1.000f, ShermanPitch = 0.250f;

        private const float ShMm = 1f / 421f;
        private const float ShPinY = 0.051f, ShPinZ = 0.0625f, ShPinR = 0.019f, ShBlockX = 0.385f, ShBlockZ = 0.122f;
        private const float ShConX0 = 0.392f, ShConX1 = 0.476f, ShConR = 0.042f;

        internal static Gear.Mesh ShermanLink() => ShermanLink(false);

        /// <summary>The T51 variant: the same link with a smooth rubber block, no chevron.</summary>
        internal static Gear.Mesh ShermanSmoothLink() => ShermanLink(false, true);

        internal static Gear.Mesh ShermanLink(bool light, bool smooth = false)
        {
            const int Rubber = 1, Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * ShMm;
            var m = new Gear.Mesh();
            var block = Cast.Mirrored(p => ShBlockField(p, smooth), new Vector3(0f, -0.0131f, -ShBlockZ - 0.0129f), new Vector3(ShBlockX + 0.0127f, 0.119f + 0.0133f, ShBlockZ + 0.0121f),
                                      h, light ? 2400 : 8000, Rubber, light ? 0.0005f : 0.00035f, light ? 0.90f : 0.978f);
            m.Append(block, Matrix4x4.Identity);
            var con = Cast.Mirrored(ShConnectorField, new Vector3(0f, -0.125f - 0.0031f, -0.125f - ShPinZ - ShConR - 0.0149f), new Vector3(ShConX1 + 0.0227f, 0.110f + 0.0033f, -0.125f + ShPinZ + ShConR + 0.0121f),
                                    h, light ? 1600 : 6000, Steel, light ? 0.0005f : 0.00035f, light ? 0.90f : 0.978f);
            m.Append(con, Matrix4x4.Identity);

            // The block's two pins, their ends through the connectors (this block's back pin in this link's connector, its
            // front pin in the next link's), a chamfered stub outside.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0.0005f, 0f), new(0.0005f, ShPinR), new(0.494f, ShPinR), new(0.500f, ShPinR - 0.006f), new(0.500f, 0f) };
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, ShPinY, ShPinZ));
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, ShPinY, -ShPinZ));
            // The wedge's bolt: a hex head on the ground side of the connector, a nut under it.
            var bolt = new Gear.Mesh { Current = Steel };
            Gear.Lathe(bolt, new List<Vector2> { new(-0.012f, 0f), new(-0.012f, 0.009f), new(0.105f, 0.009f), new(0.105f, 0f) }, light ? 8 : 16, centre: Vector3.Zero);
            Gear.Lathe(bolt, new List<Vector2> { new(0.088f, 0f), new(0.088f, 0.017f), new(0.102f, 0.017f), new(0.105f, 0.013f), new(0.105f, 0f) }, 6, centre: Vector3.Zero);
            Gear.Lathe(bolt, new List<Vector2> { new(-0.012f, 0f), new(-0.012f, 0.013f), new(-0.009f, 0.017f), new(0.003f, 0.017f), new(0.003f, 0f) }, 6, centre: Vector3.Zero);
            half.Append(bolt, Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation((ShConX0 + ShConX1) / 2, 0f, -0.125f));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The chevron's centre line (x, z) over x ≥ 0: across the middle, then swept back to the ends.</summary>
        private static readonly Vector2[] ShChevron = { new(-0.01f, 0.040f), new(0.135f, 0.040f), new(0.290f, -0.068f), new(0.372f, -0.068f) };

        private static float SegDist(Vector2 q, Vector2[] line)
        {
            float d = float.MaxValue;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                Vector2 a = line[i], b = line[i + 1], ab = b - a;
                float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
                d = MathF.Min(d, Vector2.Distance(q, a + ab * t));
            }
            return d;
        }

        /// <summary>The rubber block over x ≥ 0.</summary>
        private static float ShBlockField(Vector3 p, bool smooth)
        {
            float mm = ShMm, ax = p.X;
            if (smooth)
            {
                // The T51 block: plain rubber, its ground face flush at the chevron's height.
                float b = Cast.Box(p, new Vector3(0f, 0.059f, 0f), new Vector3(ShBlockX, 0.059f, ShBlockZ), 9f * mm);
                b = MathF.Max(b, -Cast.CylX(p, -1f, 1f, ShPinY, ShPinZ, ShPinR + 0.0015f, 0f));
                return MathF.Max(b, -Cast.CylX(p, -1f, 1f, ShPinY, -ShPinZ, ShPinR + 0.0015f, 0f));
            }
            float s = Cast.Box(p, new Vector3(0f, 0.0445f, 0f), new Vector3(ShBlockX, 0.0445f, ShBlockZ), 7f * mm);
            // The chevron: a raised bar along the line, its top rounded.
            float d2 = SegDist(new Vector2(ax, p.Z), ShChevron) - 0.015f;
            float dy = MathF.Abs(p.Y - 0.098f) - 0.017f;
            float bar = MathF.Sqrt(MathF.Max(d2, 0f) * MathF.Max(d2, 0f) + MathF.Max(dy, 0f) * MathF.Max(dy, 0f)) + MathF.Min(MathF.Max(d2, dy), 0f);
            bar = -Cast.Union(-bar, ShBlockX - 0.006f - ax, 4f * mm);
            s = Cast.Union(s, bar - 4f * mm, 6f * mm);
            // The pins' bores.
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, ShPinY, ShPinZ, ShPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, ShPinY, -ShPinZ, ShPinR + 0.0015f, 0f));
            return s;
        }

        /// <summary>The horn: front (x, y) and side (z about the joint, y).</summary>
        private static readonly Vector2[] ShHornFront = { new(0.345f, 0.012f), new(0.415f, 0.012f), new(0.408f, -0.020f), new(0.382f, -0.070f), new(0.376f, -0.107f), new(0.358f, -0.107f), new(0.352f, -0.060f), new(0.345f, -0.020f) };
        private static readonly Vector2[] ShHornSide = { new(-0.056f, 0.012f), new(0.056f, 0.012f), new(0.050f, -0.040f), new(0.031f, -0.101f), new(0.022f, -0.107f), new(-0.022f, -0.107f), new(-0.031f, -0.101f), new(-0.050f, -0.040f) };

        /// <summary>The end connector, its wedge and the horn under it, over x ≥ 0.</summary>
        private static float ShConnectorField(Vector3 p)
        {
            float mm = ShMm;
            var q = new Vector3(p.X, p.Y, p.Z + 0.125f);   // about the joint
            // Two bosses round the pins, a web between them.
            float bosses = MathF.Min(Cast.CylX(q, ShConX0, ShConX1, ShPinY, ShPinZ, ShConR, 5f * mm), Cast.CylX(q, ShConX0, ShConX1, ShPinY, -ShPinZ, ShConR, 5f * mm));
            float web = Cast.Box(q, new Vector3((ShConX0 + ShConX1) / 2, ShPinY, 0f), new Vector3((ShConX1 - ShConX0) / 2, 0.034f, ShPinZ), 5f * mm);
            float s = Cast.Union(bosses, web, 10f * mm);
            // The wedge between the pins, standing proud of the outer face.
            float wedge = Cast.Box(q, new Vector3(ShConX1 - 0.004f, ShPinY, 0f), new Vector3(0.010f, 0.030f, 0.020f), 3f * mm);
            s = Cast.Union(s, wedge, 4f * mm);
            // The horn under the connector's inner half.
            float hf = Cast.PrismZ(q, ShHornFront, -0.1f, 0.1f, 4f * mm);
            float hs = Cast.PrismX(q, ShHornSide, 0.3f, 0.45f, 4f * mm);
            s = Cast.Union(s, -Cast.Union(-hf, -hs, 4f * mm), 8f * mm);
            // The bores and the bolt's hole.
            s = MathF.Max(s, -Cast.CylX(q, 0f, 1f, ShPinY, ShPinZ, ShPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(q, 0f, 1f, ShPinY, -ShPinZ, ShPinR + 0.0015f, 0f));
            return s;
        }
    }
}
