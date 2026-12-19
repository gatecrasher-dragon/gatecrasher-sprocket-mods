using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Numerics;
using Prerender.Road;
using Geo = Prerender.Road.RoadProps.Geo;

namespace Prerender.Props
{
    // Every meadow prop on one texture atlas (PropAtlas): the road props, the telephone pole and its two broken halves,
    // village fences (post and rail, picket) with their wrecks, the haystack and its flattened wreck.
    //   MeadowPole_01.obj        the whole pole (look; the game copies a sapling's bending and breaking set-up)
    //   MeadowPole_01@base.obj   the stump left standing when a shell breaks it (splintered top at BreakY)
    //   MeadowPole_01@top.obj    the rest, which falls as a physics prop (splintered bottom)
    //   MeadowFence_01 / _02     a 4 m post-and-rail bay / a 3 m picket bay, post at z = 0, run along +z
    //   MeadowFenceBroken_01/02  the bay after a vehicle went through it; MeadowFencePost_01/02 the post closing a run
    //   MeadowHaystack_01        a conical field stack round a pole; MeadowHaystackFlat_01 its wreck
    // Run: dotnet run -c Release -- <out folder> props <BattleOverhaul\AssetSource folder> [preview folder]
    internal static class PropGen
    {
        public const float BreakY = 0.95f;

        static readonly Dictionary<string, float> Tex = new() { ["rail"] = 1f, ["plank"] = 1.8f, ["straw"] = 0.9f, ["fresh"] = 0.5f };

        static Atlases.Atlas MakeAtlas(string src)
        {
            string ph = Path.Combine(src, "PolyHaven"), rp = Path.Combine(src, "RoadProps"), hs = Path.Combine(src, "Houses");
            var a = new Atlases.Atlas("PropAtlas", 4096);
            a.AddSet("wood", rp, "Wood075", 1024);
            a.AddSet("galv", rp, "Metal037", 1024, metal: null);
            a.Alias("steel", "galv");
            a.AddSet("porcelain", rp, "Plastic013B", 256, smoothGain: 1.25f);
            a.AddSet("white", rp, "Plastic013A", 256);
            a.AddSet("black", rp, "Plastic012A", 256);
            a.AddSet("reflector", rp, "Plastic010", 128, metal: 0.5f, smoothGain: 1.3f);
            a.AddSet("rail", ph, "rough_wood", 1024, tint: new Vector3(0.85f, 0.82f, 0.78f));
            a.AddSet("plank", ph, "weathered_brown_planks", 1024);
            a.AddSet("straw", ph, "thatch_roof_angled", 1024, tint: new Vector3(1.55f, 1.32f, 0.78f), sat: 1.25f);
            a.AddSet("fresh", ph, "rough_wood", 512, tint: new Vector3(1.25f, 1.05f, 0.72f), sat: 0.6f);
            a.Pack();
            return a;
        }

        // ------------------------------------------------------------------ cutting

        struct Vx { public Vector3 P, N; public Vector2 UV; }

        /// <summary>The part of g below (or above) the plane y = cut, triangles clipped (the cut left open).</summary>
        static Geo ClipY(Geo g, float cut, bool below)
        {
            var o = new Geo();
            for (int m = 0; m < g.Mats.Count; m++)
            {
                o.Use(g.Mats[m]);
                var t = g.Tris[m];
                for (int i = 0; i < t.Count; i += 3)
                {
                    var poly = new List<Vx>();
                    for (int k = 0; k < 3; k++)
                    {
                        var a = new Vx { P = g.P[t[i + k]], N = g.N[t[i + k]], UV = g.UV[t[i + k]] };
                        var b = new Vx { P = g.P[t[i + (k + 1) % 3]], N = g.N[t[i + (k + 1) % 3]], UV = g.UV[t[i + (k + 1) % 3]] };
                        float da = below ? cut - a.P.Y : a.P.Y - cut, db = below ? cut - b.P.Y : b.P.Y - cut;
                        if (da >= 0) poly.Add(a);
                        if ((da > 0 && db < 0) || (da < 0 && db > 0))
                        {
                            float s = da / (da - db);
                            poly.Add(new Vx { P = Vector3.Lerp(a.P, b.P, s), N = Vector3.Normalize(Vector3.Lerp(a.N, b.N, s)), UV = Vector2.Lerp(a.UV, b.UV, s) });
                        }
                    }
                    if (poly.Count < 3) continue;
                    var idx = new List<int>(); foreach (var v in poly) idx.Add(o.V(v.P, v.N, v.UV));
                    for (int k = 1; k + 1 < idx.Count; k++) { o.Tris[o.Mats.IndexOf(g.Mats[m])].Add(idx[0]); o.Tris[o.Mats.IndexOf(g.Mats[m])].Add(idx[k]); o.Tris[o.Mats.IndexOf(g.Mats[m])].Add(idx[k + 1]); }
                }
            }
            return o;
        }

