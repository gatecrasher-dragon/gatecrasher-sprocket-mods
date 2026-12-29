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

            // The disc and hub, cast (user, 2026-12-28: recast with the cast modeller): one painted casting meshed from a
            // distance field, so the cup, the bottom, the recess and the six-bulged hub flow into each other through
            // fillets and every edge is rounded; only the machined faces (lip faces, nut seats, bulge tops) stay flat.
            // Meshed as a quarter between two planes through the axle (the pattern of 10 nuts and 6 bulges is symmetric
            // across both), turned so the axle is the mesher's z.
            var turn = Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            float F(Vector3 q) => WheelField(new Vector3(-q.Z, q.Y, q.X));
            var disc = Cast.Quartered(F, new Vector3(0f, 0f, -0.082f), new Vector3(0.300f, 0.300f, 0.082f), light ? 0.0030f : 0.0014f,
                                     light ? 2500 : 30000, Paint, light ? 0.0004f : 0.00005f, light ? 0.90f : 0.99f, light ? 0.030f : 0.012f);
            m.Append(disc, turn);

            // Wheel nuts (1 5/16 in across flats) with stud ends, on the flat bottom.
            Gear.BoltCircle(m, 10, 0.128f, -0.040f, across: 0.033f, headH: 0.019f, washerR: 0.022f, washerH: light ? 0f : 0.003f, studR: 0.009f, studH: light ? 0f : 0.009f);
            // Cap bolts: one on each bulge's flat top.
            Gear.BoltCircle(m, 6, 0.079f, 0.036f, across: 0.018f, headH: 0.011f, washerR: 0.0110f, washerH: light ? 0f : 0.0015f, studR: 0.0045f, studH: light ? 0f : 0.005f);
            return m;
        }

        private static float Seg2(Vector2 q, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Math.Clamp(Vector2.Dot(q - a, ab) / ab.LengthSquared(), 0f, 1f);
            return (q - a - ab * t).Length();
        }

        private static float Rect2(Vector2 q, float a0, float a1, float r0, float r1, float rad)
        {
            float dx = MathF.Abs(q.X - (a0 + a1) / 2) - (a1 - a0) / 2 + rad, dy = MathF.Abs(q.Y - (r0 + r1) / 2) - (r1 - r0) / 2 + rad;
            return new Vector2(MathF.Max(dx, 0f), MathF.Max(dy, 0f)).Length() + MathF.Min(MathF.Max(dx, dy), 0f) - rad;
        }

        /// <summary>The road wheel's disc and hub as a distance field, axle on x (a = axial, r = radius). The section
        /// (photos 05, 10-12): the rim band under the tyre with a lip each side; on the outer face two steps down from the
        /// lip into a deep cup, its straight conical wall running down into a flat bottom where the 10 wheel nuts sit; in the
        /// bottom's middle a step down into a round recess the hub rises from; behind, the hub boss. The hub: round, six
        /// bulges along it carrying the cap bolts on flat seats, a groove round it at the cap's joint, a domed cap.</summary>
        private static float WheelField(Vector3 w)
        {
            const float mm = 0.001f;
            float r = MathF.Sqrt(w.Y * w.Y + w.Z * w.Z);
            var q = new Vector2(w.X, r);
            // The rim band and its lips.
            float s = Rect2(q, -0.070f, 0.070f, 0.282f, 0.292f, 1.5f * mm);
            // The outer lip runs down into the cup in one rounded step (user: one step, no creases).
            // A balanced step (user): a 16 mm riser from the lip, an 18 mm flat shelf, then the cone.
            s = Cast.Union(s, Rect2(q, 0.050f, 0.076f, 0.280f, 0.298f, 4f * mm), 3f * mm);
            s = Cast.Union(s, Rect2(q, 0.040f, 0.060f, 0.256f, 0.290f, 4f * mm), 4f * mm);
            s = MathF.Min(s, Rect2(q, -0.076f, -0.068f, 0.282f, 0.298f, 1.5f * mm));
            // The cup wall, a straight cone from that step down to the bottom.
            s = Cast.Union(s, Seg2(q, new Vector2(0.050f, 0.262f), new Vector2(-0.035f, 0.177f)) - 0.0050f, 8f * mm);
            // The flat bottom (the nut seats), and the recess wall stepping down to the hub.
            s = Cast.Union(s, Rect2(q, -0.050f, -0.040f, 0.104f, 0.180f, 2f * mm), 7f * mm);
            s = Cast.Union(s, Rect2(q, -0.060f, -0.046f, 0.058f, 0.112f, 2.5f * mm), 5f * mm);
            // The hub boss behind, chamfered at its end.
            s = Cast.Union(s, Rect2(q, -0.070f, -0.052f, 0f, 0.062f, 4f * mm), 4f * mm);
            // The hub: the round core with six bulges to the bolt seats, rising from the recess floor.
            float th = MathF.Atan2(w.Z, w.Y);
            float R = (float)Gear.LobedRadius(th, 0.064, 6, 0.079, 0.013, 0.004);
            float side = (r - R) * 0.9f;
            float hub = MathF.Max(side, MathF.Abs(w.X + 0.010f) - 0.046f);
            hub = new Vector2(MathF.Max(side + 2f * mm, 0f), MathF.Max(MathF.Abs(w.X + 0.010f) - 0.046f + 2f * mm, 0f)).Length()
                  + MathF.Min(MathF.Max(side, MathF.Abs(w.X + 0.010f) - 0.046f) + 2f * mm, 0f) - 2f * mm;
            // The domed cap over the core, from the bulges' flat tops.
            float dome = (new Vector2(r / 0.064f, MathF.Max(w.X - 0.034f, 0f) / 0.0285f).Length() - 1f) * 0.0285f;
            dome = MathF.Max(dome, 0.030f - w.X);
            hub = Cast.Union(hub, dome, 3f * mm);
            // The cap's joint: a small groove right round, bulges included.
            hub = Cast.Cut(hub, new Vector2(w.X - 0.0225f, MathF.Max(side, 0f) * 0f + (r - R)).Length() - 0.0022f, 0.6f * mm);
            s = Cast.Union(s, hub, 6f * mm);
            return s;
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
