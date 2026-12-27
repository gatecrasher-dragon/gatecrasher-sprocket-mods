using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------- triple-pad link

        /// <summary>triplePadTrackBeltSegment (mesh TriplePadTrack), to the vanilla mesh's proportions (user: follow vanilla):
        /// 1.000 wide, pitch 0.300, 0.140 thick. Game frame: the running face at y = 0, the ground side +y, the horn toward -y;
        /// pins at z = ±0.150, y = 0.050. One steel casting: a plate across the full width carrying three tall drafted
        /// rubber pads (a long one in the middle, a short one at each end; user: a Challenger or Vickers MBT track, so
        /// Chieftain-family rubber pads), each bedded in a cast steel seat; two knuckles a side on the front pin, a centre
        /// knuckle and two a side on the back; a drafted horn under the middle. The shoe bare steel (vanilla maps:
        /// TriplePadTrackBeltSegment), the pads our shared rubber.
        /// Detail sizes: one detail mm is 0.002 (the link is twice the T66's size), so the fillets span several mesh cells.</summary>
        internal const float TriplePadWidth = 1.000f, TriplePadPitch = 0.300f;

        private const float TpMm = 0.002f;
        private const float TpPinY = 0.050f, TpPinZ = 0.150f, TpKnR = 0.049f, TpPinR = 0.022f, TpGap = 0.004f;
        private const float TpFace = 0.050f, TpTop = 0.140f, TpPlateZ = 0.096f, TpPlateX = 0.494f;
        private const float TpSeat = 0.078f, TpCup = 0.062f, TpWall = 0.009f;

        /// <summary>The front pin's knuckles over x ≥ 0, and the back pin's (vanilla's, with a running gap between).</summary>
        private static readonly (float A, float B)[] TpFrontKn = { (0.050f, 0.150f), (0.250f, 0.350f) };
        private static readonly (float A, float B)[] TpBackKn = { (-0.050f, 0.050f), (0.150f, 0.250f), (0.350f, 0.450f) };

        /// <summary>The pads over x ≥ 0: base span and top span in x (vanilla: drafted 0.02 a side).</summary>
        private static readonly (float C, float Base, float Top)[] TpPads = { (0f, 0.200f, 0.180f), (0.390f, 0.090f, 0.070f) };

        internal static Gear.Mesh TriplePadLink() => TriplePadLink(false);

        internal static Gear.Mesh TriplePadLink(bool light)
        {
            const int Rubber = 1, Steel = 2;
            int round = light ? 10 : 20;
            float h = 0.6f * TpMm;
            var m = new Gear.Mesh();
            var pads = Cast.Mirrored(TpPadField, new Vector3(0f, 0.045f, -0.105f), new Vector3(0.505f, 0.155f, 0.105f),
                                     h, light ? 1500 : 6000, Rubber, light ? 0.00035f : 0.00012f, light ? 0.90f : 0.985f);
            m.Append(pads, Matrix4x4.Identity);
            var body = Cast.Mirrored(TpField, new Vector3(0f, -0.160f, -0.215f), new Vector3(0.525f, 0.160f, 0.215f),
                                     h, light ? 2500 : 12000, Steel, light ? 0.00035f : 0.00012f, light ? 0.90f : 0.985f);
            m.Append(body, Matrix4x4.Identity);

            // The pin on the back line through every back knuckle and the next link's front ones, its round head proud
            // of the outer knuckle with a chamfered crown; the head sets the link's width.
            var half = new Gear.Mesh { Current = Steel };
            var prof = new List<Vector2>
            {
                new(0.0003f, 0f), new(0.0003f, TpPinR), new(0.452f, TpPinR), new(0.452f, 0.040f), new(0.493f, 0.040f), new(0.500f, 0.033f), new(0.500f, 0f),
            };
            Gear.Lathe(half, prof, round, centre: new Vector3(0f, TpPinY, -TpPinZ));
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>A rounded box drafted inward toward its top (+y): half sizes at the base, shrinking by the given amounts
        /// at the top.</summary>
        private static float TpDrafted(Vector3 p, float cx, float y0, float y1, float hxBase, float hxTop, float hzBase, float hzTop, float r)
        {
            float t = Math.Clamp((p.Y - y0) / (y1 - y0), 0f, 1f);
            float hx = hxBase + (hxTop - hxBase) * t, hz = hzBase + (hzTop - hzBase) * t;
            float dx = MathF.Abs(p.X - cx) - hx + r, dy = MathF.Abs(p.Y - (y0 + y1) / 2) - (y1 - y0) / 2 + r, dz = MathF.Abs(p.Z) - hz + r;
            var q = new Vector3(MathF.Max(dx, 0f), MathF.Max(dy, 0f), MathF.Max(dz, 0f));
            return (q.Length() + MathF.Min(MathF.Max(dx, MathF.Max(dy, dz)), 0f) - r) * 0.97f;
        }

        /// <summary>The rubber pads over x ≥ 0: each a drafted block bedded in its steel seat, its crown and edges rounded
        /// (vanilla's pad tops; the seat takes the vanilla pad's base).</summary>
        private static float TpPadField(Vector3 p)
        {
            float pads = float.MaxValue;
            foreach (var (c, b, t) in TpPads)
                pads = MathF.Min(pads, TpDrafted(p, c, TpCup + 0.0005f, TpTop, b - TpWall - 0.0005f, t, 0.090f - TpWall - 0.0005f, 0.070f, 6f * TpMm));
            return pads;
        }

        /// <summary>The link over x ≥ 0. Every join filleted, the walls drafted, as cast.</summary>
        private static float TpField(Vector3 p)
        {
            float mm = TpMm, ax = p.X;

            // The plate: running face flat at y = 0, ground face at TpFace, its ends rounded.
            float s = Cast.Box(p, new Vector3(0f, TpFace / 2, 0f), new Vector3(TpPlateX, TpFace / 2, TpPlateZ), 4f * mm);

            // The knuckles: a round boss on each pin with a web down to the plate's edge; a running gap from the next link's.
            float kn = float.MaxValue;
            foreach (var (a, b) in TpFrontKn)
            {
                float k = Cast.CylX(p, a + TpGap / 2, b - TpGap / 2, TpPinY, TpPinZ, TpKnR, 4f * mm);
                k = Cast.Union(k, Cast.Box(p, new Vector3((a + b) / 2, 0.0485f, 0.120f), new Vector3((b - a - TpGap) / 2, 0.0485f, 0.030f), 4f * mm), 3f * mm);
                kn = MathF.Min(kn, k);
            }
            foreach (var (a, b) in TpBackKn)
            {
                float lo = a < 0f ? a : a + TpGap / 2;
                float k = Cast.CylX(p, lo, b - TpGap / 2, TpPinY, -TpPinZ, TpKnR, 4f * mm);
                k = Cast.Union(k, Cast.Box(p, new Vector3((lo + b - TpGap / 2) / 2, 0.0485f, -0.120f), new Vector3((b - TpGap / 2 - lo) / 2, 0.0485f, 0.030f), 4f * mm), 3f * mm);
                kn = MathF.Min(kn, k);
            }
            s = Cast.Union(s, kn, 3f * mm);

            // The pad seats on the ground face: a low drafted cup under each rubber pad, its rim rounded, its root filleted.
            float seats = float.MaxValue, cups = float.MaxValue;
            foreach (var (c, b, t) in TpPads)
            {
                seats = MathF.Min(seats, TpDrafted(p, c, 0.040f, TpSeat, b, b - 0.003f, 0.090f, 0.088f, 5f * mm));
                cups = MathF.Min(cups, TpDrafted(p, c, TpCup, 0.120f, b - TpWall, b - TpWall, 0.090f - TpWall, 0.090f - TpWall, 3f * mm));
            }
            s = Cast.Union(s, seats, 6f * mm);
            s = Cast.Cut(s, cups, 2f * mm);

            // The horn on the running side under the middle: drafted in both views, its tip and edges rounded, its root
            // filleted into the plate.
            float tt = Math.Clamp(-p.Y / 0.140f, 0f, 1f);
            float hw = 0.050f - 0.030f * tt, hz = 0.060f - 0.020f * tt * tt;
            const float er = 5f * TpMm;
            float hx = ax - hw + er, hzz = MathF.Abs(p.Z) - hz + er;
            var q = new Vector2(MathF.Max(hx, 0f), MathF.Max(hzz, 0f));
            float horn = (q.Length() + MathF.Min(MathF.Max(hx, hzz), 0f) - er) * 0.95f;
            horn = -Cast.Union(-horn, -(-0.140f - p.Y), 5f * mm);
            horn = MathF.Max(horn, p.Y - 0.03f);
            s = Cast.Union(s, horn, 8f * mm);

            // Nothing past the running face but the horn: the plate's inner face flat for the wheels.
            s = MathF.Max(s, MathF.Min(-p.Y, horn + 0.0005f));

            // The pins' bores through every knuckle, their mouths eased.
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, TpPinY, TpPinZ, TpPinR + 0.0015f, 0f), 1.5f * mm);
            s = Cast.Cut(s, Cast.CylX(p, -1f, 1f, TpPinY, -TpPinZ, TpPinR + 0.0015f, 0f), 1.5f * mm);
            return s;
        }
    }
}
