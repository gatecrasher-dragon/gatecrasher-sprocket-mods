using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;
using T = ModuleOverhaul.Models.TurbineEngineModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The transverse double differential transmission: the gearbox lies across the hull. Built the way vanilla builds
    /// its transverse transmission: gear sections stacked along x about the centre, an output cap at each end, and the
    /// input piece over the middle.
    ///  - Section (L wide): the case carried through, a stiffening web round it, the split-line flange front and rear
    ///    with its bolts, the top cover strip.
    ///  - Output cap, each end: the case's end plate bolted on, a ventilated brake drum under its band guard, the
    ///    output flange on the drum's hub. No feet or mounting tabs (user, 2026-12-28).
    ///  - Input, at the centre: the bevel housing on the front (-z) face running forward to the bearing nose and the
    ///    input flange (vanilla's input point, 0.556 ahead of the centre); the steering unit's cover on the rear face;
    ///    the selector tower and lever and the steering cross-shaft on top.
    /// Every casting is cast aluminium (Bake.Transmission), sub ids as GearboxInlineModel.
    /// </summary>
    internal static class GearboxTransverseModel
    {
        internal const float L = 0.085f;          // one gear section, as vanilla's gear shroud
        internal const float OutputLength = 0.235f, InputReach = 0.556f;
        private const float Y = 0.21f;            // shaft height
        private const float HZ = 0.27f;           // the case's half length along the hull
        private const int Cast = 0, Steel = 1, Dark = 2, Alu = 7, Polished = 8, Black = 9;

        private static Vector2 V2(float x, float y) => new(x, y);
        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        /// <summary>The case's section (z, y), grown by g: flat floor and ends, a well-rounded roof.</summary>
        private static Vector2[] Case(float g = 0f) =>
            E.Rounded(new[] { V2(-HZ - g, 0.01f - g), V2(HZ + g, 0.01f - g), V2(HZ + g, 0.41f + g), V2(-HZ - g, 0.41f + g) }, new[] { 0.05f + g, 0.05f + g, 0.12f + g, 0.12f + g }, 10);

        /// <summary>The case from x0 to x1 (x0 below x1); capLo / capHi close those ends.</summary>
        private static void CaseRun(Mesh m, float x0, float x1, bool capLo, bool capHi, float g = 0f) =>
            E.Prism(m, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, Case(g), -x1, -x0, 0f, 0f, capHi, capLo);

        /// <summary>The whole transmission with `gears` sections across the hull, centred on x = 0.</summary>
        internal static Mesh Assemble(int gears)
        {
            var m = new Mesh();
            float half = gears * L * 0.5f;
            for (int i = 0; i < gears; i++) { m.Mark(1); Section(m, -half + i * L); }
            m.Mark(2); Output(m, -half, -1f);
            m.Mark(3); Output(m, half, 1f);
            m.Mark(0); Input(m);
            return m;
        }

        private static void Section(Mesh m, float x0)
        {
            m.Current = Cast;
            CaseRun(m, x0, x0 + L, false, false);
            CaseRun(m, x0 + L * 0.5f - 0.007f, x0 + L * 0.5f + 0.007f, true, true, 0.012f);
            foreach (var p in E.Along(Case(0.0055f), 0.058f))
            {
                T.Bolt(m, P(x0 + L * 0.5f + 0.007f, p.Y, p.X), Vector3.UnitX, 0.0036f);
                T.Hex(m, P(x0 + L * 0.5f - 0.007f, p.Y, p.X), -Vector3.UnitX, 0.0055f, 0.0045f);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Cast;
                E.Box(m, P(x0, 0.194f, s > 0 ? HZ - 0.005f : -HZ - 0.012f), P(x0 + L, 0.226f, s > 0 ? HZ + 0.012f : -HZ + 0.005f), 3);
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(x0 + L * f, 0.226f, s * (HZ + 0.0055f)), Vector3.UnitY, 0.0038f);
            }
            m.Current = Cast;
            E.Box(m, P(x0, 0.405f, -0.12f), P(x0 + L, 0.417f, 0.12f), 3);
            foreach (float s in new[] { -1f, 1f })
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(x0 + L * f, 0.417f, s * 0.105f), Vector3.UnitY, 0.0045f);
        }

        /// <summary>The output cap on the stack's end at x (s: which way it faces).</summary>
        private static void Output(Mesh m, float x, float s)
        {
            var ax = new Vector3(s, 0f, 0f);
            m.Current = Cast;
            float a0 = x, a1 = x + s * 0.02f, a2 = x + s * 0.037f;
            CaseRun(m, MathF.Min(a0, a1), MathF.Max(a0, a1), false, false);
            CaseRun(m, MathF.Min(a1, a2), MathF.Max(a1, a2), true, true, 0.02f);
            foreach (var p in E.Along(Case(0.008f), 0.062f)) T.Bolt(m, P(a1, p.Y, p.X), -ax, 0.005f);
            foreach (var p in E.Along(Case(0.008f), 0.062f)) T.Hex(m, P(a2, p.Y, p.X), ax, 0.0075f, 0.006f);
            var o = P(a2, Y, 0f);
            // Backplate, drum with its rim ribs, the ventilated face, hub and output flange.
            m.Current = Cast;
            E.Tube(m, o, o + ax * 0.014f, 0.208f, 72);
            var drum = new System.Collections.Generic.List<Vector2> { V2(0.014f, 0.186f), V2(0.018f, 0.193f) };
            for (int i = 0; i < 4; i++)
            {
                float d = 0.024f + i * 0.024f;
                drum.Add(V2(d, 0.193f)); drum.Add(V2(d + 0.002f, 0.2f)); drum.Add(V2(d + 0.01f, 0.2f)); drum.Add(V2(d + 0.012f, 0.193f));
            }
            drum.Add(V2(0.122f, 0.193f)); drum.Add(V2(0.13f, 0.186f)); drum.Add(V2(0.134f, 0.16f)); drum.Add(V2(0.14f, 0.09f)); drum.Add(V2(0.141f, 0.076f));
            E.Lathe(m, o, ax, drum.ToArray(), 72);
            m.Current = Dark;
            for (int i = 0; i < 8; i++)
            {
                float t = (i + 0.5f) * MathF.PI / 4f;
                var at = o + new Vector3(0f, MathF.Cos(t), MathF.Sin(t)) * 0.126f;
                E.Tube(m, at + ax * 0.13f, at + ax * 0.1385f, 0.022f, 24);
            }
            m.Current = Cast;
            E.Lathe(m, o, ax, new[] { V2(0.138f, 0.078f), V2(0.142f, 0.083f), V2(0.165f, 0.083f), V2(0.172f, 0.07f), V2(0.18f, 0.066f) }, 48);
            T.BoltCircle(m, o + ax * 0.165f, ax, 0.076f, 10, 0.0038f);
            m.Current = Polished;
            E.Lathe(m, o, ax, new[] { V2(0.176f, 0.034f), V2(0.18f, 0.056f), V2(0.194f, 0.056f), V2(0.198f, 0.04f) }, 40);
            m.Current = Dark;
            E.Tube(m, o + ax * 0.1975f, o + ax * 0.1985f, 0.022f, 24);
            T.BoltCircle(m, o + ax * 0.194f, ax, 0.046f, 6, 0.0038f);
            // Band guard over the top of the drum, its two stays.
            var guard = new System.Collections.Generic.List<Vector2>();
            for (int i = 0; i <= 28; i++) { float t = (25f + 130f * i / 28f) * MathF.PI / 180f; guard.Add(V2(0.224f * MathF.Cos(t), Y + 0.224f * MathF.Sin(t))); }
            for (int i = 28; i >= 0; i--) { float t = (25f + 130f * i / 28f) * MathF.PI / 180f; guard.Add(V2(0.213f * MathF.Cos(t), Y + 0.213f * MathF.Sin(t))); }
            m.Current = Cast;
            float g0 = a2 + s * 0.016f, g1 = a2 + s * 0.13f;
            E.Prism(m, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, guard.ToArray(), -MathF.Max(g0, g1), -MathF.Min(g0, g1));
            foreach (float deg in new[] { 40f, 140f })
            {
                float t = deg * MathF.PI / 180f;
                var d = new Vector3(0f, MathF.Sin(t), MathF.Cos(t));
                E.OBox(m, o + ax * 0.01f + d * 0.217f, ax, d, Vector3.Cross(ax, d), 0.01f, 0.01f, 0.014f);
                T.Bolt(m, o + ax * 0.02f + d * 0.217f, ax, 0.0045f);
            }
        }

        /// <summary>The centre piece: bevel housing, nose and input flange forward; steering cover behind; selector and
        /// steering shaft on top.</summary>
        private static void Input(Mesh m)
        {
            var a = P(0f, Y, -InputReach);
            m.Current = Polished;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0f, 0.035f), V2(0.004f, 0.055f), V2(0.016f, 0.055f), V2(0.02f, 0.04f), V2(0.03f, 0.04f) }, 40);
            m.Current = Dark;
            E.Tube(m, a - Vector3.UnitZ * 0.001f, a + Vector3.UnitZ * 0.001f, 0.022f, 24);
            T.BoltCircle(m, a, -Vector3.UnitZ, 0.045f, 6, 0.004f);
            m.Current = Cast;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.024f, 0.06f), V2(0.028f, 0.088f), V2(0.07f, 0.092f) }, 48);
            T.BoltCircle(m, a + Vector3.UnitZ * 0.028f, -Vector3.UnitZ, 0.074f, 8, 0.004f);
            float reach = InputReach - HZ;   // nose tip to the case's front face
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.066f, 0.1f), V2(0.072f, 0.12f), V2(0.15f, 0.13f), V2(0.2f, 0.148f), V2(reach - 0.03f, 0.158f), V2(reach - 0.026f, 0.18f),
                                                 V2(reach - 0.01f, 0.18f), V2(reach - 0.006f, 0.166f), V2(reach + 0.02f, 0.166f) }, 72);
            T.BoltCircle(m, a + Vector3.UnitZ * (reach - 0.026f), -Vector3.UnitZ, 0.171f, 14, 0.0045f);
            T.DataPlate(m, P(0f, Y + 0.141f, -InputReach + 0.17f), Vector3.Normalize(new Vector3(0f, 1f, -0.3f)), Vector3.UnitX, 0.06f, 0.035f);
            // Steering unit cover on the rear face.
            // It stands on a raised pad wider than itself, so the sections' split-line flange dies into the pad.
            m.Current = Cast;
            E.CastBox(m, P(-0.14f, 0.06f, HZ - 0.01f), P(0.14f, 0.36f, HZ + 0.022f));
            T.Pad(m, P(0f, Y, HZ + 0.022f), Vector3.UnitZ, 0.115f, 12);
            T.Hex(m, P(0f, Y, HZ + 0.03f), Vector3.UnitZ, 0.016f, 0.01f);
            // Level plug and breather; lifting eyes.
            T.Boss(m, P(-0.17f, 0.2f, HZ), Vector3.UnitZ, 0.009f);
            T.Hex(m, P(-0.17f, 0.2f, HZ + 0.004f), Vector3.UnitZ, 0.012f, 0.009f);
            m.Current = Cast;
            E.Lathe(m, P(-0.08f, 0.412f, -0.16f), Vector3.UnitY, new[] { V2(0f, 0.014f), V2(0.004f, 0.01f), V2(0.026f, 0.01f), V2(0.028f, 0.018f), V2(0.038f, 0.018f), V2(0.044f, 0.011f), V2(0.046f, 0.004f) }, 28);
            T.Eye(m, P(0.08f, 0.415f, -0.16f), Vector3.UnitX);
            T.Eye(m, P(-0.08f, 0.415f, 0.19f), Vector3.UnitX);
            m.Current = Cast;
            // Selector tower, lever and knob.
            m.Current = Cast;
            E.Lathe(m, P(0f, 0.415f, -0.07f), Vector3.UnitY, new[] { V2(0f, 0.04f), V2(0.01f, 0.034f), V2(0.045f, 0.03f), V2(0.05f, 0.022f) }, 32);
            m.Current = Steel;
            var tip = P(0.012f, 0.527f, -0.077f);
            E.Tube(m, P(0f, 0.462f, -0.07f), tip, 0.007f, 12);
            var ld = Vector3.Normalize(tip - P(0f, 0.462f, -0.07f));
            m.Current = Black;
            E.Lathe(m, tip - ld * 0.004f, ld, new[] { V2(0f, 0.008f), V2(0.005f, 0.016f), V2(0.014f, 0.019f), V2(0.024f, 0.016f), V2(0.03f, 0.006f) }, 24);
            // Steering cross-shaft, its pedestals and levers.
            m.Current = Steel;
            E.Tube(m, P(-0.13f, 0.45f, 0.1f), P(0.13f, 0.45f, 0.1f), 0.011f, 16);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Cast;
                E.CastBox(m, P(s * 0.03f - 0.012f, 0.41f, 0.082f), P(s * 0.03f + 0.012f, 0.465f, 0.118f));
                m.Current = Steel;
                E.OBox(m, P(s * 0.12f, 0.48f, 0.1f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0.005f, 0.04f, 0.012f);
                T.Hex(m, P(s * 0.125f, 0.505f, 0.1f), new Vector3(s, 0f, 0f), 0.007f, 0.006f);
            }
            // Filler plug on the rear face, beside the cover.
            T.Boss(m, P(0.17f, 0.3f, HZ), Vector3.UnitZ, 0.012f);
            T.Hex(m, P(0.17f, 0.3f, HZ + 0.004f), Vector3.UnitZ, 0.016f, 0.012f);
        }
    }
}
