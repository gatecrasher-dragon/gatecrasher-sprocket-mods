using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Bake = ModuleOverhaul.Models.Bake;
using TrackExpansion.Models;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace Prerender;

/// <summary>
/// Track Expansion texture bake: each part unwrapped into one atlas and baked into the four vanilla maps (base
/// colour, ARM, normal, DPM) with the Module Overhaul baker. Sub 0 tank paint, 1 the shared rubber (Rubber.cs),
/// 2 bare track steel. All three take grime. Writes the maps and a review sheet per part. Lower LODs are the same
/// design built with fewer segments; they reuse LOD 0's atlas (each triangle mapped through the LOD 0 chart it lies
/// on), so every LOD carries the full texture set.
/// </summary>
static class TrackBake
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");

    static readonly Bake.Finish Paint = new() { Name = "tank paint", Colour = new(0.36f, 0.38f, 0.27f), Smooth = 0.45f, TankPaint = true, Grime = true, Wear = Bake.Wear.PaintChip };
    /// <summary>Bare track steel: the game's own RHA steel (Sprocket's RHAMetal base colour and ARM, read from its
    /// rhamaterial bundle into TrackExpansion\Assets\source, kept out of the repo) as the base layer, tiled once a metre,
    /// so our links sit with the game's unpainted plates. Never painted (user, 2026-12-19).</summary>
    static readonly Bake.Finish TrackSteel = new() { Name = "track steel", Colour = new(0.31f, 0.31f, 0.31f), Metal = 0.95f, Smooth = 0.33f, Grime = true, Wear = Bake.Wear.Metal, BaseLayer = Rha };

    const float RhaTileMetres = 1f;
    const float RhaShade = 0.8f;   // the RHA colour a little darker for track steel (user, 2026-12-20)
    static (int W, byte[] Px)? rhaBase, rhaArm;

    static (int W, byte[] Px) Bmp(string name)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TrackExpansion", "Assets", "source", name + ".bmp"));
        var b = File.ReadAllBytes(path);
        int off = BitConverter.ToInt32(b, 10), w = BitConverter.ToInt32(b, 18);
        return (w, b[off..]);   // BGRA, bottom row first
    }

    /// <summary>Bilinear, wrapped sample of a BGRA map at uv (tiles), channel c (0 B, 1 G, 2 R), 0..1.</summary>
    static float Sample((int W, byte[] Px) m, Vector2 uv, int c)
    {
        int w = m.W;
        float fx = (uv.X - MathF.Floor(uv.X)) * w - 0.5f, fy = (uv.Y - MathF.Floor(uv.Y)) * w - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float P(int x, int y) => m.Px[4 * ((((y % w) + w) % w) * w + (((x % w) + w) % w)) + c] / 255f;
        return (P(x0, y0) * (1 - tx) + P(x0 + 1, y0) * tx) * (1 - ty) + (P(x0, y0 + 1) * (1 - tx) + P(x0 + 1, y0 + 1) * tx) * ty;
    }

    static (Vector3 Colour, float Smooth, float Metal) Rha(Vector2 uvMetres)
    {
        rhaBase ??= Bmp("RHAMetal_BaseColour"); rhaArm ??= Bmp("RHAMetal_ARM");
        var uv = uvMetres / RhaTileMetres;
        var col = new Vector3(Sample(rhaBase.Value, uv, 2), Sample(rhaBase.Value, uv, 1), Sample(rhaBase.Value, uv, 0));
        return (col * RhaShade, 1f - Sample(rhaArm.Value, uv, 1), Sample(rhaArm.Value, uv, 0));
    }

    /// <summary>The shared rubber; tread(position, normal) says which points are the worn running face.</summary>
    static Bake.Finish RubberFinish(Func<Vector3, Vector3, bool> tread) => new()
    {
        Name = "rubber", Colour = Rubber.Colour, Smooth = Rubber.Smoothness, Grime = true, Wear = Bake.Wear.None,
        Surface = (uv, p, n) => Rubber.Sample(uv, tread(p, n)),
    };

    /// <summary>Wheels turn about X: the running face is the rubber facing outward from the axle.</summary>
    static bool WheelTread(Vector3 p, Vector3 n)
    {
        var radial = new Vector3(0f, p.Y, p.Z);
        return radial.LengthSquared() > 1e-8f && Vector3.Dot(n, Vector3.Normalize(radial)) > 0.8f;
    }

    /// <summary>The packed normal map (x in alpha, y in green) as an ordinary x, y, z picture.</summary>
    static byte[] NormalRgb(byte[] n) { var o = (byte[])n.Clone(); for (int i = 0; i < o.Length; i += 4) { o[i] = n[i + 3]; o[i + 2] = 255; } return o; }

    /// <summary>
    /// Sprocket teeth: the track's connectors rub the tooth flanks, gap bottoms and tips bare long before the rest.
    /// Full wear on the tooth's edge faces, fading over 45 mm into the plate faces. Only the two tooth plates.
    /// </summary>
    static float ToothWear(Vector3 p, Vector3 n)
    {
        if (MathF.Abs(p.X) < 0.240f) return 0f;
        float r = MathF.Sqrt(p.Y * p.Y + p.Z * p.Z);
        float d = (float)M26.SprocketOutline(Math.Atan2(p.Z, p.Y)) - r;            // metres in from the toothed edge
        float face = Math.Clamp(1f - d / 0.045f, 0f, 1f);
        return face * MathF.Sqrt(face);
    }

    public static void Run(string outDir, string which)
    {
        string o = Path.Combine(outDir, "tracks", "bake");
        Directory.CreateDirectory(o);
        // LODs (vanilla: wheels 3, links 2). Wheel sectors (20) and sprocket sectors (13) fall on segment edges at
        // every LOD's segment count, so a lower LOD's band never crosses a chart cut.
        if (which is "all" or "wheel")
            Part(o, "m26-road-wheel", "M26 road wheel", new[] { M26.RoadWheel(240, false), M26.RoadWheel(120, true), M26.RoadWheel(60, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.38f, 20);
        if (which is "all" or "sprocket")
            Part(o, "m26-sprocket", "M26 drive sprocket", new[] { M26.Sprocket(156, 64, false), M26.Sprocket(78, 20, true), M26.Sprocket(78, 8, true) },
                 WheelTread, 2048, new Vector3(0.8f, 0.35f, 1f), 0.42f, 13, ToothWear);
        if (which is "all" or "link")
            Part(o, "m26-t80e1-link", "M26 T80E1 track link", new[] { M26.TrackLink(false), M26.TrackLink(true) },
                 (p, n) => true, 1024, new Vector3(0.8f, -0.9f, 1f), 0.33f, 0);
    }

    /// <summary>The plugin's copy of a baked part: every LOD's mesh with its atlas uv (TrackExpansion\Assets\file.temesh,
    /// "TEM2": LOD count, then per LOD vertex count, index count, positions, normals, uvs, indices) and the four maps
    /// as RGBA PNGs (top row first, as Texture2D.LoadImage reads them).</summary>
    static void Export(string file, List<(ModuleOverhaul.Models.StereoModel.Mesh Mesh, Vector2[] UV)> lods, Bake.Maps maps)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TrackExpansion", "Assets");
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);
        var counts = new List<string>();
        using (var w = new BinaryWriter(File.Create(Path.Combine(dir, file + ".temesh"))))
        {
            w.Write(0x324D4554); // "TEM2"
            w.Write(lods.Count);
            foreach (var (m, uv) in lods)
            {
                // Vertices shared where position, normal and atlas uv all match.
                var index = new Dictionary<(Vector3, Vector3, Vector2), int>();
                var P = new List<Vector3>(); var N = new List<Vector3>(); var U = new List<Vector2>(); var T = new List<int>();
                for (int i = 0; i < m.T.Count; i++)
                {
                    int v = m.T[i];
                    var key = (m.P[v], m.N[v], uv[v]);
                    if (!index.TryGetValue(key, out int k)) { k = P.Count; index[key] = k; P.Add(m.P[v]); N.Add(m.N[v]); U.Add(uv[v]); }
                    T.Add(k);
                }
                w.Write(P.Count); w.Write(T.Count);
                for (int i = 0; i < P.Count; i++) { w.Write(P[i].X); w.Write(P[i].Y); w.Write(P[i].Z); }
                for (int i = 0; i < P.Count; i++) { w.Write(N[i].X); w.Write(N[i].Y); w.Write(N[i].Z); }
                for (int i = 0; i < P.Count; i++) { w.Write(U[i].X); w.Write(U[i].Y); }
                foreach (int t in T) w.Write(t);
                counts.Add($"{T.Count / 3:N0}");
            }
        }
        foreach (var (name, rgba) in new[] { ("base", maps.Base), ("arm", maps.Arm), ("normal", maps.Normal), ("dpm", maps.Dpm) })
        {
            int s = maps.Size;
            var bgra = new byte[rgba.Length];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int src = 4 * ((s - 1 - y) * s + x), dst = 4 * (y * s + x);
                    bgra[dst] = rgba[src + 2]; bgra[dst + 1] = rgba[src + 1]; bgra[dst + 2] = rgba[src]; bgra[dst + 3] = rgba[src + 3];
                }
            Prerender.Road.RoadProps.SaveBytes(bgra, s, Path.Combine(dir, $"{file}-{name}.png"));
        }
        Console.WriteLine($"{file}: exported LOD triangles {string.Join(" / ", counts)} to {dir}");
    }

    /// <summary>The bake mesh of a design: one vertex per triangle corner, long bands cut into `sectors` angular
    /// sectors round the axle (X) so the strips pack short. Each sector's uv moves by a whole number of rubber tiles,
    /// so the texture stays seamless.</summary>
    static ModuleOverhaul.Models.StereoModel.Mesh Prep(Gear.Mesh g, int sectors)
    {
        var m = new ModuleOverhaul.Models.StereoModel.Mesh();
        for (int i = 0; i < g.T.Count; i++) { int v = g.T[i]; m.P.Add(g.P[v]); m.N.Add(g.N[v]); m.UV.Add(g.UV[v]); m.T.Add(i); }
        m.Sub.AddRange(g.Sub);
        if (sectors > 0)
            for (int t = 0; t < m.T.Count / 3; t++)
            {
                int a = m.T[3 * t], b = m.T[3 * t + 1], cc = m.T[3 * t + 2];
                var n = Vector3.Normalize(Vector3.Cross(m.P[b] - m.P[a], m.P[cc] - m.P[a]));
                if (float.IsNaN(n.X) || MathF.Abs(n.X) > 0.7f) continue;              // faces keep their round charts
                var mid = (m.P[a] + m.P[b] + m.P[cc]) / 3f;
                double ang = Math.Atan2(mid.Z, mid.Y) + Math.PI;
                int k = (int)(ang / (2 * Math.PI) * sectors) % sectors;
                var off = new Vector2(k * 50f * Rubber.TileMetres, 0f);
                foreach (int v in new[] { a, b, cc }) m.UV[v] += off;
            }
        return m;
    }

    /// <summary>
    /// Atlas uv for a lower LOD: each of its triangles finds the LOD 0 triangle it lies on (same finish, facing the
    /// same way, nearest in position and in uv metres), and its corners go through that triangle's chart. The design's
    /// uv metres do not depend on the segment count, so the texture lands where LOD 0 has it.
    /// </summary>
    static Vector2[] Transfer(ModuleOverhaul.Models.StereoModel.Mesh m0, Bake.Charts ch, ModuleOverhaul.Models.StereoModel.Mesh lod, out int clamped)
    {
        const float Cell = 0.01f;
        int n0 = m0.T.Count / 3;
        var cen = new Vector3[n0]; var nrm = new Vector3[n0]; var uvc = new Vector2[n0];
        var grid = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) C(Vector3 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell), (int)MathF.Floor(p.Z / Cell));
        for (int t = 0; t < n0; t++)
        {
            Vector3 a = m0.P[m0.T[3 * t]], b = m0.P[m0.T[3 * t + 1]], c = m0.P[m0.T[3 * t + 2]];
            var cr = Vector3.Cross(b - a, c - a);
            if (cr.LengthSquared() < 1e-20f) continue;
            nrm[t] = Vector3.Normalize(cr);
            cen[t] = (a + b + c) / 3f;
            uvc[t] = (m0.UV[m0.T[3 * t]] + m0.UV[m0.T[3 * t + 1]] + m0.UV[m0.T[3 * t + 2]]) / 3f;
            var k = C(cen[t]);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(t);
        }
        var uv = new Vector2[lod.P.Count];
        clamped = 0;
        for (int t = 0; t < lod.T.Count / 3; t++)
        {
            int ia = lod.T[3 * t], ib = lod.T[3 * t + 1], ic = lod.T[3 * t + 2];
            Vector3 a = lod.P[ia], b = lod.P[ib], c = lod.P[ic];
            var cr = Vector3.Cross(b - a, c - a);
            var n = cr.LengthSquared() > 1e-20f ? Vector3.Normalize(cr) : Vector3.UnitX;
            var cp = (a + b + c) / 3f;
            var cu = (lod.UV[ia] + lod.UV[ib] + lod.UV[ic]) / 3f;
            int sub = lod.Sub[t];
            int best = -1; float bestScore = float.MaxValue;
            var k0 = C(cp);
            for (int r = 1; r <= 6 && best < 0; r += 2)
                for (int x = -r; x <= r; x++)
                    for (int y = -r; y <= r; y++)
                        for (int z = -r; z <= r; z++)
                        {
                            if (!grid.TryGetValue((k0.Item1 + x, k0.Item2 + y, k0.Item3 + z), out var l)) continue;
                            foreach (int t0 in l)
                            {
                                if (m0.Sub[t0] != sub) continue;
                                float d = Vector3.Dot(n, nrm[t0]);
                                if (d < 0.3f) continue;
                                float s = Vector3.DistanceSquared(cp, cen[t0]) + Vector2.DistanceSquared(cu, uvc[t0]) + (1f - d) * 1e-4f;
                                if (s < bestScore) { bestScore = s; best = t0; }
                            }
                        }
            if (best < 0) throw new InvalidOperationException($"LOD triangle {t} at {cp} has no LOD 0 triangle under it");
            int chart = ch.Of[best];
            foreach (int v in new[] { ia, ib, ic })
            {
                uv[v] = ch.Map(chart, lod.UV[v]);
                var d = lod.UV[v] - ch.Lo[chart];
                if (ch.Turn[chart]) d = new Vector2(d.Y, d.X);
                var px = ch.At[chart] + d * ch.Scale;
                if (Vector2.Distance(px, uv[v] * ch.Size) > 1.5f) clamped++;
            }
        }
        return uv;
    }

    static void Part(string o, string file, string title, Gear.Mesh[] designs, Func<Vector3, Vector3, bool> tread, int size, Vector3 view, float fit, int sectors, Func<Vector3, Vector3, float> wear = null)
    {
        var m = Prep(designs[0], sectors);
        var paint = wear == null ? Paint : new Bake.Finish { Name = Paint.Name, Colour = Paint.Colour, Smooth = Paint.Smooth, TankPaint = true, Grime = true, Wear = Paint.Wear, WearBoost = wear };
        var finishes = new[] { paint, RubberFinish(tread), TrackSteel };
        var (mesh, maps) = BakePreview.Baked(m, finishes, size, title);
        Bake.Unwrap(m, size, out _, out var charts);
        var lods = new List<(ModuleOverhaul.Models.StereoModel.Mesh, Vector2[])> { (m, maps.UV) };
        var lodMeshes = new List<LitMesh> { mesh };
        for (int i = 1; i < designs.Length; i++)
        {
            var li = Prep(designs[i], sectors);
            var uv = Transfer(m, charts, li, out int clamped);
            Console.WriteLine($"{title} LOD {i}: {li.T.Count / 3:N0} triangles, {clamped} corners kept inside their chart");
            lods.Add((li, uv));
            var lm = new LitMesh();
            for (int k = 0; k < li.T.Count; k++) { int v = li.T[k]; lm.P.Add(li.P[v]); lm.N.Add(li.N[v]); lm.UV.Add(uv[v]); }
            for (int t = 0; t < li.T.Count / 3; t++) lm.Material.Add(0);
            lodMeshes.Add(lm);
        }
        Export(file, lods, maps);

        string dir = Path.Combine(o, file);
        Directory.CreateDirectory(dir);
        foreach (var (name, bytes, srgb) in new[] { ("base", maps.Base, true), ("arm", maps.Arm, false), ("normal", maps.Normal, false), ("dpm", maps.Dpm, false) })
            BakePreview.Atlas(bytes, size, size).Save(Path.Combine(dir, $"{file}-{name}.png"));

        Image R(LitMaterial mat, Vector3 dir2) => LitRenderer.Render(mesh, new[] { mat }, new LitView(dir2), 600, 600, BgTop, BgBottom, fit);
        var cells = new List<(string, string, Image)>
        {
            ("factory new", "condition 1, no grime", R(BakePreview.Material(maps, 1f, 0f), view)),
            ("in service", "condition 0.6, grime 0.4", R(BakePreview.Material(maps, 0.6f, 0.4f), view)),
            ("hard used", "condition 0.25, grime 0.8", R(BakePreview.Material(maps, 0.25f, 0.8f), view)),
            ("unpainted", "base colour only", R(BakePreview.Material(maps, -1f, 0f), view * new Vector3(-1f, 1f, 1f))),
            ("base colour", $"{size} atlas", BakePreview.Atlas(maps.Base, size, 600)),
            ("normal", "grain, cracks, chips", BakePreview.Atlas(NormalRgb(maps.Normal), size, 600)),
            ("occlusion", "ARM red", BakePreview.Atlas(maps.Arm, size, 600, 0)),
            ("wear order", "DPM green: edges first", BakePreview.Atlas(maps.Dpm, size, 600, 1)),
        };
        string path = Path.Combine(o, file + ".png");
        LitRenderer.Sheet(path, title + " - baked maps", cells, 4);
        Console.WriteLine("written to " + path);

        // LOD sheet: every LOD in service, from the front and the back, on the same atlas.
        var service = BakePreview.Material(maps, 0.6f, 0.4f);
        var lodCells = new List<(string, string, Image)>();
        for (int i = 0; i < lodMeshes.Count; i++)
            lodCells.Add(($"LOD {i}", $"{lods[i].Item1.T.Count / 3:N0} triangles", LitRenderer.Render(lodMeshes[i], new[] { service }, new LitView(view), 600, 600, BgTop, BgBottom, fit)));
        for (int i = 0; i < lodMeshes.Count; i++)
            lodCells.Add(($"LOD {i}, back", "", LitRenderer.Render(lodMeshes[i], new[] { service }, new LitView(view * new Vector3(-1f, 1f, 1f)), 600, 600, BgTop, BgBottom, fit)));
        string lodPath = Path.Combine(o, file + "-lods.png");
        LitRenderer.Sheet(lodPath, title + " - LODs", lodCells, lodMeshes.Count);
        Console.WriteLine("written to " + lodPath);
    }
}
