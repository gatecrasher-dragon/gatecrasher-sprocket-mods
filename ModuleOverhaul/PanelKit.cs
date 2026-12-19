using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using F = ModuleOverhaul.Models.FcsModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Shared pieces for the panel-faced models (Digital FCS, driver's panels): everything faces +z from a panel face
    /// at depth f, x across, y up, metres. Sub indices are the same in every model that uses it:
    /// 0 body paint, 1 black, 2 steel, 3 dark grey, 4 red lamp, 5 green, 6 amber, 7 white, 8 brass, 9 screen,
    /// 10 screen symbols, 11 olive, 12 yellow, 13 glass, 14 rubber, 15 light grey, 16 red paint.
    /// </summary>
    internal static class PanelKit
    {
        internal const int Body = 0, Black = 1, Steel = 2, Dark = 3, Red = 4, Green = 5, Amber = 6, White = 7, Brass = 8,
            Screen = 9, Symbol = 10, Olive = 11, Yellow = 12, Glass = 13, Rubber = 14, Light = 15, RedPaint = 16;

        internal static Vector3 P(float x, float y, float z) => new(x, y, z);

        internal static void Box(Mesh m, int sub, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            m.Current = sub;
            B.Box(m, P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)));
        }

        /// <summary>A flat rectangle facing +z at depth z.</summary>
        internal static void Rect(Mesh m, int sub, float x0, float y0, float x1, float y1, float z)
        {
            m.Current = sub;
            m.Flat(P(x0, y0, z), P(x1, y0, z), P(x1, y1, z), P(x0, y1, z), Vector3.UnitZ);
        }

        /// <summary>A label plate: a thin plate with a few text lines of another colour.</summary>
        internal static void Label(Mesh m, int plate, int text, float x0, float y0, float x1, float y1, float f, int lines)
        {
            Box(m, plate, x0, y0, f, x1, y1, f + 0.0008f);
            if (lines <= 0) return;
            float h = (y1 - y0) / (lines * 2f + 1f), w = x1 - x0;
            for (int i = 0; i < lines; i++)
            {
                float ya = y0 + h * (1f + 2f * i);
                float len = w * (0.55f + 0.35f * (((i * 7 + lines * 3) % 5) / 4f));
                Rect(m, text, x0 + w * 0.08f, ya, x0 + w * 0.08f + len * 0.84f, ya + h * 0.7f, f + 0.0009f);
            }
        }

        internal static void Screw(Mesh m, float x, float y, float f, float r = 0.0025f)
        {
            int keep = m.Current;
            F.Screw(m, P(x, y, f), Vector3.UnitZ, r);
            m.Current = keep;
        }

        /// <summary>Screws in the four corners of a rectangle, inset i.</summary>
        internal static void Corners(Mesh m, float x0, float y0, float x1, float y1, float f, float i, float r = 0.0025f)
        {
            Screw(m, x0 + i, y0 + i, f, r); Screw(m, x1 - i, y0 + i, f, r);
            Screw(m, x0 + i, y1 - i, f, r); Screw(m, x1 - i, y1 - i, f, r);
        }

        /// <summary>A round dial gauge: steel bezel, black face, white scale, optional red band at the top end, needle.</summary>
        internal static void Gauge(Mesh m, float cx, float cy, float f, float r, float needle, bool redBand = false, int ticks = 20, int face = Black, int marks = White)
        {
            m.Current = Steel;
            B.Tube(m, P(cx, cy, f), P(cx, cy, f + 0.006f), r + 0.0035f, 40);
            m.Current = face;
            B.Tube(m, P(cx, cy, f + 0.006f), P(cx, cy, f + 0.0065f), r - 0.0015f, 40);
            float zf = f + 0.0066f;
            for (int i = 0; i <= ticks; i++)
            {
                float a = MathF.PI * (1.25f - 1.5f * i / ticks);
                var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                bool major = i % 5 == 0;
                m.Current = redBand && i > ticks * 0.8f ? Red : marks;
                F.Flat(m, new Vector2(cx, cy) + d * (r * (major ? 0.68f : 0.76f)), new Vector2(cx, cy) + d * (r * 0.88f), r * (major ? 0.05f : 0.026f), zf);
                if (major) F.Flat(m, new Vector2(cx, cy) + d * (r * 0.5f), new Vector2(cx, cy) + d * (r * 0.58f), r * 0.07f, zf);
            }
            var nd = new Vector2(MathF.Cos(MathF.PI * 0.5f + needle), MathF.Sin(MathF.PI * 0.5f + needle));
            m.Current = face == Black ? White : Red;
            F.Flat(m, new Vector2(cx, cy) - nd * (r * 0.18f), new Vector2(cx, cy) + nd * (r * 0.82f), r * 0.045f, zf + 0.0005f);
            m.Current = Black;
            B.Tube(m, P(cx, cy, zf), P(cx, cy, zf + 0.0016f), r * 0.1f, 12);
        }

        /// <summary>A round push button: steel ring and a cap.</summary>
        internal static void RoundButton(Mesh m, float x, float y, float f, float r, int cap)
        {
            m.Current = Steel;
            B.Tube(m, P(x, y, f), P(x, y, f + 0.0035f), r + 0.0028f, 24);
            m.Current = cap;
            B.Tube(m, P(x, y, f + 0.0035f), P(x, y, f + 0.008f), r, 24, r * 0.92f);
            F.Flatten(m, P(x, y, f + 0.008f), r * 0.92f, r * 0.18f);
        }

        /// <summary>A square key: a dark bezel, a cap and a legend bar.</summary>
        internal static void Key(Mesh m, float x, float y, float f, float w, int cap, int legend)
        {
            Box(m, Dark, x - w * 0.5f - 0.0025f, y - w * 0.5f - 0.0025f, f, x + w * 0.5f + 0.0025f, y + w * 0.5f + 0.0025f, f + 0.003f);
            Box(m, cap, x - w * 0.5f, y - w * 0.5f, f + 0.003f, x + w * 0.5f, y + w * 0.5f, f + 0.0085f);
            Rect(m, legend, x - w * 0.28f, y - w * 0.06f, x + w * 0.28f, y + w * 0.06f, f + 0.0086f);
        }

        /// <summary>A lamp: a hex steel bezel and a coloured dome.</summary>
        internal static void Lamp(Mesh m, float x, float y, float f, int col, float r = 0.0065f)
        {
            m.Current = Steel;
            B.Tube(m, P(x, y, f), P(x, y, f + 0.005f), r + 0.0025f, 6);
            m.Current = col;
            F.Dome(m, P(x, y, f + 0.005f), r);
        }

        /// <summary>A toggle switch: hex bushing, tilted lever with a ball end.</summary>
        internal static void Toggle(Mesh m, float x, float y, float f, bool up)
        {
            m.Current = Steel;
            B.Tube(m, P(x, y, f), P(x, y, f + 0.0035f), 0.0072f, 6);
            B.Tube(m, P(x, y, f + 0.0035f), P(x, y, f + 0.009f), 0.0038f, 16);
            var tip = P(x, y + (up ? 0.009f : -0.009f), f + 0.025f);
            B.Tube(m, P(x, y, f + 0.008f), tip, 0.0017f, 10, 0.0013f);
            B.Tube(m, tip, tip + Vector3.Normalize(tip - P(x, y, f + 0.008f)) * 0.0045f, 0.0026f, 10);
        }

        /// <summary>A toggle under a red flip guard hinged above it.</summary>
        internal static void GuardedToggle(Mesh m, float x, float y, float f)
        {
            Toggle(m, x, y, f, true);
            Box(m, Steel, x - 0.011f, y + 0.014f, f, x + 0.011f, y + 0.019f, f + 0.006f);
            m.Current = Steel;
            B.Tube(m, P(x - 0.011f, y + 0.017f, f + 0.006f), P(x + 0.011f, y + 0.017f, f + 0.006f), 0.002f, 10);
            Box(m, RedPaint, x - 0.0085f, y - 0.015f, f + 0.0275f, x + 0.0085f, y + 0.017f, f + 0.029f);
            foreach (float s in new[] { -1f, 1f })
                Box(m, RedPaint, x + s * 0.0085f - 0.0008f, y - 0.015f, f + 0.012f, x + s * 0.0085f + 0.0008f, y + 0.017f, f + 0.029f);
            Box(m, RedPaint, x - 0.0085f, y - 0.0165f, f + 0.012f, x + 0.0085f, y - 0.015f, f + 0.029f);
        }

        /// <summary>A rocker switch in a black bezel.</summary>
        internal static void Rocker(Mesh m, float x, float y, float f)
        {
            Box(m, Black, x - 0.008f, y - 0.014f, f, x + 0.008f, y + 0.014f, f + 0.004f);
            m.Current = Black;
            F.Bar(m, new Vector2(x, y - 0.011f), new Vector2(x, y + 0.011f), 0.011f, f + 0.004f, f + 0.007f);
            Box(m, Dark, x - 0.0055f, y + 0.001f, f + 0.004f, x + 0.0055f, y + 0.011f, f + 0.0095f);
        }

        /// <summary>A knob: a skirt, a fluted grip and a white index line.</summary>
        internal static void Knob(Mesh m, float x, float y, float f, float r)
        {
            m.Current = Black;
            B.Tube(m, P(x, y, f), P(x, y, f + 0.004f), r * 1.3f, 32);
            F.Knurl(m, P(x, y, f + 0.004f), f + r * 1.25f, r, r * 0.92f, 12);
            m.Current = White;
            F.Flat(m, new Vector2(x, y + r * 0.2f), new Vector2(x, y + r * 0.85f), r * 0.12f, f + r * 1.25f + 0.0002f);
        }

        /// <summary>A screen: black frame, glass, and simple symbology (a heading tape, a reticle, text, a range readout).</summary>
        internal static void Display(Mesh m, float x0, float y0, float x1, float y1, float f)
        {
            Box(m, Black, x0, y0, f, x1, y1, f + 0.0015f);
            float i = 0.005f, z = f + 0.0016f;
            Rect(m, Screen, x0 + i, y0 + i, x1 - i, y1 - i, z);
            z += 0.0002f;
            float w = x1 - x0 - 2f * i, h = y1 - y0 - 2f * i, cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f;
            float lw = Math.Max(0.0007f, h * 0.007f);
            // Heading tape.
            Rect(m, Symbol, cx - w * 0.22f, y1 - i - h * 0.1f, cx + w * 0.22f, y1 - i - h * 0.1f + lw, z);
            for (int k = 0; k <= 8; k++)
            {
                float tx = cx - w * 0.22f + k * w * 0.055f;
                Rect(m, Symbol, tx - lw * 0.5f, y1 - i - h * 0.1f, tx + lw * 0.5f, y1 - i - h * (k % 2 == 0 ? 0.04f : 0.065f), z);
            }
            // Reticle: a broken cross and a centre box.
            float g = w * 0.03f, a = w * 0.12f;
            Rect(m, Symbol, cx - a, cy - lw * 0.5f, cx - g, cy + lw * 0.5f, z);
            Rect(m, Symbol, cx + g, cy - lw * 0.5f, cx + a, cy + lw * 0.5f, z);
            Rect(m, Symbol, cx - lw * 0.5f, cy - a * 0.7f, cx + lw * 0.5f, cy - g, z);
            Rect(m, Symbol, cx - lw * 0.5f, cy + g, cx + lw * 0.5f, cy + a * 0.5f, z);
            // Text lines at the left.
            for (int k = 0; k < 5; k++)
            {
                float ty = y1 - i - h * (0.25f + k * 0.07f);
                Rect(m, Symbol, x0 + i + w * 0.04f, ty, x0 + i + w * (0.14f + 0.04f * (k % 3)), ty + h * 0.025f, z);
            }
            // Range readout at the bottom: four digits.
            for (int k = 0; k < 4; k++)
            {
                float dx = cx - w * 0.1f + k * w * 0.05f;
                float dh = h * 0.06f, dw = w * 0.032f, y = y0 + i + h * 0.07f;
                Rect(m, Symbol, dx, y, dx + dw, y + lw, z);
                Rect(m, Symbol, dx, y + dh - lw, dx + dw, y + dh, z);
                Rect(m, Symbol, dx, y, dx + lw, y + dh, z);
                Rect(m, Symbol, dx + dw - lw, y, dx + dw, y + dh, z);
            }
        }

        /// <summary>A round connector on a face (facing +z) closed with a dust cap on a short chain.</summary>
        internal static void CappedSocket(Mesh m, float x, float y, float f, float r)
        {
            float h = r + 0.007f;
            Box(m, Steel, x - h, y - h, f, x + h, y + h, f + 0.003f);
            Corners(m, x - h, y - h, x + h, y + h, f + 0.003f, 0.0035f, 0.0018f);
            m.Current = Steel;
            B.Tube(m, P(x, y, f + 0.003f), P(x, y, f + 0.012f), r, 24);
            m.Current = Black;
            F.Knurl(m, P(x, y, f + 0.012f), f + 0.022f, r + 0.0025f, r + 0.0025f, 16);
            m.Current = Steel;
            B.Sweep(m, B.Rounded(new List<Vector3> { P(x + r + 0.002f, y, f + 0.017f), P(x + h + 0.003f, y - 0.006f, f + 0.01f), P(x + h - 0.002f, y - h + 0.002f, f + 0.004f) }), 0.0009f, 6);
        }

        /// <summary>Ceiling rails: two I-section rails along z on the top face (y), bolted to it.</summary>
        internal static void CeilingRails(Mesh m, float y, float z0, float z1, params float[] xs)
        {
            foreach (float x in xs)
            {
                Box(m, Steel, x - 0.03f, y, z0, x + 0.03f, y + 0.004f, z1);
                Box(m, Steel, x - 0.0035f, y + 0.004f, z0, x + 0.0035f, y + 0.018f, z1);
                Box(m, Steel, x - 0.03f, y + 0.018f, z0, x + 0.03f, y + 0.022f, z1);
                m.Current = Steel;
                for (int k = 0; k < 3; k++)
                    foreach (float s in new[] { -1f, 1f })
                    {
                        var c = new Vector2(x + s * 0.017f, z0 + 0.02f + k * (z1 - z0 - 0.04f) * 0.5f);
                        B.YCylinder(m, c, 0.0055f, 0.0055f, y + 0.004f, y + 0.009f, 6);
                        B.YDisc(m, c, 0f, 0.0055f, y + 0.009f, 6);
                    }
            }
        }

        /// <summary>Connectors on the back face (z = back, facing -z) whose cables bend down into a junction box fixed
        /// to the same face below them: no cable ends loose.</summary>
        internal static void BackJunction(Mesh m, float back, float jx0, float jx1, float jy0, float jy1, float[] xs, float[] ys)
        {
            float jz = back - 0.055f;
            Box(m, Body, jx0, jy0, jz, jx1, jy1, back);
            Box(m, Body, jx0 - 0.002f, jy1, jz - 0.002f, jx1 + 0.002f, jy1 + 0.005f, back);
            m.Current = Steel;
            foreach (float x in new[] { jx0 + 0.008f, jx1 - 0.008f, (jx0 + jx1) * 0.5f })
            {
                B.YCylinder(m, new Vector2(x, jz + 0.006f), 0.003f, 0.003f, jy1 + 0.005f, jy1 + 0.0065f);
                B.YDisc(m, new Vector2(x, jz + 0.006f), 0f, 0.003f, jy1 + 0.0065f);
            }
            float gz = jz + 0.027f;
            for (int i = 0; i < xs.Length; i++)
            {
                float x = xs[i], y = ys[i], r = i % 2 == 0 ? 0.012f : 0.014f, h = r + 0.009f;
                Box(m, Steel, x - h, y - h, back - 0.003f, x + h, y + h, back);
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                        F.Screw(m, P(x + sx * (h - 0.0045f), y + sy * (h - 0.0045f), back - 0.003f), -Vector3.UnitZ, 0.0022f);
                m.Current = Steel;
                B.Tube(m, P(x, y, back - 0.003f), P(x, y, back - 0.012f), r, 24);
                m.Current = Black;
                F.Knurl(m, P(x, y, back - 0.026f), back - 0.012f, r + 0.003f, r + 0.003f, 24);
                m.Current = Steel;
                B.Tube(m, P(x, y, back - 0.026f), P(x, y, back - 0.038f), r, 24, 0.0068f);
                m.Current = Black;
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x, y, back - 0.038f), P(x, y, gz), P(x, jy1 + 0.02f, gz) }), 0.006f, 14);
                m.Current = Steel;
                B.YCylinder(m, new Vector2(x, gz), 0.0085f, 0.0085f, jy1 + 0.005f, jy1 + 0.012f, 6);
                B.YCylinder(m, new Vector2(x, gz), 0.0075f, 0.0068f, jy1 + 0.012f, jy1 + 0.022f);
            }
            // Spare entries at the box ends, blanked.
            foreach (float sx in new[] { -1f, 1f })
            {
                float gx = sx > 0 ? jx1 : jx0, gy = (jy0 + jy1) * 0.5f;
                m.Current = Steel;
                B.Tube(m, P(gx, gy, gz), P(gx + sx * 0.004f, gy, gz), 0.0095f, 24);
                B.Tube(m, P(gx + sx * 0.004f, gy, gz), P(gx + sx * 0.011f, gy, gz), 0.0075f, 6);
            }
        }

        /// <summary>Appends `part` turned by rot, then moved by o.</summary>
        internal static void AppendTurned(Mesh m, Mesh part, Matrix4x4 rot, Vector3 o)
        {
            int b = m.P.Count;
            foreach (var p in part.P) m.P.Add(Vector3.Transform(p, rot) + o);
            foreach (var n in part.N) m.N.Add(Vector3.Normalize(Vector3.TransformNormal(n, rot)));
            m.UV.AddRange(part.UV);
            foreach (var i in part.T) m.T.Add(i + b);
            m.Sub.AddRange(part.Sub);
        }

        /// <summary>A prism: the convex polygon poly (in the x-y plane) extruded from z0 to z1.</summary>
        internal static void PrismZ(Mesh m, int sub, IList<Vector2> poly, float z0, float z1)
        {
            m.Current = sub;
            int n = poly.Count;
            var c = Vector2.Zero;
            foreach (var p in poly) c += p / n;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                var e = b - a; var o = new Vector3(e.Y, -e.X, 0f);
                if (Vector2.Dot(new Vector2(o.X, o.Y), a - c) < 0f) o = -o;
                o = Vector3.Normalize(o);
                m.Flat(P(a.X, a.Y, z0), P(b.X, b.Y, z0), P(b.X, b.Y, z1), P(a.X, a.Y, z1), o);
                m.Tri(P(c.X, c.Y, z1), P(a.X, a.Y, z1), P(b.X, b.Y, z1), Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ);
                m.Tri(P(c.X, c.Y, z0), P(a.X, a.Y, z0), P(b.X, b.Y, z0), -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ);
            }
        }

        /// <summary>A prism: the convex polygon poly (in the z-y plane: X = z, Y = y) extruded from x0 to x1.</summary>
        internal static void PrismX(Mesh m, int sub, IList<Vector2> poly, float x0, float x1)
        {
            m.Current = sub;
            int n = poly.Count;
            var c = Vector2.Zero;
            foreach (var p in poly) c += p / n;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                var e = b - a; var o2 = new Vector2(e.Y, -e.X);
                if (Vector2.Dot(o2, a - c) < 0f) o2 = -o2;
                var o = Vector3.Normalize(new Vector3(0f, o2.Y, o2.X));
                m.Flat(P(x0, a.Y, a.X), P(x0, b.Y, b.X), P(x1, b.Y, b.X), P(x1, a.Y, a.X), o);
                m.Tri(P(x1, c.Y, c.X), P(x1, a.Y, a.X), P(x1, b.Y, b.X), Vector3.UnitX, Vector3.UnitX, Vector3.UnitX, Vector3.UnitX);
                m.Tri(P(x0, c.Y, c.X), P(x0, a.Y, a.X), P(x0, b.Y, b.X), -Vector3.UnitX, -Vector3.UnitX, -Vector3.UnitX, -Vector3.UnitX);
            }
        }
    }
}
