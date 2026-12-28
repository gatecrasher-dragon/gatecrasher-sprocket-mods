using System;
using System.Collections.Generic;
using System.Numerics;
using Mesh = ModuleOverhaul.Models.StereoModel.Mesh;
using B = ModuleOverhaul.Models.BatteryModel;
using F = ModuleOverhaul.Models.FcsModel;

namespace ModuleOverhaul.Models
{
    /// <summary>
    /// The radiator: an all-aluminium fabricated radiator, core upright facing ±z, y up, standing on y = 0. Two shapes,
    /// both scalable in the designer:
    ///  - Square: downflow. Tanks along the top and bottom, mounting channels up the sides.
    ///  - Rectangle: crossflow. Tanks up the two sides with pressed bands, rails along the top and bottom of the core.
    /// No hose necks, filler or drain cock: round fittings would stretch as the player scales the radiator.
    /// The core faces are single corrugated sheets (tubes standing proud of the fins). Tanks are boxes with chamfered
    /// long edges. Welds are geometry only as bevels: a 45 degree bevel round each tank end plate, a fillet along each
    /// tank to header seam. The bevels carry the weld finish, whose ripples, crown and etched
    /// edges are shaded by its pattern (Bake.WeldPattern) along their uv: u along the weld, v across it (0 to WeldW).
    /// Sub 0 bright aluminium, 1 core, 2 weld, 3 brass, 4 rubber, 5 polished, 6 dark (holes).
    /// </summary>
    internal static class RadiatorModel
    {
        internal enum Variant { Square, Rectangle }

        internal const int Alu = 0, Core = 1, Weld = 2, Brass = 3, Rubber = 4, Polished = 5, Hole = 6;

        /// <summary>A weld's width across, in its uv (metres).</summary>
        internal const float WeldW = 0.007f;

        /// <summary>Texture weighting: weld strips get WeldScale times the texels of plain metal, the core sheets CoreScale times.</summary>
        internal const float WeldScale = 3f, CoreScale = 0.6f;

        private const float Bev = 0.005f;     // weld bevel / fillet leg

        internal static Mesh Build(Variant v)
        {
            var m = new Mesh();
            if (v == Variant.Square) Square(m); else Rectangle(m);
            return F.Centred(m);
        }

        private static readonly Dictionary<Variant, Vector3> bounds = new();

