using System;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ Road wheel 3

        /// <summary>wheel3 (ReturnRoller00): a return roller (user: always scaled to about 0.3 m, so simpler than a road
        /// wheel), to the vanilla mesh's proportions (its maps: unpainted steel tyre, painted disc). A steel tyre 65 mm deep
        /// with a flat contact face and chamfered edges; a deep dish inside it; a raised hub plate with six large nuts; the
        /// hub boss and a large axle nut, kept inside the tyre's width. The back is flat and flush with the tyre.</summary>
        internal static readonly Gear.Spec Wheel3Spec = new() { Name = "Road wheel 3", Diameter = 1.000f, Width = 0.160f, Symmetry = 6 };

        internal static Gear.Mesh Wheel3() => Wheel3(120, false);

        internal const float W3Dish = -0.0085f, W3Plate = 0.0075f, W3Boss = 0.050f;

        /// <summary>`seg`: lathe segments (a multiple of 6). `light`: far-LOD build.</summary>
        internal static Gear.Mesh Wheel3(int seg, bool light)
        {
            const float H = 0.080f, R = 0.500f, Ring = 0.435f, C = 0.006f;
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;

            // The flat back with a shallow bearing recess, round the chamfered steel tyre, down the dish wall to the dish,
            // up to the hub plate, the boss.
            var p = Rounded(new[]
            {
                new Vector2(-0.072f, 0f), new Vector2(-0.072f, 0.090f), new Vector2(-H, 0.098f), new Vector2(-H, R - C),
                new Vector2(-H + C, R), new Vector2(H - C, R), new Vector2(H, R - C), new Vector2(H, Ring + 0.004f),
                new Vector2(H - 0.004f, Ring), new Vector2(W3Dish, Ring), new Vector2(W3Dish, 0.295f), new Vector2(W3Plate, 0.295f),
                new Vector2(W3Plate, 0.125f), new Vector2(W3Boss, 0.125f), new Vector2(W3Boss, 0f),
            }, new[] { 0f, 0.003f, 0.004f, 0f, 0f, 0f, 0f, 0f, 0f, 0.014f, 0.004f, 0.003f, 0.006f, 0.005f, 0f }, bend);
            Gear.Lathe(m, Clean(p), seg);

            // Six large nuts round the hub plate; the axle nut on the boss.
            Gear.BoltCircle(m, 6, 0.208f, W3Plate, across: 0.060f, headH: 0.030f, washerR: 0.042f, washerH: 0.005f, studR: 0.018f, studH: 0.010f);
            Gear.BoltCircle(m, 1, 0f, W3Boss, across: 0.100f, headH: 0.022f, washerR: 0.068f, washerH: 0.004f, studR: 0.030f, studH: 0.004f);
            return m;
        }
    }
}