        static float Hash(int i, int seed) { uint h = (uint)(i * 374761393 + seed * 668265263); h = (h ^ (h >> 13)) * 1274126177u; return ((h ^ (h >> 16)) & 0xffff) / 65535f; }

        /// <summary>A splintered break across a round trunk at y, pointing up (dir 1) or down (-1): a crown of uneven
        /// bark-edged spikes round fresh wood, sloping to a low middle.</summary>
        static void Splinters(Geo g, Vector3 centre, float r, float dir, int seed)
        {
            const int Seg = 22;
            float J(int k) { float h = Hash(k % Seg, seed); return 0.03f + h * h * 0.22f; }
            var outer0 = new Vector3[Seg]; var outer1 = new Vector3[Seg]; var inner = new Vector3[Seg];
            for (int k = 0; k < Seg; k++)
            {
                float a = k * MathF.Tau / Seg, c = MathF.Cos(a), s = MathF.Sin(a);
                outer0[k] = centre + new Vector3(c * r * 1.01f, -dir * 0.02f, s * r * 1.01f);
                outer1[k] = centre + new Vector3(c * r * 0.97f, dir * J(k), s * r * 0.97f);
                float ir = r * (0.35f + 0.25f * Hash(k + 50, seed));
                inner[k] = centre + new Vector3(c * ir, dir * J(k) * (0.3f + 0.6f * Hash(k + 90, seed)), s * ir);
            }
            var mid = centre + new Vector3(0, dir * 0.03f, 0);
            void Face(Vector3 a, Vector3 b, Vector3 c, string mat, Vector3 outward, float tex)
            {
                var n = Vector3.Cross(b - a, c - a);
                if (n.LengthSquared() < 1e-12f) return;
                n = Vector3.Normalize(n); if (Vector3.Dot(n, outward) < 0) n = -n;
                g.Use(mat);
                int ia = g.V(a, n, new Vector2(a.X + a.Z, a.Y) / tex), ib = g.V(b, n, new Vector2(b.X + b.Z, b.Y) / tex), ic = g.V(c, n, new Vector2(c.X + c.Z, c.Y) / tex);
                g.Tri(ia, ib, ic, n);
            }
            for (int k = 0; k < Seg; k++)
            {
                int j = (k + 1) % Seg;
                var side = Vector3.Normalize(outer0[k] - centre with { Y = 0 } + (outer0[j] - centre with { Y = 0 }));
                // Bark edge up to the spike tips.
                Face(outer0[k], outer0[j], outer1[j], "wood", side, RoadProps.WoodTex); Face(outer0[k], outer1[j], outer1[k], "wood", side, RoadProps.WoodTex);
                // Fresh wood from the tips down into the middle.
                var up = new Vector3(0, dir, 0);
                Face(outer1[k], outer1[j], inner[j], "fresh", up + side * 0.3f, Tex["fresh"]); Face(outer1[k], inner[j], inner[k], "fresh", up + side * 0.3f, Tex["fresh"]);
                Face(inner[k], inner[j], mid, "fresh", up, Tex["fresh"]);
            }
        }

        /// <summary>Where the pole's trunk stands at height y (its bow and taper, as RoadProps.Pole builds it).</summary>
        static (Vector3 c, float r) PoleAt(float y)
        {
            float t = (y + 0.6f) / 9f;
            return (new Vector3(0.05f * MathF.Sin(t * MathF.PI), y, 0.02f * MathF.Sin(t * 2.3f)), 0.148f - 0.04f * t);
        }