        /// <summary>The built model's size (cached).</summary>
        internal static Vector3 ModelSize(Variant v)
        {
            lock (bounds)
            {
                if (bounds.TryGetValue(v, out var s)) return s;
                var m = Build(v);
                Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                return bounds[v] = hi - lo;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Square: downflow
        // ------------------------------------------------------------------------------------------------

        private static void Square(Mesh m)
        {
            const float cx = 0.215f, cy0 = 0.066f, cy1 = 0.43f, cz = 0.024f;      // core
            const float tx = 0.226f, tz = 0.036f, ht = 0.006f, hz = tz + 0.006f;    // tanks, header plates
            const float by0 = 0f, by1 = 0.06f, ty0 = cy1 + ht, ty1 = ty0 + 0.085f;   // bottom and top tank

            CoreSheets(m, -cx, cx, cy0, cy1, cz, vertical: true);

            // Header plates between core and tanks, standing a little proud of the tanks all round.
            m.Current = Alu;
            Box(m, P(-tx - 0.006f, by1, -hz), P(tx + 0.006f, cy0, hz));
            Box(m, P(-tx - 0.006f, cy1, -hz), P(tx + 0.006f, ty0, hz));

            // Bottom tank: chamfered along its lower edges. Top tank: along its upper edges. Bevelled, welded end plates.
            var bottom = Chamfered(-tz, tz, by0, by1, 0.012f, 0f, 0.012f, 0f);   // (z, y), chamfers: lower -z, upper -z, lower +z, upper +z
            var top = Chamfered(-tz, tz, ty0, ty1, 0f, 0.012f, 0f, 0.012f);
            Tank(m, bottom, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, -tx, tx);
            Tank(m, top, Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, -tx, tx);

            // Fillets along the tank to header seams, front and back.
            foreach (float s in new[] { -1f, 1f })
            {
                var n = s * Vector3.UnitZ;
                Fillet(m, P(-tx, by1, s * tz), P(tx, by1, s * tz), n, -Vector3.UnitY);
                Fillet(m, P(-tx, ty0, s * tz), P(tx, ty0, s * tz), n, Vector3.UnitY);
            }

            // Side mounting channels: web outboard, flanges front and back, two slotted tabs each side.
            foreach (float s in new[] { -1f, 1f })
            {
                m.Current = Alu;
                float x0 = s * cx, x1 = s * (tx + 0.016f);
                Box(m, P(Math.Min(x0, x1), cy0 - 0.004f, -cz - 0.004f), P(Math.Max(x0, x1), cy1 + 0.004f, -cz));
                Box(m, P(Math.Min(x0, x1), cy0 - 0.004f, cz), P(Math.Max(x0, x1), cy1 + 0.004f, cz + 0.004f));
                Box(m, P(Math.Min(x1, x1 - s * 0.004f), cy0 - 0.004f, -cz - 0.004f), P(Math.Max(x1, x1 - s * 0.004f), cy1 + 0.004f, cz + 0.004f));
                foreach (float y in new[] { cy0 + 0.07f, cy1 - 0.07f })
                {
                    float tx0 = x1, tx1 = x1 + s * 0.03f;
                    m.Current = Alu;
                    Box(m, P(Math.Min(tx0, tx1), y - 0.022f, -0.0015f), P(Math.Max(tx0, tx1), y + 0.022f, 0.0015f));
                    Slot(m, P(x1 + s * 0.018f, y, 0f), 0.004f, 0.009f);
                }
                foreach (float y in new[] { cy0 + 0.02f, (cy0 + cy1) * 0.5f, cy1 - 0.02f })
                    foreach (float z in new[] { -cz - 0.004f, cz + 0.004f })
                        Rivet(m, P(s * (cx + 0.006f), y, z), z < 0 ? -Vector3.UnitZ : Vector3.UnitZ);
            }

            // No necks, filler or drain cock: round fittings would stretch as the part is scaled.
        }

        // ------------------------------------------------------------------------------------------------
        // Rectangle: crossflow
        // ------------------------------------------------------------------------------------------------

        private static void Rectangle(Mesh m)
        {
            const float cx = 0.34f, cy0 = 0.03f, cy1 = 0.47f, cz = 0.024f;     // core
            const float ht = 0.006f, tx0 = cx + ht, tx1 = tx0 + 0.066f, tz = 0.036f, hz = tz + 0.006f, ty0 = 0.006f, ty1 = 0.494f;

            CoreSheets(m, -cx, cx, cy0, cy1, cz, vertical: false);

            // Header plates, proud of the tanks all round.
            m.Current = Alu;
            foreach (float s in new[] { -1f, 1f })
                Box(m, P(Math.Min(s * cx, s * tx0), ty0 - 0.006f, -hz), P(Math.Max(s * cx, s * tx0), ty1 + 0.006f, hz));

            // Side tanks, chamfered along their outer edges, with three pressed bands each; bevelled, welded ends.
            foreach (float s in new[] { -1f, 1f })
            {
                var prof = Chamfered(-tz, tz, 0f, tx1 - tx0, 0f, 0.02f, 0f, 0.02f);   // (z, outward)
                var ax = s * Vector3.UnitX;
                var o = s * tx0 * Vector3.UnitX;
                Tank(m, prof, Vector3.UnitY, Vector3.UnitZ, ax, o, ty0, ty1);
                float h = (ty1 - ty0) / 4f;
                for (int k = 1; k <= 3; k++)
                {
                    float y = ty0 + h * k;
                    var band = Chamfered(-tz - 0.003f, tz + 0.003f, 0f, tx1 - tx0 + 0.003f, 0f, 0.021f, 0f, 0.021f);
                    PrismAt(m, Alu, band, Vector3.UnitY, Vector3.UnitZ, ax, o, y - 0.008f, y + 0.008f, caps: true);
                }
                foreach (float z in new[] { -1f, 1f })
                    Fillet(m, P(s * tx0, ty0, z * tz), P(s * tx0, ty1, z * tz), z * Vector3.UnitZ, ax);
            }

            // Rails along the top and bottom of the core, riveted to the headers.
            m.Current = Alu;
            foreach (var (y0, y1) in new[] { (cy0 - 0.018f, cy0), (cy1, cy1 + 0.018f) })
            {
                Box(m, P(-cx, y0, -cz - 0.003f), P(cx, y1, -cz));
                Box(m, P(-cx, y0, cz), P(cx, y1, cz + 0.003f));
                Box(m, P(-cx, y0 < cy0 ? y0 : y1 - 0.003f, -cz - 0.003f), P(cx, y0 < cy0 ? y0 + 0.003f : y1, cz + 0.003f));
                foreach (float x in new[] { -cx + 0.03f, -0.12f, 0.12f, cx - 0.03f })
                    foreach (float z in new[] { -cz - 0.003f, cz + 0.003f })
                        Rivet(m, P(x, (y0 + y1) * 0.5f, z), z < 0 ? -Vector3.UnitZ : Vector3.UnitZ);
            }

            // No necks, filler or drain cock: round fittings would stretch as the part is scaled.
        }

        // ------------------------------------------------------------------------------------------------
        // Pieces
        // ------------------------------------------------------------------------------------------------

        /// <summary>
        /// The core's two faces, each one corrugated sheet: flat tubes standing proud of the fins, vertical for a downflow
        /// radiator, horizontal for a crossflow one. The core's edges are hidden by the headers and channels or rails.
        /// </summary>
        internal static void CoreSheets(Mesh m, float x0, float x1, float y0, float y1, float cz, bool vertical)
        {
            const float pitch = 0.011f, w = 0.0034f, rise = 0.0025f;
            float a0 = vertical ? x0 : y0, a1 = vertical ? x1 : y1, b0 = vertical ? y0 : x0, b1 = vertical ? y1 : x1;
            int n = (int)MathF.Floor((a1 - a0 - pitch) / pitch);
            float start = (a0 + a1) * 0.5f - n * pitch * 0.5f;
            foreach (float s in new[] { -1f, 1f })
            {
                float zg = s * (cz - rise), zt = s * cz;
                // Profile across: (a, z, sub of the segment that ends here).
                var prof = new List<(float a, float z, int sub)> { (a0, zg, Core) };
                for (int i = 0; i <= n; i++)
                {
                    float c = start + i * pitch;
                    prof.Add((c - w * 0.5f, zg, Core));
                    prof.Add((c - w * 0.5f, zt, Alu));
                    prof.Add((c + w * 0.5f, zt, Alu));
                    prof.Add((c + w * 0.5f, zg, Alu));
                }
                prof.Add((a1, zg, Core));
                Vector3 At(float a, float z, float b) => vertical ? P(a, b, z) : P(b, a, z);
                float u = 0f;
                for (int i = 1; i < prof.Count; i++)
                {
                    var (pa, pz, _) = prof[i - 1];
                    var (qa, qz, sub) = prof[i];
                    float len = MathF.Sqrt((qa - pa) * (qa - pa) + (qz - pz) * (qz - pz));
                    if (len < 1e-6f) continue;
                    // Outward normal of this segment, in (a, z), facing away from the core's middle.
                    float na = -(qz - pz) / len * s, nz = (qa - pa) / len * s;
                    var nrm = vertical ? new Vector3(na, 0f, nz) : new Vector3(0f, na, nz);
                    m.Current = sub;
                    Vector2 ua = new Vector2(u, b0) * CoreScale, ub = new Vector2(u + len, b0) * CoreScale, uc = new Vector2(u + len, b1) * CoreScale, ud = new Vector2(u, b1) * CoreScale;
                    m.Tri(At(pa, pz, b0), At(qa, qz, b0), At(qa, qz, b1), nrm, nrm, nrm, nrm, ua, ub, uc);
                    m.Tri(At(pa, pz, b0), At(qa, qz, b1), At(pa, pz, b1), nrm, nrm, nrm, nrm, ua, uc, ud);
                    u += len;
                }
            }
        }

        /// <summary>
        /// A tank: the convex profile poly in (u, w) extruded along axis from t0 to t1, its end plates set in by the weld
        /// bevel, the 45 degree bevel between them carrying the weld.
        /// </summary>
        internal static void Tank(Mesh m, IList<Vector2> poly, Vector3 axis, Vector3 u, Vector3 w, Vector3 o, float t0, float t1)
        {
            PrismAt(m, Alu, poly, axis, u, w, o, t0 + Bev, t1 - Bev, caps: false);
            var inset = Inset(poly, Bev);
            Vector3 At(Vector2 p, float t) => o + u * p.X + w * p.Y + axis * t;
            // End plates.
            m.Current = Alu;
            var c2 = Vector2.Zero;
            foreach (var p in inset) c2 += p / inset.Count;
            for (int i = 0; i < inset.Count; i++)
            {
                var a = inset[i]; var b = inset[(i + 1) % inset.Count];
                m.Tri(At(c2, t1), At(a, t1), At(b, t1), axis, axis, axis, axis);
                m.Tri(At(c2, t0), At(a, t0), At(b, t0), -axis, -axis, -axis, -axis);
            }
            // Bevels: one weld strip round each end, u along the perimeter.
            foreach (var (tIn, tOut, dir) in new[] { (t1 - Bev, t1, axis), (t0 + Bev, t0, -axis) })
            {
                float run = 0f;
                for (int i = 0; i < poly.Count; i++)
                {
                    int j = (i + 1) % poly.Count;
                    Vector3 a = At(poly[i], tIn), b = At(poly[j], tIn), c = At(inset[j], tOut), d = At(inset[i], tOut);
                    var e = poly[j] - poly[i];
                    float len = e.Length();
                    var side = u * (e.Y / len) - w * (e.X / len);
                    var mid = (poly[i] + poly[j]) * 0.5f;
                    var c2p = Vector2.Zero; foreach (var p in poly) c2p += p / poly.Count;
                    if (Vector3.Dot(side, u * (mid - c2p).X + w * (mid - c2p).Y) < 0f) side = -side;
                    var nrm = Vector3.Normalize(side + dir);
                    float len2 = Vector2.Distance(inset[i], inset[j]);
                    m.Current = Weld;
                    Vector2 ua = new Vector2(run, 0f) * WeldScale, ub = new Vector2(run + len, 0f) * WeldScale, uc = new Vector2(run + (len + len2) * 0.5f, WeldW) * WeldScale, ud = new Vector2(run + (len - len2) * 0.5f, WeldW) * WeldScale;
                    m.Tri(a, b, c, nrm, nrm, nrm, nrm, ua, ub, uc);
                    m.Tri(a, c, d, nrm, nrm, nrm, nrm, ua, uc, ud);
                    run += len;
                }
            }
        }

        /// <summary>A 45 degree weld fillet along a concave seam from a to b, between a face (normal n) and a shelf (normal s).</summary>
        internal static void Fillet(Mesh m, Vector3 a, Vector3 b, Vector3 n, Vector3 s)
        {
            // The seam is where the face meets the shelf; the fillet runs from the face (Bev off the shelf) to the shelf (Bev off the face).
            Vector3 onFaceA = a + s * Bev, onShelfA = a + n * Bev;
            Vector3 onFaceB = b + s * Bev, onShelfB = b + n * Bev;
            var nrm = Vector3.Normalize(n + s);
            float len = Vector3.Distance(a, b);
            m.Current = Weld;
            Vector2 ua = Vector2.Zero, ub = new Vector2(len, 0f) * WeldScale, uc = new Vector2(len, WeldW) * WeldScale, ud = new Vector2(0f, WeldW) * WeldScale;
            m.Tri(onFaceA, onFaceB, onShelfB, nrm, nrm, nrm, nrm, ua, ub, uc);
            m.Tri(onFaceA, onShelfB, onShelfA, nrm, nrm, nrm, nrm, ua, uc, ud);
        }

        /// <summary>A slotted mounting hole through a thin tab facing ±z.</summary>
        private static void Slot(Mesh m, Vector3 c, float r, float len)
        {
            m.Current = Hole;
            foreach (float z in new[] { -0.00175f, 0.00175f })
            {
                Box(m, P(c.X - r, c.Y - len * 0.5f + r, c.Z + z - 0.0002f), P(c.X + r, c.Y + len * 0.5f - r, c.Z + z + 0.0002f));
                foreach (float e in new[] { -1f, 1f })
                    B.Tube(m, P(c.X, c.Y + e * (len * 0.5f - r), c.Z + z - 0.0002f), P(c.X, c.Y + e * (len * 0.5f - r), c.Z + z + 0.0002f), r, 16);
            }
        }

        internal static void Rivet(Mesh m, Vector3 at, Vector3 n)
        {
            m.Current = Alu;
            B.Tube(m, at - n * 0.0005f, at + n * 0.0012f, 0.0032f, 12, 0.0024f);
        }

        // ------------------------------------------------------------------------------------------------
        // Geometry
        // ------------------------------------------------------------------------------------------------

        private static Vector3 P(float x, float y, float z) => new(x, y, z);
        private static void Box(Mesh m, Vector3 lo, Vector3 hi) => B.Box(m, lo, hi);

        /// <summary>A rectangle a0..a1 by b0..b1 with its four corners chamfered: (lowA lowB), (lowA highB), (highA lowB), (highA highB).</summary>
        internal static List<Vector2> Chamfered(float a0, float a1, float b0, float b1, float c00, float c01, float c10, float c11)
        {
            var o = new List<Vector2>();
            void Corner(float a, float b, float c, float da, float db, bool first)
            {
                if (c <= 0f) { o.Add(new(a, b)); return; }
                if (first) { o.Add(new(a, b + db * c)); o.Add(new(a + da * c, b)); }
                else { o.Add(new(a + da * c, b)); o.Add(new(a, b + db * c)); }
            }
            Corner(a0, b0, c00, 1f, 1f, true);
            Corner(a1, b0, c10, -1f, 1f, false);
            Corner(a1, b1, c11, -1f, -1f, true);
            Corner(a0, b1, c01, 1f, -1f, false);
            return o;
        }

        /// <summary>A convex polygon moved in by d along every edge.</summary>
        internal static List<Vector2> Inset(IList<Vector2> poly, float d)
        {
            int n = poly.Count;
            var c = Vector2.Zero;
            foreach (var p in poly) c += p / n;
            Vector2 Out(int i)
            {
                var e = poly[(i + 1) % n] - poly[i];
                var o = Vector2.Normalize(new Vector2(e.Y, -e.X));
                return Vector2.Dot(o, (poly[i] + poly[(i + 1) % n]) * 0.5f - c) < 0f ? -o : o;
            }
            var r = new List<Vector2>();
            for (int i = 0; i < n; i++)
            {
                Vector2 n0 = Out((i + n - 1) % n), n1 = Out(i);
                r.Add(poly[i] - (n0 + n1) / (1f + Vector2.Dot(n0, n1)) * d);
            }
            return r;
        }

        /// <summary>A convex prism: poly in the (u, w) plane through o, extruded along axis from t0 to t1.</summary>
        internal static void PrismAt(Mesh m, int sub, IList<Vector2> poly, Vector3 axis, Vector3 u, Vector3 w, Vector3 o, float t0, float t1, bool caps)
        {
            m.Current = sub;
            int n = poly.Count;
            var c2 = Vector2.Zero;
            foreach (var p in poly) c2 += p / n;
            Vector3 At(Vector2 p, float t) => o + u * p.X + w * p.Y + axis * t;
            var cc = o + u * c2.X + w * c2.Y;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                var mid = (a + b) * 0.5f - c2;
                var e = b - a;
                var nrm = Vector3.Normalize(u * e.Y - w * e.X);
                if (Vector3.Dot(nrm, u * mid.X + w * mid.Y) < 0f) nrm = -nrm;
                m.Flat(At(a, t0), At(b, t0), At(b, t1), At(a, t1), nrm);
                if (!caps) continue;
                m.Tri(cc + axis * t1, At(a, t1), At(b, t1), axis, axis, axis, axis);
                m.Tri(cc + axis * t0, At(a, t0), At(b, t0), -axis, -axis, -axis, -axis);
            }
        }

        internal static void OBox(Mesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float hx, float hy, float hz)
        {
            Vector3 V(float a, float b, float d) => c + ax * (a * hx) + ay * (b * hy) + az * (d * hz);
            m.Flat(V(1, -1, -1), V(1, 1, -1), V(1, 1, 1), V(1, -1, 1), ax);
            m.Flat(V(-1, -1, -1), V(-1, 1, -1), V(-1, 1, 1), V(-1, -1, 1), -ax);
            m.Flat(V(-1, 1, -1), V(1, 1, -1), V(1, 1, 1), V(-1, 1, 1), ay);
            m.Flat(V(-1, -1, -1), V(1, -1, -1), V(1, -1, 1), V(-1, -1, 1), -ay);
            m.Flat(V(-1, -1, 1), V(1, -1, 1), V(1, 1, 1), V(-1, 1, 1), az);
            m.Flat(V(-1, -1, -1), V(1, -1, -1), V(1, 1, -1), V(-1, 1, -1), -az);
        }
    }
}
