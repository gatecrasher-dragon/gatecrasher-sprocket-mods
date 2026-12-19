using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Prerender.Road;

namespace Prerender.Houses
{
    // Offline generator for destructible village houses (not compiled into a mod). A house is a plinth (Name.obj, always
    // standing) and four quadrant sections cut along stepped seams that follow the brick courses, the way masonry
    // cracks. Each section has a rubble mound and loose wall and roof chunks for BattleOverhaul's HouseDamage:
    //   Name@section<n>.obj      walls, gable, roof, floor and fittings of quadrant n (0: -x-z, 1: +x-z, 2: -x+z, 3: +x+z)
    //   Name@section<n>_col.obj  its simple collision shape
    //   Name@rubble<n>.obj       the pile left when it falls
    //   Name@debris<n>_<k>.obj   chunks thrown or dropped when it falls
    // Plastered outside and in, brick showing at every broken face, clay tile roof on timber, white windows with glass
    // and shutters. Unity coordinates (y up, metres, ground at y 0); RoadProps.Geo pre-mirrors x for the loader.
    // Run: dotnet run -c Release -- <out folder> houses <AssetSource\Houses folder> [preview folder]
    internal static class HouseGen
    {
        // ------------------------------------------------------------------ materials

        /// <summary>One atlas for every house: Poly Haven scans (CC0) for the render, roof, stone, brick and timber,
        /// ambientCG for the rubble and the zinc. Model materials not named here are aliases (see Remap).</summary>
        static Atlases.Atlas MakeAtlas(string src)
        {
            string ph = Path.Combine(src, "..", "PolyHaven"), rp = Path.Combine(src, "..", "RoadProps");
            var a = new Atlases.Atlas("HouseAtlas", 4096);
            a.AddSet("stucco", ph, "white_stucco", 1024, tint: new Vector3(0.97f, 0.96f, 0.93f));
            a.AddSet("ochre", ph, "white_stucco", 1024, tint: new Vector3(0.98f, 0.9f, 0.75f));
            a.AddSet("tiles", ph, "clay_roof_tiles_02", 1024, smoothGain: 0.9f);
            a.AddSet("stone", ph, "old_stone_wall", 1024);
            a.AddSet("brick", ph, "red_brick", 1024);
            a.AddSet("wood", ph, "worn_planks", 1024);
            a.AddSet("rubble", src, "Ground111", 1024);
            a.AddSet("timber", ph, "rough_wood", 512, tint: new Vector3(0.8f, 0.76f, 0.72f));
            a.AddSet("shutter", ph, "wood_shutter", 512, sat: 0.75f, tint: new Vector3(0.82f, 0.8f, 0.78f));
            a.AddSet("door", ph, "rough_pine_door", 512, tiles: false, sat: 0.8f, tint: new Vector3(0.8f, 0.78f, 0.76f));
            a.AddSet("trim", ph, "white_stucco", 512, tint: new Vector3(0.84f, 0.83f, 0.8f), sat: 0.5f);
            a.AddSet("zinc", rp, "Metal037", 256, metal: null, smoothGain: 0.8f, sat: 0.3f, tint: new Vector3(0.78f, 0.8f, 0.8f));
            a.AddSet("corr", ph, "worn_corrugated_iron", 1024, metal: 0.35f, smoothGain: 0.9f);
            a.AddSet("boards", ph, "weathered_brown_planks", 1024, sat: 0.8f);
            a.AddSet("grey", ph, "white_stucco", 1024, tint: new Vector3(0.74f, 0.74f, 0.71f), sat: 0.4f);
            a.AddSet("beam", ph, "rough_wood", 512, tint: new Vector3(0.42f, 0.34f, 0.27f));
            a.AddFlat("frame", new Vector3(0.9f, 0.9f, 0.87f), 0f, 0.5f);
            a.AddFlat("glass", new Vector3(0.13f, 0.15f, 0.15f), 0f, 0.95f);
            a.AddFlat("soot", new Vector3(0.07f, 0.065f, 0.06f), 0f, 0.15f);
            a.Pack();
            return a;
        }

        /// <summary>Model material names to atlas cells: the house's render colour for "plaster", stone for "concrete".</summary>
        static Dictionary<string, string> Remap(Spec s) => new() { ["plaster"] = s.Plaster, ["concrete"] = "stone", ["tiles"] = s.Roof, ["brick"] = s.Core };

        /// <summary>The model material names of the building being made, remapped (texture repeat sizes follow the cell).</summary>
        static Dictionary<string, string> curMap;

        /// <summary>Metres one texture repeat covers, per material (the scans' real sizes).</summary>
        static readonly Dictionary<string, float> Tex = new()
        {
            ["plaster"] = 2f, ["brick"] = 1.4f, ["tiles"] = 2.5f, ["wood"] = 1.4f, ["concrete"] = 2f, ["stone"] = 2f, ["rubble"] = 2.6f,
            ["frame"] = 1f, ["glass"] = 1f, ["soot"] = 1f, ["timber"] = 1.2f, ["shutter"] = 1f, ["door"] = 1f, ["trim"] = 1f, ["zinc"] = 1f,
            ["corr"] = 2f, ["boards"] = 2f, ["grey"] = 2f, ["beam"] = 1.2f, ["stucco"] = 2f, ["ochre"] = 2f,
        };

        // ------------------------------------------------------------------ layout

        /// <summary>A window, a door, or (Cart) a big two-leaf plank door; Sliding: leaves hung outside on a track.</summary>
        sealed class Opening { public float U0, U1, Y0, Y1; public bool Door, Shutters = true, Cart, Sliding; public string Leaf = "boards"; }

        sealed class Frame
        {
            public Vector3 O, A, B, N; // origin, along (u), up the face (v), out of the face (w)
            public Vector3 P(float u, float v, float w) => O + A * u + B * v + N * w;
        }

        sealed class Wall
        {
            public Frame F; public float U0, U1;     // span below the eaves
            public bool Gable;                       // side wall: carries the gable triangle
            public int SecLo, SecHi;                 // section left / right of the seam
            public readonly List<Opening> Open = new();
            public List<(float y0, float y1, float split)> Seam;
        }

        sealed class Spec
        {
            public string File; public int Seed; public string Plaster = "stucco", Roof = "tiles", Core = "brick";
            public bool Fachwerk, Attic = true, Gutters = true, Bands = true; // timber framing; floor under the roof; zinc gutters; render bands round openings
            public float L, W, Hp, He, Pitch, Floor2, Over = 0.45f, Verge = 0.32f, T = 0.36f, RoofT = 0.24f;
            public (float x, float z)? Chimney;
            public Action<Spec, Wall, Wall, Wall, Wall> Openings;
            public float WallTop => Hp + He;
            public float Rise => W * 0.5f * MathF.Tan(Pitch * MathF.PI / 180f);
            public float RidgeY => WallTop + Rise;
        }

        sealed class Model
        {
            public readonly RoadProps.Geo Root = new();
            public readonly RoadProps.Geo[] Sec = { new(), new(), new(), new() }, Col = { new(), new(), new(), new() }, Rub = { new(), new(), new(), new() };
            public readonly List<RoadProps.Geo>[] Deb = { new(), new(), new(), new() };
        }

        static Random rng;
        static float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();

        // ------------------------------------------------------------------ slabs

        /// <summary>
        /// A slab in a frame: a quad in (u, v) - bottom from (ub0, ub1) at v0, top from (ut0, ut1) at v1 - from w = w0 to
        /// w1. Materials: out (w1 face), in (w0 face), left, right, bottom, top. UV in metres from the frame coordinates.
        /// </summary>
        static void Slab(RoadProps.Geo g, Frame f, float ub0, float ub1, float ut0, float ut1, float v0, float v1, float w0, float w1,
                         string mOut, string mIn, string mL, string mR, string mB, string mT, Vector3? jitter = null, int seed = 0)
        {
            var c = new (float u, float v, float w)[8]
            {
                (ub0, v0, w0), (ub1, v0, w0), (ut1, v1, w0), (ut0, v1, w0),
                (ub0, v0, w1), (ub1, v0, w1), (ut1, v1, w1), (ut0, v1, w1),
            };
            if (jitter is Vector3 j)
            {
                var jr = new Random(seed);
                for (int i = 0; i < 8; i++) c[i] = (c[i].u + j.X * ((float)jr.NextDouble() * 2 - 1), c[i].v + j.Y * ((float)jr.NextDouble() * 2 - 1), c[i].w + j.Z * ((float)jr.NextDouble() * 2 - 1));
            }
            var centre = Vector3.Zero; foreach (var q in c) centre += f.P(q.u, q.v, q.w); centre /= 8f;
            void Face(int a, int b, int cc, int d, string mat, int axis)
            {
                var pa = f.P(c[a].u, c[a].v, c[a].w); var pb = f.P(c[b].u, c[b].v, c[b].w); var pc = f.P(c[cc].u, c[cc].v, c[cc].w); var pd = f.P(c[d].u, c[d].v, c[d].w);
                var n = Vector3.Cross(pb - pa, pd - pa);
                if (n.LengthSquared() < 1e-10f) n = Vector3.Cross(pc - pb, pa - pb);
                if (n.LengthSquared() < 1e-10f) return;
                n = Vector3.Normalize(n);
                if (Vector3.Dot(n, (pa + pb + pc + pd) / 4f - centre) < 0) n = -n;
                string key = curMap != null && curMap.TryGetValue(mat, out var mm) ? mm : mat;
                float t = Tex.TryGetValue(key, out var tm) ? tm : Tex.TryGetValue(mat, out tm) ? tm : 1f; // collider parts (partN) have no texture
                Vector2 UV(int i) => axis switch
                {
                    0 => new Vector2(c[i].u, c[i].v) / t,      // faces
                    1 => new Vector2(c[i].v, c[i].w) / t,      // ends
                    _ => new Vector2(c[i].u, c[i].w) / t,      // bottom / top
                };
                g.Use(mat).Quad(pa, pb, pc, pd, UV(a), UV(b), UV(cc), UV(d), n);
            }
            Face(4, 5, 6, 7, mOut, 0); Face(0, 1, 2, 3, mIn, 0);
            Face(0, 4, 7, 3, mL, 1); Face(1, 5, 6, 2, mR, 1);
            Face(0, 1, 5, 4, mB, 2); Face(3, 2, 6, 7, mT, 2);
        }