        // ------------------------------------------------------------------ fences

        /// <summary>A split post, round-topped, buried 0.6 m, at (x, z).</summary>
        static void Post(Geo g, float x, float z, float h, float r, int seed)
        {
            g.Use("rail");
            var prof = new List<Vector2> { new(r, -0.6f), new(r * 1.02f, 0.2f), new(r * 0.98f, h - 0.06f), new(r * 0.75f, h - 0.01f), new(0.0001f, h) };
            float lean = (Hash(seed, 7) - 0.5f) * 0.05f;
            g.Lathe(new Vector3(x, 0, z), prof, 9, Tex["rail"], null, (y, a) => new Vector2(lean * MathF.Max(0f, y) + 0.008f * MathF.Sin(3 * a + seed), 0.006f * MathF.Cos(2 * a + seed)));
        }

        /// <summary>A rough split rail from a to b, a little bowed and twisted.</summary>
        static void Rail(Geo g, Vector3 a, Vector3 b, float w, float h, int seed)
        {
            g.Use("rail");
            var d = b - a; float len = d.Length(); var dir = d / len;
            var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir)); var up = Vector3.Cross(dir, side);
            var sec = new List<Vector2> { new(-w / 2, -h / 2), new(w / 2, -h / 2 + 0.008f), new(w / 2 - 0.006f, h / 2), new(-w / 2 + 0.004f, h / 2 - 0.006f) };
            const int Steps = 6;
            for (int k = 0; k < Steps; k++)
            {
                float t0 = (float)k / Steps, t1 = (float)(k + 1) / Steps;
                Vector3 At(float t, Vector2 q)
                {
                    float sag = -0.025f * MathF.Sin(t * MathF.PI) * (0.6f + Hash(seed, 3));
                    float tw = (Hash(seed, 5) - 0.5f) * 0.3f * t;
                    var qq = new Vector2(q.X * MathF.Cos(tw) - q.Y * MathF.Sin(tw), q.X * MathF.Sin(tw) + q.Y * MathF.Cos(tw));
                    return a + dir * (len * t) + side * qq.X + up * (qq.Y + sag);
                }
                for (int e = 0; e < 4; e++)
                {
                    var q0 = sec[e]; var q1 = sec[(e + 1) % 4];
                    var p00 = At(t0, q0); var p01 = At(t0, q1); var p11 = At(t1, q1); var p10 = At(t1, q0);
                    var n = Vector3.Normalize(side * ((q0.X + q1.X) / 2) + up * ((q0.Y + q1.Y) / 2));
                    float u0 = e * 0.12f / Tex["rail"], u1 = (e + 1) * 0.12f / Tex["rail"];
                    g.Quad(p00, p01, p11, p10, new Vector2(u0, len * t0 / Tex["rail"]), new Vector2(u1, len * t0 / Tex["rail"]), new Vector2(u1, len * t1 / Tex["rail"]), new Vector2(u0, len * t1 / Tex["rail"]), n);
                }
            }
            // End grain.
            foreach (var (p, nn) in new[] { (a, -dir), (b, dir) })
            {
                var c = new Vector3[4]; for (int e = 0; e < 4; e++) c[e] = p + side * sec[e].X + up * sec[e].Y;
                g.Use("fresh").Quad(c[0], c[1], c[2], c[3], new Vector2(0, 0), new Vector2(0.1f, 0), new Vector2(0.1f, 0.1f), new Vector2(0, 0.1f), nn);
            }
        }

        static Geo EndPost(float r, float h, int seed) { var g = new Geo(); Post(g, 0f, 0f, h, r, seed); return g; }

        /// <summary>Post-and-rail bay: post at z = 0, two rails to z = 4 (the next bay's post, or an end post, closes it).</summary>
        static Geo RailFence(bool broken)
        {
            var g = new Geo();
            const float L = 4f;
            if (!broken)
            {
                Post(g, 0f, 0f, 1.25f, 0.07f, 1);
                Rail(g, new Vector3(0.07f, 1.02f, -0.05f), new Vector3(0.07f, 1.0f, L + 0.05f), 0.08f, 0.11f, 11);
                Rail(g, new Vector3(0.07f, 0.55f, -0.05f), new Vector3(0.07f, 0.56f, L + 0.05f), 0.08f, 0.1f, 12);
                return g;
            }
            // Post snapped and leaning out, rails broken in two and lying in the grass.
            var lean = Matrix4x4.CreateRotationX(1.2f) * Matrix4x4.CreateTranslation(0, 0.08f, 0);
            var post = new Geo(); Post(post, 0f, 0f, 1.25f, 0.07f, 1); Add(g, ClipY(post, 0.05f, false), lean);
            Post(g, 0f, 0f, 0.25f, 0.07f, 2);
            Rail(g, new Vector3(0.3f, 0.06f, 0.1f), new Vector3(0.6f, 0.05f, 2.1f), 0.08f, 0.11f, 21);
            Rail(g, new Vector3(0.5f, 0.06f, 2.2f), new Vector3(-0.2f, 0.07f, 4.0f), 0.08f, 0.11f, 22);
            Rail(g, new Vector3(-0.3f, 0.05f, 0.4f), new Vector3(-0.6f, 0.06f, 1.9f), 0.08f, 0.1f, 23);
            Rail(g, new Vector3(-0.1f, 0.3f, 2.4f), new Vector3(0.1f, 0.05f, 3.9f), 0.08f, 0.1f, 24);
            return g;
        }

        /// <summary>Garden picket bay: post at z = 0, two rails, pickets with pointed tops to z = 3.</summary>
        static Geo PicketFence(bool broken)
        {
            var g = new Geo();
            const float L = 3f;
            var flat = broken ? Matrix4x4.CreateRotationZ(1.45f) * Matrix4x4.CreateTranslation(0.05f, 0.12f, 0) : Matrix4x4.Identity;
            if (broken) Post(g, 0f, 0f, 0.3f, 0.06f, 3); else Post(g, 0f, 0f, 1.15f, 0.06f, 3);
            var body = new Geo();
            Rail(body, new Vector3(0.06f, 0.85f, -0.02f), new Vector3(0.06f, 0.85f, L + 0.02f), 0.045f, 0.07f, 31);
            Rail(body, new Vector3(0.06f, 0.3f, -0.02f), new Vector3(0.06f, 0.3f, L + 0.02f), 0.045f, 0.07f, 32);
            body.Use("plank");
            int n = 0;
            for (float z = 0.12f; z < L - 0.05f; z += 0.13f, n++)
            {
                float h = 1.0f + (Hash(n, 41) - 0.5f) * 0.04f, w = 0.075f, x = 0.1f;
                // Board with a pointed top: the outline (along z, up y) extruded 18 mm in x.
                var outline = new List<Vector2> { new(z - w / 2, 0.08f), new(z + w / 2, 0.08f), new(z + w / 2, h - 0.06f), new(z, h), new(z - w / 2, h - 0.06f) };
                body.Extrude(outline, 0f, 0.018f, Tex["plank"], new Matrix4x4(0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, x, 0, 0, 1));
            }
            Add(g, body, flat);
            if (broken) { Rail(g, new Vector3(0.9f, 0.05f, 0.6f), new Vector3(1.2f, 0.06f, 2.5f), 0.045f, 0.07f, 39); }
            return g;
        }

        static void Add(Geo g, Geo o, Matrix4x4 m)
        {
            int b = g.P.Count;
            for (int i = 0; i < o.P.Count; i++) g.V(Vector3.Transform(o.P[i], m), Vector3.Normalize(Vector3.TransformNormal(o.N[i], m)), o.UV[i]);
            for (int k = 0; k < o.Mats.Count; k++) { g.Use(o.Mats[k]); var t = g.Tris[g.Mats.IndexOf(o.Mats[k])]; foreach (int i in o.Tris[k]) t.Add(i + b); }
        }

        // ------------------------------------------------------------------ haystack

        /// <summary>A field haystack built round a pole: bellied, tapering to a combed cap, straw hanging ragged at the
        /// eaves; or (flat) what a tank leaves of it.</summary>
        static Geo Haystack(bool flat)
        {
            var g = new Geo();
            var prof = new List<Vector2>();
            if (!flat)
            {
                float[] ys = { -0.1f, 0.15f, 0.5f, 0.9f, 1.4f, 1.9f, 2.4f, 2.9f, 3.3f, 3.6f, 3.85f, 4.0f };
                float[] rs = { 1.75f, 1.9f, 2.0f, 2.02f, 1.95f, 1.78f, 1.5f, 1.15f, 0.8f, 0.5f, 0.25f, 0.06f };
                for (int i = 0; i < ys.Length; i++) prof.Add(new Vector2(rs[i], ys[i]));
            }
            else
            {
                float[] ys = { -0.1f, 0.15f, 0.35f, 0.55f, 0.7f, 0.78f };
                float[] rs = { 3.0f, 2.8f, 2.3f, 1.6f, 0.8f, 0.05f };
                for (int i = 0; i < ys.Length; i++) prof.Add(new Vector2(rs[i], ys[i]));
            }
            g.Use("straw");
            g.Lathe(Vector3.Zero, prof, 40, Tex["straw"], null, (y, a) =>
            {
                float fade = MathF.Max(0f, 1f - y / (flat ? 0.75f : 3.95f)); float n = fade * 0.06f * MathF.Sin(5 * a + y * 1.3f) + fade * (0.04f * MathF.Sin(11 * a - y * 2.1f) + 0.025f * MathF.Sin(23 * a + y * 4f));
                float lop = flat ? 0.4f * MathF.Sin(2 * a + 0.7f) * MathF.Max(0f, 1f - y / 0.7f) : 0.1f * MathF.Sin(a + 0.4f) * MathF.Min(1f, y / 3f) * MathF.Max(0f, 1f - y / 4f); // settled to one side
                return new Vector2(MathF.Cos(a) * (n + lop), MathF.Sin(a) * (n + lop));
            });
            // Ragged straw skirt: short drooping cards round the belly, both sides drawn.
            int k = 0;
            for (float a = 0; a < MathF.Tau - 0.01f && !flat; a += MathF.Tau / 34f, k++)
            {
                float r = 2.0f + 0.03f, y = 0.95f + (Hash(k, 61) - 0.5f) * 0.2f;
                var o = new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
                var t = new Vector3(-MathF.Sin(a), 0, MathF.Cos(a)) * 0.22f;
                var down = new Vector3(MathF.Cos(a) * 0.12f, -0.4f - Hash(k, 62) * 0.2f, MathF.Sin(a) * 0.12f);
                var n = Vector3.Normalize(new Vector3(MathF.Cos(a), 0.3f, MathF.Sin(a)));
                g.Quad(o - t, o + t, o + t + down, o - t + down, new Vector2(a * 2f, y), new Vector2(a * 2f + 0.5f, y), new Vector2(a * 2f + 0.5f, y - 0.5f), new Vector2(a * 2f, y - 0.5f), n);
                g.Quad(o - t, o - t + down, o + t + down, o + t, new Vector2(a * 2f, y), new Vector2(a * 2f, y - 0.5f), new Vector2(a * 2f + 0.5f, y - 0.5f), new Vector2(a * 2f + 0.5f, y), -n);
            }
            if (!flat)
            {
                // The stack pole standing out of the top, and a crossed binding of twisted straw ropes over the cap.
                g.Use("rail");
                g.Cyl(new Vector3(0.05f, 3.4f, 0.03f), 1.1f, 0.06f, 0.045f, 8, Tex["rail"]);
            }
            else
            {
                g.Use("rail");
                g.Cyl(Vector3.Zero, 3.6f, 0.06f, 0.045f, 8, Tex["rail"], true, Matrix4x4.CreateRotationZ(1.52f) * Matrix4x4.CreateRotationY(0.6f) * Matrix4x4.CreateTranslation(0.4f, 0.55f, 0.2f));
            }
            return g;
        }

        // ------------------------------------------------------------------ run

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var atlas = MakeAtlas(src);
            atlas.Write(outDir);
            var pole = RoadProps.Pole();
            var (cb, rb) = PoleAt(BreakY);
            var basePiece = ClipY(pole, BreakY, true); Splinters(basePiece, cb, rb, 1f, 5);
            var (ct, rt) = PoleAt(BreakY + 0.2f);
            var topPiece = ClipY(pole, BreakY + 0.2f, false); Splinters(topPiece, ct, rt, -1f, 9);
            var models = new List<(string file, Geo g)>
            {
                ("MeadowPole_01", pole), ("MeadowPole_01@base", basePiece), ("MeadowPole_01@top", topPiece),
                ("MeadowGuardrail_01", RoadProps.Guardrail()), ("MeadowGuardrailEnd_01", RoadProps.GuardrailEnd()),
                ("MeadowGuardrailPost_01", RoadProps.GuardrailPost()), ("MeadowGuardrailBent_01", RoadProps.GuardrailBent()), ("MeadowPost_01", RoadProps.Delineator()),
                ("MeadowFence_01", RailFence(false)), ("MeadowFenceBroken_01", RailFence(true)),
                ("MeadowFence_02", PicketFence(false)), ("MeadowFenceBroken_02", PicketFence(true)),
                ("MeadowHaystack_01", Haystack(false)), ("MeadowHaystackFlat_01", Haystack(true)), ("MeadowFencePost_01", EndPost(0.07f, 1.25f, 1)), ("MeadowFencePost_02", EndPost(0.06f, 1.15f, 3)),
            };
            var baked = new List<(string, Geo)>();
            foreach (var (file, g) in models)
            {
                var b = atlas.Bake(g);
                baked.Add((file, b));
                string mtl = (file.Contains('@') ? file[..file.IndexOf('@')] : file) + ".mtl";
                b.WriteObj(Path.Combine(outDir, file + ".obj"), mtl);
                atlas.WriteMtl(Path.Combine(outDir, mtl));
                var (mn, mx) = b.Bounds();
                Console.WriteLine($"{file}: {b.P.Count} verts, {b.Tris[0].Count / 3} tris, bounds {mn} .. {mx}");
            }
            File.WriteAllText(Path.Combine(outDir, "Props.txt"),
                "Generated by Prerender props, one texture atlas (PropAtlas). Textures CC0 1.0: ambientCG Wood075, Metal037, Plastic010, Plastic012A, " +
                "Plastic013A, Plastic013B; Poly Haven rough_wood, weathered_brown_planks, thatch_roof_angled.\r\n" +
                FormattableString.Invariant($"Pole wires at y {RoadProps.WireY}, x {string.Join(" ", RoadProps.WireX)}; break at y {BreakY}\r\n"));
            if (preview != null) Preview(baked, atlas, outDir, preview);
        }

        static void Preview(List<(string file, Geo g)> models, Atlases.Atlas atlas, string outDir, string preview)
        {
            Directory.CreateDirectory(preview);
            var mats = new List<Lit.LitMaterial> { atlas.Lit(outDir) }; var index = new Dictionary<string, int> { ["atlas"] = 0 };
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("8fa3b5"), bottom = V.Hex("4b5560");
            foreach (var (file, g) in models)
            {
                if (file.StartsWith("MeadowGuardrail") && file != "MeadowGuardrail_01") continue;
                var lm = g.ToLit(index);
                var (mn, mx) = g.Bounds(); var size = mx - mn;
                var view = new Lit.LitView(new Vector3(-0.8f, 0.45f, -0.6f));
                if (file.EndsWith("@base")) view = new Lit.LitView(new Vector3(-0.7f, 0.5f, -0.6f), 1.8f, new Vector3(0, BreakY, 0));
                if (file.EndsWith("@top")) view = new Lit.LitView(new Vector3(-0.7f, -0.25f, -0.6f), 8f, new Vector3(0, BreakY + 0.2f, 0));
                cells.Add((file, $"{size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m", Lit.LitRenderer.Render(lm, mats, view, 460, 460, top, bottom)));
                if (file == "MeadowPole_01") cells.Add((file + " top", "crossarm, insulators", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.6f, 0.35f, -0.8f), 5.5f, new Vector3(0, RoadProps.CrossY, 0)), 460, 460, top, bottom)));
                if (file == "MeadowFence_02") cells.Add((file + " close", "pickets", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.9f, 0.3f, -0.3f), 2.5f, new Vector3(0, 0.7f, 1f)), 460, 460, top, bottom)));
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "props.png"), "Meadow props (generated, one atlas, CC0 textures)", cells, 5);
        }
    }
}
