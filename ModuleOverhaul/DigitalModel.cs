using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using F = ModuleOverhaul.Models.FcsModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Digital FCS, two models (System.Numerics only: compiled into the plugin and into Prerender). Both are 1980s
    /// ballistic computers with their own sight: an off-white case with no base, hung from the turret roof on two
    /// I-section rails on its top; the sight's eyepiece and rubber headrest stand out of the front at mid height,
    /// offset to one side; louvres in both sides; connectors on the back whose cables run into a junction box on
    /// the back face.
    /// A: a digital display with five bezel buttons and two knobs over a drive-inhibit panel and two columns of
    /// keys; a monocular sight with a horseshoe browpad on the left.
    /// B: a taller cabinet: a binocular sight with a broad rubber hood on the right; a keypad of twenty keys, a
    /// small monitor with five buttons, a meter, a row of buttons and lamps, a lever and a latch.
    /// Part frame: origin at the bottom centre, y up, z forward (the front), metres. Subs as PanelKit.
    /// </summary>
    internal static class DigitalModel
    {
        internal enum Variant { A, B }

        internal static Mesh Build(Variant v) => F.Centred(v == Variant.A ? BuildA() : BuildB());

        private static readonly Dictionary<Variant, Vector3> sizes = new();

        /// <summary>The model's bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 Size(Variant v)
        {
            if (sizes.TryGetValue(v, out var s)) return s;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in Build(v).P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            sizes[v] = hi - lo;
            return hi - lo;
        }

        // ------------------------------------------------------------------ shared

        private static void Case(Mesh m, float x0, float x1, float y0, float y1, float z0, float z1, int louvres)
        {
            Box(m, Body, x0, y0, z0, x1, y1, z1);
            // Front frame: a raised lip round the front edge.
            const float lip = 0.008f, rise = 0.003f;
            Box(m, Body, x0, y0, z1, x1, y0 + lip, z1 + rise);
            Box(m, Body, x0, y1 - lip, z1, x1, y1, z1 + rise);
            Box(m, Body, x0, y0 + lip, z1, x0 + lip, y1 - lip, z1 + rise);
            Box(m, Body, x1 - lip, y0 + lip, z1, x1, y1 - lip, z1 + rise);
            for (int i = 0; i < 3; i++)
            {
                float y = y0 + lip * 0.5f + i * (y1 - y0 - lip) * 0.5f;
                Screw(m, x0 + lip * 0.5f, y, z1 + rise, 0.0022f);
                Screw(m, x1 - lip * 0.5f, y, z1 + rise, 0.0022f);
            }
            // Side louvres, open at the bottom.
            m.Current = Body;
            float yc = (y0 + y1) * 0.5f;
            foreach (float sx in new[] { -1f, 1f })
                for (int i = 0; i < louvres; i++)
                {
                    float y = yc + 0.07f - i * 0.026f;
                    F.Louvre(m, P(sx > 0 ? x1 : x0, y, (z0 + z1) * 0.5f), Vector3.UnitZ, -Vector3.UnitY, new Vector3(sx, 0f, 0f), (z1 - z0) * 0.45f, 0.014f, 0.0055f);
                }
            CeilingRails(m, y1, z0 + 0.015f, z1 - 0.015f, x0 * 0.62f, x1 * 0.62f);
        }

        /// <summary>A monocular eyepiece at (ex, ey) out of the face f, with a horseshoe browpad open at the bottom.</summary>
        private static void Monocular(Mesh m, float ex, float ey, float f)
        {
            // Mount block.
            Box(m, Dark, ex - 0.065f, ey - 0.06f, f, ex + 0.065f, ey + 0.075f, f + 0.022f);
            Corners(m, ex - 0.065f, ey - 0.06f, ex + 0.065f, ey + 0.075f, f + 0.022f, 0.007f);
            float z = f + 0.022f;
            m.Current = Dark;
            B.Tube(m, P(ex, ey, z), P(ex, ey, z + 0.04f), 0.042f, 40);
            // Dioptre ring: knurled, white scale.
            m.Current = Black;
            F.Knurl(m, P(ex, ey, z + 0.04f), z + 0.056f, 0.045f, 0.045f, 30);
            Box(m, White, ex - 0.0015f, ey + 0.043f, z + 0.03f, ex + 0.0015f, ey + 0.0435f, z + 0.039f);
            m.Current = Dark;
            B.Tube(m, P(ex, ey, z + 0.056f), P(ex, ey, z + 0.07f), 0.036f, 40);
            // Rubber eyecup and the lens deep in it.
            m.Current = Rubber;
            B.Tube(m, P(ex, ey, z + 0.07f), P(ex, ey, z + 0.09f), 0.031f, 32, 0.034f);
            m.Current = Glass;
            B.Tube(m, P(ex, ey, z + 0.09f), P(ex, ey, z + 0.0905f), 0.02f, 32);
            m.Current = Black;
            B.Tube(m, P(ex, ey, z + 0.0905f), P(ex, ey, z + 0.0906f), 0.026f, 32, 0.026f);
            // Browpad: a thick rubber horseshoe round the eyecup, on two arms from the mount block.
            float pz = z + 0.1f, w = 0.072f;
            m.Current = Rubber;
            var path = B.Rounded(new List<Vector3> { P(ex - w, ey - 0.075f, pz), P(ex - w, ey + 0.07f, pz), P(ex + w, ey + 0.07f, pz), P(ex + w, ey - 0.075f, pz) });
            B.Sweep(m, path, 0.021f, 20);
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Rubber;
                B.Tube(m, P(ex + s * w, ey - 0.075f, pz), P(ex + s * w, ey - 0.076f, pz), 0.021f, 20);
                m.Current = Steel;
                B.Tube(m, P(ex + s * 0.05f, ey + 0.068f, f + 0.022f), P(ex + s * (w - 0.004f), ey + 0.068f, pz - 0.012f), 0.0065f, 12);
            }
        }

        /// <summary>A binocular pair at (ex, ey) out of the face f, under a broad rubber hood.</summary>
        private static void Binocular(Mesh m, float ex, float ey, float f)
        {
            Box(m, Dark, ex - 0.09f, ey - 0.06f, f, ex + 0.09f, ey + 0.06f, f + 0.05f);
            Corners(m, ex - 0.09f, ey - 0.06f, ex + 0.09f, ey + 0.06f, f + 0.05f, 0.007f);
            float z = f + 0.05f;
            foreach (float s in new[] { -1f, 1f })
            {
                float x = ex + s * 0.034f;
                m.Current = Dark;
                B.Tube(m, P(x, ey, z), P(x, ey, z + 0.018f), 0.024f, 32);
                m.Current = Black;
                F.Knurl(m, P(x, ey, z + 0.018f), z + 0.03f, 0.026f, 0.026f, 20);
                m.Current = Rubber;
                B.Tube(m, P(x, ey, z + 0.03f), P(x, ey, z + 0.048f), 0.022f, 28, 0.025f);
                m.Current = Glass;
                B.Tube(m, P(x, ey, z + 0.048f), P(x, ey, z + 0.0485f), 0.014f, 28);
            }
            // Hood: a rubber roof from the housing out over the eyecups, rolled into a thick pad at its edge.
            float hz = z + 0.058f, w = 0.1f, top = ey + 0.062f;
            Box(m, Rubber, ex - w, top - 0.02f, f + 0.03f, ex + w, top, hz);
            foreach (float s in new[] { -1f, 1f })
                Box(m, Rubber, ex + s * w - 0.012f, ey - 0.03f, f + 0.03f, ex + s * w + 0.012f, top, hz - 0.01f);
            m.Current = Rubber;
            var path = B.Rounded(new List<Vector3> { P(ex - w, ey - 0.045f, hz), P(ex - w, top, hz), P(ex + w, top, hz), P(ex + w, ey - 0.045f, hz) });
            B.Sweep(m, path, 0.019f, 20);
            foreach (float s in new[] { -1f, 1f })
                B.Tube(m, P(ex + s * w, ey - 0.045f, hz), P(ex + s * w, ey - 0.046f, hz), 0.019f, 20);
        }

        // ------------------------------------------------------------------ A

        private static Mesh BuildA()
        {
            var m = new Mesh();
            const float X0 = -0.26f, X1 = 0.26f, Y0 = 0f, Y1 = 0.46f, Z0 = -0.14f, Z1 = 0.12f;
            Case(m, X0, X1, Y0, Y1, Z0, Z1, 6);
            float f = Z1;

            // Sight, left, at mid height.
            Monocular(m, -0.135f, 0.215f, f);

            // Display unit, upper right: a housing with a button strip, the screen and two knobs.
            {
                float x0 = -0.01f, x1 = 0.245f, y0 = 0.255f, y1 = 0.445f, d = 0.03f;
                Box(m, Body, x0, y0, f, x1, y1, f + d);
                Corners(m, x0, y0, x1, y1, f + d, 0.006f);
                float z = f + d;
                Box(m, Black, x0 + 0.012f, y0 + 0.012f, z, x0 + 0.048f, y1 - 0.012f, z + 0.001f);
                for (int i = 0; i < 5; i++)
                {
                    float y = y1 - 0.03f - i * 0.0325f;
                    RoundButton(m, x0 + 0.034f, y, z + 0.001f, 0.0085f, Black);
                    Rect(m, White, x0 + 0.015f, y - 0.002f, x0 + 0.022f, y + 0.002f, z + 0.0012f);
                }
                Display(m, x0 + 0.055f, y0 + 0.016f, x1 - 0.05f, y1 - 0.016f, z);
                Box(m, Black, x1 - 0.042f, y1 - 0.058f, z, x1 - 0.008f, y1 - 0.016f, z + 0.001f);
                Knob(m, x1 - 0.025f, y1 - 0.037f, z + 0.001f, 0.009f);
                Box(m, Black, x1 - 0.042f, y0 + 0.016f, z, x1 - 0.008f, y0 + 0.07f, z + 0.001f);
                Knob(m, x1 - 0.025f, y0 + 0.043f, z + 0.001f, 0.011f);
                Label(m, White, Black, x0 + 0.07f, y1 + 0.0f - 0.012f, x0 + 0.15f, y1 - 0.002f, z, 1);
            }

            // Drive-inhibit panel, lower middle: rocker, guarded toggle, two lamps, labels.
            {
                float x0 = -0.005f, x1 = 0.12f, y0 = 0.07f, y1 = 0.235f;
                Box(m, Light, x0, y0, f, x1, y1, f + 0.004f);
                Corners(m, x0, y0, x1, y1, f + 0.004f, 0.006f);
                float z = f + 0.004f;
                Label(m, Light, Black, x0 + 0.03f, y1 - 0.022f, x1 - 0.01f, y1 - 0.008f, z, 1);
                Rocker(m, x0 + 0.018f, y1 - 0.045f, z);
                GuardedToggle(m, x0 + 0.05f, y0 + 0.09f, z);
                Label(m, Light, Black, x0 + 0.035f, y0 + 0.055f, x0 + 0.07f, y0 + 0.062f, z, 0);
                Lamp(m, x1 - 0.025f, y1 - 0.055f, z, Amber);
                Label(m, Light, Black, x1 - 0.04f, y1 - 0.08f, x1 - 0.01f, y1 - 0.072f, z, 0);
                Lamp(m, x1 - 0.025f, y0 + 0.045f, z, Red);
                Label(m, Light, Black, x1 - 0.04f, y0 + 0.02f, x1 - 0.01f, y0 + 0.028f, z, 0);
            }

            // Keys, lower right: two columns of six in an olive bezel with yellow legends and group brackets.
            {
                float x0 = 0.135f, x1 = 0.245f, y0 = 0.03f, y1 = 0.24f;
                Box(m, Olive, x0, y0, f, x1, y1, f + 0.01f);
                Corners(m, x0, y0, x1, y1, f + 0.01f, 0.005f, 0.002f);
                float z = f + 0.01f;
                for (int c = 0; c < 2; c++)
                    for (int r = 0; r < 6; r++)
                    {
                        float x = x0 + 0.032f + c * 0.05f, y = y1 - 0.025f - r * 0.032f;
                        Key(m, x, y, z, 0.02f, Black, Yellow);
                        Rect(m, Yellow, x - 0.016f, y - 0.004f, x - 0.0145f, y + 0.012f, z + 0.0002f);
                    }
                Rect(m, Yellow, x0 + 0.006f, y0 + 0.02f, x0 + 0.0075f, y1 - 0.01f, z + 0.0002f);
            }

            // Lower left: a row of toggles with labels, a fuse pair; upper left: a sticker and a capped test socket.
            for (int i = 0; i < 4; i++)
            {
                float x = -0.235f + i * 0.04f;
                Toggle(m, x, 0.06f, f, i % 2 == 0);
                Label(m, White, Black, x - 0.012f, 0.028f, x + 0.012f, 0.038f, f, 1);
            }
            foreach (float x in new[] { -0.07f, -0.035f })
            {
                m.Current = Steel;
                B.Tube(m, P(x, 0.06f, f), P(x, 0.06f, f + 0.003f), 0.009f, 6);
                m.Current = Black;
                B.Tube(m, P(x, 0.06f, f + 0.003f), P(x, 0.06f, f + 0.016f), 0.0072f, 18);
            }
            Label(m, White, Black, -0.235f, 0.385f, -0.13f, 0.425f, f, 2);
            CappedSocket(m, -0.07f, 0.405f, f, 0.012f);

            BackJunction(m, Z0, -0.2f, 0.2f, 0.06f, 0.15f, new[] { -0.15f, -0.05f, 0.05f, 0.15f }, new[] { 0.36f, 0.33f, 0.33f, 0.36f });
            return m;
        }

        // ------------------------------------------------------------------ B

        private static Mesh BuildB()
        {
            var m = new Mesh();
            const float X0 = -0.2f, X1 = 0.2f, Y0 = 0f, Y1 = 0.52f, Z0 = -0.15f, Z1 = 0.13f;
            Case(m, X0, X1, Y0, Y1, Z0, Z1, 7);
            float f = Z1;

            // Binocular sight, right, at mid height.
            Binocular(m, 0.075f, 0.255f, f);

            // Upper left: a meter in its own box; upper right: a lever in a slotted plate.
            {
                float x0 = -0.18f, x1 = -0.07f, y0 = 0.4f, y1 = 0.49f;
                Box(m, Body, x0, y0, f, x1, y1, f + 0.035f);
                float z = f + 0.035f;
                Box(m, Dark, x0 + 0.008f, y0 + 0.008f, z, x1 - 0.008f, y1 - 0.008f, z + 0.001f);
                Rect(m, White, x0 + 0.012f, y0 + 0.02f, x1 - 0.012f, y1 - 0.012f, z + 0.0012f);
                m.Current = Black;
                for (int i = 0; i <= 10; i++)
                {
                    float a = MathF.PI * (0.8f - 0.6f * i / 10f);
                    var c = new Vector2((x0 + x1) * 0.5f, y0 + 0.016f);
                    var dd = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    F.Flat(m, c + dd * 0.05f, c + dd * (i % 5 == 0 ? 0.06f : 0.056f), 0.0012f, z + 0.0014f);
                }
                m.Current = Red;
                F.Flat(m, new Vector2((x0 + x1) * 0.5f, y0 + 0.016f), new Vector2((x0 + x1) * 0.5f + 0.02f, y0 + 0.07f), 0.0012f, z + 0.0016f);
                Box(m, Light, x0 + 0.012f, y0 + 0.012f, z + 0.0012f, x1 - 0.012f, y0 + 0.02f, z + 0.0016f);
            }
            {
                float x = 0.06f, y = 0.44f;
                Box(m, Light, x - 0.02f, y - 0.05f, f, x + 0.02f, y + 0.04f, f + 0.004f);
                Corners(m, x - 0.02f, y - 0.05f, x + 0.02f, y + 0.04f, f + 0.004f, 0.005f);
                Box(m, Black, x - 0.004f, y - 0.035f, f + 0.004f, x + 0.004f, y + 0.025f, f + 0.0045f);
                m.Current = Steel;
                B.Tube(m, P(x, y + 0.015f, f + 0.004f), P(x, y + 0.03f, f + 0.045f), 0.0045f, 12);
                m.Current = Black;
                B.Tube(m, P(x, y + 0.03f, f + 0.045f), P(x, y + 0.034f, f + 0.06f), 0.009f, 18, 0.008f);
            }

            // Left of the sight: three rows of buttons and lamps with labels.
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    float x = -0.165f + c * 0.04f, y = 0.345f - r * 0.05f;
                    if (r == 0) Lamp(m, x, y, f, c == 0 ? Red : c == 1 ? Amber : Green);
                    else RoundButton(m, x, y, f, 0.0085f, c == 2 && r == 2 ? Red : Black);
                    Label(m, White, Black, x - 0.014f, y - 0.026f, x + 0.014f, y - 0.017f, f, 1);
                }

            // Keypad, lower left: four rows of five keys in a raised box, angled up a little.
            {
                var kp = new Mesh();
                float w = 0.16f, h = 0.13f;
                Box(kp, Body, -w * 0.5f, 0f, 0f, w * 0.5f, h, 0.03f);
                Corners(kp, -w * 0.5f, 0f, w * 0.5f, h, 0.03f, 0.006f);
                for (int r = 0; r < 4; r++)
                    for (int c = 0; c < 5; c++)
                        Key(kp, -w * 0.5f + 0.022f + c * 0.029f, h - 0.024f - r * 0.027f, 0.03f, 0.019f, c < 3 && r < 3 ? Olive : Dark, White);
                // A wedge behind it, so it leans back from the face.
                PrismX(kp, Body, new[] { new Vector2(0f, 0f), new Vector2(0f, h), new Vector2(-0.03f, h) }, -w * 0.5f, w * 0.5f);
                AppendTurned(m, kp, Matrix4x4.CreateRotationX(-0.22f), P(-0.1f, 0.045f, f + 0.03f));
                Box(m, Body, -0.18f, 0.04f, f, -0.02f, 0.052f, f + 0.034f);
            }

            // Monitor, lower right: a dark bezel, screen, five buttons along the bottom.
            {
                float x0 = 0.0f, x1 = 0.185f, y0 = 0.035f, y1 = 0.175f, d = 0.04f;
                Box(m, Dark, x0, y0, f, x1, y1, f + d);
                float z = f + d;
                Display(m, x0 + 0.012f, y0 + 0.032f, x1 - 0.012f, y1 - 0.01f, z);
                for (int i = 0; i < 5; i++)
                    RoundButton(m, x0 + 0.025f + i * 0.034f, y0 + 0.016f, z, 0.0075f, Black);
            }

            // Latch on the left edge, by the sight's height.
            Box(m, Steel, X0 - 0.004f, 0.2f, f - 0.06f, X0, 0.245f, f - 0.03f);
            Box(m, Steel, X0 - 0.007f, 0.21f, f - 0.055f, X0 - 0.004f, 0.27f, f - 0.035f);

            BackJunction(m, Z0, -0.16f, 0.16f, 0.07f, 0.16f, new[] { -0.11f, -0.035f, 0.035f, 0.11f }, new[] { 0.42f, 0.38f, 0.38f, 0.42f });
            return m;
        }
    }
}
