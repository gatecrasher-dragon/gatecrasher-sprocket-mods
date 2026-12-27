using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ B1 track link

        /// <summary>B1Tracks (the Char B1's track), in the vanilla mesh's own frame and size (normalised to 1 m wide; its
        /// maps: all bare steel). Game frame: the running face at y = 0, the ground side +y; pins at y = 0.06,
        /// z = ±0.24 (pitch 0.48). A broad shoe plate (y 0.12 to 0.14), rounded in plan, with a transverse ridge grouser
        /// (to y 0.22); two side bars under it carry the front pin in their eyes, and the plate's rear tongue wraps the
        /// centre knuckle the next link's front pin runs through. The front pin is held by a nut outside each eye; bolt
        /// heads under the plate (vanilla). Detail sizes: one real mm is 1/460 (a 460 mm track).</summary>
        internal const float B1Width = 1.000f, B1Pitch = 0.480f;

        private const float B1Mm = 1f / 460f;
        private const float B1PinY = 0.060f, B1PinZ = 0.240f;
        private const float B1BarIn = 0.175f, B1BarOut = 0.250f, B1EyeR = 0.045f, B1KnuckleR = 0.042f, B1KnuckleOut = 0.165f;
        private const float B1PlateLo = 0.120f, B1PlateHi = 0.140f, B1Ridge = 0.220f;

        internal static Gear.Mesh B1Link() => B1Link(false);

        internal static Gear.Mesh B1Link(bool light)
        {
            const int Steel = 2;
            int round = light ? 10 : 32;
            float h = 1.25f * B1Mm * 1.3f;
            var m = new Gear.Mesh();
            var body = Cast.Mirrored(B1Field, new Vector3(0f, -0.0061f, -0.290f - 0.0047f), new Vector3(0.5f + 0.0043f, B1Ridge + 0.0057f, 0.300f + 0.0053f),
                                     h, light ? 2400 : 10000, Steel, (light ? 0.0004f : 0.00012f) / 0.46f, light ? 0.90f : 0.978f);
            // The plate's flat ends land a hair short of the plane after reduction: stretch across to the exact width.
            float reach = 0f;
            foreach (var q in body.P) reach = MathF.Max(reach, MathF.Abs(q.X));
            for (int i = 0; i < body.P.Count; i++) body.P[i] = new Vector3(body.P[i].X * 0.5f / reach, body.P[i].Y, body.P[i].Z);
            m.Append(body, Matrix4x4.Identity);

            // The front pin through both eyes, a nut and washer outside each.
            var half = new Gear.Mesh { Current = Steel };
            Gear.Lathe(half, new List<Vector2> { new(0.0005f, 0f), new(0.0005f, 0.020f), new(B1BarOut + 0.031f, 0.020f), new(B1BarOut + 0.034f, 0.017f), new(B1BarOut + 0.034f, 0f) },
                       round, centre: new Vector3(0f, B1PinY, B1PinZ));
            Gear.Bolt(half, new Vector3(B1BarOut, B1PinY, B1PinZ), 0.040f, 0.022f, 0.032f, 0.004f, 1);
            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);
            return m;
        }

        /// <summary>The plate's plan outline (x, z), full width; ends rounded, the front clear of the next link's plate.</summary>
        private static readonly Vector2[] B1Plan = B1PlanOutline();

        /// <summary>Straight front and rear edges and flat ends, joined by elliptical corners.</summary>
        private static Vector2[] B1PlanOutline()
        {
            var half = new List<Vector2>();
            for (int i = 0; i <= 12; i++) { double a = Math.PI / 2 * i / 12; half.Add(new Vector2(0.300f + 0.200f * (float)Math.Sin(a), 0.100f + 0.162f * (float)Math.Cos(a))); }
            for (int i = 0; i <= 12; i++) { double a = Math.PI / 2 * i / 12; half.Add(new Vector2(0.320f + 0.180f * (float)Math.Cos(a), -0.020f - 0.192f * (float)Math.Sin(a))); }
            var r = new List<Vector2>(half);
            for (int i = half.Count - 1; i >= 0; i--) r.Add(new Vector2(-half[i].X, half[i].Y));
            return r.ToArray();
        }

        /// <summary>The grouser's section (z, y): a ridge with flat-topped crown, broad foot on the plate.</summary>
        private static readonly Vector2[] B1RidgeSection =
            { new(-0.078f, 0.132f), new(0.138f, 0.132f), new(0.098f, 0.172f), new(0.046f, B1Ridge), new(0.014f, B1Ridge), new(-0.038f, 0.172f) };

        private static float B1PrismY(Vector3 p, Vector2[] xz, float y0, float y1, float r)
        {
            float d = Cast.Poly(new Vector2(p.X, p.Z), xz);
            d += r;   // shrink the plan by r, then grow it back below (corners and edges rounded with r)
            float dy = MathF.Abs(p.Y - (y0 + y1) * 0.5f) - ((y1 - y0) * 0.5f - r);
            return MathF.Sqrt(MathF.Pow(MathF.Max(d, 0f), 2) + MathF.Pow(MathF.Max(dy, 0f), 2)) + MathF.Min(MathF.Max(d, dy), 0f) - r;
        }

        /// <summary>The casting over x ≥ 0 (game frame, normalised).</summary>
        private static float B1Field(Vector3 p)
        {
            float mm = B1Mm;
            float ax = p.X;
            float s = B1PrismY(p, B1Plan, B1PlateLo, B1PlateHi, 3f * mm);

            // The ridge grouser across the shoe, its ends leaning in.
            float g = Cast.PrismX(p, B1RidgeSection, -0.460f, 0.460f, 5f * mm);
            float end = (ax - 0.460f + (p.Y - 0.132f) * 0.9f) / 1.345f;
            g = -Cast.Union(-g, -end, 8f * mm);
            s = Cast.Union(s, g, 10f * mm);

            // The rear tongue: a web from the plate down round the centre knuckle.
            float knuckle = Cast.CylX(p, -B1KnuckleOut, B1KnuckleOut, B1PinY, -B1PinZ, B1KnuckleR, 3f * mm);
            float web = Cast.Box(p, new Vector3(0f, 0.090f, -0.222f), new Vector3(B1KnuckleOut, 0.028f, 0.022f), 3f * mm);
            float tongue = Cast.Union(knuckle, web, 8f * mm);
            tongue = MathF.Max(tongue, -Cast.CylX(p, -1f, 1f, B1PinY, -B1PinZ, 0.0205f, 0f));          // the bore
            s = Cast.Union(s, tongue, 8f * mm);

            // The side bars: the running face on their feet, an eye round the front pin, lightened by a pocket.
            float bar = Cast.Box(p, new Vector3((B1BarIn + B1BarOut) / 2f, 0.065f, 0.020f), new Vector3((B1BarOut - B1BarIn) / 2f, 0.065f, 0.205f), 6f * mm);
            float eye = Cast.CylX(p, B1BarIn, B1BarOut, B1PinY, B1PinZ, B1EyeR, 3f * mm);
            bar = Cast.Union(bar, eye, 10f * mm);
            bar = -Cast.Union(-bar, p.Y, 1.5f * mm);                                                     // flat feet
            float pocket = Cast.Box(p, new Vector3(B1BarOut, 0.068f, 0.010f), new Vector3(0.022f, 0.030f, 0.110f), 8f * mm);
            bar = Cast.Cut(bar, pocket, 3f * mm);
            bar = MathF.Max(bar, -Cast.CylX(p, -1f, 1f, B1PinY, B1PinZ, 0.0205f, 0f));                  // the bore
            s = Cast.Union(s, bar, 8f * mm);

            // Square bolt heads under the plate (vanilla), each on a round seat.
            foreach (var (bx, bz) in new[] { (0.154f, -0.126f), (0.272f, 0.150f), (0.300f, -0.060f), (0.420f, 0.040f) })
            {
                float seat = Cast.CylY(p, bx, bz, 0.024f);
                seat = MathF.Max(seat, MathF.Abs(p.Y - (B1PlateLo - 0.003f)) - 0.003f);
                float head = Cast.Box(p, new Vector3(bx, B1PlateLo - 0.012f, bz), new Vector3(0.016f, 0.008f, 0.016f), 2f * mm);
                s = Cast.Union(s, Cast.Union(seat, head, 2f * mm), 3f * mm);
            }
            // Flush faces blend with a bulge: trim the plate's outer ends back to their plane.
            return -Cast.Union(-s, 0.5f - ax, 1.5f * mm);
        }
    }
}
