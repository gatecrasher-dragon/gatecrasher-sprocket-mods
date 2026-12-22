using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using static ModuleOverhaul.Models.PanelKit;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Automatic fire extinguisher (System.Numerics only: compiled into the plugin and into Prerender): two red bottles
    /// standing in a rack (base tray, back plate, two strap bands each). Each bottle has a valve head with a solenoid
    /// release; the discharge pipes run into a manifold block on the back plate, and the solenoid wires into a small
    /// junction box beside it. Centred; metres. Subs as PanelKit.
    /// </summary>
    internal static class ExtinguisherModel
    {
        internal const float BottleR = 0.075f, BottleH = 0.44f, Gap = 0.02f;
        private const float BaseH = 0.014f, BackT = 0.008f, Lip = 0.02f;
        private const int Segs = 36;

        internal static Mesh Build() => FcsModel.Centred(Raw());

        private static float BottleX(int i) => (i == 0 ? -1f : 1f) * (BottleR + Gap * 0.5f);
        private const float BottleZ = 0f;
        private static float BackZ => -BottleR - 0.012f;
        private static float HalfW => BottleR * 2f + Gap * 0.5f + 0.014f;

        private static Mesh Raw()
        {
            var m = new Mesh();
            Rack(m);
            for (int i = 0; i < 2; i++) Bottle(m, BottleX(i));
            Plumbing(m);
            return m;
        }

        private static void Rack(Mesh m)
        {
            float w = HalfW, zf = BottleR + 0.014f, top = BottleH * 0.78f + BottleH * 0.12f + 0.04f + 0.09f; // up past the junction box
            // Base tray with a turned-up lip front and sides.
            Box(m, Olive, -w, 0f, BackZ - BackT, w, BaseH, zf);
            Box(m, Olive, -w, BaseH, zf - 0.004f, w, BaseH + Lip, zf);
            Box(m, Olive, -w, BaseH, BackZ, -w + 0.004f, BaseH + Lip, zf);
            Box(m, Olive, w - 0.004f, BaseH, BackZ, w, BaseH + Lip, zf);
            // Back plate with two stiffening flanges along its edges.
            Box(m, Olive, -w, BaseH, BackZ - BackT, w, top, BackZ);
            Box(m, Olive, -w, BaseH, BackZ, -w + 0.004f, top, BackZ + 0.02f);
            Box(m, Olive, w - 0.004f, BaseH, BackZ, w, top, BackZ + 0.02f);
            // Mounting bolts through the base, front corners.
            foreach (float sx in new[] { -1f, 1f })
            {
                m.Current = Steel;
                B.YCylinder(m, new Vector2(sx * (w - 0.018f), zf - 0.016f), 0.007f, 0.007f, BaseH, BaseH + 0.006f, 6);
                B.YDisc(m, new Vector2(sx * (w - 0.018f), zf - 0.016f), 0f, 0.007f, BaseH + 0.006f, 6);
            }
            // Strap bands: a steel ring round each bottle at two heights, bolted to tabs on the back plate.
            foreach (float y in new[] { BottleH * 0.25f, BottleH * 0.68f })
                for (int i = 0; i < 2; i++)
                {
                    float x = BottleX(i);
                    m.Current = Steel;
                    var c = new Vector2(x, BottleZ);
                    B.YCylinder(m, c, BottleR + 0.004f, BottleR + 0.004f, y, y + 0.025f, Segs);
                    B.YDisc(m, c, BottleR, BottleR + 0.004f, y + 0.025f, Segs);
                    B.YDisc(m, c, BottleR, BottleR + 0.004f, y, Segs);
                    // Clamp: two lugs meeting at the front, a bolt through them.
                    Box(m, Steel, x - 0.012f, y, BottleR + 0.002f, x - 0.003f, y + 0.025f, BottleR + 0.018f);
                    Box(m, Steel, x + 0.003f, y, BottleR + 0.002f, x + 0.012f, y + 0.025f, BottleR + 0.018f);
                    B.Tube(m, new Vector3(x - 0.018f, y + 0.0125f, BottleR + 0.011f), new Vector3(x + 0.018f, y + 0.0125f, BottleR + 0.011f), 0.0035f, 8);
                    // Tab back to the plate.
                    Box(m, Steel, x - 0.015f, y, BackZ, x + 0.015f, y + 0.025f, BottleZ - BottleR + 0.002f);
                }
        }

        private static void Bottle(Mesh m, float x)
        {
            var c = new Vector2(x, BottleZ);
            float r = BottleR, body = BottleH * 0.78f;
            m.Current = RedPaint;
            // Rounded foot, straight body, domed shoulder up to the neck.
            B.YCylinder(m, c, r * 0.9f, r, BaseH, BaseH + 0.012f, Segs);
            B.YDisc(m, c, 0f, r * 0.9f, BaseH, Segs);
            B.YCylinder(m, c, r, r, BaseH + 0.012f, body, Segs);
            const int dome = 6;
            float neckR = 0.018f, domeH = BottleH * 0.12f;
            for (int k = 0; k < dome; k++)
            {
                float a0 = k / (float)dome * MathF.PI * 0.5f, a1 = (k + 1) / (float)dome * MathF.PI * 0.5f;
                float r0 = neckR + (r - neckR) * MathF.Cos(a0), r1 = neckR + (r - neckR) * MathF.Cos(a1);
                B.YCylinder(m, c, r0, r1, body + domeH * MathF.Sin(a0), body + domeH * MathF.Sin(a1), Segs);
            }
            float neckTop = body + domeH + 0.02f;
            B.YCylinder(m, c, neckR, neckR, body + domeH, neckTop, 16);
            // White label band and black lettering block on the front.
            m.Current = White;
            B.YCylinder(m, c, r + 0.0008f, r + 0.0008f, body * 0.42f, body * 0.6f, Segs);
            Box(m, Dark, x - 0.026f, body * 0.48f, r - 0.004f, x + 0.026f, body * 0.54f, r + 0.0016f);
            // Valve head: brass body, steel outlet to the back, red-capped solenoid release on top.
            float v0 = neckTop, v1 = neckTop + 0.04f;
            Box(m, Brass, x - 0.022f, v0, BottleZ - 0.022f, x + 0.022f, v1, BottleZ + 0.022f);
            m.Current = Brass;
            B.Tube(m, new Vector3(x, v0 + 0.02f, BottleZ - 0.022f), new Vector3(x, v0 + 0.02f, BottleZ - 0.045f), 0.009f, 10);
            m.Current = Steel;
            B.YCylinder(m, new Vector2(x, BottleZ + 0.004f), 0.014f, 0.014f, v1, v1 + 0.035f, 14);
            m.Current = Red;
            B.YCylinder(m, new Vector2(x, BottleZ + 0.004f), 0.015f, 0.015f, v1 + 0.035f, v1 + 0.045f, 14);
            B.YDisc(m, new Vector2(x, BottleZ + 0.004f), 0f, 0.015f, v1 + 0.045f, 14);
            // Pressure gauge on the front of the valve.
            m.Current = Steel;
            B.Tube(m, new Vector3(x + 0.01f, v0 + 0.02f, BottleZ + 0.022f), new Vector3(x + 0.01f, v0 + 0.02f, BottleZ + 0.032f), 0.004f, 8);
            Gauge(m, x + 0.01f, v0 + 0.02f, BottleZ + 0.032f, 0.013f, 0.7f);
        }

        private static void Gauge(Mesh m, float x, float y, float z, float r, float needle)
        {
            m.Current = Steel;
            B.Tube(m, new Vector3(x, y, z), new Vector3(x, y, z + 0.008f), r, 16);
            var dial = new List<Vector3>();
            m.Current = White;
            for (int i = 0; i < 16; i++)
            {
                float a0 = i / 16f * MathF.PI * 2f, a1 = (i + 1) / 16f * MathF.PI * 2f;
                var o = new Vector3(x, y, z + 0.0082f);
                m.Tri(o, o + new Vector3(MathF.Cos(a0), MathF.Sin(a0), 0f) * r * 0.92f, o + new Vector3(MathF.Cos(a1), MathF.Sin(a1), 0f) * r * 0.92f,
                      Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ);
            }
            Box(m, Black, x - 0.0008f, y, z + 0.0083f, x + 0.0008f, y + r * 0.75f, z + 0.0088f);
        }

        private static void Plumbing(Mesh m)
        {
            float pipeY = BottleH + 0.02f + 0.02f - 0.002f; // valve outlet height (neckTop + 0.02)
            float body = BottleH * 0.78f, outletY = body + BottleH * 0.12f + 0.02f + 0.02f;
            // Manifold block on the back plate between the bottles, discharge line leaving it to the rear (through the plate).
            float mz0 = BackZ, mz1 = BackZ + 0.03f;
            Box(m, Brass, -0.03f, outletY - 0.02f, mz0, 0.03f, outletY + 0.02f, mz1);
            for (int i = 0; i < 2; i++)
            {
                float x = BottleX(i), sx = Math.Sign(x);
                var path = new List<Vector3>
                {
                    new(x, outletY, BottleZ - 0.045f),
                    new(x, outletY, BottleZ - 0.06f),
                    new(x - sx * 0.01f, outletY, mz1 + 0.012f),
                    new(sx * 0.03f, outletY, mz1 - 0.012f),
                };
                path[3] = new Vector3(sx * 0.03f, outletY, (mz0 + mz1) * 0.5f);
                m.Current = Steel;
                Sweep(m, path, 0.006f, 10);
            }
            // Junction box for the solenoid wires, on the back plate above the manifold.
            float jy = outletY + 0.06f;
            Box(m, Olive, -0.035f, jy - 0.025f, BackZ, 0.035f, jy + 0.025f, BackZ + 0.035f);
            Box(m, Steel, -0.03f, jy - 0.02f, BackZ + 0.035f, 0.03f, jy + 0.02f, BackZ + 0.037f);
            for (int i = 0; i < 2; i++)
            {
                float x = BottleX(i), sx = Math.Sign(x), top = outletY - 0.02f + 0.04f + 0.035f;
                var wire = new List<Vector3>
                {
                    new(x, top - 0.012f, BottleZ + 0.004f - 0.014f),
                    new(x, top - 0.006f, BottleZ - 0.03f),
                    new(x * 0.6f, jy + 0.005f, BackZ + 0.05f),
                    new(sx * 0.035f, jy, BackZ + 0.0175f),
                };
                m.Current = Black;
                Sweep(m, wire, 0.003f, 8);
            }
            _ = pipeY;
        }

        /// <summary>A capped tube along a path, its ring frame carried round each bend by the bend's own rotation (no flip
        /// or collapse on sharp turns in one plane).</summary>
        private static void Sweep(Mesh m, List<Vector3> path, float r, int n)
        {
            var pts = new List<Vector3>();
            foreach (var p in path) if (pts.Count == 0 || Vector3.Distance(pts[pts.Count - 1], p) > 1e-5f) pts.Add(p);
            if (pts.Count < 2) return;
            var tan = new Vector3[pts.Count];
            for (int i = 0; i < pts.Count; i++) tan[i] = Vector3.Normalize(pts[Math.Min(pts.Count - 1, i + 1)] - pts[Math.Max(0, i - 1)]);
            var u = Vector3.Normalize(Vector3.Cross(tan[0], Math.Abs(tan[0].Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            Vector3[] prev = null;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0)
                {
                    var axis = Vector3.Cross(tan[i - 1], tan[i]);
                    float s = axis.Length(), c = Vector3.Dot(tan[i - 1], tan[i]);
                    if (s > 1e-6f) u = Vector3.Transform(u, Quaternion.CreateFromAxisAngle(axis / s, MathF.Atan2(s, c)));
                    u = Vector3.Normalize(u - tan[i] * Vector3.Dot(u, tan[i]));
                }
                var w = Vector3.Cross(tan[i], u);
                var ring = new Vector3[n];
                for (int k = 0; k < n; k++) { float t = 2f * MathF.PI * k / n; ring[k] = u * MathF.Cos(t) + w * MathF.Sin(t); }
                if (prev != null)
                    for (int k = 0; k < n; k++)
                    {
                        int k1 = (k + 1) % n;
                        m.Quad(pts[i - 1] + prev[k] * r, pts[i - 1] + prev[k1] * r, pts[i] + ring[k1] * r, pts[i] + ring[k] * r, prev[k], prev[k1], ring[k1], ring[k], Vector3.Normalize(prev[k] + prev[k1] + ring[k1] + ring[k]));
                    }
                if (i == 0 || i == pts.Count - 1)
                {
                    var cap = i == 0 ? -tan[0] : tan[i];
                    for (int k = 0; k < n; k++) m.Tri(pts[i], pts[i] + ring[k] * r, pts[i] + ring[(k + 1) % n] * r, cap, cap, cap, cap);
                }
                prev = ring;
            }
        }

        /// <summary>The bounding box (metres): the part's fixed size.</summary>
        internal static Vector3 Size()
        {
            var m = Raw();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return hi - lo;
        }
    }
}
