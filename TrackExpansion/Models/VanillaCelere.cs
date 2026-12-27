using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Celere Sahariano wheel

        /// <summary>CeleresaharianoRoadwheel (vanilla 1000 x 200 body, its cap 10 mm proud; its maps:
        /// design\vanilla\CeleresaharianoRoadwheel-textured.png): a thick plain rubber band the full width (unpainted in its
        /// paint mask) with ten shallow round recesses moulded into each face (user: cosmetic, nothing in them), on a steel rim recessed 30 mm inside it. A coned
        /// disc on the centre plane; on each side a raised flange ring with eight nuts. The hub drum runs flush with the
        /// tyre faces: in front, a grooved face and a cap standing 10 mm proud; behind, a flat face with a groove ring.</summary>
        internal static readonly Gear.Spec CelereSpec = new() { Name = "Celere Sahariano road wheel", Diameter = 1.000f, Width = 0.2100f, Symmetry = 2 };

        internal static Gear.Mesh CelereWheel() => CelereWheel(240, false);

        /// <summary>`seg`: lathe segments (a multiple of 40). `light`: far-LOD build.</summary>
        internal static Gear.Mesh CelereWheel(int seg, bool light)
        {
            const float H = 0.100f, Bore = 0.415f, R = 0.500f, Rim = 0.070f;
            var m = new Gear.Mesh { Current = Rubber };
            int arc = light ? 2 : 5;

            // The rubber band: the exposed bore and its corner at the back; the back face (with its recesses, below); the
            // rounded tread edges and tread; the front face; the front corner and bore.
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

            // Each face: ten shallow round recesses moulded into the rubber (its normal map; cosmetic, nothing in them).
            const float DimpleAt = 0.4575f, DimpleR = 0.015f, DimpleD = 0.006f;
            int edge = light ? 3 : 8;
            Gear.Perforated(m, 10, Gear.RoundHole(DimpleAt, DimpleR), FaceIn,
                new Gear.DiscFace { X = _ => H, Slope = _ => 0f, ROut = FaceOut, Facing = 1 },
                new Gear.DiscFace { X = _ => H - DimpleD, Slope = _ => 0f, ROut = FaceOut, Facing = -1 },
                seg / 10, edge, light ? 1 : 2);
            Gear.Perforated(m, 10, Gear.RoundHole(DimpleAt, DimpleR), FaceIn,
                new Gear.DiscFace { X = _ => -H + DimpleD, Slope = _ => 0f, ROut = FaceOut, Facing = 1 },
                new Gear.DiscFace { X = _ => -H, Slope = _ => 0f, ROut = FaceOut, Facing = -1 },
                seg / 10, edge, light ? 1 : 2);
            // The recess floors.
            Gear.Pattern(m, 10, one =>
            {
                Gear.Lathe(one, new List<Vector2> { new(H - DimpleD, DimpleR), new(H - DimpleD, 0f) }, 4 * edge, new Vector3(0f, DimpleAt, 0f));
                Gear.Lathe(one, new List<Vector2> { new(-H + DimpleD, 0f), new(-H + DimpleD, DimpleR) }, 4 * edge, new Vector3(0f, DimpleAt, 0f));
            }, Math.PI / 10);
            m.Current = Paint;

            // The wheel, one closed loop from the back of the hub to the front cap.
            var w = new List<Vector2>
            {
                new(-H, 0f), new(-H, 0.086f), new(-H, 0.086f), new(-0.096f, 0.090f), new(-0.096f, 0.090f), new(-0.096f, 0.098f), new(-0.096f, 0.098f),
                new(-H, 0.102f), new(-H, 0.102f),                                       // the back groove ring
            };
            w.AddRange(Gear.Arc(new Vector2(-H + 0.005f, 0.160f), 0.005f, Math.PI, Math.PI / 2, arc));   // hub edge
            w.AddRange(new Vector2[]
            {
                new(-0.014f, 0.165f), new(-0.014f, 0.165f), new(-0.010f, 0.169f), new(-0.010f, 0.169f),   // into the disc's back
                new(-0.010f, 0.190f), new(-0.010f, 0.190f), new(-0.030f, 0.194f), new(-0.030f, 0.194f),   // the back flange ring
                new(-0.030f, 0.236f), new(-0.030f, 0.236f), new(-0.010f, 0.240f), new(-0.010f, 0.240f),
                new(-0.010f, 0.262f), new(-0.010f, 0.262f),
                new(-Rim + 0.004f, 0.360f), new(-Rim + 0.004f, 0.360f), new(-Rim, 0.366f), new(-Rim, 0.366f),  // cone up to the rim
                new(-Rim, Bore), new(-Rim, Bore), new(Rim, Bore), new(Rim, Bore),                           // rim, under the rubber
                new(Rim, 0.366f), new(Rim, 0.366f), new(Rim - 0.004f, 0.360f), new(Rim - 0.004f, 0.360f),
                new(0.010f, 0.262f), new(0.010f, 0.262f), new(0.010f, 0.240f), new(0.010f, 0.240f),       // cone down to the disc
                new(0.030f, 0.236f), new(0.030f, 0.236f), new(0.030f, 0.194f), new(0.030f, 0.194f),       // the front flange ring
                new(0.010f, 0.190f), new(0.010f, 0.190f), new(0.010f, 0.169f), new(0.010f, 0.169f),
                new(0.014f, 0.165f), new(0.014f, 0.165f),
            });
            w.AddRange(Gear.Arc(new Vector2(0.095f - 0.005f, 0.160f), 0.005f, Math.PI / 2, 0, arc));     // hub edge
            w.AddRange(new Vector2[]
            {
                new(0.095f, 0.104f), new(0.095f, 0.104f), new(0.083f, 0.099f), new(0.083f, 0.099f),       // the groove round the cap
                new(0.083f, 0.093f), new(0.083f, 0.093f), new(0.095f, 0.088f), new(0.095f, 0.088f),
                new(0.095f, 0.066f), new(0.095f, 0.066f),                                                 // the cap: a chamfered drum
                new(0.106f, 0.063f), new(0.106f, 0.063f), new(0.110f, 0.059f), new(0.110f, 0.059f),
                new(0.110f, 0.024f), new(0.110f, 0.024f), new(0.107f, 0.020f), new(0.107f, 0.020f),       // a centre recess
                new(0.107f, 0f),
            });
            Gear.Lathe(m, Clean(w), seg);

            // Eight nuts on each flange ring.
            Gear.BoltCircle(m, 8, 0.215f, 0.030f, across: 0.030f, headH: 0.018f, washerR: 0.0195f, washerH: light ? 0f : 0.003f,
                            phase: Math.PI / 8, studR: 0.010f, studH: light ? 0f : 0.009f);
            Gear.BoltCircle(m, 8, 0.215f, -0.030f, across: 0.030f, headH: 0.018f, washerR: 0.0195f, washerH: light ? 0f : 0.003f,
                            facing: -1, phase: Math.PI / 8, studR: 0.010f, studH: light ? 0f : 0.009f);
            return m;
        }
    }
}
