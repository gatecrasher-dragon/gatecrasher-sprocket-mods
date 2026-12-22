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
    /// Military vehicle radios (System.Numerics only: compiled into the plugin and into Prerender). Fixed size.
    /// Single: one olive set on a shock-mounted tray: a front panel with two frequency counters, two tuning knobs, a
    /// function selector, preset keys, capped audio sockets, protective handles; cooling fins down both sides, a
    /// pressed louvred panel and a capped antenna socket on top; front hold-down clamps.
    /// Pair: a receiver and a transmitter, each smaller and on its own tray, turned slightly inward (their backs on
    /// an arc) so they sit against the curved back wall of a turret; an interconnect cable plugged into both fronts.
    /// Part frame: origin at the bottom centre, y up, z forward (the face), metres. Subs as PanelKit.
    /// </summary>
    internal static class RadioModel
    {
        internal enum Variant { Single, Pair }

        /// <summary>How far each set of the pair is turned inward (radians).</summary>
        internal const float PairTurn = 12f * MathF.PI / 180f;

        internal static Mesh Build(Variant v) => F.Centred(v == Variant.Single ? BuildSingle() : BuildPair());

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

        private const float Lift = 0.03f;   // case bottom above the tray (the shock mounts between)

        /// <summary>A case: body from z0 to z1 between ±hw, y from Lift to top, with a front frame one lip proud of it.
        /// Returns the panel face depth.</summary>
        private static float Case(Mesh m, float hw, float top, float z0, float z1)
        {
            Box(m, Body, -hw, Lift, z0, hw, top, z1);
            const float lip = 0.006f, fz = 0.01f;
            // Front frame: a raised rim round a recessed panel.
            Box(m, Body, -hw - lip, Lift - lip, z1, hw + lip, Lift + 0.012f, z1 + fz);
            Box(m, Body, -hw - lip, top - 0.012f, z1, hw + lip, top + lip, z1 + fz);
            Box(m, Body, -hw - lip, Lift + 0.012f, z1, -hw + 0.012f, top - 0.012f, z1 + fz);
            Box(m, Body, hw - 0.012f, Lift + 0.012f, z1, hw + lip, top - 0.012f, z1 + fz);
            Box(m, Body, -hw + 0.012f, Lift + 0.012f, z1, hw - 0.012f, top - 0.012f, z1 + fz - 0.004f);
            float f = z1 + fz - 0.004f;
            Corners(m, -hw + 0.012f, Lift + 0.012f, hw - 0.012f, top - 0.012f, f, 0.008f);
            // Back: a plate screwed on, and a ground stud.
            m.Current = Body;
            Box(m, Body, -hw + 0.01f, Lift + 0.01f, z0 - 0.003f, hw - 0.01f, top - 0.01f, z0);
            var back = new Mesh();
            Corners(back, -hw + 0.01f, Lift + 0.01f, hw - 0.01f, top - 0.01f, 0f, 0.008f);
            AppendTurned(m, back, Matrix4x4.CreateRotationY(MathF.PI), P(0f, 0f, z0 - 0.003f));
            m.Current = Steel;
            B.Tube(m, P(hw - 0.03f, Lift + 0.03f, z0 - 0.003f), P(hw - 0.03f, Lift + 0.03f, z0 - 0.013f), 0.004f, 16);
            B.Tube(m, P(hw - 0.03f, Lift + 0.03f, z0 - 0.006f), P(hw - 0.03f, Lift + 0.03f, z0 - 0.01f), 0.0075f, 6);
            return f;
        }

        /// <summary>The shock-mounted tray under a case: a plate with turned-up edges and bolted flanges, four rubber
        /// isolators, and two hold-down clamps with wing knobs hooking over the front frame.</summary>
        private static void Tray(Mesh m, float hw, float z0, float z1, float face, float clampIn = 0.05f)
        {
            float tx = hw + 0.012f, tz0 = z0 - 0.03f, tz1 = z1 + 0.012f;
            Box(m, Body, -tx, 0f, tz0, tx, 0.006f, tz1);
            Box(m, Body, -tx, 0.006f, tz0, -tx + 0.004f, 0.018f, tz1);
            Box(m, Body, tx - 0.004f, 0.006f, tz0, tx, 0.018f, tz1);
            // Bolted flange at the back.
            Box(m, Body, -tx + 0.02f, 0f, tz0 - 0.03f, tx - 0.02f, 0.004f, tz0);
            m.Current = Steel;
            foreach (float x in new[] { -tx + 0.045f, 0f, tx - 0.045f })
            {
                B.YCylinder(m, new Vector2(x, tz0 - 0.015f), 0.0075f, 0.0075f, 0.004f, 0.007f, 16);
                B.YCylinder(m, new Vector2(x, tz0 - 0.015f), 0.0062f, 0.0062f, 0.007f, 0.0115f, 6);
                B.YDisc(m, new Vector2(x, tz0 - 0.015f), 0f, 0.0062f, 0.0115f, 6);
            }
            // Isolators: rubber cylinders in steel cups.
            foreach (float sx in new[] { -1f, 1f })
                foreach (float z in new[] { z0 + 0.035f, z1 - 0.035f })
                {
                    var c = new Vector2(sx * (hw - 0.035f), z);
                    m.Current = Steel;
                    B.YCylinder(m, c, 0.019f, 0.019f, 0.006f, 0.012f, 24);
                    B.YDisc(m, c, 0.014f, 0.019f, 0.012f, 24);
                    m.Current = Rubber;
                    B.YCylinder(m, c, 0.014f, 0.012f, 0.012f, Lift, 24);
                }
            // Hold-down clamps: a post from the tray, a hook over the front frame, a wing knob screwing it down.
            foreach (float sx in new[] { -1f, 1f })
            {
                float x = sx * (hw - clampIn);
                Box(m, Steel, x - 0.009f, 0.006f, z1 + 0.002f, x + 0.009f, Lift + 0.02f, z1 + 0.012f);
                Box(m, Steel, x - 0.009f, Lift + 0.004f, z1 - 0.004f, x + 0.009f, Lift + 0.01f, face + 0.004f);
                m.Current = Steel;
                B.Tube(m, P(x, Lift - 0.002f, z1 + 0.012f), P(x, Lift - 0.002f, z1 + 0.02f), 0.004f, 16);
                Knob(m, x, Lift - 0.002f, z1 + 0.02f, 0.008f);
            }
        }

        /// <summary>Cooling fins down a side face at x (sign s outward), y from y0 to y1, z from z0 to z1.</summary>
        private static void Fins(Mesh m, float x, float s, float y0, float y1, float z0, float z1, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float z = z0 + (z1 - z0) * (i + 0.5f) / n;
                Box(m, Body, x, y0, z - 0.0018f, x + s * 0.012f, y1, z + 0.0018f);
            }
            Box(m, Body, x, y0 - 0.006f, z0, x + s * 0.004f, y0, z1);
            Box(m, Body, x, y1, z0, x + s * 0.004f, y1 + 0.006f, z1);
        }

        /// <summary>A mechanical frequency counter: a steel bezel, a recessed black window and white drum digits.</summary>
        private static void Counter(Mesh m, float x0, float y0, float x1, float y1, float f, int digits)
        {
            Box(m, Steel, x0 - 0.004f, y0 - 0.004f, f, x1 + 0.004f, y0, f + 0.003f);
            Box(m, Steel, x0 - 0.004f, y1, f, x1 + 0.004f, y1 + 0.004f, f + 0.003f);
            Box(m, Steel, x0 - 0.004f, y0, f, x0, y1, f + 0.003f);
            Box(m, Steel, x1, y0, f, x1 + 0.004f, y1, f + 0.003f);
            Rect(m, Black, x0, y0, x1, y1, f + 0.0005f);
            float w = (x1 - x0) / digits, h = y1 - y0, lw = h * 0.09f;
            for (int k = 0; k < digits; k++)
            {
                float dx0 = x0 + w * (k + 0.22f), dx1 = x0 + w * (k + 0.78f), dy0 = y0 + h * 0.2f, dy1 = y1 - h * 0.2f, z = f + 0.0007f;
                // Drum face (dark grey) with a simple white numeral: two uprights and the bars that make it read as a digit.
                Rect(m, Dark, x0 + w * (k + 0.08f), y0 + h * 0.08f, x0 + w * (k + 0.92f), y1 - h * 0.08f, z - 0.0001f);
                Rect(m, White, dx0, dy1 - lw, dx1, dy1, z);
                Rect(m, White, dx0, dy0, dx1, dy0 + lw, z);
                Rect(m, White, dx1 - lw, dy0, dx1, dy1, z);
                if (k % 2 == 0) Rect(m, White, dx0, (dy0 + dy1) * 0.5f - lw * 0.5f, dx1, (dy0 + dy1) * 0.5f + lw * 0.5f, z);
                if (k % 3 != 1) Rect(m, White, dx0, dy0, dx0 + lw, dy1, z);
            }
        }

        /// <summary>A rotary selector: a white dial plate, a black disc and a pointer bar.</summary>
        private static void Selector(Mesh m, float x, float y, float f, float r)
        {
            Label(m, White, Black, x - r * 1.6f, y - r * 1.6f, x + r * 1.6f, y + r * 1.6f, f, 0);
            for (int i = 0; i < 6; i++)
            {
                float a = MathF.PI * (1.15f - 1.3f * i / 5f);
                var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                m.Current = Black;
                F.Flat(m, new Vector2(x, y) + d * (r * 1.18f), new Vector2(x, y) + d * (r * 1.45f), r * 0.1f, f + 0.0009f);
            }
            m.Current = Black;
            B.Tube(m, P(x, y, f + 0.0008f), P(x, y, f + 0.006f), r, 28);
            F.Bar(m, new Vector2(x - r * 0.25f, y - r * 0.85f), new Vector2(x + r * 0.25f, y + r * 0.85f), r * 0.42f, f + 0.006f, f + 0.006f + r * 0.8f);
            Rect(m, White, x + r * 0.12f, y + r * 0.45f, x + r * 0.28f, y + r * 0.78f, f + 0.0062f + r * 0.8f);
        }

        /// <summary>Two protective handles standing off the front, at x = ±hx, y from y0 to y1.</summary>
        private static void Handles(Mesh m, float hx, float y0, float y1, float f, float stand)
        {
            foreach (float x in new[] { -hx, hx })
            {
                m.Current = Steel;
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x, y0, f), P(x, y0, f + stand), P(x, y1, f + stand), P(x, y1, f) }), 0.0055f, 14);
                foreach (float y in new[] { y0, y1 })
                {
                    Box(m, Steel, x - 0.009f, y - 0.009f, f, x + 0.009f, y + 0.009f, f + 0.004f);
                    Screw(m, x, y + (y == y0 ? -0.0045f : 0.0045f), f + 0.004f, 0.0018f);
                }
            }
        }

        /// <summary>A plug in a front socket (facing +z): the flange, a knurled coupling nut and a strain relief. Returns
        /// the cable's start (the end of the relief).</summary>
        private static Vector3 Plug(Mesh m, float x, float y, float f, float r)
        {
            float h = r + 0.007f;
            Box(m, Steel, x - h, y - h, f, x + h, y + h, f + 0.003f);
            Corners(m, x - h, y - h, x + h, y + h, f + 0.003f, 0.0035f, 0.0018f);
            m.Current = Steel;
            B.Tube(m, P(x, y, f + 0.003f), P(x, y, f + 0.008f), r, 24);
            m.Current = Black;
            F.Knurl(m, P(x, y, f + 0.008f), f + 0.022f, r + 0.003f, r + 0.003f, 20);
            m.Current = Steel;
            B.Tube(m, P(x, y, f + 0.022f), P(x, y, f + 0.03f), r, 24, r * 0.6f);
            m.Current = Rubber;
            B.Tube(m, P(x, y, f + 0.03f), P(x, y, f + 0.045f), r * 0.6f, 16, 0.0068f);
            return P(x, y, f + 0.045f);
        }

        /// <summary>A capped antenna socket on top (facing +y) at (x, y, z).</summary>
        private static void TopSocket(Mesh m, float x, float y, float z, float r)
        {
            var c = new Mesh();
            CappedSocket(c, 0f, 0f, 0f, r);
            AppendTurned(m, c, Matrix4x4.CreateRotationX(-MathF.PI * 0.5f), P(x, y, z));
        }

        /// <summary>A pressed louvred panel on the top sheet at y: an embossed panel with rows of louvres.</summary>
        private static void TopLouvres(Mesh m, float x0, float x1, float z0, float z1, float y, int rows, int cols)
        {
            m.Current = Body;
            const float rise = 0.003f, slope = 0.004f;
            F.Emboss(m, x0, x1, z0, z1, y, rise, slope);
            float yt = y + rise, cw = (x1 - x0 - 2f * slope) / cols, rh = (z1 - z0 - 2f * slope) / rows;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    var at = P(x0 + slope + cw * (c + 0.5f), yt, z0 + slope + rh * (r + 0.3f));
                    m.Current = Body;
                    F.Louvre(m, at, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, cw * 0.8f, rh * 0.5f, 0.0035f);
                }
        }

        // ------------------------------------------------------------------ single

        private static Mesh BuildSingle()
        {
            var m = new Mesh();
            const float hw = 0.2f, top = 0.25f, z0 = -0.14f, z1 = 0.12f;
            float f = Case(m, hw, top, z0, z1);
            Tray(m, hw, z0, z1, f);
            Fins(m, -hw, -1f, Lift + 0.03f, top - 0.03f, z0 + 0.02f, z1 - 0.03f, 12);
            Fins(m, hw, 1f, Lift + 0.03f, top - 0.03f, z0 + 0.02f, z1 - 0.03f, 12);
            TopLouvres(m, -0.17f, 0.06f, -0.12f, 0.08f, top, 4, 3);
            TopSocket(m, 0.13f, top, -0.07f, 0.014f);
            // Carrying lugs on the top edge.
            foreach (float x in new[] { -0.17f, 0.17f })
            {
                Box(m, Steel, x - 0.012f, top, 0.085f, x + 0.012f, top + 0.004f, 0.105f);
                m.Current = Steel;
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x - 0.008f, top + 0.004f, 0.095f), P(x - 0.008f, top + 0.02f, 0.095f), P(x + 0.008f, top + 0.02f, 0.095f), P(x + 0.008f, top + 0.004f, 0.095f) }), 0.0028f, 10);
            }

            Handles(m, 0.183f, Lift + 0.035f, top - 0.035f, f, 0.045f);

            // Top row: frequency counter and its label; lamps and switches.
            Counter(m, -0.155f, 0.2f, -0.03f, 0.228f, f, 5);
            Label(m, White, Black, -0.155f, 0.184f, -0.03f, 0.192f, f, 1);
            Lamp(m, 0.0f, 0.214f, f, Green);
            Toggle(m, 0.03f, 0.214f, f, true);
            Toggle(m, 0.06f, 0.214f, f, false);
            Label(m, White, Black, 0.018f, 0.19f, 0.072f, 0.198f, f, 1);
            GuardedToggle(m, 0.12f, 0.205f, f);
            Label(m, Yellow, Black, 0.1f, 0.172f, 0.14f, 0.182f, f, 1);

            // Middle: two tuning knobs, the function selector, the volume knob.
            Knob(m, -0.12f, 0.13f, f, 0.02f);
            Knob(m, -0.055f, 0.13f, f, 0.02f);
            Label(m, White, Black, -0.14f, 0.093f, -0.1f, 0.101f, f, 1);
            Label(m, White, Black, -0.075f, 0.093f, -0.035f, 0.101f, f, 1);
            Selector(m, 0.035f, 0.13f, f, 0.016f);
            Knob(m, 0.115f, 0.135f, f, 0.012f);
            Label(m, White, Black, 0.098f, 0.108f, 0.132f, 0.115f, f, 1);

            // Bottom: preset keys, two capped audio sockets, the data plate.
            for (int i = 0; i < 6; i++)
                Key(m, -0.14f + i * 0.023f, 0.06f, f, 0.015f, i == 0 ? RedPaint : Black, White);
            Label(m, White, Black, -0.15f, 0.038f, -0.017f, 0.044f, f, 1);
            CappedSocket(m, 0.03f, 0.062f, f, 0.011f);
            CappedSocket(m, 0.085f, 0.062f, f, 0.011f);
            Label(m, Light, Black, 0.122f, 0.045f, 0.166f, 0.09f, f, 4);
            Corners(m, 0.122f, 0.045f, 0.166f, 0.09f, f + 0.0008f, 0.004f, 0.0014f);
            return m;
        }

        // ------------------------------------------------------------------ pair

        private const float PairHw = 0.11f, PairTop = 0.23f, PairZ0 = -0.12f, PairZ1 = 0.1f;

        /// <summary>The receiver: frequency counter, a big tuning knob, band selector, volume and squelch, a speaker
        /// grille, lamps; the interconnect socket low on the right. Returns the cable start.</summary>
        private static Mesh Receiver(out Vector3 cable)
        {
            var m = new Mesh();
            const float hw = PairHw, top = PairTop;
            float f = Case(m, hw, top, PairZ0, PairZ1);
            Tray(m, hw, PairZ0, PairZ1, f, 0.025f);
            Fins(m, -hw, -1f, Lift + 0.03f, top - 0.03f, PairZ0 + 0.02f, PairZ1 - 0.03f, 9);
            TopLouvres(m, -0.085f, 0.085f, -0.1f, 0.06f, top, 3, 2);
            TopSocket(m, 0.06f, top, -0.085f, 0.012f);
            Handles(m, 0.093f, Lift + 0.03f, top - 0.03f, f, 0.04f);

            Counter(m, -0.07f, 0.185f, 0.03f, 0.21f, f, 4);
            Lamp(m, 0.055f, 0.198f, f, Green, 0.0055f);
            Label(m, White, Black, -0.07f, 0.17f, 0.03f, 0.177f, f, 1);
            Knob(m, -0.04f, 0.12f, f, 0.022f);
            Selector(m, 0.045f, 0.135f, f, 0.013f);
            Knob(m, 0.03f, 0.085f, f, 0.01f);
            Knob(m, 0.065f, 0.085f, f, 0.01f);
            Label(m, White, Black, 0.018f, 0.065f, 0.077f, 0.071f, f, 1);
            // Speaker grille: a black opening with steel slats across it.
            Box(m, Black, -0.075f, 0.045f, f, -0.01f, 0.08f, f + 0.0006f);
            for (int i = 0; i < 6; i++)
            {
                float y = 0.048f + i * 0.0058f;
                Box(m, Steel, -0.075f, y, f + 0.0006f, -0.01f, y + 0.0028f, f + 0.0036f);
            }
            Box(m, Steel, -0.078f, 0.042f, f, -0.007f, 0.045f, f + 0.004f);
            Box(m, Steel, -0.078f, 0.08f, f, -0.007f, 0.083f, f + 0.004f);
            cable = Plug(m, 0.055f, 0.05f, f, 0.01f);
            return m;
        }

        /// <summary>The transmitter: an output meter, a tuning knob, a function selector, a guarded transmit switch,
        /// lamps and a capped handset socket; the interconnect socket low on the left. Returns the cable start.</summary>
        private static Mesh Transmitter(out Vector3 cable)
        {
            var m = new Mesh();
            const float hw = PairHw, top = PairTop;
            float f = Case(m, hw, top, PairZ0, PairZ1);
            Tray(m, hw, PairZ0, PairZ1, f, 0.025f);
            Fins(m, hw, 1f, Lift + 0.03f, top - 0.03f, PairZ0 + 0.02f, PairZ1 - 0.03f, 9);
            TopLouvres(m, -0.085f, 0.085f, -0.1f, 0.06f, top, 3, 2);
            TopSocket(m, -0.06f, top, -0.085f, 0.014f);
            Handles(m, 0.093f, Lift + 0.03f, top - 0.03f, f, 0.04f);

            Gauge(m, -0.035f, 0.18f, f, 0.03f, -0.4f, true, 20);
            Label(m, White, Black, -0.065f, 0.137f, -0.005f, 0.144f, f, 1);
            Lamp(m, 0.035f, 0.205f, f, Red, 0.006f);
            Lamp(m, 0.06f, 0.205f, f, Amber, 0.006f);
            GuardedToggle(m, 0.048f, 0.16f, f);
            Knob(m, -0.04f, 0.095f, f, 0.018f);
            Selector(m, 0.04f, 0.1f, f, 0.013f);
            CappedSocket(m, 0.055f, 0.05f, f, 0.01f);
            Label(m, Light, Black, 0.0f, 0.04f, 0.03f, 0.07f, f, 3);
            cable = Plug(m, -0.055f, 0.05f, f, 0.01f);
            return m;
        }

        private static Mesh BuildPair()
        {
            var m = new Mesh();
            var rx = Receiver(out var a);
            var tx = Transmitter(out var b);
            // Each set turned inward about its own centre, the two spaced so their front corners clear.
            const float s = 0.165f;
            var rl = Matrix4x4.CreateRotationY(PairTurn);
            var rr = Matrix4x4.CreateRotationY(-PairTurn);
            AppendTurned(m, rx, rl, P(-s, 0f, 0f));
            AppendTurned(m, tx, rr, P(s, 0f, 0f));
            // Interconnect: out of the receiver's plug, sagging in front, into the transmitter's.
            var pa = Vector3.Transform(a, rl) + P(-s, 0f, 0f);
            var pb = Vector3.Transform(b, rr) + P(s, 0f, 0f);
            var da = Vector3.TransformNormal(Vector3.UnitZ, rl);
            var db = Vector3.TransformNormal(Vector3.UnitZ, rr);
            var mid = (pa + pb) * 0.5f + P(0f, -0.028f, 0.03f);
            m.Current = Black;
            B.Sweep(m, B.Rounded(new List<Vector3> { pa, pa + da * 0.025f, mid, pb + db * 0.025f, pb }), 0.0068f, 14);
            return m;
        }
    }
}
