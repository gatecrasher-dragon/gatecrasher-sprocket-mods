using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Road wheel 1

        /// <summary>wheel1 (RoadWheel00), built to the vanilla mesh's proportions: a solid disc wheel dished on both faces.
        /// A 61 mm rubber tyre (shared rubber) on a stepped steel rim; the front dish sweeps down from the rim face to a
        /// flat seat round the hub, the back dish to a boss. The hub (user: no raised plate under the nuts, a realistic
        /// hub and dust cap): six wheel nuts on washers seated straight on the dish's flat, the axle hub's barrel through
        /// the middle with a rolled lip, a pressed dust cap on a flange held by six small bolts, a hex grease plug in its
        /// crown.</summary>
        internal static readonly Gear.Spec Wheel1Spec = new() { Name = "Road wheel 1", Diameter = 1.000f, Width = 0.250f, Symmetry = 6 };

        internal static Gear.Mesh Wheel1() => Wheel1(240, false);

        internal const float W1Seat = 0.012f, W1SeatOut = 0.232f, W1RimFace = 0.080f, W1DishOut = 0.363f;

        /// <summary>`seg`: lathe segments (a multiple of 12). `light`: far-LOD build.</summary>
        internal static Gear.Mesh Wheel1(int seg, bool light)
        {
            const float H = 0.093f, R = 0.500f, Seat = 0.439f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: square-sided with 14 x 21 mm chamfers (vanilla), rounded.
            var t = Rounded(new[]
            {
                new Vector2(-H, Seat), new Vector2(-H, 0.479f), new Vector2(-0.079f, R), new Vector2(0.079f, R),
                new Vector2(H, 0.479f), new Vector2(H, Seat),
            }, new[] { 0f, 0.005f, 0.006f, 0.006f, 0.005f, 0f }, light ? 2 : 3);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The disc's front: the rim's lip proud of the tyre's face, down a step to the rim face, the deep dish sweeping
            // to the flat seat, the seat in to the hub barrel.
            var f = Rounded(new[]
            {
                new Vector2(H - 0.0005f, 0.4385f), new Vector2(0.101f, 0.4385f), new Vector2(0.101f, 0.420f), new Vector2(W1RimFace, 0.416f),
                new Vector2(W1RimFace, W1DishOut), new Vector2(W1Seat, W1SeatOut), new Vector2(W1Seat, 0.095f),
            }, new[] { 0f, 0.003f, 0.004f, 0.006f, 0.030f, 0.040f, 0f }, bend);
            Gear.Lathe(m, Clean(f), seg);

            // The back: the rim's lip, the step to the back face, the dish down to the boss, the boss's face and the
            // bearing housing with the axle's recess.
            var b = Rounded(new[]
            {
                new Vector2(0f, 0f), new Vector2(-0.050f, 0f), new Vector2(-0.050f, 0.045f), new Vector2(-0.060f, 0.052f),
                new Vector2(-0.060f, 0.088f), new Vector2(-0.053f, 0.096f), new Vector2(-0.053f, 0.163f), new Vector2(-0.018f, 0.168f),
                new Vector2(-0.018f, W1SeatOut), new Vector2(-0.080f, 0.376f), new Vector2(-0.080f, 0.420f), new Vector2(-0.101f, 0.421f),
                new Vector2(-0.101f, 0.4385f), new Vector2(-H + 0.0005f, 0.4385f),
            }, new[] { 0f, 0f, 0.003f, 0.003f, 0.003f, 0.003f, 0.006f, 0.008f, 0.040f, 0.030f, 0.006f, 0.004f, 0.003f, 0f }, bend);
            Gear.Lathe(m, Clean(b), seg);

            // The axle hub: its barrel out of the seat with a weld fillet at the foot, a rolled lip, the cap flange; the
            // pressed dust cap's skirt and dome up to the plug's seat.
            var h = Rounded(new[]
            {
                new Vector2(W1Seat, 0.095f), new Vector2(W1Seat, 0.073f), new Vector2(0.088f, 0.073f),
                new Vector2(0.088f, 0.081f), new Vector2(0.096f, 0.081f), new Vector2(0.096f, 0.090f), new Vector2(0.102f, 0.090f),
                new Vector2(0.102f, 0.062f), new Vector2(0.110f, 0.062f),
            }, new[] { 0f, 0.006f, 0.003f, 0.003f, 0.002f, 0.002f, 0.0015f, 0.002f, 0.004f }, bend);
            int ds = light ? 8 : 18;
            for (int i = 1; i <= ds; i++)
            {
                double a = 0.5 * Math.PI * i / ds;
                h.Add(new Vector2(0.110f + 0.024f * (float)Math.Sin(a), 0.020f + 0.042f * (float)Math.Cos(a)));
            }
            h.Add(new Vector2(0.134f, 0f));
            Gear.Lathe(m, Clean(h), seg);

            // Six wheel nuts on washers with stud ends, on the dish's flat; six small bolts on the cap's flange; the plug.
            Gear.BoltCircle(m, 6, 0.120f, W1Seat, across: 0.040f, headH: 0.024f, washerR: 0.028f, washerH: 0.005f, studR: 0.012f, studH: 0.009f);
            Gear.BoltCircle(m, 6, 0.0855f, 0.102f, across: 0.011f, headH: 0.006f, washerR: 0.0075f, washerH: 0.0015f, phase: Math.PI / 6);
            Gear.BoltCircle(m, 1, 0f, 0.134f, across: 0.024f, headH: 0.013f, washerR: 0.016f, washerH: 0.002f);
            return m;
        }
    }
}