        /// <summary>An axis box in world space (fittings, chimney, plinth).</summary>
        static void Box(RoadProps.Geo g, Vector3 min, Vector3 max, string mat, string top = null)
        {
            var f = new Frame { O = Vector3.Zero, A = Vector3.UnitX, B = Vector3.UnitY, N = -Vector3.UnitZ };
            Slab(g, f, min.X, max.X, min.X, max.X, min.Y, max.Y, -max.Z, -min.Z, mat, mat, mat, mat, mat, top ?? mat);
        }

        // ------------------------------------------------------------------ seams

        /// <summary>Rows up the wall, each with the u where the crack runs: steps along the courses, never far from 0.</summary>
        static List<(float, float, float)> Seam(float y0, float y1, float limit)
        {
            var rows = new List<(float, float, float)>();
            float y = y0, u = R(-limit, limit) * 0.5f;
            while (y < y1 - 0.01f)
            {
                float h = MathF.Min(y1 - y, R(0.3f, 0.75f));
                if (y1 - (y + h) < 0.2f) h = y1 - y;
                u = Math.Clamp(u + R(-0.4f, 0.4f), -limit, limit);
                rows.Add((y, y + h, u));
                y += h;
            }
            return rows;
        }

        static float SplitAt(List<(float y0, float y1, float split)> seam, float y)
        {
            foreach (var r in seam) if (y >= r.y0 && y < r.y1) return r.split;
            return seam[^1].split;
        }

        static bool SeamBoundary(List<(float y0, float y1, float split)> seam, float y)
        {
            for (int i = 1; i < seam.Count; i++) if (MathF.Abs(seam[i].y0 - y) < 1e-3f && MathF.Abs(seam[i].split - seam[i - 1].split) > 1e-3f) return true;
            return false;
        }

        // ------------------------------------------------------------------ walls

        /// <summary>Half-width of the gable at height y (outer roof plane), for side walls.</summary>
        static float GableHalf(Spec s, float y) => s.W * 0.5f - (y - s.WallTop) / MathF.Tan(s.Pitch * MathF.PI / 180f);

        static void BuildWall(Spec s, Model m, Wall wall, bool col)
        {
            float top = wall.Gable ? s.RidgeY - 0.05f : s.WallTop;
            var ys = new SortedSet<float> { s.Hp, top };
            foreach (var r in wall.Seam) { ys.Add(r.y0); ys.Add(r.y1); }
            if (!col) foreach (var o in wall.Open) { ys.Add(o.Y0); ys.Add(o.Y1); }
            if (wall.Gable) for (float y = s.WallTop; y < top; y += 0.5f) ys.Add(y); // the slope in short trapezoids
            var list = new List<float>(ys);
            for (int i = 0; i + 1 < list.Count; i++)
            {
                float ya = list[i], yb = list[i + 1];
                if (ya < s.Hp - 1e-3f || yb > top + 1e-3f || yb - ya < 1e-3f) continue;
                float mid = (ya + yb) * 0.5f;
                bool gable = wall.Gable && ya >= s.WallTop - 1e-3f;
                float hwA = gable ? GableHalf(s, ya) : 0f, hwB = gable ? GableHalf(s, yb) : 0f;
                float loA = gable ? -hwA : wall.U0, loB = gable ? -hwB : wall.U0, hiA = gable ? hwA : wall.U1, hiB = gable ? hwB : wall.U1;
                float split = col ? 0f : SplitAt(wall.Seam, mid);
                if (hiB - loB < 0.35f) split = 0f; // the very top: one side only
                else split = Math.Clamp(split, loB + 0.15f, hiB - 0.15f);
                string bot = !col && SeamBoundary(wall.Seam, ya) ? "brick" : "plaster", topM = !col && SeamBoundary(wall.Seam, yb) ? "brick" : "plaster";
                for (int side = 0; side < 2; side++)
                {
                    int sec = side == 0 ? wall.SecLo : wall.SecHi;
                    var g = col ? m.Col[sec] : m.Sec[sec];
                    // Intervals of this side, minus the openings in this band.
                    var cuts = new List<(float a, float b, bool aOpen, bool bOpen)>();
                    float a0 = side == 0 ? float.NegativeInfinity : split, b0 = side == 0 ? split : float.PositiveInfinity;
                    var open = new List<Opening>();
                    if (!col) foreach (var o in wall.Open) if (mid > o.Y0 && mid < o.Y1) open.Add(o);
                    open.Sort((p, q) => p.U0.CompareTo(q.U0));
                    float cur = a0; bool curOpen = false;
                    foreach (var o in open)
                    {
                        if (o.U1 <= a0 || o.U0 >= b0) continue;
                        if (o.U0 > cur) cuts.Add((cur, o.U0, curOpen, true));
                        cur = MathF.Max(cur, o.U1); curOpen = true;
                    }
                    if (b0 > cur) cuts.Add((cur, b0, curOpen, false));
                    foreach (var (ua, ub, aOpen, bOpen) in cuts)
                    {
                        // Ends: the wall's own end (slanted on a gable), an opening, or the seam.
                        bool aEnd = float.IsNegativeInfinity(ua), bEnd = float.IsPositiveInfinity(ub);
                        float uaB = aEnd ? loA : ua, uaT = aEnd ? loB : ua, ubB = bEnd ? hiA : ub, ubT = bEnd ? hiB : ub;
                        if (MathF.Max(ubB, ubT) - MathF.Min(uaB, uaT) < 0.02f) continue;
                        string mL = !aEnd && !aOpen ? "brick" : "plaster", mR = !bEnd && !bOpen ? "brick" : "plaster";
                        if (col) { mL = mR = "plaster"; }
                        Slab(g, wall.F, uaB, ubB, uaT, ubT, ya, yb, -s.T, 0f, "plaster", "plaster", mL, mR, bot, topM);
                    }
                }
            }
            if (col) return;
            foreach (var o in wall.Open) Fitting(s, m, wall, o);
            if (s.Fachwerk) Framing(s, m, wall);
        }

