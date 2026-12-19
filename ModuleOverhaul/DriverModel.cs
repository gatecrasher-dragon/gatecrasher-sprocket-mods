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
    /// Driver's controls, two instrument panels (System.Numerics only: compiled into the plugin and into Prerender).
    /// They resize only as a whole (all axes locked together), so nothing on them stretches.
    /// A: an olive console with a sloped face: rows of fuses with label strips, a rotary selector, a red interlock
    /// block with two key switches, rows of buttons and lamps, a large tachometer and five small gauges, sockets,
    /// warning stickers, carry handles and capped connectors on the end.
    /// B: a grey upright panel with a cut corner and a lower side panel: gauges in a block behind wire guards, a
    /// speedometer, a starter button and a horn button, guarded toggles, lamps, a circuit-breaker placard and a
    /// capped connector; instrument cans behind; mounting tabs.
    /// Part frame: origin at the bottom centre, y up, z forward (the face), metres. Subs as PanelKit.
    /// </summary>
    internal static class DriverModel
    {
        internal enum Variant { A, B }

        internal static Mesh Build(Variant v) => F.Centred(v == Variant.A ? BuildA() : BuildB());

        private static readonly Dictionary<Variant, Vector3> sizes = new();

        /// <summary>The model's bounding box at its default size (metres).</summary>
        internal static Vector3 Size(Variant v)
        {
            if (sizes.TryGetValue(v, out var s)) return s;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in Build(v).P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            sizes[v] = hi - lo;
            return hi - lo;
        }

        // ------------------------------------------------------------------ A

        private static Mesh BuildA()
        {
            var m = new Mesh();
            const float W = 0.36f, H = 0.26f, Zb = -0.11f, Zf = 0.11f, Zt = -0.01f;
            // Body: a wedge, the face sloping back from the bottom front edge to the top.
            PrismX(m, Body, new[] { new Vector2(Zb, 0f), new Vector2(Zf, 0f), new Vector2(Zt, H), new Vector2(Zb, H) }, -W, W);
            // Edge rims round the face.
            float len = MathF.Sqrt(H * H + (Zf - Zt) * (Zf - Zt));
            float tilt = MathF.Atan2(Zf - Zt, H);

            var p = new Mesh();
            const float f = 0f;
            Box(p, Body, -W, 0f, f, -W + 0.012f, len, f + 0.004f);
            Box(p, Body, W - 0.012f, 0f, f, W, len, f + 0.004f);
            for (int i = 0; i < 4; i++)
            {
                Screw(p, -W + 0.006f, 0.02f + i * (len - 0.04f) / 3f, f + 0.004f);
                Screw(p, W - 0.006f, 0.02f + i * (len - 0.04f) / 3f, f + 0.004f);
            }

            // Fuse rows, left: a label strip under each row of six fuse caps.
            for (int r = 0; r < 6; r++)
            {
                float y = 0.05f + r * 0.036f;
                Label(p, White, Black, -0.33f, y - 0.012f, -0.2f, y - 0.004f, f, 1);
                for (int c = 0; c < 6; c++)
                {
                    float x = -0.32f + c * 0.022f;
                    p.Current = Steel;
                    B.Tube(p, P(x, y + 0.006f, f), P(x, y + 0.006f, f + 0.002f), 0.0065f, 6);
                    p.Current = Black;
                    B.Tube(p, P(x, y + 0.006f, f + 0.002f), P(x, y + 0.006f, f + 0.012f), 0.0052f, 14);
                    B.Tube(p, P(x, y + 0.006f, f + 0.012f), P(x, y + 0.006f, f + 0.014f), 0.0052f, 14, 0.0042f);
                }
            }
            // Emergency switch, red, bottom left.
            Box(p, RedPaint, -0.345f, 0.008f, f, -0.32f, 0.035f, f + 0.012f);
            Box(p, Black, -0.337f, 0.03f, f + 0.006f, -0.328f, 0.048f, f + 0.012f);

            // Rotary selector on a white plate, and two warning stickers.
            Label(p, White, Black, -0.18f, 0.06f, -0.13f, 0.11f, f, 0);
            p.Current = Black;
            B.Tube(p, P(-0.155f, 0.085f, f + 0.001f), P(-0.155f, 0.085f, f + 0.006f), 0.017f, 28);
            F.Bar(p, new Vector2(-0.155f, 0.07f), new Vector2(-0.155f, 0.1f), 0.008f, f + 0.006f, f + 0.02f);
            Rect(p, White, -0.1565f, 0.092f, -0.1535f, 0.099f, f + 0.0202f);
            Label(p, Yellow, Black, -0.19f, 0.2f, -0.11f, 0.255f, f, 3);
            Label(p, Yellow, Black, -0.185f, 0.14f, -0.135f, 0.17f, f, 2);

            // Red interlock block with two key switches and a lamp; two black lever handles beside it.
            Box(p, RedPaint, -0.1f, 0.16f, f, -0.03f, 0.255f, f + 0.014f);
            foreach (float y in new[] { 0.185f, 0.225f })
                foreach (float x in new[] { -0.08f, -0.05f })
                {
                    p.Current = Steel;
                    B.Tube(p, P(x, y, f + 0.014f), P(x, y, f + 0.02f), 0.0065f, 20);
                    p.Current = Black;
                    F.Bar(p, new Vector2(x - 0.004f, y), new Vector2(x + 0.004f, y), 0.0015f, f + 0.02f, f + 0.0205f);
                }
            foreach (float x in new[] { -0.01f, 0.02f })
            {
                Box(p, Dark, x - 0.009f, 0.2f, f, x + 0.009f, 0.25f, f + 0.004f);
                p.Current = Black;
                B.Tube(p, P(x, 0.225f, f + 0.004f), P(x, 0.225f, f + 0.03f), 0.004f, 12);
                F.Bar(p, new Vector2(x - 0.012f, 0.225f), new Vector2(x + 0.012f, 0.225f), 0.007f, f + 0.026f, f + 0.036f);
            }

            // Buttons and lamps: two rows under the interlock block.
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 7; c++)
                {
                    float x = -0.095f + c * 0.026f, y = 0.05f + r * 0.045f;
                    if (r == 1 && c % 3 == 0) Lamp(p, x, y, f, c == 0 ? Red : Amber, 0.0055f);
                    else RoundButton(p, x, y, f, 0.006f, c % 2 == 0 ? Black : RedPaint);
                    Label(p, White, Black, x - 0.01f, y - 0.021f, x + 0.01f, y - 0.014f, f, 0);
                }

            // Gauges: a large tachometer with a red band, a medium gauge and four small ones.
            Gauge(p, 0.23f, 0.16f, f, 0.075f, -0.6f, true, 25);
            Gauge(p, 0.105f, 0.235f, f, 0.03f, 0.4f);
            Gauge(p, 0.105f, 0.155f, f, 0.03f, -0.3f, true);
            Gauge(p, 0.105f, 0.065f, f, 0.03f, 0.8f);
            Gauge(p, 0.18f, 0.04f, f, 0.026f, -0.9f);
            Gauge(p, 0.28f, 0.04f, f, 0.026f, 0.1f, true);
            Label(p, White, Black, 0.08f, 0.27f, 0.15f, 0.282f, f, 1);

            // Right column: sockets and a red lamp, and a white strip down the edge.
            Lamp(p, 0.325f, 0.255f, f, Red, 0.008f);
            for (int i = 0; i < 5; i++)
            {
                float y = 0.07f + i * 0.033f;
                p.Current = Steel;
                B.Tube(p, P(0.325f, y, f), P(0.325f, y, f + 0.004f), 0.0085f, 24);
                p.Current = Black;
                B.Tube(p, P(0.325f, y, f + 0.004f), P(0.325f, y, f + 0.0045f), 0.0055f, 20);
            }
            Label(p, White, Black, 0.3f, 0.01f, 0.312f, 0.23f, f, 0);

            AppendTurned(m, p, Matrix4x4.CreateRotationX(-tilt), P(0f, 0f, Zf));

            // Ends: carry handles; on the right end two capped connectors (closed: no cable is fitted).
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * W;
                m.Current = Steel;
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x, 0.17f, -0.06f), P(x + s * 0.025f, 0.17f, -0.06f), P(x + s * 0.025f, 0.17f, 0.03f), P(x, 0.17f, 0.03f) }), 0.0045f, 12);
                foreach (float z in new[] { -0.06f, 0.03f })
                    Box(m, Steel, x, 0.16f, z - 0.008f, x + s * 0.004f, 0.18f, z + 0.008f);
            }
            {
                var c = new Mesh();
                CappedSocket(c, 0f, 0f, 0f, 0.013f);
                foreach (float z in new[] { -0.07f, -0.02f })
                    AppendTurned(m, c, Matrix4x4.CreateRotationY(MathF.PI * 0.5f), P(W, 0.07f, z));
            }
            return m;
        }

        // ------------------------------------------------------------------ B

        private static Mesh BuildB()
        {
            var m = new Mesh();
            const float f = 0.04f;
            // Main panel with its top right corner cut, and a lower panel to its right; boxes behind both.
            var main = new[] { new Vector2(-0.2f, 0f), new Vector2(0.1f, 0f), new Vector2(0.1f, 0.27f), new Vector2(0.0f, 0.37f), new Vector2(-0.2f, 0.37f) };
            var side = new[] { new Vector2(0.105f, 0.0f), new Vector2(0.245f, 0.0f), new Vector2(0.245f, 0.29f), new Vector2(0.105f, 0.29f) };
            PrismZ(m, Body, main, f - 0.006f, f);
            PrismZ(m, Body, side, f - 0.012f, f - 0.006f);
            PrismZ(m, Dark, new[] { new Vector2(-0.19f, 0.01f), new Vector2(0.09f, 0.01f), new Vector2(0.09f, 0.26f), new Vector2(0.0f, 0.355f), new Vector2(-0.19f, 0.355f) }, -0.03f, f - 0.006f);
            PrismZ(m, Dark, new[] { new Vector2(0.115f, 0.01f), new Vector2(0.235f, 0.01f), new Vector2(0.235f, 0.28f), new Vector2(0.115f, 0.28f) }, -0.03f, f - 0.012f);
            foreach (var (x, y) in new[] { (-0.19f, 0.01f), (0.09f, 0.01f), (-0.19f, 0.36f), (-0.01f, 0.36f), (-0.19f, 0.18f) })
                Screw(m, x + (x < 0f ? 0.006f : -0.006f), y + (y < 0.1f ? 0.006f : -0.006f), f);
            float fs = f - 0.006f;
            Corners(m, 0.105f, 0f, 0.245f, 0.29f, fs, 0.006f);
            // Mounting tabs under both panels.
            foreach (float x in new[] { -0.15f, 0.05f, 0.175f })
            {
                Box(m, Steel, x - 0.015f, -0.018f, -0.03f, x + 0.015f, 0f, -0.026f);
                m.Current = Black;
                B.Tube(m, P(x, -0.009f, -0.0255f), P(x, -0.009f, -0.026f), 0.004f, 14);
            }

            // Top: a red starter button, a black horn button, two toggles.
            RoundButton(m, -0.145f, 0.335f, f, 0.013f, RedPaint);
            RoundButton(m, -0.09f, 0.335f, f, 0.011f, Black);
            Label(m, White, Black, -0.06f, 0.33f, -0.02f, 0.342f, f, 1);
            Toggle(m, -0.175f, 0.335f, f, true);

            // Gauge block: four small gauges and a fifth, two wire guards over them; a blank plate.
            Gauge(m, -0.155f, 0.275f, f, 0.025f, 0.5f);
            Gauge(m, -0.095f, 0.275f, f, 0.025f, -0.2f);
            Gauge(m, -0.155f, 0.215f, f, 0.025f, 0.9f);
            Gauge(m, -0.095f, 0.215f, f, 0.025f, -0.7f, true);
            Gauge(m, -0.03f, 0.275f, f, 0.025f, 0.2f);
            Box(m, Light, -0.055f, 0.19f, f, -0.005f, 0.24f, f + 0.004f);
            Corners(m, -0.055f, 0.19f, -0.005f, 0.24f, f + 0.004f, 0.005f, 0.0018f);
            m.Current = Steel;
            foreach (float y in new[] { 0.245f, 0.185f })
            {
                B.Sweep(m, B.Rounded(new List<Vector3> { P(-0.19f, y, f), P(-0.19f, y, f + 0.022f), P(-0.06f, y, f + 0.022f), P(-0.06f, y, f) }), 0.0022f, 8);
                foreach (float x in new[] { -0.19f, -0.06f })
                    Box(m, Steel, x - 0.004f, y - 0.004f, f, x + 0.004f, y + 0.004f, f + 0.002f);
            }

            // Middle: a small strip meter, two lamps, a label.
            Box(m, Dark, -0.19f, 0.135f, f, -0.13f, 0.17f, f + 0.006f);
            Rect(m, White, -0.185f, 0.14f, -0.135f, 0.165f, f + 0.0062f);
            Rect(m, Black, -0.162f, 0.142f, -0.16f, 0.163f, f + 0.0064f);
            Lamp(m, -0.11f, 0.155f, f, Red);
            Lamp(m, -0.085f, 0.155f, f, Green);
            Label(m, White, Black, -0.12f, 0.17f, -0.07f, 0.18f, f, 1);

            // Speedometer and a medium gauge.
            Gauge(m, -0.08f, 0.08f, f, 0.048f, 0.3f, false, 30);
            Gauge(m, 0.035f, 0.1f, f, 0.036f, -0.5f, true);
            Label(m, White, Black, 0.01f, 0.05f, 0.06f, 0.06f, f, 1);

            // Bottom: guarded toggles (a wire loop either side of each) and labels.
            for (int i = 0; i < 3; i++)
            {
                float x = -0.17f + i * 0.0f + (i == 0 ? 0f : i == 1 ? 0.12f : 0.17f), y = 0.03f;
                Toggle(m, x, y, f, i != 1);
                m.Current = Steel;
                foreach (float s in new[] { -1f, 1f })
                    B.Sweep(m, B.Rounded(new List<Vector3> { P(x + s * 0.011f, y - 0.012f, f), P(x + s * 0.011f, y - 0.012f, f + 0.026f), P(x + s * 0.011f, y + 0.012f, f + 0.026f), P(x + s * 0.011f, y + 0.012f, f) }), 0.0015f, 8);
                Label(m, White, Black, x - 0.012f, y + 0.016f, x + 0.012f, y + 0.024f, f, 0);
            }
            // Top of the cut corner: a green lamp and a label.
            Lamp(m, 0.04f, 0.27f, f, Green);
            Label(m, White, Black, 0.02f, 0.235f, 0.065f, 0.247f, f, 1);

            // Side panel: two lamps, a capped connector, toggles, and the circuit-breaker placard.
            Lamp(m, 0.125f, 0.27f, fs, Red, 0.0075f);
            Lamp(m, 0.125f, 0.24f, fs, Dark, 0.0075f);
            CappedSocket(m, 0.21f, 0.25f, fs, 0.012f);
            Toggle(m, 0.135f, 0.2f, fs, true);
            Toggle(m, 0.175f, 0.2f, fs, false);
            Label(m, White, Black, 0.12f, 0.17f, 0.2f, 0.18f, fs, 0);
            Box(m, Black, 0.115f, 0.015f, fs, 0.235f, 0.155f, fs + 0.0015f);
            Corners(m, 0.115f, 0.015f, 0.235f, 0.155f, fs + 0.0015f, 0.005f, 0.0018f);
            for (int i = 0; i < 9; i++)
            {
                float y = 0.135f - i * 0.0125f;
                float len = i == 0 ? 0.07f : 0.04f + 0.05f * (((i * 5) % 7) / 6f);
                Rect(m, White, i == 0 ? 0.14f : 0.126f, y, (i == 0 ? 0.14f : 0.126f) + len, y + 0.0035f, fs + 0.0016f);
            }

            // Instrument cans behind the big gauges.
            m.Current = Dark;
            foreach (var (x, y, r) in new[] { (-0.08f, 0.08f, 0.045f), (0.035f, 0.1f, 0.034f), (-0.155f, 0.275f, 0.024f), (-0.095f, 0.275f, 0.024f), (-0.155f, 0.215f, 0.024f), (-0.095f, 0.215f, 0.024f), (-0.03f, 0.275f, 0.024f) })
                B.Tube(m, P(x, y, -0.03f), P(x, y, -0.065f), r, 28);
            return m;
        }
    }
}
