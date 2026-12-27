using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Italian post-war wheel

        /// <summary>ItalianpostwarRoadwheel, redesigned after the PT-76 road wheel (user; photo: Parola Tank Museum PT-76,
        /// Wikimedia Commons). Vanilla 1000 mm, 120 mm tyre. A narrow rubber tyre on a steel rim with a thin lip; a hollow
        /// wheel whose disc domes outward on both sides; in front, sixteen radial flutes pressed into the dome, widening toward
        /// the rim; a raised hub flange with ten bolts and a tall round cap. Behind, the plain dome and a flat hub plate.</summary>
        internal static readonly Gear.Spec ItalianPostWarSpec = new() { Name = "Italian post-war road wheel", Diameter = 1.000f, Width = 0.235f, Symmetry = 2 };

        internal static Gear.Mesh ItalianPostWarWheel() => ItalianPostWarWheel(240, false);

        /// <summary>The front dome's height at radius r, before the ribs: 70 mm out at the rim, 98 mm at the hub.</summary>
        internal static float PtDome(float r) => 0.098f - 0.028f * MathF.Pow(Math.Clamp((r - 0.175f) / 0.230f, 0f, 1f), 1.6f);

        /// <summary>How far a rib moves the dome at (angle a, radius r): sixteen broad flutes pressed 12 mm in, 40 mm wide at the hub
        /// end and 100 mm at the rim end, rounded in at both ends.</summary>
        internal static float PtRib(double a, float r)
        {
            float s = Smooth(0.178f, 0.205f, r) * (1f - Smooth(0.372f, 0.400f, r));
            if (s <= 0f) return 0f;
            double pitch = 2 * Math.PI / 16;
            double d = a - Math.Round(a / pitch) * pitch;                       // angle from the nearest rib's centre line
            float half = (0.020f + 0.030f * Math.Clamp((r - 0.180f) / 0.220f, 0f, 1f)) / r;
            float u = (float)Math.Abs(d) / half;
            if (u >= 1f) return 0f;
            float c = MathF.Cos(u * MathF.PI / 2f);
            return -0.012f * s * MathF.Pow(c, 1.4f);                              // pressed in (user: the ribs are concave)
        }

        private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }

        /// <summary>`seg`: lathe segments (a multiple of 16). `light`: far-LOD build.</summary>
        internal static Gear.Mesh ItalianPostWarWheel(int seg, bool light)
        {
            const float T = 0.060f, Seat = 0.452f, R = 0.500f, RibOut = 0.405f, RibIn = 0.175f;
            var m = new Gear.Mesh { Current = Rubber };
            int arc = light ? 2 : 6;

            // The tyre: its faces from the rim up, round shoulders, the tread.
            var t = new List<Vector2> { new(-T, Seat) };
            t.AddRange(Gear.Arc(new Vector2(-T + 0.014f, R - 0.014f), 0.014f, Math.PI, Math.PI / 2, arc));
            t.AddRange(Gear.Arc(new Vector2(T - 0.014f, R - 0.014f), 0.014f, Math.PI / 2, 0, arc));
            t.Add(new Vector2(T, Seat));
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The wheel from the axle behind, round the back dome and the rim, to the foot of the ribbed front.
            var w = new List<Vector2> { new(-0.100f, 0f), new(-0.100f, 0.166f) };
            w.AddRange(Gear.Arc(new Vector2(-0.096f, 0.166f), 0.004f, Math.PI, Math.PI / 2, arc));
            w.AddRange(Spline(new[] { new Vector2(-0.096f, 0.170f), new Vector2(-PtDome(0.20f), 0.20f), new Vector2(-PtDome(0.28f), 0.28f),
                                      new Vector2(-PtDome(0.35f), 0.35f), new Vector2(-PtDome(RibOut), RibOut), new Vector2(-0.064f, 0.420f) }, light ? 2 : 5));
            w.AddRange(new Vector2[]
            {
                new(-0.064f, 0.420f), new(-0.064f, 0.420f), new(-0.066f, 0.426f), new(-0.066f, 0.426f),           // the rim's lip
                new(-0.066f, 0.448f), new(-0.066f, 0.448f), new(-T, Seat), new(-T, Seat),
                new(T, Seat), new(T, Seat), new(0.066f, 0.448f), new(0.066f, 0.448f),                              // under the tyre
                new(0.066f, 0.426f), new(0.066f, 0.426f), new(0.064f, 0.420f), new(0.064f, 0.420f),
            });
            w.AddRange(Spline(new[] { new Vector2(0.064f, 0.420f), new Vector2(PtDome(RibOut), RibOut) }, light ? 1 : 3));
            Gear.Lathe(m, Clean(w), seg);

            // The fluted front dome, lofted: each profile runs in from the rim to the hub, pressed in by the flutes.
            int k = light ? 10 : 30;
            var angles = new double[seg];
            for (int i = 0; i < seg; i++) angles[i] = 2 * Math.PI * i / seg;
            Gear.Loft(m, angles, i =>
            {
                var p = new Vector2[k + 1];
                for (int j = 0; j <= k; j++)
                {
                    float r = RibOut + (RibIn - RibOut) * j / k;
                    p[j] = new Vector2(PtDome(r) + PtRib(angles[i], r), r);
                }
                return p;
            }, 40f);

            // The hub: a raised flange with ten bolts, a collar and a tall round cap.
            var h = new List<Vector2> { new(PtDome(RibIn), RibIn), new(PtDome(RibIn), 0.170f) };
            h.AddRange(Gear.Arc(new Vector2(PtDome(RibIn) + 0.005f, 0.170f), 0.005f, Math.PI, 1.5 * Math.PI, arc));   // up onto the flange
            h.AddRange(Gear.Arc(new Vector2(0.104f, 0.161f), 0.004f, Math.PI / 2, 0, arc));                   // its rounded edge
            h.AddRange(new Vector2[] { new(0.108f, 0.098f) });                                                  // the flange face
            h.AddRange(Gear.Arc(new Vector2(0.112f, 0.098f), 0.004f, Math.PI, 1.5 * Math.PI, arc));
            h.AddRange(new Vector2[] { new(0.112f, 0.094f), new(0.112f, 0.094f), new(0.112f, 0.080f), new(0.112f, 0.080f),   // a collar
                                       new(0.116f, 0.076f), new(0.116f, 0.076f), new(0.126f, 0.076f) });              // the cap's drum
            h.AddRange(Spline(new[] { new Vector2(0.126f, 0.076f), new Vector2(0.130f, 0.070f), new Vector2(0.133f, 0.052f),
                                      new Vector2(0.135f, 0.026f), new Vector2(0.135f, 0f) }, light ? 2 : 5));   // its domed face
            for (int i = 0; i < h.Count; i++) h[i] = new Vector2(MathF.Min(h[i].X, 0.135f), h[i].Y);
            Gear.Lathe(m, Clean(h), seg);

            // Ten bolts round the flange.
            Gear.BoltCircle(m, 10, 0.128f, 0.108f, across: 0.020f, headH: 0.010f, washerR: 0.0135f, washerH: 0f, phase: Math.PI / 10,
                            studR: 0.005f, studH: 0f);
            return m;
        }
    }
}
