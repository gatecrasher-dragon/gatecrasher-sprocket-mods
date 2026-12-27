using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------------ Reinforced link

        /// <summary>reinforcedTrackBeltSegment (mesh ReinforcedTrack), to the vanilla mesh's proportions (user: follow
        /// vanilla): 1.0 wide, pitch 0.24. Game frame: the running face at y = 0, the ground side +y, the horn toward -y; the
        /// pin at y = 0.045, z = +0.12, the next link's at z = -0.12. A cast single-pin link: a plate across the width, two
        /// front knuckles a side and two back ones (one across the middle), leaving gaps for the sprocket's teeth; a cleat on
        /// the ground face over the front knuckles each side; a centre guide horn; thin end flanges; the pin's heads at the
        /// ends. Bare steel. Detail sizes: one real mm is 1/400.</summary>
        internal const float ReinforcedWidth = 1.000f, ReinforcedPitch = 0.240f;

        private const float RfMm = 1f / 400f;
        private const float RfPinY = 0.045f, RfPinZ = 0.120f, RfKnuckleR = 0.045f, RfPinR = 0.015f, RfGap = 0.004f;

        internal static Gear.Mesh ReinforcedLink() => ReinforcedLink(false);

        internal static Gear.Mesh ReinforcedLink(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 24;
            float h = 1.1f * RfMm;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(RfField, new Vector3(0f, -0.139f - 0.0031f, -0.165f - 0.0029f), new Vector3(0.5f + 0.0027f, 0.125f + 0.0033f, 0.165f + 0.0021f),
                                     h, light ? 2800 : 10000, Steel, light ? 0.0005f : 0.00035f, light ? 0.90f : 0.978f);
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.5f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The pin through the front knuckles (and the next link's back ones), a domed head at each end.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2> { new(0.0005f, 0f), new(0.0005f, RfPinR), new(0.452f, RfPinR), new(0.452f, 0.033f), new(0.458f, 0.033f) };
            int n = light ? 2 : 6;
            for (int i = 1; i <= n; i++)
            {
                double a = Math.PI / 2 * i / n;
                prof.Add(new Vector2(0.458f + 0.017f * (float)Math.Sin(a), 0.033f * (float)Math.Cos(a)));
            }
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, RfPinY, RfPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The cleat's section (z, y) over the front knuckles.</summary>
        private static readonly Vector2[] RfCleat = { new(0.046f, 0.080f), new(0.150f, 0.080f), new(0.134f, 0.125f), new(0.066f, 0.125f) };
        /// <summary>The horn: side (z, y) and front (x, y).</summary>
        private static readonly Vector2[] RfHornSide =
        {
            new(-0.064f, 0.02f), new(0.064f, 0.02f), new(0.058f, -0.030f), new(0.040f, -0.085f), new(0.022f, -0.128f), new(0.010f, -0.139f),
            new(-0.010f, -0.139f), new(-0.022f, -0.128f), new(-0.040f, -0.085f), new(-0.058f, -0.030f),
        };
        private static readonly Vector2[] RfHornFront = { new(-0.032f, 0.02f), new(0.032f, 0.02f), new(0.019f, -0.139f), new(-0.019f, -0.139f) };

        /// <summary>The casting over x ≥ 0 (game frame).</summary>
        private static float RfField(Vector3 p)
        {
            float mm = RfMm, ax = p.X;
            // The plate across the width between the knuckles.
            float s = Cast.Box(p, new Vector3(0f, 0.045f, 0f), new Vector3(0.450f, 0.045f, 0.082f), 6f * mm);
            // Thin end flanges, outboard of the knuckles.
            s = Cast.Union(s, Cast.Box(p, new Vector3(0.465f, 0.0125f, 0f), new Vector3(0.035f, 0.0125f, 0.078f), 4f * mm), 4f * mm);

            // The knuckles: two at the front a side, the back ones across the middle and between the front pair.
            float k = Cast.CylX(p, 0.075f + RfGap, 0.225f - RfGap, RfPinY, RfPinZ, RfKnuckleR, 5f * mm);
            k = MathF.Min(k, Cast.CylX(p, 0.375f + RfGap, 0.450f, RfPinY, RfPinZ, RfKnuckleR, 5f * mm));
            k = MathF.Min(k, Cast.CylX(p, -0.075f + RfGap, 0.075f - RfGap, RfPinY, -RfPinZ, RfKnuckleR, 5f * mm));
            k = MathF.Min(k, Cast.CylX(p, 0.225f + RfGap, 0.375f - RfGap, RfPinY, -RfPinZ, RfKnuckleR, 5f * mm));
            // Webs from each knuckle into the plate.
            float w = Cast.Box(p, new Vector3(0.150f, 0.045f, 0.095f), new Vector3(0.075f - RfGap, 0.045f, 0.030f), 4f * mm);
            w = MathF.Min(w, Cast.Box(p, new Vector3(0.4125f, 0.045f, 0.095f), new Vector3(0.0375f - RfGap / 2, 0.045f, 0.030f), 4f * mm));
            w = MathF.Min(w, Cast.Box(p, new Vector3(0f, 0.045f, -0.095f), new Vector3(0.075f - RfGap, 0.045f, 0.030f), 4f * mm));
            w = MathF.Min(w, Cast.Box(p, new Vector3(0.300f, 0.045f, -0.095f), new Vector3(0.075f - RfGap, 0.045f, 0.030f), 4f * mm));
            s = Cast.Union(s, MathF.Min(k, w), 6f * mm);

            // The cleat over the front knuckles each side, its outer end chamfered.
            float cleat = Cast.PrismX(p, RfCleat, 0.077f, 0.405f, 4f * mm);
            cleat = Cast.Cut(cleat, (-0.022f - (ax - 0.405f) - (p.Y - 0.125f)) * 0.7071f, 4f * mm);
            s = Cast.Union(s, cleat, 6f * mm);

            // Cored pockets in the ground face behind the cleats, over the back knuckles' webs.
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.150f, 0.098f, -0.040f), new Vector3(0.055f, 0.022f, 0.030f), 8f * mm), 3f * mm);
            s = Cast.Cut(s, Cast.Box(p, new Vector3(0.360f, 0.098f, -0.040f), new Vector3(0.040f, 0.022f, 0.030f), 8f * mm), 3f * mm);

            // The guide horn, tapering in both views.
            float hs = Cast.PrismX(p, RfHornSide, -0.1f, 0.1f, 5f * mm);
            float hf = Cast.PrismZ(p, RfHornFront, -0.2f, 0.2f, 4f * mm);
            s = Cast.Union(s, -Cast.Union(-hs, -hf, 5f * mm), 10f * mm);

            // Flush: the running face back to its plane outside the horn, the ends to the width.
            s = -Cast.Union(-s, MathF.Max(p.Y, 0.06f - ax), 1.5f * mm);
            s = -Cast.Union(-s, 0.5f - ax, 1.5f * mm);

            // The bores.
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, RfPinY, RfPinZ, RfPinR + 0.0015f, 0f));
            s = MathF.Max(s, -Cast.CylX(p, -1f, 1f, RfPinY, -RfPinZ, RfPinR + 0.0015f, 0f));
            return s;
        }
    }
}
