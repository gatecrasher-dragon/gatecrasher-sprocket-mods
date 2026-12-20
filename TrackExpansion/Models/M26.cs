using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// M26 Pershing running gear (design\m26-pershing.md). Metres, axle on X, +x is the wheel's outer face.
    /// </summary>
    internal static partial class M26
    {
        // Sub numbers shared by every running-gear model: 0 painted metal, 1 rubber, 2 bare steel.
        private const int Paint = 0, Rubber = 1;

        /// <summary>Road wheel: 660 mm tyre (26 in), 38 mm rubber on a 584 mm rim, 152 mm wide (one disc of the
        /// dual pair; the game pairs and turns it). Pressed dish, a flat mounting flange with 10 wheel nuts, a domed
        /// hub cap on its own flange with 6 nuts.</summary>
        internal static readonly Gear.Spec RoadWheelSpec = new() { Name = "M26 road wheel", Diameter = 0.660f, Width = 0.152f, Symmetry = 2 };

        internal static Gear.Mesh RoadWheel() => RoadWheel(240, false);

        /// <summary>The road wheel design. `seg`: segments around (a multiple of 30). `light`: the low-triangle build for
        /// small parts (simpler tyre shoulders; nuts without washers or stud ends).</summary>
        internal static Gear.Mesh RoadWheel(int seg, bool light)
        {
            var m = new Gear.Mesh();
            int Seg = seg; // a multiple of the 10 wheel nuts and the 6 cap nuts
            int steps = light ? 2 : 6;
            const float H = 0.076f;   // half width: the rim lips
            const float Bed = 0.292f; // rim bed, under the rubber
            const float R = 0.330f;   // tyre outside radius

            // Tyre: up the inner side, across the flat tread with rounded shoulders, down the outer side.
            m.Current = Rubber;
            var tyre = new List<Vector2> { new(-0.070f, Bed) };
            tyre.AddRange(Shoulder(-0.070f, R, 0.018f, -1, steps));
            tyre.AddRange(Shoulder(0.070f, R, 0.018f, 1, steps));
            tyre.Add(new(0.070f, Bed));
            Gear.Lathe(m, tyre, Seg);

            m.Current = Paint;
            // Outer face. A deep cup (photos 11, 12): two steps down from the rim lip, then a straight conical wall and
            // a hard-edged bevel into the flat bottom where the 10 wheel nuts sit (no raised flange); the bottom is only
            // just wider than the nut circle. In its middle, a sharp step down into a round recess the hub rises from.
            Gear.Lathe(m, new List<Vector2>
            {
                new(0.070f, 0.298f), new(H, 0.298f),             // lip top
                new(H, 0.290f), new(0.074f, 0.288f),             // lip face, small chamfer
                new(0.068f, 0.288f), new(0.068f, 0.272f),         // step 1
                new(0.060f, 0.272f), new(0.060f, 0.256f),         // step 2: the cup starts here
                new(0.060f, 0.256f),                              // (repeated point: hard edge)
                new(-0.028f, 0.180f), new(-0.028f, 0.180f),       // the cup wall, a straight cone; hard edge
                new(-0.040f, 0.164f), new(-0.040f, 0.164f),       // the bevel into the bottom; hard edge
                new(-0.040f, 0.100f),                             // flat bottom: the 10 wheel nuts sit here
                new(-0.050f, 0.100f),                             // the recess: a sharp step down
                new(-0.050f, 0f),                                 // recess floor: the hub rises from it
            }, Seg);
            // The hub (photos 05, 10, 12): round, with six bulges along it that carry the cap bolts. Near its top a
            // small bevelled groove runs right round, bulges included: the joint of the removable cap. Above it the
            // bulges end in flat seats for the cap bolts and the cap rounds over into a dome.
            const double Core = 0.064, BossAt = 0.079, Boss = 0.013, Fillet = 0.002; // bulges reach 92 mm, 8 mm short of the step
            Gear.LobedLathe(m, new List<Vector3>
            {
                new(-0.050f, 0.064f, 1f),                         // foot, on the recess floor
                new(0.020f, 0.064f, 1f), new(0.020f, 0.064f, 1f), // hub body; hard edge
                new(0.0225f, 0.0615f, 1f), new(0.0225f, 0.0615f, 1f), // the groove: bevel down, bevel up; hard edges
                new(0.025f, 0.064f, 1f), new(0.025f, 0.064f, 1f),
                new(0.036f, 0.064f, 1f), new(0.036f, 0.064f, 1f), // cap side, bulges included; hard edge
                new(0.036f, 0.064f, 0f), new(0.036f, 0.064f, 0f), // the bulges' flat tops (bolt seats); hard edge
                new(0.042f, 0.062f, 0f), new(0.048f, 0.057f, 0f), new(0.053f, 0.049f, 0f), new(0.057f, 0.039f, 0f), // the domed cap
                new(0.060f, 0.027f, 0f), new(0.062f, 0.013f, 0f), new(0.0625f, 0f, 0f),
            }, a => Gear.LobedRadius(a, Core, 6, BossAt, Boss, Fillet), Core, Seg);
            // Back: the hub boss, the back of the recess and the bottom, of the cup wall, the inside of the rim, the inner lip.
            Gear.Lathe(m, new List<Vector2>
            {
                new(-0.070f, 0f), new(-0.070f, 0.055f), new(-0.066f, 0.062f), // boss end, chamfer
                new(-0.060f, 0.062f),                                          // boss side
                new(-0.060f, 0.110f), new(-0.050f, 0.110f),                    // back of the recess
                new(-0.050f, 0.168f), new(-0.050f, 0.168f),                    // back of the bottom; hard edge
                new(-0.041f, 0.180f), new(-0.041f, 0.180f),                    // back of the bevel; hard edge
                new(0.046f, 0.256f), new(0.049f, 0.264f), new(0.050f, 0.282f), // back of the cup wall, behind the steps
                new(-0.068f, 0.282f),                                          // inside of the rim
                new(-H, 0.286f), new(-H, 0.298f), new(-0.070f, 0.298f),        // inner lip
            }, Seg);

            // Wheel nuts (1 5/16 in across flats) with stud ends, on the flat bottom.
            Gear.BoltCircle(m, 10, 0.128f, -0.040f, across: 0.033f, headH: 0.019f, washerR: 0.022f, washerH: light ? 0f : 0.003f, studR: 0.009f, studH: light ? 0f : 0.009f);
            // Cap bolts: one on each bulge's flat top.
            Gear.BoltCircle(m, 6, (float)BossAt, 0.036f, across: 0.018f, headH: 0.011f, washerR: 0.0110f, washerH: light ? 0f : 0.0015f, studR: 0.0045f, studH: light ? 0f : 0.005f);
            return m;
        }

        /// <summary>A flat quad (a, b, c, d in order around it), facing along `outward`.</summary>
        private static void Quad(Gear.Mesh m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (Vector3.Dot(n, outward) < 0f) n = -n;
            Vector2 U(Vector3 p) => MathF.Abs(n.X) > 0.7f ? new Vector2(p.Z, p.Y) : MathF.Abs(n.Z) > 0.7f ? new Vector2(p.X, p.Y) : new Vector2(p.X, p.Z);
            m.Tri(a, b, c, n, n, n, U(a), U(b), U(c), n);
            m.Tri(a, c, d, n, n, n, U(a), U(c), U(d), n);
        }

        /// <summary>A quarter-round shoulder from the side face at axial x up to the tread at radius r, as points
        /// in walking order. side -1: the inner shoulder (walking up then +x); +1: the outer one (walking +x then down).</summary>
        private static IEnumerable<Vector2> Shoulder(float x, float r, float rad, int side, int Steps)
        {

            for (int i = 0; i <= Steps; i++)
            {
                double a = System.Math.PI / 2.0 * i / Steps;
                // Inner: from (x, r - rad) to (x + rad, r). Outer: from (x - rad, r) to (x, r - rad).
                float c = (float)System.Math.Cos(a), s = (float)System.Math.Sin(a);
                yield return side < 0
                    ? new Vector2(x + rad - rad * c, r - rad + rad * s)
                    : new Vector2(x - rad + rad * s, r - rad + rad * c);
            }
        }
    }
}
