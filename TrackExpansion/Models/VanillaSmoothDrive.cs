using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ T-34 drive wheel

        /// <summary>smoothDriveWheel: a T-34 drive wheel (user, 2026-12-23), built to real proportions, then stretched as a
        /// whole to the vanilla mesh's box, 1000 x 238 mm (user: the game resizes it anyway). Real: two cast halves, each a
        /// steel tyre band 80 mm wide on a dished web with six lightening holes, 110 mm apart for the track's centre horns;
        /// six rollers 90 mm across between the halves on pins (nuts on both faces); a bolted hub with a domed cap in front,
        /// a bearing boss behind. Its maps: all painted steel.</summary>
        internal static readonly Gear.Spec SmoothDriveSpec = new() { Name = "T-34 drive wheel", Diameter = 1.000f, Width = 0.238f, Symmetry = 6 };

        internal static Gear.Mesh SmoothDrive() => SmoothDrive(180, false);

        // Real sizes (metres): tyre radius, the gap's half width, the tyre's outer face, the web's outer face, roller pitch.
        internal const float T34dR = 0.330f, T34dGap = 0.055f, T34dTyre = 0.135f, T34dWeb = 0.075f, T34dBand = 0.300f, T34dHub = 0.130f;
        internal const float T34dRollerAt = 0.262f, T34dRollerR = 0.045f, T34dHoleAt = 0.205f, T34dHoleR = 0.046f;
        internal const float T34dFront = 0.155f, T34dBack = -0.135f;
        /// <summary>The stretch to the vanilla box: radial and axial scale, and the real x that lands on 0.</summary>
        internal const float T34dSr = 0.500f / T34dR, T34dSx = 0.238f / (T34dFront - T34dBack), T34dXc = (T34dFront + T34dBack) / 2f;

        /// <summary>`seg`: lathe segments (a multiple of 12).</summary>
        internal static Gear.Mesh SmoothDrive(int seg, bool light)
        {
            var real = T34dReal(seg, light);
            // Stretch: positions by the scales, normals by their inverse (then renormalised).
            var m = new Gear.Mesh { Current = Paint };
            for (int i = 0; i < real.P.Count; i++)
            {
                var p = real.P[i]; var n = real.N[i];
                m.P.Add(new Vector3((p.X - T34dXc) * T34dSx, p.Y * T34dSr, p.Z * T34dSr));
                m.N.Add(Vector3.Normalize(new Vector3(n.X / T34dSx, n.Y / T34dSr, n.Z / T34dSr)));
                m.UV.Add(real.UV[i]);
            }
            m.T.AddRange(real.T); m.Sub.AddRange(real.Sub);
            return m;
        }

        /// <summary>The wheel at real size, x = 0 the middle of the horn gap, +x the outer face.</summary>
        private static Gear.Mesh T34dReal(int seg, bool light)
        {
            var m = new Gear.Mesh { Current = Paint };
            int bend = light ? 2 : 5;

            // The hub drum between the halves.
            Gear.Lathe(m, new List<Vector2> { new(-T34dGap, T34dHub), new(T34dGap, T34dHub) }, seg);

            // Each half's tyre band: the inner face, the tread, the outer face, the band's inner wall down to the web.
            var tyre = Clean(Rounded(new[]
            {
                new Vector2(T34dGap, T34dBand - 0.004f), new Vector2(T34dGap, T34dR), new Vector2(T34dTyre, T34dR), new Vector2(T34dTyre, T34dBand),
                new Vector2(T34dWeb, T34dBand - 0.004f),
            }, new[] { 0f, 0.005f, 0.006f, 0.006f, 0f }, bend));
            Gear.Lathe(m, tyre, seg);
            var tyreBack = new List<Vector2>(tyre); Gear.Flip(tyreBack); Gear.Lathe(m, tyreBack, seg);

            // Each half's web: six lightening holes between the rollers.
            int edge = light ? 3 : 8, band = light ? 1 : 2;
            var hole = Gear.RoundHole(T34dHoleAt, T34dHoleR);
            float rOut = T34dBand - 0.004f;
            Gear.Perforated(m, 6, hole, T34dHub,
                new Gear.DiscFace { X = _ => T34dWeb, Slope = _ => 0f, ROut = rOut, Facing = 1 },
                new Gear.DiscFace { X = _ => T34dGap, Slope = _ => 0f, ROut = rOut, Facing = -1 }, seg / 6, edge, band);
            Gear.Perforated(m, 6, hole, T34dHub,
                new Gear.DiscFace { X = _ => -T34dGap, Slope = _ => 0f, ROut = rOut, Facing = 1 },
                new Gear.DiscFace { X = _ => -T34dWeb, Slope = _ => 0f, ROut = rOut, Facing = -1 }, seg / 6, edge, band);

            // Raised, lipped collars round the holes on both faces (user photo).
            var collar = Clean(Rounded(new[]
            {
                new Vector2(0f, T34dHoleR + 0.020f), new Vector2(0.014f, T34dHoleR + 0.011f), new Vector2(0.014f, T34dHoleR + 0.003f),
                new Vector2(0.011f, T34dHoleR), new Vector2(0f, T34dHoleR),
            }, new[] { 0f, 0.006f, 0.003f, 0.002f, 0f }, bend));
            var collarBack = new List<Vector2>(collar); Gear.Flip(collarBack);
            int hs = light ? 16 : 40;
            Gear.Pattern(m, 6, one =>
            {
                Gear.Lathe(one, collar, hs, new Vector3(T34dWeb, T34dHoleAt, 0f));
                Gear.Lathe(one, collarBack, hs, new Vector3(-T34dWeb, T34dHoleAt, 0f));
            }, Math.PI / 6.0);

            // Front hub: the flange standing off the web, its face, the cap's base ring, the tall conical cap (user photo).
            var front = Clean(Rounded(new[]
            {
                new Vector2(T34dWeb, T34dHub), new Vector2(0.102f, 0.128f), new Vector2(0.102f, 0.078f), new Vector2(0.112f, 0.076f),
                new Vector2(0.115f, 0.068f), new Vector2(0.148f, 0.018f), new Vector2(0.152f, 0.012f), new Vector2(0.152f, 0.007f),
                new Vector2(T34dFront, 0.006f), new Vector2(T34dFront, 0f),
            }, new[] { 0f, 0.006f, 0.003f, 0.003f, 0.004f, 0.006f, 0.002f, 0.001f, 0.001f, 0f }, bend));
            Gear.Lathe(m, front, seg);
            // Back: the bearing boss.
            var back = Clean(Rounded(new[]
            {
                new Vector2(T34dWeb, T34dHub), new Vector2(0.098f, 0.124f), new Vector2(0.112f, 0.112f), new Vector2(0.112f, 0.060f),
                new Vector2(0.120f, 0.056f), new Vector2(0.120f, 0f),
            }, new[] { 0f, 0.008f, 0.004f, 0.003f, 0.003f, 0f }, bend));
            Gear.Flip(back);
            Gear.Lathe(m, back, seg);

            // Six rollers between the halves, each on a pin capped on both faces.
            int rs = light ? 16 : 40;
            var roller = Clean(Rounded(new[]
            {
                new Vector2(-T34dGap + 0.003f, 0.022f), new Vector2(-T34dGap + 0.003f, T34dRollerR), new Vector2(T34dGap - 0.003f, T34dRollerR),
                new Vector2(T34dGap - 0.003f, 0.022f),
            }, new[] { 0f, 0.006f, 0.006f, 0f }, bend));
            // The roller pins' caps: large domed pads with a centre nub (user photo).
            var boss = Clean(Rounded(new[]
            {
                new Vector2(0f, 0.048f), new Vector2(0.010f, 0.046f), new Vector2(0.017f, 0.039f), new Vector2(0.033f, 0.016f),
                new Vector2(0.036f, 0.010f), new Vector2(0.036f, 0.007f), new Vector2(0.040f, 0.006f), new Vector2(0.040f, 0f),
            }, new[] { 0f, 0.006f, 0.006f, 0.008f, 0.002f, 0.001f, 0.001f, 0f }, bend));
            var bossBack = new List<Vector2>(boss); Gear.Flip(bossBack);
            Gear.Pattern(m, 6, one =>
            {
                Gear.Lathe(one, roller, rs, new Vector3(0f, T34dRollerAt, 0f));
                Gear.Lathe(one, new List<Vector2> { new(-T34dGap, 0.020f), new(T34dGap, 0.020f) }, rs, new Vector3(0f, T34dRollerAt, 0f));
                Gear.Lathe(one, boss, rs, new Vector3(T34dWeb, T34dRollerAt, 0f));
                Gear.Lathe(one, bossBack, rs, new Vector3(-T34dWeb, T34dRollerAt, 0f));
            });

            // Twelve big nuts on studs round the flange.
            Gear.BoltCircle(m, 12, 0.104f, 0.102f, across: 0.028f, headH: 0.014f, washerR: 0.019f, washerH: 0.003f, phase: Math.PI / 12.0, studR: 0.0075f, studH: 0.008f);
            return m;
        }

        /// <summary>For the wear maps: a point of the stretched wheel back at real size.</summary>
        internal static Vector3 T34dUnstretch(Vector3 p) => new(p.X / T34dSx + T34dXc, p.Y / T34dSr, p.Z / T34dSr);
    }
}
