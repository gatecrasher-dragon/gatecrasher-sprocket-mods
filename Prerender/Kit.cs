using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Numerics;
using Prerender.Road;
using Geo = Prerender.Road.RoadProps.Geo;

namespace Prerender.Kit
{
    // The Meadow kit: Cold War inner-German-border dressing on one atlas (KitAtlas) plus a cut-out chain-link texture.
    //   Military:  MeadowLinkFence_01 (3 m chain-link bay on concrete posts, barbed wire outrigger), its post and wreck;
    //              MeadowWatchtower_01 (concrete tower with an octagonal cab); MeadowBarrier_01 (concrete road block);
    //              MeadowCrates_01/_02 (ammunition box stacks); MeadowSandbags_01 (horseshoe position);
    //              MeadowSandbagWall_01 (3 m straight wall); MeadowTrench_01 / MeadowTrenchEnd_01 (4 m revetted trench
    //              run along +z, floor 1.7 m down, sandbag parapet and spoil; the map cuts the ground under it).
    //   Village:   MeadowStoneWall_01 (3 m dry stone wall bay), MeadowWell_01, MeadowShrine_01 (sandstone Bildstock),
    //              MeadowBales_01 (square bale stack), MeadowWoodpile_01, MeadowLamp_01 (concrete street lamp),
    //              MeadowSign_01 (Ortstafel), MeadowSign_02 (finger post), MeadowSign_03 (tank crossing warning),
    //              MeadowWaterTower_01 (riveted farm tank on a braced steel trestle).
    // Soft pieces come with a wreck: Name -> Name with "Broken" (or "Flat") before the number.
    // Run: dotnet run -c Release -- <out folder> kit <BattleOverhaul\AssetSource folder> [preview folder]
    internal static class KitGen
    {
        static readonly Dictionary<string, float> Tex = new()
        {
            ["concrete"] = 2f, ["sack"] = 0.5f, ["soil"] = 2f, ["galv"] = 1f, ["crate"] = 0.8f, ["wood"] = 1f, ["bark"] = 0.8f, ["fresh"] = 0.3f,
            ["stone"] = 1.2f, ["straw"] = 0.8f, ["tiles"] = 1.6f, ["plank"] = 1.4f, ["rock"] = 0.9f, ["sand"] = 0.9f, ["steelpaint"] = 1f, ["mesh"] = 0.48f,
        };

        static Atlases.Atlas MakeAtlas(string src, string outDir)
        {
            string ph = Path.Combine(src, "PolyHaven"), rp = Path.Combine(src, "RoadProps"), hs = Path.Combine(src, "Houses"), veg = Path.Combine(src, "Vegetation");
            var a = new Atlases.Atlas("KitAtlas", 4096);
            a.AddSet("concrete", hs, "Concrete036", 1024, tint: new Vector3(0.95f, 0.95f, 0.92f));
            a.AddSet("soil", ph, "excavated_soil_wall", 1024);
            a.AddSet("rock", ph, "rock_boulder_dry", 1024);
            a.AddSet("sand", ph, "rock_boulder_dry", 512, tint: new Vector3(1.1f, 0.86f, 0.76f), sat: 1.1f); // red Buntsandstein
            a.AddSet("stone", ph, "old_stone_wall", 512);
            a.AddSet("sack", rp, "Fabric030", 512, tint: new Vector3(1.22f, 1.06f, 0.74f), sat: 0.8f);
            a.AddSet("galv", rp, "Metal037", 512, metal: null);
            a.AddSet("steelpaint", rp, "Metal037", 512, metal: 0.25f, tint: new Vector3(0.62f, 0.68f, 0.62f), sat: 0.4f, smoothGain: 0.8f);
            a.AddSet("crate", ph, "weathered_brown_planks", 512, tint: new Vector3(0.92f, 0.95f, 0.7f), sat: 0.5f);
            a.AddSet("plank", ph, "weathered_brown_planks", 512);
            a.AddSet("wood", ph, "rough_wood", 512);
            a.AddSet("bark", veg, "Bark005", 512);
            a.AddSet("fresh", ph, "rough_wood", 256, tint: new Vector3(1.25f, 1.05f, 0.72f), sat: 0.6f);
            a.AddSet("straw", ph, "thatch_roof_angled", 512, tint: new Vector3(1.55f, 1.32f, 0.78f), sat: 1.25f);
            a.AddSet("tiles", ph, "clay_roof_tiles_02", 512, smoothGain: 0.9f);
            a.AddFlat("white", new Vector3(0.86f, 0.86f, 0.83f), 0f, 0.45f);
            a.AddFlat("black", new Vector3(0.05f, 0.05f, 0.05f), 0f, 0.35f);
            a.AddFlat("olive", new Vector3(0.25f, 0.27f, 0.19f), 0f, 0.3f);
            a.AddFlat("glass", new Vector3(0.12f, 0.14f, 0.14f), 0f, 0.95f);
            a.AddFlat("lens", new Vector3(0.82f, 0.84f, 0.8f), 0f, 0.9f);
            a.AddFlat("twine", new Vector3(0.55f, 0.42f, 0.25f), 0f, 0.2f);
            a.AddFlat("dark", new Vector3(0.06f, 0.055f, 0.05f), 0f, 0.1f);
            // Sign faces, painted here: Ortstafel front and back, two finger boards, the tank crossing triangle.
            string signs = Path.Combine(outDir, "KitSigns.png");
            using (var bmp = SignSheet()) bmp.Save(signs, ImageFormat.Png);
            using (var col = new Bitmap(signs))
            using (var nor = Solid(1024, Color.FromArgb(255, 128, 128, 255)))
            using (var msk = Solid(1024, Color.FromArgb(150, 0, 255, 0)))
                a.AddMaps("signs", 1024, col, nor, msk, false);
            File.Delete(signs);
            a.Pack();
            return a;
        }

        static Bitmap Solid(int s, Color c) { var b = new Bitmap(s, s, PixelFormat.Format32bppArgb); using var g = Graphics.FromImage(b); g.Clear(c); return b; }

        // ------------------------------------------------------------------ signs

        /// <summary>1024 square: Ortstafel front (0..512 x 0..300), its back (0..512 x 320..620), finger boards (520..1024),
        /// tank crossing triangle (0..512 x 640..1024). Uv v is up, so rows are flipped when mapped.</summary>
        static Bitmap SignSheet()
        {
            var b = new Bitmap(1024, 1024, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.FromArgb(255, 200, 200, 196));
            var yellow = Color.FromArgb(255, 238, 186, 22); var black = Color.FromArgb(255, 20, 20, 20);
            void Ort(int y0, bool back)
            {
                g.FillRectangle(new SolidBrush(yellow), 0, y0, 512, 300);
                using var pen = new Pen(black, 12); g.DrawRectangle(pen, 14, y0 + 14, 484, 272);
                using System.Drawing.Font big = new System.Drawing.Font("Arial", 64, FontStyle.Bold, GraphicsUnit.Pixel);
                using System.Drawing.Font small = new System.Drawing.Font("Arial", 30, FontStyle.Bold, GraphicsUnit.Pixel);
                var c = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString("Ebersgrund", big, new SolidBrush(black), 256, y0 + 70, c);
                g.DrawString(back ? "Hohenau 4 km" : "Gemeinde Hohenau", small, new SolidBrush(black), 256, y0 + 180, c);
                if (back) { using var red = new Pen(Color.FromArgb(255, 190, 20, 20), 26); g.DrawLine(red, 40, y0 + 270, 472, y0 + 30); }
            }
            Ort(0, false); Ort(320, true);
            void Finger(int y0, string text)
            {
                g.FillRectangle(Brushes.White, 520, y0, 504, 120);
                using var pen = new Pen(black, 8); g.DrawRectangle(pen, 530, y0 + 10, 484, 100);
                using System.Drawing.Font f = new System.Drawing.Font("Arial", 54, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString(text, f, new SolidBrush(black), 772, y0 + 28, new StringFormat { Alignment = StringAlignment.Center });
            }
            Finger(0, "Hohenau 4"); Finger(140, "Lindenberg 7"); Finger(280, "Rasthof 2");
            // Tank crossing warning: white triangle, red border, black tank side-on.
            g.FillRectangle(new SolidBrush(Color.FromArgb(255, 200, 200, 196)), 0, 640, 512, 384);
            var tri = new[] { new PointF(256, 652), new PointF(500, 1012), new PointF(12, 1012) };
            g.FillPolygon(new SolidBrush(Color.FromArgb(255, 200, 24, 24)), tri);
            var inner = new[] { new PointF(256, 724), new PointF(442, 982), new PointF(70, 982) };
            g.FillPolygon(Brushes.White, inner);
            var tank = new[] { new PointF(150, 940), new PointF(170, 905), new PointF(205, 900), new PointF(220, 880), new PointF(290, 878), new PointF(300, 890),
                               new PointF(370, 886), new PointF(370, 896), new PointF(305, 900), new PointF(345, 905), new PointF(362, 940) };
            g.FillPolygon(new SolidBrush(black), tank);
            for (int k = 0; k < 6; k++) g.FillEllipse(new SolidBrush(black), 170 + k * 30, 930, 26, 26);
            return b;
        }

        /// <summary>The sign cell's uv for a pixel rectangle of the sheet (x0, y0)-(x1, y1).</summary>
        static (Vector2 a, Vector2 b) SignUV(float x0, float y0, float x1, float y1) => (new Vector2(x0 / 1024f, 1f - y1 / 1024f), new Vector2(x1 / 1024f, 1f - y0 / 1024f));

        // ------------------------------------------------------------------ chain link

        /// <summary>Galvanised chain link, 64 px diamonds (60 mm) on a 512 px repeat of 0.48 m: colour with alpha, normal,
        /// mask. Wires are shaded round, so the cut-out reads as wire, not as a flat stencil.</summary>
        static void ChainLink(string outDir)
        {
            const int S = 512, P = 64; const float R = 2.1f;
            using var col = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using var nor = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using var msk = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            var rng = new Random(7);
            var rust = new float[S, S];
            for (int k = 0; k < 90; k++) { int cx = rng.Next(S), cy = rng.Next(S), r = 3 + rng.Next(10); for (int y = -r; y <= r; y++) for (int x = -r; x <= r; x++) if (x * x + y * y <= r * r) rust[(cx + x + S) % S, (cy + y + S) % S] = MathF.Max(rust[(cx + x + S) % S, (cy + y + S) % S], 1f - MathF.Sqrt(x * x + y * y) / r); }
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float best = 99f, nx = 0f, ny = 0f;
                    foreach (var (s, dx, dy) in new[] { (x + y + 0.5f, 1f, 1f), (x - y + S + 0.5f, 1f, -1f) })
                    {
                        float m = s % P; float d = (m < P / 2f ? m : m - P) / MathF.Sqrt(2f);
                        if (MathF.Abs(d) < MathF.Abs(best)) { best = d; nx = dx * MathF.Sign(d) / MathF.Sqrt(2f); ny = -dy * MathF.Sign(d) / MathF.Sqrt(2f); }
                    }
                    float ad = MathF.Abs(best);
                    float cover = Math.Clamp(R + 0.5f - ad, 0f, 1f);
                    float h = MathF.Sqrt(MathF.Max(0f, 1f - (ad / R) * (ad / R)));
                    float lat = MathF.Min(1f, ad / R);
                    float shade = 0.75f + 0.25f * h, ru = rust[x, y] * 0.6f;
                    int r = (int)(255 * Math.Clamp(shade * (0.62f * (1 - ru) + 0.45f * ru), 0, 1)), gg = (int)(255 * Math.Clamp(shade * (0.64f * (1 - ru) + 0.3f * ru), 0, 1)), b = (int)(255 * Math.Clamp(shade * (0.63f * (1 - ru) + 0.18f * ru), 0, 1));
                    col.SetPixel(x, y, Color.FromArgb((int)(cover * 255), r, gg, b));
                    var n = Vector3.Normalize(new Vector3(nx * lat, ny * lat, MathF.Max(0.2f, h)));
                    nor.SetPixel(x, y, Color.FromArgb(255, (int)((n.X * 0.5f + 0.5f) * 255), (int)((-n.Y * 0.5f + 0.5f) * 255), (int)((n.Z * 0.5f + 0.5f) * 255)));
                    msk.SetPixel(x, y, Color.FromArgb((int)(255 * (0.55f - ru * 0.4f)), (int)(255 * (0.85f - ru * 0.7f)), (int)(255 * (0.7f + 0.3f * h)), 0));
                }
            col.Save(Path.Combine(outDir, "ChainLink.png"), ImageFormat.Png);
            nor.Save(Path.Combine(outDir, "ChainLink_n.png"), ImageFormat.Png);
            msk.Save(Path.Combine(outDir, "ChainLink_m.png"), ImageFormat.Png);
        }