        /// <summary>A window (frame, mullion, glass both sides, sill, shutters) or a door, in the section that holds it.</summary>
        static void Fitting(Spec s, Model m, Wall wall, Opening o)
        {
            float mid = (o.U0 + o.U1) * 0.5f;
            float split = SplitAt(wall.Seam, (o.Y0 + o.Y1) * 0.5f);
            var g = m.Sec[mid < split ? wall.SecLo : wall.SecHi];
            var f = wall.F;
            const float fw = 0.07f, inset = 0.12f, fd = 0.07f;
            // Painted render band round the opening (the usual surround), a little proud of the wall.
            const float band = 0.12f, proud = 0.018f;
            float yb0 = o.Door ? o.Y0 : o.Y0 - 0.06f;
            if (s.Bands && !s.Fachwerk && !o.Cart)
            {
                Slab(g, f, o.U0 - band, o.U0, o.U0 - band, o.U0, yb0, o.Y1 + band, 0f, proud, "trim", "trim", "trim", "trim", "trim", "trim");
                Slab(g, f, o.U1, o.U1 + band, o.U1, o.U1 + band, yb0, o.Y1 + band, 0f, proud, "trim", "trim", "trim", "trim", "trim", "trim");
                Slab(g, f, o.U0, o.U1, o.U0, o.U1, o.Y1, o.Y1 + band, 0f, proud, "trim", "trim", "trim", "trim", "trim", "trim");
            }
            if (o.Cart) { CartDoor(s, g, f, o); return; }
            if (o.Door)
            {
                // Frame, a plank door with its own picture (not repeating), threshold and a stone step.
                const float dfw = 0.08f;
                Slab(g, f, o.U0, o.U0 + dfw, o.U0, o.U0 + dfw, o.Y0, o.Y1, -inset - 0.1f, -inset + 0.02f, "timber", "timber", "timber", "timber", "timber", "timber");
                Slab(g, f, o.U1 - dfw, o.U1, o.U1 - dfw, o.U1, o.Y0, o.Y1, -inset - 0.1f, -inset + 0.02f, "timber", "timber", "timber", "timber", "timber", "timber");
                Slab(g, f, o.U0, o.U1, o.U0, o.U1, o.Y1 - dfw, o.Y1, -inset - 0.1f, -inset + 0.02f, "timber", "timber", "timber", "timber", "timber", "timber");
                float du0 = o.U0 + dfw, du1 = o.U1 - dfw, dy1 = o.Y1 - dfw;
                Slab(g, f, du0, du1, du0, du1, o.Y0, dy1, -inset - 0.07f, -inset - 0.025f, "timber", "timber", "timber", "timber", "timber", "timber");
                var a = f.P(du0, o.Y0, -inset - 0.02f); var b = f.P(du1, o.Y0, -inset - 0.02f); var c = f.P(du1, dy1, -inset - 0.02f); var d = f.P(du0, dy1, -inset - 0.02f);
                g.Use("door").Quad(a, b, c, d, new Vector2(0.18f, 0f), new Vector2(0.82f, 0f), new Vector2(0.82f, 1f), new Vector2(0.18f, 1f), f.N);
                Slab(g, f, o.U0 - 0.12f, o.U1 + 0.12f, o.U0 - 0.12f, o.U1 + 0.12f, o.Y0 - 0.17f, o.Y0, -0.05f, 0.42f, "concrete", "concrete", "concrete", "concrete", "concrete", "concrete");
                Slab(g, f, o.U0 - 0.2f, o.U1 + 0.2f, o.U0 - 0.2f, o.U1 + 0.2f, o.Y0 - 0.34f, o.Y0 - 0.17f, 0.2f, 0.75f, "concrete", "concrete", "concrete", "concrete", "concrete", "concrete");
                return;
            }
            // Dark behind the glass, so the rooms read as rooms.
            Slab(g, f, o.U0, o.U1, o.U0, o.U1, o.Y0, o.Y1, -s.T + 0.01f, -s.T + 0.03f, "soot", "soot", "soot", "soot", "soot", "soot");
            float w0 = -inset - fd, w1 = -inset;
            Slab(g, f, o.U0, o.U1, o.U0, o.U1, o.Y0, o.Y0 + fw, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame");
            Slab(g, f, o.U0, o.U1, o.U0, o.U1, o.Y1 - fw, o.Y1, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame");
            Slab(g, f, o.U0, o.U0 + fw, o.U0, o.U0 + fw, o.Y0, o.Y1, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame");
            Slab(g, f, o.U1 - fw, o.U1, o.U1 - fw, o.U1, o.Y0, o.Y1, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame");
            if (o.U1 - o.U0 > 0.75f) Slab(g, f, mid - fw * 0.5f, mid + fw * 0.5f, mid - fw * 0.5f, mid + fw * 0.5f, o.Y0, o.Y1, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame");
            float yb = o.Y1 - fw, ya = o.Y0 + fw;
            if (o.U1 - o.U0 > 0.75f) Slab(g, f, o.U0, o.U1, o.U0, o.U1, (ya + yb) * 0.5f + 0.15f, (ya + yb) * 0.5f + 0.15f + fw * 0.7f, w0, w1, "frame", "frame", "frame", "frame", "frame", "frame"); // transom
            Slab(g, f, o.U0 + fw, o.U1 - fw, o.U0 + fw, o.U1 - fw, ya, yb, -inset - fd * 0.6f, -inset - fd * 0.4f, "glass", "glass", "glass", "glass", "glass", "glass");
            // Sill, standing proud of the plaster.
            Slab(g, f, o.U0 - 0.05f, o.U1 + 0.05f, o.U0 - 0.05f, o.U1 + 0.05f, o.Y0 - 0.05f, o.Y0, -inset, 0.06f, "concrete", "concrete", "concrete", "concrete", "concrete", "concrete");
            if (!o.Shutters) return;
            float sw = (o.U1 - o.U0) * 0.5f + 0.02f;
            Slab(g, f, o.U0 - sw - 0.02f, o.U0 - 0.02f, o.U0 - sw - 0.02f, o.U0 - 0.02f, o.Y0 - 0.02f, o.Y1 + 0.02f, proud + 0.005f, proud + 0.045f, "shutter", "shutter", "timber", "timber", "timber", "timber");
            Slab(g, f, o.U1 + 0.02f, o.U1 + sw + 0.02f, o.U1 + 0.02f, o.U1 + sw + 0.02f, o.Y0 - 0.02f, o.Y1 + 0.02f, proud + 0.005f, proud + 0.045f, "shutter", "shutter", "timber", "timber", "timber", "timber");
        }

        static void Six(RoadProps.Geo g, Frame f, float ub0, float ub1, float ut0, float ut1, float v0, float v1, float w0, float w1, string m)
            => Slab(g, f, ub0, ub1, ut0, ut1, v0, v1, w0, w1, m, m, m, m, m, m);

        /// <summary>A barn's cart door (two ledged-and-braced plank leaves on strap hinges in a heavy timber frame), or a
        /// shed's sliding doors: two leaves hung outside the wall on a steel track.</summary>
        static void CartDoor(Spec s, RoadProps.Geo g, Frame f, Opening o)
        {
            string L = o.Leaf;
            float mid = (o.U0 + o.U1) * 0.5f;
            Six(g, f, o.U0, o.U1, o.U0, o.U1, o.Y0, o.Y1, -s.T + 0.01f, -s.T + 0.03f, "soot");
            if (!o.Sliding)
            {
                const float fw = 0.2f;
                Six(g, f, o.U0 - fw, o.U0, o.U0 - fw, o.U0, o.Y0, o.Y1 + fw, -s.T, 0.035f, "beam");
                Six(g, f, o.U1, o.U1 + fw, o.U1, o.U1 + fw, o.Y0, o.Y1 + fw, -s.T, 0.035f, "beam");
                Six(g, f, o.U0 - fw, o.U1 + fw, o.U0 - fw, o.U1 + fw, o.Y1, o.Y1 + fw, -s.T, 0.045f, "beam");
                for (int k = 0; k < 2; k++)
                {
                    float a = k == 0 ? o.U0 + 0.01f : mid + 0.012f, b = k == 0 ? mid - 0.012f : o.U1 - 0.01f;
                    const float w0 = -0.1f, w1 = -0.05f;
                    Six(g, f, a, b, a, b, o.Y0 + 0.03f, o.Y1 - 0.01f, w0, w1, L);
                    float yl = o.Y0 + 0.28f, ym = (o.Y0 + o.Y1) * 0.5f, yh = o.Y1 - 0.32f;
                    foreach (float y in new[] { yl, ym, yh }) Six(g, f, a + 0.04f, b - 0.04f, a + 0.04f, b - 0.04f, y - 0.09f, y + 0.09f, w1, w1 + 0.04f, L);
                    // Braces climb from the hinge side to the latch side, between the ledges.
                    const float bw = 0.15f;
                    bool left = k == 0;
                    foreach (var (y0, y1) in new[] { (yl + 0.09f, ym - 0.09f), (ym + 0.09f, yh - 0.09f) })
                    {
                        float hb0 = left ? a + 0.05f : b - 0.05f - bw, ht0 = left ? b - 0.05f - bw : a + 0.05f;
                        Six(g, f, hb0, hb0 + bw, ht0, ht0 + bw, y0, y1, w1, w1 + 0.035f, L);
                    }
                    // Black strap hinges on the hinge side, over the ledges.
                    foreach (float y in new[] { yl, yh })
                    {
                        float h0 = left ? a - 0.02f : b - 0.75f, h1 = left ? a + 0.75f : b + 0.02f;
                        Six(g, f, h0, h1, h0, h1, y - 0.03f, y + 0.03f, w1 + 0.04f, w1 + 0.05f, "soot");
                    }
                }
                // Iron drop bar across the middle.
                Six(g, f, mid - 0.5f, mid + 0.5f, mid - 0.5f, mid + 0.5f, (o.Y0 + o.Y1) * 0.5f + 0.16f, (o.Y0 + o.Y1) * 0.5f + 0.2f, -0.005f, 0.02f, "soot");
                return;
            }
            // Sliding: track above the opening running past it on both sides, two framed leaves on hangers.
            Six(g, f, o.U0 - 0.25f, o.U1 + 0.25f, o.U0 - 0.25f, o.U1 + 0.25f, o.Y1 + 0.08f, o.Y1 + 0.2f, 0f, 0.17f, "zinc");
            foreach (float u in new[] { o.U0 - 0.2f, mid, o.U1 + 0.2f }) Six(g, f, u - 0.05f, u + 0.05f, u - 0.05f, u + 0.05f, o.Y1 + 0.05f, o.Y1 + 0.24f, 0f, 0.04f, "zinc");
            for (int k = 0; k < 2; k++)
            {
                float a = k == 0 ? o.U0 - 0.1f : mid - 0.05f, b = k == 0 ? mid + 0.05f : o.U1 + 0.1f;
                float w0 = k == 0 ? 0.03f : 0.1f, w1 = w0 + 0.05f;
                Six(g, f, a, b, a, b, o.Y0 + 0.02f, o.Y1 + 0.06f, w0, w1, L);
                foreach (var (u0, u1, v0, v1) in new[] { (a, a + 0.07f, o.Y0 + 0.02f, o.Y1 + 0.06f), (b - 0.07f, b, o.Y0 + 0.02f, o.Y1 + 0.06f), (a, b, o.Y0 + 0.02f, o.Y0 + 0.1f), (a, b, o.Y1 - 0.02f, o.Y1 + 0.06f), (a, b, (o.Y0 + o.Y1) * 0.5f - 0.04f, (o.Y0 + o.Y1) * 0.5f + 0.04f) })
                    Six(g, f, u0, u1, u0, u1, v0, v1, w1, w1 + 0.015f, "zinc");
                foreach (float u in new[] { a + 0.3f, b - 0.3f }) Six(g, f, u - 0.06f, u + 0.06f, u - 0.06f, u + 0.06f, o.Y1 + 0.06f, o.Y1 + 0.16f, w0 + 0.01f, w1 - 0.01f, "zinc");
            }
        }

        /// <summary>Fachwerk: dark oak posts, sills, rails and braces standing proud of the rendered infill, storey by
        /// storey and up into the gable, framing every opening. Each member goes to the section its middle falls in.</summary>
        static void Framing(Spec s, Model m, Wall wall)
        {
            const float bw = 0.17f, proud = 0.03f;
            float hw = s.W * 0.5f, tanP = MathF.Tan(s.Pitch * MathF.PI / 180f);
            float lo = wall.Gable ? -hw : wall.U0, hi = wall.Gable ? hw : wall.U1;
            void Member(float ub0, float ub1, float ut0, float ut1, float y0, float y1)
            {
                float u = (ub0 + ub1 + ut0 + ut1) * 0.25f, y = (y0 + y1) * 0.5f;
                var g = m.Sec[u < SplitAt(wall.Seam, y) ? wall.SecLo : wall.SecHi];
                Six(g, wall.F, ub0, ub1, ut0, ut1, y0, y1, -0.02f, proud, "beam");
            }
            bool Blocked(float u0, float u1, float y0, float y1)
            {
                foreach (var o in wall.Open) if (u1 > o.U0 - 0.01f && u0 < o.U1 + 0.01f && y1 > o.Y0 + 0.01f && y0 < o.Y1 - 0.01f) return true;
                return false;
            }
            // Storey bands: sill on the plinth, a rail at the upper floor, the wall plate under the eaves.
            var levels = new List<float> { s.Hp };
            if (s.Floor2 > s.Hp + 1f && s.Floor2 < s.WallTop - 1f) levels.Add(s.Floor2);
            levels.Add(s.WallTop - bw);
            for (int st = 0; st + 1 < levels.Count; st++)
            {
                float y0 = levels[st] + bw, y1 = levels[st + 1];
                // Posts: the corners, both sides of each opening in this storey, and fill-in posts about 1.3 m apart.
                var posts = new List<float> { lo + bw * 0.5f, hi - bw * 0.5f };
                foreach (var o in wall.Open) if (o.Y1 > y0 + 0.1f && o.Y0 < y1 - 0.1f) { posts.Add(o.U0 - bw * 0.5f - (o.Cart ? 0.2f : 0f)); posts.Add(o.U1 + bw * 0.5f + (o.Cart ? 0.2f : 0f)); }
                posts.Sort();
                var all = new List<float>();
                for (int i = 0; i + 1 < posts.Count; i++)
                {
                    all.Add(posts[i]);
                    float gap = posts[i + 1] - posts[i];
                    if (Blocked(posts[i] + 0.1f, posts[i + 1] - 0.1f, y0, y1) && gap < 4f) continue;
                    int n = (int)MathF.Round(gap / 1.3f);
                    for (int k = 1; k < n; k++) all.Add(posts[i] + gap * k / n);
                }
                all.Add(posts[^1]);
                all.Sort();
                for (int i = 0; i < all.Count; i++)
                {
                    float u = all[i];
                    if (u < lo || u > hi || Blocked(u - bw * 0.5f, u + bw * 0.5f, y0, y1)) continue;
                    if (i > 0 && u - all[i - 1] < bw * 1.5f) continue;
                    Member(u - bw * 0.5f, u + bw * 0.5f, u - bw * 0.5f, u + bw * 0.5f, y0, y1);
                }
                // Rail at the bottom of the storey, between the posts, broken by doors.
                float ry = levels[st];
                for (int i = 0; i + 1 < all.Count; i++)
                {
                    float a = all[i] - bw * 0.5f, b = all[i + 1] + bw * 0.5f;
                    if (!Blocked(a + bw, b - bw, ry, ry + bw)) Member(a, b, a, b, ry, ry + bw);
                }
                // Window sills and lintels; a mid rail across the blind bays of a tall storey.
                foreach (var o in wall.Open)
                {
                    if (o.Cart || o.Y1 <= y0 || o.Y0 >= y1) continue;
                    if (!o.Door && o.Y0 - bw > y0 + 0.2f) Member(o.U0 - bw, o.U1 + bw, o.U0 - bw, o.U1 + bw, o.Y0 - bw, o.Y0);
                    if (o.Y1 + bw < y1 - 0.2f) Member(o.U0 - bw, o.U1 + bw, o.U0 - bw, o.U1 + bw, o.Y1, o.Y1 + bw);
                }
                float my = (y0 + y1) * 0.5f;
                if (y1 - y0 > 2.2f)
                    for (int i = 0; i + 1 < all.Count; i++)
                    {
                        float a = all[i] + bw * 0.5f, b = all[i + 1] - bw * 0.5f;
                        if (b - a > 0.3f && !Blocked(a, b, my - bw, my + bw)) Member(a, b, a, b, my - bw * 0.5f, my + bw * 0.5f);
                    }
                // Braces in the end bays (and beside cart doors), leaning out from the middle of the wall.
                for (int i = 0; i + 1 < all.Count; i++)
                {
                    float a = all[i] + bw * 0.5f, b = all[i + 1] - bw * 0.5f;
                    bool end = i == 0 || i + 2 == all.Count;
                    bool byCart = false; foreach (var o in wall.Open) if (o.Cart && (MathF.Abs(o.U0 - 0.2f - bw - b) < 0.3f || MathF.Abs(o.U1 + 0.2f + bw - a) < 0.3f)) byCart = true;
                    if (!(end || byCart) || b - a < 0.6f || Blocked(a, b, y0, y1)) continue;
                    bool outLeft = (a + b) * 0.5f < 0f;
                    float bb = bw * 1.15f;
                    if (outLeft) Member(b - bb, b, a, a + bb, y0, y1); else Member(a, a + bb, b - bb, b, y0, y1);
                }
            }
            // Wall plate.
            Member(lo, hi, lo, hi, s.WallTop - bw, s.WallTop);
            if (!wall.Gable) return;
            // Gable: posts up to the rafters, a collar rail half way, braces from the plate.
            float rise = hw * tanP, ycol = s.WallTop + rise * 0.45f;
            float Roof(float u) => s.WallTop + (hw - MathF.Abs(u)) * tanP;
            for (float u = -hw + 1.3f; u < hw - 1.2f; u += 1.3f)
            {
                float uu = MathF.Abs(u) < 0.5f ? 0f : u;
                float top = Roof(MathF.Abs(uu) + bw * 0.5f) - 0.05f;
                if (top - s.WallTop < 0.4f || Blocked(uu - bw * 0.5f, uu + bw * 0.5f, s.WallTop, top)) continue;
                Member(uu - bw * 0.5f, uu + bw * 0.5f, uu - bw * 0.5f, uu + bw * 0.5f, s.WallTop, top);
            }
            float hc = (ycol - s.WallTop) / tanP;
            float cu = hw - hc - bw;
            if (cu > 0.5f)
            {
                for (float a = -cu; a < cu - 0.1f;)
                {
                    float b = MathF.Min(cu, a + 1.3f);
                    if (!Blocked(a, b, ycol, ycol + bw)) Member(a, b, a, b, ycol, ycol + bw);
                    a = b;
                }
            }
        }

        // ------------------------------------------------------------------ roof

        static void BuildRoof(Spec s, Model m, bool col)
        {
            float p = s.Pitch * MathF.PI / 180f, cp = MathF.Cos(p), sp = MathF.Sin(p);
            float x0 = -s.L * 0.5f - s.Verge, x1 = s.L * 0.5f + s.Verge;
            for (int back = 0; back < 2; back++)
            {
                float sz = back == 0 ? -1f : 1f;
                var f = new Frame
                {
                    O = new Vector3(0f, s.WallTop, sz * s.W * 0.5f),
                    A = Vector3.UnitX,
                    B = Vector3.Normalize(new Vector3(0f, sp, -sz * cp)),
                    N = Vector3.Normalize(new Vector3(0f, cp, sz * sp)),
                };
                float v0 = -s.Over / cp, v1 = s.W * 0.5f / cp + s.RoofT * MathF.Tan(p) * 0.5f;
                var seam = Seam(v0, v1, 0.7f);
                foreach (var (ya, yb, sp0) in seam)
                {
                    float split = col ? 0f : sp0;
                    bool eave = MathF.Abs(ya - v0) < 1e-3f;
                    for (int side = 0; side < 2; side++)
                    {
                        int sec = (side == 0 ? 0 : 1) + back * 2;
                        var g = col ? m.Col[sec] : m.Sec[sec];
                        float a = side == 0 ? x0 : split, b = side == 0 ? split : x1;
                        string seamM = col ? "wood" : "wood";
                        Slab(g, f, a, b, a, b, ya, yb, 0f, s.RoofT, "tiles", "wood", side == 0 ? "wood" : seamM, side == 0 ? seamM : "wood", eave ? "wood" : "tiles", "tiles");
                    }
                }
            }
            if (col) return;
            // Ridge: round ridge tiles, each a short taper lapping the next.
            float ry = s.RidgeY + s.RoofT / MathF.Cos(p) - 0.06f;
            var alongX = new Matrix4x4(0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1); // local y along world x
            if (s.Roof == "tiles")
                for (float x = x0; x < x1 - 0.05f; x += 0.36f)
                {
                    float len = MathF.Min(0.4f, x1 - x);
                    var g = m.Sec[x + len * 0.5f < 0f ? 0 : 1].Use("tiles");
                    g.Cyl(Vector3.Zero, len, 0.15f, 0.135f, 10, Tex["tiles"], true, alongX * Matrix4x4.CreateTranslation(x, ry, 0f));
                }
            else
                // Folded zinc ridge capping over sheet roofs, one length per half.
                for (int side = 0; side < 2; side++)
                    for (int back = 0; back < 2; back++)
                    {
                        float sz = back == 0 ? -1f : 1f, a = side == 0 ? x0 : 0f, b = side == 0 ? 0f : x1;
                        var f = new Frame { O = new Vector3(0f, s.RidgeY + s.RoofT / cp, 0f), A = Vector3.UnitX, B = Vector3.Normalize(new Vector3(0f, -sp, sz * cp)), N = Vector3.Normalize(new Vector3(0f, cp, sz * sp)) };
                        Six(m.Sec[side + back * 2], f, a, b, a, b, -0.02f, 0.28f, -0.01f, 0.012f, "zinc");
                    }
            float eaveY = s.WallTop - s.Over * MathF.Tan(p);
            for (int back = 0; back < 2; back++)
            {
                float sz = back == 0 ? -1f : 1f;
                var f = new Frame
                {
                    O = new Vector3(0f, s.WallTop, sz * s.W * 0.5f), A = Vector3.UnitX,
                    B = Vector3.Normalize(new Vector3(0f, sp, -sz * cp)), N = Vector3.Normalize(new Vector3(0f, cp, sz * sp)),
                };
                float v0 = -s.Over / cp, v1 = s.W * 0.5f / cp + s.RoofT * MathF.Tan(p) * 0.5f;
                float z = sz * (s.W * 0.5f + s.Over);
                for (int side = 0; side < 2; side++)
                {
                    float a = side == 0 ? x0 : 0f, b = side == 0 ? 0f : x1;
                    var sec = m.Sec[side + back * 2];
                    // Fascia board along the eave.
                    Box(sec, new Vector3(a, eaveY - 0.2f, MathF.Min(z, z - sz * 0.04f)), new Vector3(b, eaveY + 0.05f, MathF.Max(z, z - sz * 0.04f)), "timber");
                    // Barge board up the gable edge.
                    float ue = side == 0 ? x0 : x1, du = side == 0 ? -0.035f : 0.035f;
                    Slab(sec, f, MathF.Min(ue, ue + du), MathF.Max(ue, ue + du), MathF.Min(ue, ue + du), MathF.Max(ue, ue + du), v0, v1 - 0.05f, -0.16f, s.RoofT + 0.03f, "timber", "timber", "timber", "timber", "timber", "timber");
                    if (!s.Gutters) continue;
                    // Half-round zinc gutter on brackets, falling to a downpipe at the corner.
                    var gutter = new List<Vector2>();
                    const float R = 0.075f, r = 0.066f;
                    for (int k = 0; k <= 8; k++) { float t = MathF.PI + k * MathF.PI / 8; gutter.Add(new Vector2(MathF.Cos(t) * R, MathF.Sin(t) * R)); }
                    for (int k = 8; k >= 0; k--) { float t = MathF.PI + k * MathF.PI / 8; gutter.Add(new Vector2(MathF.Cos(t) * r, MathF.Sin(t) * r)); }
                    float gz = z + sz * 0.07f, gy = eaveY - 0.08f;
                    var lay = new Matrix4x4(0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1) * Matrix4x4.CreateTranslation(0f, gy, gz);
                    sec.Use("zinc").Extrude(gutter, a + (side == 0 ? 0.05f : 0f), b - (side == 1 ? 0.05f : 0f), Tex["zinc"], lay);
                    float px = side == 0 ? -s.L * 0.5f + 0.18f : s.L * 0.5f - 0.18f, wallZ = sz * (s.W * 0.5f + 0.08f);
                    var top = new Vector3(px, gy - 0.05f, gz); var bend = new Vector3(px, gy - 0.3f, gz); var meet = new Vector3(px, gy - 0.3f - MathF.Abs(gz - wallZ) * 0.9f, wallZ);
                    Pipe(sec, top, bend, 0.045f); Pipe(sec, bend, meet, 0.045f); Pipe(sec, meet, new Vector3(px, s.Hp - 0.25f, wallZ), 0.045f);
                    for (float by = s.Hp + 0.8f; by < meet.Y - 0.3f; by += 1.8f) // pipe clips into the wall
                        Box(sec, new Vector3(px - 0.06f, by, MathF.Min(wallZ, wallZ - sz * 0.08f)), new Vector3(px + 0.06f, by + 0.03f, MathF.Max(wallZ, wallZ - sz * 0.08f)), "zinc");
                    Pipe(sec, new Vector3(px, s.Hp - 0.25f, wallZ), new Vector3(px, s.Hp - 0.3f, wallZ + sz * 0.16f), 0.045f); // shoe
                }
            }
        }

        /// <summary>A zinc pipe from a to b.</summary>
        static void Pipe(RoadProps.Geo g, Vector3 a, Vector3 b, float r)
        {
            var up = Vector3.Normalize(b - a);
            var side = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var fwd = Vector3.Cross(side, up);
            var M = new Matrix4x4(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, fwd.X, fwd.Y, fwd.Z, 0, a.X, a.Y, a.Z, 1);
            g.Use("zinc").Cyl(Vector3.Zero, Vector3.Distance(a, b) + r * 0.6f, r, r, 10, Tex["zinc"], true, M);
        }

        // ------------------------------------------------------------------ collision

        /// <summary>
        /// Each section's collider as convex parts (one usemtl part each, the loader makes each a convex collider): the
        /// halves of the long walls, the side wall half with its half gable, the roof slab, the floors and the chimney.
        /// The shape follows the model, roof pitch included, so shells and blasts meet the house where it is drawn.
        /// </summary>
        static void BuildCol(Spec s, Model m)
        {
            int[] n = new int[4];
            string c = "";
            // P names the next part and makes it current; the face materials passed after it (c) are read later, so they are that part too.
            RoadProps.Geo P(int sec) { c = "part" + n[sec]++; return m.Col[sec].Use(c); }
            float hl = s.L * 0.5f, hw = s.W * 0.5f;
            var fr = new Frame { O = new Vector3(0, 0, -hw), A = Vector3.UnitX, B = Vector3.UnitY, N = -Vector3.UnitZ };
            var bk = new Frame { O = new Vector3(0, 0, hw), A = Vector3.UnitX, B = Vector3.UnitY, N = Vector3.UnitZ };
            var lf = new Frame { O = new Vector3(-hl, 0, 0), A = Vector3.UnitZ, B = Vector3.UnitY, N = -Vector3.UnitX };
            var rt = new Frame { O = new Vector3(hl, 0, 0), A = Vector3.UnitZ, B = Vector3.UnitY, N = Vector3.UnitX };
            void Rect(int sec, Frame f, float u0, float u1) => Slab(P(sec), f, u0, u1, u0, u1, s.Hp, s.WallTop, -s.T, 0f, c, c, c, c, c, c);
            Rect(0, fr, -hl, 0f); Rect(1, fr, 0f, hl); Rect(2, bk, -hl, 0f); Rect(3, bk, 0f, hl);
            float top = s.RidgeY - 0.05f, ht = GableHalf(s, top);
            foreach (var (f, lo, hi) in new[] { (lf, 0, 2), (rt, 1, 3) })
            {
                Rect(lo, f, -hw + s.T, 0f); Rect(hi, f, 0f, hw - s.T);
                Slab(P(lo), f, -hw + s.T, 0f, -ht, 0f, s.WallTop, top, -s.T, 0f, c, c, c, c, c, c);
                Slab(P(hi), f, 0f, hw - s.T, 0f, ht, s.WallTop, top, -s.T, 0f, c, c, c, c, c, c);
            }
            float p = s.Pitch * MathF.PI / 180f, cp = MathF.Cos(p), sp = MathF.Sin(p);
            float x0 = -hl - s.Verge, x1 = hl + s.Verge;
            for (int back = 0; back < 2; back++)
            {
                float sz = back == 0 ? -1f : 1f;
                var f = new Frame { O = new Vector3(0f, s.WallTop, sz * hw), A = Vector3.UnitX, B = Vector3.Normalize(new Vector3(0f, sp, -sz * cp)), N = Vector3.Normalize(new Vector3(0f, cp, sz * sp)) };
                float v0 = -s.Over / cp, v1 = hw / cp + s.RoofT * MathF.Tan(p) * 0.5f;
                Slab(P(back * 2), f, x0, 0f, x0, 0f, v0, v1, 0f, s.RoofT, c, c, c, c, c, c);
                Slab(P(1 + back * 2), f, 0f, x1, 0f, x1, v0, v1, 0f, s.RoofT, c, c, c, c, c, c);
            }
            for (int q = 0; q < 4; q++)
            {
                float xa = (q & 1) == 0 ? -hl + s.T : 0f, xb = (q & 1) == 0 ? 0f : hl - s.T;
                float za = (q & 2) == 0 ? -hw + s.T : 0f, zb = (q & 2) == 0 ? 0f : hw - s.T;
                foreach (float fy in s.Attic ? new[] { s.Floor2, s.WallTop - 0.05f } : new[] { s.Floor2 })
                    if (fy > s.Hp + 0.5f) Box(P(q), new Vector3(xa, fy - 0.22f, za), new Vector3(xb, fy, zb), c);
            }
            if (s.Chimney is (float cx, float cz))
            {
                int q = (cx > 0 ? 1 : 0) + (cz > 0 ? 2 : 0);
                Box(P(q), new Vector3(cx - 0.34f, s.WallTop - 0.4f, cz - 0.34f), new Vector3(cx + 0.34f, s.RidgeY + 1.05f, cz + 0.34f), c);
            }
        }

        // ------------------------------------------------------------------ house

        static Model Build(Spec s)
        {
            rng = new Random(s.Seed);
            var m = new Model();
            float hl = s.L * 0.5f, hw = s.W * 0.5f;
            Wall W(Vector3 o, Vector3 a, Vector3 n, float u0, float u1, bool gable, int lo, int hi) =>
                new Wall { F = new Frame { O = o, A = a, B = Vector3.UnitY, N = n }, U0 = u0, U1 = u1, Gable = gable, SecLo = lo, SecHi = hi };
            var front = W(new Vector3(0, 0, -hw), Vector3.UnitX, -Vector3.UnitZ, -hl, hl, false, 0, 1);
            var back = W(new Vector3(0, 0, hw), Vector3.UnitX, Vector3.UnitZ, -hl, hl, false, 2, 3);
            var left = W(new Vector3(-hl, 0, 0), Vector3.UnitZ, -Vector3.UnitX, -hw + s.T, hw - s.T, true, 0, 2);
            var right = W(new Vector3(hl, 0, 0), Vector3.UnitZ, Vector3.UnitX, -hw + s.T, hw - s.T, true, 1, 3);
            s.Openings(s, front, back, left, right);
            foreach (var w in new[] { front, back, left, right })
            {
                w.Seam = Seam(s.Hp, w.Gable ? s.RidgeY : s.WallTop, 0.6f);
                BuildWall(s, m, w, false);
            }
            BuildRoof(s, m, false);
            BuildCol(s, m);
            // Plinth: rubble stone, always standing, with a stone drip course on top; the ground floor is its top.
            Box(m.Root, new Vector3(-hl - 0.06f, -0.45f, -hw - 0.06f), new Vector3(hl + 0.06f, s.Hp - 0.06f, hw + 0.06f), "stone");
            Box(m.Root, new Vector3(-hl - 0.09f, s.Hp - 0.06f, -hw - 0.09f), new Vector3(hl + 0.09f, s.Hp, hw + 0.09f), "trim");
            // Upper floor and attic floor per quadrant (plank top, plaster ceiling).
            for (int q = 0; q < 4; q++)
            {
                float xa = (q & 1) == 0 ? -hl + s.T : 0f, xb = (q & 1) == 0 ? 0f : hl - s.T;
                float za = (q & 2) == 0 ? -hw + s.T : 0f, zb = (q & 2) == 0 ? 0f : hw - s.T;
                foreach (float fy in s.Attic ? new[] { s.Floor2, s.WallTop - 0.05f } : new[] { s.Floor2 })
                {
                    if (fy <= s.Hp + 0.5f) continue;
                    var f = new Frame { O = Vector3.Zero, A = Vector3.UnitX, B = Vector3.UnitY, N = -Vector3.UnitZ };
                    Slab(m.Sec[q], f, xa, xb, xa, xb, fy - 0.22f, fy, -zb, -za, "plaster", "plaster", "brick", "brick", "plaster", "wood");
                }
            }
            if (s.Chimney is (float cx, float cz))
            {
                int q = (cx > 0 ? 1 : 0) + (cz > 0 ? 2 : 0);
                Box(m.Sec[q], new Vector3(cx - 0.28f, s.WallTop - 0.4f, cz - 0.28f), new Vector3(cx + 0.28f, s.RidgeY + 0.95f, cz + 0.28f), "brick");
                Box(m.Sec[q], new Vector3(cx - 0.34f, s.RidgeY + 0.95f, cz - 0.34f), new Vector3(cx + 0.34f, s.RidgeY + 1.05f, cz + 0.34f), "concrete");
            }
            for (int q = 0; q < 4; q++) { Rubble(s, m, q); Debris(s, m, q, new[] { front, back, left, right }); }
            return m;
        }

        // ------------------------------------------------------------------ rubble and debris

        static float Hash(int x, int z, int seed)
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + seed * 362437);
            h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
            return (h & 0xffffff) / (float)0xffffff;
        }

        static float Noise(float x, float z, int seed)
        {
            int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
            float fx = x - ix, fz = z - iz; fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            float a = Hash(ix, iz, seed), b = Hash(ix + 1, iz, seed), c = Hash(ix, iz + 1, seed), d = Hash(ix + 1, iz + 1, seed);
            return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fz;
        }

        /// <summary>The fallen quadrant: a mound of brick rubble spilling outward, with slabs of wall, roof and timber in it.</summary>
        static void Rubble(Spec s, Model m, int q)
        {
            var g = m.Rub[q];
            float hl = s.L * 0.5f, hw = s.W * 0.5f;
            float sx = (q & 1) == 0 ? -1f : 1f, sz = (q & 2) == 0 ? -1f : 1f;
            float cx = sx * hl * 0.5f, cz = sz * hw * 0.5f;
            float rx = hl * 0.5f + 1.9f, rz = hw * 0.5f + 1.9f, peak = MathF.Min(2.6f, 0.9f + s.He * 0.28f);
            float xa = cx - rx, xb = cx + rx, za = cz - rz, zb = cz + rz;
            const float step = 0.4f;
            int nx = (int)MathF.Ceiling((xb - xa) / step), nz = (int)MathF.Ceiling((zb - za) / step);
            float H(float x, float z)
            {
                // Peak toward the house's own corner side, spilling outward; inner edge stays at the seam.
                float dx = (x - (cx + sx * 0.6f)) / rx, dz = (z - (cz + sz * 0.6f)) / rz;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                float body = MathF.Max(0f, 1f - d * d);
                float n = Noise(x * 1.3f, z * 1.3f, s.Seed + q) * 0.6f + Noise(x * 4f, z * 4f, s.Seed + q + 9) * 0.4f;
                return s.Hp * 0.6f + body * peak * (0.7f + 0.6f * n) - (1f - body) * 0.25f;
            }
            var idx = new int[nx + 1, nz + 1];
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= nz; k++)
                {
                    float x = xa + (xb - xa) * i / nx, z = za + (zb - za) * k / nz;
                    float y = H(x, z);
                    var n = Vector3.Normalize(new Vector3(H(x - 0.1f, z) - H(x + 0.1f, z), 0.2f, H(x, z - 0.1f) - H(x, z + 0.1f)));
                    g.Use("rubble");
                    idx[i, k] = g.V(new Vector3(x, y, z), n, new Vector2(x, z) / Tex["rubble"]);
                }
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    int a = idx[i, k], b = idx[i + 1, k], c = idx[i + 1, k + 1], d = idx[i, k + 1];
                    g.Tri(a, b, c, Vector3.UnitY); g.Tri(a, c, d, Vector3.UnitY);
                }
            // Slabs lying in the pile.
            var flat = new Frame { O = Vector3.Zero, A = Vector3.UnitX, B = Vector3.UnitZ, N = Vector3.UnitY };
            for (int k = 0; k < 9; k++)
            {
                float x = cx + R(-rx, rx) * 0.6f, z = cz + R(-rz, rz) * 0.6f, y = H(x, z);
                float yaw = R(0f, MathF.Tau), tilt = R(-0.45f, 0.45f);
                var rot = Matrix4x4.CreateRotationX(tilt) * Matrix4x4.CreateRotationY(yaw);
                var f = new Frame { O = new Vector3(x, y - 0.1f, z), A = Vector3.TransformNormal(Vector3.UnitX, rot), B = Vector3.TransformNormal(Vector3.UnitZ, rot), N = Vector3.TransformNormal(Vector3.UnitY, rot) };
                int kind = k % 3;
                float a = R(0.5f, 1.3f), b = R(0.4f, 0.9f);
                if (kind == 0) Slab(g, f, -a / 2, a / 2, -a / 2, a / 2, -b / 2, b / 2, 0f, s.T, "plaster", "plaster", "brick", "brick", "brick", "brick", new Vector3(0.08f, 0.08f, 0.02f), k + q * 31);
                else if (kind == 1) Slab(g, f, -a / 2, a / 2, -a / 2, a / 2, -b / 2, b / 2, 0f, 0.18f, "tiles", "wood", "wood", "wood", "wood", "wood", new Vector3(0.05f, 0.05f, 0.02f), k + q * 31);
                else Slab(g, f, -a * 1.4f, a * 1.4f, -a * 1.4f, a * 1.4f, -0.09f, 0.09f, 0f, 0.16f, "wood", "wood", "wood", "wood", "wood", "wood"); // a beam
            }
        }

        /// <summary>Loose chunks: pieces of this quadrant's walls (inside the wall, hidden until it falls) and of its roof.</summary>
        static void Debris(Spec s, Model m, int q, Wall[] walls)
        {
            var placed = new List<Vector3>();
            int made = 0, guard = 0;
            while (made < 6 && guard++ < 200)
            {
                var w = walls[rng.Next(4)];
                bool lo = w.SecLo == q, hi = w.SecHi == q;
                if (!lo && !hi) continue;
                float a = R(0.55f, 1.15f), b = R(0.45f, 0.85f);
                float u = lo ? R(w.U0 + a, -0.9f) : R(0.9f, w.U1 - a);
                float v = R(s.Hp + 0.7f, s.WallTop - b - 0.1f);
                var p = w.F.P(u, v, 0f);
                bool clash = false; foreach (var o in placed) if (Vector3.Distance(o, p) < 1.25f) clash = true;
                if (clash) continue;
                placed.Add(p);
                var g = new RoadProps.Geo();
                Slab(g, w.F, u - a / 2, u + a / 2, u - a / 2, u + a / 2, v - b / 2, v + b / 2, -s.T + 0.02f, -0.02f, "plaster", "plaster", "brick", "brick", "brick", "brick", new Vector3(0.09f, 0.07f, 0f), made + q * 17);
                m.Deb[q].Add(g);
                made++;
            }
            // Two roof pieces: tiles on their battens.
            float pr = s.Pitch * MathF.PI / 180f, cp = MathF.Cos(pr), sp = MathF.Sin(pr);
            float sz = (q & 2) == 0 ? -1f : 1f, sx = (q & 1) == 0 ? -1f : 1f;
            var f = new Frame { O = new Vector3(0f, s.WallTop, sz * s.W * 0.5f), A = Vector3.UnitX, B = Vector3.Normalize(new Vector3(0f, sp, -sz * cp)), N = Vector3.Normalize(new Vector3(0f, cp, sz * sp)) };
            for (int k = 0; k < 2; k++)
            {
                float u = sx * R(1.2f, s.L * 0.5f - 1f), v = R(0.6f, s.W * 0.5f / cp - 1f);
                var g = new RoadProps.Geo();
                Slab(g, f, u - 0.55f, u + 0.55f, u - 0.55f, u + 0.55f, v - 0.4f + k * 0.0f, v + 0.4f, 0.02f, s.RoofT - 0.02f, "tiles", "wood", "wood", "wood", "wood", "wood", new Vector3(0.06f, 0.06f, 0f), 99 + k + q * 5);
                m.Deb[q].Add(g);
            }
        }

        // ------------------------------------------------------------------ the houses

        static readonly Spec[] Houses =
        {
            // Two-storey village house: rendered, steep gable roof, chimney.
            new Spec
            {
                File = "MeadowHouse_02", Seed = 2101, Plaster = "ochre", L = 11f, W = 8.6f, Hp = 0.5f, He = 5.6f, Pitch = 45f, Floor2 = 3.4f, Chimney = (2.6f, 0.9f),
                Openings = (s, front, back, left, right) =>
                {
                    float g0 = s.Hp + 0.9f, g1 = g0 + 1.25f, u0 = s.Floor2 + 0.85f, u1 = u0 + 1.25f;
                    foreach (float x in new[] { -3.9f, -1.7f, 3.9f }) front.Open.Add(new Opening { U0 = x - 0.5f, U1 = x + 0.5f, Y0 = g0, Y1 = g1 });
                    front.Open.Add(new Opening { U0 = 1.2f, U1 = 2.25f, Y0 = s.Hp, Y1 = s.Hp + 2.15f, Door = true });
                    foreach (float x in new[] { -3.9f, -1.7f, 1.7f, 3.9f }) { front.Open.Add(new Opening { U0 = x - 0.5f, U1 = x + 0.5f, Y0 = u0, Y1 = u1 }); back.Open.Add(new Opening { U0 = x - 0.5f, U1 = x + 0.5f, Y0 = u0, Y1 = u1 }); }
                    foreach (float x in new[] { -3.9f, -1.7f, 3.9f }) back.Open.Add(new Opening { U0 = x - 0.5f, U1 = x + 0.5f, Y0 = g0, Y1 = g1 });
                    back.Open.Add(new Opening { U0 = 1.4f, U1 = 2.0f, Y0 = g0 + 0.55f, Y1 = g1, Shutters = false });
                    foreach (var w in new[] { left, right })
                    {
                        foreach (float z in new[] { -1.9f, 1.9f }) { w.Open.Add(new Opening { U0 = z - 0.5f, U1 = z + 0.5f, Y0 = g0, Y1 = g1 }); w.Open.Add(new Opening { U0 = z - 0.5f, U1 = z + 0.5f, Y0 = u0, Y1 = u1 }); }
                        foreach (float z in new[] { -1.35f, 1.35f }) w.Open.Add(new Opening { U0 = z - 0.32f, U1 = z + 0.32f, Y0 = s.WallTop + 0.55f, Y1 = s.WallTop + 1.4f, Shutters = false });
                    }
                },
            },
            // One-and-a-half-storey cottage: low eaves, rooms in the roof lit from the gables.
            new Spec
            {
                File = "MeadowHouse_03", Seed = 3307, L = 9.4f, W = 7.6f, Hp = 0.45f, He = 3.4f, Pitch = 48f, Floor2 = 3.15f, Chimney = (-2.2f, -0.8f),
                Openings = (s, front, back, left, right) =>
                {
                    float g0 = s.Hp + 0.85f, g1 = g0 + 1.2f;
                    foreach (float x in new[] { -3.3f, -1.6f, 3.3f }) front.Open.Add(new Opening { U0 = x - 0.48f, U1 = x + 0.48f, Y0 = g0, Y1 = g1 });
                    front.Open.Add(new Opening { U0 = 1.1f, U1 = 2.1f, Y0 = s.Hp, Y1 = s.Hp + 2.1f, Door = true });
                    foreach (float x in new[] { -3.3f, -1.6f, 3.3f }) back.Open.Add(new Opening { U0 = x - 0.48f, U1 = x + 0.48f, Y0 = g0, Y1 = g1 });
                    foreach (var w in new[] { left, right })
                    {
                        foreach (float z in new[] { -1.7f, 1.7f }) w.Open.Add(new Opening { U0 = z - 0.48f, U1 = z + 0.48f, Y0 = g0, Y1 = g1 });
                        foreach (float z in new[] { -1.4f, 1.4f }) w.Open.Add(new Opening { U0 = z - 0.42f, U1 = z + 0.42f, Y0 = s.WallTop + 0.7f, Y1 = s.WallTop + 1.85f });
                    }
                },
            },
            // Hessian Fachwerk barn: oak frame over white render, cart doors through the threshing floor, hay loft above
            // with a loading door in the gable, small stable windows.
            new Spec
            {
                File = "MeadowBarn_01", Seed = 4411, L = 16f, W = 10f, Hp = 0.4f, He = 5.4f, Pitch = 48f, Floor2 = 3.6f, Fachwerk = true, Attic = false, Gutters = false, Over = 0.55f,
                Openings = (s, front, back, left, right) =>
                {
                    front.Open.Add(new Opening { U0 = -1.9f, U1 = 1.9f, Y0 = s.Hp, Y1 = s.Hp + 3.0f, Cart = true });
                    front.Open.Add(new Opening { U0 = 4.6f, U1 = 5.6f, Y0 = s.Hp, Y1 = s.Hp + 2.0f, Door = true });
                    foreach (float x in new[] { -6.2f, -4.4f, 6.9f }) front.Open.Add(new Opening { U0 = x - 0.35f, U1 = x + 0.35f, Y0 = s.Hp + 1.5f, Y1 = s.Hp + 2.1f, Shutters = false });
                    back.Open.Add(new Opening { U0 = -1.9f, U1 = 1.9f, Y0 = s.Hp, Y1 = s.Hp + 3.0f, Cart = true });
                    foreach (float x in new[] { -5.5f, 5.5f }) back.Open.Add(new Opening { U0 = x - 0.35f, U1 = x + 0.35f, Y0 = s.Hp + 1.5f, Y1 = s.Hp + 2.1f, Shutters = false });
                    left.Open.Add(new Opening { U0 = -0.7f, U1 = 0.7f, Y0 = s.WallTop + 0.3f, Y1 = s.WallTop + 1.9f, Cart = true });
                    right.Open.Add(new Opening { U0 = -2.6f, U1 = -1.8f, Y0 = s.Hp + 1.4f, Y1 = s.Hp + 2.1f, Shutters = false });
                    right.Open.Add(new Opening { U0 = 1.8f, U1 = 2.6f, Y0 = s.Hp + 1.4f, Y1 = s.Hp + 2.1f, Shutters = false });
                },
            },
            // Brick cow stable with a hay loft in the roof: low walls, a row of small windows, two stable doors.
            new Spec
            {
                File = "MeadowStable_01", Seed = 5203, Plaster = "brick", Core = "brick", L = 15f, W = 7.4f, Hp = 0.3f, He = 3.1f, Pitch = 42f, Floor2 = 0f, Bands = false,
                Openings = (s, front, back, left, right) =>
                {
                    foreach (float x in new[] { -3.6f, 4.0f }) front.Open.Add(new Opening { U0 = x - 0.65f, U1 = x + 0.65f, Y0 = s.Hp, Y1 = s.Hp + 2.25f, Cart = true });
                    foreach (float x in new[] { -6.2f, -1.5f, 0.6f, 1.9f, 6.3f }) front.Open.Add(new Opening { U0 = x - 0.45f, U1 = x + 0.45f, Y0 = s.Hp + 1.55f, Y1 = s.Hp + 2.2f, Shutters = false });
                    foreach (float x in new[] { -6.2f, -4.2f, -2.2f, 2.2f, 4.2f, 6.2f }) back.Open.Add(new Opening { U0 = x - 0.45f, U1 = x + 0.45f, Y0 = s.Hp + 1.55f, Y1 = s.Hp + 2.2f, Shutters = false });
                    left.Open.Add(new Opening { U0 = -0.6f, U1 = 0.6f, Y0 = s.WallTop + 0.35f, Y1 = s.WallTop + 1.65f, Cart = true });
                    right.Open.Add(new Opening { U0 = -0.4f, U1 = 0.4f, Y0 = s.WallTop + 0.6f, Y1 = s.WallTop + 1.3f, Shutters = false });
                },
            },
            // Barracks hut as on a Bundeswehr training area: board walls, low sheet roof, a row of windows, two doors and
            // a stove chimney.
            new Spec
            {
                File = "MeadowHut_01", Seed = 6619, Plaster = "boards", Core = "timber", Roof = "corr", L = 18f, W = 7f, Hp = 0.55f, He = 2.7f, Pitch = 18f, Floor2 = 0f, T = 0.16f, RoofT = 0.16f, Over = 0.5f, Verge = 0.3f, Bands = false, Chimney = (3.5f, 0.9f),
                Openings = (s, front, back, left, right) =>
                {
                    foreach (float x in new[] { -5.0f, 5.6f }) front.Open.Add(new Opening { U0 = x - 0.5f, U1 = x + 0.5f, Y0 = s.Hp, Y1 = s.Hp + 2.05f, Door = true });
                    foreach (float x in new[] { -7.6f, -3.1f, -1.5f, 0.1f, 1.7f, 3.3f, 7.6f }) front.Open.Add(new Opening { U0 = x - 0.55f, U1 = x + 0.55f, Y0 = s.Hp + 0.95f, Y1 = s.Hp + 2.05f, Shutters = false });
                    foreach (float x in new[] { -7.6f, -5.4f, -3.2f, -1f, 1.2f, 3.4f, 5.6f, 7.6f }) back.Open.Add(new Opening { U0 = x - 0.55f, U1 = x + 0.55f, Y0 = s.Hp + 0.95f, Y1 = s.Hp + 2.05f, Shutters = false });
                    left.Open.Add(new Opening { U0 = -0.5f, U1 = 0.5f, Y0 = s.Hp, Y1 = s.Hp + 2.05f, Door = true });
                    right.Open.Add(new Opening { U0 = -1.6f, U1 = -0.6f, Y0 = s.Hp + 0.95f, Y1 = s.Hp + 2.05f, Shutters = false });
                    right.Open.Add(new Opening { U0 = 0.6f, U1 = 1.6f, Y0 = s.Hp + 0.95f, Y1 = s.Hp + 2.05f, Shutters = false });
                },
            },
            // Depot warehouse: rendered block walls on a concrete plinth, shallow corrugated roof, two steel sliding doors,
            // high strip windows.
            new Spec
            {
                File = "MeadowWarehouse_01", Seed = 7727, Plaster = "grey", Core = "brick", Roof = "corr", L = 24f, W = 12f, Hp = 0.35f, He = 5.2f, Pitch = 14f, Floor2 = 0f, Attic = false, Bands = false, Over = 0.4f, Verge = 0.25f, RoofT = 0.18f,
                Openings = (s, front, back, left, right) =>
                {
                    foreach (float x in new[] { -6f, 6f }) front.Open.Add(new Opening { U0 = x - 2.1f, U1 = x + 2.1f, Y0 = s.Hp, Y1 = s.Hp + 4.2f, Cart = true, Sliding = true, Leaf = "corr" });
                    front.Open.Add(new Opening { U0 = -0.5f, U1 = 0.5f, Y0 = s.Hp, Y1 = s.Hp + 2.1f, Door = true });
                    foreach (float x in new[] { -10.5f, -1.6f, 1.6f, 10.5f }) front.Open.Add(new Opening { U0 = x - 0.9f, U1 = x + 0.9f, Y0 = s.WallTop - 1.3f, Y1 = s.WallTop - 0.5f, Shutters = false });
                    for (float x = -10f; x <= 10.1f; x += 3.3333f) back.Open.Add(new Opening { U0 = x - 1.1f, U1 = x + 1.1f, Y0 = s.WallTop - 1.3f, Y1 = s.WallTop - 0.5f, Shutters = false });
                    left.Open.Add(new Opening { U0 = -1.6f, U1 = 1.6f, Y0 = s.Hp, Y1 = s.Hp + 3.6f, Cart = true, Sliding = true, Leaf = "corr" });
                    foreach (float z in new[] { -3.6f, 3.6f }) right.Open.Add(new Opening { U0 = z - 1f, U1 = z + 1f, Y0 = s.WallTop - 1.3f, Y1 = s.WallTop - 0.5f, Shutters = false });
                },
            },
        };

        // ------------------------------------------------------------------ output

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var atlas = MakeAtlas(src);
            atlas.Write(outDir);
            var built = new List<(Spec, Model)>();
            foreach (var s in Houses)
            {
                curMap = Remap(s);
                var m = Build(s);
                var remap = Remap(s);
                RoadProps.Geo B(RoadProps.Geo g) => atlas.Bake(g, remap);
                var baked = new Model();
                baked.Root.Absorb(B(m.Root));
                for (int q = 0; q < 4; q++)
                {
                    baked.Sec[q].Absorb(B(m.Sec[q])); baked.Rub[q].Absorb(B(m.Rub[q])); baked.Col[q].Absorb(m.Col[q]);
                    foreach (var d in m.Deb[q]) baked.Deb[q].Add(B(d));
                }
                built.Add((s, baked));
                string mtl = s.File + ".mtl";
                atlas.WriteMtl(Path.Combine(outDir, mtl));
                void W(RoadProps.Geo g, string name) { g.WriteObj(Path.Combine(outDir, name + ".obj"), mtl); }
                W(baked.Root, s.File);
                int tris = 0, parts = 0;
                for (int q = 0; q < 4; q++)
                {
                    W(baked.Sec[q], $"{s.File}@section{q}"); W(baked.Col[q], $"{s.File}@section{q}_col"); W(baked.Rub[q], $"{s.File}@rubble{q}");
                    for (int k = 0; k < baked.Deb[q].Count; k++) W(baked.Deb[q][k], $"{s.File}@debris{q}_{k}");
                    foreach (var t in baked.Sec[q].Tris) tris += t.Count / 3;
                    parts += baked.Col[q].Mats.Count;
                }
                var (mn, mx) = baked.Col[0].Bounds();
                Console.WriteLine($"{s.File}: {s.L} x {s.W} m, ridge {s.RidgeY:0.0} m, sections {tris} tris, {parts} convex collider parts, debris {baked.Deb[0].Count + baked.Deb[1].Count + baked.Deb[2].Count + baked.Deb[3].Count}");
            }
            File.WriteAllText(Path.Combine(outDir, "Houses.txt"),
                "Generated by Prerender houses, one texture atlas (HouseAtlas). Textures CC0 1.0: Poly Haven white_stucco, clay_roof_tiles_02, " +
                "old_stone_wall, red_brick, worn_planks, rough_wood, wood_shutter, rough_pine_door; ambientCG Ground111, Metal037.\r\n");
            if (preview != null) Preview(built, atlas, outDir, preview);
        }

