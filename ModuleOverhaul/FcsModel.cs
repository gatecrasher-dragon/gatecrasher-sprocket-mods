using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Fire control systems (System.Numerics only: compiled into the plugin and into Prerender).
    /// Electronic FCS: a 1960s analog ballistic computer, larger than the mechanical one (about 1.3 times). A grey case
    /// on a base plate with four rubber shock mounts; louvred sides; a stamped vent panel of pressed louvres on the lid; a cover band
    /// with side latches. The aluminium front panel in a raised border carries two meters, a row of four guarded
    /// lamps, an ammunition selector, a four-wheel range unit, a gain knob, two fuse holders, three toggles (one under
    /// a red flip guard), three push buttons, a data plate and two pull handles. On the back, four multi-pin
    /// connectors whose cables run down into a junction box on the base plate, and a braided ground strap from a
    /// stud to the plate: no cable ends loose.
    /// Part frame: origin at the bottom centre, y up, z forward (the panel), metres.
    /// Sub 0 case paint, 1 black, 2 steel, 3 aluminium, 4 red, 5 green, 6 amber, 7 white, 8 brass.
    /// </summary>
    internal static class FcsModel
    {
        internal const int Paint = 0, Black = 1, Steel = 2, Aluminium = 3, Red = 4, Green = 5, Amber = 6, White = 7, Brass = 8;
        // Electronic case (the base plate reaches further back to carry the junction box).
        internal const float X0 = -0.185f, X1 = 0.185f, Z0 = -0.09f, Z1 = 0.12f, Y0 = 0.024f, Y1 = 0.30f;
        internal const float PlateT = 0.006f, PlateBack = -0.165f, MountR = 0.013f, BandY = 0.268f, BandH = 0.009f, Band = 0.0015f;

        /// <summary>The Electronic FCS.</summary>
        internal static Mesh Build()
        {
            var m = new Mesh();
            Base(m);
            Case(m);
            Panel(m);
            Back(m);
            return Centred(m);
        }

        /// <summary>Moves the model over the part's origin across and front to back, its bottom at y = 0.</summary>
        internal static Mesh Centred(Mesh m)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var shift = new Vector3(-(lo.X + hi.X) * 0.5f, -lo.Y, -(lo.Z + hi.Z) * 0.5f);
            for (int i = 0; i < m.P.Count; i++) m.P[i] += shift;
            return m;
        }

        private static Vector3? elecSize;

        /// <summary>The Electronic FCS model's bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 ElectronicSize()
        {
            if (elecSize is Vector3 s) return s;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in Build().P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            elecSize = hi - lo;
            return hi - lo;
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        private static void Base(Mesh m)
        {
            m.Current = Paint;
            B.Box(m, P(X0 - 0.01f, 0f, PlateBack), P(X1 + 0.01f, PlateT, Z1 + 0.006f));
            // Shock mounts: steel cups, black rubber, steel cap under the case; hold-down bolts either side.
            foreach (float x in new[] { X0 + 0.035f, X1 - 0.035f })
                foreach (float z in new[] { Z0 + 0.032f, Z1 - 0.032f })
                {
                    var c = new Vector2(x, z);
                    m.Current = Steel;
                    B.YCylinder(m, c, MountR + 0.004f, MountR + 0.004f, PlateT, PlateT + 0.004f);
                    B.YDisc(m, c, MountR, MountR + 0.004f, PlateT + 0.004f);
                    m.Current = Black;
                    B.YCylinder(m, c, MountR, MountR - 0.002f, PlateT + 0.004f, Y0 - 0.003f);
                    m.Current = Steel;
                    B.YCylinder(m, c, MountR + 0.003f, MountR + 0.003f, Y0 - 0.003f, Y0);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        var bc = new Vector2(x + s * 0.024f, z);
                        B.YCylinder(m, bc, 0.0045f, 0.0045f, PlateT, PlateT + 0.0035f, 6);
                        B.YDisc(m, bc, 0f, 0.0045f, PlateT + 0.0035f, 6);
                    }
                }
            // Plate bolts to the hull at the corners.
            foreach (float x in new[] { X0 - 0.002f, X1 + 0.002f })
                foreach (float z in new[] { PlateBack + 0.01f, Z1 - 0.004f })
                {
                    B.YCylinder(m, new Vector2(x, z), 0.005f, 0.005f, PlateT, PlateT + 0.004f, 6);
                    B.YDisc(m, new Vector2(x, z), 0f, 0.005f, PlateT + 0.004f, 6);
                }
            m.Current = Paint;
        }

        private static void Case(Mesh m)
        {
            m.Current = Paint;
            B.Box(m, P(X0, Y0, Z0), P(X1, Y1, Z1));
            // Cover band: the lid's lip round the case.
            B.Box(m, P(X0 - Band, BandY, Z0 - Band), P(X1 + Band, BandY + BandH, Z1 + Band));
            // Lid screws.
            m.Current = Steel;
            foreach (float x in new[] { X0 + 0.012f, X1 - 0.012f })
                foreach (float z in new[] { Z0 + 0.01f, (Z0 + Z1) * 0.5f, Z1 - 0.01f })
                {
                    B.YCylinder(m, new Vector2(x, z), 0.0035f, 0.0035f, Y1, Y1 + 0.0015f);
                    B.YDisc(m, new Vector2(x, z), 0f, 0.0035f, Y1 + 0.0015f);
                }
            // Lid: a stamped, raised vent panel with two banks of pressed louvres.
            {
                const float ex0 = -0.15f, ex1 = 0.15f, ez0 = Z0 + 0.03f, ez1 = Z1 - 0.03f, rise = 0.004f, slope = 0.006f;
                m.Current = Paint;
                Emboss(m, ex0, ex1, ez0, ez1, Y1, rise, slope);
                float top = Y1 + rise;
                for (int col = 0; col < 2; col++)
                {
                    float cx = col == 0 ? -0.072f : 0.072f;
                    for (int row = 0; row < 6; row++)
                    {
                        float z = ez1 - slope - 0.016f - row * 0.0215f;
                        Louvre(m, P(cx, top, z), Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY, 0.12f, 0.012f, 0.0045f);
                    }
                }
            }
            // Side latches: a keeper above the band, a lever plate below hooked over it.
            m.Current = Steel;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float z in new[] { Z0 + 0.04f, Z1 - 0.04f })
                {
                    float x0 = sx > 0 ? X1 : X0 - 0.004f, x1 = sx > 0 ? X1 + 0.004f : X0;
                    float xo = sx > 0 ? X1 + Band : X0 - Band;
                    B.Box(m, P(Math.Min(xo, xo + sx * 0.003f), BandY + BandH, z - 0.01f), P(Math.Max(xo, xo + sx * 0.003f), BandY + BandH + 0.011f, z + 0.01f));
                    B.Box(m, P(x0, BandY - 0.034f, z - 0.012f), P(x1, BandY - 0.004f, z + 0.012f));
                    float xl = sx > 0 ? X1 + 0.004f : X0 - 0.004f;
                    B.Box(m, P(Math.Min(xl, xl + sx * 0.003f), BandY - 0.03f, z - 0.008f), P(Math.Max(xl, xl + sx * 0.003f), BandY + BandH + 0.005f, z + 0.008f));
                }
            // Louvres on both sides: pressed hoods bent out of the sheet, open at the bottom.
            m.Current = Paint;
            foreach (float sx in new[] { -1f, 1f })
            {
                float xw = sx > 0 ? X1 : X0;
                for (int i = 0; i < 7; i++)
                {
                    float yh = 0.235f - i * 0.026f;
                    Louvre(m, P(xw, yh, (Z0 + Z1) * 0.5f), Vector3.UnitZ, -Vector3.UnitY, new Vector3(sx, 0f, 0f), 0.064f, 0.014f, 0.0055f);
                }
            }
            m.Current = Paint;
        }

        /// <summary>A pressed louvre in a sheet: the hood is bent out of the surface along its hinge line (centre c,
        /// running along u), curving out to an open lip h across in direction v, d proud at most, pinched closed at both
        /// ends; sheet thickness under it; a dark slot showing through the opening. n is the sheet's outward normal.</summary>
        internal static void Louvre(Mesh m, Vector3 c, Vector3 u, Vector3 v, Vector3 n, float len, float h, float d)
        {
            const int Ns = 22, Nt = 8;
            const float th = 0.0009f, pinch = 0.2f;
            int cur = m.Current;
            Vector3 At(float s, float t)
            {
                float e = MathF.Sin(MathF.Min(1f, (1f - MathF.Abs(s)) / pinch) * MathF.PI * 0.5f);
                float bend = 1f - (1f - t) * (1f - t);
                // The lip pulls in slightly at the pinched ends, as the stamping draws the sheet.
                return c + u * (s * len * 0.5f) + v * (h * t * (0.75f + 0.25f * e)) + n * (d * e * bend);
            }
            Vector3 Nrm(float s, float t)
            {
                const float k = 1e-3f;
                var ds = At(s + k, t) - At(s - k, t);
                var dt = At(s, MathF.Min(1f, t + k)) - At(s, MathF.Max(0f, t - k));
                var r = Vector3.Normalize(Vector3.Cross(ds, dt));
                return Vector3.Dot(r, n) < 0f ? -r : r;
            }
            var o = new Vector3[Ns + 1, Nt + 1];
            var on = new Vector3[Ns + 1, Nt + 1];
            for (int i = 0; i <= Ns; i++)
                for (int j = 0; j <= Nt; j++)
                {
                    float s = -1f + 2f * i / Ns, t = (float)j / Nt;
                    o[i, j] = At(s, t);
                    on[i, j] = Nrm(s, t);
                }
            // Dark slot cut through the sheet, under the hood.
            m.Current = Black;
            {
                float a = len * 0.5f * (1f - pinch * 0.6f);
                var p0 = c + v * (h * 0.3f) + n * 0.0002f;
                var p1 = c + v * (h * 0.97f) + n * 0.0002f;
                m.Flat(p0 - u * a, p0 + u * a, p1 + u * a, p1 - u * a, n);
            }
            m.Current = cur;
            for (int i = 0; i < Ns; i++)
                for (int j = 0; j < Nt; j++)
                {
                    // Outer face.
                    var fo = on[i, j] + on[i + 1, j] + on[i + 1, j + 1] + on[i, j + 1];
                    m.Quad(o[i, j], o[i + 1, j], o[i + 1, j + 1], o[i, j + 1], on[i, j], on[i + 1, j], on[i + 1, j + 1], on[i, j + 1], fo);
                    // Underside, one sheet thickness in.
                    Vector3 I(int a, int b) => o[a, b] - on[a, b] * th;
                    m.Quad(I(i, j), I(i + 1, j), I(i + 1, j + 1), I(i, j + 1), -on[i, j], -on[i + 1, j], -on[i + 1, j + 1], -on[i, j + 1], -fo);
                }
            // The cut lip: a thin strip between the faces at the open edge.
            for (int i = 0; i < Ns; i++)
            {
                var a = o[i, Nt]; var b = o[i + 1, Nt];
                var ai = a - on[i, Nt] * th; var bi = b - on[i + 1, Nt] * th;
                var ln = Vector3.Normalize(Vector3.Cross(b - a, on[i, Nt]));
                if (Vector3.Dot(ln, v) < 0f) ln = -ln;
                m.Quad(a, b, bi, ai, ln, ln, ln, ln, ln);
            }
        }

        /// <summary>A raised stamped panel on a horizontal sheet at y: flat top rise up, sloped sides slope wide.</summary>
        internal static void Emboss(Mesh m, float x0, float x1, float z0, float z1, float y, float rise, float slope)
        {
            float yt = y + rise;
            Vector3 a0 = P(x0, y, z0), a1 = P(x1, y, z0), a2 = P(x1, y, z1), a3 = P(x0, y, z1);
            Vector3 b0 = P(x0 + slope, yt, z0 + slope), b1 = P(x1 - slope, yt, z0 + slope), b2 = P(x1 - slope, yt, z1 - slope), b3 = P(x0 + slope, yt, z1 - slope);
            m.Flat(b0, b1, b2, b3, Vector3.UnitY);
            m.Flat(a0, a1, b1, b0, Vector3.Normalize(new Vector3(0f, slope, -rise)));
            m.Flat(a1, a2, b2, b1, Vector3.Normalize(new Vector3(rise, slope, 0f)));
            m.Flat(a2, a3, b3, b2, Vector3.Normalize(new Vector3(0f, slope, rise)));
            m.Flat(a3, a0, b0, b3, Vector3.Normalize(new Vector3(-rise, slope, 0f)));
        }

        private static void Panel(Mesh m)
        {
            const float border = 0.014f, rise = 0.003f;
            float px0 = X0 + border, px1 = X1 - border, py0 = Y0 + border, py1 = BandY - 0.007f;
            // Raised border round the panel, and the aluminium panel inside it.
            m.Current = Paint;
            B.Box(m, P(X0, Y0, Z1), P(X1, py0, Z1 + rise));
            B.Box(m, P(X0, py1, Z1), P(X1, BandY, Z1 + rise));
            B.Box(m, P(X0, py0, Z1), P(px0, py1, Z1 + rise));
            B.Box(m, P(px1, py0, Z1), P(X1, py1, Z1 + rise));
            m.Current = Aluminium;
            B.Box(m, P(px0, py0, Z1), P(px1, py1, Z1 + 0.001f));
            float f = Z1 + 0.001f; // panel face
            m.Current = Steel;
            foreach (float x in new[] { X0 + border * 0.5f, X1 - border * 0.5f })
                foreach (float y in new[] { Y0 + border * 0.5f, py1 + 0.004f, (Y0 + BandY) * 0.5f })
                    B.Tube(m, P(x, y, Z1 + rise), P(x, y, Z1 + rise + 0.0018f), 0.0035f, 12);

            // Meters: steel bezel, black face, white scale and needle, a zero screw.
            foreach (var (cx, angle) in new[] { (-0.115f, 0.55f), (-0.025f, -0.8f) })
            {
                const float cy = 0.205f, r = 0.034f;
                m.Current = Steel;
                B.Tube(m, P(cx, cy, f), P(cx, cy, f + 0.007f), r + 0.004f, 40);
                m.Current = Black;
                B.Tube(m, P(cx, cy, f + 0.007f), P(cx, cy, f + 0.0075f), r - 0.002f, 40);
                float zf = f + 0.0076f;
                m.Current = White;
                for (int i = 0; i <= 20; i++)
                {
                    float a = MathF.PI * (1.25f - 1.5f * i / 20f);
                    var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    bool major = i % 5 == 0;
                    Flat(m, new Vector2(cx, cy) + d * (r - (major ? 0.011f : 0.008f)), new Vector2(cx, cy) + d * (r - 0.005f), major ? 0.0015f : 0.0008f, zf);
                    if (major) Flat(m, new Vector2(cx, cy) + d * (r - 0.0175f), new Vector2(cx, cy) + d * (r - 0.0145f), 0.0022f, zf);
                }
                var nd = new Vector2(MathF.Cos(MathF.PI * 0.5f + angle), MathF.Sin(MathF.PI * 0.5f + angle));
                Flat(m, new Vector2(cx, cy) - nd * 0.006f, new Vector2(cx, cy) + nd * (r - 0.007f), 0.0013f, zf + 0.0005f);
                m.Current = Black;
                B.Tube(m, P(cx, cy, zf), P(cx, cy, zf + 0.0018f), 0.003f, 12);
                m.Current = Steel;
                Screw(m, P(cx, cy - r - 0.009f, f), Vector3.UnitZ, 0.0028f);
            }

            // Lamps: four guarded lenses in a row.
            int k = 0;
            foreach (int col in new[] { Red, Amber, Green, Green })
            {
                float x = 0.05f + k++ * 0.03f, y = 0.243f;
                m.Current = Steel;
                B.Tube(m, P(x, y, f), P(x, y, f + 0.006f), 0.009f, 6);
                foreach (float s in new[] { -1f, 1f })
                    B.Box(m, P(x + s * 0.0105f - 0.001f, y - 0.008f, f), P(x + s * 0.0105f + 0.001f, y + 0.008f, f + 0.014f));
                m.Current = col;
                Dome(m, P(x, y, f + 0.006f), 0.0065f);
            }

            // Ammunition selector: a black pointer knob over a white-marked dial of five positions.
            {
                const float x = 0.095f, y = 0.18f;
                m.Current = White;
                for (int i = 0; i < 5; i++)
                {
                    float a = MathF.PI * (0.85f - 0.175f * i);
                    var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    Flat(m, new Vector2(x, y) + d * 0.024f, new Vector2(x, y) + d * 0.031f, 0.0016f, f + 0.0002f);
                    Flat(m, new Vector2(x, y) + d * 0.036f, new Vector2(x, y) + d * 0.04f, 0.0035f, f + 0.0002f);
                }
                m.Current = Black;
                B.Tube(m, P(x, y, f), P(x, y, f + 0.004f), 0.02f, 40);
                // Pointer bar.
                var dir = new Vector2(MathF.Cos(MathF.PI * 0.675f), MathF.Sin(MathF.PI * 0.675f));
                var side = new Vector2(-dir.Y, dir.X) * 0.006f;
                var tip = new Vector2(x, y) + dir * 0.022f; var tail = new Vector2(x, y) - dir * 0.014f;
                B.Box(m, P(x - 0.006f, y - 0.006f, f + 0.004f), P(x + 0.006f, y + 0.006f, f + 0.016f));
                Bar(m, tail, tip, 0.009f, f + 0.004f, f + 0.016f);
                m.Current = White;
                Flat(m, new Vector2(x, y) + dir * 0.008f, tip - dir * 0.002f, 0.0016f, f + 0.0162f);
            }

            // Range unit: a steel bezel with four thumbwheels, white digits showing in the window.
            {
                const float cx = -0.075f, cy = 0.125f, cw = 0.016f;
                float x0 = cx - 2f * cw - 0.006f, x1 = cx + 2f * cw + 0.006f;
                m.Current = Steel;
                B.Box(m, P(x0, cy - 0.024f, f), P(x1, cy - 0.016f, f + 0.012f));
                B.Box(m, P(x0, cy + 0.016f, f), P(x1, cy + 0.024f, f + 0.012f));
                for (int i = 0; i <= 4; i++)
                {
                    float x = cx - 2f * cw + i * cw;
                    float xa = i == 0 ? x0 : x - 0.0012f, xb = i == 4 ? x1 : x + 0.0012f;
                    B.Box(m, P(xa, cy - 0.016f, f), P(xb, cy + 0.016f, f + 0.012f));
                }
                for (int i = 0; i < 4; i++)
                {
                    float x = cx - 1.5f * cw + i * cw;
                    m.Current = Black;
                    B.Tube(m, P(x - cw * 0.5f + 0.0013f, cy, f + 0.004f), P(x + cw * 0.5f - 0.0013f, cy, f + 0.004f), 0.0135f, 20);
                    m.Current = White;
                    B.Box(m, P(x - 0.0028f, cy - 0.0045f, f + 0.0172f), P(x + 0.0028f, cy + 0.0045f, f + 0.0178f));
                }
                // A legend strip under it.
                m.Current = Black;
                B.Box(m, P(x0, cy - 0.036f, f), P(x1, cy - 0.029f, f + 0.0005f));
                m.Current = White;
                for (int i = 0; i < 4; i++) B.Box(m, P(cx - 1.5f * cw + i * cw - 0.004f, cy - 0.0335f, f + 0.0005f), P(cx - 1.5f * cw + i * cw + 0.004f, cy - 0.0315f, f + 0.0008f));
            }

            // Gain knob and two fuse holders.
            {
                const float x = 0.02f, y = 0.125f;
                m.Current = Black;
                B.Tube(m, P(x, y, f), P(x, y, f + 0.004f), 0.015f, 32);
                B.Tube(m, P(x, y, f + 0.004f), P(x, y, f + 0.018f), 0.011f, 12, 0.0098f);
                m.Current = White;
                Flat(m, new Vector2(x, y + 0.002f), new Vector2(x, y + 0.0095f), 0.0013f, f + 0.0182f);
                foreach (float fx in new[] { 0.095f, 0.13f })
                {
                    m.Current = Steel;
                    B.Tube(m, P(fx, y, f), P(fx, y, f + 0.003f), 0.009f, 6);
                    m.Current = Black;
                    B.Tube(m, P(fx, y, f + 0.003f), P(fx, y, f + 0.016f), 0.0072f, 18);
                    B.Tube(m, P(fx, y, f + 0.016f), P(fx, y, f + 0.019f), 0.0072f, 18, 0.006f);
                    m.Current = White;
                    Flat(m, new Vector2(fx - 0.004f, y - 0.015f), new Vector2(fx + 0.004f, y - 0.015f), 0.0016f, f + 0.0002f);
                }
            }

            // Toggles: hex bushings, tilted levers with ball ends; the first under a red flip guard.
            for (int i = 0; i < 3; i++)
            {
                float x = -0.14f + i * 0.032f, y = 0.065f;
                m.Current = Steel;
                B.Tube(m, P(x, y, f), P(x, y, f + 0.0035f), 0.0075f, 6);
                B.Tube(m, P(x, y, f + 0.0035f), P(x, y, f + 0.009f), 0.004f, 16);
                var tip = P(x, y + (i == 1 ? -0.009f : 0.009f), f + 0.025f);
                B.Tube(m, P(x, y, f + 0.008f), tip, 0.0018f, 10, 0.0014f);
                B.Tube(m, tip, tip + Vector3.Normalize(tip - P(x, y, f + 0.008f)) * 0.0045f, 0.0027f, 10);
                m.Current = White;
                Flat(m, new Vector2(x - 0.004f, y + 0.02f), new Vector2(x + 0.004f, y + 0.02f), 0.0016f, f + 0.0002f);
                Flat(m, new Vector2(x - 0.004f, y - 0.02f), new Vector2(x + 0.004f, y - 0.02f), 0.0016f, f + 0.0002f);
                if (i == 0)
                {
                    // Flip guard: a red cover hinged at the top, closed over the lever.
                    m.Current = Steel;
                    B.Box(m, P(x - 0.011f, y + 0.014f, f), P(x + 0.011f, y + 0.019f, f + 0.006f));
                    B.Tube(m, P(x - 0.011f, y + 0.017f, f + 0.006f), P(x + 0.011f, y + 0.017f, f + 0.006f), 0.002f, 10);
                    m.Current = Red;
                    B.Box(m, P(x - 0.0085f, y - 0.015f, f + 0.0275f), P(x + 0.0085f, y + 0.017f, f + 0.029f));
                    foreach (float s in new[] { -1f, 1f })
                        B.Box(m, P(x + s * 0.0085f - 0.0008f, y - 0.015f, f + 0.012f), P(x + s * 0.0085f + 0.0008f, y + 0.017f, f + 0.029f));
                    B.Box(m, P(x - 0.0085f, y - 0.0165f, f + 0.012f), P(x + 0.0085f, y - 0.015f, f + 0.029f));
                }
            }

            // Push buttons: square bezels and caps; the last one red behind a guard.
            for (int i = 0; i < 3; i++)
            {
                float x = -0.035f + i * 0.022f, y = 0.065f;
                m.Current = Steel;
                B.Box(m, P(x - 0.009f, y - 0.009f, f), P(x + 0.009f, y + 0.009f, f + 0.0035f));
                m.Current = i == 2 ? Red : Black;
                B.Box(m, P(x - 0.0065f, y - 0.0065f, f + 0.0035f), P(x + 0.0065f, y + 0.0065f, f + 0.0085f));
                m.Current = White;
                if (i < 2) Flat(m, new Vector2(x - 0.0035f, y), new Vector2(x + 0.0035f, y), 0.001f, f + 0.0086f);
                if (i == 2)
                {
                    m.Current = Steel;
                    foreach (float s in new[] { -1f, 1f })
                        B.Box(m, P(x + s * 0.009f - 0.001f, y - 0.009f, f + 0.0035f), P(x + s * 0.009f + 0.001f, y + 0.009f, f + 0.015f));
                }
            }

            // Data plate: aluminium with black fields and four rivets.
            m.Current = Aluminium;
            B.Box(m, P(0.045f, 0.045f, f), P(0.155f, 0.09f, f + 0.0012f));
            m.Current = Black;
            B.Box(m, P(0.052f, 0.08f, f + 0.0012f), P(0.148f, 0.085f, f + 0.0016f));
            for (int i = 0; i < 3; i++)
            {
                B.Box(m, P(0.052f, 0.052f + i * 0.008f, f + 0.0012f), P(0.088f, 0.0555f + i * 0.008f, f + 0.0016f));
                B.Box(m, P(0.094f, 0.052f + i * 0.008f, f + 0.0012f), P(0.148f - i * 0.012f, 0.0555f + i * 0.008f, f + 0.0016f));
            }
            m.Current = Steel;
            foreach (float x in new[] { 0.049f, 0.151f })
                foreach (float y in new[] { 0.049f, 0.086f })
                    Dome(m, P(x, y, f + 0.0012f), 0.0018f);

            // Pull handles either side of the panel.
            foreach (float x in new[] { X0 + 0.007f, X1 - 0.007f })
            {
                float ya = 0.07f, yb = 0.22f, zo = Z1 + rise + 0.028f;
                m.Current = Steel;
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x, ya, Z1 + rise), P(x, ya, zo), P(x, yb, zo), P(x, yb, Z1 + rise) }), 0.0055f, 14);
                foreach (float y in new[] { ya, yb })
                {
                    B.Box(m, P(x - 0.008f, y - 0.011f, Z1 + rise), P(x + 0.008f, y + 0.011f, Z1 + rise + 0.0035f));
                    Screw(m, P(x, y + 0.007f, Z1 + rise + 0.0035f), Vector3.UnitZ, 0.002f);
                    Screw(m, P(x, y - 0.007f, Z1 + rise + 0.0035f), Vector3.UnitZ, 0.002f);
                }
            }
            m.Current = Paint;
        }

        /// <summary>A flat bar from a to b (in the panel plane), w wide, between z0 and z1.</summary>
        internal static void Bar(Mesh m, Vector2 a, Vector2 b, float w, float z0, float z1)
        {
            var d = Vector2.Normalize(b - a);
            var s = new Vector2(-d.Y, d.X) * (w * 0.5f);
            Vector3 Q(Vector2 p, float z) => new(p.X, p.Y, z);
            Vector2 a0 = a - s, a1 = a + s, b0 = b - s, b1 = b + s;
            m.Flat(Q(a0, z1), Q(b0, z1), Q(b1, z1), Q(a1, z1), Vector3.UnitZ);
            var n0 = new Vector3(-s.X, -s.Y, 0f); var n1 = new Vector3(s.X, s.Y, 0f);
            m.Flat(Q(a0, z0), Q(b0, z0), Q(b0, z1), Q(a0, z1), Vector3.Normalize(n0));
            m.Flat(Q(a1, z0), Q(b1, z0), Q(b1, z1), Q(a1, z1), Vector3.Normalize(n1));
            var nd = new Vector3(d.X, d.Y, 0f);
            m.Flat(Q(b0, z0), Q(b1, z0), Q(b1, z1), Q(b0, z1), nd);
            m.Flat(Q(a0, z0), Q(a1, z0), Q(a1, z1), Q(a0, z1), -nd);
        }

        private static void Back(Mesh m)
        {
            float b = Z0;
            // Junction box on the base plate behind the case: every cable from the back ends in it.
            const float jx0 = -0.14f, jx1 = 0.14f, jy1 = 0.075f;
            float jz0 = PlateBack + 0.008f, jz1 = Z0 - 0.022f;
            m.Current = Paint;
            B.Box(m, P(jx0, PlateT, jz0), P(jx1, jy1, jz1));
            B.Box(m, P(jx0 - 0.002f, jy1, jz0 - 0.002f), P(jx1 + 0.002f, jy1 + 0.005f, jz1 + 0.002f));   // lid
            m.Current = Steel;
            foreach (float x in new[] { jx0 + 0.008f, jx1 - 0.008f, 0f })
                foreach (float z in new[] { jz0 + 0.006f, jz1 - 0.006f })
                {
                    B.YCylinder(m, new Vector2(x, z), 0.003f, 0.003f, jy1 + 0.005f, jy1 + 0.0065f);
                    B.YDisc(m, new Vector2(x, z), 0f, 0.003f, jy1 + 0.0065f);
                }
            // Spare entries at the ends of the junction box, closed with hex blanking plugs.
            foreach (float sx in new[] { -1f, 1f })
            {
                float gx = sx * jx1, gz = (jz0 + jz1) * 0.5f;
                B.Tube(m, P(gx, 0.035f, gz), P(gx + sx * 0.004f, 0.035f, gz), 0.0095f, 24);
                B.Tube(m, P(gx + sx * 0.004f, 0.035f, gz), P(gx + sx * 0.011f, 0.035f, gz), 0.0075f, 6);
            }

            int i = 0;
            foreach (float x in new[] { -0.11f, -0.04f, 0.04f, 0.11f })
            {
                float y = i % 3 == 0 ? 0.2f : 0.165f, r = i % 3 == 0 ? 0.012f : 0.0145f;
                i++;
                // Square flange with four screws.
                m.Current = Steel;
                float h = r + 0.009f;
                B.Box(m, P(x - h, y - h, b - 0.003f), P(x + h, y + h, b));
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                        Screw(m, P(x + sx * (h - 0.0045f), y + sy * (h - 0.0045f), b - 0.003f), -Vector3.UnitZ, 0.0022f);
                // Shell, knurled coupling nut, backshell tapering to the cable.
                B.Tube(m, P(x, y, b - 0.003f), P(x, y, b - 0.012f), r, 24);
                m.Current = Black;
                Knurl(m, P(x, y, b - 0.026f), b - 0.012f, r + 0.003f, r + 0.003f, 24);
                m.Current = Steel;
                B.Tube(m, P(x, y, b - 0.026f), P(x, y, b - 0.04f), r, 24, 0.0068f);
                // Cable: back, a wide bend down, into a gland on the junction box lid.
                m.Current = Black;
                float cz = b - 0.04f, gz = (jz0 + jz1) * 0.5f + (i % 2 == 0 ? 0.008f : -0.008f);
                B.Sweep(m, B.Rounded(new List<Vector3> { P(x, y, cz), P(x, y, gz), P(x, jy1 + 0.02f, gz) }), 0.006f, 14);
                m.Current = Steel;
                B.YCylinder(m, new Vector2(x, gz), 0.0085f, 0.0085f, jy1 + 0.005f, jy1 + 0.012f, 6);
                B.YCylinder(m, new Vector2(x, gz), 0.0075f, 0.0068f, jy1 + 0.012f, jy1 + 0.022f);
            }

            // Ground stud and braided strap down to the base plate.
            {
                var stud = P(0.16f, 0.06f, b);
                m.Current = Brass;
                B.Tube(m, stud, stud - Vector3.UnitZ * 0.008f, 0.0045f, 6);
                m.Current = Steel;
                float sz = b - 0.009f;
                var pts = new List<Vector3> { P(0.16f, 0.06f, sz), P(0.16f, 0.03f, sz - 0.004f), P(0.165f, PlateT + 0.012f, sz - 0.01f), P(0.17f, PlateT + 0.0012f, sz - 0.03f) };
                for (int s = 0; s + 1 < pts.Count; s++)
                {
                    var a = pts[s]; var c = pts[s + 1];
                    var d = Vector3.Normalize(c - a);
                    var side = Vector3.UnitX * 0.007f;
                    var n = Vector3.Normalize(Vector3.Cross(side, d));
                    if (n.Z > 0f && s == 0) n = -n;
                    m.Quad(a - side, c - side, c + side, a + side, n, n, n, n, n);
                    m.Quad(a + side, c + side, c - side, a - side, -n, -n, -n, -n, -n);
                }
                m.Current = Brass;
                B.YCylinder(m, new Vector2(0.17f, sz - 0.03f), 0.005f, 0.005f, PlateT, PlateT + 0.004f, 6);
                B.YDisc(m, new Vector2(0.17f, sz - 0.03f), 0f, 0.005f, PlateT + 0.004f, 6);
            }
            m.Current = Paint;
        }

        // ---- Mechanical FCS: the smallest, for a light tank turret ----
        // A boxy rear body on a base plate; above, a dial box with two sweeping dials behind one rounded window; below,
        // two knob housings with large knobs, each turning a skirt marked with white increments; two round pull knobs.
        // Drawn at design size, then scaled (user, 2026-12-18): 1.5 x the first fit beside the vanilla elevation hand
        // wheel (0.20 m across; the laying drive is 0.265 x 0.20 x 0.20 m).
        internal const float MechScale = 0.85f * 1.5f;
        internal const float MechX = 0.24f * MechScale, MechY = 0.22f * MechScale, MechZ = 0.16f * MechScale;

        internal static Mesh BuildMechanical()
        {
            var m = MechanicalAtDesignSize();
            for (int i = 0; i < m.P.Count; i++) m.P[i] *= MechScale;
            for (int i = 0; i < m.UV.Count; i++) m.UV[i] *= MechScale;
            // Centred over the part's origin across and front to back, so the part's box fits it exactly.
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var shift = new Vector3(-(lo.X + hi.X) * 0.5f, -lo.Y, -(lo.Z + hi.Z) * 0.5f);
            for (int i = 0; i < m.P.Count; i++) m.P[i] += shift;
            return m;
        }

        private static Vector3? mechSize;

        /// <summary>The Mechanical FCS model's bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 MechanicalSize()
        {
            if (mechSize is Vector3 s) return s;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in BuildMechanical().P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            mechSize = hi - lo;
            return hi - lo;
        }

        private static Mesh MechanicalAtDesignSize()
        {
            const float MechX = 0.24f, MechZ = 0.16f;
            var m = new Mesh();
            const float bz0 = -0.07f, bz1 = 0.01f;           // body
            const float dy0 = 0.115f, dy1 = 0.195f, dz1 = 0.045f; // dial box: from the body face forward to dz1
            const float hz1 = 0.04f;                          // knob housings' face

            // Base plate with bolts, the body on it.
            m.Current = Paint;
            B.Box(m, P(-MechX * 0.5f, 0f, -MechZ * 0.5f), P(MechX * 0.5f, 0.006f, bz1 + 0.012f));
            m.Current = Steel;
            foreach (float x in new[] { -0.105f, 0.105f })
                foreach (float z in new[] { -0.066f, 0.008f })
                {
                    B.YCylinder(m, new Vector2(x, z), 0.005f, 0.005f, 0.006f, 0.01f, 6);
                    B.YDisc(m, new Vector2(x, z), 0f, 0.005f, 0.01f, 6);
                }
            m.Current = Paint;
            B.Box(m, P(-0.1f, 0.006f, bz0), P(0.1f, dy0, bz1));

            // Dial box: case, corner screws, a rounded window with two dials, an input-shaft housing on top.
            B.Box(m, P(-0.115f, dy0, bz0 + 0.02f), P(0.115f, dy1, dz1));
            m.Current = Steel;
            foreach (float x in new[] { -0.106f, 0.106f })
                foreach (float y in new[] { dy0 + 0.009f, dy1 - 0.009f })
                    B.Tube(m, P(x, y, dz1), P(x, y, dz1 + 0.0015f), 0.0035f, 12);
            float wy = (dy0 + dy1) * 0.5f, wr = 0.033f, wx = 0.052f; // window: stadium of radius wr round two centres ±wx
            m.Current = Steel;
            Stadium(m, wx, wy, wr + 0.005f, wr, dz1, dz1 + 0.003f);     // bezel
            m.Current = Black;
            StadiumFill(m, wx, wy, wr, dz1 + 0.0005f);
            foreach (var (cx, ang) in new[] { (-wx, 2.3f), (wx, -0.7f) })
            {
                float r = 0.029f, zf = dz1 + 0.001f;
                m.Current = White;
                for (int i = 0; i < 40; i++) // ticks the whole way round: a sweeping dial
                {
                    float a = 2f * MathF.PI * i / 40f;
                    var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    float inner = i % 5 == 0 ? r - 0.008f : r - 0.0045f;
                    Flat(m, new Vector2(cx, wy) + d * inner, new Vector2(cx, wy) + d * (r - 0.0015f), i % 5 == 0 ? 0.0016f : 0.0009f, zf);
                }
                for (int i = 0; i < 8; i++) // numeral blocks inside the long ticks
                {
                    float a = 2f * MathF.PI * i / 8f;
                    var c = new Vector2(cx, wy) + new Vector2(MathF.Cos(a), MathF.Sin(a)) * (r - 0.0125f);
                    Flat(m, c - new Vector2(0f, 0.002f), c + new Vector2(0f, 0.002f), 0.0022f, zf);
                }
                var nd = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                Flat(m, new Vector2(cx, wy) - nd * 0.006f, new Vector2(cx, wy) + nd * (r - 0.004f), 0.0022f, zf + 0.0006f);
                m.Current = Black;
                B.Tube(m, P(cx, wy, zf), P(cx, wy, zf + 0.002f), 0.0035f, 16);
            }
            m.Current = Paint;
            B.YCylinder(m, new Vector2(0.06f, -0.02f), 0.017f, 0.017f, dy1, dy1 + 0.022f);
            B.YDisc(m, new Vector2(0.06f, -0.02f), 0f, 0.017f, dy1 + 0.022f);
            m.Current = Steel;
            B.YCylinder(m, new Vector2(0.06f, -0.02f), 0.02f, 0.02f, dy1, dy1 + 0.004f, 6);
            B.YDisc(m, new Vector2(0.06f, -0.02f), 0.017f, 0.02f, dy1 + 0.004f, 6);

            // Knob housings and the knobs.
            foreach (float x in new[] { -0.045f, 0.045f })
            {
                const float ky = 0.065f;
                m.Current = Paint;
                B.Box(m, P(x - 0.036f, 0.025f, bz1 - 0.005f), P(x + 0.036f, 0.105f, hz1));
                m.Current = Steel;
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                        B.Tube(m, P(x + sx * 0.03f, ky + sy * 0.034f, hz1), P(x + sx * 0.03f, ky + sy * 0.034f, hz1 + 0.0015f), 0.003f, 12);
                // Fixed white index on the housing above the skirt.
                m.Current = White;
                Flat(m, new Vector2(x, ky + 0.033f), new Vector2(x, ky + 0.039f), 0.0025f, hz1 + 0.0002f);
                // Skirt: a black ring turning with the knob, white increments round its face.
                m.Current = Black;
                B.Tube(m, P(x, ky, hz1), P(x, ky, hz1 + 0.007f), 0.031f, 48);
                m.Current = White;
                for (int i = 0; i < 36; i++)
                {
                    float a = 2f * MathF.PI * i / 36f;
                    var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    float inner = i % 6 == 0 ? 0.021f : i % 3 == 0 ? 0.024f : 0.026f;
                    Flat(m, new Vector2(x, ky) + d * inner, new Vector2(x, ky) + d * 0.03f, i % 6 == 0 ? 0.0018f : 0.001f, hz1 + 0.0071f);
                }
                // The knob: fluted grip, a domed-off face with a white index line.
                m.Current = Black;
                Knurl(m, P(x, ky, hz1 + 0.007f), hz1 + 0.03f, 0.019f, 0.0175f, 40);
                B.Tube(m, P(x, ky, hz1 + 0.03f), P(x, ky, hz1 + 0.033f), 0.0175f, 28, 0.015f);
                m.Current = White;
                Flat(m, new Vector2(x, ky + 0.003f), new Vector2(x, ky + 0.0145f), 0.002f, hz1 + 0.0332f);
            }

            // Two round pull knobs either side of the housings: a hex bushing with a lock nut, a short shaft, and a
            // black mushroom knob with a white band.
            foreach (float x in new[] { -0.092f, 0.092f })
            {
                const float y = 0.085f;
                var f0 = P(x, y, bz1);
                m.Current = Steel;
                B.Tube(m, f0, f0 + Vector3.UnitZ * 0.003f, 0.0075f, 32);
                B.Tube(m, f0 + Vector3.UnitZ * 0.003f, f0 + Vector3.UnitZ * 0.007f, 0.0062f, 6);
                B.Tube(m, f0 + Vector3.UnitZ * 0.007f, f0 + Vector3.UnitZ * 0.011f, 0.0042f, 16);
                B.Tube(m, f0 + Vector3.UnitZ * 0.011f, f0 + Vector3.UnitZ * 0.017f, 0.0022f, 12);
                m.Current = Black;
                B.Tube(m, f0 + Vector3.UnitZ * 0.017f, f0 + Vector3.UnitZ * 0.019f, 0.0035f, 16, 0.0075f);
                B.Tube(m, f0 + Vector3.UnitZ * 0.019f, f0 + Vector3.UnitZ * 0.027f, 0.0075f, 28);
                m.Current = White;
                B.Tube(m, f0 + Vector3.UnitZ * 0.0225f, f0 + Vector3.UnitZ * 0.0235f, 0.0077f, 28);
                m.Current = Black;
                var cap = f0 + Vector3.UnitZ * 0.027f;
                m.Current = Black;
                Flatten(m, cap, 0.0075f, 0.0025f);
            }

            DataPlate(m, 0f, 0.073f, bz0, 0.13f, 0.07f); // clear of the brackets below
            MechDetail(m, bz0, bz1, dy0, dy1, dz1, hz1, wx, wy, wr);
            m.Current = Paint;
            return m;
        }

        /// <summary>The finer detail of the Mechanical FCS.</summary>
        private static void MechDetail(Mesh m, float bz0, float bz1, float dy0, float dy1, float dz1, float hz1, float wx, float wy, float wr)
        {
            // Screws round the window bezel.
            m.Current = Steel;
            foreach (float x in new[] { -wx, 0f, wx })
                foreach (float s in new[] { -1f, 1f })
                    Screw(m, P(x, wy + s * (wr + 0.0025f), dz1 + 0.003f), Vector3.UnitZ, 0.0018f);
            foreach (float s in new[] { -1f, 1f })
                Screw(m, P(s * (wx + wr + 0.0025f), wy, dz1 + 0.003f), Vector3.UnitZ, 0.0018f);

            // Screwed cover plates: body -x side, both dial box sides.
            CoverX(m, -0.1f, -1f, 0.02f, 0.1f, bz0 + 0.008f, bz1 - 0.008f);
            CoverX(m, -0.115f, -1f, dy0 + 0.01f, dy1 - 0.01f, bz0 + 0.028f, dz1 - 0.008f);
            CoverX(m, 0.115f, 1f, dy0 + 0.01f, dy1 - 0.01f, bz0 + 0.028f, dz1 - 0.008f);

            // Input coupling on the body +x side: a bolted flange, a shaft and a universal joint.
            {
                var c = P(0.1f, 0.06f, -0.03f);
                m.Current = Paint;
                B.Tube(m, c, c + Vector3.UnitX * 0.006f, 0.022f, 32);
                m.Current = Steel;
                for (int i = 0; i < 4; i++)
                {
                    float a = MathF.PI * 0.25f + MathF.PI * 0.5f * i;
                    var bc = c + new Vector3(0.006f, MathF.Sin(a) * 0.016f, MathF.Cos(a) * 0.016f);
                    B.Tube(m, bc, bc + Vector3.UnitX * 0.0025f, 0.0032f, 6);
                }
                B.Tube(m, c + Vector3.UnitX * 0.006f, c + Vector3.UnitX * 0.011f, 0.011f, 24);
                B.Tube(m, c + Vector3.UnitX * 0.011f, c + Vector3.UnitX * 0.016f, 0.006f, 16);
                // Yokes either side of a cross.
                foreach (float s in new[] { -1f, 1f })
                    B.Box(m, P(0.116f, c.Y + s * 0.007f - 0.002f, c.Z - 0.004f), P(0.1195f, c.Y + s * 0.007f + 0.002f, c.Z + 0.004f));
                B.Box(m, P(0.115f, c.Y - 0.0095f, c.Z - 0.0045f), P(0.117f, c.Y + 0.0095f, c.Z + 0.0045f));
                B.Tube(m, P(0.1178f, c.Y - 0.0075f, c.Z), P(0.1178f, c.Y + 0.0075f, c.Z), 0.0018f, 10);
                // Grease nipple beside it.
                m.Current = Brass;
                var g = P(0.1f, 0.095f, -0.05f);
                B.Tube(m, g, g + Vector3.UnitX * 0.003f, 0.0028f, 6);
                B.Tube(m, g + Vector3.UnitX * 0.003f, g + Vector3.UnitX * 0.007f, 0.0014f, 10);
                Ball(m, g + Vector3.UnitX * 0.0075f, 0.0022f);
            }

            // Angle brackets bolting the body down at the back.
            foreach (float x in new[] { -0.07f, 0.07f })
            {
                m.Current = Paint;
                B.Box(m, P(x - 0.015f, 0.006f, bz0 - 0.012f), P(x + 0.015f, 0.009f, bz0));
                B.Box(m, P(x - 0.015f, 0.006f, bz0 - 0.003f), P(x + 0.015f, 0.032f, bz0));
                foreach (float s in new[] { -1f, 1f }) // gussets
                    B.Box(m, P(x + s * 0.012f - 0.0012f, 0.009f, bz0 - 0.011f), P(x + s * 0.012f + 0.0012f, 0.02f, bz0 - 0.003f));
                m.Current = Steel;
                B.YCylinder(m, new Vector2(x, bz0 - 0.0075f), 0.004f, 0.004f, 0.009f, 0.012f, 6);
                B.YDisc(m, new Vector2(x, bz0 - 0.0075f), 0f, 0.004f, 0.012f, 6);
                Screw(m, P(x, 0.022f, bz0 - 0.003f), -Vector3.UnitZ, 0.003f);
            }

            // Knob lock levers: a boss and a short flat lever with a black tip, beside each knob.
            foreach (float x in new[] { -0.045f, 0.045f })
            {
                const float ky = 0.065f;
                var piv = P(x + 0.027f, ky - 0.027f, hz1);
                m.Current = Steel;
                B.Tube(m, piv, piv + Vector3.UnitZ * 0.006f, 0.0045f, 16);
                var dir = Vector3.Normalize(new Vector3(0.6f, -0.8f, 0f));
                var side = new Vector3(-dir.Y, dir.X, 0f);
                var a = piv + Vector3.UnitZ * 0.004f;
                var b = a + dir * 0.014f;
                m.Flat(a - side * 0.002f, b - side * 0.0015f, b + side * 0.0015f, a + side * 0.002f, Vector3.UnitZ);
                m.Current = Black;
                Ball(m, b, 0.003f);
            }

            // Linkage rod off the top shaft housing, back to a clevis.
            {
                var s0 = P(0.06f, dy1 + 0.012f, -0.037f);
                var s1 = P(0.06f, dy1 + 0.012f, -0.074f);
                m.Current = Paint;
                B.Tube(m, s0 + Vector3.UnitZ * 0.003f, s0 - Vector3.UnitZ * 0.004f, 0.007f, 16);
                m.Current = Steel;
                B.Tube(m, s0, s1 + Vector3.UnitZ * 0.008f, 0.0035f, 14);
                B.Tube(m, s1 + Vector3.UnitZ * 0.012f, s1 + Vector3.UnitZ * 0.008f, 0.0045f, 6); // lock nut
                foreach (float sx in new[] { -1f, 1f })
                    B.Box(m, P(s1.X + sx * 0.0045f - 0.0012f, s1.Y - 0.005f, s1.Z), P(s1.X + sx * 0.0045f + 0.0012f, s1.Y + 0.005f, s1.Z + 0.009f));
                B.Box(m, P(s1.X - 0.0057f, s1.Y - 0.005f, s1.Z + 0.008f), P(s1.X + 0.0057f, s1.Y + 0.005f, s1.Z + 0.01f));
                B.Tube(m, P(s1.X - 0.0075f, s1.Y, s1.Z + 0.004f), P(s1.X + 0.0075f, s1.Y, s1.Z + 0.004f), 0.0016f, 10);
            }

            // A locking pin in the left knob housing, chained to an eye on the dial box.
            {
                var eye = P(-0.1175f, dy0 + 0.02f, 0.012f);
                var pin = P(-0.0835f, 0.088f, 0.03f);
                m.Current = Steel;
                B.Tube(m, eye + Vector3.UnitX * 0.0025f, eye - Vector3.UnitX * 0.001f, 0.004f, 6);
                B.Sweep(m, Loop(eye - Vector3.UnitX * 0.003f, Vector3.UnitY, Vector3.UnitZ, 0.0035f, 0.0035f), 0.0011f, 8);
                // The pin: a shank into the housing side, a collar, and a ring handle.
                B.Tube(m, pin + Vector3.UnitX * 0.004f, pin - Vector3.UnitX * 0.004f, 0.0022f, 12);
                B.Tube(m, pin - Vector3.UnitX * 0.004f, pin - Vector3.UnitX * 0.006f, 0.0035f, 16);
                var ring = pin - Vector3.UnitX * 0.0125f;
                B.Sweep(m, Loop(ring, Vector3.UnitX, Vector3.UnitZ, 0.0065f, 0.0065f), 0.0012f, 8);
                // The chain: oval links alternating in plane, hanging in a shallow curve between them.
                var a = eye - Vector3.UnitX * 0.003f - Vector3.UnitY * 0.0035f;
                var b = ring + Vector3.UnitX * 0.0065f;
                float len = Vector3.Distance(a, b) * 1.15f;
                int links = Math.Max(3, (int)(len / 0.0065f));
                var prev = a;
                for (int i = 1; i <= links; i++)
                {
                    float s = i / (float)links;
                    var p = Vector3.Lerp(a, b, s) + new Vector3(-0.012f, -0.006f, 0f) * (4f * s * (1f - s));
                    var mid = (prev + p) * 0.5f;
                    var along = Vector3.Normalize(p - prev);
                    var across = Vector3.Normalize(Vector3.Cross(along, i % 2 == 0 ? Vector3.UnitZ : Vector3.UnitY));
                    B.Sweep(m, Loop(mid, along, across, Vector3.Distance(prev, p) * 0.5f + 0.0015f, 0.0024f), 0.0008f, 6);
                    prev = p;
                }
            }
            m.Current = Paint;
        }

        /// <summary>A cover plate on a side face at x (facing sx), with a screw near each corner and mid-edge.</summary>
        private static void CoverX(Mesh m, float x, float sx, float y0, float y1, float z0, float z1)
        {
            const float t = 0.0015f;
            m.Current = Paint;
            B.Box(m, P(sx > 0 ? x : x - t, y0, z0), P(sx > 0 ? x + t : x, y1, z1));
            m.Current = Steel;
            float xs = x + sx * t;
            foreach (float y in new[] { y0 + 0.006f, y1 - 0.006f })
                foreach (float z in new[] { z0 + 0.006f, (z0 + z1) * 0.5f, z1 - 0.006f })
                    Screw(m, P(xs, y, z), Vector3.UnitX * sx, 0.0022f);
        }

        /// <summary>A shallow dome on +z at c: radius r, height h.</summary>
        internal static void Flatten(Mesh m, Vector3 c, float r, float h)
        {
            const int n = 28, rings = 4;
            for (int j = 0; j < rings; j++)
            {
                float p0 = MathF.PI * 0.5f * j / rings, p1 = MathF.PI * 0.5f * (j + 1) / rings;
                for (int i = 0; i < n; i++)
                {
                    float t0 = 2f * MathF.PI * i / n, t1 = 2f * MathF.PI * (i + 1) / n;
                    Vector3 V(float t, float p) => new(MathF.Cos(t) * MathF.Cos(p) * r, MathF.Sin(t) * MathF.Cos(p) * r, MathF.Sin(p) * h);
                    Vector3 N(float t, float p) => Vector3.Normalize(new Vector3(MathF.Cos(t) * MathF.Cos(p) / r, MathF.Sin(t) * MathF.Cos(p) / r, MathF.Sin(p) / h));
                    m.Quad(c + V(t0, p0), c + V(t1, p0), c + V(t1, p1), c + V(t0, p1), N(t0, p0), N(t1, p0), N(t1, p1), N(t0, p1),
                           Vector3.Normalize(N(t0, p0) + N(t1, p1)));
                }
            }
        }

        /// <summary>A pan-head screw on a face (normal n) with a slot across it.</summary>
        internal static void Screw(Mesh m, Vector3 at, Vector3 n, float r)
        {
            int keep = m.Current;
            m.Current = Steel;
            B.Tube(m, at, at + n * (r * 0.45f), r, 12, r * 0.8f);
            m.Current = Black;
            var u = Math.Abs(n.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
            var top = at + n * (r * 0.46f);
            var w = Vector3.Cross(n, u) * (r * 0.18f);
            u *= r * 0.8f;
            m.Flat(top - u - w, top + u - w, top + u + w, top - u + w, n);
            m.Current = keep;
        }

        /// <summary>A closed oval path round c in the plane of a and b (half-lengths ra, rb).</summary>
        internal static List<Vector3> Loop(Vector3 c, Vector3 a, Vector3 b, float ra, float rb)
        {
            var o = new List<Vector3>();
            const int n = 14;
            for (int i = 0; i <= n; i++)
            {
                float t = 2f * MathF.PI * i / n;
                o.Add(c + a * (MathF.Cos(t) * ra) + b * (MathF.Sin(t) * rb));
            }
            return o;
        }

        /// <summary>A knurled grip along +z from c to z1: ridges round it, tapering from r0 to r1, capped.</summary>
        internal static void Knurl(Mesh m, Vector3 c, float z1, float r0, float r1, int ridges)
        {
            int n = ridges * 2;
            var p0 = new Vector3[n]; var p1 = new Vector3[n]; var nn = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float a = 2f * MathF.PI * i / n, k = i % 2 == 0 ? 1f : 0.94f;
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                p0[i] = c + d * (r0 * k);
                p1[i] = new Vector3(c.X, c.Y, z1) + d * (r1 * k);
                nn[i] = d;
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                var f = Vector3.Normalize(nn[i] + nn[j]);
                m.Quad(p0[i], p0[j], p1[j], p1[i], f, f, f, f, f);
                m.Tri(new Vector3(c.X, c.Y, z1), p1[i], p1[j], Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ);
            }
        }

        /// <summary>
        /// A stamped brass data plate on a back face (facing -z at z): a brass sheet, a black-filled panel inside a
        /// brass border, raised brass header and field boxes in rows (the stamped entries), and a cross-head screw in
        /// each corner.
        /// </summary>
        private static void DataPlate(Mesh m, float cx, float cy, float z, float w, float h)
        {
            const float sheet = 0.0012f, inlay = 0.0003f, field = 0.0006f, border = 0.006f;
            float x0 = cx - w * 0.5f, x1 = cx + w * 0.5f, y0 = cy - h * 0.5f, y1 = cy + h * 0.5f;
            float zs = z - sheet;
            m.Current = Brass;
            B.Box(m, P(x0, y0, zs), P(x1, y1, z));
            // Black infill inside the border.
            float ix0 = x0 + border, ix1 = x1 - border, iy0 = y0 + border, iy1 = y1 - border;
            m.Current = Black;
            B.Box(m, P(ix0, iy0, zs - inlay), P(ix1, iy1, zs));
            float zf = zs - inlay;
            m.Current = Brass;
            void Field(float fx0, float fx1, float fy0, float fy1) => B.Box(m, P(fx0, fy0, zf - field), P(fx1, fy1, zf));
            float iw = ix1 - ix0, ih = iy1 - iy0;
            float X(float f) => ix1 - iw * f;           // seen from behind, the plate reads right to left in +x
            float Y(float f) => iy1 - ih * f;
            // Header lettering block and a title field across the top.
            Field(X(0.44f), X(0.56f), Y(0.12f), Y(0.03f));
            Field(X(0.02f), X(0.98f), Y(0.27f), Y(0.16f));
            // Rows of label and value fields.
            float[][] rows =
            {
                new[] { 0.02f, 0.16f, 0.2f, 0.47f, 0.5f, 0.66f, 0.7f, 0.98f },
                new[] { 0.02f, 0.16f, 0.2f, 0.47f, 0.5f, 0.8f, 0.84f, 0.98f },
                new[] { 0.02f, 0.26f, 0.3f, 0.7f, 0.74f, 0.98f },
                new[] { 0.02f, 0.1f, 0.14f, 0.45f, 0.5f, 0.64f, 0.68f, 0.98f },
                new[] { 0.02f, 0.2f, 0.24f, 0.34f, 0.38f, 0.6f, 0.64f, 0.78f, 0.82f, 0.98f },
            };
            for (int r = 0; r < rows.Length; r++)
            {
                float fy1 = Y(0.32f + r * 0.115f), fy0 = fy1 - ih * 0.075f;
                var row = rows[r];
                for (int i = 0; i + 1 < row.Length; i += 2)
                    Field(X(row[i + 1]), X(row[i]), fy0, fy1);
            }
            // Maker's field across the bottom.
            Field(X(0.06f), X(0.94f), Y(0.97f), Y(0.9f));
            // Corner screws: domed heads with a cross slot.
            foreach (float sx in new[] { x0 + border * 0.5f + 0.001f, x1 - border * 0.5f - 0.001f })
                foreach (float sy in new[] { y0 + border * 0.5f + 0.001f, y1 - border * 0.5f - 0.001f })
                {
                    m.Current = Steel;
                    B.Tube(m, P(sx, sy, zs), P(sx, sy, zs - 0.0012f), 0.0034f, 16, 0.0028f);
                    m.Current = Black;
                    float zc = zs - 0.00125f;
                    m.Flat(P(sx - 0.0022f, sy - 0.0004f, zc), P(sx + 0.0022f, sy - 0.0004f, zc), P(sx + 0.0022f, sy + 0.0004f, zc), P(sx - 0.0022f, sy + 0.0004f, zc), -Vector3.UnitZ);
                    m.Flat(P(sx - 0.0004f, sy - 0.0022f, zc), P(sx + 0.0004f, sy - 0.0022f, zc), P(sx + 0.0004f, sy + 0.0022f, zc), P(sx - 0.0004f, sy + 0.0022f, zc), -Vector3.UnitZ);
                }
        }

        /// <summary>A stadium-shaped ring facing +z (two half rings round ±cx, joined by straight bars), from z0 to z1.</summary>
        private static void Stadium(Mesh m, float cx, float cy, float ro, float ri, float z0, float z1)
        {
            const int n = 24;
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < n; i++)
                {
                    float a0 = MathF.PI * (-0.5f + i / (float)n), a1 = MathF.PI * (-0.5f + (i + 1) / (float)n);
                    Vector2 d0 = new(s * MathF.Cos(a0), MathF.Sin(a0)), d1 = new(s * MathF.Cos(a1), MathF.Sin(a1));
                    var c = new Vector2(s * cx, cy);
                    Vector2 o0 = c + d0 * ro, o1 = c + d1 * ro, i0 = c + d0 * ri, i1 = c + d1 * ri;
                    m.Flat(P(i0.X, i0.Y, z1), P(o0.X, o0.Y, z1), P(o1.X, o1.Y, z1), P(i1.X, i1.Y, z1), Vector3.UnitZ);
                    var nn = new Vector3(d0.X + d1.X, d0.Y + d1.Y, 0f);
                    m.Flat(P(o0.X, o0.Y, z0), P(o1.X, o1.Y, z0), P(o1.X, o1.Y, z1), P(o0.X, o0.Y, z1), Vector3.Normalize(nn));
                }
            foreach (float sy in new[] { -1f, 1f })
            {
                float y0 = cy + sy * ri, y1 = cy + sy * ro;
                B.Box(m, P(-cx, Math.Min(y0, y1), z0), P(cx, Math.Max(y0, y1), z1));
            }
        }

        /// <summary>The flat inside of a stadium, facing +z at z.</summary>
        private static void StadiumFill(Mesh m, float cx, float cy, float r, float z)
        {
            m.Flat(P(-cx, cy - r, z), P(cx, cy - r, z), P(cx, cy + r, z), P(-cx, cy + r, z), Vector3.UnitZ);
            const int n = 24;
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < n; i++)
                {
                    float a0 = MathF.PI * (-0.5f + i / (float)n), a1 = MathF.PI * (-0.5f + (i + 1) / (float)n);
                    var c = P(s * cx, cy, z);
                    m.Tri(c, c + new Vector3(s * MathF.Cos(a0), MathF.Sin(a0), 0f) * r, c + new Vector3(s * MathF.Cos(a1), MathF.Sin(a1), 0f) * r,
                          Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ);
                }
        }

        private static void Ball(Mesh m, Vector3 c, float r)
        {
            Dome(m, c, r);
            const int n = 16, rings = 5;
            for (int j = 0; j < rings; j++)
            {
                float p0 = -MathF.PI * 0.5f * j / rings, p1 = -MathF.PI * 0.5f * (j + 1) / rings;
                for (int i = 0; i < n; i++)
                {
                    float t0 = 2f * MathF.PI * i / n, t1 = 2f * MathF.PI * (i + 1) / n;
                    Vector3 V(float t, float p) => new(MathF.Cos(t) * MathF.Cos(p), MathF.Sin(t) * MathF.Cos(p), MathF.Sin(p));
                    Vector3 a = V(t0, p0), bb = V(t1, p0), cc = V(t1, p1), d = V(t0, p1);
                    m.Quad(c + a * r, c + bb * r, c + cc * r, c + d * r, a, bb, cc, d, Vector3.Normalize(a + bb + cc + d));
                }
            }
        }

        /// <summary>A thin flat strip facing +z at depth z, from a to b, `w` wide.</summary>
        internal static void Flat(Mesh m, Vector2 a, Vector2 b, float w, float z)
        {
            var d = Vector2.Normalize(b - a);
            var s = new Vector2(-d.Y, d.X) * (w * 0.5f);
            m.Flat(P(a.X - s.X, a.Y - s.Y, z), P(b.X - s.X, b.Y - s.Y, z), P(b.X + s.X, b.Y + s.Y, z), P(a.X + s.X, a.Y + s.Y, z), Vector3.UnitZ);
        }

        /// <summary>A hemisphere bulging along +z from c.</summary>
        internal static void Dome(Mesh m, Vector3 c, float r)
        {
            const int n = 16, rings = 5;
            for (int j = 0; j < rings; j++)
            {
                float p0 = MathF.PI * 0.5f * j / rings, p1 = MathF.PI * 0.5f * (j + 1) / rings;
                for (int i = 0; i < n; i++)
                {
                    float t0 = 2f * MathF.PI * i / n, t1 = 2f * MathF.PI * (i + 1) / n;
                    Vector3 V(float t, float p) => new(MathF.Cos(t) * MathF.Cos(p), MathF.Sin(t) * MathF.Cos(p), MathF.Sin(p));
                    Vector3 a = V(t0, p0), bb = V(t1, p0), cc = V(t1, p1), d = V(t0, p1);
                    m.Quad(c + a * r, c + bb * r, c + cc * r, c + d * r, a, bb, cc, d, Vector3.Normalize(a + bb + cc + d));
                }
            }
        }
    }
}
