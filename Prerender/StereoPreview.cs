using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Stereo = ModuleOverhaul.Models.StereoModel;

namespace Prerender;

/// <summary>Lit previews of the stereoscopic rangefinder (Module Overhaul). Run: dotnet run -c Release -- [out folder] stereo</summary>
internal static class StereoPreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");

    static readonly LitMaterial[] Materials =
    {
        LitMaterial.Flat("structure paint (stand-in for the turret's own paint and camo)", 0.36f, 0.38f, 0.27f, 0f, 0.45f),
        LitMaterial.Flat("breech charcoal paint", 0.110f, 0.110f, 0.118f, 0f, 0.74f),
        LitMaterial.Flat("optic glass", 0.05f, 0.07f, 0.10f, 0f, 0.97f),
        LitMaterial.Flat("sloped armour (context)", 0.42f, 0.44f, 0.40f, 0f, 0.35f),
        LitMaterial.Flat("lead", 0.42f, 0.42f, 0.44f, 0.6f, 0.45f),
        LitMaterial.Flat("aluminium", 0.78f, 0.79f, 0.80f, 1f, 0.55f),
        LitMaterial.Flat("grey plastic", 0.36f, 0.37f, 0.38f, 0f, 0.42f),
        LitMaterial.Flat("breech steel", 0.56f, 0.56f, 0.57f, 0.65f, 0.6f),
        LitMaterial.Flat("breech black", 0.035f, 0.035f, 0.038f, 0f, 0.6f),
        LitMaterial.Flat("red sleeve", 0.55f, 0.06f, 0.05f, 0f, 0.45f),
        LitMaterial.Flat("lamp green", 0.10f, 0.75f, 0.20f, 0f, 0.9f),
        LitMaterial.Flat("lamp amber", 0.95f, 0.55f, 0.08f, 0f, 0.9f),
        LitMaterial.Flat("marking white", 0.85f, 0.85f, 0.82f, 0f, 0.3f),
        LitMaterial.Flat("lamp red", 0.85f, 0.08f, 0.06f, 0f, 0.9f),
        LitMaterial.Flat("brass", 0.72f, 0.56f, 0.26f, 1f, 0.55f),
    };

    static LitMesh Lit(Stereo.Mesh m, LitMesh into = null)
    {
        var o = into ?? new LitMesh();
        o.P.AddRange(m.P); o.N.AddRange(m.N); o.UV.AddRange(m.UV); o.Material.AddRange(m.Sub);
        return o;
    }

    /// <summary>A thick plate cutting the housing at `slope` degrees from vertical, its outer face through x = at.</summary>
    static void Plate(LitMesh o, float at, float slope)
    {
        var mm = new Stereo.Mesh { Current = 3 };
        float t = slope * MathF.PI / 180f, thick = 0.08f;
        Vector3 n = Vector3.Normalize(new Vector3(MathF.Cos(t), MathF.Sin(t), 0f)); // outer face normal, leaning up
        Vector3 along = new(-n.Y, n.X, 0f), centre = new(at, Stereo.R, 0f);
        Vector3 z = Vector3.UnitZ;
        Vector3 C(float u, float w, float d) => centre + along * u + z * w - n * d;
        float U = 0.35f, W = 0.30f;
        void F(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nn) => mm.Flat(a, b, c, d, nn);
        F(C(-U, -W, 0), C(U, -W, 0), C(U, W, 0), C(-U, W, 0), n);
        F(C(-U, -W, thick), C(U, -W, thick), C(U, W, thick), C(-U, W, thick), -n);
        F(C(-U, -W, 0), C(U, -W, 0), C(U, -W, thick), C(-U, -W, thick), -z);
        F(C(-U, W, 0), C(U, W, 0), C(U, W, thick), C(-U, W, thick), z);
        F(C(U, -W, 0), C(U, W, 0), C(U, W, thick), C(U, -W, thick), along);
        F(C(-U, -W, 0), C(-U, W, 0), C(-U, W, thick), C(-U, -W, thick), -along);
        Lit(mm, o);
    }

    static LitView Look(float x, float y, float z, float zoom = 1f, Vector3? focus = null) => new(new Vector3(x, y, z), zoom, focus);

    /// <summary>The mesh plus a stand-in 0.20 m hand wheel (rim and four spokes) beside it, for scale.</summary>
    static LitMesh Wheel(LitMesh mesh)
    {
        var w = new Stereo.Mesh { Current = 3 };
        var c = new System.Numerics.Vector3(0.27f, 0.1f, 0f);
        var rim = new List<System.Numerics.Vector3>();
        for (int i = 0; i <= 48; i++) { float a = 2f * MathF.PI * i / 48f; rim.Add(c + new System.Numerics.Vector3(0f, MathF.Sin(a) * 0.09f, MathF.Cos(a) * 0.09f)); }
        ModuleOverhaul.Models.BatteryModel.Sweep(w, rim, 0.01f);
        for (int i = 0; i < 4; i++) { float a = MathF.PI * 0.5f * i + 0.4f; ModuleOverhaul.Models.BatteryModel.Tube(w, c, c + new System.Numerics.Vector3(0f, MathF.Sin(a) * 0.09f, MathF.Cos(a) * 0.09f), 0.006f, 10); }
        var copy = new LitMesh();
        copy.P.AddRange(mesh.P); copy.N.AddRange(mesh.N); copy.UV.AddRange(mesh.UV); copy.Material.AddRange(mesh.Material);
        return Lit(w, copy);
    }

    public static void RunFcsMechanical(string outDir)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        int[] map = { 6, 8, 7, 5, 13, 10, 11, 12, 14 }; // case: the battery grey
        var mesh = Lit(ModuleOverhaul.Models.FcsModel.BuildMechanical());
        for (int i = 0; i < mesh.Material.Count; i++) mesh.Material[i] = map[mesh.Material[i]];
        var mid = new Vector3(0f, 0.14f, 0f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{ModuleOverhaul.Models.FcsModel.MechX:0.000} x {ModuleOverhaul.Models.FcsModel.MechY:0.000} x {ModuleOverhaul.Models.FcsModel.MechZ:0.000} m", LitRenderer.Render(mesh, Materials, Look(0.75f, 0.45f, 1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.27f)),
            ("beside the elevation hand wheel", "a 0.20 m wheel drawn for scale", LitRenderer.Render(Wheel(mesh), Materials, Look(0.75f, 0.45f, 1f, 1f, new Vector3(0.06f, 0.13f, 0f)), 900, 520, BgTop, BgBottom, 0.33f)),
            ("front", "two sweeping dials, two marked knobs, two pull knobs", LitRenderer.Render(mesh, Materials, Look(0.02f, 0.05f, 1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.15f)),
            ("dials, close", "", LitRenderer.Render(mesh, Materials, Look(0.25f, 0.2f, 1f, 1f, new Vector3(0f, 0.155f, 0.05f)), 900, 520, BgTop, BgBottom, 0.08f)),
            ("knobs, close", "white increments on the skirts", LitRenderer.Render(mesh, Materials, Look(0.3f, 0.35f, 1f, 1f, new Vector3(0f, 0.065f, 0.06f)), 900, 520, BgTop, BgBottom, 0.08f)),
            ("back, three quarters", "brass data plate", LitRenderer.Render(mesh, Materials, Look(-0.8f, 0.4f, -1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.2f)),
            ("data plate", "black infill, raised brass fields, cross-head screws", LitRenderer.Render(mesh, Materials, Look(-0.25f, 0.15f, -1f, 1f, new Vector3(0f, 0.073f, -0.07f)), 900, 520, BgTop, BgBottom, 0.08f)),
            ("+x side", "input coupling, universal joint, grease nipple, cover plates", LitRenderer.Render(mesh, Materials, Look(1f, 0.25f, 0.3f, 1f, mid), 900, 520, BgTop, BgBottom, 0.17f)),
            ("-x side", "chained locking pin, cover plates", LitRenderer.Render(mesh, Materials, Look(-1f, 0.2f, 0.6f, 1f, new Vector3(-0.1f, 0.12f, 0.01f)), 900, 520, BgTop, BgBottom, 0.09f)),
        };
        string path = Path.Combine(o, "fcs_mechanical.png");
        LitRenderer.Sheet(path, "Mechanical FCS - model (flat colours)", cells, 2);
        Console.WriteLine("written to " + path);
    }

    public static void RunFcs(string outDir)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        int[] map = { 1, 8, 7, 5, 13, 10, 11, 12 }; // fcs subs: paint, black, steel, aluminium, red, green, amber, white
        var mesh = Lit(ModuleOverhaul.Models.FcsModel.Build());
        for (int i = 0; i < mesh.Material.Count; i++) mesh.Material[i] = map[mesh.Material[i]];
        var mid = new Vector3(0f, 0.1f, 0f);
        var panel = new Vector3(0f, 0.1f, 0.09f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", "0.30 x 0.20 x 0.26 m", LitRenderer.Render(mesh, Materials, Look(0.8f, 0.55f, 1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.24f)),
            ("panel", "dials, lamps, switches, buttons, knob, data plate, handles", LitRenderer.Render(mesh, Materials, Look(0.05f, 0.08f, 1f, 1f, panel), 900, 520, BgTop, BgBottom, 0.165f)),
            ("panel, close", "", LitRenderer.Render(mesh, Materials, Look(0.4f, 0.3f, 1f, 1f, new Vector3(0.02f, 0.09f, 0.1f)), 900, 520, BgTop, BgBottom, 0.09f)),
            ("back, three quarters", "connectors, cables to the floor", LitRenderer.Render(mesh, Materials, Look(-0.8f, 0.5f, -1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.24f)),
            ("side", "latches, cover band, shock mounts", LitRenderer.Render(mesh, Materials, Look(1f, 0.15f, 0.1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.2f)),
            ("top", "cooling fins, lid screws", LitRenderer.Render(mesh, Materials, Look(0.3f, 1f, 0.5f, 1f, mid), 900, 520, BgTop, BgBottom, 0.22f)),
        };
        string path = Path.Combine(o, "fcs.png");
        LitRenderer.Sheet(path, "Fire control system - model (flat colours)", cells, 2);
        Console.WriteLine("written to " + path);
    }

    public static void RunBattery(string outDir)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        int[] map = { 6, 8, 7, 5, 9 }; // battery subs: plastic, black, steel, aluminium, red
        LitMesh Bat(ModuleOverhaul.Models.BatteryModel.Variant v)
        {
            var mesh = Lit(ModuleOverhaul.Models.BatteryModel.Build(v));
            for (int i = 0; i < mesh.Material.Count; i++) mesh.Material[i] = map[mesh.Material[i]];
            return mesh;
        }
        string Dim(ModuleOverhaul.Models.BatteryModel.Variant v) { var s = ModuleOverhaul.Models.BatteryModel.Size(v); return $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m"; }
        var V = typeof(ModuleOverhaul.Models.BatteryModel.Variant);
        var single = Bat(ModuleOverhaul.Models.BatteryModel.Variant.Single);
        var pair = Bat(ModuleOverhaul.Models.BatteryModel.Variant.Pair);
        var stack = Bat(ModuleOverhaul.Models.BatteryModel.Variant.Stacked);
        float cy = ModuleOverhaul.Models.BatteryModel.CellY, hx = ModuleOverhaul.Models.BatteryModel.CellX * 0.5f, hz = ModuleOverhaul.Models.BatteryModel.CellZ * 0.5f;
        var cells = new List<(string, string, Image)>
        {
            ("single", Dim(ModuleOverhaul.Models.BatteryModel.Variant.Single), LitRenderer.Render(single, Materials, Look(-0.8f, 0.7f, 1f, 1f, new Vector3(0f, cy * 0.5f, 0f)), 900, 520, BgTop, BgBottom, 0.36f)),
            ("single, junction box", "clamps, crimped lugs, sleeve, glands", LitRenderer.Render(single, Materials, Look(-0.9f, 0.6f, 0.7f, 1f, new Vector3(-0.2f, 0.1f, 0.06f)), 900, 520, BgTop, BgBottom, 0.17f)),
            ("terminal clamp", "ring, tongue, pinch bolt, crimped lug", LitRenderer.Render(single, Materials, Look(0.6f, 0.7f, 0.8f, 1f, new Vector3(0.145f, cy * 0.9f, 0f)), 900, 520, BgTop, BgBottom, 0.06f)),
            ("pair", Dim(ModuleOverhaul.Models.BatteryModel.Variant.Pair) + ": jumper across, two cables to the box", LitRenderer.Render(pair, Materials, Look(-0.5f, 1f, 0.7f, 1f, new Vector3(0f, cy * 0.6f, 0f)), 900, 520, BgTop, BgBottom, 0.5f)),
            ("stack", Dim(ModuleOverhaul.Models.BatteryModel.Variant.Stacked) + ": jumper up the +x end", LitRenderer.Render(stack, Materials, Look(0.9f, 0.5f, 0.6f, 1f, new Vector3(0f, cy, 0f)), 900, 520, BgTop, BgBottom, 0.5f)),
            ("stack, box side", "lower cable rises into the box, upper drops in", LitRenderer.Render(stack, Materials, Look(-0.9f, 0.4f, 0.8f, 1f, new Vector3(0f, cy, 0f)), 900, 520, BgTop, BgBottom, 0.5f)),
            ("pair, top", "", LitRenderer.Render(pair, Materials, Look(0.02f, 1f, 0.05f, 1f, new Vector3(0f, cy, 0f)), 900, 520, BgTop, BgBottom, 0.42f)),
            ("stack, clips", "jumper riser clipped to the post", LitRenderer.Render(stack, Materials, Look(0.8f, 0.3f, -0.9f, 1f, new Vector3(0.2f, cy, -0.1f)), 900, 520, BgTop, BgBottom, 0.2f)),
        };
        string path = Path.Combine(o, "battery.png");
        LitRenderer.Sheet(path, "Battery - models (flat colours)", cells, 2);
        Console.WriteLine("written to " + path);
    }

    public static void RunLaser(string outDir)
    {
        string o = Path.Combine(outDir, "rangefinders");
        Directory.CreateDirectory(o);
        var mesh = Lit(ModuleOverhaul.Models.LaserModel.Build());
        var mid = new Vector3(0f, 0.09f, 0f);
        var front = new Vector3(0f, 0.10f, 0.16f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", "rounded top edges, oblong recess with rim", LitRenderer.Render(mesh, Materials, Look(0.8f, 0.5f, 1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.36f)),
            ("front", "two lenses just inside the recess", LitRenderer.Render(mesh, Materials, Look(0.05f, 0.08f, 1f, 1f, front), 900, 520, BgTop, BgBottom, 0.17f)),
            ("front, close", "rim and lenses", LitRenderer.Render(mesh, Materials, Look(0.45f, 0.35f, 1f, 1f, front), 900, 520, BgTop, BgBottom, 0.135f)),
            ("back, three quarters", "panel set 5 mm in, bolted", LitRenderer.Render(mesh, Materials, Look(-0.7f, 0.45f, -1f, 1f, mid), 900, 520, BgTop, BgBottom, 0.36f)),
        };
        string path = Path.Combine(o, "laser_rangefinder.png");
        LitRenderer.Sheet(path, "Laser rangefinder - model (flat colours)", cells, 2);
        Console.WriteLine("written to " + path);
    }

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "rangefinders");
        Directory.CreateDirectory(o);
        var cells = new List<(string, string, Image)>();
        float headX = Stereo.DefaultBaseline * 0.5f - Stereo.HeadLength * 0.5f;
        var head = new Vector3(headX, Stereo.R, 0f);

        foreach (float b in new[] { Stereo.MinBaseline, Stereo.DefaultBaseline, 2.4f })
            cells.Add(($"baseline {b:0.00} m", $"housing runs {Stereo.Extension(b):0.00} m inward",
                LitRenderer.Render(Lit(Stereo.Build(b)), Materials, Look(0.55f, 0.35f, 1f), 900, 520, BgTop, BgBottom, b * 0.5f + 0.1f)));

        var one = Lit(Stereo.Build(Stereo.DefaultBaseline));
        cells.Add(("head, close", "chamfered window, hood and lens", LitRenderer.Render(one, Materials, Look(0.45f, 0.25f, 1f, 4.5f, head + new Vector3(0f, 0f, 0.1f)), 900, 520, BgTop, BgBottom, 1.3f)));

        cells.Add(("head, front", "window, hood and lens face", LitRenderer.Render(one, Materials, Look(0.12f, 0.12f, 1f, 6f, head + new Vector3(0f, 0f, 0.1f)), 900, 520, BgTop, BgBottom, 1.3f)));

        var sloped = Lit(Stereo.Build(Stereo.DefaultBaseline));
        Plate(sloped, headX - Stereo.HeadLength * 0.5f + 0.02f, 60f);
        cells.Add(("through 60 deg armour", "head outside, housing carries on inside", LitRenderer.Render(sloped, Materials, Look(0.6f, 0.5f, 1f, 2.2f, head), 900, 520, BgTop, BgBottom, 1.3f)));
        cells.Add(("through 60 deg armour", "from behind the plate", LitRenderer.Render(sloped, Materials, Look(-0.7f, 0.3f, -1f, 2.0f, head), 900, 520, BgTop, BgBottom, 1.3f)));

        var upright = Lit(Stereo.Build(Stereo.DefaultBaseline));
        Plate(upright, headX - Stereo.HeadLength * 0.5f + 0.02f, 10f);
        cells.Add(("through 10 deg armour", "head outside, housing carries on inside", LitRenderer.Render(upright, Materials, Look(0.6f, 0.5f, 1f, 2.2f, head), 900, 520, BgTop, BgBottom, 1.3f)));
        cells.Add(("through 10 deg armour", "from behind the plate", LitRenderer.Render(upright, Materials, Look(-0.7f, 0.3f, -1f, 2.0f, head), 900, 520, BgTop, BgBottom, 1.3f)));

        string path = Path.Combine(o, "stereo_rangefinder.png");
        LitRenderer.Sheet(path, "Stereoscopic rangefinder - model (flat colours)", cells, 2);
        Console.WriteLine("written to " + path);
    }
}
