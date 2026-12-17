using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender.Breeches;

/// <summary>Lit previews of the six breech models. Run: dotnet run -c Release -- [out folder] breeches</summary>
internal static class BreechPreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");
    internal static LitMaterial[] materials;

    /// <summary>For the renderer: mirrored in x (the game is left-handed, the renderer right-handed).</summary>
    internal static LitMesh ForRender(PMesh m)
    {
        var o = new LitMesh();
        m = m.MirrorX();
        o.P = m.P; o.N = m.N; o.UV = m.UV;
        foreach (var t in m.T) o.Material.Add(t.group == Group.Context ? materials.Length - 1 : (int)t.look);
        return o;
    }

    static LitView Look(float x, float y, float z, float zoom = 1f, Vector3? focus = null) => new LitView(new Vector3(-x, y, z), zoom, focus);

    /// <summary>One model only, close up with the block closed and open: for trying a change before it goes on every sheet.</summary>
    public static void Example(string outDir, int index = 0)
    {
        string o = Path.Combine(outDir, "breeches");
        Directory.CreateDirectory(o);
        BuildMaterials();
        const float propellant = 4f;
        var l = Breech.All[index];
        var ringAt = new Vector3(0f, 0f, -(Breech.DefaultBlockDepth + propellant) + 1.3f);
        var cells = new List<(string, string, Image)>();
        foreach (bool isOpen in new[] { false, true })
        {
            var mesh = ForRender(Breech.Build(l, propellant, 0f, isOpen ? 1f : 0f));
            var view = isOpen ? Look(-0.45f, 0.55f, -1f, 2.3f, ringAt) : Look(-0.7f, 0.4f, -0.8f, 2.3f, ringAt);
            cells.Add((l.Title, isOpen ? "block open" : "block closed", LitRenderer.Render(mesh, materials, view, 900, 700, BgTop, BgBottom, 4.6f)));
        }
        cells.Add((l.Title, "whole model", LitRenderer.Render(ForRender(Breech.Build(l, propellant)), materials, Look(-0.8f, 0.5f, -0.75f, 1.05f), 900, 700, BgTop, BgBottom)));
        cells.Add((l.Title, "recoiled, block open", LitRenderer.Render(ForRender(Breech.Build(l, propellant, 1f, 1f)), materials, Look(-0.8f, 0.5f, -0.75f, 1.0f), 900, 700, BgTop, BgBottom)));
        LitRenderer.Sheet(Path.Combine(o, "breech_example.png"), "Breech example - loading opening scraped bare", cells, 2);
        Console.WriteLine("written to " + Path.Combine(o, "breech_example.png"));
    }

    internal static void BuildMaterials()
    {
        BreechArt.Build();
        var list = new List<LitMaterial>();
        foreach (Look look in Enum.GetValues(typeof(Look)))
        {
            var map = BreechArt.Maps[(int)look];
            list.Add(new LitMaterial { Name = look.ToString(), W = map.W, H = map.H, Colour = map.Colour, Surface = map.Surface, Occlusion = map.AO, UScale = map.UScale, VScale = map.VScale, Overlay = map.Strip });
        }
        list.Add(LitMaterial.Flat("barrel (the game's part)", 0.30f, 0.31f, 0.32f, 0f, 0.35f));
        materials = list.ToArray();
    }

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "breeches");
        Directory.CreateDirectory(o);
        BuildMaterials();
        const float propellant = 4f;
        float depth = Breech.DefaultBlockDepth + propellant;
        var ringAt = new Vector3(0f, 0f, -depth + 1.3f);
        float radius = 0f;
        var built = new List<(Layout l, PMesh closed, string note)>();
        foreach (var l in Breech.All)
        {
            var m = Breech.Build(l, propellant);
            Vector3 mn = new Vector3(float.MaxValue), mx = new Vector3(float.MinValue);
            foreach (var p in m.P) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
            radius = MathF.Max(radius, (mx - mn).Length() / 2);
            int tris = 0, strips = 0;
            foreach (var t in m.T) if (t.group != Group.Context) { if (t.strip) strips++; else tris++; }
            built.Add((l, m, $"{tris} triangles + {strips} in wear strips"));
            Console.WriteLine($"{l.Name,-10} triangles {tris} (base {m.Count(Group.Base, false)}, breech {m.Count(Group.Breech, false)}, block {m.Count(Group.Block, false)}); " +
                              $"wear strips {strips} (base {m.Count(Group.Base, true)}, breech {m.Count(Group.Breech, true)}, block {m.Count(Group.Block, true)})");
        }
        Console.WriteLine($"cap triangulation fallbacks: {Geo.Failures}");

        var rear = new List<(string, string, Image)>(); var front = new List<(string, string, Image)>();
        var open = new List<(string, string, Image)>(); var close = new List<(string, string, Image)>();
        foreach (var (l, closed, note) in built)
        {
            var rest = ForRender(closed);
            rear.Add((l.Title, note, LitRenderer.Render(rest, materials, Look(-0.8f, 0.5f, -0.75f, 1.05f), 640, 540, BgTop, BgBottom, radius)));
            front.Add((l.Title, note, LitRenderer.Render(rest, materials, Look(0.85f, 0.45f, 0.6f, 1.05f), 640, 540, BgTop, BgBottom, radius)));
            open.Add((l.Title, "recoiled, block open", LitRenderer.Render(ForRender(Breech.Build(l, propellant, 1f, 1f)), materials,
                      Look(-0.8f, 0.5f, -0.75f, 1.0f, new Vector3(0f, 0f, -4f)), 640, 540, BgTop, BgBottom, radius)));
            Console.WriteLine($"rendered {l.Name}");
        }
        LitRenderer.Sheet(Path.Combine(o, "breeches_textured_rear.png"), "Breeches - textured, rear quarter", rear, 3);
        LitRenderer.Sheet(Path.Combine(o, "breeches_textured_front.png"), "Breeches - textured, front quarter", front, 3);
        LitRenderer.Sheet(Path.Combine(o, "breeches_textured_recoiled_open.png"), "Breeches - textured, recoiled with the block open", open, 3);

        // Close-ups of the ring and block, where the wear is.
        foreach (var (index, isOpen) in new[] { (0, false), (0, true), (1, true), (3, false), (4, true), (5, true) })
        {
            var l = Breech.All[index];
            var mesh = ForRender(Breech.Build(l, propellant, 0f, isOpen ? 1f : 0f));
            var view = isOpen ? Look(-0.45f, 0.55f, -1f, 2.3f, ringAt) : Look(-0.7f, 0.4f, -0.8f, 2.3f, ringAt);
            close.Add((l.Title, isOpen ? "block open" : "block closed", LitRenderer.Render(mesh, materials, view, 900, 700, BgTop, BgBottom, radius)));
        }
        LitRenderer.Sheet(Path.Combine(o, "breech_textured_closeups.png"), "Breech ring and block - close-ups", close, 2);

        // The maps themselves.
        var maps = new List<(string, string, Image)>();
        string[] what = { "glossy white paint", "machined steel", "polished steel", "paint worn at corners - base", "paint worn at corners - breech ring", "paint worn at the loading opening", "steel scuffed at corners - block", "loading opening, scraped by rounds", "glossy black paint", "black paint worn at corners - light", "black paint worn at corners - normal", "black paint worn at corners - heavy" };
        for (int i = 0; i < BreechArt.Maps.Length; i++)
            maps.Add((what[i], materials[i].Overlay ? "edge at the top - colour, normal, mask" : "colour, normal, mask (metal R, occlusion G, smoothness B)", LitRenderer.Maps(materials[i], 256)));
        LitRenderer.Sheet(Path.Combine(o, "breech_texture_maps.png"), "Breech materials - maps", maps, 1);
        Console.WriteLine("written to " + o);
    }
}
