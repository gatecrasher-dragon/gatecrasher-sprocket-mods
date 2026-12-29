using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using E = ModuleOverhaul.Models.EngineKit;
using T = ModuleOverhaul.Models.TurbineEngineModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Our own models for the two vanilla transmissions, laid out after vanilla's meshes (user, 2026-12-28: "use their
    /// models as a guide - these transmissions have no basis in reality") and dressed with the details of our other
    /// transmissions (bolted webs, cover strips, flanges, breather, lifting eyes) so the set reads as one family.
    ///  - Longitudinal (twin transmission, one per track): a round drum along z. Input cap: bell plate and domed front
    ///    cover, a drop case down to the low input shaft (vanilla input point 0, 0.164, -0.4). Round gear sections.
    ///    Output cap: bolted end plate, the output housing above the drum's axis (vanilla output height 0.351).
    ///  - Transverse (clutch-braking): a round-ended case across the hull, hugging its two shafts. Gear sections along x; each end a
    ///    plate (no end case: it only added width) with the output housing (y 0.2, z 0.094) and the countershaft's cap beside it; the input cone forward
    ///    from the centre (vanilla input point 0, 0.2, -0.556).
    /// Every casting is cast aluminium (Bake.Transmission), sub ids as GearboxInlineModel.
    /// </summary>
    internal static class GearboxVanillaModel
    {
        internal const float L = 0.085f;
        private const int Cast = 0, Steel = 1, Dark = 2, Polished = 8, Black = 9;
        private static Vector2 V2(float x, float y) => new(x, y);
        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        // ---- shared details -------------------------------------------------------------------------------------
        /// <summary>The input: polished companion flange at a, bearing nose behind it, running along d.</summary>
        private static void InputFlange(Mesh m, Vector3 a, Vector3 d)
        {
            m.Current = Polished;
            E.Lathe(m, a, d, new[] { V2(0f, 0.035f), V2(0.004f, 0.055f), V2(0.016f, 0.055f), V2(0.02f, 0.04f), V2(0.03f, 0.04f) }, 40);
            m.Current = Dark;
            E.Tube(m, a - d * 0.001f, a + d * 0.001f, 0.022f, 24);
            T.BoltCircle(m, a, -d, 0.045f, 6, 0.004f);
            m.Current = Cast;
            E.Lathe(m, a, d, new[] { V2(0.024f, 0.06f), V2(0.028f, 0.088f), V2(0.07f, 0.092f) }, 48);
            T.BoltCircle(m, a + d * 0.028f, -d, 0.074f, 8, 0.004f);
        }

        /// <summary>An output: bearing housing from the face at o along d, the polished flange at its end (len out).</summary>
        private static void OutputFlange(Mesh m, Vector3 o, Vector3 d, float len)
        {
            m.Current = Cast;
            E.Lathe(m, o, d, new[] { V2(-0.002f, 0.095f), V2(0.012f, 0.095f), V2(0.016f, 0.08f), V2(len - 0.03f, 0.074f), V2(len - 0.024f, 0.062f) }, 56);
            T.BoltCircle(m, o + d * 0.012f, d, 0.087f, 10, 0.0038f);
            m.Current = Polished;
            E.Lathe(m, o, d, new[] { V2(len - 0.026f, 0.034f), V2(len - 0.02f, 0.056f), V2(len - 0.004f, 0.056f), V2(len, 0.04f) }, 40);
            m.Current = Dark;
            E.Tube(m, o + d * (len - 0.0005f), o + d * (len + 0.0005f), 0.022f, 24);
            T.BoltCircle(m, o + d * (len - 0.004f), d, 0.046f, 6, 0.0038f);
        }

        private static void Breather(Mesh m, Vector3 at)
        {
            m.Current = Cast;
            E.Lathe(m, at, Vector3.UnitY, new[] { V2(-0.004f, 0.014f), V2(0.004f, 0.01f), V2(0.026f, 0.01f), V2(0.028f, 0.018f), V2(0.038f, 0.018f), V2(0.044f, 0.011f), V2(0.046f, 0.004f) }, 28);
        }

        private static void Selector(Mesh m, Vector3 at)
        {
            m.Current = Cast;
            E.Lathe(m, at, Vector3.UnitY, new[] { V2(-0.004f, 0.04f), V2(0.01f, 0.034f), V2(0.045f, 0.03f), V2(0.05f, 0.022f) }, 32);
            m.Current = Steel;
            var foot = at + Vector3.UnitY * 0.047f; var tip = foot + new Vector3(0.012f, 0.065f, -0.007f);
            E.Tube(m, foot, tip, 0.007f, 12);
            var d = Vector3.Normalize(tip - foot);
            m.Current = Black;
            E.Lathe(m, tip - d * 0.004f, d, new[] { V2(0f, 0.008f), V2(0.005f, 0.016f), V2(0.014f, 0.019f), V2(0.024f, 0.016f), V2(0.03f, 0.006f) }, 24);
        }

        private static void Plug(Mesh m, Vector3 at, Vector3 n, float r = 0.012f)
        {
            T.Boss(m, at, n, r * 0.75f);
            T.Hex(m, at + n * 0.004f, n, r, r * 0.75f);
        }

        // ---- longitudinal ---------------------------------------------------------------------------------------
        private const float YA = 0.3f, R = 0.2f;      // the drum's axis height and radius

        internal static Mesh AssembleLongitudinal(int gears)
        {
            var m = new Mesh();
            m.Mark(0); LonInput(m);
            for (int i = 0; i < gears; i++) { m.Mark(1); LonSection(m, i * L); }
            m.Mark(2); LonOutput(m, gears * L);
            return m;
        }

        private static void LonSection(Mesh m, float z0)
        {
            m.Current = Cast;
            float h = L * 0.5f;
            E.Lathe(m, P(0f, YA, z0), Vector3.UnitZ, new[] { V2(0f, R), V2(h - 0.009f, R), V2(h - 0.007f, R + 0.014f), V2(h + 0.007f, R + 0.014f), V2(h + 0.009f, R), V2(L, R) }, 80);
            for (int i = 0; i < 22; i++)
            {
                float t = (i + 0.5f) * MathF.PI * 2f / 22f;
                var p = P(MathF.Cos(t) * (R + 0.007f), YA + MathF.Sin(t) * (R + 0.007f), z0 + h);
                T.Bolt(m, p - Vector3.UnitZ * 0.007f, -Vector3.UnitZ, 0.0036f);
                T.Hex(m, p + Vector3.UnitZ * 0.007f, Vector3.UnitZ, 0.0055f, 0.0045f);
            }
            // Top cover strip, bolted.
            m.Current = Cast;
            E.Box(m, P(-0.075f, YA + 0.18f, z0), P(0.075f, YA + R + 0.006f, z0 + L), 48);
            foreach (float s in new[] { -1f, 1f })
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(s * 0.062f, YA + R + 0.006f, z0 + L * f), Vector3.UnitY, 0.0045f);
        }

        private static void LonInput(Mesh m)
        {
            // Domed front cover, the bell plate, the drum's first length.
            m.Current = Cast;
            var o = P(0f, YA, -0.262f);
            E.Lathe(m, o, Vector3.UnitZ, new[] { V2(0f, 0.05f), V2(0.004f, 0.09f), V2(0.03f, 0.15f), V2(0.056f, 0.17f), V2(0.062f, 0.172f), V2(0.062f, 0.262f), V2(0.065f, 0.268f),
                                                 V2(0.079f, 0.268f), V2(0.082f, 0.262f), V2(0.082f, R + 0.012f), V2(0.1f, R), V2(0.262f, R) }, 80);
            T.BoltCircle(m, o + Vector3.UnitZ * 0.062f, -Vector3.UnitZ, 0.25f, 18, 0.005f);
            T.BoltCircle(m, o + Vector3.UnitZ * 0.059f, -Vector3.UnitZ, 0.185f, 14, 0.0042f);
            T.Pad(m, o, -Vector3.UnitZ, 0.052f, 6);
            T.Hex(m, o - Vector3.UnitZ * 0.008f, -Vector3.UnitZ, 0.014f, 0.01f);
            m.Current = Cast;
            // The drop case down to the input shaft, its bolted front cover, the input.
            m.Current = Cast;
            E.CastBox(m, P(-0.1f, 0.07f, -0.335f), P(0.1f, 0.3f, -0.19f));
            E.Box(m, P(-0.106f, 0.064f, -0.345f), P(0.106f, 0.306f, -0.335f), 0);
            foreach (float sx in new[] { -1f, 1f })
                for (int i = 0; i < 4; i++) T.Bolt(m, P(sx * 0.097f, 0.08f + i * 0.07f, -0.345f), -Vector3.UnitZ, 0.0045f);
            foreach (float yy in new[] { 0.073f, 0.297f }) T.Bolt(m, P(0f, yy, -0.345f), -Vector3.UnitZ, 0.0045f);
            InputFlange(m, P(0f, 0.164f, -0.401f), Vector3.UnitZ);
            T.DataPlate(m, P(0.1f, 0.2f, -0.262f), Vector3.UnitX, -Vector3.UnitZ, 0.06f, 0.035f);
            Plug(m, P(-0.1f, 0.24f, -0.262f), -Vector3.UnitX);
            Plug(m, P(-0.1f, 0.12f, -0.262f), -Vector3.UnitX, 0.009f);
            // Selector, breather, lifting eye on the drum.
            Selector(m, P(0f, YA + R, -0.1f));
            Breather(m, P(-0.075f, YA + MathF.Sqrt(R * R - 0.075f * 0.075f), -0.1f));
            T.Eye(m, P(0f, YA + R, -0.03f), Vector3.UnitX);
        }

        private static void LonOutput(Mesh m, float z0)
        {
            m.Current = Cast;
            var o = P(0f, YA, z0);
            E.Lathe(m, o, Vector3.UnitZ, new[] { V2(0f, R), V2(0.02f, R), V2(0.03f, R + 0.012f), V2(0.03f, 0.264f), V2(0.033f, 0.27f), V2(0.047f, 0.27f), V2(0.05f, 0.264f), V2(0.05f, 0.2f),
                                                 V2(0.06f, 0.175f), V2(0.072f, 0.165f), V2(0.078f, 0.12f), V2(0.08f, 0.02f) }, 80);
            for (int i = 0; i < 18; i++)
            {
                float t = (i + 0.5f) * MathF.PI * 2f / 18f;
                var p = P(MathF.Cos(t) * 0.25f, YA + MathF.Sin(t) * 0.25f, z0);
                T.Bolt(m, p + Vector3.UnitZ * 0.03f, -Vector3.UnitZ, 0.005f);
                T.Hex(m, p + Vector3.UnitZ * 0.05f, Vector3.UnitZ, 0.0075f, 0.006f);
            }
            // The output above the axis; the mainshaft's end cap on the axis below it; a drain plug.
            OutputFlange(m, P(0f, 0.351f, z0 + 0.07f), Vector3.UnitZ, 0.0925f);
            T.Pad(m, P(-0.085f, 0.215f, z0 + 0.074f), Vector3.UnitZ, 0.04f, 6);
            T.Hex(m, P(-0.085f, 0.215f, z0 + 0.082f), Vector3.UnitZ, 0.014f, 0.01f);
            Plug(m, P(0.09f, 0.19f, z0 + 0.072f), Vector3.UnitZ, 0.01f);
        }

        // ---- transverse -----------------------------------------------------------------------------------------
        private const float HZ = 0.285f, TY = 0.2f, Top = 0.4f;

        private static Vector2[] Box(float g = 0f) =>
            E.Rounded(new[] { V2(-HZ - g, 0.005f - g), V2(HZ + g, 0.005f - g), V2(HZ + g, Top + g), V2(-HZ - g, Top + g) }, new[] { 0.19f + g, 0.19f + g, 0.19f + g, 0.19f + g }, 20);   // round ends about the two shafts, both full size: large gears can sit on either shaft (user, 2026-12-28), so neither end may be smaller

        private static void BoxRun(Mesh m, float x0, float x1, bool capLo, bool capHi, float g = 0f) =>
            E.Prism(m, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, Box(g), -MathF.Max(x0, x1), -MathF.Min(x0, x1), 0f, 0f, x1 > x0 ? capHi : capLo, x1 > x0 ? capLo : capHi);

        internal static Mesh AssembleTransverse(int gears)
        {
            var m = new Mesh();
            float half = gears * L * 0.5f;
            for (int i = 0; i < gears; i++) { m.Mark(1); TraSection(m, -half + i * L); }
            m.Mark(2); TraOutput(m, -half, -1f);
            m.Mark(3); TraOutput(m, half, 1f);
            m.Mark(0); TraInput(m);
            return m;
        }

        private static void TraSection(Mesh m, float x0)
        {
            m.Current = Cast;
            float c = x0 + L * 0.5f;
            BoxRun(m, x0, x0 + L, false, false);
            BoxRun(m, c - 0.007f, c + 0.007f, true, true, 0.012f);
            foreach (var p in E.Along(Box(0.0055f), 0.058f))
            {
                T.Bolt(m, P(c + 0.007f, p.Y, p.X), Vector3.UnitX, 0.0036f);
                T.Hex(m, P(c - 0.007f, p.Y, p.X), -Vector3.UnitX, 0.0055f, 0.0045f);
            }
            m.Current = Cast;
            E.Box(m, P(x0, Top - 0.005f, -0.08f), P(x0 + L, Top + 0.007f, 0.08f), 3);
            foreach (float s in new[] { -1f, 1f })
                foreach (float f in new[] { 0.22f, 0.78f }) T.Bolt(m, P(x0 + L * f, Top + 0.007f, s * 0.066f), Vector3.UnitY, 0.0045f);
        }

        private static void TraOutput(Mesh m, float x, float s)
        {
            var ax = new Vector3(s, 0f, 0f);
            float a1 = x, a2 = x + s * 0.018f;   // the plate sits straight on the stack: an end case behind it only added width
            m.Current = Cast;
            BoxRun(m, a1, a2, true, true, 0.012f);                       // the end plate
            foreach (var p in E.Along(Box(0.002f), 0.06f))
            {
                T.Bolt(m, P(a2, p.Y, p.X), ax, 0.005f);
                T.Hex(m, P(a1, p.Y, p.X), -ax, 0.0075f, 0.006f);
            }
            OutputFlange(m, P(a2, TY, 0.094f), ax, 0.066f);
            // The countershaft's cap beside the output, a drain plug low between them.
            T.Pad(m, P(a2, TY, -0.1f), ax, 0.062f, 8);
            T.Hex(m, P(a2 + s * 0.008f, TY, -0.1f), ax, 0.03f, 0.014f);
            Plug(m, P(a2, 0.07f, -0.005f), ax, 0.011f);
        }

        private static void TraInput(Mesh m)
        {
            var a = P(0f, TY, -0.556f);
            InputFlange(m, a, Vector3.UnitZ);
            float reach = 0.556f - HZ;
            m.Current = Cast;
            E.Lathe(m, a, Vector3.UnitZ, new[] { V2(0.066f, 0.098f), V2(0.072f, 0.108f), V2(0.19f, 0.126f), V2(reach - 0.03f, 0.13f), V2(reach - 0.026f, 0.15f), V2(reach - 0.01f, 0.15f),
                                                 V2(reach - 0.006f, 0.138f), V2(reach + 0.075f, 0.138f) }, 72);
            T.BoltCircle(m, a + Vector3.UnitZ * (reach - 0.026f), -Vector3.UnitZ, 0.142f, 12, 0.0042f);
            T.DataPlate(m, P(0f, TY + 0.1215f, -0.556f + 0.15f), Vector3.Normalize(new Vector3(0f, 1f, -0.15f)), Vector3.UnitX, 0.06f, 0.035f);
            // Rear: the level plug on the round end.
            Plug(m, P(0f, 0.2f, HZ), Vector3.UnitZ, 0.014f);
            // Top: selector, breather, lifting eyes.
            Selector(m, P(0f, Top + 0.005f, -0.03f));
            Breather(m, P(-0.08f, Top + 0.005f, 0.04f));
        }
    }
}