        // ------------------------------------------------------------------ helpers

        static float Hash(int i, int seed) { uint h = (uint)(i * 374761393 + seed * 668265263); h = (h ^ (h >> 13)) * 1274126177u; return ((h ^ (h >> 16)) & 0xffff) / 65535f; }
        static float H(int i, int seed, float a, float b) => a + (b - a) * Hash(i, seed);

        static void Add(Geo g, Geo o, Matrix4x4 m)
        {
            int b = g.P.Count;
            for (int i = 0; i < o.P.Count; i++) g.V(Vector3.Transform(o.P[i], m), Vector3.Normalize(Vector3.TransformNormal(o.N[i], m)), o.UV[i]);
            for (int k = 0; k < o.Mats.Count; k++) { g.Use(o.Mats[k]); var t = g.Tris[g.Mats.IndexOf(o.Mats[k])]; foreach (int i in o.Tris[k]) t.Add(i + b); }
        }

        static Geo Join(IEnumerable<Geo> parts) { var g = new Geo(); foreach (var p in parts) g.Absorb(p); return g; }

        /// <summary>A box of one material, turned by m about its own centre then moved to centre.</summary>
        static void Box(Geo g, string mat, Vector3 centre, Vector3 size, Matrix4x4? turn = null)
        {
            var M = (turn ?? Matrix4x4.Identity) * Matrix4x4.CreateTranslation(centre);
            g.Use(mat).Box(Vector3.Zero, size, Tex.TryGetValue(mat, out var t) ? t : 1f, M);
        }

        /// <summary>A rod (round bar or pipe) from a to b.</summary>
        static void Rod(Geo g, string mat, Vector3 a, Vector3 b, float r, int seg = 8, bool caps = true)
        {
            var up = b - a; float len = up.Length(); if (len < 1e-4f) return; up /= len;
            var side = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var fwd = Vector3.Cross(side, up);
            var M = new Matrix4x4(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, fwd.X, fwd.Y, fwd.Z, 0, a.X, a.Y, a.Z, 1);
            g.Use(mat).Cyl(Vector3.Zero, len, r, r, seg, Tex.TryGetValue(mat, out var t) ? t : 1f, caps, M);
        }

        /// <summary>A square bar of one material from a to b (posts, braces, battens), its sides facing roughly up/side.</summary>
        static void Bar(Geo g, string mat, Vector3 a, Vector3 b, float w, float h)
        {
            var d = b - a; float len = d.Length(); if (len < 1e-4f) return; d /= len;
            var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(d.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, d));
            var up = Vector3.Cross(d, side);
            var M = new Matrix4x4(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, d.X, d.Y, d.Z, 0, 0, 0, 0, 1);
            Box(g, mat, (a + b) * 0.5f, new Vector3(w, h, len), M);
        }

        /// <summary>A closed smooth surface from a grid (u round, wrapped; v along, both ends closed), normals from the
        /// grid, facing away from centre.</summary>
        static void Grid(Geo g, string mat, int nu, int nv, Func<int, int, Vector3> pos, Func<int, int, Vector2> uv, Vector3 centre)
        {
            g.Use(mat);
            var p = new Vector3[nu, nv];
            for (int i = 0; i < nu; i++) for (int j = 0; j < nv; j++) p[i, j] = pos(i, j);
            var idx = new int[nu + 1, nv];
            for (int i = 0; i <= nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    int ii = i % nu;
                    var du = p[(ii + 1) % nu, j] - p[(ii - 1 + nu) % nu, j];
                    var dv = p[ii, Math.Min(nv - 1, j + 1)] - p[ii, Math.Max(0, j - 1)];
                    var n = Vector3.Cross(du, dv);
                    var out_ = p[ii, j] - centre;
                    if (n.LengthSquared() < 1e-12f) n = out_;
                    if (Vector3.Dot(n, out_) < 0) n = -n;
                    idx[i, j] = g.V(p[ii, j], n, uv(i, j));
                }
            for (int i = 0; i < nu; i++)
                for (int j = 0; j + 1 < nv; j++)
                {
                    int a = idx[i, j], b = idx[i + 1, j], c = idx[i + 1, j + 1], d = idx[i, j + 1];
                    var fn = Vector3.Normalize(g.N[a] + g.N[b] + g.N[c] + g.N[d]);
                    if (float.IsNaN(fn.X)) continue;
                    if (Vector3.Cross(g.P[b] - g.P[a], g.P[c] - g.P[a]).LengthSquared() > 1e-14f) g.Tri(a, b, c, fn);
                    if (Vector3.Cross(g.P[c] - g.P[a], g.P[d] - g.P[a]).LengthSquared() > 1e-14f) g.Tri(a, c, d, fn);
                }
        }

        /// <summary>A filled sandbag lying along its local x: flat-bottomed pillow, rounded and closed at the ends,
        /// sagging a little on top. Placed at centre (the middle of its underside), turned by yaw.</summary>
        static Geo Bag(Vector3 at, float yaw, int seed, float len = 0.6f, float wid = 0.34f, float hgt = 0.15f, float tilt = 0f)
        {
            var g = new Geo();
            len *= H(1, seed, 0.94f, 1.06f); wid *= H(2, seed, 0.92f, 1.08f); hgt *= H(3, seed, 0.85f, 1.1f);
            const int NU = 12, NV = 9;
            float tw = H(4, seed, -0.06f, 0.06f);
            var M = Matrix4x4.CreateRotationX(tilt) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
            Vector3 Local(int i, int j)
            {
                float th = i * MathF.Tau / NU, t = j / (NV - 1f);
                float e = MathF.Pow(MathF.Max(0f, MathF.Sin(MathF.PI * t)), 0.35f);
                float c = MathF.Cos(th), s = MathF.Sin(th);
                float y = MathF.Sign(s) * MathF.Pow(MathF.Abs(s), 0.55f) * hgt * 0.5f, z = MathF.Sign(c) * MathF.Pow(MathF.Abs(c), 0.45f) * wid * 0.5f;
                y *= e; z *= e * (0.9f + 0.1f * MathF.Sin(MathF.PI * t));
                if (y < 0) y *= 0.5f; // settled flat
                y -= 0.012f * MathF.Sin(MathF.PI * t) * MathF.Max(0f, s); // sag
                y += hgt * 0.25f;
                float x = (t - 0.5f) * len + z * tw;
                return new Vector3(x, MathF.Max(0f, y) + 0.004f, z);
            }
            Grid(g, "sack", NU, NV, (i, j) => Vector3.Transform(Local(i, j), M), (i, j) => new Vector2(i * 0.9f / NU / Tex["sack"], j * len / (NV - 1f) / Tex["sack"] + seed * 0.37f), Vector3.Transform(new Vector3(0, hgt * 0.3f, 0), M));
            return g;
        }

