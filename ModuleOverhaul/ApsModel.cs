using System;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using K = ModuleOverhaul.Models.PanelKit;
using B = ModuleOverhaul.Models.BatteryModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// Active protection system parts (System.Numerics only: compiled into the plugin and into Prerender). PanelKit
    /// subs (body 0 = tank paint on the outside parts, panel grey on the control unit). y up, metres, +z is where a part
    /// looks or fires.
    /// - Radar panel: a flat array in a shallow housing, looks along +z.
    /// - Radar mast: a drum radome on a short post, all round.
    /// - Control unit: an electronics box with status lamps and an arming switch (inside the tank).
    /// - Fixed launcher: two or four tubes in a cradle, firing along +z.
    /// - Turret launcher: two tubes either side of a head on a turntable.
    /// </summary>
    internal static class ApsModel
    {
        private const int Segs = 24;
        private static Vector3 V(float x, float y, float z) => new(x, y, z);

        // ---- radar panel -------------------------------------------------------------------------------

        private const float PanW = 0.40f, PanH = 0.28f, PanD = 0.09f;
        internal static Vector3 PanelSize() => Extent(BuildPanel());

        internal static Mesh BuildPanel()
        {
            // The Drozd-type radar: a long low box lying along its line of sight. Its rear half carries a field of
            // stamped louvres on top, a plain middle has a block on one side, and the front tapers to a humped,
            // pointed radome.
            var m = new Mesh();
            const float hw = 0.14f, h = 0.10f, zr = -0.46f, zm = 0.10f, zt = 0.36f, rc = 0.006f, er = 0.003f;
            Vector3[] RR(float x0, float x1, float y0, float y1, float z, float r)
            {
                var o = RoundCorners(new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) }, r, 16);
                var res = new Vector3[o.Count];
                for (int i = 0; i < res.Length; i++) res[i] = V(o[i].X, o[i].Y, z);
                return res;
            }
            void Fan(Vector3[] ring, Vector3 n)
            {
                var c = Vector3.Zero; foreach (var p in ring) c += p / ring.Length;
                m.Current = K.Body;
                for (int i = 0; i < ring.Length; i++) m.Tri(c, ring[i], ring[(i + 1) % ring.Length], n, n, n, n);
            }
            // The box: one skin with rounded long edges, its rear rim rolled over.
            {
                var rings = new System.Collections.Generic.List<Vector3[]>();
                for (int t = 0; t <= 6; t++) { float ph = t / 6f * MathF.PI * 0.5f, g = er * (1f - MathF.Sin(ph)); rings.Add(RR(-hw + g, hw - g, g, h - g, zr + er * (1f - MathF.Cos(ph)), rc)); }
                for (int t = 1; t <= 16; t++) rings.Add(RR(-hw, hw, 0f, h, zr + er + (zm - zr - er) * t / 16f, rc));
                Loft(m, K.Body, rings, V(0f, h * 0.5f, (zr + zm) * 0.5f));
                Fan(rings[0], -Vector3.UnitZ);
            }
            // Louvre panel: a slightly raised plate, four blocks of short louvres with a blank cross between them.
            const float pz0 = zr + 0.02f, pz1 = -0.08f, pt = h + 0.004f;
            RBox(m, K.Body, -hw + 0.012f, pz0, hw - 0.012f, pz1, h - 0.001f, pt, 0.008f, 0.0012f, p => V(p.X, p.Z, p.Y));
            float zc = (pz0 + pz1) * 0.5f;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    for (int c = 0; c < 3; c++)
                        for (int r = 0; r < 10; r++)
                        {
                            // One stamped louvre: a rounded hood pressed up from the sheet, closed at both ends, its open side dark.
                            float x = sx * (0.028f + c * 0.036f), z = zc + sz * (0.022f + r * 0.0145f);
                            const float hl = 0.014f, lw = 0.008f, lh = 0.0035f, tin = 0.003f; const int LS = 20;
                            float zb = z - lw * 0.5f, zf = z + lw * 0.5f;
                            m.Current = K.Body;
                            for (int k = 0; k < LS; k++)
                            {
                                float p0 = k / (float)LS * MathF.PI * 0.5f, p1 = (k + 1) / (float)LS * MathF.PI * 0.5f;
                                float za = zb + lw * (1f - MathF.Cos(p0)), ya = pt + lh * MathF.Sin(p0), ia = tin * MathF.Sin(p0);
                                float zq = zb + lw * (1f - MathF.Cos(p1)), yq = pt + lh * MathF.Sin(p1), iq = tin * MathF.Sin(p1);
                                var na = Vector3.Normalize(new Vector3(0f, lw * MathF.Sin(p0) + 1e-5f, -lh * MathF.Cos(p0)));
                                var nq = Vector3.Normalize(new Vector3(0f, lw * MathF.Sin(p1) + 1e-5f, -lh * MathF.Cos(p1)));
                                m.Quad(V(x - hl + ia, ya, za), V(x + hl - ia, ya, za), V(x + hl - iq, yq, zq), V(x - hl + iq, yq, zq), na, na, nq, nq, Vector3.Normalize(na + nq));
                                foreach (float e in new[] { -1f, 1f })
                                {
                                    var en = Vector3.Normalize(new Vector3(e, 0.5f, 0f));
                                    m.Tri(V(x + e * hl, pt, zf), V(x + e * (hl - ia), ya, za), V(x + e * (hl - iq), yq, zq), en, en, en, en);
                                }
                            }
                            m.Current = K.Dark;
                            m.Flat(V(x - hl, pt, zf), V(x + hl, pt, zf), V(x + hl - tin, pt + lh, zf), V(x - hl + tin, pt + lh, zf), Vector3.UnitZ);
                        }
            // The plain middle: a cover plate on top, a block on one side.
            RBox(m, K.Body, -hw + 0.012f, pz1 + 0.02f, hw - 0.012f, zm - 0.015f, h - 0.001f, h + 0.004f, 0.008f, 0.0012f, p => V(p.X, p.Z, p.Y));
            RBox(m, K.Body, -0.04f, 0f, zm - 0.01f, h + 0.012f, hw - 0.01f, hw + 0.05f, 0.006f, 0.003f, p => V(p.Z, p.Y, p.X));
            // The front wedges inward to a narrow flat end; the radome is a separate piece attached to that end.
            {
                var rings = new System.Collections.Generic.List<Vector3[]>();
                for (int t = 0; t <= 8; t++) { float f = t / 8f, w = hw + (0.06f - hw) * f; rings.Add(RR(-w, w, 0f, h, zm + (zt - zm) * f, rc)); }
                Loft(m, K.Body, rings, V(0f, h * 0.5f, (zm + zt) * 0.5f));
                Fan(rings[^1], Vector3.UnitZ);
            }
            // The radome: a wedge again; near its tip the top and bottom chamfer in toward each other.
            // A lip round its base lies on the box's end face and is bolted to it.
            RBox(m, K.Body, -0.058f, 0.002f, 0.058f, h - 0.002f, zt - 0.001f, zt + 0.006f, 0.006f, 0.0015f, null);
            foreach (float s in new[] { -1f, 1f })
            {
                var at = new System.Collections.Generic.List<Vector3>();
                foreach (float y in new[] { 0.022f, 0.05f, 0.078f }) at.Add(V(s * 0.050f, y, zt + 0.006f));
                foreach (float x in new[] { -0.024f, 0.024f }) at.Add(V(x, s > 0 ? h - 0.009f : 0.009f, zt + 0.006f));
                foreach (var p in at)
                {
                    Turned(m, K.Steel, p, Vector3.UnitZ, 16, (0f, 0.0058f), (0.0008f, 0.0062f), (0.0012f, 0.0062f), (0.0012f, 0f));
                    Hex(m, p + Vector3.UnitZ * 0.0012f, Vector3.UnitZ, 0.004f);
                }
            }
            {
                const float rr = 0.003f;
                var a = new System.Collections.Generic.List<Vector3[]>();
                for (int t = 0; t <= 6; t++) { float f = t / 6f, w = 0.042f + (0.0291f - 0.042f) * f; a.Add(RR(-w, w, 0.016f, h - 0.016f, zt + 0.006f + (0.045f - 0.006f) * f, rr)); }
                Loft(m, K.Body, a, V(0f, h * 0.5f, zt + 0.02f));
                var b2 = new System.Collections.Generic.List<Vector3[]>();
                for (int t = 0; t <= 4; t++) { float f = t / 4f, w = 0.0291f + (0.022f - 0.0291f) * f, c = 0.016f + 0.018f * f; b2.Add(RR(-w, w, c, h - c, zt + 0.045f + 0.025f * f, rr)); }
                Loft(m, K.Body, b2, V(0f, h * 0.5f, zt + 0.05f));
                Fan(b2[^1], Vector3.UnitZ);
            }
            return FcsModel.Centred(m);
        }

        /// <summary>A box with rounded corners in its x-y outline (radius rc) and both end rims rolled over (radius er),
        /// from z0 to z1; map places it (a linear re-ordering of axes).</summary>
        private static void RBox(Mesh m, int sub, float x0, float y0, float x1, float y1, float z0, float z1, float rc, float er, Func<Vector3, Vector3> map)
        {
            map ??= p => p;
            Vector3[] R(float g, float z)
            {
                var o = RoundCorners(new[] { new Vector2(x0 + g, y0 + g), new Vector2(x1 - g, y0 + g), new Vector2(x1 - g, y1 - g), new Vector2(x0 + g, y1 - g) }, rc, 12);
                var res = new Vector3[o.Count];
                for (int i = 0; i < res.Length; i++) res[i] = map(V(o[i].X, o[i].Y, z));
                return res;
            }
            var rings = new System.Collections.Generic.List<Vector3[]>();
            if (er > 0f)
            {
                for (int t = 0; t <= 5; t++) { float ph = t / 5f * MathF.PI * 0.5f; rings.Add(R(er * (1f - MathF.Sin(ph)), z0 + er * (1f - MathF.Cos(ph)))); }
                for (int t = 0; t <= 5; t++) { float ph = t / 5f * MathF.PI * 0.5f; rings.Add(R(er * (1f - MathF.Cos(ph)), z1 - er + er * MathF.Sin(ph))); }
            }
            else { rings.Add(R(0f, z0)); rings.Add(R(0f, z1)); }
            var inside = map(V((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f));
            Loft(m, sub, rings, inside);
            var up = Vector3.Normalize(map(Vector3.UnitZ) - map(Vector3.Zero));
            foreach (var (ring, n) in new[] { (rings[0], -up), (rings[^1], up) })
            {
                var c = Vector3.Zero; foreach (var p in ring) c += p / ring.Length;
                for (int i = 0; i < ring.Length; i++) m.Tri(c, ring[i], ring[(i + 1) % ring.Length], n, n, n, n);
            }
        }

        // A four-sided hull between two rectangles facing each other along z; `cap` closes the far end.
        private static void Hull(Mesh m, int sub, float ax0, float ax1, float ay0, float ay1, float az, float bx0, float bx1, float by0, float by1, float bz, bool cap)
        {
            m.Current = sub;
            Vector3[] a = { new(ax0, ay0, az), new(ax1, ay0, az), new(ax1, ay1, az), new(ax0, ay1, az) };
            Vector3[] b = { new(bx0, by0, bz), new(bx1, by0, bz), new(bx1, by1, bz), new(bx0, by1, bz) };
            var mid = (a[0] + a[2] + b[0] + b[2]) * 0.25f;
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                var o = Vector3.Normalize(Vector3.Cross(a[j] - a[i], b[i] - a[i]));
                if (Vector3.Dot(o, (a[i] + a[j] + b[i] + b[j]) * 0.25f - mid) < 0f) o = -o;
                m.Flat(a[i], a[j], b[j], b[i], o);
            }
            if (cap) m.Flat(b[0], b[1], b[2], b[3], Vector3.UnitZ);
        }

        // ---- radar mast --------------------------------------------------------------------------------

        private const float MastFlange = 0.055f, MastPost = 0.022f, MastDrum = 0.075f;
        internal static Vector3 MastSize() => new(MastDrum * 2f, 0.265f, MastDrum * 2f);

        internal static Mesh BuildMast()
        {
            var m = new Mesh();
            Vector3 Y = Vector3.UnitY;
            Solid(m, K.Body, V(0, 0, 0), V(0, 0.012f, 0), MastFlange);
            for (int k = 0; k < 6; k++)
            {
                float a = k * MathF.PI / 3f;
                Solid(m, K.Steel, V(MathF.Cos(a) * 0.043f, 0.012f, MathF.Sin(a) * 0.043f), V(MathF.Cos(a) * 0.043f, 0.016f, MathF.Sin(a) * 0.043f), 0.005f);
            }
            TurboModel.Cyl(m, K.Body, V(0, 0.012f, 0), V(0, 0.15f, 0), MastPost, MastPost, false, Segs);
            TurboModel.Cyl(m, K.Body, V(0, 0.15f, 0), V(0, 0.165f, 0), MastPost, MastDrum, false, Segs);
            // The drum: painted rims, a dark radome band between them.
            TurboModel.Cyl(m, K.Body, V(0, 0.165f, 0), V(0, 0.18f, 0), MastDrum, MastDrum, false, Segs);
            TurboModel.Cyl(m, K.Dark, V(0, 0.18f, 0), V(0, 0.24f, 0), MastDrum - 0.003f, MastDrum - 0.003f, false, Segs);
            TurboModel.Ring(m, K.Body, V(0, 0.18f, 0), Y, MastDrum - 0.003f, MastDrum, Segs);
            TurboModel.Ring(m, K.Body, V(0, 0.24f, 0), -Y, MastDrum - 0.003f, MastDrum, Segs);
            TurboModel.Cyl(m, K.Body, V(0, 0.24f, 0), V(0, 0.255f, 0), MastDrum, MastDrum, false, Segs);
            TurboModel.Cyl(m, K.Body, V(0, 0.255f, 0), V(0, 0.265f, 0), MastDrum, MastDrum * 0.8f, false, Segs);
            TurboModel.Ring(m, K.Body, V(0, 0.265f, 0), Y, 0f, MastDrum * 0.8f, Segs);
            return FcsModel.Centred(m);
        }

        // ---- control unit ------------------------------------------------------------------------------

        internal static Vector3 ControlSize() => Extent(BuildControl());

        /// <summary>A large armoured box on the outside of the tank: a cover held by a ring of bolts, crossed stiffening
        /// ribs pressed into it, four mounting tabs (one large bolt each) braced to the box by triangular gussets. No
        /// wires. Built cover-forward (+z), then laid on its back: the tabs sit on the surface, the cover faces out.</summary>
        internal static Mesh BuildControl()
        {
            var b = new Mesh();
            const float hw = 0.20f, hh = 0.17f, d = 0.165f, lip = 0.015f, F = 0.173f;
            // The box: four flat sides, each vertical corner bevelled; the bevel is the welded seam (weld strip, u along it).
            {
                const float cb = 0.007f, k = RadiatorModel.WeldScale, ww = RadiatorModel.WeldW;
                Vector2[] oc = { new(-hw + cb, -hh), new(hw - cb, -hh), new(hw, -hh + cb), new(hw, hh - cb), new(hw - cb, hh), new(-hw + cb, hh), new(-hw, hh - cb), new(-hw, -hh + cb) };
                for (int i = 0; i < 8; i++)
                {
                    Vector2 p = oc[i], q = oc[(i + 1) % 8], e = q - p;
                    var o = Vector3.Normalize(new Vector3(e.Y, -e.X, 0f));
                    if (Vector3.Dot(o, new Vector3(p.X + q.X, p.Y + q.Y, 0f)) < 0f) o = -o;
                    if (i % 2 == 0) { b.Current = K.Body; b.Flat(V(p.X, p.Y, 0f), V(q.X, q.Y, 0f), V(q.X, q.Y, d), V(p.X, p.Y, d), o); }
                    else
                    {
                        b.Current = K.Yellow;
                        b.Quad(V(p.X, p.Y, 0f), V(q.X, q.Y, 0f), V(q.X, q.Y, d), V(p.X, p.Y, d), o, o, o, o, o,
                            new[] { new Vector2(0f, 0f), new Vector2(0f, ww) * k, new Vector2(d, ww) * k, new Vector2(d, 0f) * k });
                    }
                }
                b.Current = K.Body;
            }
            K.Box(b, K.Body, -hw - lip, -hh - lip, d - 0.012f, hw + lip, hh + lip, d);          // the box's flange
            K.Box(b, K.Body, -hw - lip, -hh - lip, d + 0.0015f, hw + lip, hh + lip, F);          // the cover
            K.Box(b, K.Rubber, -hw - lip + 0.002f, -hh - lip + 0.002f, d, hw + lip - 0.002f, hh + lip - 0.002f, d + 0.0015f);   // its gasket
            // The cover: a lid bevelled on all four edges, six stamped lines on its flat top. The bolts that hold it
            // sit in pockets let into the bevel from above.
            const float bev = 0.032f, lh = 0.022f, zr = F, zt = zr + lh, pt = 0.024f, pw = 0.013f;
            b.Current = K.Body;
            b.Flat(V(-hw - lip + bev, -hh - lip + bev, zt), V(hw + lip - bev, -hh - lip + bev, zt), V(hw + lip - bev, hh + lip - bev, zt), V(-hw - lip + bev, hh + lip - bev, zt), Vector3.UnitZ);
            float rx = hw + lip - bev - 0.006f, ry = hh + lip - bev - 0.006f;
            // Six stampings radiate from a blank centre: one to each corner, one to the middle of each long edge.
            foreach (var to in new[] { new Vector2(rx, ry), new Vector2(-rx, ry), new Vector2(rx, -ry), new Vector2(-rx, -ry), new Vector2(0f, ry), new Vector2(0f, -ry) })
            {
                var from = Vector2.Normalize(to) * 0.045f;
                F2(b, from.X, from.Y, to.X, to.Y, 0.006f, zt, zt + 0.0025f);
            }
            void Edge(Vector3 n, Vector3 u, float E, float L, float[] bolts)
            {
                Vector3 P(float along, float depth, float z) => n * (E - depth) + u * along + Vector3.UnitZ * z;
                var sn = Vector3.Normalize(n * lh + Vector3.UnitZ * bev);
                float zp = zr + lh * pt / bev;
                float prev = -L; bool first = true;
                b.Current = K.Body;
                void Slope(float a, float c, bool endA, bool endC) =>
                    b.Flat(P(a, 0f, zr), P(c, 0f, zr), P(endC ? c - bev : c, bev, zt), P(endA ? a + bev : a, bev, zt), sn);
                foreach (float x in bolts)
                {
                    Slope(prev, x - pw, first, false); first = false;
                    b.Flat(P(x - pw, 0f, zr), P(x + pw, 0f, zr), P(x + pw, pt, zr), P(x - pw, pt, zr), Vector3.UnitZ);       // the pocket's floor
                    b.Flat(P(x - pw, pt, zr), P(x + pw, pt, zr), P(x + pw, pt, zp), P(x - pw, pt, zp), n);                  // its back wall
                    b.Flat(P(x - pw, pt, zp), P(x + pw, pt, zp), P(x + pw, bev, zt), P(x - pw, bev, zt), sn);               // the bevel above it
                    b.Tri(P(x - pw, 0f, zr), P(x - pw, pt, zr), P(x - pw, pt, zp), u, u, u, u);
                    b.Tri(P(x + pw, 0f, zr), P(x + pw, pt, zr), P(x + pw, pt, zp), -u, -u, -u, -u);
                    Turned(b, K.Steel, P(x, pt * 0.5f, zr), Vector3.UnitZ, 20, (0f, 0.0092f), (0.0008f, 0.0098f), (0.0013f, 0.0098f), (0.0013f, 0f)); Hex(b, P(x, pt * 0.5f, zr + 0.0013f), Vector3.UnitZ, 0.0065f);
                    b.Current = K.Body;
                    prev = x + pw;
                }
                Slope(prev, L, false, true);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                Edge(Vector3.UnitY * s, Vector3.UnitX, hh + lip, hw + lip, new[] { -0.14f, -0.047f, 0.047f, 0.14f });
                Edge(Vector3.UnitX * s, Vector3.UnitY, hw + lip, hh + lip, new[] { -0.09f, 0f, 0.09f });
            }
            // Mounting tabs: a plate on the surface, one large bolt on a washer, a gusset each side.
            const float tabT = 0.012f, tabOut = 0.07f, tabHalf = 0.04f, gT = 0.007f;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float yc in new[] { -0.105f, 0.105f })
                {
                    RBox(b, K.Body, MathF.Min(sx * (hw - 0.016f), sx * (hw + tabOut)), yc - tabHalf, MathF.Max(sx * (hw - 0.016f), sx * (hw + tabOut)), yc + tabHalf, 0f, tabT, 0.012f, 0.0015f, null);
                    var at = V(sx * (hw + tabOut * 0.56f), yc, tabT);
                    b.Current = K.Steel;
                    Turned(b, K.Steel, at, Vector3.UnitZ, 40, (0f, 0.020f), (0.001f, 0.021f), (0.003f, 0.021f), (0.003f, 0f));
                    B.Tube(b, at + Vector3.UnitZ * 0.003f, at + Vector3.UnitZ * 0.015f, 0.015f, 6);
                    Turned(b, K.Steel, at + Vector3.UnitZ * 0.015f, Vector3.UnitZ, 24, (0f, 0.007f), (0.003f, 0.007f), (0.004f, 0.006f), (0.004f, 0f));
                    foreach (float sg in new[] { -1f, 1f })
                    {
                        float y0 = yc + sg * tabHalf - (sg > 0 ? gT : 0f);
                        Prism(b, K.Body, new[] { V(sx * hw, y0, tabT), V(sx * (hw + tabOut - 0.004f), y0, tabT), V(sx * hw, y0, 0.085f) }, Vector3.UnitY * gT);
                    }
                }
            // Sets of louvres stamped into both long sides.
            foreach (float sy in new[] { -1f, 1f })
                foreach (float cx in new[] { -0.095f, 0.095f })
                    for (int k = 0; k < 6; k++)
                    {
                        b.Current = K.Body;
                        FcsModel.Louvre(b, V(cx + (k - 2.5f) * 0.022f, sy * hh, 0.075f), Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY * sy, 0.10f, 0.012f, 0.005f);
                    }
            // Two capped ports on one short side, between the tabs (no wires).
            foreach (float y in new[] { -0.03f, 0.03f })
            {
                b.Current = K.Steel;
                Turned(b, K.Steel, V(-hw, y, 0.10f), -Vector3.UnitX, 48, (0f, 0.020f), (0.003f, 0.020f), (0.004f, 0.019f), (0.004f, 0.017f), (0.016f, 0.017f));
                b.Current = K.Dark;
                Turned(b, K.Dark, V(-hw - 0.016f, y, 0.10f), -Vector3.UnitX, 48, (0f, 0.017f), (0f, 0.0205f), (0.004f, 0.0205f), (0.004f, 0.0195f), (0.006f, 0.0195f), (0.006f, 0.0205f), (0.012f, 0.0205f), (0.014f, 0.0185f), (0.014f, 0f));
            }
            var m = new Mesh();
            K.AppendTurned(m, b, Matrix4x4.CreateRotationX(-MathF.PI / 2f), Vector3.Zero);   // cover up, back on the surface
            return FcsModel.Centred(m);
        }

        // ---- launchers ---------------------------------------------------------------------------------

        private const float TubeR = 0.062f, TubeLen = 0.50f, TubePitch = 2f * TubeR + 0.03f;

        internal static Vector3 FixedSize(int tubes) => Extent(BuildFixed());

        /// <summary>A long box with two tubes side by side, their covered muzzles flush in its front plate. Seen from
        /// the front the box is a flat-topped lozenge: the left side comes to a sharp edge, the right to a duller one.
        /// An armoured housing: no brackets, straps or connectors. loaded: bit 0 the left tube, bit 1 the right; a loaded
        /// tube shows its round's conical nose (red, or tank paint when painted).</summary>
        internal static Mesh BuildFixed(int loaded = 3, bool painted = false)
        {
            var m = new Mesh();
            const float H = 2f * TubeR + 0.03f, hy = H * 0.5f, fx = 0.147f, sharp = 0.25f, dull = 0.182f, hz = 0.31f, by = 0.008f;
            // On the sharp side the outline curves round the outer charge, concentric with it, and runs straight on to the point.
            float vx = sharp - hy / MathF.Tan(MathF.Asin(hy / (sharp - TubePitch * 0.5f)));
            Vector2[] Outline(float g) => new[]
            {
                new Vector2(-vx - g * 0.4f, by - g), new Vector2(fx + g * 0.3f, by - g), new Vector2(dull + g, by + hy),
                new Vector2(fx + g * 0.3f, by + H + g), new Vector2(-vx - g * 0.4f, by + H + g), new Vector2(-sharp - g * 1.3f, by + hy),
            };
            // The whole front face stands forward of the tube mouths: each tube and its charge sits in a round well,
            // the face level with the top of the charge's collar, so only the cone rises out of it.
            const float collar = 0.016f, F = hz + collar, bore = 0.17f, Well = TubeR + 0.011f;
            // The housing is one skin: the lozenge outline with its corners rounded, the rim of each end rolled over.
            const float er = 0.002f, lipc = 0.001f; const int RS = 128, CS = 16;
            var rings = new System.Collections.Generic.List<Vector3[]>();
            Vector3[] RingAt(float g, float z) { var o = RoundCorners(Outline(g), 0.006f, CS, new[] { hy + g, 0.006f, 0.006f, 0.006f, hy + g, 0.003f }); var r = new Vector3[o.Count]; for (int i = 0; i < r.Length; i++) r[i] = V(o[i].X, o[i].Y, z); return r; }
            for (int t = 0; t <= 6; t++) { float ph = t / 6f * MathF.PI * 0.5f; rings.Add(RingAt(-er * (1f - MathF.Sin(ph)), -hz + er * (1f - MathF.Cos(ph)))); }
            for (int t = 1; t < 56; t++) rings.Add(RingAt(0f, -hz + er + (F - er - (-hz + er)) * t / 56f));
            for (int t = 0; t <= 6; t++) { float ph = t / 6f * MathF.PI * 0.5f; rings.Add(RingAt(-er * (1f - MathF.Cos(ph)), F - er + er * MathF.Sin(ph))); }
            // The sharp and the dull edge are welded seams: their rounded corners carry the weld texture (no bead geometry).
            Loft(m, K.Body, rings, V(0f, by + hy, 0f), i => { int c = i / (CS + 1), q = i % (CS + 1); return (c == 5 || c == 2) && q < CS ? (RadiatorModel.WeldW * q / CS, RadiatorModel.WeldW * (q + 1) / CS) : ((float, float)?)null; }, K.Yellow);
            // The rear: flush and plain.
            {
                var r0 = rings[0]; var c0 = V(0f, by + hy, -hz);
                for (int i = 0; i < r0.Length; i++) m.Tri(c0, r0[i], r0[(i + 1) % r0.Length], -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ);
            }
            var cl = new Vector2(-TubePitch * 0.5f, by + hy); var cr = new Vector2(TubePitch * 0.5f, by + hy);
            {
                var fr = rings[^1]; int per = CS + 1;
                float yb = fr[per].Y, yt = fr[4 * per].Y;
                var left = new System.Collections.Generic.List<Vector2> { new(0f, yt) };
                foreach (int c in new[] { 4, 5, 0 }) for (int k = 0; k < per; k++) left.Add(new Vector2(fr[c * per + k].X, fr[c * per + k].Y));
                left.Add(new Vector2(0f, yb));
                var right = new System.Collections.Generic.List<Vector2> { new(0f, yb) };
                foreach (int c in new[] { 1, 2, 3 }) for (int k = 0; k < per; k++) right.Add(new Vector2(fr[c * per + k].X, fr[c * per + k].Y));
                right.Add(new Vector2(0f, yt));
                Holed(m, K.Body, left.ToArray(), cl, Well + lipc, F, Vector3.UnitZ, RS);
                Holed(m, K.Body, right.ToArray(), cr, Well + lipc, F, Vector3.UnitZ, RS);
            }
            // The wells and the bores: a dark tube wall, a painted end deep inside.
            int tube = 0;
            foreach (var c2 in new[] { cl, cr })
            {
                var c = V(c2.X, c2.Y, hz);
                var top = c; var end = c - Vector3.UnitZ * bore;
                TurboModel.Cyl(m, K.Body, c + Vector3.UnitZ * (collar - lipc), c + Vector3.UnitZ * collar, Well, Well + lipc, true, RS);   // the lip, eased
                TurboModel.Cyl(m, K.Body, c, c + Vector3.UnitZ * (collar - lipc), Well, Well, true, RS);
                TurboModel.Ring(m, K.Body, c, Vector3.UnitZ, TubeR, Well, RS);
                TurboModel.Cyl(m, K.Dark, end, top, TubeR, TubeR, true, RS);
                TurboModel.Ring(m, K.Body, end, Vector3.UnitZ, 0f, TubeR, RS);
                Hex(m, end, Vector3.UnitZ, 0.012f);
                // The loaded round caps the mouth. A spent tube's round is folded away into the
                // bore's end, so every state has the same vertices and the baked maps are reused.
                int v0 = m.P.Count, rs = painted ? K.Body : K.RedPaint;
                // It sits on the tube mouth in its well: a wide collar level with the face, and straight from the collar's edge
                // a low cone up to a point (no step, no pocket, no second angle).
                float brim = TubeR + 0.009f;
                Vector3 sh = top + Vector3.UnitZ * collar, tip = sh + Vector3.UnitZ * 0.045f;
                TurboModel.Cyl(m, rs, top, sh, brim, brim, false, RS);
                for (int k = 0; k < 6; k++)       // one cone from the collar's own edge, one angle, up to a point
                    TurboModel.Cyl(m, rs, Vector3.Lerp(sh, tip, k / 6f), Vector3.Lerp(sh, tip, (k + 1) / 6f), brim + (0.0004f - brim) * k / 6f, brim + (0.0004f - brim) * (k + 1) / 6f, false, RS);
                if ((loaded & (1 << tube)) == 0) for (int k = v0; k < m.P.Count; k++) m.P[k] = end;
                tube++;
            }
            // Scaled as a whole so a charge is 107 mm across.
            float sc = 0.107f / (2f * (TubeR + 0.009f));
            for (int i = 0; i < m.P.Count; i++) { m.P[i] *= sc; m.UV[i] *= sc; }
            return FcsModel.Centred(m);
        }

        internal static Vector3 TurretSize() => Extent(BuildTurret());

        /// <summary>Iron Fist type: a notched base ring, a turning body, two closed tubes raised steeply between two side shields.</summary>
        internal static Mesh BuildTurret() => BuildTurret(0f);

        /// <summary>The same with the head turned yawDeg about the vertical (0 = along +z, positive towards +x). Every yaw
        /// has the same vertices in the same order, so the maps baked at 0 are reused.</summary>
        internal static Mesh BuildTurret(float yawDeg)
        {
            const int N = 72;
            Vector3 Y = Vector3.UnitY, Z = Vector3.UnitZ;
            var m = new Mesh();
            // Fixed part: a turned base with a foot flange. The mounting bolts sit on the flange, wholly inside its edge,
            // each on a washer. A fillet runs from the flange up into the wall; the wall has a groove and a rounded top.
            {
                var bp = new System.Collections.Generic.List<(float z, float r)> { (0f, 0f), (0f, 0.1565f), (0.0015f, 0.158f), (0.0105f, 0.158f), (0.012f, 0.1565f) };
                for (int t = 0; t <= 6; t++) { float ph = t / 6f * MathF.PI * 0.5f; bp.Add((0.017f - 0.005f * MathF.Cos(ph), 0.137f - 0.005f * MathF.Sin(ph))); }
                bp.Add((0.030f, 0.132f)); bp.Add((0.030f, 0.1295f)); bp.Add((0.033f, 0.1295f)); bp.Add((0.033f, 0.132f));
                for (int t = 0; t <= 6; t++) { float ph = t / 6f * MathF.PI * 0.5f; bp.Add((0.046f + 0.004f * MathF.Sin(ph), 0.128f + 0.004f * MathF.Cos(ph))); }
                bp.Add((0.05f, 0f));
                Turned(m, K.Body, Vector3.Zero, Y, N, bp.ToArray());
            }
            for (int k = 0; k < 16; k++)
            {
                var blk = new Mesh();
                Turned(blk, K.Steel, V(0f, 0.012f, 0.1465f), Y, 20, (0f, 0f), (0f, 0.0082f), (0.0009f, 0.0086f), (0.0014f, 0.0086f), (0.0014f, 0f));
                Hex(blk, V(0f, 0.0134f, 0.1465f), Y, 0.0056f);
                K.AppendTurned(m, blk, Matrix4x4.CreateRotationY((k + 0.5f) * MathF.PI / 8f), Vector3.Zero);
            }
            // A capped connector on the base (no cable).
            Turned(m, K.Steel, V(-0.130f, 0.032f, 0f), -Vector3.UnitX, 24, (0f, 0f), (0f, 0.011f), (0.014f, 0.011f), (0.014f, 0f));
            Turned(m, K.Dark, V(-0.144f, 0.032f, 0f), -Vector3.UnitX, 24, (0f, 0f), (0f, 0.013f), (0.010f, 0.013f), (0.012f, 0.011f), (0.012f, 0f));
            // Turning body: a bearing gap, a drum with rolled edges and a seam, the cradle between the shields.
            var h = new Mesh();
            Turned(h, K.Dark, V(0, 0.05f, 0), Y, N, (0f, 0f), (0f, 0.118f), (0.008f, 0.118f), (0.008f, 0f));
            Turned(h, K.Body, V(0, 0.058f, 0), Y, N, (0f, 0f), (0f, 0.120f), (0.002f, 0.1235f), (0.005f, 0.125f), (0.027f, 0.125f), (0.027f, 0.1225f), (0.030f, 0.1225f),
                (0.030f, 0.125f), (0.054f, 0.125f), (0.059f, 0.1225f), (0.062f, 0.117f), (0.062f, 0f));
            K.PrismX(h, K.Body, new[] { new Vector2(-0.075f, 0.12f), new Vector2(0.075f, 0.12f), new Vector2(0.075f, 0.155f), new Vector2(0.06f, 0.17f), new Vector2(-0.06f, 0.17f), new Vector2(-0.075f, 0.155f) }, -0.06f, 0.06f);
            // Side shields: each one moulded piece almost as thick as a tube, leaning forward. Its outline has rounded
            // corners, its outer edge is rolled over in a fillet, and its screws sit in counterbores in the face.
            Vector2[] raw = { new(-0.135f, 0.075f), new(0.10f, 0.075f), new(0.165f, 0.20f), new(0.115f, 0.43f), new(-0.02f, 0.45f), new(-0.15f, 0.27f) };
            var plate = RoundCorners(raw, 0.028f, 10);
            var pc = Vector2.Zero;
            foreach (var p in plate) pc += p / plate.Count;
            // The edge profile across the shield's thickness: a small chamfer on the inner edge, a quarter-round on the outer.
            var rollL = new System.Collections.Generic.List<(float k, float x)> { (0.975f, 0.06f), (1f, 0.0665f) };
            for (int t = 0; t <= 8; t++)
            {
                float ph = t / 8f * MathF.PI * 0.5f;
                rollL.Add((1f - 0.06f * (1f - MathF.Cos(ph)), 0.120f + 0.017f * MathF.Sin(ph)));
            }
            var roll = rollL.ToArray();
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 At(Vector2 p, float k, float x) { var q = pc + (p - pc) * k; return new Vector3(s * x, q.Y, q.X); }
                h.Current = K.Body;
                int n = plate.Count;
                // One closed skin, no hidden faces: inner face, wall, the rolled edge, outer face.
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = plate[i], q = plate[(i + 1) % n], ed = q - p, o2 = new(ed.Y, -ed.X);
                    if (Vector2.Dot(o2, p - pc) < 0f) o2 = -o2;
                    var side = Vector3.Normalize(new Vector3(0f, o2.Y, o2.X));
                    h.Tri(At(pc, 0f, roll[0].x), At(p, roll[0].k, roll[0].x), At(q, roll[0].k, roll[0].x), -Vector3.UnitX * s, -Vector3.UnitX * s, -Vector3.UnitX * s, -Vector3.UnitX * s);
                    for (int j = 0; j + 1 < roll.Length; j++)
                    {
                        Vector3 a0 = At(p, roll[j].k, roll[j].x), b0 = At(q, roll[j].k, roll[j].x), a1 = At(p, roll[j + 1].k, roll[j + 1].x), b1 = At(q, roll[j + 1].k, roll[j + 1].x);
                        var o = Vector3.Cross(b0 - a0, a1 - a0);
                        o = o.LengthSquared() > 1e-16f ? Vector3.Normalize(o) : side;
                        if (Vector3.Dot(o, side + Vector3.UnitX * s) < 0f) o = -o;
                        h.Flat(a0, b0, b1, a1, o);
                    }
                    float xo = roll[^1].x;
                    h.Tri(At(pc, 0f, xo), At(p, 0.58f, xo), At(q, 0.58f, xo), Vector3.UnitX * s, Vector3.UnitX * s, Vector3.UnitX * s, Vector3.UnitX * s);   // the middle of the outer face
                }
                // The rest of the outer face is a band of cells, one round each screw, with the counterbore cut through it.
                // Built flat (u along -s*z, v = y, depth along the face normal), then stood up on the shield.
                {
                    var f = new Mesh();
                    Vector2 U(Vector2 p, float k) { var q = pc + (p - pc) * k; return new Vector2(-s * q.X, q.Y); }
                    Vector2 c0 = U(pc, 0f);
                    float Ang(Vector2 p) => MathF.Atan2(p.Y - c0.Y, p.X - c0.X);
                    var outer = new System.Collections.Generic.List<Vector2>(); var inner = new System.Collections.Generic.List<Vector2>();
                    foreach (var p in plate) { outer.Add(U(p, roll[^1].k)); inner.Add(U(p, 0.58f)); }
                    Vector2 HitOn(System.Collections.Generic.List<Vector2> poly, float a)
                    {
                        var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                        float best = float.MaxValue;
                        for (int i = 0; i < poly.Count; i++)
                        {
                            var p = poly[i]; var ed = poly[(i + 1) % poly.Count] - p;
                            float den = d.X * ed.Y - d.Y * ed.X;
                            if (MathF.Abs(den) < 1e-9f) continue;
                            var w = p - c0;
                            float t = (w.X * ed.Y - w.Y * ed.X) / den, u = (w.X * d.Y - w.Y * d.X) / den;
                            if (t > 0f && u >= -1e-4f && u <= 1.0001f && t < best) best = t;
                        }
                        return c0 + d * best;
                    }
                    float Rel(float a, float lo) { float r = (a - lo) % (2f * MathF.PI); return r < 0f ? r + 2f * MathF.PI : r; }
                    var screws = new System.Collections.Generic.List<Vector2>();
                    for (int i = 0; i < raw.Length; i++)
                        for (int k = 0; k < 2; k++) screws.Add(Vector2.Lerp(U(raw[i], 0.76f), U(raw[(i + 1) % raw.Length], 0.76f), (k + 0.5f) / 2f));
                    screws.Sort((p, q) => Ang(p).CompareTo(Ang(q)));
                    const float bore = 0.0072f, deep = 0.006f;
                    for (int j = 0; j < screws.Count; j++)
                    {
                        float aj = Ang(screws[j]), ap = Ang(screws[(j + screws.Count - 1) % screws.Count]), an = Ang(screws[(j + 1) % screws.Count]);
                        float lo = aj - Rel(aj, ap) * 0.5f, hi = aj + Rel(an, aj) * 0.5f, span = hi - lo;
                        var cell = new System.Collections.Generic.List<Vector2> { HitOn(outer, lo) };
                        var mid = new System.Collections.Generic.List<(float r, Vector2 p)>();
                        foreach (var p in outer) { float r = Rel(Ang(p), lo); if (r > 1e-4f && r < span - 1e-4f) mid.Add((r, p)); }
                        mid.Sort((x, y) => x.r.CompareTo(y.r));
                        foreach (var (_, p) in mid) cell.Add(p);
                        cell.Add(HitOn(outer, hi)); cell.Add(HitOn(inner, hi));
                        mid.Clear();
                        foreach (var p in inner) { float r = Rel(Ang(p), lo); if (r > 1e-4f && r < span - 1e-4f) mid.Add((r, p)); }
                        mid.Sort((x, y) => y.r.CompareTo(x.r));
                        foreach (var (_, p) in mid) cell.Add(p);
                        cell.Add(HitOn(inner, lo));
                        Holed(f, K.Body, cell.ToArray(), screws[j], bore, 0f, Vector3.UnitZ, 32);
                        // The counterbore, and in it a cap screw with a socket: its head sits below the face.
                        var sc0 = new Vector3(screws[j].X, screws[j].Y, 0f);
                        TurboModel.Cyl(f, K.Body, sc0 - Vector3.UnitZ * deep, sc0, bore, bore, true, 32);
                        TurboModel.Ring(f, K.Dark, sc0 - Vector3.UnitZ * deep, Vector3.UnitZ, 0f, bore, 20);
                        Turned(f, K.Steel, sc0 - Vector3.UnitZ * deep, Vector3.UnitZ, 16, (0f, 0.0056f), (0.0036f, 0.0056f), (0.0042f, 0.005f), (0.0042f, 0.0028f));
                        TurboModel.Ring(f, K.Dark, sc0 - Vector3.UnitZ * (deep - 0.0042f), Vector3.UnitZ, 0f, 0.0028f, 6);
                    }
                    K.AppendTurned(h, f, Matrix4x4.CreateRotationY(s * MathF.PI * 0.5f), new Vector3(s * roll[^1].x, 0f, 0f));
                }
                // Lifting boss on the top edge.
                Turned(h, K.Body, V(s * 0.095f, 0.438f, 0.03f), Y, 20, (0f, 0f), (0f, 0.015f), (0.011f, 0.015f), (0.0135f, 0.0125f), (0.0135f, 0.0075f), (0.006f, 0.0075f), (0.006f, 0f));
                TurboModel.Ring(h, K.Dark, V(s * 0.095f, 0.4442f, 0.03f), Y, 0f, 0.0075f, 20);
            }
            // Firing wires: one from the back of each tube down through a gland into a junction box on the back of the cradle.
            K.PrismX(h, K.Body, new[] { new Vector2(-0.097f, 0.118f), new Vector2(-0.075f, 0.118f), new Vector2(-0.075f, 0.162f), new Vector2(-0.093f, 0.162f), new Vector2(-0.097f, 0.158f) }, -0.032f, 0.032f);
            foreach (float sx in new[] { -1f, 1f })
                foreach (float y in new[] { 0.126f, 0.154f })
                    Hex(h, V(sx * 0.025f, y, -0.097f), -Z, 0.003f);
            foreach (var (from, x) in new[] { (new Vector3(0f, 0.3355f, -0.0784f), -0.014f), (new Vector3(0f, 0.2455f, -0.0264f), 0.014f) })
            {
                var back = new Vector3(0f, -0.5f, -0.866f);
                Turned(h, K.Steel, V(x, 0.162f, -0.086f), Y, 12, (0f, 0f), (0f, 0.0075f), (0.004f, 0.0075f), (0.004f, 0.0055f), (0.009f, 0.0055f), (0.009f, 0f));
                h.Current = K.Rubber;
                B.Sweep(h, B.Rounded(new System.Collections.Generic.List<Vector3> { from, from + back * 0.03f, new Vector3(x, 0.205f, -0.105f), new Vector3(x, 0.171f, -0.086f) }), 0.0035f, 10);
            }
            // The two tubes, stacked one above the other between the shields: plain and closed, turned from one profile
            // each (rear cap, clamp band, a cone where it thickens, a rimmed muzzle cap). The lower tube is a little
            // shorter. A chamfered clamp block carries both on the elevation axis.
            var e = new Mesh();
            Turned(e, K.Steel, V(-0.06f, 0, 0), Vector3.UnitX, 32, (0f, 0f), (0f, 0.03f), (0.12f, 0.03f), (0.12f, 0f));
            K.PrismX(e, K.Body, new[] { new Vector2(-0.04f, -0.097f), new Vector2(0.04f, -0.097f), new Vector2(0.05f, -0.087f), new Vector2(0.05f, 0.087f),
                                        new Vector2(0.04f, 0.097f), new Vector2(-0.04f, 0.097f), new Vector2(-0.05f, 0.087f), new Vector2(-0.05f, -0.087f) }, -0.055f, 0.055f);
            foreach (float s in new[] { -1f, 1f })
            {
                float z1 = s > 0 ? 0.29f : 0.24f;
                Turned(e, K.Body, V(0, s * 0.052f, 0), Z, N,
                    (-0.049f, 0f), (-0.049f, 0.030f), (-0.045f, 0.034f), (-0.045f, 0.038f), (-0.043f, 0.04f), (0.058f, 0.04f), (0.058f, 0.042f), (0.06f, 0.0435f),
                    (0.074f, 0.0435f), (0.076f, 0.042f), (0.076f, 0.04f), (0.095f, 0.04f), (0.112f, 0.048f), (z1 - 0.018f, 0.048f), (z1 - 0.018f, 0.0462f),
                    (z1 - 0.015f, 0.0462f), (z1 - 0.015f, 0.0485f), (z1 - 0.013f, 0.0505f), (z1 - 0.005f, 0.0505f), (z1 - 0.002f, 0.049f), (z1, 0.045f), (z1, 0f));
            }
            K.AppendTurned(h, e, Matrix4x4.CreateRotationX(-30f * MathF.PI / 180f), new Vector3(0f, 0.275f, -0.01f));
            // The head turns on the base; the base stays (so the model is not re-centred).
            K.AppendTurned(m, h, Matrix4x4.CreateRotationY(yawDeg * MathF.PI / 180f), Vector3.Zero);
            // Scaled as a whole so a tube is 100 mm across.
            float sc = 0.100f / (2f * 0.048f);
            for (int i = 0; i < m.P.Count; i++) { m.P[i] *= sc; m.UV[i] *= sc; }
            return m;
        }

        /// <summary>A turned part: the profile (distance along the axis, radius) swept round the axis from origin o.
        /// Steps at one distance become flat rings; a profile that starts and ends at radius 0 is closed.</summary>
        private static void Turned(Mesh m, int sub, Vector3 o, Vector3 ax, int segs, params (float z, float r)[] prof)
        {
            for (int i = 0; i + 1 < prof.Length; i++)
            {
                var (z0, r0) = prof[i]; var (z1, r1) = prof[i + 1];
                if (MathF.Abs(z1 - z0) < 1e-6f)
                {
                    if (MathF.Abs(r1 - r0) > 1e-6f) TurboModel.Ring(m, sub, o + ax * z0, r1 > r0 ? -ax : ax, MathF.Min(r0, r1), MathF.Max(r0, r1), segs);
                }
                else TurboModel.Cyl(m, sub, o + ax * z0, o + ax * z1, r0, r1, false, segs);
            }
        }

        /// <summary>The polygon with every corner replaced by an arc of radius r (steps segments each).</summary>
        private static System.Collections.Generic.List<Vector2> RoundCorners(Vector2[] poly, float r0, int steps, float[] radii = null)
        {
            var res = new System.Collections.Generic.List<Vector2>();
            int n = poly.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 v = poly[i], d1 = Vector2.Normalize(poly[(i + n - 1) % n] - v), d2 = Vector2.Normalize(poly[(i + 1) % n] - v);
                float half = MathF.Acos(Math.Clamp(Vector2.Dot(d1, d2), -1f, 1f)) * 0.5f;
                float r = radii != null ? radii[i] : r0; float t = r / MathF.Tan(half);
                Vector2 c = v + Vector2.Normalize(d1 + d2) * (r / MathF.Sin(half)), p0 = v + d1 * t, p1 = v + d2 * t;
                float a0 = MathF.Atan2(p0.Y - c.Y, p0.X - c.X), a1 = MathF.Atan2(p1.Y - c.Y, p1.X - c.X), da = a1 - a0;
                while (da > MathF.PI) da -= 2f * MathF.PI;
                while (da < -MathF.PI) da += 2f * MathF.PI;
                for (int k = 0; k <= steps; k++)
                {
                    float a = a0 + da * k / steps;
                    res.Add(c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r);
                }
            }
            return res;
        }

        /// <summary>A launch tube along +z from its rear centre: closed at the back, a dark bore with a cover set in the muzzle.</summary>
        private static void Tube(Mesh m, Vector3 rear, float len, float r, params float[] bands)
        {
            Vector3 Z = Vector3.UnitZ, front = rear + Z * len;
            float wall = 0.007f, set = 0.03f;
            TurboModel.Cyl(m, K.Body, rear, front, r, r, false, Segs);
            TurboModel.Ring(m, K.Body, rear, -Z, 0f, r, Segs);
            TurboModel.Ring(m, K.Body, front, Z, r - wall, r, Segs);
            TurboModel.Cyl(m, K.Dark, front - Z * set, front, r - wall, r - wall, true, Segs);
            TurboModel.Ring(m, K.Black, front - Z * set, Z, 0f, r - wall, Segs);
            // Reinforcing bands.
            foreach (float t in bands.Length > 0 ? bands : new[] { 0.12f, 0.88f })
            {
                Vector3 c = rear + Z * (len * t);
                TurboModel.Cyl(m, K.Body, c - Z * 0.012f, c + Z * 0.012f, r + 0.004f, r + 0.004f, false, Segs);
                TurboModel.Ring(m, K.Body, c - Z * 0.012f, -Z, r, r + 0.004f, Segs);
                TurboModel.Ring(m, K.Body, c + Z * 0.012f, Z, r, r + 0.004f, Segs);
            }
        }

        /// <summary>The side walls of a prism: the convex polygon poly (x-y) from z0 to z1, no end caps.</summary>
        private static void Sides(Mesh m, int sub, Vector2[] poly, float z0, float z1)
        {
            m.Current = sub;
            int n = poly.Length;
            var c = Vector2.Zero;
            foreach (var p in poly) c += p / n;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                var e = b - a; var o = new Vector2(e.Y, -e.X);
                if (Vector2.Dot(o, a - c) < 0f) o = -o;
                m.Flat(V(a.X, a.Y, z0), V(b.X, b.Y, z0), V(b.X, b.Y, z1), V(a.X, a.Y, z1), Vector3.Normalize(new Vector3(o.X, o.Y, 0f)));
            }
        }

        /// <summary>A flat face at depth z facing n: the convex polygon cell with a round hole (centre c, radius r) in it.</summary>
        private static void Holed(Mesh m, int sub, Vector2[] cell, Vector2 c, float r, float z, Vector3 n, int segs = 48)
        {
            m.Current = sub;
            var ang = new System.Collections.Generic.List<float>();
            for (int i = 0; i < segs; i++) ang.Add(-MathF.PI + i * 2f * MathF.PI / segs);
            foreach (var p in cell) ang.Add(MathF.Atan2(p.Y - c.Y, p.X - c.X));
            ang.Sort();
            Vector2 Hit(float a)
            {
                var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
                float best = float.MaxValue;
                for (int i = 0; i < cell.Length; i++)
                {
                    var p = cell[i]; var e = cell[(i + 1) % cell.Length] - p;
                    float den = d.X * e.Y - d.Y * e.X;
                    if (MathF.Abs(den) < 1e-9f) continue;
                    var w = p - c;
                    float t = (w.X * e.Y - w.Y * e.X) / den, u = (w.X * d.Y - w.Y * d.X) / den;
                    if (t > 0f && u >= -1e-4f && u <= 1.0001f && t < best) best = t;
                }
                return c + d * best;
            }
            for (int i = 0; i < ang.Count; i++)
            {
                float a0 = ang[i], a1 = i + 1 < ang.Count ? ang[i + 1] : ang[0] + 2f * MathF.PI;
                if (a1 - a0 < 1e-5f) continue;
                Vector2 i0 = c + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * r, i1 = c + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * r, o0 = Hit(a0), o1 = Hit(a1);
                m.Flat(V(i0.X, i0.Y, z), V(o0.X, o0.Y, z), V(o1.X, o1.Y, z), V(i1.X, i1.Y, z), n);
            }
        }

        /// <summary>A hex bolt head on a face (normal n).</summary>
        private static void Hex(Mesh m, Vector3 at, Vector3 n, float r)
        {
            m.Current = K.Steel;
            B.Tube(m, at, at + n * (r * 0.75f), r, 6);
        }

        /// <summary>A smooth skin through closed rings of equal point count (ring to ring, point to point), normals
        /// averaged from the neighbours and turned away from the point inside.</summary>
        private static void Loft(Mesh m, int sub, System.Collections.Generic.List<Vector3[]> rings, Vector3 inside, Func<int, (float v0, float v1)?> strip = null, int stripSub = 0)
        {
            m.Current = sub;
            int R = rings.Count, n = rings[0].Length;
            var N = new Vector3[R][];
            for (int j = 0; j < R; j++)
            {
                N[j] = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    var di = rings[j][(i + 1) % n] - rings[j][(i + n - 1) % n];
                    var dj = rings[Math.Min(j + 1, R - 1)][i] - rings[Math.Max(j - 1, 0)][i];
                    var c = Vector3.Cross(di, dj);
                    var o = rings[j][i] - inside;
                    c = c.LengthSquared() > 1e-20f ? Vector3.Normalize(c) : Vector3.Normalize(o);
                    N[j][i] = Vector3.Dot(c, o) < 0f ? -c : c;
                }
            }
            for (int j = 0; j + 1 < R; j++)
                for (int i = 0; i < n; i++)
                {
                    int k = (i + 1) % n;
                    var o = Vector3.Normalize(N[j][i] + N[j][k] + N[j + 1][k] + N[j + 1][i]);
                    var sv = strip?.Invoke(i);
                    if (sv is { } s2)
                    {
                        // A welded seam: mapped as a weld strip, u along the rings, v across.
                        const float wk = RadiatorModel.WeldScale;
                        float u0 = Vector3.Distance(rings[0][i], rings[j][i]), u1 = Vector3.Distance(rings[0][i], rings[j + 1][i]);
                        m.Current = stripSub;
                        m.Quad(rings[j][i], rings[j][k], rings[j + 1][k], rings[j + 1][i], N[j][i], N[j][k], N[j + 1][k], N[j + 1][i], o,
                            new[] { new Vector2(u0, s2.v0) * wk, new Vector2(u0, s2.v1) * wk, new Vector2(u1, s2.v1) * wk, new Vector2(u1, s2.v0) * wk });
                        m.Current = sub;
                        continue;
                    }
                    m.Quad(rings[j][i], rings[j][k], rings[j + 1][k], rings[j + 1][i], N[j][i], N[j][k], N[j + 1][k], N[j + 1][i], o);
                }
        }

        /// <summary>A painted weld bead from a to b: a rippled round bead.</summary>
        private static void Weld(Mesh m, Vector3 a, Vector3 b, float r = 0.0026f, float pitch = 0.006f, int sides = 8)
        {
            m.Current = K.Body;
            int steps = Math.Max(2, (int)(Vector3.Distance(a, b) / pitch));
            for (int i = 0; i < steps; i++)
            {
                var p0 = Vector3.Lerp(a, b, i / (float)steps); var p1 = Vector3.Lerp(a, b, (i + 1) / (float)steps);
                B.Tube(m, p0, p1, i % 2 == 0 ? r * 0.8f : r * 1.15f, sides, i % 2 == 0 ? r * 1.15f : r * 0.8f);
            }
        }

        /// <summary>A raised bar on a +z face from (x0, y0) to (x1, y1), w wide, between depths z0 and z1.</summary>
        private static void F2(Mesh m, float x0, float y0, float x1, float y1, float w, float z0, float z1)
            => FcsModel.Bar(m, new Vector2(x0, y0), new Vector2(x1, y1), w, z0, z1);

        /// <summary>A prism: the convex polygon poly swept by ext.</summary>
        private static void Prism(Mesh m, int sub, Vector3[] poly, Vector3 ext)
        {
            m.Current = sub;
            int n = poly.Length;
            var c = Vector3.Zero;
            foreach (var p in poly) c += p / n;
            var up = Vector3.Normalize(ext);
            for (int i = 0; i < n; i++)
            {
                Vector3 a = poly[i], b = poly[(i + 1) % n];
                var o = Vector3.Normalize(Vector3.Cross(b - a, ext));
                if (Vector3.Dot(o, a - c) < 0f) o = -o;
                m.Flat(a, b, b + ext, a + ext, o);
                m.Tri(c + ext, a + ext, b + ext, up, up, up, up);
                m.Tri(c, a, b, -up, -up, -up, -up);
            }
        }

        private static Vector3 Extent(Mesh m)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            return hi - lo;
        }

        /// <summary>A closed cylinder from a to b.</summary>
        private static void Solid(Mesh m, int sub, Vector3 a, Vector3 b, float r)
        {
            var n = Vector3.Normalize(b - a);
            TurboModel.Cyl(m, sub, a, b, r, r, false, Segs);
            TurboModel.Ring(m, sub, a, -n, 0f, r, Segs);
            TurboModel.Ring(m, sub, b, n, 0f, r, Segs);
        }
    }
}
