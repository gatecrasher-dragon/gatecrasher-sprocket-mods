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

    /// <summary>Flat-colour sheets of the five stabilisers. Subs follow PanelKit, plus 17 polished steel.</summary>
    public static void RunStabilisers(string outDir, string which)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        var mats = new List<LitMaterial>(Materials)
        {
            LitMaterial.Flat("dark grey", 0.16f, 0.16f, 0.17f, 0f, 0.5f),       // 15
            LitMaterial.Flat("rubber", 0.03f, 0.03f, 0.032f, 0f, 0.28f),       // 16
            LitMaterial.Flat("polished steel", 0.72f, 0.72f, 0.74f, 1f, 0.8f), // 17
        }.ToArray();
        //            sub: 0 paint, 1 black, 2 steel, 3 dark, 4 red, 5 green, 6 amber, 7 white, 8 brass, 9..12 unused, 13 glass, 14 rubber, 15 unused, 16 red paint, 17 polished
        int[] map = { 6, 8, 7, 15, 13, 10, 11, 12, 14, 8, 8, 0, 11, 2, 16, 6, 9, 17 };
        foreach (var v in (ModuleOverhaul.Models.StabModel.Variant[])Enum.GetValues(typeof(ModuleOverhaul.Models.StabModel.Variant)))
        {
            if (which != "all" && !v.ToString().Equals(which, StringComparison.OrdinalIgnoreCase)) continue;
            var model = ModuleOverhaul.Models.StabModel.Build(v);
            var mesh = Lit(model);
            for (int i = 0; i < mesh.Material.Count; i++) mesh.Material[i] = map[mesh.Material[i]];
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var size = ModuleOverhaul.Models.StabModel.Size(v);
            var mid = (lo + hi) * 0.5f;
            float r = Math.Max(size.X, Math.Max(size.Y, size.Z)) * 0.66f;
            string dims = $"model {hi.X - lo.X:0.000} x {hi.Y - lo.Y:0.000} x {hi.Z - lo.Z:0.000} m, part {size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m, {model.T.Count / 3} triangles";
            Console.WriteLine($"{v}: {dims}; bounds {lo} .. {hi}");
            var cells = new List<(string, string, Image)>
            {
                ("front, three quarters", dims, LitRenderer.Render(mesh, mats, Look(0.8f, 0.5f, 1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("back, three quarters", "", LitRenderer.Render(mesh, mats, Look(-0.8f, 0.5f, -1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("other front quarter", "", LitRenderer.Render(mesh, mats, Look(-1f, 0.35f, 0.8f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("top", "", LitRenderer.Render(mesh, mats, Look(0.25f, 1f, 0.45f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
            };
            string path = Path.Combine(o, $"stab_{v.ToString().ToLowerInvariant()}.png");
            LitRenderer.Sheet(path, $"{v} stabiliser - model (flat colours)", cells, 2);
            Console.WriteLine("written to " + path);
        }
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

    /// <summary>Turbine engine clay models: each style at its reference length (two middle sections), then one to three.</summary>
    public static void RunTurbines(string outDir)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        var clay = new[]
        {
            LitMaterial.Flat("clay", 0.62f, 0.6f, 0.57f, 0f, 0.35f),
            LitMaterial.Flat("clay pipes", 0.45f, 0.52f, 0.6f, 0f, 0.35f),
            LitMaterial.Flat("openings", 0.08f, 0.08f, 0.09f, 0f, 0.2f),
            LitMaterial.Flat("fasteners", 0.78f, 0.74f, 0.66f, 0f, 0.4f),
        };
        foreach (var s in new[] { ModuleOverhaul.Models.TurbineEngineModel.Style.Agt1500 })
        {
            string name = s == ModuleOverhaul.Models.TurbineEngineModel.Style.Agt1500 ? "Gas turbine: AGT1500 with recuperator" : "Transaxial: GTD-1000 style (T-80)";
            (LitMesh mesh, Vector3 mid, float r, string dims) Make()
            {
                var model = ModuleOverhaul.Models.TurbineEngineModel.Build(s);
                Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                var sz = hi - lo;
                return (Lit(model), (lo + hi) * 0.5f, Math.Max(sz.X, Math.Max(sz.Y, sz.Z)) * 0.62f,
                        $"{sz.X:0.00} x {sz.Y:0.00} x {sz.Z:0.00} m (w x h x l), {model.T.Count / 3} triangles");
            }
            var (mesh, mid, r, dims) = Make();
            Console.WriteLine($"{s}: {dims}");
            var cells = new List<(string, string, Image)>
            {
                ("inlet end, three quarters", "reference size, scales as a whole - " + dims, LitRenderer.Render(mesh, clay, Look(0.8f, 0.5f, -1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("output end, three quarters", "", LitRenderer.Render(mesh, clay, Look(-0.8f, 0.45f, 1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("+x side", "", LitRenderer.Render(mesh, clay, Look(1f, 0.1f, 0.02f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("-x side, from above", "", LitRenderer.Render(mesh, clay, Look(-1f, 0.7f, 0.1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
            };
            cells.Add(("top", "", LitRenderer.Render(mesh, clay, Look(0.05f, 1f, 0.15f, 1f, mid), 900, 560, BgTop, BgBottom, r)));
            cells.Add(("underside, output end", "", LitRenderer.Render(mesh, clay, Look(-0.6f, -0.6f, 1f, 1f, mid), 900, 560, BgTop, BgBottom, r)));
            string file = s == ModuleOverhaul.Models.TurbineEngineModel.Style.Agt1500 ? "turbine_agt1500_clay.png" : "turbine_gtd1000_clay.png";
            string path = Path.Combine(o, file);
            LitRenderer.Sheet(path, name + " - clay (blue: pipes and drives)", cells, 2);
            Console.WriteLine("written to " + path);
        }
    }

    /// <summary>Clay sheets of the gasoline piston engines: each layout stacked as the game stacks it, at two cylinder
    /// counts, with the driveshaft port marked red.</summary>
    public static void RunPistons(string outDir)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        var clay = new[]
        {
            LitMaterial.Flat("clay", 0.62f, 0.6f, 0.57f, 0f, 0.35f),
            LitMaterial.Flat("clay pipes", 0.45f, 0.52f, 0.6f, 0f, 0.35f),
            LitMaterial.Flat("openings", 0.08f, 0.08f, 0.09f, 0f, 0.2f),
            LitMaterial.Flat("fasteners", 0.78f, 0.74f, 0.66f, 0f, 0.4f),
            LitMaterial.Flat("clay exhaust", 0.55f, 0.48f, 0.44f, 0f, 0.35f),
            LitMaterial.Flat("clay brass", 0.72f, 0.62f, 0.4f, 0f, 0.35f),
            LitMaterial.Flat("clay rubber", 0.2f, 0.2f, 0.21f, 0f, 0.3f),
            LitMaterial.Flat("clay castings", 0.68f, 0.68f, 0.66f, 0f, 0.35f),
            LitMaterial.Flat("clay polished", 0.82f, 0.82f, 0.82f, 0f, 0.45f),
            LitMaterial.Flat("clay black", 0.16f, 0.16f, 0.17f, 0f, 0.35f),
            LitMaterial.Flat("clay cast aluminium", 0.74f, 0.75f, 0.76f, 0f, 0.35f),
            LitMaterial.Flat("clay cast steel", 0.5f, 0.49f, 0.48f, 0f, 0.35f),
            LitMaterial.Flat("driveshaft port", 0.9f, 0.1f, 0.08f, 0f, 0.4f),
        };
        var L = ModuleOverhaul.Models.PistonEngineModel.Layout.Inline;
        foreach (var (layout, name, file, few, many) in new[]
        {
            (ModuleOverhaul.Models.PistonEngineModel.Layout.Inline, "Inline", "piston_inline_clay.png", 4, 6),
            (ModuleOverhaul.Models.PistonEngineModel.Layout.V, "V", "piston_v_clay.png", 4, 6),
            (ModuleOverhaul.Models.PistonEngineModel.Layout.Radial, "Radial", "piston_radial_clay.png", 5, 9),
        })
        {
            _ = L;
            (LitMesh mesh, Vector3 mid, float r, string dims, int tris) Make(int n)
            {
                var model = ModuleOverhaul.Models.PistonEngineModel.Assemble(layout, n);
                int t = model.T.Count / 3;
                // Port marker: a red pin out of the port along +z.
                var (len, port) = ModuleOverhaul.Models.PistonEngineModel.Vanilla(layout);
                var at = layout == ModuleOverhaul.Models.PistonEngineModel.Layout.Radial ? port : port + new Vector3(0f, 0f, n * len);
                model.Current = 12;
                ModuleOverhaul.Models.BatteryModel.Tube(model, at, at + Vector3.UnitZ * 0.12f, 0.012f, 16);
                ModuleOverhaul.Models.BatteryModel.Tube(model, at + Vector3.UnitZ * 0.12f, at + Vector3.UnitZ * 0.16f, 0.025f, 16, 0.001f);
                Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                var sz = hi - lo;
                return (Lit(model), (lo + hi) * 0.5f, Math.Max(sz.X, Math.Max(sz.Y, sz.Z)) * (layout == ModuleOverhaul.Models.PistonEngineModel.Layout.Radial ? 0.6f : 0.46f),
                        $"{sz.X:0.00} x {sz.Y:0.00} x {sz.Z:0.00} m at the vanilla reference size", t);
            }
            var (mesh, mid, r, dims, tris) = Make(many);
            var (small, smid, sr, _, stris) = Make(few);
            string unit = layout == ModuleOverhaul.Models.PistonEngineModel.Layout.Radial ? "cylinders" : "cylinder pieces";
            Console.WriteLine($"{name}: {many} {unit} {tris} triangles, {few} {unit} {stris} triangles; {dims}");
            var cells = new List<(string, string, Image)>
            {
                ($"{(layout == ModuleOverhaul.Models.PistonEngineModel.Layout.Radial ? "fan end" : "front")} three quarters, {many} {unit}", $"{dims}, {tris} triangles", LitRenderer.Render(mesh, clay, Look(0.8f, 0.5f, -1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("output end, three quarters", "red: driveshaft port", LitRenderer.Render(mesh, clay, Look(-0.8f, 0.45f, 1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("+x side", "", LitRenderer.Render(mesh, clay, Look(1f, 0.15f, 0.02f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("-x side, from above", "", LitRenderer.Render(mesh, clay, Look(-1f, 0.6f, 0.1f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ("top", "", LitRenderer.Render(mesh, clay, Look(0.05f, 1f, 0.15f, 1f, mid), 900, 560, BgTop, BgBottom, r)),
                ($"{few} {unit}", $"{stris} triangles", LitRenderer.Render(small, clay, Look(0.8f, 0.5f, -1f, 1f, smid), 900, 560, BgTop, BgBottom, sr)),
            };
            string path = Path.Combine(o, file);
            LitRenderer.Sheet(path, $"Gasoline piston engine: {name} - clay (blue: lines and conduits)", cells, 2);
            Console.WriteLine("written to " + path);
        }
    }
}
