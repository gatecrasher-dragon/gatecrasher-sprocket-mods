using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Chi-He wheel

        /// <summary>ChiheRoadwheel (vanilla 1000 x 200; the wheel the Type 1 Chi-He shares with the Shinhoto Chi-Ha;
        /// reference: the user's render, design\reference\chihe-wheel.jpg, its maps design\vanilla\ChiheRoadwheel-textured.png):
        /// a rubber tyre bonded onto a steel rim between two lips. Inside the rim a flat ring set back from the rubber,
        /// its inner flange, bolted to the disc by twelve bolts round its inner edge, six triangular gussets bracing the
        /// rim to that flange (user); the disc rolls over into a deep bowl; a
        /// raised hub flange with six bolts; a tall dust cap with a collar and a domed top. Back: the ring, the dish and a
        /// plain axle boss.</summary>
        internal static readonly Gear.Spec ChiHeSpec = new() { Name = "Chi-He road wheel", Diameter = 1.000f, Width = 0.210f, Symmetry = 6 };

        internal static Gear.Mesh ChiHeWheel() => ChiHeWheel(240, false);

        /// <summary>`seg`: lathe segments (a multiple of 12). `light`: far-LOD build.</summary>
        internal static Gear.Mesh ChiHeWheel(int seg, bool light)
        {
            const float Seat = 0.440f, Lip = 0.452f, R = 0.500f, LipX = 0.100f, Ring = 0.035f;
            var m = new Gear.Mesh { Current = Rubber };
            int arc = light ? 2 : 5;

            // The tyre, bonded between the rim's lips: its faces from the lips up, the rounded shoulders, the tread.
            var t = new List<Vector2> { new(-LipX, Lip) };
            t.AddRange(Gear.Arc(new Vector2(-LipX + 0.010f, R - 0.010f), 0.010f, Math.PI, Math.PI / 2, arc));
            t.AddRange(Gear.Arc(new Vector2(LipX - 0.010f, R - 0.010f), 0.010f, Math.PI / 2, 0, arc));
            t.Add(new Vector2(LipX, Lip));
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The wheel, one closed loop: the back axle boss, the back of the dish, the back ring, the rim and its lips
            // under the tyre, the front ring, the step into the dish, the dish, the hub flange and the dust cap.
            var w = new List<Vector2>
            {
                new(-0.060f, 0f), new(-0.060f, 0.136f), new(-0.060f, 0.136f), new(-0.056f, 0.140f), new(-0.056f, 0.140f),
                new(-0.040f, 0.140f),
            };
            w.AddRange(Gear.Arc(new Vector2(-0.040f, 0.150f), 0.010f, -Math.PI / 2, 0, arc));                 // into the disc's back
            w.AddRange(Spline(new[] { new Vector2(-0.030f, 0.150f), new Vector2(-0.018f, 0.200f), new Vector2(-0.014f, 0.250f), new Vector2(-0.004f, 0.300f),
                                      new Vector2(0.010f, 0.330f), new Vector2(0.018f, 0.344f), new Vector2(Ring - 0.012f, 0.351f) }, light ? 2 : 5));
            w.AddRange(new Vector2[]
            {
                new(Ring - 0.012f, 0.351f), new(Ring - 0.012f, 0.432f), new(Ring - 0.012f, 0.432f),               // the flange's back face
                new(-0.096f, 0.432f), new(-0.096f, 0.432f), new(-0.096f, 0.434f), new(-0.096f, 0.434f),            // inside the rim's barrel
                new(-LipX, 0.438f), new(-LipX, 0.438f), new(-LipX, 0.449f),                                        // back lip
            });
            w.AddRange(Gear.Arc(new Vector2(-0.097f, 0.449f), 0.003f, Math.PI, Math.PI / 2, arc));
            w.AddRange(new Vector2[] { new(-0.094f, 0.452f), new(-0.094f, 0.452f), new(-0.094f, Seat), new(-0.094f, Seat),
                                       new(0.094f, Seat), new(0.094f, Seat), new(0.094f, 0.452f), new(0.094f, 0.452f) });   // the seat under the tyre
            w.AddRange(Gear.Arc(new Vector2(0.097f, 0.449f), 0.003f, Math.PI / 2, 0, arc));                   // front lip
            w.AddRange(new Vector2[]
            {
                new(LipX, 0.438f), new(LipX, 0.438f), new(0.096f, 0.434f), new(0.096f, 0.434f), new(0.096f, 0.432f), new(0.096f, 0.432f),
                new(Ring, 0.432f), new(Ring, 0.432f), new(Ring, 0.355f),                                           // the flange, set well back
            });
            // The flange's inner edge rolls over into the disc, a shallow bowl falling to the hub (photo: design\reference\chiha-wheel-photo.jpg).
            w.AddRange(Spline(new[] { new Vector2(Ring, 0.355f), new Vector2(0.030f, 0.348f), new Vector2(0.020f, 0.330f), new Vector2(0.006f, 0.290f),
                                      new Vector2(-0.004f, 0.250f), new Vector2(-0.009f, 0.200f), new Vector2(-0.010f, 0.160f) }, light ? 2 : 5));
            w.AddRange(Gear.Arc(new Vector2(0.000f, 0.160f), 0.010f, Math.PI, 1.5 * Math.PI, arc));            // into the hub flange
            w.AddRange(new Vector2[]
            {
                new(0.026f, 0.150f), new(0.026f, 0.150f), new(0.030f, 0.146f), new(0.030f, 0.146f),                // flange edge, chamfered
                new(0.030f, 0.097f), new(0.030f, 0.097f), new(0.032f, 0.095f), new(0.032f, 0.095f),                // the flange face
                new(0.042f, 0.095f), new(0.042f, 0.095f), new(0.042f, 0.086f), new(0.042f, 0.086f),                // the cap's collar
                new(0.094f, 0.086f),                                                                                // the cap's drum
            });
            w.AddRange(Spline(new[] { new Vector2(0.094f, 0.086f), new Vector2(0.099f, 0.082f), new Vector2(0.105f, 0.066f),
                                      new Vector2(0.109f, 0.040f), new Vector2(0.110f, 0.015f), new Vector2(0.110f, 0f) }, light ? 2 : 5));   // its domed top
            for (int i = 0; i < w.Count; i++) w[i] = new Vector2(MathF.Min(w[i].X, 0.110f), w[i].Y);
            Gear.Lathe(m, Clean(w), seg);

            // The ring is the rim's inner flange, bolted to the disc by twelve bolts round its inner edge; six triangular
            // gussets brace the rim to the flange (user), between the bolts.
            Gear.BoltCircle(m, 12, 0.388f, Ring, across: 0.034f, headH: 0.020f, washerR: 0.0220f, washerH: light ? 0f : 0.002f,
                            studR: 0.0065f, studH: light ? 0f : 0.006f);
            Gear.Pattern(m, 6, one => Lug(one, Ring, 0.380f, 0.432f, 0.095f, 0.006f), Math.PI / 12);

            // Six bolts in the hub flange.
            Gear.BoltCircle(m, 6, 0.122f, 0.030f, across: 0.024f, headH: 0.014f, washerR: 0.0160f, washerH: light ? 0f : 0.002f,
                            phase: Math.PI / 6, studR: 0.0065f, studH: light ? 0f : 0.006f);
            return m;
        }

        /// <summary>A radial triangular lug on the face at x = `x0` (sector angle 0, radial = +y): from r0 on the face
        /// out to r1 at the bore, standing to x1 there; `half` its half thickness. Its foot and its back (against the
        /// bore) are hidden and left open.</summary>
        private static void Lug(Gear.Mesh m, float x0, float r0, float r1, float x1, float half)
        {
            Vector3 P(float x, float r, float s) => new(x, r, s);
            void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 o)
            {
                var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                if (Vector3.Dot(n, o) < 0f) n = -n;
                Vector2 U(Vector3 p) => new(p.Y, MathF.Abs(n.Z) > 0.7f ? p.X : p.Z);
                m.Tri(a, b, c, n, n, n, U(a), U(b), U(c), o);
            }
            foreach (float s in new[] { -half, half })
                Flat(P(x0, r0, s), P(x0, r1, s), P(x1, r1, s), new Vector3(0f, 0f, s));
            // The sloping top.
            var slope = new Vector3(r1 - r0, -(x1 - x0), 0f);   // (x, r) normal of the hypotenuse, facing out and in
            Vector3 top = Vector3.Normalize(new Vector3(slope.X, slope.Y, 0f));
            Flat(P(x0, r0, -half), P(x1, r1, -half), P(x1, r1, half), top);
            Flat(P(x0, r0, -half), P(x1, r1, half), P(x0, r0, half), top);
        }
    }
}
