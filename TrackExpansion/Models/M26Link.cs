using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    /// <summary>
    /// T80E1 track link (design\m26-pershing.md, "The T80E1 track, and the faked double pin"). Metres.
    /// Frame (provisional until the game's link frame is read from code): X across the belt, Z along the belt
    /// (+z forward), +Y the inner face (towards the wheels). The hinge is this shoe's front pin at the origin; the
    /// shoe's rear pin is fixed at z = -76.2 mm; the connectors hang off the rear pin and reach to the next
    /// shoe's front pin at z = -pitch, the next hinge.
    ///
    /// One link: a steel shoe with two rubber pads on its inner face and a chevron grouser on its ground face, a
    /// notch at the centre for the guide connector; two end connectors (dog-bones) with a wedge bolt each; the
    /// centre guide connector with its two horns, over the joint between shoes.
    /// </summary>
    internal static partial class M26
    {
        internal const float LinkPitch = 0.1524f, LinkWidth = 0.584f;
        private const int Steel = 2;
        private const float PinGap = LinkPitch / 2f;              // shoe pin to shoe pin, connector pin to pin
        private const float ShoeFront = 0.030f, ShoeBack = -PinGap - 0.030f;
        private const float ShoeTop = 0.026f, ShoeBottom = -0.030f;
        private const float ShoeHalfOut = 0.246f, NotchHalf = 0.044f;
        private const float EyeR = 0.026f;
        private const float PadTop = ShoeTop + 0.014f;            // the face that runs on the wheels

        // Part-file numbers for this mesh in the game's frame (design\research-link-frame.md), metres.
        internal const float LinkPinHeight = PadTop;              // pin axis below the running face
        internal const float LinkThickness = PadTop - ShoeBottom + 0.022f; // running face to the grouser face
        internal const float LinkToothLength = 0.112f - PadTop;   // guide teeth tips above the running face

        /// <summary>A rounded rectangle in (z, y), corners of radius rTop above and rBottom below.</summary>
        private static List<Vector2> RoundRect(float z0, float z1, float y0, float y1, float rTop, float rBottom, int steps = 4)
        {
            var o = new List<Vector2>();
            double h = Math.PI / 2;
            o.AddRange(Gear.Arc(new Vector2(z1 - rBottom, y0 + rBottom), rBottom, -h, 0, steps));
            o.AddRange(Gear.Arc(new Vector2(z1 - rTop, y1 - rTop), rTop, 0, h, steps));
            o.AddRange(Gear.Arc(new Vector2(z0 + rTop, y1 - rTop), rTop, h, 2 * h, steps));
            o.AddRange(Gear.Arc(new Vector2(z0 + rBottom, y0 + rBottom), rBottom, 2 * h, 3 * h, steps));
            return o;
        }

        /// <summary>A connector's side outline: round eyes on both pins joined by straight top and bottom lines,
        /// a raised pad on top for the wedge bolt.</summary>
        private static List<Vector2> DogBone(float zFront, float zBack, float r, float padH, float padHalf, int arc = 12)
        {
            var o = new List<Vector2>();
            double h = Math.PI / 2;
            float mid = (zFront + zBack) / 2f;
            o.AddRange(Gear.Arc(new Vector2(zFront, 0f), r, -h, h, arc));
            o.Add(new Vector2(mid + padHalf + 0.004f, r));
            o.Add(new Vector2(mid + padHalf, r + padH));
            o.Add(new Vector2(mid - padHalf, r + padH));
            o.Add(new Vector2(mid - padHalf - 0.004f, r));
            o.AddRange(Gear.Arc(new Vector2(zBack, 0f), r, h, 3 * h, arc));
            return o;
        }

        internal static Gear.Mesh TrackLink() => TrackLink(false);

        /// <summary>The link design. `light`: the far LOD (fewer steps on every round, no stud ends); same pitch, pin
        /// line, width and outline, so the belt never changes when the LOD switches.</summary>
        internal static Gear.Mesh TrackLink(bool light)
        {
            int rr = light ? 1 : 4, arc = light ? 4 : 12, round = light ? 8 : 24, tip = light ? 2 : 6;
            var m = new Gear.Mesh();
            var half = new Gear.Mesh();     // the +x half; the link is it plus its mirror
            float zJoint = -PinGap * 1.5f;  // the joint between this shoe and the next, under the connectors' middle

            // Two pads, one each side of the centre connector, joined only by the pins (user, 2026-12-19).
            half.Current = Steel;
            Gear.Extrude(half, RoundRect(ShoeBack, ShoeFront, ShoeBottom, ShoeTop, 0.010f, 0.016f, rr), NotchHalf, ShoeHalfOut);
            // Rubber pads on the inner face, one each side.
            half.Current = Rubber;
            Gear.Extrude(half, RoundRect(ShoeBack + 0.006f, ShoeFront - 0.006f, ShoeTop - 0.002f, ShoeTop + 0.014f, 0.006f, 0.0005f, rr), 0.060f, 0.234f);

            // Each pad carries one half of the chevron grouser: a trapezoid bar, straight across the belt for a
            // short flat run at the pad's inner end and at its outer end, swept back between them (user, 2026-12-19).
            half.Current = Steel;
            {
                const float Base = 0.016f, Top = 0.009f, H = 0.022f, Front = -0.020f, Sweep = 0.050f, Flat = 0.040f;
                float y0 = ShoeBottom + 0.001f, y1 = ShoeBottom - H;
                Vector3[] S(float x, float zc) =>
                    new[] { new Vector3(x, y0, zc + Base), new Vector3(x, y1, zc + Top), new Vector3(x, y1, zc - Top), new Vector3(x, y0, zc - Base) };
                var st = new[]
                {
                    S(NotchHalf, Front), S(NotchHalf + Flat, Front),                         // inner flat
                    S(ShoeHalfOut - Flat, Front - Sweep), S(ShoeHalfOut, Front - Sweep),     // sweep, outer flat
                };
                var down = -Vector3.UnitY;
                for (int i = 0; i + 1 < st.Length; i++)
                {
                    var a = st[i]; var b = st[i + 1];
                    Quad(half, a[0], b[0], b[1], a[1], new Vector3(0f, -0.3f, 1f));   // front slope
                    Quad(half, a[1], b[1], b[2], a[2], down);                         // the ground face
                    Quad(half, a[2], b[2], b[3], a[3], new Vector3(0f, -0.3f, -1f)); // back slope
                }
                var e = st[^1]; var s0 = st[0];
                Quad(half, e[0], e[1], e[2], e[3], Vector3.UnitX);                // outer end
                Quad(half, s0[0], s0[1], s0[2], s0[3], -Vector3.UnitX);           // inner end, at the notch
            }

            // End connector: a dog-bone outside the shoe, from the rear pin to the next shoe's front pin, with a
            // wedge bolt down through its pad and the pin ends showing on its outer face.
            const float EndIn = 0.250f, EndOut = 0.287f;
            Gear.Extrude(half, DogBone(-PinGap, -LinkPitch, EyeR, 0.010f, 0.016f, arc), EndIn, EndOut);
            foreach (float z in new[] { -PinGap, -LinkPitch })
                Gear.Lathe(half, new List<Vector2> { new(EndOut, 0.014f), new(LinkWidth / 2f - 0.0015f, 0.014f), new(LinkWidth / 2f, 0.0125f), new(LinkWidth / 2f, 0f) }, round,
                           centre: new Vector3(0f, 0f, z));
            Upright(half, new Vector3((EndIn + EndOut) / 2f, EyeR + 0.010f, zJoint), 1);
            Upright(half, new Vector3((EndIn + EndOut) / 2f, -EyeR, zJoint), -1, nut: true, light: light);
            // The pins where they cross the gap between shoe and end connector.
            foreach (float z in new[] { 0f, -PinGap })
                Gear.Lathe(half, new List<Vector2> { new(ShoeHalfOut, 0.013f), new(EndIn, 0.013f) }, round, centre: new Vector3(0f, 0f, z));
            Gear.Lathe(half, new List<Vector2> { new(EndIn - 0.0001f, 0.013f), new(EndIn - 0.0001f, 0f) }, round, centre: new Vector3(0f, 0f, 0f)); // front pin end (next link's connector covers it)

            m.Append(half, Matrix4x4.Identity);
            m.AppendMirrorX(half);

            // Centre connector: a dog-bone between the two pads, carrying the guide teeth: two triangular teeth in
            // line along the belt, with a bolt between them (user, 2026-12-19).
            m.Current = Steel;
            const float CIn = 0.042f, ToothHalfX = 0.020f, ToothBase = 0.026f, ToothAt = 0.040f, TipR = 0.008f;
            float seat = EyeR + 0.004f;
            Gear.Extrude(m, DogBone(-PinGap, -LinkPitch, EyeR, 0.004f, 0.060f, arc), -CIn, CIn);
            foreach (float zc in new[] { zJoint + ToothAt, zJoint - ToothAt })
            {
                // Side outline: a triangle with a rounded tip, its base on the connector's top.
                const float TipY = 0.112f;
                float slope = MathF.Atan2(TipY - seat, ToothBase);                       // flank angle from the base
                var tooth = new List<Vector2> { new(zc + ToothBase, seat - 0.0005f) };
                float cy = TipY - TipR / MathF.Cos(MathF.PI / 2f - slope);              // tip arc centre on the axis
                tooth.AddRange(Gear.Arc(new Vector2(zc, cy), TipR, Math.PI / 2 - (Math.PI / 2 - slope), Math.PI / 2 + (Math.PI / 2 - slope), tip));
                tooth.Add(new Vector2(zc - ToothBase, seat - 0.0005f));
                Gear.Extrude(m, tooth, -ToothHalfX, ToothHalfX, 20f);
            }
            Upright(m, new Vector3(0f, seat, zJoint), 1);
            Upright(m, new Vector3(0f, -EyeR, zJoint), -1, nut: true, light: light);


            // Into the game's link frame (design\research-link-frame.md): origin midway between the two hinge pins
            // and on the running face (the pad tops), +Y towards the ground, horns at -Y. A half turn about Z flips
            // Y (and X, which the mirror symmetry makes no difference) without turning faces inside out.
            var game = new Gear.Mesh();
            game.Append(m, Matrix4x4.CreateTranslation(0f, -PadTop, PinGap / 2f) * Matrix4x4.CreateRotationZ(MathF.PI));   // the shoe centred on its two pins: the hinges fall mid-connector (user, 2026-12-29)
            return game;
        }

        /// <summary>A wedge bolt head (facing +y) or nut (facing -y) seated at p.</summary>
        private static void Upright(Gear.Mesh m, Vector3 p, int facing, bool nut = false, bool light = false)
        {
            var b = new Gear.Mesh { Current = Steel };
            Gear.Bolt(b, Vector3.Zero, across: 0.022f, headH: nut ? 0.014f : 0.012f, washerR: 0.0f, washerH: 0f, studR: nut ? 0.007f : 0f, studH: nut && !light ? 0.006f : 0f);
            var rot = Matrix4x4.CreateRotationZ(facing > 0 ? MathF.PI / 2f : -MathF.PI / 2f);
            m.Append(b, rot * Matrix4x4.CreateTranslation(p));
        }
    }
}
