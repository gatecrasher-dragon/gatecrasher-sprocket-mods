using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Prerender.Lit;
using Bake = ModuleOverhaul.Models.Bake;

namespace Prerender;

/// <summary>
/// Designer part icons for Track Expansion: every baked part in TrackExpansion\Assets (its .temesh and maps, as the
/// plugin loads them), rendered like the Module Overhaul part icons (128x128, transparent) and saved beside the maps
/// as icon-[asset].png. Wheels and sprockets are seen on their outer face, links from above on their outer side.
/// </summary>
static class TrackIcons
{
    public static void Run(string outDir, string only)
    {
        string dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "TrackExpansion", "Assets"));
        string o = Path.Combine(outDir, "trackicons");
        Directory.CreateDirectory(o);
        var sheet = new List<(string, string, Image)>();
        var files = Directory.GetFiles(dir, "*.temesh");
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var f in files)
        {
            string key = Path.GetFileNameWithoutExtension(f);
            if (only != "all" && key != only) continue;
            var mesh = Read(f, out var lo, out var hi);
            var maps = new Bake.Maps { Base = Map(dir, key, "base", out int size), Arm = Map(dir, key, "arm", out _), Normal = Map(dir, key, "normal", out _), Dpm = Map(dir, key, "dpm", out _) };
            maps.Size = size;
            var mat = BakePreview.Material(maps, 1f, 0f);
            var s = hi - lo;
            bool link = key.Contains("link") || s.X > 1.6f * Math.Max(s.Y, s.Z) || Math.Abs(s.Y - s.Z) > 0.25f * Math.Max(s.Y, s.Z);
            // Links: seen from the wheel side as they lie in the file (user, 2026-12-29: the tread-up view showed only the
            // ground face), and lit brighter (bare dark steel).
            var dirTo = link ? new Vector3(0.55f, 0.8f, 0.75f) : new Vector3(0.95f, 0.38f, 0.62f);
            float exposure = LitRenderer.Exposure;
            if (link) LitRenderer.Exposure = exposure * 2.6f;
            float r = s.Length() * 0.5f * (link ? 0.98f : 1.0f);
            PartIcons.Icon(o, new[] { "icon-" + key }, mesh, new[] { mat }, dirTo, (lo + hi) * 0.5f, r, sheet);
            LitRenderer.Exposure = exposure;
            File.Copy(Path.Combine(o, "icon-" + key + ".png"), Path.Combine(dir, "icon-" + key + ".png"), true);
            Console.WriteLine($"{key}: {(link ? "link" : "wheel")} {s.X:0.00} x {s.Y:0.00} x {s.Z:0.00} m");
        }
        if (sheet.Count > 0)
        {
            string path = Path.Combine(o, "track_icons.png");
            LitRenderer.Sheet(path, "Track Expansion part icons (2x, on the designer grey)", sheet, 8);
            Console.WriteLine("written to " + path);
        }
    }

    /// <summary>LOD 0 of a TEM2 file, one vertex per triangle corner.</summary>
    static LitMesh Read(string file, out Vector3 lo, out Vector3 hi)
    {
        using var r = new BinaryReader(File.OpenRead(file));
        if (r.ReadInt32() != 0x324D4554) throw new InvalidDataException(file + ": not a TEM2 mesh");
        r.ReadInt32();
        int nv = r.ReadInt32(), ni = r.ReadInt32();
        var p = new Vector3[nv]; var n = new Vector3[nv]; var uv = new Vector2[nv];
        for (int i = 0; i < nv; i++) p[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        for (int i = 0; i < nv; i++) n[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        for (int i = 0; i < nv; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
        var m = new LitMesh();
        lo = new(float.MaxValue); hi = new(float.MinValue);
        for (int i = 0; i < ni; i++)
        {
            int v = r.ReadInt32();
            m.P.Add(p[v]); m.N.Add(n[v]); m.UV.Add(uv[v]);
            lo = Vector3.Min(lo, p[v]); hi = Vector3.Max(hi, p[v]);
            if (i % 3 == 0) m.Material.Add(0);
        }
        return m;
    }

    /// <summary>A map PNG back as the bake holds it (RGBA, bottom row first), at 1024 at most.</summary>
    static byte[] Map(string dir, string key, string map, out int size)
    {
        using var b = new Bitmap(Path.Combine(dir, $"{key}-{map}.png"));
        int s = b.Width, step = Math.Max(1, s / 1024);
        size = s / step;
        var d = b.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var src = new byte[s * s * 4];
        Marshal.Copy(d.Scan0, src, 0, src.Length); b.UnlockBits(d);
        var o = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int from = 4 * ((s - 1 - y * step) * s + x * step), to = 4 * (y * size + x);
                o[to] = src[from + 2]; o[to + 1] = src[from + 1]; o[to + 2] = src[from]; o[to + 3] = src[from + 3];
            }
        return o;
    }
}
