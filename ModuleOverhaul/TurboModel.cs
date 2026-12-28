using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Turbocharger (System.Numerics only: compiled into the plugin and into Prerender). The turbo unit alone: the
    /// player builds the intake and exhaust pipework to it. Shaft along x: cast aluminium compressor at -x (axial
    /// inlet with a hose bead, scroll whose outlet leg points up), centre bearing housing with oil feed and drain,
    /// heat shield, cast iron turbine at +x (scroll whose inlet leg points down into a four-stud flange, axial exhaust
    /// outlet with a V-band flange). The wheels show inside the bores. Wastegate actuator can below the compressor,
    /// its rod running to a lever on the turbine housing. Centred; metres.
    /// The part is resizable but the model only ever scales uniformly (it is round): see TurboLook.
    /// Sub 0 cast iron, 1 cast aluminium, 2 steel, 3 dark (bores), 4 polished, 5 heat-tinted, 6 black paint.
    /// </summary>
    internal static class TurboModel
    {
        internal const int Iron = 0, Alu = 1, Steel = 2, Dark = 3, Polished = 4, Hot = 5, Black = 6;
        private const int Segs = 40;

        // Compressor (-x) and turbine (+x): scroll centre plane, scroll inner radius, section radius start / end.
        private const float CompX = -0.085f, TurbX = 0.078f, ScrollIn = 0.062f;
        private const float LegLen = 0.15f;

        internal static Mesh Build() => FcsModel.Centred(Raw());

        private static Vector3? size;

        /// <summary>The model's size at scale 1 (cached): the part's default size.</summary>
        internal static Vector3 ModelSize()
        {
            if (size is Vector3 s) return s;
            var m = Raw();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            size = hi - lo;
            return size.Value;
        }

        private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static Vector3 Radial(float phi) => new(0f, MathF.Cos(phi), MathF.Sin(phi));

        private static Mesh Raw()
        {
            var m = new Mesh();
            Compressor(m);
            Centre(m);
            Turbine(m);
            Wastegate(m);
            return m;
        }

        // ---- compressor ----------------------------------------------------------------------------------

        private static void Compressor(Mesh m)
        {
            // Body the scroll wraps round, its front face round the inlet.
            Cyl(m, Alu, P(-0.05f, 0, 0), P(-0.112f, 0, 0), 0.072f, 0.072f);
            Ring(m, Alu, P(-0.112f, 0, 0), -X, 0.05f, 0.072f);
            // Backplate.
            Cyl(m, Alu, P(-0.05f, 0, 0), P(-0.036f, 0, 0), 0.08f, 0.08f);
            Ring(m, Alu, P(-0.05f, 0, 0), -X, 0.072f, 0.08f);
            Ring(m, Alu, P(-0.036f, 0, 0), X, 0.042f, 0.08f);
            // Scroll: its outlet leg points straight up.
            var end = Scroll(m, Alu, CompX, 0.010f, 0.036f, 1.5f * MathF.PI, 0.034f);
            Outlet(m, Alu, end, Y, 0.034f, 0.0285f, bead: true);
            // Inlet: axial, with a hose bead.
            Cyl(m, Alu, P(-0.112f, 0, 0), P(-0.16f, 0, 0), 0.05f, 0.05f);
            Bead(m, Alu, -0.148f, -0.154f, 0.05f, 0.054f, -1f);
            Ring(m, Alu, P(-0.16f, 0, 0), -X, 0.043f, 0.05f);
            Cyl(m, Dark, P(-0.16f, 0, 0), P(-0.118f, 0, 0), 0.043f, 0.043f, inward: true);
            Ring(m, Dark, P(-0.118f, 0, 0), -X, 0f, 0.043f);
            Wheel(m, Polished, -0.118f, -1f, 7, 0.014f, 0.041f);
        }

        // ---- centre housing ------------------------------------------------------------------------------

        private static void Centre(Mesh m)
        {
            Cyl(m, Iron, P(-0.036f, 0, 0), P(0.034f, 0, 0), 0.042f, 0.042f);
            // Oil feed boss and banjo-style fitting on top.
            m.Current = Iron;
            B.Box(m, P(-0.014f, 0.036f, -0.014f), P(0.014f, 0.054f, 0.014f));
            m.Current = Steel;
            B.Tube(m, P(0f, 0.054f, 0f), P(0f, 0.064f, 0f), 0.009f, 6);
            Cyl(m, Steel, P(0f, 0.064f, 0f), P(0f, 0.078f, 0f), 0.005f, 0.005f, segs: 12);
            Ring(m, Dark, P(0f, 0.078f, 0f), Y, 0f, 0.005f, 12);
            // Oil drain: neck and a two-bolt flange underneath.
            m.Current = Iron;
            B.Box(m, P(-0.018f, -0.058f, -0.02f), P(0.018f, -0.036f, 0.02f));
            B.Box(m, P(-0.03f, -0.065f, -0.024f), P(0.03f, -0.058f, 0.024f));
            m.Current = Steel;
            foreach (float sx in new[] { -1f, 1f })
                B.Tube(m, P(sx * 0.022f, -0.065f, 0f), P(sx * 0.022f, -0.071f, 0f), 0.0055f, 6);
            // Heat shield between the bearing housing and the turbine.
            Cyl(m, Steel, P(0.034f, 0, 0), P(0.044f, 0, 0), 0.082f, 0.082f);
            Ring(m, Steel, P(0.034f, 0, 0), -X, 0.042f, 0.082f);
            Ring(m, Steel, P(0.044f, 0, 0), X, 0.072f, 0.082f);
        }

        // ---- turbine -------------------------------------------------------------------------------------

        private static void Turbine(Mesh m)
        {
            Cyl(m, Iron, P(0.044f, 0, 0), P(0.108f, 0, 0), 0.072f, 0.072f);
            Ring(m, Iron, P(0.108f, 0, 0), X, 0.05f, 0.072f);
            // Scroll: its inlet leg points straight down into the flange.
            var end = Scroll(m, Iron, TurbX, 0.012f, 0.040f, 0.5f * MathF.PI, 0.036f);
            float fy = end.Y, fz = end.Z, fx = end.X;
            m.Current = Iron;
            B.Box(m, P(fx - 0.055f, fy - 0.012f, fz - 0.05f), P(fx + 0.055f, fy, fz + 0.05f));
            Ring(m, Dark, P(fx, fy - 0.0125f, fz), -Y, 0f, 0.036f);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    var c = P(fx + sx * 0.042f, fy, fz + sz * 0.037f);
                    m.Current = Steel;
                    B.Tube(m, c, c + Y * 0.009f, 0.0075f, 6);
                    Cyl(m, Steel, c + Y * 0.009f, c + Y * 0.016f, 0.0042f, 0.0042f, segs: 10);
                    Ring(m, Steel, c + Y * 0.016f, Y, 0f, 0.0042f, 10);
                }
            // Exhaust outlet with a V-band flange.
            Cyl(m, Iron, P(0.108f, 0, 0), P(0.132f, 0, 0), 0.05f, 0.05f);
            Cyl(m, Iron, P(0.132f, 0, 0), P(0.142f, 0, 0), 0.058f, 0.058f);
            Ring(m, Iron, P(0.132f, 0, 0), -X, 0.05f, 0.058f);
            Ring(m, Iron, P(0.142f, 0, 0), X, 0.043f, 0.058f);
            Cyl(m, Dark, P(0.142f, 0, 0), P(0.112f, 0, 0), 0.043f, 0.043f, inward: true);
            Ring(m, Dark, P(0.112f, 0, 0), X, 0f, 0.043f);
            Wheel(m, Hot, 0.112f, 1f, 9, 0.016f, 0.041f);
        }

        // ---- wastegate -----------------------------------------------------------------------------------

        private static void Wastegate(Mesh m)
        {
            var dir = Vector3.Normalize(P(0f, -0.14f, -0.12f));
            var c = dir * 0.184f;
            const float can = 0.03f;
            // Actuator can with a crimped seam and its pressure nipple.
            Cyl(m, Black, P(-0.125f, c.Y, c.Z), P(-0.07f, c.Y, c.Z), can, can);
            Ring(m, Black, P(-0.125f, c.Y, c.Z), -X, 0f, can);
            Ring(m, Black, P(-0.07f, c.Y, c.Z), X, 0f, can);
            Bead(m, Black, -0.1f, -0.095f, can, can + 0.003f, 1f, P(0f, c.Y, c.Z));
            var nip = P(-0.112f, c.Y, c.Z) + Vector3.Normalize(P(0f, 0.3f, -1f)) * can;
            Cyl(m, Steel, nip - Vector3.Normalize(P(0f, 0.3f, -1f)) * 0.004f, nip + Vector3.Normalize(P(0f, 0.3f, -1f)) * 0.012f, 0.004f, 0.004f, segs: 10);
            Ring(m, Dark, nip + Vector3.Normalize(P(0f, 0.3f, -1f)) * 0.012f, Vector3.Normalize(P(0f, 0.3f, -1f)), 0f, 0.004f, 10);
            // Bracket from the can to the compressor housing.
            var az = Vector3.Normalize(Vector3.Cross(X, dir));
            m.Current = Steel;
            RadiatorModel.OBox(m, P(-0.098f, 0, 0) + dir * 0.128f, X, dir, az, 0.006f, 0.03f, 0.02f);
            // Rod, clevis and lever onto the wastegate spindle boss on the turbine housing.
            Cyl(m, Steel, P(-0.07f, c.Y, c.Z), P(0.064f, c.Y, c.Z), 0.004f, 0.004f, segs: 10);
            RadiatorModel.OBox(m, P(0.068f, c.Y, c.Z), X, dir, az, 0.006f, 0.007f, 0.007f);
            RadiatorModel.OBox(m, P(0.076f, 0, 0) + dir * 0.152f, X, dir, az, 0.003f, 0.034f, 0.008f);
            Cyl(m, Iron, P(0.06f, 0, 0) + dir * 0.118f, P(0.08f, 0, 0) + dir * 0.118f, 0.011f, 0.011f, segs: 16);
            Ring(m, Iron, P(0.06f, 0, 0) + dir * 0.118f, -X, 0f, 0.011f, 16);
            Ring(m, Iron, P(0.08f, 0, 0) + dir * 0.118f, X, 0f, 0.011f, 16);
        }

        // ---- shapes --------------------------------------------------------------------------------------

        /// <summary>
        /// A volute round the x axis in the plane x = xc: the section grows from r0 to r1 over 0.92 of a turn, ending at
        /// angle phiEnd, then runs straight along its tangent for LegLen while it eases to the outlet radius.
        /// Returns the leg's end centre.
        /// </summary>
        private static Vector3 Scroll(Mesh m, int sub, float xc, float r0, float r1, float phiEnd, float rOut)
        {
            var pts = new List<Vector3>();
            var rad = new List<float>();
            const int K = 56;
            const float turns = 0.92f;
            for (int k = 0; k <= K; k++)
            {
                float t = (float)k / K;
                float phi = phiEnd - turns * 2f * MathF.PI * (1f - t);
                float rs = r0 + (r1 - r0) * t;
                pts.Add(P(xc, 0f, 0f) + Radial(phi) * (ScrollIn + rs));
                rad.Add(rs);
            }
            var tan = new Vector3(0f, -MathF.Sin(phiEnd), MathF.Cos(phiEnd));
            var e = pts[^1];
            const int J = 6;
            for (int j = 1; j <= J; j++)
            {
                float t = (float)j / J;
                pts.Add(e + tan * (LegLen * t));
                rad.Add(r1 + (rOut - r1) * MathF.Min(1f, t * 2f));
            }
            Sweep(m, sub, pts, rad, 28);
            return pts[^1];
        }

        /// <summary>A round outlet facing along n at c: end face, dark bore, optional hose bead behind the end.</summary>
        private static void Outlet(Mesh m, int sub, Vector3 c, Vector3 n, float r, float bore, bool bead)
        {
            Ring(m, sub, c, n, bore, r);
            Cyl(m, Dark, c, c - n * 0.03f, bore, bore, inward: true);
            Ring(m, Dark, c - n * 0.03f, n, 0f, bore);
            if (!bead) return;
            var a = c - n * 0.024f; var b = c - n * 0.018f;
            Cyl(m, sub, a, b, r + 0.0035f, r + 0.0035f);
            Ring(m, sub, a, -n, r, r + 0.0035f);
            Ring(m, sub, b, n, r, r + 0.0035f);
        }

        /// <summary>A raised band round the x axis (about `at`) from x0 to x1; s = which way the inlet end faces.</summary>
        private static void Bead(Mesh m, int sub, float x0, float x1, float r, float rb, float s, Vector3 at = default)
        {
            Cyl(m, sub, at + P(x0, 0, 0), at + P(x1, 0, 0), rb, rb);
            Ring(m, sub, at + P(MathF.Min(x0, x1), 0, 0), -X, r, rb);
            Ring(m, sub, at + P(MathF.Max(x0, x1), 0, 0), X, r, rb);
        }

        /// <summary>A wheel in a bore whose floor is at x0, facing out along s·x: hub cone, nut, swept blades.</summary>
        private static void Wheel(Mesh m, int sub, float x0, float s, int blades, float hub, float tip)
        {
            float x1 = x0 + s * 0.02f;
            Cyl(m, sub, P(x0, 0, 0), P(x1, 0, 0), hub, hub * 0.45f, segs: 24);
            Ring(m, sub, P(x1, 0, 0), X * s, 0f, hub * 0.45f, 24);
            m.Current = Steel;
            B.Tube(m, P(x1, 0, 0), P(x1 + s * 0.005f, 0, 0), hub * 0.38f, 6);
            m.Current = sub;
            for (int i = 0; i < blades; i++)
            {
                float a = 2f * MathF.PI * i / blades;
                var d = Radial(a);
                var t = new Vector3(0f, -MathF.Sin(a), MathF.Cos(a));
                var ax = Vector3.Normalize(X * s + t * 0.7f);
                var az = Vector3.Normalize(Vector3.Cross(ax, d));
                float mid = (hub + tip) * 0.5f;
                RadiatorModel.OBox(m, P(x0 + s * 0.007f, 0, 0) + d * mid, ax, d, az, 0.008f, (tip - hub) * 0.5f, 0.0009f);
            }
        }

        private static (Vector3 u, Vector3 w) Frame(Vector3 axis)
        {
            var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            return (u, Vector3.Cross(axis, u));
        }

        /// <summary>The side of a cylinder (cone when r0 != r1) from a to b; inward = seen from inside (a bore).</summary>
        internal static void Cyl(Mesh m, int sub, Vector3 a, Vector3 b, float r0, float r1, bool inward = false, int segs = Segs)
        {
            m.Current = sub;
            var axis = Vector3.Normalize(b - a);
            var (u, w) = Frame(axis);
            float slope = (r0 - r1) / Vector3.Distance(a, b);
            float sg = inward ? -1f : 1f;
            for (int i = 0; i < segs; i++)
            {
                float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                var d0 = u * MathF.Cos(t0) + w * MathF.Sin(t0);
                var d1 = u * MathF.Cos(t1) + w * MathF.Sin(t1);
                Vector3 n0 = sg * Vector3.Normalize(d0 + axis * slope), n1 = sg * Vector3.Normalize(d1 + axis * slope);
                m.Quad(a + d0 * r0, a + d1 * r0, b + d1 * r1, b + d0 * r1, n0, n1, n1, n0, sg * Vector3.Normalize(d0 + d1));
            }
        }

        /// <summary>A flat ring (a disc when r0 = 0) round c facing along n.</summary>
        internal static void Ring(Mesh m, int sub, Vector3 c, Vector3 n, float r0, float r1, int segs = Segs)
        {
            m.Current = sub;
            var (u, w) = Frame(n);
            for (int i = 0; i < segs; i++)
            {
                float t0 = 2f * MathF.PI * i / segs, t1 = 2f * MathF.PI * (i + 1) / segs;
                var d0 = u * MathF.Cos(t0) + w * MathF.Sin(t0);
                var d1 = u * MathF.Cos(t1) + w * MathF.Sin(t1);
                if (r0 <= 0f) m.Tri(c, c + d0 * r1, c + d1 * r1, n, n, n, n);
                else m.Flat(c + d0 * r0, c + d0 * r1, c + d1 * r1, c + d1 * r0, n);
            }
        }

        /// <summary>A tube of varying radius swept along a path (rotation-minimising frames); open ends.</summary>
        private static void Sweep(Mesh m, int sub, List<Vector3> pts, List<float> rad, int n)
        {
            m.Current = sub;
            int c = pts.Count;
            var tan = new Vector3[c];
            for (int i = 0; i < c; i++) tan[i] = Vector3.Normalize(pts[Math.Min(c - 1, i + 1)] - pts[Math.Max(0, i - 1)]);
            var u = Vector3.Normalize(Vector3.Cross(tan[0], MathF.Abs(tan[0].Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            Vector3[] prev = null;
            for (int i = 0; i < c; i++)
            {
                u = Vector3.Normalize(u - tan[i] * Vector3.Dot(u, tan[i]));
                var w = Vector3.Cross(tan[i], u);
                var ring = new Vector3[n];
                for (int k = 0; k < n; k++)
                {
                    float t = 2f * MathF.PI * k / n;
                    ring[k] = u * MathF.Cos(t) + w * MathF.Sin(t);
                }
                if (prev != null)
                    for (int k = 0; k < n; k++)
                    {
                        int k1 = (k + 1) % n;
                        float ra = rad[i - 1], rb = rad[i];
                        m.Quad(pts[i - 1] + prev[k] * ra, pts[i - 1] + prev[k1] * ra, pts[i] + ring[k1] * rb, pts[i] + ring[k] * rb,
                               prev[k], prev[k1], ring[k1], ring[k], Vector3.Normalize(prev[k] + prev[k1] + ring[k1] + ring[k]));
                    }
                prev = ring;
            }
        }
    }
}
