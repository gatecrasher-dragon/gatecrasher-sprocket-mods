using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// Scratch-built replacements for the base game's running gear (design\vanilla\plan.md). Each keeps its vanilla
    /// mesh's size and proportions (the game scales a mesh to the part's stated size), with the vanilla mesh only as the
    /// design reference (design\vanilla\[name].png). Metres, axle on X, +x the outer face.
    /// </summary>
    internal static partial class Vanilla
    {
        private const int Paint = 0, Rubber = 1, Steel = 2;

        /// <summary>A rubber tyre across the rim between ±half at the bed radius, its tread at `r`, with round shoulders.</summary>
        private static void Tyre(Gear.Mesh m, float half, float bed, float r, float shoulder, int steps, int seg)
        {
            m.Current = Rubber;
            var p = new List<Vector2> { new(-half, bed) };
            for (int i = 0; i <= steps; i++)
            {
                double a = Math.PI / 2 * i / steps;                    // up the inner side, over the shoulder
                p.Add(new Vector2(-half + shoulder - shoulder * (float)Math.Cos(a), r - shoulder + shoulder * (float)Math.Sin(a)));
            }
            for (int i = 0; i <= steps; i++)
            {
                double a = Math.PI / 2 * i / steps;
                p.Add(new Vector2(half - shoulder + shoulder * (float)Math.Sin(a), r - shoulder + shoulder * (float)Math.Cos(a)));
            }
            p.Add(new Vector2(half, bed));
            Gear.Lathe(m, p, seg);
            m.Current = Paint;
        }

        /// <summary>A pressed dust cap on a flat seat at axial `seat`, the Bradley road wheel's design scaled by `k`
        /// (k = 1: 58 mm flange radius, 46 mm tall): a thin flange, the drum, a shoulder with six screws, a rounded crown
        /// with a centre dimple.</summary>
        private static void DustCap(Gear.Mesh m, float seat, float k, int seg, bool light)
        {
            Vector2 P(float dx, float r) => new(seat + k * dx, k * r);
            var cap = new List<Vector2> { P(0f, 0.058f), P(0.005f, 0.058f), P(0.007f, 0.055f), P(0.010f, 0.052f) };
            cap.AddRange(Spline(new[] { P(0.023f, 0.052f), P(0.026f, 0.051f), P(0.027f, 0.048f) }, light ? 2 : 4));
            cap.Add(P(0.027f, 0.046f));
            cap.AddRange(Spline(new[] { P(0.028f, 0.044f), P(0.037f, 0.043f), P(0.044f, 0.036f), P(0.046f, 0.020f),
                                        P(0.046f, 0.011f), P(0.044f, 0.007f), P(0.042f, 0f) }, light ? 2 : 5));
            float top = seat + k * 0.046f;                       // the crown: no spline overshoot past it
            for (int i = 0; i < cap.Count; i++) cap[i] = new Vector2(MathF.Min(cap[i].X, top), cap[i].Y);
            Gear.Lathe(m, Clean(cap), seg);
            Gear.Pattern(m, 6, one => Gear.Lathe(one, Spline(new[] { P(0.027f, 0.0028f), P(0.0285f, 0.0026f), P(0.030f, 0.0018f), P(0.0306f, 0f) }, 3),
                                                light ? 12 : 24, new Vector3(0f, k * 0.049f, 0f)), Math.PI / 6);
        }

        /// <summary>A Catmull-Rom curve through the points (ends held), `sub` samples per span.</summary>
        private static List<Vector2> Spline(IReadOnlyList<Vector2> p, int sub)
        {
            var o = new List<Vector2>();
            for (int i = 0; i < p.Count - 1; i++)
            {
                Vector2 p0 = p[Math.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Math.Min(i + 2, p.Count - 1)];
                for (int s = 0; s < sub; s++)
                {
                    float t = (float)s / sub, t2 = t * t, t3 = t2 * t;
                    o.Add(0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
                }
            }
            o.Add(p[^1]);
            return o;
        }

        /// <summary>Drops consecutive points closer than 0.05 mm.</summary>
        private static List<Vector2> Clean(List<Vector2> p)
        {
            var o = new List<Vector2>();
            foreach (var q in p) if (o.Count == 0 || Vector2.Distance(o[^1], q) > 5e-5f) o.Add(q);
            return o;
        }

        // ------------------------------------------------------------------------------------------ 6-hole wheel

        /// <summary>6HoleWheel (vanilla 1000 x 200; its maps: design\vanilla\6HoleWheel-textured.png): an all-steel wheel,
        /// no rubber. A painted steel tyre (bare steel where it wears) shrunk onto a cast wheel whose two faces are cones dishing
        /// in from the rim to the hub, six round lightening holes through it. Outer face: a hub with a recessed face, six
        /// bolts round a centre boss. Inner face: a flat hub face with eight socket-head screws round the axle boss.</summary>
        internal static readonly Gear.Spec SixHoleSpec = new() { Name = "6-hole road wheel", Diameter = 1.000f, Width = 0.200f, Symmetry = 2 };

        private const float SixHubR = 0.149f, SixDiscR = 0.432f, SixHubX = 0.010f, SixRimX = 0.070f;

        private static float SixFront(float r) => SixHubX + (SixRimX - SixHubX) * (r - SixHubR) / (SixDiscR - SixHubR);
        private const float SixSlope = (SixRimX - SixHubX) / (SixDiscR - SixHubR);

        internal static Gear.Mesh SixHoleWheel() => SixHoleWheel(240, false);

        /// <summary>`seg`: lathe segments (a multiple of 24).</summary>
        internal static Gear.Mesh SixHoleWheel(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            const float H = 0.100f, Bore = 0.452f, Tip = 0.500f, C = 0.005f, Face = 0.094f;

            // The steel tyre: painted, the full width, chamfered edges, its bore showing as a step at both faces.
            m.Current = Paint;   // painted with the wheel; the tread wears bare first (TrackBake.SixHoleWear)
            Gear.Lathe(m, new List<Vector2>
            {
                new(-Face, Bore), new(-H, Bore), new(-H, Bore), new(-H, Tip - C), new(-H, Tip - C), new(-H + C, Tip), new(-H + C, Tip),
                new(H - C, Tip), new(H - C, Tip), new(H, Tip - C), new(H, Tip - C), new(H, Bore), new(H, Bore), new(Face, Bore),
            }, seg);
            m.Current = Paint;

            // The wheel's rim under the tyre: a narrow face, a chamfer and a sloping wall down into the disc, both sides.
            Gear.Lathe(m, new List<Vector2>
            {
                new(Face, Bore), new(Face, 0.446f), new(Face, 0.446f), new(0.090f, 0.440f), new(0.090f, 0.440f), new(SixRimX, SixDiscR),
            }, seg);
            Gear.Lathe(m, new List<Vector2>
            {
                new(-SixRimX, SixDiscR), new(-0.090f, 0.440f), new(-0.090f, 0.440f), new(-Face, 0.446f), new(-Face, 0.446f), new(-Face, Bore),
            }, seg);

            // The disc, with its six holes.
            Gear.Perforated(m, 6, Gear.RoundHole(0.319f, 0.084f), SixHubR,
                new Gear.DiscFace { X = SixFront, Slope = _ => SixSlope, ROut = SixDiscR, Facing = 1 },
                new Gear.DiscFace { X = r => -SixFront(r), Slope = _ => -SixSlope, ROut = SixDiscR, Facing = -1 },
                seg / 6, light ? 6 : 16, light ? 3 : 8);

            // Outer hub (after the Bradley road wheel): the drum up from the disc to a chamfered flat seat; six wheel nuts
            // on washers with their stud ends round a pressed dust cap with six screws in its shoulder.
            const float Seat = 0.040f;
            Gear.Lathe(m, new List<Vector2>
            {
                new(SixHubX, SixHubR), new(0.034f, SixHubR), new(0.034f, SixHubR), new(Seat, 0.143f), new(Seat, 0.143f), new(Seat, 0.0754f),
            }, seg);
            DustCap(m, Seat, 1.3f, seg, light);
            Gear.BoltCircle(m, 6, 0.112f, Seat, across: 0.036f, headH: 0.024f, washerR: 0.025f, washerH: light ? 0f : 0.004f,
                            studR: 0.012f, studH: light ? 0f : 0.012f);

            // Inner hub: the axle boss standing proud of a flat face, the chamfered edge, the wall down to the disc.
            const float Back = -0.094f;
            Gear.Lathe(m, new List<Vector2>
            {
                new(-H, 0f), new(-H, 0.046f), new(-H, 0.046f), new(-0.098f, 0.050f), new(-0.098f, 0.050f), new(Back, 0.052f), new(Back, 0.052f),
                new(Back, 0.141f), new(Back, 0.141f), new(-0.090f, SixHubR), new(-0.090f, SixHubR), new(-SixHubX, SixHubR),
            }, seg);
            // Eight socket-head screws in it: round heads standing 6 mm proud, a dark socket in each.
            int round = light ? 12 : 24;
            Gear.Pattern(m, 8, one =>
            {
                var c = new Vector3(0f, 0.100f, 0f);
                Gear.Lathe(one, new List<Vector2> { new(-0.096f, 0f), new(-0.096f, 0.0045f), new(-0.096f, 0.0045f), new(-H, 0.0045f) }, round, centre: c);
                Gear.Lathe(one, new List<Vector2>
                {
                    new(-H, 0.0045f), new(-H, 0.0085f), new(-H, 0.0085f), new(-0.099f, 0.0100f), new(-0.099f, 0.0100f), new(Back, 0.0100f),
                }, round, centre: c);
            }, Math.PI / 8);
            return m;
        }
    }
}