        /// <summary>A round log or billet from a to b: bark round the side, fresh end grain.</summary>
        static void Log(Geo g, Vector3 a, Vector3 b, float r, int seed, bool split = false)
        {
            Rod(g, "bark", a, b, r, 9, false);
            var d = Vector3.Normalize(b - a);
            var side = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)); var up = Vector3.Cross(side, d);
            foreach (var (c, n) in new[] { (a, -d), (b, d) })
            {
                g.Use("fresh");
                int c0 = g.V(c, n, new Vector2(0.5f, 0.5f) + new Vector2(Hash(seed, 3), Hash(seed, 4)));
                int first = g.P.Count;
                for (int k = 0; k < 9; k++) { float an = k * MathF.Tau / 9; var p = c + (side * MathF.Cos(an) + up * MathF.Sin(an)) * r * 1.01f; g.V(p, n, new Vector2(0.5f + MathF.Cos(an) * r / Tex["fresh"], 0.5f + MathF.Sin(an) * r / Tex["fresh"]) + new Vector2(Hash(seed, 3), Hash(seed, 4))); }
                for (int k = 0; k < 9; k++) g.Tri(c0, first + k, first + (k + 1) % 9, n);
            }
        }

        /// <summary>A rough stone: a box with its corners pulled about, of mat.</summary>
        static Geo Stone(Vector3 centre, Vector3 size, int seed, string mat = "rock", float rough = 0.25f, float yaw = 0f)
        {
            var g = new Geo();
            var h = size * 0.5f;
            var c = new Vector3[8];
            for (int k = 0; k < 8; k++)
            {
                var s = new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1);
                var j = new Vector3(H(k * 3, seed, -1, 1), H(k * 3 + 1, seed, -1, 1), H(k * 3 + 2, seed, -1, 1)) * rough;
                c[k] = Vector3.Transform(s * h * (Vector3.One + j * 0.6f) + new Vector3(s.X * h.Y * j.Y, 0, s.Z * h.Y * j.X) * 0.3f, Matrix4x4.CreateRotationY(yaw)) + centre;
            }
            float t = Tex[mat]; var off = new Vector2(Hash(seed, 91), Hash(seed, 92)) * 3f;
            void F(int a, int b, int cc, int d)
            {
                var n = Vector3.Cross(c[b] - c[a], c[d] - c[a]); if (n.LengthSquared() < 1e-12f) return; n = Vector3.Normalize(n);
                var mid = (c[a] + c[b] + c[cc] + c[d]) / 4f; if (Vector3.Dot(n, mid - centre) < 0) n = -n;
                var ax = MathF.Abs(n.Y) > 0.7f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, n)); var ay = Vector3.Cross(n, ax);
                Vector2 U(Vector3 p) => new Vector2(Vector3.Dot(p, ax), Vector3.Dot(p, ay)) / t + off;
                g.Use(mat).Quad(c[a], c[b], c[cc], c[d], U(c[a]), U(c[b]), U(c[cc]), U(c[d]), n);
            }
            F(0, 1, 3, 2); F(4, 5, 7, 6); F(0, 1, 5, 4); F(2, 3, 7, 6); F(0, 2, 6, 4); F(1, 3, 7, 5);
            return g;
        }

        /// <summary>What is left after a vehicle goes through: every part slumps toward the ground and spreads out from the
        /// middle, tipped a little; tall parts (tall = true) fall over flat instead.</summary>
        static Geo Topple(List<Geo> parts, int seed, float spread = 0.5f, bool tall = false, float fallYaw = float.NaN)
        {
            var o = new Geo();
            var all = Join(parts); var (amn, amx) = all.Bounds(); var mid = (amn + amx) * 0.5f;
            for (int k = 0; k < parts.Count; k++)
            {
                var (mn, mx) = parts[k].Bounds(); var c = (mn + mx) * 0.5f;
                Matrix4x4 m;
                if (tall)
                {
                    float yaw = float.IsNaN(fallYaw) ? H(k, seed, 0, MathF.Tau) : fallYaw + H(k, seed, -0.3f, 0.3f);
                    var pivot = new Vector3(c.X, mn.Y, c.Z);
                    m = Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateRotationY(-yaw) * Matrix4x4.CreateRotationZ(-1.5f) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(pivot);
                }
                else
                {
                    float tilt = H(k, seed + 1, -0.5f, 0.5f), yaw = H(k, seed + 2, -0.6f, 0.6f);
                    var dir = new Vector3(c.X - mid.X, 0, c.Z - mid.Z); dir = dir.LengthSquared() > 1e-4f ? Vector3.Normalize(dir) : new Vector3(1, 0, 0);
                    float drop = (mn.Y - amn.Y) * 0.78f;
                    var push = dir * ((mn.Y - amn.Y) * 0.7f + H(k, seed + 3, 0f, spread));
                    m = Matrix4x4.CreateTranslation(-c) * Matrix4x4.CreateRotationX(tilt) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(c + push - new Vector3(0, drop, 0));
                }
                var moved = new Geo(); Add(moved, parts[k], m);
                var (nmn, _) = moved.Bounds();
                float lift = tall ? -nmn.Y + 0.02f : MathF.Max(0f, -nmn.Y - 0.02f);
                Add(o, moved, Matrix4x4.CreateTranslation(0, lift, 0));
            }
            return o;
        }

        // ------------------------------------------------------------------ military

        /// <summary>Chain-link bay: concrete post at z = 0 with a steel outrigger leaning out (+x), mesh to z = 3 between
        /// tension wires, three barbed strands on the outriggers. The next bay's post (or the end post) carries the far
        /// ends, so every wire ends at a post.</summary>
        static List<Geo> LinkFence(bool post, bool bay)
        {
            var parts = new List<Geo>();
            const float L = 3f, Hm = 2.0f, Y0 = 0.05f;
            if (post)
            {
                var p = new Geo();
                p.Use("concrete");
                var prof = new List<Vector2> { new(-0.065f, -0.07f), new(0.065f, -0.07f), new(0.065f, 0.07f), new(-0.065f, 0.07f) };
                p.Extrude(prof, -0.5f, Hm + 0.25f, Tex["concrete"]);
                Box(p, "concrete", new Vector3(0, Hm + 0.27f, 0), new Vector3(0.15f, 0.04f, 0.16f));
                // Outrigger: angle iron bolted to the post top, leaning 45° out, three strand clips.
                var a0 = new Vector3(0.07f, Hm + 0.1f, 0f); var a1 = a0 + new Vector3(0.38f, 0.38f, 0f);
                Bar(p, "galv", a0, a1, 0.035f, 0.035f);
                Box(p, "galv", new Vector3(0.08f, Hm + 0.1f, 0f), new Vector3(0.03f, 0.18f, 0.06f));
                parts.Add(p);
            }
            if (bay)
            {
                var m = new Geo();
                // Mesh, both faces drawn by the material; a little inside the post line.
                float x = 0.075f;
                m.Use("mesh");
                var a = new Vector3(x, Y0, 0.06f); var b = new Vector3(x, Y0, L - 0.06f); var c = new Vector3(x, Y0 + Hm, L - 0.06f); var d = new Vector3(x, Y0 + Hm, 0.06f);
                m.Quad(a, b, c, d, new Vector2(0.06f / Tex["mesh"], Y0 / Tex["mesh"]), new Vector2((L - 0.06f) / Tex["mesh"], Y0 / Tex["mesh"]), new Vector2((L - 0.06f) / Tex["mesh"], (Y0 + Hm) / Tex["mesh"]), new Vector2(0.06f / Tex["mesh"], (Y0 + Hm) / Tex["mesh"]), new Vector3(1, 0, 0));
                parts.Add(m);
                var w = new Geo();
                foreach (float y in new[] { Y0 + 0.03f, Y0 + Hm - 0.03f }) Rod(w, "galv", new Vector3(x, y, 0.06f), new Vector3(x, y, L - 0.06f), 0.0025f, 5);
                // Barbed strands from this outrigger to the next, sagging a touch, barbs every 0.12 m.
                for (int k = 0; k < 3; k++)
                {
                    float t = (k + 1) / 3.2f;
                    var s0 = new Vector3(0.07f + 0.38f * t, Hm + 0.1f + 0.38f * t, 0f);
                    const int N = 6;
                    for (int i = 0; i < N; i++)
                    {
                        float z0 = L * i / N, z1 = L * (i + 1) / N;
                        float sag(float z) => -0.03f * MathF.Sin(MathF.PI * z / L);
                        Rod(w, "galv", s0 + new Vector3(0, sag(z0), z0), s0 + new Vector3(0, sag(z1), z1), 0.002f, 4, false);
                    }
                    for (float z = 0.1f; z < L - 0.05f; z += 0.12f)
                    {
                        var c0 = s0 + new Vector3(0, -0.03f * MathF.Sin(MathF.PI * z / L), z);
                        Rod(w, "galv", c0 + new Vector3(-0.015f, -0.012f, -0.01f), c0 + new Vector3(0.015f, 0.012f, 0.01f), 0.0015f, 3, false);
                        Rod(w, "galv", c0 + new Vector3(0.012f, -0.015f, -0.008f), c0 + new Vector3(-0.012f, 0.015f, 0.008f), 0.0015f, 3, false);
                    }
                }
                parts.Add(w);
            }
            return parts;
        }

        static Geo LinkFenceBroken()
        {
            var g = new Geo();
            var parts = LinkFence(true, true);
            // Post snapped at the base and lying out; the mesh trampled flat with a fold in it.
            var stub = new Geo(); stub.Use("concrete").Extrude(new List<Vector2> { new(-0.065f, -0.07f), new(0.065f, -0.07f), new(0.065f, 0.07f), new(-0.065f, 0.07f) }, -0.5f, 0.22f, Tex["concrete"]);
            g.Absorb(stub);
            Add(g, parts[0], Matrix4x4.CreateRotationZ(-1.48f) * Matrix4x4.CreateTranslation(0.05f, 0.1f, 0.1f));
            var flat = Matrix4x4.CreateRotationZ(-1.5f) * Matrix4x4.CreateTranslation(0.0f, 0.12f, 0f);
            var fold = Matrix4x4.CreateRotationZ(-1.25f) * Matrix4x4.CreateTranslation(0.1f, 0.3f, 0f);
            Add(g, parts[1], flat); Add(g, parts[2], fold);
            return g;
        }

        /// <summary>Concrete watchtower as on the border: a square shaft of stacked sections, an octagonal cab with a
        /// window band, a railed roof with a searchlight, a steel door at the foot.</summary>
        static Geo Watchtower()
        {
            var g = new Geo();
            const float Sh = 1.5f, Top = 8.2f, CabH = 2.3f, CabR = 1.85f;
            // Shaft sections, each 1 m with a shadow-gap joint.
            for (float y = 0f; y < Top - 0.01f; y += 1f)
            {
                float h = MathF.Min(1f, Top - y);
                Box(g, "concrete", new Vector3(0, y + h * 0.5f, 0), new Vector3(Sh, h - 0.02f, Sh));
                Box(g, "concrete", new Vector3(0, y + h - 0.01f, 0), new Vector3(Sh - 0.04f, 0.02f, Sh - 0.04f));
            }
            Box(g, "concrete", new Vector3(0, -0.2f, 0), new Vector3(Sh + 0.6f, 0.5f, Sh + 0.6f)); // footing
            Box(g, "olive", new Vector3(0, 1.0f, -Sh * 0.5f - 0.01f), new Vector3(0.8f, 1.9f, 0.04f)); // door
            Box(g, "black", new Vector3(0.3f, 1.0f, -Sh * 0.5f - 0.04f), new Vector3(0.04f, 0.18f, 0.04f));
            Box(g, "black", new Vector3(0, 6.2f, -Sh * 0.5f - 0.005f), new Vector3(0.3f, 0.5f, 0.02f)); // vent slot
            // Cab: floor slab, low wall, glazing band between posts, ceiling slab, all octagonal.
            var oct = new List<Vector2>(); for (int k = 0; k < 8; k++) { float a = (k + 0.5f) * MathF.PI / 4; oct.Add(new Vector2(MathF.Cos(a), MathF.Sin(a)) * CabR); }
            var octIn = new List<Vector2>(); foreach (var v in oct) octIn.Add(v * 0.9f);
            g.Use("concrete").Extrude(oct, Top, Top + 0.25f, Tex["concrete"]);
            // Corbels under the cab.
            for (int k = 0; k < 4; k++) { float a = k * MathF.PI / 2; var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); Bar(g, "concrete", d * (Sh * 0.5f) + new Vector3(0, Top - 0.9f, 0), d * (CabR * 0.85f) + new Vector3(0, Top, 0), 0.25f, 0.25f); }
            float wl = Top + 0.25f, wh = wl + 0.9f, gh = wh + 1.0f, ct = Top + CabH;
            for (int k = 0; k < 8; k++)
            {
                var p0 = oct[k]; var p1 = oct[(k + 1) % 8];
                var a3 = new Vector3(p0.X, 0, p0.Y); var b3 = new Vector3(p1.X, 0, p1.Y);
                var mid = (a3 + b3) * 0.5f; var along = Vector3.Normalize(b3 - a3); float len = Vector3.Distance(a3, b3);
                var turn = Matrix4x4.CreateRotationY(-MathF.Atan2(along.Z, along.X));
                Box(g, "concrete", mid * 0.97f + new Vector3(0, (wl + wh) * 0.5f, 0), new Vector3(len, wh - wl, 0.18f), turn);
                Box(g, "glass", mid * 0.95f + new Vector3(0, (wh + gh) * 0.5f, 0), new Vector3(len, gh - wh, 0.03f), turn);
                Box(g, "concrete", mid * 0.97f + new Vector3(0, (gh + ct) * 0.5f, 0), new Vector3(len, ct - gh, 0.18f), turn);
                Box(g, "concrete", a3 * 0.97f + new Vector3(0, (wh + gh) * 0.5f, 0), new Vector3(0.14f, gh - wh, 0.14f));
                Box(g, "white", mid * 0.955f + new Vector3(0, wh + 0.03f, 0), new Vector3(len, 0.05f, 0.08f), turn); // frame
                Box(g, "white", mid * 0.955f + new Vector3(0, gh - 0.03f, 0), new Vector3(len, 0.05f, 0.08f), turn);
            }
            g.Use("dark").Extrude(octIn, wl, ct - 0.02f, 1f, null, false); // the dark inside seen through the glass
            g.Use("concrete").Extrude(oct, ct, ct + 0.22f, Tex["concrete"]);
            // Roof rail and searchlight.
            float ry = ct + 0.22f;
            for (int k = 0; k < 8; k++)
            {
                var p0 = new Vector3(oct[k].X, 0, oct[k].Y) * 0.92f; var p1 = new Vector3(oct[(k + 1) % 8].X, 0, oct[(k + 1) % 8].Y) * 0.92f;
                Rod(g, "galv", p0 + new Vector3(0, ry, 0), p0 + new Vector3(0, ry + 1.0f, 0), 0.025f);
                Rod(g, "galv", p0 + new Vector3(0, ry + 1.0f, 0), p1 + new Vector3(0, ry + 1.0f, 0), 0.022f);
                Rod(g, "galv", p0 + new Vector3(0, ry + 0.5f, 0), p1 + new Vector3(0, ry + 0.5f, 0), 0.015f);
            }
            g.Use("galv").Cyl(new Vector3(0, ry, 0), 0.6f, 0.12f, 0.08f, 10, 1f);
            var lamp = Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, ry + 0.85f, -0.25f);
            g.Use("steelpaint").Lathe(Vector3.Zero, new[] { new Vector2(0.06f, 0f), new Vector2(0.24f, 0.05f), new Vector2(0.27f, 0.35f), new Vector2(0.26f, 0.5f) }, 16, 1f, lamp);
            g.Use("lens").Cyl(Vector3.Zero, 0.01f, 0.25f, 0.25f, 16, 1f, true, Matrix4x4.CreateTranslation(0, 0.5f, 0) * lamp);
            Box(g, "galv", new Vector3(0, ry + 0.7f, 0), new Vector3(0.6f, 0.04f, 0.06f));
            // Steel ladder hoops up the back face to a roof hatch are inside; outside only a cable conduit to the light.
            Rod(g, "galv", new Vector3(Sh * 0.5f + 0.04f, 0.3f, 0.4f), new Vector3(Sh * 0.5f + 0.04f, Top - 0.2f, 0.4f), 0.03f);
            Box(g, "galv", new Vector3(Sh * 0.5f + 0.05f, 0.3f, 0.4f), new Vector3(0.1f, 0.25f, 0.15f)); // junction box at the foot
            return g;
        }

        static Geo WatchtowerCol()
        {
            var g = new Geo();
            Box(g, "col", new Vector3(0, 4.1f, 0), new Vector3(1.5f, 8.2f, 1.5f));
            Box(g, "col", new Vector3(0, 9.45f, 0), new Vector3(3.5f, 2.5f, 3.5f));
            return g;
        }

        /// <summary>Precast concrete road block: chamfered, two lifting loops cast in, a little chipped.</summary>
        static Geo Barrier()
        {
            var g = new Geo();
            var prof = new List<Vector2> { new(-0.3f, 0f), new(0.3f, 0f), new(0.3f, 0.48f), new(0.24f, 0.58f), new(-0.24f, 0.58f), new(-0.3f, 0.48f) };
            // Profile in (x, y) extruded along z: Extrude takes (x, z) along y, so swap y and z.
            var swap = new Matrix4x4(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1) * Matrix4x4.CreateTranslation(0, 0, -1f);
            g.Use("concrete").Extrude(prof, 0f, 2f, Tex["concrete"], swap);
            foreach (float z in new[] { -0.55f, 0.55f })
            {
                var c = new Vector3(0, 0.58f, z);
                for (int k = 0; k < 6; k++)
                {
                    float a0 = k * MathF.PI / 6, a1 = (k + 1) * MathF.PI / 6;
                    Rod(g, "galv", c + new Vector3(0, MathF.Sin(a0) * 0.06f, MathF.Cos(a0) * 0.07f), c + new Vector3(0, MathF.Sin(a1) * 0.06f, MathF.Cos(a1) * 0.07f), 0.009f, 6);
                }
            }
            return g;
        }

        /// <summary>A wooden ammunition box: olive boards, end battens, rope handles, dark stencil band.</summary>
        static Geo Crate(Vector3 at, float yaw, int seed)
        {
            var g = new Geo();
            float L = 0.72f, W = 0.34f, Hh = 0.3f;
            var M = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
            var b = new Geo();
            Box(b, "crate", new Vector3(0, Hh * 0.5f, 0), new Vector3(L, Hh, W));
            foreach (float x in new[] { -L * 0.5f + 0.03f, L * 0.5f - 0.03f })
            {
                Box(b, "crate", new Vector3(x, Hh * 0.5f, 0), new Vector3(0.06f, Hh + 0.02f, W + 0.03f));
                Rod(b, "twine", new Vector3(x + MathF.Sign(x) * 0.035f, Hh * 0.62f, -0.08f), new Vector3(x + MathF.Sign(x) * 0.05f, Hh * 0.55f, 0f), 0.009f, 5);
                Rod(b, "twine", new Vector3(x + MathF.Sign(x) * 0.05f, Hh * 0.55f, 0f), new Vector3(x + MathF.Sign(x) * 0.035f, Hh * 0.62f, 0.08f), 0.009f, 5);
            }
            Box(b, "black", new Vector3(0, Hh * 0.55f, -W * 0.5f - 0.001f), new Vector3(0.36f, 0.05f, 0.002f));
            Box(b, "black", new Vector3(-0.08f, Hh * 0.4f, -W * 0.5f - 0.001f), new Vector3(0.2f, 0.025f, 0.002f));
            Box(b, "crate", new Vector3(0, Hh + 0.005f, 0), new Vector3(L - 0.14f, 0.01f, W - 0.02f)); // lid
            Add(g, b, M);
            return g;
        }

        static List<Geo> CrateStack(int variant)
        {
            var parts = new List<Geo>();
            int seed = 300 + variant * 50, n = 0;
            int nx = variant == 0 ? 4 : 3, nz = variant == 0 ? 3 : 2, ny = variant == 0 ? 3 : 4;
            for (int y = 0; y < ny; y++)
                for (int z = 0; z < nz - (y >= 2 && variant == 0 ? 1 : 0); z++)
                    for (int x = 0; x < nx - (y == ny - 1 ? 1 + variant : 0); x++, n++)
                    {
                        if (Hash(n, seed) < 0.08f && y == ny - 1) continue;
                        var at = new Vector3((x - (nx - 1) * 0.5f) * 0.36f * (y % 2 == 0 ? 1f : 1f) + H(n, seed + 1, -0.02f, 0.02f), y * 0.31f, (z - (nz - 1) * 0.5f) * 0.76f + H(n, seed + 2, -0.03f, 0.03f));
                        parts.Add(Crate(at, MathF.PI / 2 + H(n, seed + 3, -0.05f, 0.05f), n + seed));
                    }
            // Pallet of timber under the stack.
            var p = new Geo();
            float w = nx * 0.36f + 0.1f, d = nz * 0.76f + 0.1f;
            foreach (float z in new[] { -d * 0.4f, 0f, d * 0.4f }) Box(p, "plank", new Vector3(0, -0.05f, z), new Vector3(w, 0.1f, 0.1f));
            var lifted = new List<Geo>();
            foreach (var c in parts) { var q = new Geo(); Add(q, c, Matrix4x4.CreateTranslation(0, 0.1f, 0)); lifted.Add(q); }
            lifted.Add(p);
            return lifted;
        }

        /// <summary>Horseshoe sandbag position for a machine gun: double-thickness walls four courses high, open at the
        /// back (-z), a firing step of bags inside.</summary>
        static List<Geo> Sandbags()
        {
            var parts = new List<Geo>();
            int n = 0;
            const float R = 1.75f, gap = 1.75f; // radians left open at the back
            for (int course = 0; course < 4; course++)
            {
                int rings = course < 2 ? 2 : 1;
                for (int ring = 0; ring < rings; ring++)
                {
                    float r = R + ring * 0.34f + (course >= 2 ? 0.17f : 0f) - course * 0.02f;
                    float span = MathF.Tau - gap; int count = (int)(span * r / 0.6f);
                    float off = (course % 2) * 0.5f;
                    for (int k = 0; k < count; k++, n++)
                    {
                        float a = -MathF.PI / 2 + gap / 2 + (k + 0.5f + off * (k < count - 1 ? 1 : 0)) * span / count;
                        var at = new Vector3(MathF.Cos(a) * r, course * 0.135f, MathF.Sin(a) * r);
                        parts.Add(Bag(at, -a + MathF.PI / 2, n * 7 + 3, tilt: H(n, 77, -0.05f, 0.05f)));
                    }
                }
            }
            return parts;
        }

        /// <summary>A straight sandbag wall from z = 0 to z = len, thick bags then a stretcher course, height in courses.</summary>
        static List<Geo> SandbagWall(float len, int courses, int seed, Vector3 origin = default, int rows = 2)
        {
            var parts = new List<Geo>();
            int n = 0;
            for (int c = 0; c < courses; c++)
            {
                int rr = c < courses - 1 ? rows : 1;
                for (int r = 0; r < rr; r++)
                {
                    float x = (r - (rr - 1) * 0.5f) * 0.34f;
                    float off = (c % 2) * 0.3f;
                    for (float z = 0.3f - off; z < len - 0.25f; z += 0.6f, n++)
                        parts.Add(Bag(origin + new Vector3(x + H(n, seed, -0.02f, 0.02f), c * 0.135f, MathF.Max(0.3f, z)), MathF.PI / 2 + H(n, seed + 1, -0.08f, 0.08f), seed + n * 13, tilt: H(n, seed + 2, -0.04f, 0.04f)));
                }
            }
            return parts;
        }

        /// <summary>A 4 m run of fire trench along +z: plank revetment on posts down both sides to a duckboard floor 1.7 m
        /// down, two courses of sandbags on the enemy side (+x) and spoil banked up behind both lips, covering the cut
        /// edge of the ground (the map digs a 4 m wide flat-bottomed groove under it). End: closed at z = 0.</summary>
        static Geo Trench(bool end, bool far = false)
        {
            var g = new Geo();
            const float L = 4f, D = 1.7f, Hw = 0.55f;
            // Floor: mud, then duckboards.
            g.Use("soil").Quad(new Vector3(-Hw, -D, 0), new Vector3(Hw, -D, 0), new Vector3(Hw, -D, L), new Vector3(-Hw, -D, L), new Vector2(-Hw, 0) / 2f, new Vector2(Hw, 0) / 2f, new Vector2(Hw, L) / 2f, new Vector2(-Hw, L) / 2f, Vector3.UnitY);
            foreach (float x in new[] { -0.18f, 0.18f }) Box(g, "plank", new Vector3(x, -D + 0.05f, L * 0.5f), new Vector3(0.06f, 0.08f, L - 0.04f));
            for (float z = 0.08f; z < L; z += 0.16f) Box(g, "plank", new Vector3(0, -D + 0.1f, z), new Vector3(0.6f, 0.025f, 0.1f));
            // Revetment: posts and boards, a little bowed by the earth behind.
            foreach (float s in new[] { -1f, 1f })
            {
                for (float z = 0.5f; z < L; z += 1f) { Rod(g, "wood", new Vector3(s * (Hw + 0.04f), -D - 0.1f, z), new Vector3(s * (Hw + 0.05f), 0.15f, z), 0.055f, 7); }
                for (float y = -D; y < -0.02f; y += 0.22f)
                    Box(g, "plank", new Vector3(s * (Hw + 0.1f), y + 0.105f, L * 0.5f), new Vector3(0.04f, 0.21f, L));
                // Earth face behind the boards (seen through gaps and above the top board).
                g.Use("soil").Quad(new Vector3(s * (Hw + 0.13f), -D, 0), new Vector3(s * (Hw + 0.13f), -D, L), new Vector3(s * (Hw + 0.13f), 0.05f, L), new Vector3(s * (Hw + 0.13f), 0.05f, 0), new Vector2(0, -D) / 2f, new Vector2(L, -D) / 2f, new Vector2(L, 0.05f) / 2f, new Vector2(0, 0.05f) / 2f, new Vector3(-s, 0, 0));
            }
            if (end || far)
            {
                float ez = far ? L - 0.05f : 0.05f, bz = far ? L - 0.12f : 0.12f, sn = far ? -1f : 1f;
                g.Use("soil").Quad(new Vector3(-Hw - 0.13f, -D, ez), new Vector3(Hw + 0.13f, -D, ez), new Vector3(Hw + 0.13f, 0.1f, ez), new Vector3(-Hw - 0.13f, 0.1f, ez), new Vector2(0, 0), new Vector2(0.6f, 0), new Vector2(0.6f, 0.9f), new Vector2(0, 0.9f), Vector3.UnitZ * sn);
                for (float y = -D; y < -0.02f; y += 0.22f) Box(g, "plank", new Vector3(0, y + 0.105f, bz), new Vector3(Hw * 2 + 0.2f, 0.21f, 0.04f));
            }
            // Spoil banks: parapet on +x (higher), parados on -x, from the lip out past the cut edge, lumpy.
            foreach (float s in new[] { 1f, -1f })
            {
                float peak = s > 0 ? 0.5f : 0.32f;
                const int NX = 8, NZ = 12;
                var idx = new int[NX + 1, NZ + 1];
                float Hh(float u, float z) { float t = u; float b = MathF.Sin(MathF.PI * MathF.Pow(t, 0.7f)) * peak; return b * (0.85f + 0.3f * Hash((int)(z * 3) * 31 + (int)(u * 9), s > 0 ? 5 : 6)) + (t > 0.97f ? -0.12f : 0f); }
                for (int i = 0; i <= NX; i++)
                    for (int k = 0; k <= NZ; k++)
                    {
                        float u = i / (float)NX, z = L * k / NZ;
                        float x = s * (Hw + 0.12f + u * 2.35f);
                        float y = (i == 0 ? 0.08f : Hh(u, z)) - (i == NX ? 0.1f : 0f);
                        var n = Vector3.Normalize(new Vector3(-s * (Hh(MathF.Min(1, u + 0.06f), z) - Hh(MathF.Max(0, u - 0.06f), z)) / 0.28f, 1f, 0f));
                        g.Use("soil"); idx[i, k] = g.V(new Vector3(x, y, z), n, new Vector2(x, z) / Tex["soil"]);
                    }
                for (int i = 0; i < NX; i++) for (int k = 0; k < NZ; k++) { g.Tri(idx[i, k], idx[i + 1, k], idx[i + 1, k + 1], Vector3.UnitY); g.Tri(idx[i, k], idx[i + 1, k + 1], idx[i, k + 1], Vector3.UnitY); }
            }
            foreach (var b in SandbagWall(L, 2, 900 + (end ? 1 : 0), new Vector3(Hw + 0.4f, 0.1f, 0), 2)) g.Absorb(b);
            return g;
        }

        static Geo TrenchCol()
        {
            var g = new Geo();
            Box(g, "col", new Vector3(0, -1.75f, 2f), new Vector3(1.3f, 0.1f, 4f));
            Box(g, "col", new Vector3(-0.68f, -0.85f, 2f), new Vector3(0.1f, 1.8f, 4f));
            Box(g, "col", new Vector3(0.68f, -0.85f, 2f), new Vector3(0.1f, 1.8f, 4f));
            return g;
        }

        // ------------------------------------------------------------------ village

        /// <summary>A 3 m dry stone wall bay from z = 0, battered, coursed rough stones through its width, upright coping.</summary>
        static List<Geo> StoneWall()
        {
            var parts = new List<Geo>();
            const float L = 3f; int n = 0;
            float y = -0.05f;
            for (int c = 0; y < 0.82f; c++)
            {
                float h = H(c, 401, 0.13f, 0.2f), w = 0.62f - y * 0.25f;
                for (float z = -H(c, 402, 0f, 0.15f); z < L - 0.05f; n++)
                {
                    float l = H(n, 403, 0.22f, 0.45f); float z1 = MathF.Min(L + 0.05f, z + l);
                    parts.Add(Stone(new Vector3(H(n, 404, -0.03f, 0.03f), y + h * 0.5f, (z + z1) * 0.5f), new Vector3(w, h, z1 - z - 0.015f), n + 500, "rock", 0.28f));
                    z = z1;
                }
                y += h * 0.93f;
            }
            for (float z = 0.08f; z < L; n++)
            {
                float t = H(n, 405, 0.1f, 0.17f);
                parts.Add(Stone(new Vector3(0, y + 0.13f, z + t * 0.5f), new Vector3(0.36f, 0.28f, t), n + 900, "rock", 0.3f, H(n, 406, -0.15f, 0.15f)));
                z += t + 0.01f;
            }
            return parts;
        }

        /// <summary>Village well: a round sandstone curb on a stone ring, two oak posts carrying a small tiled roof, a
        /// windlass with crank, its rope running down to the bucket standing on the curb.</summary>
        static Geo Well()
        {
            var g = new Geo();
            const float R = 0.85f;
            int n = 0;
            for (int c = 0; c < 4; c++)
            {
                int count = 11; float h = 0.2f;
                for (int k = 0; k < count; k++, n++)
                {
                    float a = (k + (c % 2) * 0.5f) * MathF.Tau / count;
                    g.Absorb(Stone(new Vector3(MathF.Cos(a) * R, c * h + h * 0.5f - 0.05f, MathF.Sin(a) * R), new Vector3(0.28f, h - 0.01f, R * MathF.Tau / count - 0.02f), n + 1200, "rock", 0.18f, -a));
                }
            }
            g.Use("sand").Lathe(Vector3.Zero, new[] { new Vector2(R - 0.2f, 0.75f), new Vector2(R - 0.22f, 0.86f), new Vector2(R + 0.16f, 0.86f), new Vector2(R + 0.18f, 0.78f), new Vector2(R + 0.16f, 0.75f), new Vector2(R - 0.2f, 0.75f) }, 24, Tex["sand"]);
            g.Use("dark").Lathe(Vector3.Zero, new[] { new Vector2(0.001f, 0.2f), new Vector2(R - 0.2f, 0.2f), new Vector2(R - 0.2f, 0.75f) }, 24, 1f); // the shaft, dark
            foreach (float x in new[] { -R - 0.05f, R + 0.05f })
            {
                Box(g, "wood", new Vector3(x, 1.2f, 0), new Vector3(0.14f, 2.4f, 0.14f));
                Bar(g, "wood", new Vector3(x, 1.5f, 0), new Vector3(x * 0.55f, 2.25f, 0), 0.08f, 0.08f);
            }
            // Roof: two tiled boards meeting at a ridge over the posts.
            float ridge = 2.75f, eave = 2.25f, half = 0.75f;
            foreach (float s in new[] { -1f, 1f })
            {
                var a = new Vector3(-R - 0.3f, ridge, 0); var b = new Vector3(R + 0.3f, ridge, 0); var c2 = new Vector3(R + 0.3f, eave, s * (half + 0.15f)); var d = new Vector3(-R - 0.3f, eave, s * (half + 0.15f));
                var nn = Vector3.Normalize(new Vector3(0, half + 0.15f, s * (ridge - eave)));
                float sl = Vector3.Distance(a, d);
                g.Use("tiles").Quad(a, b, c2, d, new Vector2(0, sl) / Tex["tiles"], new Vector2(b.X - a.X, sl) / Tex["tiles"], new Vector2(b.X - a.X, 0), new Vector2(0, 0), nn);
                g.Use("wood").Quad(a - nn * 0.04f, b - nn * 0.04f, c2 - nn * 0.04f, d - nn * 0.04f, new Vector2(0, 0), new Vector2(2, 0), new Vector2(2, 0.8f), new Vector2(0, 0.8f), -nn);
            }
            Rod(g, "wood", new Vector3(-R - 0.3f, ridge - 0.04f, 0), new Vector3(R + 0.3f, ridge - 0.04f, 0), 0.06f);
            Box(g, "wood", new Vector3(0, 2.3f, 0), new Vector3(2 * R + 0.25f, 0.1f, 0.1f));
            // Windlass, crank, rope wound on it and hanging to the bucket on the curb.
            Rod(g, "wood", new Vector3(-R, 1.5f, 0), new Vector3(R + 0.1f, 1.5f, 0), 0.09f, 10);
            Rod(g, "galv", new Vector3(R + 0.1f, 1.5f, 0), new Vector3(R + 0.25f, 1.5f, 0), 0.015f);
            Rod(g, "galv", new Vector3(R + 0.25f, 1.5f, 0), new Vector3(R + 0.25f, 1.2f, 0), 0.015f);
            Rod(g, "wood", new Vector3(R + 0.25f, 1.2f, 0), new Vector3(R + 0.4f, 1.2f, 0), 0.025f);
            Rod(g, "twine", new Vector3(-0.3f, 1.5f, 0), new Vector3(0.3f, 1.5f, 0), 0.1f, 10);
            var bucket = new Vector3(R - 0.05f, 0.86f, 0.35f);
            Rod(g, "twine", new Vector3(0.25f, 1.41f, 0.02f), bucket + new Vector3(0, 0.42f, 0), 0.008f, 5);
            g.Use("galv").Lathe(bucket, new[] { new Vector2(0.1f, 0f), new Vector2(0.13f, 0.26f), new Vector2(0.125f, 0.26f), new Vector2(0.095f, 0.02f) }, 14, 1f);
            Rod(g, "galv", bucket + new Vector3(-0.13f, 0.26f, 0), bucket + new Vector3(0, 0.42f, 0), 0.005f, 4);
            Rod(g, "galv", bucket + new Vector3(0, 0.42f, 0), bucket + new Vector3(0.13f, 0.26f, 0), 0.005f, 4);
            return g;
        }

        /// <summary>Bildstock: red sandstone shaft on a stepped base, a niche house with a gabled cap, an iron cross.</summary>
        static Geo Shrine()
        {
            var g = new Geo();
            Box(g, "sand", new Vector3(0, 0.1f, 0), new Vector3(0.9f, 0.3f, 0.9f));
            Box(g, "sand", new Vector3(0, 0.35f, 0), new Vector3(0.55f, 0.2f, 0.55f));
            g.Use("sand").Extrude(new List<Vector2> { new(-0.15f, -0.13f), new(0.15f, -0.13f), new(0.15f, 0.13f), new(-0.15f, 0.13f) }, 0.45f, 1.75f, Tex["sand"]);
            Box(g, "sand", new Vector3(0, 1.8f, 0), new Vector3(0.38f, 0.1f, 0.34f));
            // Niche house: hollowed front with a dark back and a small relief block.
            float y0 = 1.85f, y1 = 2.45f;
            Box(g, "sand", new Vector3(0, (y0 + y1) * 0.5f, 0.06f), new Vector3(0.5f, y1 - y0, 0.24f));
            Box(g, "sand", new Vector3(-0.21f, (y0 + y1) * 0.5f, -0.12f), new Vector3(0.08f, y1 - y0, 0.14f));
            Box(g, "sand", new Vector3(0.21f, (y0 + y1) * 0.5f, -0.12f), new Vector3(0.08f, y1 - y0, 0.14f));
            Box(g, "sand", new Vector3(0, y0 + 0.04f, -0.12f), new Vector3(0.5f, 0.08f, 0.14f));
            Box(g, "sand", new Vector3(0, y1 - 0.05f, -0.12f), new Vector3(0.5f, 0.1f, 0.14f));
            Box(g, "dark", new Vector3(0, (y0 + y1) * 0.5f, -0.055f), new Vector3(0.34f, 0.42f, 0.01f));
            g.Absorb(Stone(new Vector3(0, y0 + 0.24f, -0.1f), new Vector3(0.14f, 0.3f, 0.06f), 7, "sand", 0.2f));
            // Gabled cap.
            foreach (float s in new[] { -1f, 1f })
            {
                var a = new Vector3(0, y1 + 0.24f, -0.26f); var b = new Vector3(0, y1 + 0.24f, 0.3f); var c = new Vector3(s * 0.33f, y1, 0.3f); var d = new Vector3(s * 0.33f, y1, -0.26f);
                var nn = Vector3.Normalize(new Vector3(s * 0.24f, 0.33f, 0));
                g.Use("sand").Quad(a, b, c, d, new Vector2(0, 0), new Vector2(0.6f, 0), new Vector2(0.6f, 0.4f), new Vector2(0, 0.4f), nn);
                var e = new Vector3(0, y1 + 0.24f, -0.26f); var f = new Vector3(s * 0.33f, y1, -0.26f); var h = new Vector3(0, y1, -0.26f);
                g.Use("sand"); int i0 = g.V(e, -Vector3.UnitZ, new Vector2(0, 0.3f)), i1 = g.V(f, -Vector3.UnitZ, new Vector2(0.3f, 0)), i2 = g.V(h, -Vector3.UnitZ, new Vector2(0, 0)); g.Tri(i0, i1, i2, -Vector3.UnitZ);
                var e2 = new Vector3(0, y1 + 0.24f, 0.3f); var f2 = new Vector3(s * 0.33f, y1, 0.3f); var h2 = new Vector3(0, y1, 0.3f);
                int j0 = g.V(e2, Vector3.UnitZ, new Vector2(0, 0.3f)), j1 = g.V(f2, Vector3.UnitZ, new Vector2(0.3f, 0)), j2 = g.V(h2, Vector3.UnitZ, new Vector2(0, 0)); g.Tri(j0, j1, j2, Vector3.UnitZ);
            }
            Box(g, "black", new Vector3(0, y1 + 0.5f, 0.02f), new Vector3(0.03f, 0.5f, 0.03f));
            Box(g, "black", new Vector3(0, y1 + 0.6f, 0.02f), new Vector3(0.24f, 0.03f, 0.03f));
            return g;
        }

        /// <summary>A stack of small square bales: three layers, the top one set back, twine bands round each.</summary>
        static List<Geo> Bales()
        {
            var parts = new List<Geo>();
            int n = 0;
            for (int y = 0; y < 3; y++)
                for (int z = 0; z < (y == 2 ? 2 : 3); z++)
                    for (int x = 0; x < 2; x++, n++)
                    {
                        var g = new Geo();
                        bool turn = (y % 2) == 1;
                        var at = new Vector3((x - 0.5f) * 0.92f + H(n, 61, -0.03f, 0.03f), y * 0.37f, (z - (y == 2 ? 0.5f : 1f)) * 0.47f + H(n, 62, -0.03f, 0.03f));
                        var M = Matrix4x4.CreateRotationY(H(n, 63, -0.05f, 0.05f)) * Matrix4x4.CreateTranslation(at);
                        var b = new Geo();
                        b.Absorb(Stone(new Vector3(0, 0.185f, 0), new Vector3(0.9f, 0.36f, 0.46f), n + 70, "straw", 0.04f));
                        foreach (float bx in new[] { -0.22f, 0.22f })
                        {
                            Box(b, "twine", new Vector3(bx, 0.37f, 0), new Vector3(0.012f, 0.006f, 0.47f));
                            Box(b, "twine", new Vector3(bx, 0.005f, 0), new Vector3(0.012f, 0.006f, 0.47f));
                            Box(b, "twine", new Vector3(bx, 0.185f, 0.236f), new Vector3(0.012f, 0.37f, 0.006f));
                            Box(b, "twine", new Vector3(bx, 0.185f, -0.236f), new Vector3(0.012f, 0.37f, 0.006f));
                        }
                        Add(g, b, M);
                        parts.Add(g);
                    }
            return parts;
        }

        /// <summary>Firewood stacked between two driven stakes, split beech billets on a pair of rails, a sheet of iron
        /// weighted with a log on top.</summary>
        static List<Geo> Woodpile()
        {
            var parts = new List<Geo>();
            const float L = 2.4f, D = 0.42f;
            int n = 0;
            for (int row = 0; row < 9; row++)
            {
                float y = 0.16f + row * 0.13f;
                for (float z = 0.1f + (row % 2) * 0.07f; z < L - 0.08f; z += 0.15f, n++)
                {
                    var g = new Geo();
                    float r = H(n, 31, 0.055f, 0.08f);
                    float x0 = -D * 0.5f + H(n, 32, -0.04f, 0.04f);
                    Log(g, new Vector3(x0, y, z + H(n, 33, -0.02f, 0.02f)), new Vector3(x0 + D, y + H(n, 34, -0.02f, 0.02f), z + H(n, 35, -0.02f, 0.02f)), r, n);
                    parts.Add(g);
                }
            }
            var frame = new Geo();
            foreach (float z in new[] { -0.02f, L + 0.02f }) foreach (float x in new[] { -0.18f, 0.18f }) Rod(frame, "wood", new Vector3(x, -0.3f, z), new Vector3(x, 1.4f, z), 0.045f, 7);
            foreach (float x in new[] { -0.15f, 0.15f }) Rod(frame, "wood", new Vector3(x, 0.06f, -0.05f), new Vector3(x, 0.06f, L + 0.05f), 0.06f, 7);
            parts.Add(frame);
            var top = new Geo();
            Box(top, "galv", new Vector3(0, 1.36f, L * 0.5f), new Vector3(0.7f, 0.015f, L + 0.3f), Matrix4x4.CreateRotationX(0.04f));
            Log(top, new Vector3(-0.1f, 1.43f, 0.2f), new Vector3(-0.05f, 1.43f, L - 0.2f), 0.06f, 99);
            parts.Add(top);
            return parts;
        }

        /// <summary>Concrete street lamp: an octagonal pole tapering to 8.5 m, a steel arm sweeping out 1.6 m, a long
        /// lantern with a glass bowl. Fed below ground (cable entry door near the foot), so no overhead wire.</summary>
        static Geo Lamp()
        {
            var g = new Geo();
            g.Use("concrete").Lathe(Vector3.Zero, new[] { new Vector2(0.17f, -0.6f), new Vector2(0.16f, 0.05f), new Vector2(0.15f, 0.6f), new Vector2(0.085f, 8.3f), new Vector2(0.07f, 8.45f), new Vector2(0.001f, 8.47f) }, 8, Tex["concrete"]);
            Box(g, "steelpaint", new Vector3(0, 0.9f, -0.13f), new Vector3(0.12f, 0.35f, 0.04f)); // cable door
            var pts = new List<Vector3>();
            for (int k = 0; k <= 8; k++) { float t = k / 8f; pts.Add(new Vector3(0, 7.6f + MathF.Sin(t * MathF.PI * 0.5f) * 0.75f, -t * 1.6f)); }
            for (int k = 0; k + 1 < pts.Count; k++) Rod(g, "steelpaint", pts[k], pts[k + 1], 0.04f, 8);
            Box(g, "steelpaint", new Vector3(0, 7.6f, -0.08f), new Vector3(0.2f, 0.25f, 0.06f)); // clamp
            var head = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateRotationX(-0.08f) * Matrix4x4.CreateTranslation(0, 8.33f, -1.5f);
            g.Use("steelpaint").Lathe(Vector3.Zero, new[] { new Vector2(0.04f, -0.05f), new Vector2(0.12f, 0.05f), new Vector2(0.17f, 0.3f), new Vector2(0.15f, 0.55f), new Vector2(0.06f, 0.66f), new Vector2(0.001f, 0.67f) }, 12, 1f, Matrix4x4.CreateScale(1f, 1f, 0.75f) * head);
            g.Use("lens").Lathe(Vector3.Zero, new[] { new Vector2(0.13f, 0.08f), new Vector2(0.135f, 0.35f), new Vector2(0.11f, 0.58f) }, 12, 1f, Matrix4x4.CreateScale(1f, 1f, 0.75f) * Matrix4x4.CreateTranslation(0, 0, -0.03f) * head);
            return g;
        }

        /// <summary>Two galvanised posts carrying a sign board (u/v rectangle of the sign sheet), front and back faces.</summary>
        static Geo Sign(int kind)
        {
            var g = new Geo();
            void Board(Vector3 c, float w, float h, (Vector2 a, Vector2 b) front, (Vector2 a, Vector2 b) back)
            {
                var hx = new Vector3(w * 0.5f, 0, 0); var hy = new Vector3(0, h * 0.5f, 0); const float t = 0.015f;
                g.Use("signs").Quad(c - hx - hy - new Vector3(0, 0, t), c + hx - hy - new Vector3(0, 0, t), c + hx + hy - new Vector3(0, 0, t), c - hx + hy - new Vector3(0, 0, t), front.a, new Vector2(front.b.X, front.a.Y), front.b, new Vector2(front.a.X, front.b.Y), -Vector3.UnitZ);
                g.Use("signs").Quad(c + hx - hy + new Vector3(0, 0, t), c - hx - hy + new Vector3(0, 0, t), c - hx + hy + new Vector3(0, 0, t), c + hx + hy + new Vector3(0, 0, t), back.a, new Vector2(back.b.X, back.a.Y), back.b, new Vector2(back.a.X, back.b.Y), Vector3.UnitZ);
                Box(g, "galv", c + hy, new Vector3(w + 0.01f, 0.012f, 2 * t + 0.01f)); Box(g, "galv", c - hy, new Vector3(w + 0.01f, 0.012f, 2 * t + 0.01f));
                Box(g, "galv", c + hx, new Vector3(0.012f, h, 2 * t + 0.01f)); Box(g, "galv", c - hx, new Vector3(0.012f, h, 2 * t + 0.01f));
            }
            if (kind == 1)
            {
                foreach (float x in new[] { -0.4f, 0.4f }) { Rod(g, "galv", new Vector3(x, -0.6f, 0.04f), new Vector3(x, 2.3f, 0.04f), 0.03f); Box(g, "black", new Vector3(x, 2.31f, 0.04f), new Vector3(0.07f, 0.02f, 0.07f)); }
                Board(new Vector3(0, 1.95f, 0), 1.05f, 0.62f, SignUV(0, 0, 512, 300), SignUV(0, 320, 512, 620));
            }
            else if (kind == 2)
            {
                g.Use("white").Cyl(new Vector3(0, -0.6f, 0), 3.3f, 0.05f, 0.045f, 10, 1f);
                Box(g, "black", new Vector3(0, 2.72f, 0), new Vector3(0.1f, 0.04f, 0.1f));
                float[] ys = { 2.45f, 2.2f, 1.95f }; float[] turns = { 0.25f, -0.35f, 1.2f };
                for (int k = 0; k < 3; k++)
                {
                    var arm = new Geo();
                    var uv = SignUV(520, k * 140, 1024, k * 140 + 120);
                    var g0 = g; g = arm;
                    Board(new Vector3(0.6f, 0, 0), 1.0f, 0.22f, uv, uv);
                    // Pointed end: a little triangle of white beyond the board.
                    Box(arm, "white", new Vector3(1.13f, 0, 0), new Vector3(0.06f, 0.16f, 0.03f));
                    g = g0;
                    Add(g, arm, Matrix4x4.CreateRotationY(turns[k]) * Matrix4x4.CreateTranslation(0, ys[k], 0));
                }
            }
            else
            {
                Rod(g, "galv", new Vector3(0, -0.6f, 0.04f), new Vector3(0, 2.5f, 0.04f), 0.03f);
                Box(g, "black", new Vector3(0, 2.51f, 0.04f), new Vector3(0.07f, 0.02f, 0.07f));
                Board(new Vector3(0, 2.05f, 0), 0.9f, 0.68f, SignUV(0, 640, 512, 1024), SignUV(0, 640, 512, 1024));
            }
            return g;
        }

        /// <summary>Farm water tower: a riveted cylindrical tank with a conical roof on four braced steel legs, a walkway
        /// with handrail round the tank foot, a caged ladder, the feed pipe down the middle into a valve pit.</summary>
        static Geo WaterTower()
        {
            var g = new Geo();
            const float Base = 1.9f, TopR = 1.35f, Ht = 9f, R = 2.2f, TH = 3.2f;
            Vector3 Leg(int k, float y) { float t = y / Ht, r = Base + (TopR - Base) * t; float a = MathF.PI / 4 + k * MathF.PI / 2; return new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r); }
            for (int k = 0; k < 4; k++)
            {
                Rod(g, "steelpaint", Leg(k, -0.2f), Leg(k, Ht), 0.09f, 10);
                Box(g, "concrete", new Vector3(Leg(k, 0).X, -0.05f, Leg(k, 0).Z), new Vector3(0.7f, 0.4f, 0.7f));
                for (float y = 0.4f; y < Ht - 0.5f; y += 2.9f)
                {
                    int j = (k + 1) % 4; float y1 = y + 2.9f;
                    Rod(g, "steelpaint", Leg(k, y1), Leg(j, y1), 0.05f, 6);
                    Rod(g, "steelpaint", Leg(k, y), Leg(j, y1), 0.018f, 5);
                    Rod(g, "steelpaint", Leg(j, y), Leg(k, y1), 0.018f, 5);
                }
            }
            // Tank: riveted rings, bottom slightly domed, conical roof with a vent and a hatch.
            g.Use("steelpaint").Lathe(new Vector3(0, Ht, 0), new[] { new Vector2(0.001f, -0.25f), new Vector2(R * 0.7f, -0.15f), new Vector2(R, 0f), new Vector2(R, TH), new Vector2(R + 0.05f, TH + 0.02f), new Vector2(0.15f, TH + 1.1f), new Vector2(0.001f, TH + 1.12f) }, 28, 1.5f);
            for (float y = 0.05f; y < TH; y += 0.8f) g.Use("steelpaint").Lathe(new Vector3(0, Ht + y, 0), new[] { new Vector2(R, 0f), new Vector2(R + 0.015f, 0.01f), new Vector2(R + 0.015f, 0.04f), new Vector2(R, 0.05f) }, 28, 1f);
            for (int k = 0; k < 4; k++) { float a = k * MathF.PI / 2; Bar(g, "steelpaint", Leg(k, Ht), new Vector3(MathF.Cos(MathF.PI / 4 + a) * R * 0.95f, Ht + 0.05f, MathF.Sin(MathF.PI / 4 + a) * R * 0.95f), 0.1f, 0.1f); }
            g.Use("steelpaint").Cyl(new Vector3(0, Ht + TH + 1.1f, 0), 0.35f, 0.1f, 0.1f, 8, 1f);
            g.Use("steelpaint").Cyl(new Vector3(0, Ht + TH + 1.45f, 0), 0.04f, 0.2f, 0.2f, 8, 1f);
            // Walkway and rail.
            g.Use("galv").Lathe(new Vector3(0, Ht - 0.05f, 0), new[] { new Vector2(R + 0.02f, 0f), new Vector2(R + 0.65f, 0f), new Vector2(R + 0.65f, 0.04f), new Vector2(R + 0.02f, 0.04f) }, 28, 1f);
            for (int k = 0; k < 16; k++)
            {
                float a0 = k * MathF.Tau / 16, a1 = (k + 1) * MathF.Tau / 16; float rr = R + 0.62f;
                var p0 = new Vector3(MathF.Cos(a0) * rr, Ht, MathF.Sin(a0) * rr); var p1 = new Vector3(MathF.Cos(a1) * rr, Ht, MathF.Sin(a1) * rr);
                Rod(g, "galv", p0, p0 + new Vector3(0, 1f, 0), 0.02f, 5);
                Rod(g, "galv", p0 + new Vector3(0, 1f, 0), p1 + new Vector3(0, 1f, 0), 0.02f, 5);
                Rod(g, "galv", p0 + new Vector3(0, 0.5f, 0), p1 + new Vector3(0, 0.5f, 0), 0.015f, 5);
            }
            // Ladder up the -z side to the walkway, with cage hoops above 2.5 m.
            float lz = -(R + 0.68f);
            foreach (float x in new[] { -0.22f, 0.22f }) Rod(g, "galv", new Vector3(x, 0f, lz), new Vector3(x, Ht + 1f, lz), 0.02f, 5);
            for (float y = 0.3f; y < Ht; y += 0.3f) Rod(g, "galv", new Vector3(-0.22f, y, lz), new Vector3(0.22f, y, lz), 0.012f, 4);
            for (float y = 2.5f; y < Ht; y += 0.9f)
                for (int k = 0; k < 8; k++)
                {
                    float a0 = MathF.PI + k * MathF.PI / 8, a1 = MathF.PI + (k + 1) * MathF.PI / 8;
                    Rod(g, "galv", new Vector3(MathF.Cos(a0) * 0.35f, y, lz + MathF.Sin(a0) * 0.35f + 0.0f), new Vector3(MathF.Cos(a1) * 0.35f, y, lz + MathF.Sin(a1) * 0.35f), 0.01f, 4);
                }
            // Feed pipe down the middle to a valve pit.
            Rod(g, "steelpaint", new Vector3(0, Ht - 0.2f, 0), new Vector3(0, 0.25f, 0), 0.08f, 10);
            Box(g, "concrete", new Vector3(0, 0.05f, 0), new Vector3(1.0f, 0.4f, 1.0f));
            Box(g, "steelpaint", new Vector3(0, 0.27f, 0), new Vector3(0.7f, 0.03f, 0.7f));
            return g;
        }

        static Geo WaterTowerCol()
        {
            var g = new Geo();
            for (int k = 0; k < 4; k++) { float a = MathF.PI / 4 + k * MathF.PI / 2; Box(g, "col", new Vector3(MathF.Cos(a) * 1.6f, 4.5f, MathF.Sin(a) * 1.6f), new Vector3(0.35f, 9f, 0.35f)); }
            Box(g, "col", new Vector3(0, 10.8f, 0), new Vector3(4.4f, 3.6f, 4.4f));
            return g;
        }

        // ------------------------------------------------------------------ run

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var atlas = MakeAtlas(src, outDir);
            atlas.Write(outDir);
            ChainLink(outDir);
            var link = LinkFence(true, true);
            var sand = Sandbags(); var wall = SandbagWall(3f, 4, 700); var stones = StoneWall(); var bales = Bales(); var wood = Woodpile();
            var c1 = CrateStack(0); var c2 = CrateStack(1);
            Geo Whole(List<Geo> p) => Join(p);
            var lamp = Lamp();
            var lampBroken = Topple(new List<Geo> { lamp }, 3, tall: true, fallYaw: 0.4f);
            var models = new List<(string file, Geo g, Geo col)>
            {
                ("MeadowLinkFence_01", Whole(link), null), ("MeadowLinkFenceBroken_01", LinkFenceBroken(), null), ("MeadowLinkFencePost_01", Whole(LinkFence(true, false)), null),
                ("MeadowWatchtower_01", Watchtower(), WatchtowerCol()),
                ("MeadowBarrier_01", Barrier(), null),
                ("MeadowCrates_01", Whole(c1), null), ("MeadowCratesBroken_01", Topple(c1, 11, 0.6f), null),
                ("MeadowCrates_02", Whole(c2), null), ("MeadowCratesBroken_02", Topple(c2, 12, 0.6f), null),
                ("MeadowSandbags_01", Whole(sand), null), ("MeadowSandbagsFlat_01", Topple(sand, 21, 0.25f), null),
                ("MeadowSandbagWall_01", Whole(wall), null), ("MeadowSandbagWallFlat_01", Topple(wall, 22, 0.25f), null),
                ("MeadowTrench_01", Trench(false), TrenchCol()), ("MeadowTrenchEnd_01", Trench(true), TrenchCol()), ("MeadowTrenchEnd_02", Trench(false, true), TrenchCol()),
                ("MeadowStoneWall_01", Whole(stones), null), ("MeadowStoneWallBroken_01", Topple(stones, 31, 0.35f), null),
                ("MeadowWell_01", Well(), null), ("MeadowShrine_01", Shrine(), null),
                ("MeadowBales_01", Whole(bales), null), ("MeadowBalesFlat_01", Topple(bales, 41, 0.4f), null),
                ("MeadowWoodpile_01", Whole(wood), null), ("MeadowWoodpileFlat_01", Join(new[] { Topple(wood.GetRange(0, wood.Count - 2), 51, 0.3f), Topple(wood.GetRange(wood.Count - 2, 2), 52, tall: true, fallYaw: 0f) }), null),
                ("MeadowLamp_01", lamp, null), ("MeadowLampBroken_01", lampBroken, null),
                ("MeadowSign_01", Sign(1), null), ("MeadowSignBroken_01", Topple(new List<Geo> { Sign(1) }, 61, tall: true), null),
                ("MeadowSign_02", Sign(2), null), ("MeadowSignBroken_02", Topple(new List<Geo> { Sign(2) }, 62, tall: true), null),
                ("MeadowSign_03", Sign(3), null), ("MeadowSignBroken_03", Topple(new List<Geo> { Sign(3) }, 63, tall: true), null),
                ("MeadowWaterTower_01", WaterTower(), WaterTowerCol()),
            };
            var baked = new List<(string, Geo)>();
            const string mtl = "MeadowKit.mtl";
            atlas.WriteMtl(Path.Combine(outDir, mtl));
            File.AppendAllText(Path.Combine(outDir, mtl), "newmtl mesh\r\nKd 1 1 1\r\nmap_Kd ChainLink.png\r\nmap_Bump ChainLink_n.png\r\nmap_Mask ChainLink_m.png\r\ncutout 0.5\r\n");
            foreach (var (file, g, col) in models)
            {
                // Everything but the chain link goes on the atlas; the link keeps its own cut-out material.
                var onAtlas = new Geo(); var mesh = new Geo();
                for (int m = 0; m < g.Mats.Count; m++)
                {
                    var dst = g.Mats[m] == "mesh" ? mesh : onAtlas;
                    var one = new Geo(); one.P.AddRange(g.P); one.N.AddRange(g.N); one.UV.AddRange(g.UV); one.Use(g.Mats[m]); one.Tris[0].AddRange(g.Tris[m]);
                    dst.Absorb(one);
                }
                var b = atlas.Bake(onAtlas);
                if (mesh.P.Count > 0) b.Absorb(mesh);
                baked.Add((file, b));
                b.WriteObj(Path.Combine(outDir, file + ".obj"), mtl);
                if (col != null) col.WriteObj(Path.Combine(outDir, file + "_col.obj"), mtl);
                var (mn, mx) = b.Bounds();
                int tris = 0; foreach (var t in b.Tris) tris += t.Count / 3;
                Console.WriteLine($"{file}: {b.P.Count} verts, {tris} tris, bounds {mn} .. {mx}");
            }
            File.WriteAllText(Path.Combine(outDir, "Kit.txt"),
                "Generated by Prerender kit, one texture atlas (KitAtlas) and a generated chain-link texture. Textures CC0 1.0: ambientCG Concrete036, Fabric030, " +
                "Metal037, Bark005; Poly Haven excavated_soil_wall, rock_boulder_dry, old_stone_wall, weathered_brown_planks, rough_wood, thatch_roof_angled, " +
                "clay_roof_tiles_02. Sign faces painted by the generator (fictional place names).\r\n");
            if (preview != null) Preview(baked, atlas, outDir, preview);
        }

        static Lit.LitMaterial LinkLit(string outDir)
        {
            const int S = 512;
            var col = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, "ChainLink.png"), S));
            var nor = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, "ChainLink_n.png"), S));
            var msk = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, "ChainLink_m.png"), S));
            var m = new Lit.LitMaterial { Name = "mesh", W = S, H = S, Colour = new Vector4[S * S], Surface = new Vector4[S * S], Occlusion = new float[S * S], Cutout = true, DoubleSided = true };
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int i = ((S - 1 - y) * S + x) * 4, o = y * S + x;
                    m.Colour[o] = new Vector4(Lit.LitRenderer.Linear(col[i + 2] / 255f), Lit.LitRenderer.Linear(col[i + 1] / 255f), Lit.LitRenderer.Linear(col[i] / 255f), col[i + 3] / 255f);
                    m.Surface[o] = new Vector4(nor[i + 2] / 127.5f - 1f, nor[i + 1] / 127.5f - 1f, msk[i + 2] / 255f, msk[i + 3] / 255f);
                    m.Occlusion[o] = msk[i + 1] / 255f;
                }
            return m;
        }

        static void Preview(List<(string file, Geo g)> models, Atlases.Atlas atlas, string outDir, string preview)
        {
            Directory.CreateDirectory(preview);
            var mats = new List<Lit.LitMaterial> { atlas.Lit(outDir), LinkLit(outDir) }; var index = new Dictionary<string, int> { ["atlas"] = 0, ["mesh"] = 1 };
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("8fa3b5"), bottom = V.Hex("4b5560");
            foreach (var (file, g) in models)
            {
                var lm = g.ToLit(index);
                var (mn, mx) = g.Bounds(); var size = mx - mn;
                cells.Add((file, $"{size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.8f, 0.45f, -0.6f)), 420, 420, top, bottom)));
                if (file == "MeadowLinkFence_01") cells.Add((file + " close", "mesh, barbed wire", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.9f, 0.2f, -0.35f), 1.4f, new Vector3(0, 1.7f, 1.2f)), 420, 420, top, bottom)));
                if (file == "MeadowTrench_01") cells.Add((file + " down", "into the trench", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.35f, 0.75f, -0.55f), 4.5f, new Vector3(0, -0.8f, 2f)), 420, 420, top, bottom)));
                if (file.StartsWith("MeadowSign_")) cells.Add((file + " face", "front", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(0.05f, 0.05f, -1f), 1.6f, new Vector3(0, 2.1f, 0)), 420, 420, top, bottom)));
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "kit.png"), "Meadow kit (generated, one atlas, CC0 textures)", cells, 6);
        }
    }
}
