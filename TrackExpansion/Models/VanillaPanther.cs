using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Panther wheel

        /// <summary>pantherRoadwheel (Roadwheel03), rebuilt to the vanilla model's own form (user: the photos misled; use the
        /// old model). A rubber tyre with sloping faces on a steel rim; inside the rim's face a flange set 30 mm back with
        /// thirty-two round-headed bolts; a straight pressed cone from the flange down 130 mm to the hub; the hub plate with
        /// ten big nuts on studs, a collar, a cap plate and a dome. Behind, the rim's barrel, the cone's back and a flat hub
        /// flush with the rim.</summary>
        internal static readonly Gear.Spec PantherSpec = new() { Name = "Panther road wheel", Diameter = 1.000f, Width = 0.200f, Symmetry = 2 };

        internal static Gear.Mesh PantherWheel() => PantherWheel(256, false);

        /// <summary>`seg`: lathe segments (a multiple of 32). `light`: far-LOD build.</summary>
        internal static Gear.Mesh PantherWheel(int seg, bool light)
        {
            const float H = 0.100f, R = 0.500f, Seat = 0.454f, Bore = 0.435f, Flange = 0.070f, Plate = -0.061f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: its faces slope in 14 mm from the rim to the tread; rounded shoulders.
            var t = Rounded(new[] { new Vector2(-H, Seat), new Vector2(-0.086f, R), new Vector2(0.086f, R), new Vector2(H, Seat) },
                            new[] { 0f, 0.012f, 0.012f, 0f }, light ? 3 : 5);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // One closed loop from the axle behind: the flat back of the hub, the back of the cone, inside the rim's barrel,
            // the rim's back face, under the tyre, its front face, the recessed flange, the cone, the hub plate, the collar,
            // the cap plate and the dome.
            var c = new List<Vector2>
            {
                new(-0.098f, 0f), new(-0.098f, 0.184f), new(0.031f, Bore), new(-H, Bore), new(-H, Seat),
            };
            var cr = new List<float> { 0f, 0.012f, 0.030f, 0.004f, 0f };
            var w = Rounded(c, cr, bend);
            c = new List<Vector2>
            {
                new(H, Seat), new(H, Bore), new(Flange, Bore), new(Flange, 0.390f), new(Plate, 0.180f), new(Plate, 0.120f),
                new(-0.037f, 0.120f), new(-0.022f, 0.100f), new(-0.022f, 0.068f), new(-0.030f, 0.062f),
            };
            cr = new List<float> { 0f, 0.003f, 0.004f, 0.010f, 0.016f, 0.004f, 0.004f, 0.004f, 0.003f, 0f };
            w.AddRange(Rounded(c, cr, bend));
            // The dome, rising out of a shallow groove round the cap plate.
            w.AddRange(Spline(new[] { new Vector2(-0.030f, 0.062f), new Vector2(-0.024f, 0.058f), new Vector2(-0.004f, 0.050f),
                                      new Vector2(0.010f, 0.034f), new Vector2(0.017f, 0.016f), new Vector2(0.018f, 0f) }, light ? 2 : 5));
            Gear.Lathe(m, Clean(w), seg);

            // Thirty-two round-headed bolts on the flange.
            int hs = light ? 8 : 16;
            Gear.Pattern(m, 32, one => Gear.Lathe(one, Clean(new List<Vector2>(Spline(new[]
            {
                new Vector2(Flange, 0.0115f), new Vector2(Flange + 0.004f, 0.0112f), new Vector2(Flange + 0.010f, 0.0095f),
                new Vector2(Flange + 0.0150f, 0.0060f), new Vector2(Flange + 0.0175f, 0.0025f), new Vector2(Flange + 0.018f, 0f),
            }, light ? 1 : 3))), hs, new Vector3(0f, 0.408f, 0f)), 0);

            // Ten big nuts on studs round the hub plate; eight small bolts in the cap plate.
            Gear.BoltCircle(m, 10, 0.150f, Plate, across: 0.026f, headH: 0.020f, washerR: 0.018f, washerH: 0.004f, phase: Math.PI / 10,
                            studR: 0.0075f, studH: 0.012f);
            Gear.BoltCircle(m, 8, 0.084f, -0.022f, across: 0.014f, headH: 0.008f, washerR: 0f, washerH: 0f, phase: Math.PI / 8,
                            studR: 0f, studH: 0f);
            return m;
        }
    }
}
