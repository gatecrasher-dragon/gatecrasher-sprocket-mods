using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ air-tyre wheel

        /// <summary>AirTyreWheel (vanilla 1000 x 200; its maps: design\vanilla\AirTyreWheel-textured.png): a pneumatic
        /// balloon tyre on a deep-dished steel wheel. The tyre (shared rubber): a flat crown with three zig-zag grooves
        /// running round it, 80 zigs (the tread in its normal map), bulging sidewalls widest at r 0.437, short radial
        /// notches round each shoulder. The wheel (painted): a flanged rim; a pressed disc whose cone runs back and in, with two
        /// opposed oval windows (user: a truck wheel's hand holes),
        /// down to a flat face deep inside the tyre, a pressed bead ring on it, six wheel nuts round the M26 road wheel's hub (user):
        /// six bulges carrying the cap bolts, a domed cap. Open at the back: the dish shows from behind.</summary>
        internal static readonly Gear.Spec AirTyreSpec = new() { Name = "Air-tyre road wheel", Diameter = 1.000f, Width = 0.200f, Symmetry = 2 };

        private const int AirZigs = 80, AirNotchEvery = 4;               // zigs round the crown; a shoulder notch at every 4th tip
        private const float AirHalf = 0.100f, AirCrown = 0.500f, AirEdge = 0.077f;

        internal static Gear.Mesh AirTyreWheel() => AirTyreWheel(240, false);

        /// <summary>`seg`: lathe segments for the steel (a multiple of 6). `light`: far-LOD build. Below 120 segments the
        /// tread is smooth.</summary>
        internal static Gear.Mesh AirTyreWheel(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Rubber };
            AirTyre(m, seg, light);
            m.Current = Paint;

            // The rim, a closed ring: the barrel's inside from front to back, the back flange and lip, the seat under the
            // tyre, the front lip and flange.
            var w = new List<Vector2> { new(0.083f, 0.248f), new(-0.083f, 0.248f), new(-0.083f, 0.248f) };
            var lip = new List<Vector2> { new(-0.083f, 0.266f), new(-0.082f, 0.2715f), new(-0.078f, 0.274f), new(-0.074f, 0.2705f), new(-0.070f, 0.264f) };
            w.AddRange(Spline(lip, light ? 1 : 3));
            var front = new List<Vector2>();
            for (int i = lip.Count - 1; i >= 0; i--) front.Add(new Vector2(-lip[i].X, lip[i].Y));
            w.AddRange(Spline(front, light ? 1 : 3));
            w.AddRange(new Vector2[] { new(0.083f, 0.248f), new(0.083f, 0.248f) });
            Gear.Lathe(m, Clean(w), seg);

            // The disc: a pressed sheet, a cone from the barrel down to a flat face deep in the tyre. Two opposed oval
            // windows through the cone, curved to follow the wheel (user: like a truck wheel's hand holes).
            Gear.Lathe(m, new List<Vector2> { new(0.0585f, 0.248f), new(ConeTopX, ConeOut) }, seg);
            Gear.Perforated(m, 2, (ac, t) =>
                {
                    double r = WinAt + WinHalfH * Math.Cos(t), a = ac + WinHalfL / WinAt * Math.Sin(t);
                    return new Vector2((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
                }, ConeIn,
                new Gear.DiscFace { X = ConeX, Slope = _ => ConeSlope, ROut = ConeOut, Facing = 1 },
                new Gear.DiscFace { X = r => ConeX(r) - Sheet, Slope = _ => ConeSlope, ROut = ConeOut, Facing = -1 },
                seg / 2, light ? 6 : 16, light ? 3 : 8);
            Gear.Lathe(m, new List<Vector2> { new(ConeTopX - Sheet, ConeOut), new(0.051f, 0.248f) }, seg);

            // Front: the cone rounding into the flat disc face, a pressed bead ring, the face in to the hub's foot.
            var f = new List<Vector2> { new(ConeX(ConeIn), ConeIn) };
            f.AddRange(Spline(new[] { new Vector2(ConeX(ConeIn), ConeIn), new Vector2(-0.050f, 0.167f), new Vector2(Face, 0.160f) }, light ? 2 : 5));
            int bs = light ? 4 : 8;
            for (int i = 0; i <= bs; i++)
            {
                double a = Math.PI * i / bs;
                f.Add(new Vector2(Face + 0.0035f * (float)Math.Sin(a), 0.150f + 0.005f * (float)Math.Cos(a)));
            }
            f.AddRange(new Vector2[] { new(Face, 0.145f), new(Face, 0f) });
            Gear.Lathe(m, Clean(f), seg);
            // Back: the axle boss, the back of the disc face, rounding into the back of the cone.
            var b = new List<Vector2>
            {
                new(-0.072f, 0f), new(-0.072f, 0.054f), new(-0.072f, 0.054f), new(-0.068f, 0.060f), new(-0.068f, 0.060f), new(Face - Sheet, 0.064f), new(Face - Sheet, 0.064f),
                new(Face - Sheet, 0.156f),
            };
            b.AddRange(Spline(new[] { new Vector2(Face - Sheet, 0.156f), new Vector2(-0.057f, 0.168f), new Vector2(ConeX(ConeIn) - Sheet, ConeIn) }, light ? 2 : 5));
            Gear.Lathe(m, Clean(b), seg);

            // The hub, after the M26 road wheel's: round, with six bulges along it carrying the cap bolts, a bevelled
            // groove near the top (the removable cap's joint), flat bolt seats on the bulges, the cap domed over.
            const double Core = 0.064, BossAt = 0.079, Boss = 0.013, Fillet = 0.002;
            Gear.LobedLathe(m, new List<Vector3>
            {
                new(Face, 0.064f, 1f),
                new(0.012f, 0.064f, 1f), new(0.012f, 0.064f, 1f),
                new(0.0145f, 0.0615f, 1f), new(0.0145f, 0.0615f, 1f),
                new(0.017f, 0.064f, 1f), new(0.017f, 0.064f, 1f),
                new(0.028f, 0.064f, 1f), new(0.028f, 0.064f, 1f),
                new(0.028f, 0.064f, 0f), new(0.028f, 0.064f, 0f),
                new(0.034f, 0.062f, 0f), new(0.040f, 0.057f, 0f), new(0.045f, 0.049f, 0f), new(0.049f, 0.039f, 0f),
                new(0.052f, 0.027f, 0f), new(0.054f, 0.013f, 0f), new(0.0545f, 0f, 0f),
            }, a => Gear.LobedRadius(a, Core, 6, BossAt, Boss, Fillet), Core, seg);
            Gear.BoltCircle(m, 6, (float)BossAt, 0.028f, across: 0.018f, headH: 0.011f, washerR: 0.0110f, washerH: light ? 0f : 0.0015f,
                            studR: 0.0045f, studH: light ? 0f : 0.005f);

            // Six wheel nuts on washers on the disc face, between the bulges, studs standing proud.
            Gear.BoltCircle(m, 6, 0.120f, Face, across: 0.026f, headH: 0.016f, washerR: 0.018f, washerH: light ? 0f : 0.003f,
                            phase: Math.PI / 6, studR: 0.009f, studH: light ? 0f : 0.008f);
            return m;
        }

        // The disc's cone: front face x(r), straight from r ConeIn to ConeOut; the sheet 7.4 mm thick along x.
        private const float ConeIn = 0.175f, ConeOut = 0.240f, ConeTopX = 0.050f, ConeSlope = (0.050f + 0.040f) / (0.240f - 0.175f);
        private const float Sheet = 0.0074f, Face = -0.055f;
        private const float WinAt = 0.2075f, WinHalfH = 0.024f, WinHalfL = 0.095f;   // windows: centre radius, half height, half length
        private static float ConeX(float r) => ConeTopX - (ConeOut - r) * ConeSlope;

        /// <summary>The tyre: one loft round the axle, from the back bead over the crown to the front bead.</summary>
        private static void AirTyre(Gear.Mesh m, int seg, bool light)
        {
            // Sidewall, back bead up to the crown edge (mirrored for the front).
            var side = Spline(new[]
            {
                new Vector2(-0.076f, 0.271f), new Vector2(-0.086f, 0.281f), new Vector2(-0.095f, 0.305f), new Vector2(-0.0995f, 0.360f),
                new Vector2(-0.0998f, 0.420f), new Vector2(-0.098f, 0.452f), new Vector2(-0.093f, 0.476f), new Vector2(-0.085f, 0.493f),
                new Vector2(-AirEdge, AirCrown),
            }, light ? 2 : 4);
            for (int i = 0; i < side.Count; i++) side[i] = new Vector2(MathF.Max(side[i].X, -AirHalf), MathF.Min(side[i].Y, AirCrown));
            side = Clean(side);
            // Each sidewall point's inward direction (for the shoulder notches).
            var inward = new Vector2[side.Count];
            for (int i = 0; i < side.Count; i++)
            {
                Vector2 d = side[Math.Min(i + 1, side.Count - 1)] - side[Math.Max(i - 1, 0)];
                inward[i] = Vector2.Normalize(new Vector2(d.Y, -d.X));      // right of walking up the back wall: into the tyre
            }

            if (seg < 120)
            {
                var p = new List<Vector2>(side);
                for (int i = side.Count - 1; i >= 0; i--) p.Add(new Vector2(-side[i].X, side[i].Y));
                Gear.Lathe(m, Clean(p), seg);
                return;
            }

            // Samples: every zig tip; round a notched tip, the notch's two walls (a pair of samples at each wall angle).
            const float Notch = 0.0032f;                                  // half the notch width at the crown, m
            double tipStep = Math.PI / AirZigs;
            var angles = new List<double>();
            var notch = new List<bool>();
            for (int j = 0; j < 2 * AirZigs; j++)
            {
                double t = j * tipStep;
                if (!light && j % AirNotchEvery == 0)
                {
                    double h = Notch / AirCrown;
                    angles.Add(t - h); notch.Add(false); angles.Add(t - h); notch.Add(true);
                    angles.Add(t); notch.Add(true);
                    angles.Add(t + h); notch.Add(true); angles.Add(t + h); notch.Add(false);
                }
                else { angles.Add(t); notch.Add(false); }
            }
            // Shift so the first sample's wall pair does not straddle angle 0 in the list order.
            double first = angles[0];
            for (int i = 0; i < angles.Count; i++) angles[i] -= first;

            // Groove offset at an angle: a triangle wave between the tips, +A at even tips.
            const float A = 0.005f;
            float Zig(double a)
            {
                double u = (a + first) / tipStep;                         // tips at whole numbers
                double f = u - Math.Floor(u);
                int j = (int)Math.Floor(u);
                float s0 = (j & 1) == 0 ? A : -A;
                return s0 + (float)f * (-2f * s0);
            }

            float[] grooves = { -0.040f, 0f, 0.040f };
            const float Top = 0.0045f, Bottom = 0.0025f, Depth = 0.011f;
            IReadOnlyList<Vector2> Profile(int i)
            {
                float d = Zig(angles[i]);
                var p = new List<Vector2>(side.Count * 2 + 14);
                for (int k = 0; k < side.Count; k++) p.Add(Dent(side[k], inward[k], notch[i]));
                foreach (float c in grooves)
                {
                    float g = c + d;
                    p.Add(new Vector2(g - Top, AirCrown)); p.Add(new Vector2(g - Bottom, AirCrown - Depth));
                    p.Add(new Vector2(g + Bottom, AirCrown - Depth)); p.Add(new Vector2(g + Top, AirCrown));
                }
                for (int k = side.Count - 1; k >= 0; k--)
                {
                    var q = Dent(side[k], inward[k], notch[i]);
                    p.Add(new Vector2(-q.X, q.Y));
                }
                return p;
            }
            Gear.Loft(m, angles, Profile, 35f);
        }

        /// <summary>A sidewall point pushed in by the shoulder notch where `on`: 4 mm deep over r 0.465 to 0.490.</summary>
        private static Vector2 Dent(Vector2 p, Vector2 inward, bool on)
        {
            if (!on) return p;
            float t = Math.Clamp((p.Y - 0.452f) / 0.013f, 0f, 1f) * (1f - Math.Clamp((p.Y - 0.490f) / 0.007f, 0f, 1f));
            return p + inward * (0.004f * t);
        }
    }
}