        // ------------------------------------------------------------------ preview

        static void Preview(List<(Spec s, Model m)> built, Atlases.Atlas atlas, string outDir, string preview)
        {
            Directory.CreateDirectory(preview);
            var mats = new List<Lit.LitMaterial> { atlas.Lit(outDir) }; var index = new Dictionary<string, int> { ["atlas"] = 0 };
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("8fa3b5"), bottom = V.Hex("4b5560");
            Lit.LitMesh Join(params RoadProps.Geo[] gs)
            {
                var all = new Lit.LitMesh();
                foreach (var g in gs) { var lm = g.ToLit(index); all.P.AddRange(lm.P); all.N.AddRange(lm.N); all.UV.AddRange(lm.UV); all.Material.AddRange(lm.Material); }
                return all;
            }
            foreach (var (s, m) in built)
            {
                var whole = Join(m.Root, m.Sec[0], m.Sec[1], m.Sec[2], m.Sec[3]);
                cells.Add((s.File, $"{s.L} x {s.W} m, ridge {s.RidgeY:0.0} m", Lit.LitRenderer.Render(whole, mats, new Lit.LitView(new Vector3(-0.75f, 0.35f, -0.65f)), 560, 560, top, bottom)));
                cells.Add((s.File + " back", "gable, back", Lit.LitRenderer.Render(whole, mats, new Lit.LitView(new Vector3(0.8f, 0.3f, 0.6f)), 560, 560, top, bottom)));
                cells.Add((s.File + " close", "door, windows, gutter", Lit.LitRenderer.Render(whole, mats, new Lit.LitView(new Vector3(-0.45f, 0.15f, -0.9f), 2.6f, new Vector3(1f, 2.2f, -s.W * 0.5f)), 560, 560, top, bottom)));
                var gone = new List<RoadProps.Geo> { m.Root, m.Sec[0], m.Sec[2], m.Sec[3], m.Rub[1] }; gone.AddRange(m.Deb[1]);
                cells.Add((s.File + " one down", "front right quadrant collapsed", Lit.LitRenderer.Render(Join(gone.ToArray()), mats, new Lit.LitView(new Vector3(0.7f, 0.4f, -0.7f)), 560, 560, top, bottom)));
                var clay = new List<Lit.LitMaterial> { Lit.LitMaterial.Flat("col", 0.75f, 0.55f, 0.35f, 0f, 0.3f) };
                var cols = new Lit.LitMesh();
                foreach (var g in new[] { m.Col[0], m.Col[1], m.Col[2], m.Col[3] })
                {
                    var ix = new Dictionary<string, int>(); foreach (var name in g.Mats) ix[name] = 0;
                    var lm = g.ToLit(ix); cols.P.AddRange(lm.P); cols.N.AddRange(lm.N); cols.UV.AddRange(lm.UV); cols.Material.AddRange(lm.Material);
                }
                var (mn, mx) = m.Sec[0].Bounds(); float rad = (mx - mn).Length();
                cells.Add((s.File + " collider", "convex parts, same view", Lit.LitRenderer.Render(cols, clay, new Lit.LitView(new Vector3(-0.75f, 0.35f, -0.65f)), 560, 560, top, bottom)));
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "houses.png"), "Village houses (generated, one atlas, CC0 scans)", cells, 5);
        }
    }
}
