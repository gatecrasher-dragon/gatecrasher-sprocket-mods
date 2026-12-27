using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ AMX-13 track link

        /// <summary>Amx13Track, in the vanilla mesh's own frame and size (normalised to 1 m wide; its maps: all bare
        /// steel). Game frame: the running face at y = 0, the ground side +y, the guide horns toward -y; pins at
        /// y = 0.035, z = ±0.21 (pitch 0.42). Single pin: the centre knuckle at the front, the end knuckles at the rear.
        /// A cast steel shoe: a 70 plate, a rubber pad on a steel backing plate in the middle (to y 0.18; user), a bar over the neighbour's knuckle joining
        /// the end blocks (to y 0.15), two sprocket windows, two ground-side pockets in each end, twin guide horns. The
        /// pin's ends sit in counterbores in the end blocks. Detail sizes: one real mm is 1/350 (a 350 mm track).</summary>
        internal const float Amx13Width = 1.000f, Amx13Pitch = 0.420f;

        private const float AmxMm = 1f / 350f;
        private const float AmxPinY = 0.035f, AmxPinZ = 0.210f, AmxKnuckleR = 0.035f;
        private const float AmxCentreOut = 0.265f, AmxEndIn = 0.275f, AmxEnd = 0.4995f;
        private const float AmxPlate = 0.070f, AmxGrouser = 0.180f, AmxBar = 0.150f;

        internal static Gear.Mesh Amx13Link() => Amx13Link(false);

        internal static Gear.Mesh Amx13Link(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 32;
            float h = 1.25f * AmxMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(AmxField, new Vector3(0f, -0.150f - 0.0063f, -0.250f - 0.0113f), new Vector3(0.5f + 0.0057f, AmxGrouser + 0.0071f, 0.245f + 0.0093f),
                                     h, light ? 2400 : 9000, Steel, (light ? 0.0004f : 0.00012f) / 0.35f, light ? 0.90f : 0.978f);
            m.Append(body, Matrix4x4.Identity);
            // The rubber pad on its backing plate (user: the pad is rubber).
            var pad = Cast.Mirrored(AmxPadField, new Vector3(0f, 0.074f - 0.0031f, -0.175f - 0.0027f), new Vector3(0.27f + 0.0033f, AmxGrouser + 0.0041f, 0.115f + 0.0029f),
                                    h, light ? 1200 : 3000, 1, (light ? 0.0004f : 0.00012f) / 0.35f, light ? 0.90f : 0.978f);
            m.Append(pad, Matrix4x4.Identity);

            // The pin on the rear pin line, its ends in the end blocks' counterbores: a washer and a domed head, the
            // head's crown on the end face.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0005f, 0f), new(0.0005f, 0.018f), new(0.462f, 0.018f), new(0.462f, 0.027f), new(0.470f, 0.027f), new(0.470f, 0.021f),
            };
            int n = light ? 2 : 8;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.470f + (0.5f - 0.470f) * (float)Math.Sin(a), 0.021f * (float)Math.Cos(a)));
            }
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, AmxPinY, -AmxPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        private static readonly Vector2[] AmxPlateSection =
            { new(-AmxEnd, 0f), new(AmxEnd, 0f), new(AmxEnd, 0.040f), new(0.440f, AmxPlate), new(-0.440f, AmxPlate), new(-AmxEnd, 0.040f) };
        private static readonly Vector2[] AmxGrouserSection =
            { new(-0.258f, 0.080f), new(0.258f, 0.080f), new(0.246f, AmxGrouser), new(-0.246f, AmxGrouser) };
        private static readonly Vector2[] AmxHornSide =      // (z, y)
            { new(-0.160f, 0.006f), new(0.110f, 0.006f), new(0.030f, -0.150f), new(-0.090f, -0.150f) };
        private static readonly Vector2[] AmxHornFront =     // (x, y)
            { new(0.170f, 0.006f), new(0.240f, 0.006f), new(0.2325f, -0.150f), new(0.1775f, -0.150f) };
        private static readonly Vector2[] AmxEndSection =    // (z, y): the end block round the rear pin, up to the bar
            AmxEndOutline();

        /// <summary>The casting over x ≥ 0 (game frame, normalised).</summary>
        private static float AmxField(Vector3 p)
        {
            float mm = AmxMm;
            float s = Cast.PrismZ(p, AmxPlateSection, -0.170f, 0.150f, 3f * mm);

            // The front (centre) knuckle and its web to the plate.
            float k = Cast.CylX(p, -AmxCentreOut, AmxCentreOut, AmxPinY, AmxPinZ, AmxKnuckleR, 2f * mm);
            k = Cast.Union(k, Cast.Box(p, new Vector3(0f, AmxPinY, 0.165f), new Vector3(AmxCentreOut, AmxKnuckleR, 0.045f), 2f * mm), 3f * mm);
            s = Cast.Union(s, k, 6f * mm);

            // The end blocks round the rear pin, the outer top edge chamfered (vanilla).
            float e = Cast.PrismX(p, AmxEndSection, AmxEndIn, AmxEnd, 3f * mm);
            float cham = ((p.X - 0.425f) * 0.040f + (p.Y - AmxBar) * 0.075f) / 0.085f;
            e = -Cast.Union(-e, -cham, 4f * mm);
            // The bar over the neighbour's centre knuckle, joining the end blocks.
            float bar = Cast.Box(p, new Vector3(0f, 0.1125f, -0.2075f), new Vector3(AmxEndIn + 0.01f, 0.0375f, 0.0375f), 4f * mm);
            e = Cast.Union(e, bar, 6f * mm);
            e = -Cast.Union(-e, AmxBar - p.Y, 1.5f * mm);        // flush tops: no blend bulge
            s = Cast.Union(s, e, 6f * mm);

            // The rubber pad's steel backing plate, its front corners cut back on the diagonal like the pad (vanilla).
            float g = Cast.Box(p, new Vector3(0f, 0.0755f, -0.030f), new Vector3(0.268f, 0.0075f, 0.143f), 2f * mm);
            float corner = ((p.X - 0.268f) * 0.060f + (p.Z - 0.050f) * 0.042f) / 0.0732f;
            g = -Cast.Union(-g, -corner, 3f * mm);
            s = Cast.Union(s, g, 3f * mm);
            // Flush faces blend with a bulge: trim the running face and the outer ends back to their planes.
            s = -Cast.Union(-s, p.Y, 1.5f * mm);
            s = -Cast.Union(-s, AmxEnd - p.X, 1.5f * mm);

            // Sprocket windows through the end plates, two pockets in each end's ground face.
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.320f, 0.035f, -0.027f), new Vector3(0.032f, 0.10f, 0.127f), 9f * mm), 2.5f * mm);
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.385f, 0.075f, 0.052f), new Vector3(0.028f, 0.045f, 0.046f), 6f * mm), 3f * mm);
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.377f, 0.075f, -0.127f), new Vector3(0.020f, 0.045f, 0.028f), 6f * mm), 3f * mm);

            // Twin guide horns: tapering in both views, every edge rounded, filleted into the running face.
            float hs = Cast.PrismX(p, AmxHornSide, 0.15f, 0.26f, 6f * mm);
            float hf = Cast.PrismZ(p, AmxHornFront, -0.20f, 0.15f, 4f * mm);
            float horn = -Cast.Union(-hs, -hf, 4f * mm);
            s = Cast.Union(s, horn, 8f * mm);

            // The rear pin's bore and the counterbore in each end block's outer face.
            float bore = Cast.CylX(p, AmxEndIn - 0.02f, 0.6f, AmxPinY, -AmxPinZ, 0.0185f, 0f);
            s = MathF.Max(s, -bore);
            float cb = Cast.CylX(p, 0.462f, 0.6f, AmxPinY, -AmxPinZ, 0.031f, 0f);
            return Cast.Cut(s, cb, 1.5f * mm);
        }

        /// <summary>The rubber pad: the vanilla grouser's block, drafted, every edge rounded, its front corners cut back.</summary>
        private static float AmxPadField(Vector3 p)
        {
            float g = Cast.PrismZ(p, AmxGrouserSection, -0.165f, 0.106f, 6f * AmxMm);
            float corner = ((p.X - 0.258f) * 0.060f + (p.Z - 0.048f) * 0.042f) / 0.0732f;
            return -Cast.Union(-g, -corner, 6f * AmxMm);
        }

        private static Vector2[] AmxEndOutline()
        {
            var o = new List<Vector2> { new(-0.165f, 0f) };   // the arc starts at (-AmxPinZ, 0)
            o.AddRange(Gear.Arc(new Vector2(-AmxPinZ, AmxPinY), AmxKnuckleR, -Math.PI / 2, -Math.PI, 8));
            o.Add(new Vector2(-AmxPinZ - AmxKnuckleR, AmxBar));
            o.Add(new Vector2(-0.165f, AmxBar));
            return o.ToArray();
        }
    }
}
