using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;
using T = ModuleOverhaul.Models.TurbineEngineModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The CVT: a boxy hydro-mechanical transmission across the hull, after the Type 10's (MHI MHMT900; reference
    /// design\reference\cvt_mhmt900.jpg, user 2026-12-28: "a boxy shape"). Assembled as vanilla's transverse
    /// transmission: sections stacked along x about the centre, an output cap each end, the input piece at the centre.
    ///  - Section (L wide): a square-cornered case, a bolted joint flange round it, a rib each side of the flange.
    ///  - Output cap, each end: the end plate, the wet brake's round housing with radial fins round its rim and a
    ///    ringed face, the output shaft's splined stub.
    ///  - Input, at the centre: the input box low on the front face with its bearing cover and flange; the hydrostatic
    ///    unit on the rear face (pump and motor covers side by side); valve blocks, solenoids and their lines on top.
    /// Every casting is cast aluminium (Bake.Transmission), sub ids as GearboxInlineModel.
    /// </summary>
    internal static class GearboxCvtModel
    {
        internal const float L = 0.085f;
        internal const float InputReach = 0.556f;
        private const float Y = 0.21f;            // output shaft height
        private const float HZ = 0.26f;           // the case's half length along the hull
        private const float Top = 0.43f;
        private const int Cast = 0, Steel = 1, Dark = 2, Polished = 8, Black = 9;

        private static Vector2 V2(float x, float y) => new(x, y);
        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        /// <summary>The case's section (z, y), grown by g: a box, its corners barely eased.</summary>
        private static Vector2[] Case(float g = 0f) =>
            E.Rounded(new[] { V2(-HZ - g, 0.01f - g), V2(HZ + g, 0.01f - g), V2(HZ + g, Top + g), V2(-HZ - g, Top + g) }, new[] { 0.018f + g, 0.018f + g, 0.018f + g, 0.018f + g }, 6);

        private static void CaseRun(Mesh m, float x0, float x1, bool capLo, bool capHi, float g = 0f) =>
            E.Prism(m, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, Case(g), -x1, -x0, 0f, 0f, capHi, capLo);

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
            // The joint flange at the middle, bolted through; a shallow rib each side of it.
            float c = x0 + L * 0.5f;
            CaseRun(m, c - 0.008f, c + 0.008f, true, true, 0.014f);
            foreach (var p in E.Along(Case(0.007f), 0.07f))
            {
                T.Bolt(m, P(c + 0.008f, p.Y, p.X), Vector3.UnitX, 0.0042f);
                T.Hex(m, P(c - 0.008f, p.Y, p.X), -Vector3.UnitX, 0.0065f, 0.005f);
            }
            foreach (float f in new[] { 0.14f, 0.86f })
                CaseRun(m, x0 + L * f - 0.004f, x0 + L * f + 0.004f, true, true, 0.005f);
        }

        private static void Output(Mesh m, float x, float s)
        {
            var ax = new Vector3(s, 0f, 0f);
            m.Current = Cast;
            float a1 = x + s * 0.018f, a2 = x + s * 0.04f;
            CaseRun(m, MathF.Min(x, a1), MathF.Max(x, a1), false, false);
            CaseRun(m, MathF.Min(a1, a2), MathF.Max(a1, a2), true, true, 0.014f);
            foreach (var p in E.Along(Case(0.006f), 0.058f)) T.Bolt(m, P(a1, p.Y, p.X), -ax, 0.005f);
            foreach (var p in E.Along(Case(-0.03f), 0.09f)) T.Bolt(m, P(a2, p.Y, p.X), ax, 0.0045f);
            var o = P(a2, Y, 0f);
            // The brake housing: a short drum, its rim flange bolted to the plate.
            E.Lathe(m, o, ax, new[] { V2(0f, 0.2f), V2(0.012f, 0.2f), V2(0.014f, 0.19f), V2(0.02f, 0.176f), V2(0.1f, 0.17f), V2(0.108f, 0.162f), V2(0.11f, 0.15f) }, 80);
            T.BoltCircle(m, o + ax * 0.012f, ax, 0.19f, 20, 0.0042f);
            // Radial fins round the rim.
            for (int i = 0; i < 56; i++)
            {
                float t = i * MathF.PI * 2f / 56f;
                var d = new Vector3(0f, MathF.Cos(t), MathF.Sin(t));
                E.OBox(m, o + ax * 0.062f + d * 0.176f, ax, d, Vector3.Cross(ax, d), 0.04f, 0.007f, 0.0022f);
            }
            // The ringed face, hub and the output's splined stub.
            var face = new System.Collections.Generic.List<Vector2> { V2(0.108f, 0.152f) };
            for (int i = 0; i < 5; i++)
            {
                float r = 0.146f - i * 0.016f;
                face.Add(V2(0.112f, r)); face.Add(V2(0.112f, r - 0.007f)); face.Add(V2(0.108f, r - 0.009f)); face.Add(V2(0.108f, r - 0.014f));
            }
            face.Add(V2(0.112f, 0.064f)); face.Add(V2(0.13f, 0.06f)); face.Add(V2(0.134f, 0.05f)); face.Add(V2(0.136f, 0.036f));
            E.Lathe(m, o, ax, face.ToArray(), 72);
            T.BoltCircle(m, o + ax * 0.13f, ax, 0.053f, 8, 0.0036f);
            m.Current = Polished;
            E.Lathe(m, o, ax, new[] { V2(0.134f, 0.038f), V2(0.138f, 0.034f), V2(0.165f, 0.034f), V2(0.168f, 0.03f), V2(0.168f, 0.014f) }, 40);
            m.Current = Steel;
            for (int i = 0; i < 24; i++)
            {
                float t = i * MathF.PI * 2f / 24f;
                var d = new Vector3(0f, MathF.Cos(t), MathF.Sin(t));
                E.OBox(m, o + ax * 0.152f + d * 0.0345f, ax, d, Vector3.Cross(ax, d), 0.012f, 0.0018f, 0.0022f);
            }
            m.Current = Dark;
            E.Tube(m, o + ax * 0.1675f, o + ax * 0.1685f, 0.014f, 20);
        }

        private static void Input(Mesh m)
        {
            // ---- Front: the input box, low on the face, its bolted cover, bearing nose and flange.
            m.Current = Cast;
            E.CastBox(m, P(-0.125f, 0.03f, -HZ - 0.15f), P(0.125f, 0.33f, -HZ + 0.01f));
            E.Box(m, P(-0.135f, 0.02f, -HZ - 0.164f), P(0.135f, 0.34f, -HZ - 0.15f), 0);
            foreach (float sx in new[] { -1f, 1f })
                for (int i = 0; i < 5; i++) T.Bolt(m, P(sx * 0.126f, 0.04f + i * 0.07f, -HZ - 0.164f), -Vector3.UnitZ, 0.0048f);
            foreach (float yy in new[] { 0.029f, 0.331f })
                for (int i = -1; i <= 1; i++) T.Bolt(m, P(i * 0.07f, yy, -HZ - 0.164f), -Vector3.UnitZ, 0.0048f);
            var a = P(0f, Y - 0.03f, -InputReach);
            float reach = InputReach - HZ - 0.164f;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.03f, 0.05f), V2(0.034f, 0.07f), V2(reach - 0.05f, 0.075f), V2(reach - 0.04f, 0.1f), V2(reach - 0.012f, 0.104f), V2(reach - 0.012f, 0.118f), V2(reach + 0.004f, 0.118f) }, 56);
            T.BoltCircle(m, a + Vector3.UnitZ * (reach - 0.012f), -Vector3.UnitZ, 0.111f, 10, 0.0042f);
            m.Current = Polished;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0f, 0.032f), V2(0.004f, 0.052f), V2(0.016f, 0.052f), V2(0.02f, 0.038f), V2(0.032f, 0.038f) }, 40);
            m.Current = Dark;
            E.Tube(m, a - Vector3.UnitZ * 0.001f, a + Vector3.UnitZ * 0.001f, 0.02f, 24);
            T.BoltCircle(m, a, -Vector3.UnitZ, 0.043f, 6, 0.004f);
            // A small cover beside the nose and the data plate above it.
            T.Pad(m, P(-0.085f, 0.275f, -HZ - 0.164f), -Vector3.UnitZ, 0.03f, 6);
            T.DataPlate(m, P(0.07f, 0.285f, -HZ - 0.1645f), -Vector3.UnitZ, Vector3.UnitX, 0.07f, 0.04f);

            // ---- Rear: the hydrostatic unit, pump and motor covers side by side, its charge filter below.
            m.Current = Cast;
            E.CastBox(m, P(-0.13f, 0.09f, HZ - 0.01f), P(0.13f, 0.36f, HZ + 0.1f));
            foreach (float sx in new[] { -1f, 1f })
            {
                var c = P(sx * 0.063f, 0.235f, HZ + 0.1f);
                m.Current = Cast;
                E.Lathe(m, c, Vector3.UnitZ, new[] { V2(-0.002f, 0.058f), V2(0.01f, 0.058f), V2(0.012f, 0.05f), V2(0.03f, 0.046f), V2(0.034f, 0.03f), V2(0.036f, 0.012f) }, 48);
                T.BoltCircle(m, c + Vector3.UnitZ * 0.01f, Vector3.UnitZ, 0.054f, 8, 0.0036f);
                T.Hex(m, c + Vector3.UnitZ * 0.036f, Vector3.UnitZ, 0.011f, 0.008f);
            }
            m.Current = Black;
            E.Lathe(m, P(0f, 0.13f, HZ + 0.1f), Vector3.UnitZ, new[] { V2(-0.002f, 0.026f), V2(0.05f, 0.026f), V2(0.056f, 0.02f), V2(0.058f, 0.008f) }, 32);
            T.Hex(m, P(0f, 0.13f, HZ + 0.158f), Vector3.UnitZ, 0.01f, 0.008f);
            // Drain plug low on the rear face.
            T.Boss(m, P(0.19f, 0.05f, HZ), Vector3.UnitZ, 0.01f);
            T.Hex(m, P(0.19f, 0.05f, HZ + 0.004f), Vector3.UnitZ, 0.013f, 0.01f);

            // ---- Top: the valve body, two smaller blocks, solenoids, the breather, and the lines between them.
            m.Current = Cast;
            E.CastBox(m, P(-0.11f, Top - 0.005f, -0.17f), P(0.03f, Top + 0.055f, 0.04f));           // main valve body
            E.Box(m, P(-0.115f, Top + 0.055f, -0.175f), P(0.035f, Top + 0.065f, 0.045f), 0);         // its cover plate
            for (int i = 0; i < 4; i++)
                foreach (float sx in new[] { -0.105f, 0.025f }) T.Bolt(m, P(sx, Top + 0.065f, -0.16f + i * 0.063f), Vector3.UnitY, 0.004f);
            m.Current = Cast;
            E.CastBox(m, P(0.055f, Top - 0.005f, -0.15f), P(0.125f, Top + 0.04f, -0.06f));            // shift block
            E.CastBox(m, P(-0.1f, Top - 0.005f, 0.09f), P(0.0f, Top + 0.045f, 0.2f));                 // steering block
            foreach (var (p, d) in new[] { (P(0.055f, Top + 0.02f, -0.13f), -Vector3.UnitX), (P(0.055f, Top + 0.02f, -0.08f), -Vector3.UnitX) })
                T.Hex(m, p, d, 0.009f, 0.007f);
            // Solenoids: black cans off the valve body's front and the steering block's rear, each with its connector.
            foreach (var (p, d) in new[] { (P(-0.08f, Top + 0.028f, -0.17f), -Vector3.UnitZ), (P(-0.03f, Top + 0.028f, -0.17f), -Vector3.UnitZ),
                                           (P(-0.075f, Top + 0.022f, 0.2f), Vector3.UnitZ), (P(-0.025f, Top + 0.022f, 0.2f), Vector3.UnitZ) })
            {
                m.Current = Black;
                E.Lathe(m, p, d, new[] { V2(0f, 0.016f), V2(0.04f, 0.016f), V2(0.044f, 0.012f), V2(0.046f, 0.006f) }, 24);
                m.Current = Steel;
                E.Tube(m, p + d * 0.046f, p + d * 0.05f, 0.005f, 6);
            }
            // The breather: a short stack with a domed cap.
            m.Current = Cast;
            E.Lathe(m, P(0.09f, Top, 0.14f), Vector3.UnitY, new[] { V2(0f, 0.016f), V2(0.004f, 0.012f), V2(0.03f, 0.012f), V2(0.032f, 0.02f), V2(0.044f, 0.02f), V2(0.05f, 0.012f), V2(0.052f, 0.004f) }, 28);
            // Lines: valve body to steering block, valve body to shift block, shift block down to the hydrostatic unit.
            T.Boss(m, P(-0.04f, Top + 0.03f, 0.04f), Vector3.UnitZ, 0.005f);
            T.Boss(m, P(-0.04f, Top + 0.03f, 0.09f), -Vector3.UnitZ, 0.005f);
            T.Line(m, 0.005f, P(-0.04f, Top + 0.03f, 0.044f), P(-0.04f, Top + 0.03f, 0.086f));
            T.Boss(m, P(0.03f, Top + 0.022f, -0.1f), Vector3.UnitX, 0.005f);
            T.Boss(m, P(0.055f, Top + 0.022f, -0.1f), -Vector3.UnitX, 0.005f);
            T.Line(m, 0.005f, P(0.034f, Top + 0.022f, -0.1f), P(0.051f, Top + 0.022f, -0.1f));
            T.Boss(m, P(0.1f, Top + 0.02f, -0.06f), Vector3.UnitZ, 0.006f);
            T.Boss(m, P(0.1f, 0.36f, HZ + 0.05f), Vector3.UnitY, 0.006f);
            T.Line(m, 0.006f, P(0.1f, Top + 0.02f, -0.056f), P(0.1f, Top + 0.02f, 0.06f), P(0.115f, Top + 0.02f, HZ + 0.05f), P(0.1f, 0.364f, HZ + 0.05f));
            T.Clamp(m, P(0.1f, Top + 0.02f, 0f), Vector3.UnitZ, 0.006f);
            // Lifting eyes at two corners of the top.
            foreach (var p in new[] { P(-0.1f, Top, 0.23f), P(0.1f, Top, -0.23f) }) T.Eye(m, p, Vector3.UnitX);
        }
    }
}
