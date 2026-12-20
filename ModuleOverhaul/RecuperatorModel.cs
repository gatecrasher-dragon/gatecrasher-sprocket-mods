using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using F = ModuleOverhaul.Models.FcsModel;
using R = ModuleOverhaul.Models.RadiatorModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The recuperator: a stacked-plate heat exchanger for a gas turbine, after the AGT1500's (a stack of thin stainless
    /// plate pairs clamped between a forward and a rear header, the air manifolds formed through the stack), made
    /// rectangular so it scales as a box. The stack runs along x between two heavy headers, held by four tie bars with nuts;
    /// two retaining bands round the core. The compressed air enters and leaves through two welded manifolds on top, each
    /// with a bolted duct flange; the exhaust passes through the core from the front (+z, heat-tinted) to the back.
    /// The plate edges are shaded by the core finish's pattern (Bake.PlatePattern) along u = x: no geometry per plate.
    /// Sub 0 stainless, 1 core, 2 weld, 3 brass, 4 rubber, 5 polished, 6 dark (holes), 7 hot core face.
    /// </summary>
    internal static class RecuperatorModel
    {
        internal const int Steel = 0, Core = 1, Weld = 2, Brass = 3, Polished = 5, Hole = 6, Hot = 7;

        /// <summary>Core texture weighting (its uv is metres x this).</summary>
        internal const float CoreScale = 1.0f;

        /// <summary>Pitch of the plate pairs along the stack (metres).</summary>
        internal const float PlatePitch = 0.012f;

        private const float Cx = 0.43f, Cy0 = 0.03f, Cy1 = 0.25f, Cz = 0.24f;   // core
        private const float Hx = 0.47f, Hy = 0.28f, Hz = 0.26f;                  // headers

        internal static Mesh Build()
        {
            var m = new Mesh();
            CoreFaces(m);
            foreach (float s in new[] { -1f, 1f })
            {
                Header(m, s);
                Band(m, s * 0.15f);
                Manifold(m, s * 0.31f);
            }
            TieBars(m);
            return F.Centred(m);
        }

        private static Vector3? size;

        /// <summary>The built model's size (cached).</summary>
        internal static Vector3 ModelSize()
        {
            if (size is Vector3 s) return s;
            var m = Build();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return (size = hi - lo).Value;
        }

        // ------------------------------------------------------------------------------------------------

        /// <summary>The core's four open faces (its ends are under the headers), uv u = x so the plate lines run across.</summary>
        private static void CoreFaces(Mesh m)
        {
            const float k = CoreScale;
            void Face(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Func<Vector3, Vector2> uv)
            {
                m.Current = sub;
                m.Tri(a, b, c, n, n, n, n, uv(a) * k, uv(b) * k, uv(c) * k);
                m.Tri(a, c, d, n, n, n, n, uv(a) * k, uv(c) * k, uv(d) * k);
            }
            Vector2 XY(Vector3 p) => new(p.X, p.Y);
            Vector2 XZ(Vector3 p) => new(p.X, p.Z + 2f);   // off the side faces' charts
            Face(Hot, P(-Cx, Cy0, Cz), P(Cx, Cy0, Cz), P(Cx, Cy1, Cz), P(-Cx, Cy1, Cz), Vector3.UnitZ, XY);
            Face(Core, P(-Cx, Cy0, -Cz), P(Cx, Cy0, -Cz), P(Cx, Cy1, -Cz), P(-Cx, Cy1, -Cz), -Vector3.UnitZ, XY);
            Face(Core, P(-Cx, Cy1, -Cz), P(Cx, Cy1, -Cz), P(Cx, Cy1, Cz), P(-Cx, Cy1, Cz), Vector3.UnitY, XZ);
            Face(Core, P(-Cx, Cy0, -Cz), P(Cx, Cy0, -Cz), P(Cx, Cy0, Cz), P(-Cx, Cy0, Cz), -Vector3.UnitY, XZ);
        }

        /// <summary>A header at end s (±1): a heavy chamfered plate, welded round the core, with a bolted cover, a lifting lug,
        /// the tie bar nuts and (on +x) the data plate.</summary>
        private static void Header(Mesh m, float s)
        {
            var ax = Vector3.UnitX * s;
            var poly = R.Chamfered(-Hz, Hz, 0f, Hy, 0.012f, 0.012f, 0.012f, 0.012f);
            if (s > 0) R.PrismAt(m, Steel, poly, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, Cx, Hx, caps: true);
            else R.PrismAt(m, Steel, poly, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, -Hx, -Cx, caps: true);

            // Welds where the core meets the header.
            float x = s * Cx;
            R.Fillet(m, P(x, Cy0, Cz), P(x, Cy1, Cz), Vector3.UnitZ, -ax);
            R.Fillet(m, P(x, Cy0, -Cz), P(x, Cy1, -Cz), -Vector3.UnitZ, -ax);
            R.Fillet(m, P(x, Cy1, -Cz), P(x, Cy1, Cz), Vector3.UnitY, -ax);
            R.Fillet(m, P(x, Cy0, -Cz), P(x, Cy0, Cz), -Vector3.UnitY, -ax);

            // Cover plate, bolted round.
            m.Current = Steel;
            const float ct = 0.008f;
            float xo = s * Hx, xc = s * (Hx + ct);
            Box(m, P(Math.Min(xo, xc), 0.04f, -0.2f), P(Math.Max(xo, xc), 0.24f, 0.2f));
            for (int i = 0; i < 5; i++)
            {
                float z = -0.18f + i * 0.09f;
                Bolt(m, P(xc, 0.055f, z), ax, 0.0075f);
                Bolt(m, P(xc, 0.225f, z), ax, 0.0075f);
            }
            for (int i = 0; i < 2; i++)
            {
                float y = 0.11f + i * 0.06f;
                Bolt(m, P(xc, y, -0.18f), ax, 0.0075f);
                Bolt(m, P(xc, y, 0.18f), ax, 0.0075f);
            }
            if (s > 0)
            {
                m.Current = Brass;
                Box(m, P(xc, 0.11f, -0.065f), P(xc + 0.0015f, 0.17f, 0.065f));
                foreach (float z in new[] { -0.057f, 0.057f })
                    foreach (float y in new[] { 0.117f, 0.163f })
                    {
                        m.Current = Polished;
                        B.Tube(m, P(xc + 0.0015f, y, z), P(xc + 0.003f, y, z), 0.0028f, 8, 0.0022f);
                    }
            }

            // Lifting lug on top, welded, its eye through along x.
            float lx = s * (Cx + Hx) * 0.5f;
            m.Current = Steel;
            Box(m, P(lx - 0.007f, Hy, -0.032f), P(lx + 0.007f, Hy + 0.036f, 0.032f));
            m.Current = Hole;
            B.Tube(m, P(lx - 0.0072f, Hy + 0.021f, 0f), P(lx + 0.0072f, Hy + 0.021f, 0f), 0.011f, 16);
            R.Fillet(m, P(lx - 0.007f, Hy, -0.032f), P(lx - 0.007f, Hy, 0.032f), -Vector3.UnitX, Vector3.UnitY);
            R.Fillet(m, P(lx + 0.007f, Hy, -0.032f), P(lx + 0.007f, Hy, 0.032f), Vector3.UnitX, Vector3.UnitY);
        }

        private static readonly (float y, float z)[] Bars = { (0.014f, -0.248f), (0.014f, 0.248f), (Cy1 + 0.016f, -0.248f), (Cy1 + 0.016f, 0.248f) };

        /// <summary>Four tie bars through the headers: square between them, threaded ends with washers and nuts outside.</summary>
        private static void TieBars(Mesh m)
        {
            foreach (var (y, z) in Bars)
            {
                m.Current = Steel;
                Box(m, P(-Cx, y - 0.012f, z - 0.012f), P(Cx, y + 0.012f, z + 0.012f));
                foreach (float s in new[] { -1f, 1f })
                {
                    m.Current = Polished;
                    B.Tube(m, P(s * Hx, y, z), P(s * (Hx + 0.003f), y, z), 0.025f, 16);
                    m.Current = Steel;
                    B.Tube(m, P(s * (Hx + 0.003f), y, z), P(s * (Hx + 0.02f), y, z), 0.02f, 6);
                    m.Current = Polished;
                    B.Tube(m, P(s * (Hx + 0.02f), y, z), P(s * (Hx + 0.027f), y, z), 0.011f, 12, 0.009f);
                }
            }
        }

        /// <summary>A retaining band round the core at x, closed on top by a clamp bolt between two lugs.</summary>
        private static void Band(Mesh m, float x)
        {
            const float w = 0.02f, t = 0.004f;
            m.Current = Steel;
            Box(m, P(x - w, Cy0, Cz), P(x + w, Cy1 + t, Cz + t));
            Box(m, P(x - w, Cy0, -Cz - t), P(x + w, Cy1 + t, -Cz));
            Box(m, P(x - w, Cy1, -Cz), P(x + w, Cy1 + t, -0.03f));
            Box(m, P(x - w, Cy1, 0.03f), P(x + w, Cy1 + t, Cz));
            Box(m, P(x - w, Cy0 - t, -Cz - t), P(x + w, Cy0, Cz + t));
            // Clamp lugs (the band ends, turned up) and their bolt along z.
            Box(m, P(x - 0.012f, Cy1, -0.03f), P(x + 0.012f, Cy1 + 0.03f, -0.022f));
            Box(m, P(x - 0.012f, Cy1, 0.022f), P(x + 0.012f, Cy1 + 0.03f, 0.03f));
            float y = Cy1 + 0.018f;
            m.Current = Polished;
            B.Tube(m, P(x, y, -0.04f), P(x, y, 0.045f), 0.005f, 10);
            m.Current = Steel;
            B.Tube(m, P(x, y, -0.04f), P(x, y, -0.03f), 0.0095f, 6);
            B.Tube(m, P(x, y, 0.03f), P(x, y, 0.04f), 0.0095f, 6);
        }

        /// <summary>An air manifold on top of the core at x: a welded box along z with a bolted duct flange and a sensor plug.</summary>
        private static void Manifold(Mesh m, float xc)
        {
            const float hw = 0.055f, top = Cy1 + 0.048f, hl = 0.17f;
            var poly = R.Chamfered(-hw, hw, Cy1, top, 0f, 0.012f, 0f, 0.012f);
            R.Tank(m, poly, Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, P(xc, 0f, 0f), -hl, hl);
            R.Fillet(m, P(xc - hw, Cy1, -hl), P(xc - hw, Cy1, hl), -Vector3.UnitX, Vector3.UnitY);
            R.Fillet(m, P(xc + hw, Cy1, -hl), P(xc + hw, Cy1, hl), Vector3.UnitX, Vector3.UnitY);
            R.Fillet(m, P(xc - hw, Cy1, hl), P(xc + hw, Cy1, hl), Vector3.UnitZ, Vector3.UnitY);
            R.Fillet(m, P(xc - hw, Cy1, -hl), P(xc + hw, Cy1, -hl), -Vector3.UnitZ, Vector3.UnitY);

            // Flange: a frame round the port, the duct's bolts through it.
            const float fo = 0.07f, fi = 0.04f, zo = 0.19f, zi = 0.15f, ft = 0.012f;
            m.Current = Steel;
            Box(m, P(xc - fo, top, -zo), P(xc - fi, top + ft, zo));
            Box(m, P(xc + fi, top, -zo), P(xc + fo, top + ft, zo));
            Box(m, P(xc - fi, top, zi), P(xc + fi, top + ft, zo));
            Box(m, P(xc - fi, top, -zo), P(xc + fi, top + ft, -zi));
            m.Current = Hole;
            Box(m, P(xc - fi, top, -zi), P(xc + fi, top + 0.0005f, zi));
            for (int i = 0; i < 5; i++)
            {
                float z = -0.17f + i * 0.085f;
                Bolt(m, P(xc - 0.055f, top + ft, z), Vector3.UnitY, 0.0065f);
                Bolt(m, P(xc + 0.055f, top + ft, z), Vector3.UnitY, 0.0065f);
            }
            Bolt(m, P(xc, top + ft, -0.17f), Vector3.UnitY, 0.0065f);
            Bolt(m, P(xc, top + ft, 0.17f), Vector3.UnitY, 0.0065f);

            // Temperature sensor port, plugged, on the outer side.
            float s = MathF.Sign(xc);
            var at = P(xc + s * hw, Cy1 + 0.023f, 0.09f);
            var n = Vector3.UnitX * s;
            m.Current = Steel;
            B.Tube(m, at, at + n * 0.008f, 0.011f, 6);
            m.Current = Polished;
            B.Tube(m, at + n * 0.008f, at + n * 0.014f, 0.0065f, 12, 0.005f);
        }

        /// <summary>A hex bolt head with its washer, standing on a face with normal n.</summary>
        private static void Bolt(Mesh m, Vector3 at, Vector3 n, float r)
        {
            m.Current = Polished;
            B.Tube(m, at, at + n * 0.0015f, r * 1.4f, 12);
            m.Current = Steel;
            B.Tube(m, at + n * 0.0015f, at + n * (0.0015f + r * 0.8f), r, 6);
        }

        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static void Box(Mesh m, Vector3 lo, Vector3 hi) => B.Box(m, lo, hi);
    }
}
