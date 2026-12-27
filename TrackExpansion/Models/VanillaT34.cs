using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ T-34 road wheel

        /// <summary>t34Roadwheel (Roadwheel02), built to the vanilla model's form: the cast wheel with a rubber tyre (shared
        /// rubber) on a steel rim; a cast disc 17 mm thick set deep at the back, flat round the hub with six small holes,
        /// then curving forward to the rim through twelve large holes; six long ribs from the hub collar to the rim and six
        /// short ones between them on the outer cone; a hub collar and drum with a domed cap.</summary>
        internal static readonly Gear.Spec T34Spec = new() { Name = "T-34 road wheel", Diameter = 1.000f, Width = 0.212f, Symmetry = 6 };

        internal static Gear.Mesh T34Wheel() => T34Wheel(240, false);

        private const float T34T = 0.017f, T34In = 0.123f, T34Step = 0.240f, T34Rim = 0.392f;

        /// <summary>The disc's front face: flat 74 mm behind the mid plane round the hub, curving forward from r 0.240 to
        /// 29 mm behind it at the rim.</summary>
        internal static float T34Front(float r) { float u = MathF.Max(0f, (r - T34Step) / (T34Rim - T34Step)); return -0.074f + 0.045f * MathF.Pow(u, 1.4f); }
        private static float T34Slope(float r) { float u = MathF.Max(0f, (r - T34Step) / (T34Rim - T34Step)); return u <= 0f ? 0f : 0.045f * 1.4f * MathF.Pow(u, 0.4f) / (T34Rim - T34Step); }

        /// <summary>`seg`: lathe segments (a multiple of 24). `light`: far-LOD build.</summary>
        internal static Gear.Mesh T34Wheel(int seg, bool light)
        {
            const float H = 0.098f, R = 0.500f, Seat = 0.432f, Lip = 0.412f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: square-backed, chamfered shoulders, its front face standing on the rim's lip.
            var t = Rounded(new[]
            {
                new Vector2(-H, Seat), new Vector2(-H, 0.476f), new Vector2(-0.074f, R), new Vector2(0.064f, R),
                new Vector2(0.094f, 0.470f), new Vector2(0.094f, Lip),
            }, new[] { 0f, 0.010f, 0.014f, 0.014f, 0.010f, 0f }, light ? 2 : 3);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The steel rim: behind the disc, its bore and back face; in front, its lip's face and bore, stepping down 13 mm at
            // the ribs' ends, 37 mm in front of the mid plane (as the vanilla model; user).
            float back = T34Front(T34Rim) - T34T, front = T34Front(T34Rim);
            var rb = Rounded(new[] { new Vector2(back, T34Rim), new Vector2(-H, T34Rim), new Vector2(-H, Seat) }, new[] { 0f, 0.004f, 0f }, bend);
            Gear.Lathe(m, Clean(rb), seg);
            var rf = Rounded(new[] { new Vector2(0.094f, Lip), new Vector2(0.094f, 0.405f), new Vector2(0.037f, 0.405f), new Vector2(0.037f, T34Rim), new Vector2(front, T34Rim) },
                             new[] { 0f, 0.004f, 0.003f, 0.003f, 0f }, bend);
            Gear.Lathe(m, Clean(rf), seg);

            // The disc: the flat inner part with six small holes, the cone with twelve large ones.
            int edge = light ? 4 : 10, band = light ? 2 : 4;
            Gear.DiscFace F(float rOut) => new() { X = T34Front, Slope = T34Slope, ROut = rOut, Facing = 1 };
            Gear.DiscFace B(float rOut) => new() { X = r => T34Front(r) - T34T, Slope = T34Slope, ROut = rOut, Facing = -1 };
            Gear.Perforated(m, 6, Gear.RoundHole(0.188f, 0.017f), T34In, F(T34Step), B(T34Step), seg / 6, edge, band);
            Gear.Perforated(m, 12, Gear.RoundHole(0.323f, 0.037f), T34Step, F(T34Rim), B(T34Rim), seg / 12, edge, band);

            // The hub. Behind: a boss with a shallow centre recess. In front: the collar, the drum and the domed cap.
            var hb = Rounded(new[]
            {
                new Vector2(-0.100f, 0f), new Vector2(-0.100f, 0.040f), new Vector2(-0.106f, 0.046f), new Vector2(-0.106f, 0.109f),
                new Vector2(T34Front(T34In) - T34T, 0.109f), new Vector2(T34Front(T34In) - T34T, T34In),
            }, new[] { 0f, 0.002f, 0.002f, 0.004f, 0.004f, 0f }, bend);
            Gear.Lathe(m, Clean(hb), seg);
            var hf = Rounded(new[]
            {
                new Vector2(T34Front(T34In), T34In), new Vector2(-0.007f, T34In), new Vector2(-0.007f, 0.110f), new Vector2(0.054f, 0.110f),
                new Vector2(0.054f, 0.080f),
            }, new[] { 0f, 0.004f, 0.003f, 0.005f, 0f }, bend);
            hf.AddRange(Spline(new[] { new Vector2(0.054f, 0.080f), new Vector2(0.070f, 0.072f), new Vector2(0.085f, 0.058f),
                                       new Vector2(0.097f, 0.038f), new Vector2(0.104f, 0.018f), new Vector2(0.106f, 0f) }, light ? 2 : 5));
            Gear.Lathe(m, Clean(hf), seg);

            // The ribs: six long ones from the collar to the rim, climbing to the rim's front as the vanilla ones do (user), six
            // short ones on the cone between them, rising from it and climbing to the same height (user).
            int st = light ? 8 : 24, arc = light ? 2 : 5;
            Gear.Pattern(m, 6, one => Rib(one, new[] { (0.116f, -0.020f), (0.200f, -0.022f), (0.270f, -0.024f), (0.330f, 0.004f), (0.397f, 0.037f) }, 0.016f, 0.010f, st, arc, false));
            Gear.Pattern(m, 6, one => Rib(one, new[] { (0.246f, -0.070f), (0.275f, -0.040f), (0.310f, -0.036f), (0.350f, -0.002f), (0.397f, 0.037f) }, 0.012f, 0.009f, st, arc, true), Math.PI / 6);
            return m;
        }

        /// <summary>One rib on the disc's front face, along angle 0: its top line (r, x) through `top`, a
        /// rounded crown; half width tapering from `hwIn` to `hwOut`; its foot sunk 4 mm into the disc. `ramp`: the first point sits on the disc (the rib rises from it).</summary>
        private static void Rib(Gear.Mesh m, (float R, float X)[] top, float hwIn, float hwOut, int stations, int arc, bool ramp, Func<float, float> face = null)
        {
            face ??= T34Front;
            var pts = new List<Vector2>(); foreach (var p in top) pts.Add(new Vector2(p.R, p.X));
            float r0 = top[0].R, r1 = top[^1].R;
            float TopAt(float r)
            {
                for (int i = 0; i + 1 < top.Length; i++)
                    if (r <= top[i + 1].R)
                    {
                        // Catmull-Rom through the top points (no flat spots at them), ends clamped.
                        float u = (r - top[i].R) / (top[i + 1].R - top[i].R);
                        float p0 = top[Math.Max(i - 1, 0)].X, p1 = top[i].X, p2 = top[i + 1].X, p3 = top[Math.Min(i + 2, top.Length - 1)].X;
                        return 0.5f * (2f * p1 + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u + (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u);
                    }
                return top[^1].X;
            }
            // The cross-section: up one side, over a half-round crown, down the other.
            var sec = new List<(float Y, float Down)>();                     // lateral offset, depth below the crown line
            sec.Add((-1f, -1f));                                               // unit half width; scaled per station
            for (int k = 0; k <= 2 * arc; k++) { double a = Math.PI * k / (2 * arc); sec.Add(((float)-Math.Cos(a), 1f - (float)Math.Sin(a))); }
            sec.Add((1f, -1f));
            var P = new Vector3[stations + 1, sec.Count];
            for (int i = 0; i <= stations; i++)
            {
                float r = r0 + (r1 - r0) * i / stations;
                float fr = face(r), baseX = fr - 0.004f, topX = MathF.Max(TopAt(r), fr + (ramp && i == 0 ? 0f : 0.002f));
                if (ramp && i == 0) topX = fr;
                float h = topX - baseX;
                float hw = (hwIn + (hwOut - hwIn) * (r - r0) / (r1 - r0)) * (ramp && i == 0 ? 0.7f : 1f);
                for (int k = 0; k < sec.Count; k++)
                {
                    var (y, d) = sec[k];
                    float x = d < 0f ? baseX : topX - MathF.Min(d * hw, h);
                    float yy = y * hw;
                    P[i, k] = new Vector3(x, r, yy);
                }
            }
            var N = new Vector3[stations + 1, sec.Count];
            for (int i = 0; i < stations; i++)
                for (int k = 0; k + 1 < sec.Count; k++)
                {
                    var n = Vector3.Cross(P[i + 1, k] - P[i, k], P[i, k + 1] - P[i, k]);
                    if (n.LengthSquared() < 1e-14f) n = Vector3.Cross(P[i + 1, k + 1] - P[i, k + 1], P[i, k + 1] - P[i, k]);
                    if (n.LengthSquared() < 1e-14f) continue;
                    n = Vector3.Normalize(n);
                    N[i, k] += n; N[i + 1, k] += n; N[i, k + 1] += n; N[i + 1, k + 1] += n;
                }
            Vector3 Nn(int i, int k) => N[i, k].LengthSquared() > 0f ? Vector3.Normalize(N[i, k]) : Vector3.UnitX;
            for (int i = 0; i < stations; i++)
                for (int k = 0; k + 1 < sec.Count; k++)
                {
                    Vector3 a = P[i, k], b = P[i + 1, k], c = P[i + 1, k + 1], d = P[i, k + 1];
                    var o = Vector3.Cross(b - a, d - a);
                    if (o.LengthSquared() < 1e-14f) o = Vector3.Cross(c - b, d - b);
                    Vector2 U(Vector3 p) => new(p.Y, p.Z + p.X);
                    if (Vector3.Cross(b - a, c - a).LengthSquared() > 1e-16f) m.Tri(a, b, c, Nn(i, k), Nn(i + 1, k), Nn(i + 1, k + 1), U(a), U(b), U(c), o);
                    if (Vector3.Cross(c - a, d - a).LengthSquared() > 1e-16f) m.Tri(a, c, d, Nn(i, k), Nn(i + 1, k + 1), Nn(i, k + 1), U(a), U(c), U(d), o);
                }
        }
    }
}
