using System;
using System.Collections.Generic;
using System.Numerics;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace TrackExpansion.Models
{
    internal static partial class Vanilla
    {
        // ------------------------------------------------------------------------------------------ T-55 road wheel

        /// <summary>t55RoadwheelModel (T55Roadwheel), built to the vanilla mesh's proportions (user: it is accurate, only low
        /// poly). The starfish: a steel plate 32 mm thick pressed into five flat-topped arms, standing 64 mm proud of the
        /// valleys between them, on walls that round into the arm tops and the valley floors (real wheels curve more; the
        /// vanilla walls are flat). A window takes each valley floor from r 0.175 to 0.377, its sides at the walls' feet;
        /// each arm carries a square hole with rounded corners near the rim. The hub drum carries the flange, six nuts and a
        /// low dome; a steel rim band under a rubber tyre (shared rubber).</summary>
        internal static readonly Gear.Spec T55Spec = new() { Name = "T-55 road wheel", Diameter = 1.000f, Width = 0.226f, Symmetry = 1 };

        internal static Gear.Mesh T55Wheel() => T55Wheel(240, false);

        // The plate: arm-top and valley-floor front faces (the back is 32 mm behind); the arm top's flat half width, the
        // walls' feet and the window sides, in degrees off the arm's centre line.
        internal const float T55ArmX = 0.047f, T55ValleyX = -0.017f, T55T = 0.032f;
        private const float T55Foot = 26f, T55Side = 25f;
        // Radii: plate inner edge (inside the drum), drum, window inner and outer edges, window corner radius, plate edge.
        internal const float T55In = 0.150f, T55Drum = 0.156f, T55WinIn = 0.175f, T55WinOut = 0.377f, T55Corner = 0.012f, T55Out = 0.394f;
        // The arm hole: centre radius, half size, corner radius; the patch round it.
        internal const float T55HoleAt = 0.338f, T55HoleHalf = 0.025f, T55HoleCorner = 0.009f;
        private const float T55PatchIn = 0.295f, T55PatchHalf = 9f;

        /// <summary>The plate's front face at an angle `deg` off the nearest arm's centre line: the arm crowned across its width (user: curved, not flat), rounding down into
        /// the valley floor.</summary>
        internal static float T55FaceX(float deg)
        {
            float a = MathF.Abs(deg);
            float w = a >= T55Foot ? 0f : 0.5f + 0.5f * MathF.Cos(MathF.PI * MathF.Pow(a / T55Foot, 1.7f));   // a crowned arm (user), no flat top
            return T55ValleyX + (T55ArmX - T55ValleyX) * w;
        }

        /// <summary>Degrees off the nearest arm's centre line at a point (y, z); arms on +y and every 72 degrees.</summary>
        internal static float T55ArmDeg(Vector2 p) => (float)(Math.IEEERemainder(Math.Atan2(p.Y, p.X), 2 * Math.PI / 5) * 180.0 / Math.PI);

        /// <summary>The plate's front face at a point (y, z) of the wheel.</summary>
        internal static float T55FrontAt(Vector2 p) => T55FaceX(T55ArmDeg(p));

        /// <summary>`seg`: lathe segments (a multiple of 10). `light`: far-LOD build.</summary>
        internal static Gear.Mesh T55Wheel(int seg, bool light)
        {
            const float H = 0.100f, R = 0.500f, Seat = 0.412f;
            var m = new Gear.Mesh { Current = Rubber };
            int bend = light ? 3 : 8;

            // The tyre: square-sided, 20 mm chamfered shoulders (vanilla), rounded.
            var t = Rounded(new[]
            {
                new Vector2(-H, Seat), new Vector2(-H, 0.480f), new Vector2(-0.080f, R), new Vector2(0.080f, R),
                new Vector2(H, 0.480f), new Vector2(H, Seat),
            }, new[] { 0f, 0.006f, 0.008f, 0.008f, 0.006f, 0f }, light ? 2 : 3);
            Gear.Lathe(m, Clean(t), seg);
            m.Current = Paint;

            // The rim band under the tyre; the plate's edge runs into its bore.
            var rb = Rounded(new[]
            {
                new Vector2(0.097f, Seat), new Vector2(0.097f, 0.391f), new Vector2(-0.097f, 0.391f), new Vector2(-0.097f, Seat),
            }, new[] { 0f, 0.004f, 0.004f, 0f }, bend);
            Gear.Lathe(m, Clean(rb), seg);

            // The pressed plate, one arm at a time.
            Gear.Pattern(m, 5, one => T55Sector(one, light));

            // The hub drum, its back face with a shallow recess, the flange face and the dome (vanilla: flange 20 mm inside
            // the tyre face, dome 26 mm proud of it).
            var hb = Rounded(new[]
            {
                new Vector2(-0.094f, 0f), new Vector2(-0.094f, 0.096f), new Vector2(-H, 0.102f), new Vector2(-H, T55Drum),
                new Vector2(0.080f, T55Drum), new Vector2(0.080f, 0.088f),
            }, new[] { 0f, 0.003f, 0.003f, 0.006f, 0.005f, 0f }, bend);
            int ds = light ? 8 : 18;
            for (int i = 1; i <= ds; i++) { double a = 0.5 * Math.PI * i / ds; hb.Add(new Vector2(0.080f + 0.046f * (float)Math.Sin(a), 0.088f * (float)Math.Pow(Math.Cos(a), 0.8))); }
            Gear.Lathe(m, Clean(hb), seg);

            // Six nuts round the dome.
            Gear.BoltCircle(m, 6, 0.130f, 0.080f, across: 0.032f, headH: 0.015f, washerR: 0.022f, washerH: 0.004f, phase: Math.PI / 6, studR: 0.009f, studH: 0.006f);
            return m;
        }

        /// <summary>One arm's sector of the plate, -36..36 degrees about +y: both faces, the hole through the arm, the walls
        /// of the two half windows at its edges.</summary>
        private static void T55Sector(Gear.Mesh one, bool light)
        {
            int cPlate = light ? 4 : 8, cWall = light ? 6 : 16, cValley = light ? 3 : 8, ringK = light ? 3 : 6;
            int kIn = light ? 2 : 4, kMid = light ? 4 : 9, kPatch = light ? 3 : 6, kOut = 2;
            // Rows: the band round the window's inner corners, along the window, the hole patch, the band round its outer
            // corners. The patch runs to the first row of the outer band.
            var rows = new List<float>();
            void Seg(float a, float b, int n, bool first) { for (int i = first ? 0 : 1; i <= n; i++) rows.Add(a + (b - a) * i / n); }
            float wIn = T55WinIn + T55Corner, wOut = T55WinOut - T55Corner;
            Seg(T55In, wIn, kIn, true);
            Seg(wIn, T55PatchIn, kMid, false);
            Seg(T55PatchIn, wOut, kPatch, false);
            Seg(wOut, T55Out, kOut, false);
            int iPatchIn = kIn + kMid, iPatchOut = iPatchIn + kPatch + 1, last = rows.Count - 1;

            Vector2 Pol(float r, float deg) { float a = deg * MathF.PI / 180f; return new Vector2(r * MathF.Cos(a), r * MathF.Sin(a)); }
            Vector3 On(Vector2 p, bool front) => new(T55FrontAt(p) - (front ? 0f : T55T), p.X, p.Y);
            Vector3 Nrm(Vector2 p, bool front)
            {
                const float e = 1e-4f;
                float gy = (T55FrontAt(p + new Vector2(e, 0f)) - T55FrontAt(p - new Vector2(e, 0f))) / (2f * e);
                float gz = (T55FrontAt(p + new Vector2(0f, e)) - T55FrontAt(p - new Vector2(0f, e))) / (2f * e);
                float f = front ? 1f : -1f;
                return Vector3.Normalize(new Vector3(f, -f * gy, -f * gz));
            }
            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
            {
                foreach (bool front in new[] { true, false })
                {
                    var o = new Vector3(front ? 1f : -1f, 0f, 0f);
                    void T(Vector2 p, Vector2 q, Vector2 s)
                    {
                        if (MathF.Abs((q.X - p.X) * (s.Y - p.Y) - (q.Y - p.Y) * (s.X - p.X)) < 1e-11f) return;
                        one.Tri(On(p, front), On(q, front), On(s, front), Nrm(p, front), Nrm(q, front), Nrm(s, front),
                                new Vector2(p.Y, p.X), new Vector2(q.Y, q.X), new Vector2(s.Y, s.X), o);
                    }
                    T(a, b, c); T(a, c, d);
                }
            }
            void Grid(Func<int, int, Vector2> at, int ni, int nj) { for (int i = 0; i < ni; i++) for (int j = 0; j < nj; j++) Quad(at(i, j), at(i + 1, j), at(i + 1, j + 1), at(i, j + 1)); }
            // A wall through the plate along a line, its normals square to the line and facing toward `into`.
            void Wall(IList<Vector2> line, Vector2 into)
            {
                var nn = new Vector3[line.Count];
                for (int i = 0; i < line.Count; i++)
                {
                    Vector2 d = line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)];
                    var q = Vector2.Normalize(new Vector2(-d.Y, d.X));
                    if (Vector2.Dot(q, into - line[i]) < 0f) q = -q;
                    nn[i] = new Vector3(0f, q.X, q.Y);
                }
                float run = 0f;
                for (int i = 0; i + 1 < line.Count; i++)
                {
                    Vector2 a = line[i], b = line[i + 1];
                    float l = Vector2.Distance(a, b);
                    if (l < 1e-7f) continue;
                    Vector3 fa = On(a, true), fb = On(b, true), ba = On(a, false), bb = On(b, false), na = nn[i], nb = nn[i + 1];
                    one.Tri(fa, fb, bb, na, nb, nb, new Vector2(run, fa.X), new Vector2(run + l, fb.X), new Vector2(run + l, bb.X), Vector3.Normalize(na + nb));
                    one.Tri(fa, bb, ba, na, nb, na, new Vector2(run, fa.X), new Vector2(run + l, bb.X), new Vector2(run, ba.X), Vector3.Normalize(na + nb));
                    run += l;
                }
            }
            float Col(float a, float b, int n, int j) => a + (b - a) * j / n;

            // The arm's middle (-9..9 degrees): below and above the hole patch.
            Grid((i, j) => Pol(rows[i], Col(-T55PatchHalf, T55PatchHalf, cPlate, j)), iPatchIn, cPlate);
            Grid((i, j) => Pol(rows[iPatchOut + i], Col(-T55PatchHalf, T55PatchHalf, cPlate, j)), last - iPatchOut, cPlate);

            // The hole patch: its boundary (up one side, across, down the other, back across) mapped in rings to the hole.
            float h = T55HoleHalf, hcR = T55HoleCorner;
            var hole = Rounded(new[]
            {
                new Vector2(T55HoleAt - h, 0f), new Vector2(T55HoleAt - h, -h), new Vector2(T55HoleAt + h, -h), new Vector2(T55HoleAt + h, h),
                new Vector2(T55HoleAt - h, h), new Vector2(T55HoleAt - h, 0f),
            }, new[] { 0f, hcR, hcR, hcR, hcR, 0f }, light ? 3 : 6);
            var hc = new Vector2(T55HoleAt, 0f);
            Vector2 HoleAt(Vector2 dir)
            {
                float best = float.MaxValue;
                for (int i = 0; i + 1 < hole.Count; i++)
                {
                    Vector2 a = hole[i] - hc, e = hole[i + 1] - hole[i];
                    float den = dir.X * e.Y - dir.Y * e.X;
                    if (MathF.Abs(den) < 1e-12f) continue;
                    float s = (a.X * e.Y - a.Y * e.X) / den, u = (a.X * dir.Y - a.Y * dir.X) / den;
                    if (s > 0f && u >= -1e-6f && u <= 1f + 1e-6f && s < best) best = s;
                }
                return hc + dir * best;
            }
            var bnd = new List<Vector2>();
            for (int i = iPatchIn; i <= iPatchOut; i++) bnd.Add(Pol(rows[i], -T55PatchHalf));
            for (int j = 1; j <= cPlate; j++) bnd.Add(Pol(rows[iPatchOut], Col(-T55PatchHalf, T55PatchHalf, cPlate, j)));
            for (int i = iPatchOut - 1; i >= iPatchIn; i--) bnd.Add(Pol(rows[i], T55PatchHalf));
            for (int j = cPlate - 1; j >= 0; j--) bnd.Add(Pol(rows[iPatchIn], Col(-T55PatchHalf, T55PatchHalf, cPlate, j)));
            var hp = new List<Vector2>();
            foreach (var b in bnd) hp.Add(HoleAt(Vector2.Normalize(b - hc)));
            Grid((i, j) => Vector2.Lerp(hp[j], bnd[j], (float)i / ringK), ringK, bnd.Count - 1);
            Wall(hp, hc);

            // Each side: the wall (9..25 degrees), the valley floor's strips round the window's ends (25..36), the window walls.
            foreach (int s in new[] { 1, -1 })
            {
                Grid((i, j) => Pol(rows[i], s * Col(T55PatchHalf, T55Side, cWall, j)), last, cWall);
                float RIn(float deg) { float d = (deg - T55Side) * MathF.PI / 180f * T55WinIn; if (d >= T55Corner) return T55WinIn; float q = T55Corner - d; return wIn - MathF.Sqrt(MathF.Max(0f, T55Corner * T55Corner - q * q)); }
                float ROut(float deg) { float d = (deg - T55Side) * MathF.PI / 180f * T55WinOut; if (d >= T55Corner) return T55WinOut; float q = T55Corner - d; return wOut + MathF.Sqrt(MathF.Max(0f, T55Corner * T55Corner - q * q)); }
                // The columns bunch toward the window's side so the corner's rounding is drawn.
                float VCol(int j) { float u = (float)j / cValley; return T55Side + 11f * u * u; }
                Grid((i, j) => { float d = VCol(j); return Pol(T55In + (RIn(d) - T55In) * i / kIn, s * d); }, kIn, cValley);
                Grid((i, j) => { float d = VCol(j); return Pol(ROut(d) + (T55Out - ROut(d)) * i / kOut, s * d); }, kOut, cValley);
                var edge = new List<Vector2>();
                for (int j = cValley; j >= 1; j--) edge.Add(Pol(RIn(VCol(j)), s * VCol(j)));
                for (int i = kIn; i <= last - kOut; i++) edge.Add(Pol(rows[i], s * T55Side));
                for (int j = 1; j <= cValley; j++) edge.Add(Pol(ROut(VCol(j)), s * VCol(j)));
                Wall(edge, Pol((T55WinIn + T55WinOut) / 2f, s * 36f));
            }
        }
    }
}
