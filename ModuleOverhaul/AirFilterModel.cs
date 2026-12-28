using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using T = ModuleOverhaul.Models.TurboModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Air filter (System.Numerics only): an oil-bath air cleaner. Upright canister: the oil cup at the bottom held by
    /// three over-centre latches, the filter body with a mounting band and bracket plate on its back (-x), the intake gap
    /// under a stepped cap with a centre stud and wing nut, and a side outlet with a hose bead facing +x where the
    /// player's pipe meets it. Fixed size. Centred, standing on y = 0; metres.
    /// Sub 0 tank paint, 1 steel, 2 dark, 3 tank paint (oil cup), 4 polished, 5 aluminium, 6 filter media.
    /// </summary>
    internal static class AirFilterModel
    {
        internal const int Paint = 0, Steel = 1, Dark = 2, Black = 3, Polished = 4, Alu = 5, Media = 6;
        private const float R = 0.105f;

        internal static Mesh Build() => FcsModel.Centred(Raw());
        internal static Mesh BuildPanel() => FcsModel.Centred(PanelRaw());

        private static Vector3? panelSize;

        internal static Vector3 PanelSize()
        {
            if (panelSize is Vector3 s) return s;
            var m = PanelRaw();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            panelSize = hi - lo;
            return panelSize.Value;
        }

        private static Vector3? size;

        internal static Vector3 Size()
        {
            if (size is Vector3 s) return s;
            var m = Raw();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            size = hi - lo;
            return size.Value;
        }

        private static readonly Vector3 Y = Vector3.UnitY, X = Vector3.UnitX;
        private static Vector3 P(float x, float y, float z) => new(x, y, z);

        private static Mesh Raw()
        {
            var m = new Mesh();
            // Oil cup with a rolled lip, its bottom.
            T.Cyl(m, Black, P(0, 0, 0), P(0, 0.105f, 0), R + 0.008f, R + 0.008f);
            T.Ring(m, Black, P(0, 0, 0), -Y, 0f, R + 0.008f);
            T.Cyl(m, Black, P(0, 0.105f, 0), P(0, 0.113f, 0), R + 0.012f, R + 0.012f);
            T.Ring(m, Black, P(0, 0.105f, 0), -Y, R + 0.008f, R + 0.012f);
            T.Ring(m, Black, P(0, 0.113f, 0), Y, R, R + 0.012f);
            // Filter body.
            T.Cyl(m, Paint, P(0, 0.113f, 0), P(0, 0.30f, 0), R, R);
            // Three over-centre latches from the body down onto the cup's lip.
            for (int i = 0; i < 3; i++)
            {
                float a = MathF.PI / 3f + 2f * MathF.PI * i / 3f;    // clear of the outlet (+x) and the bracket (-x)
                var d = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                var t = new Vector3(-d.Z, 0f, d.X);
                m.Current = Steel;
                RadiatorModel.OBox(m, d * (R + 0.006f) + Y * 0.135f, t, Y, d, 0.012f, 0.012f, 0.006f);         // body clip
                RadiatorModel.OBox(m, d * (R + 0.011f) + Y * 0.112f, t, Y, d, 0.008f, 0.02f, 0.003f);           // lever
                RadiatorModel.OBox(m, d * (R + 0.014f) + Y * 0.093f, t, Y, d, 0.01f, 0.004f, 0.004f);           // hook under the lip
            }
            // Mounting band with its pinch ears, and the bracket plate on the back.
            T.Cyl(m, Steel, P(0, 0.19f, 0), P(0, 0.215f, 0), R + 0.003f, R + 0.003f);
            T.Ring(m, Steel, P(0, 0.19f, 0), -Y, R, R + 0.003f);
            T.Ring(m, Steel, P(0, 0.215f, 0), Y, R, R + 0.003f);
            m.Current = Steel;
            foreach (float s in new[] { -1f, 1f })
                B.Box(m, P(-R - 0.03f, 0.19f, s * 0.012f - 0.003f), P(-R + 0.004f, 0.215f, s * 0.012f + 0.003f));
            B.Box(m, P(-R - 0.036f, 0.12f, -0.07f), P(-R - 0.03f, 0.29f, 0.07f));
            m.Current = Polished;
            foreach (float y in new[] { 0.14f, 0.27f })
                foreach (float z in new[] { -0.05f, 0.05f })
                    B.Tube(m, P(-R - 0.036f, y, z), P(-R - 0.042f, y, z), 0.006f, 6);
            B.Tube(m, P(-R - 0.03f, 0.2025f, -0.02f), P(-R - 0.03f, 0.2025f, 0.02f), 0.004f, 6);
            // Side outlet with a hose bead, facing +x.
            T.Cyl(m, Paint, P(R - 0.01f, 0.235f, 0), P(R + 0.07f, 0.235f, 0), 0.042f, 0.042f);
            T.Cyl(m, Paint, P(R + 0.052f, 0.235f, 0), P(R + 0.058f, 0.235f, 0), 0.0455f, 0.0455f);
            T.Ring(m, Paint, P(R + 0.052f, 0.235f, 0), -X, 0.042f, 0.0455f);
            T.Ring(m, Paint, P(R + 0.058f, 0.235f, 0), X, 0.042f, 0.0455f);
            T.Ring(m, Paint, P(R + 0.07f, 0.235f, 0), X, 0.036f, 0.042f);
            T.Cyl(m, Dark, P(R + 0.07f, 0.235f, 0), P(R + 0.04f, 0.235f, 0), 0.036f, 0.036f, inward: true);
            T.Ring(m, Dark, P(R + 0.04f, 0.235f, 0), X, 0f, 0.036f);
            // Intake: a dark gap all round under the cap, the cap standing on short posts.
            T.Ring(m, Paint, P(0, 0.30f, 0), Y, R - 0.012f, R);
            T.Cyl(m, Dark, P(0, 0.30f, 0), P(0, 0.325f, 0), R - 0.012f, R - 0.012f);
            m.Current = Steel;
            for (int i = 0; i < 6; i++)
            {
                float a = 2f * MathF.PI * i / 6f;
                var c = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * (R - 0.02f);
                B.Tube(m, c + Y * 0.30f, c + Y * 0.325f, 0.005f, 8);
            }
            // Stepped cap with a rolled rim.
            T.Cyl(m, Paint, P(0, 0.325f, 0), P(0, 0.338f, 0), R + 0.012f, R + 0.012f);
            T.Ring(m, Paint, P(0, 0.325f, 0), -Y, R - 0.012f, R + 0.012f);
            T.Cyl(m, Paint, P(0, 0.338f, 0), P(0, 0.352f, 0), R + 0.004f, R - 0.02f);
            T.Ring(m, Paint, P(0, 0.338f, 0), Y, R + 0.004f, R + 0.012f);
            T.Cyl(m, Paint, P(0, 0.352f, 0), P(0, 0.36f, 0), R - 0.02f, R - 0.02f);
            T.Ring(m, Paint, P(0, 0.36f, 0), Y, 0.012f, R - 0.02f);
            // Centre stud and wing nut.
            T.Cyl(m, Steel, P(0, 0.36f, 0), P(0, 0.385f, 0), 0.006f, 0.006f, segs: 12);
            m.Current = Steel;
            B.Tube(m, P(0, 0.36f, 0), P(0, 0.372f, 0), 0.012f, 12);
            RadiatorModel.OBox(m, P(0, 0.376f, 0), X, Y, Vector3.UnitZ, 0.03f, 0.009f, 0.003f);
            T.Ring(m, Steel, P(0, 0.385f, 0), Y, 0f, 0.006f, 12);
            return m;
        }
        // ---- Panel: rectangular open filter ------------------------------------------------------------------

        private const float Hx = 0.20f, H = 0.20f, Hz = 0.12f, Leg = 0.022f, Th = 0.003f, Pitch = 0.014f, Depth = 0.012f;

        /// <summary>
        /// Rectangular open filter: pleated element exposed on the top, front and back, a painted base plate with a
        /// bolting lip and painted end plates, aluminium angle along all twelve edges, and a rectangular outlet pad on
        /// the +x end plate where the player's pipe meets it.
        /// </summary>
        private static Mesh PanelRaw()
        {
            var m = new Mesh();
            var Z = Vector3.UnitZ;
            // Base plate with its bolting lip, end plates.
            m.Current = Paint;
            B.Box(m, P(-Hx - 0.03f, 0f, -Hz - 0.012f), P(Hx + 0.03f, 0.006f, Hz + 0.012f));
            foreach (float s in new[] { -1f, 1f })
                B.Box(m, P(Math.Min(s * Hx, s * (Hx - 0.006f)), 0.006f, -Hz), P(Math.Max(s * Hx, s * (Hx - 0.006f)), H, Hz));
            m.Current = Polished;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    B.Tube(m, P(sx * (Hx + 0.016f), 0.006f, sz * (Hz - 0.03f)), P(sx * (Hx + 0.016f), 0.013f, sz * (Hz - 0.03f)), 0.0065f, 6);
            // Pleated element: top, front and back.
            Pleats(m, P(-Hx + 0.006f, H, -Hz), X, Z, Y, 2f * (Hx - 0.006f), 2f * Hz);
            Pleats(m, P(-Hx + 0.006f, 0.006f, Hz), X, Y, Z, 2f * (Hx - 0.006f), H - 0.006f);
            Pleats(m, P(-Hx + 0.006f, 0.006f, -Hz), X, Y, -Z, 2f * (Hx - 0.006f), H - 0.006f);
            // Aluminium angle on every edge, riveted.
            foreach (float y in new[] { 0.006f, H })
                foreach (float z in new[] { -Hz, Hz })
                    Angle(m, X, P(0f, y, z), y > 0.1f ? Y : -Y, z > 0f ? Z : -Z, 2f * Hx);
            foreach (float x in new[] { -Hx, Hx })
                foreach (float z in new[] { -Hz, Hz })
                    Angle(m, Y, P(x, (H + 0.006f) * 0.5f, z), x > 0f ? X : -X, z > 0f ? Z : -Z, H - 0.006f);
            foreach (float x in new[] { -Hx, Hx })
                foreach (float y in new[] { 0.006f, H })
                    Angle(m, Z, P(x, y, 0f), x > 0f ? X : -X, y > 0.1f ? Y : -Y, 2f * Hz);
            // Outlet pad on the +x end with a dark opening and four bolts.
            m.Current = Paint;
            B.Box(m, P(Hx, 0.05f, -0.065f), P(Hx + 0.01f, 0.155f, 0.065f));
            m.Current = Dark;
            m.Flat(P(Hx + 0.0102f, 0.064f, -0.05f), P(Hx + 0.0102f, 0.141f, -0.05f), P(Hx + 0.0102f, 0.141f, 0.05f), P(Hx + 0.0102f, 0.064f, 0.05f), X);
            m.Current = Polished;
            foreach (float y in new[] { 0.057f, 0.148f })
                foreach (float z in new[] { -0.057f, 0.057f })
                    B.Tube(m, P(Hx + 0.01f, y, z), P(Hx + 0.016f, y, z), 0.0045f, 6);
            return m;
        }

        /// <summary>An aluminium angle along `axis` (length len) on the edge through c, its legs lying on the faces whose
        /// outward normals are a and b; rivets through each leg.</summary>
        private static void Angle(Mesh m, Vector3 axis, Vector3 c, Vector3 a, Vector3 b, float len)
        {
            m.Current = Alu;
            var half = axis * (len * 0.5f + Th);
            // Leg on face a (normal a), reaching back along -b.
            Span(m, c - half, c + half, c + a * Th, c - b * Leg);
            // Leg on face b (normal b), reaching back along -a.
            Span(m, c - half, c + half, c + b * Th, c - a * Leg);
            int n = Math.Max(2, (int)(len / 0.09f));
            for (int i = 0; i < n; i++)
            {
                var at = c + axis * (len * ((i + 0.5f) / n - 0.5f));
                B.Tube(m, at + a * Th - b * (Leg * 0.5f), at + a * (Th + 0.0015f) - b * (Leg * 0.5f), 0.0028f, 8);
                B.Tube(m, at + b * Th - a * (Leg * 0.5f), at + b * (Th + 0.0015f) - a * (Leg * 0.5f), 0.0028f, 8);
            }
        }

        /// <summary>A box spanning the two ends along its axis and the corner points p and q across it.</summary>
        private static void Span(Mesh m, Vector3 e0, Vector3 e1, Vector3 p, Vector3 q)
        {
            var lo = Vector3.Min(Vector3.Min(e0, e1), Vector3.Min(p, q));
            var hi = Vector3.Max(Vector3.Max(e0, e1), Vector3.Max(p, q));
            // Keep the cross section from p and q, the length from e0..e1.
            var ax = Vector3.Abs(Vector3.Normalize(e1 - e0));
            lo = lo * (Vector3.One - ax) + Vector3.Min(e0, e1) * ax;
            hi = hi * (Vector3.One - ax) + Vector3.Max(e0, e1) * ax;
            var pl = Vector3.Min(p, q); var ph = Vector3.Max(p, q);
            lo = lo * ax + pl * (Vector3.One - ax);
            hi = hi * ax + ph * (Vector3.One - ax);
            B.Box(m, lo, hi);
        }

        /// <summary>A pleated face: from corner o, pleats pitched along u (length lu), ridges along v (length lv),
        /// outer ridges in the face plane and valleys Depth in from it (n = outward normal).</summary>
        private static void Pleats(Mesh m, Vector3 o, Vector3 u, Vector3 v, Vector3 n, float lu, float lv)
        {
            m.Current = Media;
            int k = (int)MathF.Floor(lu / (Pitch * 0.5f));
            float step = lu / k;
            float run = 0f;
            for (int i = 0; i < k; i++)
            {
                float d0 = i % 2 == 0 ? 0f : -Depth, d1 = i % 2 == 0 ? -Depth : 0f;
                var a = o + u * (i * step) + n * d0;
                var b = o + u * ((i + 1) * step) + n * d1;
                var s = b - a;
                float su = Vector3.Dot(s, u), sn = Vector3.Dot(s, n);
                var nrm = Vector3.Normalize(n * su - u * sn);
                float sl = s.Length();
                Vector2 ua = new(run, 0f), ub = new(run + sl, 0f), uc = new(run + sl, lv), ud = new(run, lv);
                m.Tri(a, b, b + v * lv, nrm, nrm, nrm, nrm, ua, ub, uc);
                m.Tri(a, b + v * lv, a + v * lv, nrm, nrm, nrm, nrm, ua, uc, ud);
                run += sl;
            }
        }
    }
}
