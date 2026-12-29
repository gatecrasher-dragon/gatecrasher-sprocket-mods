using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;
using T = ModuleOverhaul.Models.TurbineEngineModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The "inline" double differential transmission (user's references, 2026-12-28: a long gearbox with the steering
    /// unit across its far end and a big brake drum each side). Built the way vanilla builds its transmissions: an input
    /// end cap, a middle section stacked once per gear, an output end cap.
    /// Along +z from the input: the input flange and bearing nose on the bell housing, bolted to the case; the case, one
    /// casting across however many sections are stacked (a stiffening web, split-line flange and top cover on each); the
    /// output cap: the case's end, the finned cross housing of the steering unit, a ventilated drum each side under its
    /// band guard, the output flanges on the drums' hubs, the steering cross-shaft and its levers on top.
    /// Every casting is cast aluminium (user, 2026-12-28). Sub ids (Bake.Transmission): 0 cast aluminium, 1 steel, 2 dark, 3 fasteners, 5 brass, 7 cast aluminium,
    /// 8 polished, 9 black.
    /// </summary>
    internal static class GearboxInlineModel
    {
        internal const float L = 0.085f;          // one gear section, as vanilla's gear shroud
        internal const float InputLength = 0.26f, OutputLength = 0.5f;
        private const float Y = 0.25f;            // shaft height
        private const int Cast = 0, Steel = 1, Dark = 2, Fastener = 3, Alu = 7, Polished = 8, Black = 9;

        private static Vector2 V2(float x, float y) => new(x, y);
        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        /// <summary>The case's section, grown by g: flat sides and floor, a well-rounded roof.</summary>
        private static Vector2[] Case(float g = 0f) =>
            E.Rounded(new[] { V2(-0.2f - g, 0.02f - g), V2(0.2f + g, 0.02f - g), V2(0.2f + g, 0.48f + g), V2(-0.2f - g, 0.48f + g) }, new[] { 0.03f + g, 0.03f + g, 0.1f + g, 0.1f + g }, 10);

        private static void CaseRun(Mesh m, float z0, float z1, bool cap0, bool cap1, float g = 0f) =>
            E.Prism(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Case(g), z0, z1, 0f, 0f, cap0, cap1);

        /// <summary>The whole transmission with `gears` middle sections, standing on y = 0, the input flange at z = 0.</summary>
        internal static Mesh Assemble(int gears)
        {
            var m = new Mesh();
            m.Mark(0); Input(m);
            for (int i = 0; i < gears; i++) { m.Mark(1); Section(m, InputLength + i * L); }
            m.Mark(2); Output(m, InputLength + gears * L);
            return m;
        }

        /// <summary>One of each piece, for the bake; the middle section lies between the two joints.</summary>
        internal static Mesh Kit()
        {
            var m = Assemble(1);
            m.JointZ = new[] { InputLength, InputLength + L };
            return m;
        }

        /// <summary>z 0 to InputLength: input flange, bearing nose, bell housing, the case's first length with the
        /// selector tower and lever.</summary>
        private static void Input(Mesh m)
        {
            var a = P(0f, Y, 0f);
            m.Current = Polished;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0f, 0.035f), V2(0.004f, 0.055f), V2(0.016f, 0.055f), V2(0.02f, 0.04f), V2(0.03f, 0.04f) }, 40);
            m.Current = Dark;
            E.Tube(m, a - Vector3.UnitZ * 0.001f, a + Vector3.UnitZ * 0.001f, 0.022f, 24);
            T.BoltCircle(m, a, -Vector3.UnitZ, 0.045f, 6, 0.004f);
            m.Current = Alu;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.024f, 0.06f), V2(0.028f, 0.088f), V2(0.07f, 0.092f) }, 48);
            T.BoltCircle(m, a + Vector3.UnitZ * 0.028f, -Vector3.UnitZ, 0.074f, 8, 0.004f);
            m.Current = Cast;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.066f, 0.1f), V2(0.07f, 0.15f), V2(0.095f, 0.19f), V2(0.125f, 0.208f), V2(0.155f, 0.214f) }, 72);
            // Flange plate, bolted all round, and the case behind it.
            CaseRun(m, 0.155f, 0.172f, true, true, 0.02f);
            foreach (var p in E.Along(Case(0.008f), 0.062f)) T.Bolt(m, P(p.X, p.Y, 0.155f), -Vector3.UnitZ, 0.005f);
            CaseRun(m, 0.172f, InputLength, true, false);
            // Selector tower, lever and knob.
            m.Current = Cast;
            E.Lathe(m, P(0.05f, 0.478f, 0.215f), Vector3.UnitY, new[] { V2(0f, 0.04f), V2(0.01f, 0.034f), V2(0.045f, 0.03f), V2(0.05f, 0.022f) }, 32);
            m.Current = Steel;
            E.Tube(m, P(0.05f, 0.525f, 0.215f), P(0.062f, 0.59f, 0.208f), 0.007f, 12);
            m.Current = Black;
            E.Lathe(m, P(0.062f, 0.59f, 0.208f) - Vector3.Normalize(new Vector3(0.025f, 0.135f, -0.015f)) * 0.004f, Vector3.Normalize(new Vector3(0.025f, 0.135f, -0.015f)),
                    new[] { V2(0f, 0.008f), V2(0.005f, 0.016f), V2(0.014f, 0.019f), V2(0.024f, 0.016f), V2(0.03f, 0.006f) }, 24);
            // Filler plug on -x, data plate on +x.
            T.Boss(m, P(-0.2f, 0.36f, 0.215f), -Vector3.UnitX, 0.012f);
            T.Hex(m, P(-0.204f, 0.36f, 0.215f), -Vector3.UnitX, 0.016f, 0.012f);
            T.DataPlate(m, P(0.2f, 0.34f, 0.216f), Vector3.UnitX, -Vector3.UnitZ, 0.06f, 0.035f);
            m.Current = Cast;
            // Inspection cover on +x under the data plate; level plug below the filler on -x.
            T.Pad(m, P(0.2f, 0.17f, 0.216f), Vector3.UnitX, 0.034f, 6);
            T.Boss(m, P(-0.2f, 0.2f, 0.215f), -Vector3.UnitX, 0.009f);
            T.Hex(m, P(-0.204f, 0.2f, 0.215f), -Vector3.UnitX, 0.012f, 0.009f);
            // Breather beside the selector tower, and a lifting eye.
            m.Current = Cast;
            E.Lathe(m, P(-0.07f, 0.474f, 0.215f), Vector3.UnitY, new[] { V2(0f, 0.014f), V2(0.004f, 0.01f), V2(0.026f, 0.01f), V2(0.028f, 0.018f), V2(0.038f, 0.018f), V2(0.044f, 0.011f), V2(0.046f, 0.004f) }, 28);
            T.Eye(m, P(0f, 0.48f, 0.185f), Vector3.UnitX);
        }

        /// <summary>One gear section from z0: the case carried on, a stiffening web round it, the split-line flange each
        /// side with its bolts, the top cover strip.</summary>
        private static void Section(Mesh m, float z0)
        {
            m.Current = Cast;
            CaseRun(m, z0, z0 + L, false, false);
            CaseRun(m, z0 + L * 0.5f - 0.007f, z0 + L * 0.5f + 0.007f, true, true, 0.012f);
            // Through-bolts round the web: head one side, nut the other.
            foreach (var p in E.Along(Case(0.0055f), 0.058f))
            {
                T.Bolt(m, P(p.X, p.Y, z0 + L * 0.5f - 0.007f), -Vector3.UnitZ, 0.0036f);
                T.Hex(m, P(p.X, p.Y, z0 + L * 0.5f + 0.007f), Vector3.UnitZ, 0.0055f, 0.0045f);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Cast;
                E.Box(m, P(s > 0 ? 0.195f : -0.212f, 0.234f, z0), P(s > 0 ? 0.212f : -0.195f, 0.266f, z0 + L), 48);   // as proud as the webs, so it reads as part of the casting
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(s * 0.2055f, 0.266f, z0 + L * f), Vector3.UnitY, 0.0038f);
            }
            m.Current = Cast;
            E.Box(m, P(-0.11f, 0.475f, z0), P(0.11f, 0.487f, z0 + L), 48);
            foreach (float s in new[] { -1f, 1f })
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(s * 0.095f, 0.487f, z0 + L * f), Vector3.UnitY, 0.0045f);
        }

        /// <summary>From z0, OutputLength long: the case's end, the steering unit's cross housing, the two drums.</summary>
        private static void Output(Mesh m, float z0)
        {
            float zc = z0 + 0.275f;
            var c = P(0f, Y, zc);
            m.Current = Cast;
            CaseRun(m, z0, z0 + 0.05f, false, true);
            CaseRun(m, z0 + 0.05f, z0 + 0.067f, true, true, 0.02f);
            foreach (var p in E.Along(Case(0.008f), 0.062f)) T.Bolt(m, P(p.X, p.Y, z0 + 0.05f), -Vector3.UnitZ, 0.005f);
            // Nuts behind the end plate's bolts, a lifting eye on the case end.
            foreach (var p in E.Along(Case(0.008f), 0.062f)) T.Hex(m, P(p.X, p.Y, z0 + 0.067f), Vector3.UnitZ, 0.0075f, 0.006f);
            T.Eye(m, P(0f, 0.48f, z0 + 0.025f), Vector3.UnitX);
            // The throat: the case carried on into the cross housing as one casting, so no gap is left between the end
            // plate and the round housing (user, 2026-12-28). Its roof and floor run out tangent to the housing.
            m.Current = Cast;
            E.Prism(m, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
                    E.Rounded(new[] { V2(-0.17f, Y - 0.2f), V2(0.17f, Y - 0.2f), V2(0.17f, Y + 0.2f), V2(-0.17f, Y + 0.2f) }, new[] { 0.012f, 0.012f, 0.07f, 0.07f }, 10),
                    z0 + 0.06f, zc, 0f, 0f, false, false);
            // Cross housing: finned, across the hull.
            var prof = new System.Collections.Generic.List<Vector2> { V2(-0.3f, 0.15f), V2(-0.296f, 0.186f) };
            for (int i = 0; i < 12; i++)
            {
                float x = -0.285f + i * 0.05f;
                prof.Add(V2(x, 0.186f)); prof.Add(V2(x + 0.003f, 0.2f)); prof.Add(V2(x + 0.017f, 0.2f)); prof.Add(V2(x + 0.02f, 0.186f));
            }
            prof.Add(V2(0.296f, 0.186f)); prof.Add(V2(0.3f, 0.15f));
            E.Lathe(m, c, Vector3.UnitX, prof.ToArray(), 72);
            // Rear cover on the housing, drain plug under it.
            T.Pad(m, c + Vector3.UnitZ * 0.199f, Vector3.UnitZ, 0.085f, 8);
            T.Hex(m, c - Vector3.UnitY * 0.2f, -Vector3.UnitY, 0.014f, 0.01f);
            foreach (float s in new[] { -1f, 1f })
            {
                var ax = new Vector3(s, 0f, 0f);
                var o = c + ax * 0.3f;
                // Backplate, drum with its rim ribs, the ventilated face, hub and output flange.
                m.Current = Cast;
                E.Tube(m, o, o + ax * 0.014f, 0.262f, 72);
                var drum = new System.Collections.Generic.List<Vector2> { V2(0.014f, 0.236f), V2(0.018f, 0.243f) };
                for (int i = 0; i < 4; i++)
                {
                    float x = 0.024f + i * 0.024f;
                    drum.Add(V2(x, 0.243f)); drum.Add(V2(x + 0.002f, 0.25f)); drum.Add(V2(x + 0.01f, 0.25f)); drum.Add(V2(x + 0.012f, 0.243f));
                }
                drum.Add(V2(0.122f, 0.243f)); drum.Add(V2(0.13f, 0.235f)); drum.Add(V2(0.134f, 0.2f)); drum.Add(V2(0.14f, 0.11f)); drum.Add(V2(0.141f, 0.092f));
                E.Lathe(m, o, ax, drum.ToArray(), 72);
                m.Current = Dark;
                for (int i = 0; i < 8; i++)
                {
                    float t = (i + 0.5f) * MathF.PI / 4f;
                    var at = o + new Vector3(0f, MathF.Cos(t), MathF.Sin(t)) * 0.156f;
                    E.Tube(m, at + ax * 0.13f, at + ax * 0.1385f, 0.027f, 24);
                }
                m.Current = Alu;
                E.Lathe(m, o, ax, new[] { V2(0.138f, 0.095f), V2(0.142f, 0.1f), V2(0.165f, 0.1f), V2(0.172f, 0.085f), V2(0.18f, 0.08f) }, 48);
                T.BoltCircle(m, o + ax * 0.165f, ax, 0.092f, 10, 0.004f);
                m.Current = Polished;
                E.Lathe(m, o, ax, new[] { V2(0.176f, 0.04f), V2(0.18f, 0.066f), V2(0.194f, 0.066f), V2(0.198f, 0.045f) }, 40);
                m.Current = Dark;
                E.Tube(m, o + ax * 0.1975f, o + ax * 0.1985f, 0.026f, 24);
                T.BoltCircle(m, o + ax * 0.194f, ax, 0.055f, 6, 0.004f);
                // Band guard over the top of the drum.
                var guard = new System.Collections.Generic.List<Vector2>();
                for (int i = 0; i <= 28; i++) { float t = (25f + 130f * i / 28f) * MathF.PI / 180f; guard.Add(V2(zc + 0.278f * MathF.Cos(t), Y + 0.278f * MathF.Sin(t))); }
                for (int i = 28; i >= 0; i--) { float t = (25f + 130f * i / 28f) * MathF.PI / 180f; guard.Add(V2(zc + 0.266f * MathF.Cos(t), Y + 0.266f * MathF.Sin(t))); }
                m.Current = Cast;
                float x0 = 0.316f, x1 = 0.43f;
                E.Prism(m, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, guard.ToArray(), s > 0 ? -x1 : x0, s > 0 ? -x0 : x1);
                // Its two stays down to the backplate.
                foreach (float deg in new[] { 40f, 140f })
                {
                    float t = deg * MathF.PI / 180f;
                    var d = new Vector3(0f, MathF.Sin(t), MathF.Cos(t));
                    E.OBox(m, c + ax * 0.31f + d * 0.27f, ax, d, Vector3.Cross(ax, d), 0.01f, 0.012f, 0.014f);
                    T.Bolt(m, c + ax * 0.32f + d * 0.27f, ax, 0.0045f);
                }
            }
            // Steering cross-shaft over the housing, a lever each side, its two pedestals.
            m.Current = Steel;
            E.Tube(m, P(-0.27f, 0.485f, zc - 0.03f), P(0.27f, 0.485f, zc - 0.03f), 0.011f, 16);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Cast;
                E.CastBox(m, P(s * 0.12f - 0.014f, 0.44f, zc - 0.05f), P(s * 0.12f + 0.014f, 0.5f, zc - 0.01f));
                m.Current = Steel;
                E.OBox(m, P(s * 0.25f, 0.525f, zc - 0.03f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.005f, 0.05f, 0.012f);
                T.Hex(m, P(s * 0.25f + s * 0.005f, 0.56f, zc - 0.03f), new Vector3(s, 0f, 0f), 0.007f, 0.006f);
            }
            // Oil lines from the case's end to the housing's top.
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Polished;
                var pts = E.Bend(0.03f, 6, P(s * 0.06f, 0.49f, z0 + 0.03f), P(s * 0.06f, 0.53f, z0 + 0.03f), P(s * 0.06f, 0.53f, zc + 0.02f), P(s * 0.06f, 0.447f, zc + 0.02f));
                E.Sweep(m, pts, 0.007f, 14);
                T.Hex(m, P(s * 0.06f, 0.478f, z0 + 0.03f), Vector3.UnitY, 0.012f, 0.014f);
                T.Hex(m, P(s * 0.06f, 0.442f, zc + 0.02f), Vector3.UnitY, 0.012f, 0.014f);
            }
        }
    }
}
