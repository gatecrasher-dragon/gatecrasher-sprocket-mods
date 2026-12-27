using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ T-34 steel wheel

        /// <summary>T-34 all-steel road wheel, Stalingrad type (user; photos and a CAD view): the same size as the T-34 road
        /// wheel. A plain steel tyre 34 mm thick (user: a thin rim, no rubber), flat across the tread and the front face (user); a flat disc set deep with ten round holes, each in a
        /// raised collar; ten tall ribs between the holes climbing from the hub plate to the rim; short ribs tying each collar
        /// to the hub plate and to the rim; a raised hub plate ringed with twenty round-headed bolts, a boss with six nuts, a
        /// domed cap.</summary>
        internal static readonly Gear.Spec T34SteelSpec = new() { Name = "T-34 steel road wheel", Diameter = 1.000f, Width = 0.212f, Symmetry = 2 };

        internal static Gear.Mesh T34SteelWheel() => T34SteelWheel(240, false);

        private const float TsFront = -0.040f, TsT = 0.015f, TsIn = 0.175f, TsBore = 0.466f, TsHoleAt = 0.340f, TsHole = 0.045f, TsCollar = 0.060f;

        /// <summary>The disc's front face: flat, 40 mm behind the mid plane.</summary>
        internal static float T34SteelFront(float r) => TsFront;

        /// <summary>`seg`: lathe segments (a multiple of 20). `light`: far-LOD build.</summary>
        internal static Gear.Mesh T34SteelWheel(int seg, bool light)
        {
            const float H = 0.098f, R = 0.500f;
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 3 : 8;
            float back = TsFront - TsT;

            // The steel tyre and rim, one plain ring (user: a flat steel contact face, no groove, no step): the bore behind the
            // disc, the back face, the flat tread, the flat front face, the bore forward of the disc.
            var w = Rounded(new[]
            {
                new Vector2(back, TsBore), new Vector2(-H, TsBore), new Vector2(-H, R), new Vector2(H, R), new Vector2(H, TsBore), new Vector2(TsFront, TsBore),
            }, new[] { 0f, 0.004f, 0.006f, 0.006f, 0.006f, 0f }, light ? 2 : 3);
            Gear.Lathe(m, Clean(w), seg);

            // The disc with its ten holes.
            int edge = light ? 4 : 10, band = light ? 2 : 4;
            Gear.Perforated(m, 10, Gear.RoundHole(TsHoleAt, TsHole), TsIn,
                new Gear.DiscFace { X = T34SteelFront, Slope = _ => 0f, ROut = TsBore, Facing = 1 },
                new Gear.DiscFace { X = r => TsFront - TsT, Slope = _ => 0f, ROut = TsBore, Facing = -1 },
                seg / 10, edge, band);

            // A raised collar round each hole, 40 mm proud of the disc.
            int cs = light ? 24 : 48;
            Gear.Pattern(m, 10, one =>
            {
                var c = Rounded(new[]
                {
                    new Vector2(TsFront, TsCollar), new Vector2(0f, TsCollar), new Vector2(0f, TsHole), new Vector2(TsFront, TsHole),
                }, new[] { 0f, 0.004f, 0.003f, 0f }, bend);
                Gear.Lathe(one, Clean(c), cs, new Vector3(0f, TsHoleAt, 0f));
            }, Math.PI / 10);

            // The ribs: ten tall ones between the holes, climbing from the hub plate to the rim; at each hole a short one in
            // to the hub plate and one out to the rim.
            int st = light ? 8 : 24, arc = light ? 2 : 5;
            Gear.Pattern(m, 10, one => Rib(one, new[] { (0.168f, 0.004f), (0.280f, 0.020f), (0.380f, 0.040f), (0.470f, 0.062f) }, 0.010f, 0.008f, st, arc, false, T34SteelFront));
            Gear.Pattern(m, 10, one =>
            {
                Rib(one, new[] { (0.168f, -0.006f), (0.230f, -0.008f), (0.286f, -0.008f) }, 0.008f, 0.008f, st / 2, arc, false, T34SteelFront);
                Rib(one, new[] { (0.394f, -0.006f), (0.430f, 0.012f), (0.470f, 0.032f) }, 0.008f, 0.008f, st / 2, arc, false, T34SteelFront);
            }, Math.PI / 10);

            // The hub. Behind: a boss with a shallow centre recess. In front: the raised hub plate, the boss and the domed cap.
            var hb = Rounded(new[]
            {
                new Vector2(-0.100f, 0f), new Vector2(-0.100f, 0.040f), new Vector2(-0.106f, 0.046f), new Vector2(-0.106f, 0.120f),
                new Vector2(back, 0.140f), new Vector2(back, TsIn),
            }, new[] { 0f, 0.002f, 0.002f, 0.006f, 0.006f, 0f }, bend);
            Gear.Lathe(m, Clean(hb), seg);
            var hf = Rounded(new[]
            {
                new Vector2(TsFront, TsIn), new Vector2(0.010f, TsIn), new Vector2(0.010f, 0.110f), new Vector2(0.030f, 0.110f),
                new Vector2(0.030f, 0.082f),
            }, new[] { 0f, 0.005f, 0.004f, 0.004f, 0f }, bend);
            // The cap: a round dome, a quarter ellipse 76 mm high on the boss.
            int ds = light ? 8 : 20;
            for (int i = 1; i <= ds; i++) { double a = 0.5 * Math.PI * i / ds; hf.Add(new Vector2(0.030f + 0.076f * (float)Math.Sin(a), 0.082f * (float)Math.Cos(a))); }
            Gear.Lathe(m, Clean(hf), seg);

            // Twenty round-headed bolts round the hub plate; six nuts on the boss.
            int bs = light ? 12 : 20;
            Gear.Pattern(m, 20, one =>
            {
                var head = Spline(new[] { new Vector2(0.010f, 0.011f), new Vector2(0.013f, 0.010f), new Vector2(0.016f, 0.007f),
                                          new Vector2(0.018f, 0.0035f), new Vector2(0.0185f, 0f) }, light ? 1 : 3);
                Gear.Lathe(one, Clean(head), bs, new Vector3(0f, 0.157f, 0f));
            }, Math.PI / 20);
            Gear.BoltCircle(m, 6, 0.096f, 0.030f, across: 0.017f, headH: 0.010f, washerR: 0.0115f, washerH: 0.002f, studR: 0.005f, studH: 0.005f);
            return m;
        }
    }
}
