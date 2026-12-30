using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Covenanter wheel

        /// <summary>CovenanterRoadwheel (vanilla 1000 x 200 body, its hub cap 10 mm proud; its maps:
        /// design\vanilla\CovenanterRoadwheel-textured.png; photo: IWM KID 778). A thick rubber band the full width with
        /// thirty-six round dimples moulded into each face (its normal map; user: dimples in the rubber, nothing in them);
        /// a single steel sheet falling 70 mm from the rim to a hub drum (user: far deeper), the rim barrel open behind, ten bolts round its middle on both faces; a hub flange with
        /// six bolts and a domed cap in front, a plain boss behind.</summary>
        internal static readonly Gear.Spec CovenanterSpec = new() { Name = "Covenanter road wheel", Diameter = 1.000f, Width = 0.210f, Symmetry = 2 };

        internal static Gear.Mesh CovenanterWheel() => CovenanterWheel(252, false);

        /// <summary>`seg`: lathe segments (a multiple of 36). `light`: far-LOD build.</summary>
        internal static Gear.Mesh CovenanterWheel(int seg, bool light)
        {
            const float H = 0.100f, R = 0.500f, Bore = 0.432f, Rim = 0.080f;
            var m = new Gear.Mesh { Current = Rubber };
            int arc = light ? 2 : 5;

            // The rubber band: exposed bore and corner behind; the faces (with their dimples, below); the rounded tread.
            const float FaceIn = Bore + 0.003f, FaceOut = R - 0.007f;
            var t = new List<Vector2> { new(-Rim, Bore), new(-H + 0.003f, Bore) };
            t.AddRange(Gear.Arc(new Vector2(-H + 0.003f, Bore + 0.003f), 0.003f, -Math.PI / 2, -Math.PI, arc));
            Gear.Lathe(m, Clean(t), seg);
            t = new List<Vector2>();
            t.AddRange(Gear.Arc(new Vector2(-H + 0.007f, R - 0.007f), 0.007f, Math.PI, Math.PI / 2, arc));
            t.AddRange(Gear.Arc(new Vector2(H - 0.007f, R - 0.007f), 0.007f, Math.PI / 2, 0, arc));
            Gear.Lathe(m, Clean(t), seg);
            t = new List<Vector2>();
            t.AddRange(Gear.Arc(new Vector2(H - 0.003f, Bore + 0.003f), 0.003f, 0, -Math.PI / 2, arc));
            t.Add(new Vector2(Rim, Bore));
            Gear.Lathe(m, Clean(t), seg);

            // Thirty-six round dimples moulded into each face.
            const int N = 36;
            const float DimpleAt = 0.4655f, DimpleR = 0.0130f, DimpleD = 0.006f;
            int edge = light ? 2 : 4;
            Gear.Perforated(m, N, Gear.RoundHole(DimpleAt, DimpleR), FaceIn,
                new Gear.DiscFace { X = _ => H, Slope = _ => 0f, ROut = FaceOut, Facing = 1 },
                new Gear.DiscFace { X = _ => H - DimpleD, Slope = _ => 0f, ROut = FaceOut, Facing = -1 },
                seg / N, edge, light ? 1 : 2);
            Gear.Perforated(m, N, Gear.RoundHole(DimpleAt, DimpleR), FaceIn,
                new Gear.DiscFace { X = _ => -H + DimpleD, Slope = _ => 0f, ROut = FaceOut, Facing = 1 },
                new Gear.DiscFace { X = _ => -H, Slope = _ => 0f, ROut = FaceOut, Facing = -1 },
                seg / N, edge, light ? 1 : 2);
            Gear.Pattern(m, N, one =>
            {
                Gear.Lathe(one, new List<Vector2> { new(H - DimpleD, DimpleR), new(H - DimpleD, 0f) }, 4 * edge, new Vector3(0f, DimpleAt, 0f));
                Gear.Lathe(one, new List<Vector2> { new(-H + DimpleD, 0f), new(-H + DimpleD, DimpleR) }, 4 * edge, new Vector3(0f, DimpleAt, 0f));
            }, Math.PI / N);
            m.Current = Paint;

            // The wheel, one closed loop: the back boss, the back of the disc, the rim under the tyre, the disc's front,
            // the hub flange and the cap.
            var w = new List<Vector2>
            {
                new(-H, 0f), new(-H, 0.096f), new(-H, 0.096f), new(-0.096f, 0.100f), new(-0.096f, 0.100f), new(-0.020f, 0.100f),
            };
            w.AddRange(Gear.Arc(new Vector2(-0.020f, 0.110f), 0.010f, -Math.PI / 2, 0, arc));            // into the boss's back
            // The disc is one pressed sheet sitting deep in the wheel, nearly flat, brought out by one large step and
            // then out to the rim; every bend rounded (user; design\reference\covenanter-wheel-photo.jpg). Its back is the
            // front set 6 mm in.
            var front = new[]
            {
                new Vector2(0.078f, 0.398f), new Vector2(0.044f, 0.350f), new Vector2(-0.030f, 0.334f), new Vector2(-0.034f, 0.270f),
                new Vector2(-0.037f, 0.200f), new Vector2(0.046f, 0.172f),
            };
            var radii = new[] { 0f, 0.012f, 0.014f, 0.060f, 0.009f, 0f };
            int bend = light ? 3 : 8;
            var back = new List<Vector2> { new(-0.010f, 0.110f) };
            var backR = new List<float> { 0f };
            for (int i = front.Length - 2; i >= 0; i--) { back.Add(front[i] - new Vector2(0.006f, 0.006f)); backR.Add(radii[i] > 0f ? radii[i] + (i == 1 ? -0.006f : 0.006f) : 0f); }
            backR[backR.Count - 1] = 0f;
            w.AddRange(Rounded(back, backR, bend));
            w.AddRange(new Vector2[]
            {
                new(0.072f, 0.405f), new(0.072f, 0.405f), new(-Rim + 0.004f, 0.405f), new(-Rim + 0.004f, 0.405f),     // inside the barrel
                new(-Rim, 0.409f), new(-Rim, 0.409f),
                new(-Rim, Bore), new(-Rim, Bore), new(Rim - 0.002f, Bore), new(Rim - 0.002f, Bore),                     // under the rubber
            });
            // Its front: a heavy rolled lip at the rim, standing nearly level with the rubber; the sheet running in from it
            // to one large rounded step down; the nearly flat disc, 115 mm below the lip, carrying ten bolts; a tall pressed
            // cone up to the hub plate; a collar and a big domed cap.
            w.AddRange(Gear.Arc(new Vector2(0.078f, 0.415f), 0.017f, Math.PI / 2 - 0.12, -Math.PI / 2, light ? 4 : 10));   // the lip
            w.AddRange(Rounded(front, radii, bend));
            w.AddRange(new Vector2[]
            {
                new(0.050f, 0.168f), new(0.050f, 0.132f),                                                          // the hub plate
            });
            w.AddRange(Spline(new[] { new Vector2(0.050f, 0.132f), new Vector2(0.056f, 0.128f), new Vector2(0.068f, 0.122f), new Vector2(0.074f, 0.116f) }, light ? 2 : 4));   // the collar
            w.AddRange(new Vector2[]
            {
                new(0.076f, 0.112f), new(0.076f, 0.112f), new(0.076f, 0.093f), new(0.076f, 0.093f),            // its face
                new(0.080f, 0.089f), new(0.080f, 0.089f), new(0.094f, 0.089f),                                    // the cap's drum
            });
            w.AddRange(Spline(new[] { new Vector2(0.094f, 0.089f), new Vector2(0.101f, 0.082f), new Vector2(0.106f, 0.062f),
                                      new Vector2(0.109f, 0.032f), new Vector2(0.110f, 0f) }, light ? 2 : 6));   // its dome
            for (int i = 0; i < w.Count; i++) w[i] = new Vector2(MathF.Min(w[i].X, 0.110f), w[i].Y);
            Gear.Lathe(m, Clean(w), seg);

            // Ten bolts on the flat disc, their nuts on its back.
            foreach (int side in new[] { 1, -1 })
                Gear.BoltCircle(m, 10, 0.256f, side > 0 ? -0.0345f : -0.0405f, across: 0.042f, headH: 0.024f, washerR: 0.0285f, washerH: light ? 0f : 0.004f,
                                facing: side, phase: Math.PI / 10, studR: 0.0095f, studH: light ? 0f : 0.009f);

            // Six small bolts round the collar's face.
            Gear.BoltCircle(m, 6, 0.1025f, 0.076f, across: 0.018f, headH: 0.011f, washerR: 0.0105f, washerH: light ? 0f : 0.002f,
                            phase: Math.PI / 6, studR: 0.0045f, studH: light ? 0f : 0.005f);
            return m;
        }

        /// <summary>A pressed profile through `corners`, each inside corner rounded with an arc of its radius in `radii`
        /// (0 keeps it sharp), tangent to both sides; `n` points per arc.</summary>
        internal static List<Vector2> Rounded(IList<Vector2> corners, IList<float> radii, int n)
        {
            var o = new List<Vector2> { corners[0] };
            for (int i = 1; i < corners.Count - 1; i++)
            {
                Vector2 c = corners[i], a = Vector2.Normalize(corners[i - 1] - c), b = Vector2.Normalize(corners[i + 1] - c);
                float th = MathF.Acos(Math.Clamp(Vector2.Dot(a, b), -1f, 1f));
                if (radii[i] <= 0f || th > 3.13f) { o.Add(c); continue; }
                float t = radii[i] / MathF.Tan(th / 2f);
                t = MathF.Min(t, 0.45f * MathF.Min(Vector2.Distance(corners[i - 1], c), Vector2.Distance(corners[i + 1], c)));
                float rr = t * MathF.Tan(th / 2f);
                Vector2 pa = c + a * t, pb = c + b * t, centre = c + Vector2.Normalize(a + b) * (rr / MathF.Sin(th / 2f));
                double a0 = Math.Atan2(pa.Y - centre.Y, pa.X - centre.X), a1 = Math.Atan2(pb.Y - centre.Y, pb.X - centre.X);
                double d = a1 - a0;
                while (d > Math.PI) d -= 2 * Math.PI;
                while (d < -Math.PI) d += 2 * Math.PI;
                for (int k = 0; k <= n; k++)
                {
                    double ang = a0 + d * k / n;
                    o.Add(centre + rr * new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang)));
                }
            }
            o.Add(corners[corners.Count - 1]);
            return o;
        }
    }
}
