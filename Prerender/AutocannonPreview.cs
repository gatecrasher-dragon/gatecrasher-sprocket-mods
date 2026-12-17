using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender.Breeches;

/// <summary>
/// Previews of the autocannon breeches. Run: dotnet run -c Release -- [out folder] autocannons (textured, with
/// the cannons' materials) or autocannons-clay (one plain colour per group, against the default breech box).
/// </summary>
internal static class AutocannonPreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");
    static readonly V LightTop = V.Hex("9a9fa6"), LightBottom = V.Hex("62666c");   // black parts need a lighter backdrop

    // Clay: one plain colour per group. Base, Breech, Block (unused here), and the red size outline.
    static readonly LitMaterial[] ClayLooks =
    {
        LitMaterial.Flat("base", 0.50f, 0.55f, 0.62f, 0f, 0.3f),
        LitMaterial.Flat("breech", 0.74f, 0.69f, 0.61f, 0f, 0.3f),
        LitMaterial.Flat("block", 0.85f, 0.68f, 0.42f, 0f, 0.3f),
        LitMaterial.Flat("default breech box", 0.95f, 0.15f, 0.10f, 0f, 0.1f),
    };

    static LitMesh ForClay(PMesh m)
    {
        var o = new LitMesh();
        m = m.MirrorX();
        o.P = m.P; o.N = m.N; o.UV = m.UV;
        foreach (var t in m.T) o.Material.Add((int)t.group);
        return o;
    }

    static LitView Look(float x, float y, float z, float zoom = 1f, Vector3? focus = null) => new LitView(new Vector3(-x, y, z), zoom, focus);

    static PMesh Build(bool large, float propellant, float recoil, bool outline = false)
        => large ? Autocannon.BuildLarge(propellant, recoil, outline) : Autocannon.BuildSmall(propellant, recoil, outline);

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "autocannons");
        Directory.CreateDirectory(o);
        BreechPreview.BuildMaterials();
        var mats = BreechPreview.materials;
        const float propellant = 4f;
        float depth = Breech.DefaultBlockDepth + propellant;
        var middle = new Vector3(0f, 0f, -depth / 2);
        var whole = new List<(string, string, Image)>();
        foreach (bool large in new[] { true, false })
        {
            string title = large ? "Large autocannon" : "Small autocannon";
            var rest = Build(large, propellant, 0f);
            int tris = 0, strips = 0;
            foreach (var t in rest.T) { if (t.strip) strips++; else tris++; }
            string note = $"{tris} triangles + {strips} in wear strips";
            Console.WriteLine($"{title}: triangles {tris} (base {rest.Count(Group.Base, false)}, breech {rest.Count(Group.Breech, false)}); " +
                              $"wear strips {strips} (base {rest.Count(Group.Base, true)}, breech {rest.Count(Group.Breech, true)})");
            var mesh = BreechPreview.ForRender(rest);
            var focus = middle + new Vector3(0f, 0f, -0.5f);
            whole.Add((title, "rear quarter - " + note, LitRenderer.Render(mesh, mats, Look(-0.8f, 0.5f, -0.75f, 1.0f, middle), 700, 560, LightTop, LightBottom, 5.2f)));
            whole.Add((title, "front quarter", LitRenderer.Render(mesh, mats, Look(0.85f, 0.45f, 0.6f, 1.0f, middle), 700, 560, LightTop, LightBottom, 5.2f)));
            whole.Add((title, "recoiled", LitRenderer.Render(BreechPreview.ForRender(Build(large, propellant, 1f)), mats, Look(-0.9f, 0.45f, -0.35f, 1.0f, focus), 700, 560, LightTop, LightBottom, 5.4f)));
            Console.WriteLine("rendered " + title);
        }
        LitRenderer.Sheet(Path.Combine(o, "autocannons_textured.png"), "Autocannon breeches - textured", whole, 3);

        // Close-ups where the wear and the bare metal are.
        var close = new List<(string, string, Image)>();
        var big = BreechPreview.ForRender(Build(true, propellant, 0f));
        var bigBack = BreechPreview.ForRender(Build(true, propellant, 1f));
        var small = BreechPreview.ForRender(Build(false, propellant, 0f));
        var smallBack = BreechPreview.ForRender(Build(false, propellant, 1f));
        close.Add(("Large autocannon", "slot, flange and gussets", LitRenderer.Render(big, mats, Look(-1f, 0.3f, 0.35f, 2.3f, new Vector3(0f, 0f, -1.7f)), 900, 700, LightTop, LightBottom, 5.2f)));
        close.Add(("Large autocannon", "recoiled: cylinder between flange and box", LitRenderer.Render(bigBack, mats, Look(-0.9f, 0.5f, -0.5f, 2.0f, new Vector3(0f, 0f, -2.6f)), 900, 700, LightTop, LightBottom, 5.2f)));
        close.Add(("Small autocannon", "yoke, sleeve and rails", LitRenderer.Render(small, mats, Look(-0.8f, 0.55f, -0.6f, 2.2f, new Vector3(0f, -0.2f, -1.4f)), 900, 700, LightTop, LightBottom, 5.2f)));
        close.Add(("Small autocannon", "recoiled: tube out of the sleeve, rear of the bed", LitRenderer.Render(smallBack, mats, Look(-0.9f, 0.5f, -0.2f, 1.5f, new Vector3(0f, -0.2f, -3.2f)), 900, 700, LightTop, LightBottom, 5.2f)));
        LitRenderer.Sheet(Path.Combine(o, "autocannons_textured_closeups.png"), "Autocannon breeches - close-ups", close, 2);

        // The black paint's maps: built from the same layers as the white's.
        var maps = new List<(string, string, Image)>();
        foreach (var (look, what) in new[] { (Breeches.Look.Black, "glossy black paint"), (Breeches.Look.BlackEdgeLight, "black paint worn at corners - light"),
                                             (Breeches.Look.BlackEdge, "black paint worn at corners - normal"), (Breeches.Look.BlackEdgeHeavy, "black paint worn at corners - heavy") })
            maps.Add((what, mats[(int)look].Overlay ? "edge at the top - colour, normal, mask" : "colour, normal, mask (metal R, occlusion G, smoothness B)", LitRenderer.Maps(mats[(int)look], 256)));
        LitRenderer.Sheet(Path.Combine(o, "autocannon_texture_maps.png"), "Autocannon materials - the black paint's maps (the steel maps are the cannons')", maps, 1);

        // What the two paints share.
        foreach (var (white, black) in new[] { (Breeches.Look.Paint, Breeches.Look.Black), (Breeches.Look.PaintEdgeLight, Breeches.Look.BlackEdgeLight),
                                               (Breeches.Look.PaintEdge, Breeches.Look.BlackEdge), (Breeches.Look.PaintEdgeHeavy, Breeches.Look.BlackEdgeHeavy) })
            Console.WriteLine($"{white} / {black}: same normal map, occlusion and alpha {BreechArt.SameRelief(white, black)}; same mask (metallic, smoothness) {BreechArt.SameMask(white, black)}");
        var used = new SortedSet<string>();
        foreach (bool large in new[] { true, false })
            foreach (var t in Build(large, propellant, 0f).T) used.Add(t.look.ToString());
        Console.WriteLine("looks used by the autocannons: " + string.Join(", ", used));
        Console.WriteLine($"cap triangulation fallbacks: {Geo.Failures}");
        Console.WriteLine("written to " + o);
    }

    /// <summary>The six cannon breeches and the two autocannons together, two views, at rest.</summary>
    public static void Together(string outDir)
    {
        string o = Path.Combine(outDir, "breeches");
        Directory.CreateDirectory(o);
        BreechPreview.BuildMaterials();
        var mats = BreechPreview.materials;
        const float propellant = 4f;
        var middle = new Vector3(0f, 0f, -(Breech.DefaultBlockDepth + propellant) / 2);
        var all = new List<(string title, PMesh mesh)>();
        foreach (var l in Breech.All) all.Add((l.Title, Breech.Build(l, propellant)));
        all.Add(("Large autocannon", Autocannon.BuildLarge(propellant)));
        all.Add(("Small autocannon", Autocannon.BuildSmall(propellant)));
        var rear = new List<(string, string, Image)>(); var front = new List<(string, string, Image)>();
        foreach (var (title, pm) in all)
        {
            int tris = 0, strips = 0;
            foreach (var t in pm.T) if (t.group != Group.Context) { if (t.strip) strips++; else tris++; }
            string note = $"{tris} triangles + {strips} in wear strips";
            Console.WriteLine($"{title}: {note}");
            var mesh = BreechPreview.ForRender(pm);
            rear.Add((title, note, LitRenderer.Render(mesh, mats, Look(-0.8f, 0.5f, -0.75f, 1.0f, middle), 620, 500, LightTop, LightBottom, 5.4f)));
            front.Add((title, note, LitRenderer.Render(mesh, mats, Look(0.85f, 0.45f, 0.6f, 1.0f, middle), 620, 500, LightTop, LightBottom, 5.4f)));
        }
        LitRenderer.Sheet(Path.Combine(o, "all_breeches_rear.png"), "Cannon and autocannon breeches - rear quarter", rear, 4);
        LitRenderer.Sheet(Path.Combine(o, "all_breeches_front.png"), "Cannon and autocannon breeches - front quarter", front, 4);
        Console.WriteLine($"cap triangulation fallbacks: {Geo.Failures}");
        Console.WriteLine("written to " + o);
    }

    public static void Clay(string outDir)
    {
        string o = Path.Combine(outDir, "autocannons");
        Directory.CreateDirectory(o);
        const float propellant = 4f;
        float depth = Breech.DefaultBlockDepth + propellant;
        var middle = new Vector3(0f, 0f, -depth / 2);
        var cells = new List<(string, string, Image)>();
        var moved = new List<(string, string, Image)>();
        foreach (bool large in new[] { true, false })
        {
            var e = large ? Autocannon.LargeEnvelope : Autocannon.SmallEnvelope;
            string title = large ? "Large autocannon" : "Small autocannon";
            var plain = Build(large, propellant, 0f);
            string size = $"{e.x1 - e.x0:0.0} x {e.y1 - e.y0:0.00} calibres";
            var boxed = ForClay(Build(large, propellant, 0f, true));
            cells.Add((title, "rear quarter - red: default breech box", LitRenderer.Render(boxed, ClayLooks, Look(-0.8f, 0.5f, -0.75f, 1.0f, middle), 700, 560, BgTop, BgBottom, 5.2f)));
            cells.Add((title, "front quarter - " + size, LitRenderer.Render(boxed, ClayLooks, Look(0.85f, 0.45f, 0.6f, 1.0f, middle), 700, 560, BgTop, BgBottom, 5.2f)));
            cells.Add((title, "side", LitRenderer.Render(ForClay(plain), ClayLooks, Look(-1f, 0.12f, -0.02f, 1.0f, middle), 700, 560, BgTop, BgBottom, 5.2f)));
            var focus = middle + new Vector3(0f, 0f, -0.5f);
            moved.Add((title, "at rest", LitRenderer.Render(ForClay(plain), ClayLooks, Look(-0.9f, 0.45f, -0.35f, 1.0f, focus), 700, 560, BgTop, BgBottom, 5.4f)));
            moved.Add((title, "recoiled", LitRenderer.Render(ForClay(Build(large, propellant, 1f)), ClayLooks, Look(-0.9f, 0.45f, -0.35f, 1.0f, focus), 700, 560, BgTop, BgBottom, 5.4f)));
        }
        LitRenderer.Sheet(Path.Combine(o, "autocannons_clay.png"), "Autocannon breeches - clay (blue: static base, tan: recoils)", cells, 3);
        LitRenderer.Sheet(Path.Combine(o, "autocannons_clay_recoil.png"), "Autocannon breeches - clay, recoil", moved, 2);
        Console.WriteLine("written to " + o);
    }
}
