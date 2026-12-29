using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Bake = ModuleOverhaul.Models.Bake;
using V = Prerender.V;

namespace Prerender;

/// <summary>
/// The mod's models with their baked maps (ModuleOverhaul.Models.Bake): one atlas per model with occlusion, wear,
/// scratches and the vanilla paint mask. Tank paint is shown as the game's shader draws it, at a few conditions
/// (worn through where the wear map is above the condition), in a stand-in olive.
/// </summary>
static class BakePreview
{
    static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528");
    static LitView Look(float x, float y, float z, Vector3 focus) => new(new Vector3(x, y, z), 1f, focus);

    public static void Run(string outDir, string which)
    {
        string o = Path.Combine(outDir, "modules");
        Directory.CreateDirectory(o);
        if (which is "all" or "fcs") Fcs(o);
        if (which is "all" or "battery") Battery(o);
        if (which is "all" or "stereo") Stereo(o);
        if (which is "all" or "elec") Electronic(o);
        if (which is "all" or "gyro") Gyro(o);
        if (which is "all" or "elec")
        {
            Elec(o, ModuleOverhaul.Models.StabModel.Variant.ElectricalVertical, "Electrical Vertical Stabilizer", "stab_electricalvertical_baked.png");
            Elec(o, ModuleOverhaul.Models.StabModel.Variant.ElectricalHorizontal, "Electrical Horizontal Stabilizer", "stab_electricalhorizontal_baked.png");
        }
        // Engines are bare RHA-coloured steel, dark as a base colour: lit brighter so the parts read, as the game's daylight does.
        if (which is "all" or "turbines") { float e = LitRenderer.Exposure; LitRenderer.Exposure = 2f; try { Turbines(o); } finally { LitRenderer.Exposure = e; } }
        if (which is "pistons") { float e = LitRenderer.Exposure; LitRenderer.Exposure = 2f; try { Pistons(o); } finally { LitRenderer.Exposure = e; } }
        if (which is "all" or "radiator")
        {
            Radiator(o, ModuleOverhaul.Models.RadiatorModel.Variant.Square, "Radiator, square", "radiator_square_baked.png");
            Radiator(o, ModuleOverhaul.Models.RadiatorModel.Variant.Rectangle, "Radiator, rectangle", "radiator_rectangle_baked.png");
        }
        if (which is "all" or "hyd")
        {
            Elec(o, ModuleOverhaul.Models.StabModel.Variant.HydraulicVertical, "Hydraulic Vertical Stabilizer", "stab_hydraulicvertical_baked.png");
            Elec(o, ModuleOverhaul.Models.StabModel.Variant.HydraulicHorizontal, "Hydraulic Horizontal Stabilizer", "stab_hydraulichorizontal_baked.png");
        }
        if (which is "all" or "digital") { Panel(o, "Digital FCS A", ModuleOverhaul.Models.DigitalModel.Build(ModuleOverhaul.Models.DigitalModel.Variant.A), Bake.FcsDigital, "fcs_digital_a_baked.png", -0.135f, 0.215f); Panel(o, "Digital FCS B", ModuleOverhaul.Models.DigitalModel.Build(ModuleOverhaul.Models.DigitalModel.Variant.B), Bake.FcsDigital, "fcs_digital_b_baked.png", 0.075f, 0.255f); }
        if (which is "all" or "era") EraKits(o, false);
        if (which is "k1") EraKits(o, true);
        if (which is "autoloaderanim") AutoloaderAnim.Run(o);
        if (which is "bustleanim") BustleAnim.Run(o);
        if (which is "bustlecheck") BustleCheck.Run();
        if (which is "swingcache") SwingCacheCheck.Run();
        if (which is "relief") ReliefPreview.Run(o);
        if (which is "bustle") { var br = new ModuleOverhaul.Models.AutoloaderModel.Round { Cal = 0.12f, Proj = 0.36f, Charge = 0.57f }; var bi = ModuleOverhaul.Models.BustleModel.Measure(br, new System.Numerics.Vector3(1.6f, 0.45f, 1.03f), 0.42f); Panel(o, $"Bustle autoloader, 120 x 570, {bi.Count} rounds", ModuleOverhaul.Models.BustleModel.Build(br, bi), Bake.Autoloader, "bustle_baked.png", 0f, 0.1f); }
        if (which is "all" or "autoloader") { foreach (var nk in new[] { false, true }) { var rd = nk ? ModuleOverhaul.Models.AutoloaderModel.Sample125Necked : ModuleOverhaul.Models.AutoloaderModel.Sample125; foreach (var av in new[] { ModuleOverhaul.Models.AutoloaderModel.Variant.T72, ModuleOverhaul.Models.AutoloaderModel.Variant.T64 }) Panel(o, $"Carousel {av}, 125 mm, {(nk ? "necked" : "straight")} charges, {ModuleOverhaul.Models.AutoloaderModel.Capacity(av, rd, 1.0f)} rounds", ModuleOverhaul.Models.AutoloaderModel.Build(av, rd, 1.0f, 0.75f), Bake.Autoloader, $"autoloader_{av.ToString().ToLowerInvariant()}_{(nk ? "necked" : "straight")}_baked.png", -0.12f, 0.16f); } }
        if (which is "all" or "aps") Panel(o, "APS radar panel", ModuleOverhaul.Models.ApsModel.BuildPanel(), Bake.ApsOuter, "aps_radar_panel_baked.png", 0.05f, 0.1f);
        if (which is "all" or "aps") Panel(o, "APS radar mast", ModuleOverhaul.Models.ApsModel.BuildMast(), Bake.ApsOuter, "aps_radar_mast_baked.png", 0.05f, 0.1f);
        if (which is "all" or "aps") Panel(o, "APS control unit", ModuleOverhaul.Models.ApsModel.BuildControl(), Bake.ApsControl, "aps_control_baked.png", 0.05f, 0.1f);
        if (which is "all" or "aps") Panel(o, "APS launcher, fixed", ModuleOverhaul.Models.ApsModel.BuildFixed(), Bake.ApsOuter, "aps_fixed_baked.png", 0.08f, 0.15f);
        if (which is "aps") Panel(o, "APS launcher, fixed, painted rounds, one spent", ModuleOverhaul.Models.ApsModel.BuildFixed(2, true), Bake.ApsOuter, "aps_fixed_painted_baked.png", 0.08f, 0.15f);
        if (which is "aps") Panel(o, "APS launcher, turret, turned 50", ModuleOverhaul.Models.ApsModel.BuildTurret(50f), Bake.ApsOuter, "aps_turret_turned_baked.png", 0.08f, 0.15f);
        if (which is "all" or "aps") Panel(o, "APS launcher, turret", ModuleOverhaul.Models.ApsModel.BuildTurret(), Bake.ApsOuter, "aps_turret_baked.png", 0.08f, 0.15f);
        if (which is "all" or "lws") Panel(o, "Laser warning sensor",ModuleOverhaul.Models.LwsModel.Build(), Bake.LaserWarning, "lws_baked.png", 0.03f, 0.06f);
        if (which is "all" or "lws") Panel(o, "Laser warning sensor, box", ModuleOverhaul.Models.LwsModel.BuildBox(), Bake.LaserWarning, "lws_box_baked.png", 0.03f, 0.06f);
        if (which is "all" or "fueltank") Panel(o, "Fuel tank, wedge", ModuleOverhaul.Models.FuelTankModel.BuildWedge(), Bake.FuelTank, "fuelwedge_baked.png", 0.1f, 0.15f);
        if (which is "all" or "fueltank") Panel(o, "Fuel tank, wedge, small", ModuleOverhaul.Models.FuelTankModel.BuildWedge(new System.Numerics.Vector3(0.4f, 0.25f, 0.3f)), Bake.FuelTank, "fuelwedge_small_baked.png", 0.05f, 0.08f);
        if (which is "all" or "fueltank") Panel(o, "Fuel tank", ModuleOverhaul.Models.FuelTankModel.Build(), Bake.FuelTank, "fueltank_baked.png", 0.1f, 0.15f);
        if (which is "all" or "fueltank") Panel(o, "Fuel tank, small", ModuleOverhaul.Models.FuelTankModel.Build(new System.Numerics.Vector3(0.4f, 0.25f, 0.3f)), Bake.FuelTank, "fueltank_small_baked.png", 0.05f, 0.08f);
        if (which is "all" or "airfilter") Panel(o, "Air filter", ModuleOverhaul.Models.AirFilterModel.Build(), Bake.AirFilter, "airfilter_baked.png", 0.06f, 0.12f);
        if (which is "all" or "airfilter") Panel(o, "Air filter, panel", ModuleOverhaul.Models.AirFilterModel.BuildPanel(), Bake.AirFilter, "airfilter_panel_baked.png", 0.1f, 0.15f);
        if (which is "all" or "transmissions" or "driveshafts") { float e = LitRenderer.Exposure; LitRenderer.Exposure = 2f; try { if (which != "driveshafts") Transmissions(o); if (which != "transmissions") Driveshafts(o); } finally { LitRenderer.Exposure = e; } }
        if (which is "all" or "turbo") Turbo(o);
        if (which is "all" or "intercooler") Intercooler(o);        if (which is "all" or "extinguisher") Panel(o, "Fire extinguisher", ModuleOverhaul.Models.ExtinguisherModel.Build(), Bake.Extinguisher, "extinguisher_baked.png", -0.12f, 0.16f);
        if (which is "all" or "smoke") Panel(o, "Smoke launcher", ModuleOverhaul.Models.SmokeModel.Build(), Bake.Smoke, "smoke_launcher_baked.png", -0.08f, 0.14f);
        if (which is "all" or "radio") { Panel(o, "Radio, single set", ModuleOverhaul.Models.RadioModel.Build(ModuleOverhaul.Models.RadioModel.Variant.Single), Bake.Radio, "radio_single_baked.png", -0.08f, 0.14f); Panel(o, "Radio, receiver and transmitter", ModuleOverhaul.Models.RadioModel.Build(ModuleOverhaul.Models.RadioModel.Variant.Pair), Bake.Radio, "radio_pair_baked.png", -0.17f, 0.13f); }
        if (which is "all" or "driver") { Panel(o, "Driver console A", ModuleOverhaul.Models.DriverModel.Build(ModuleOverhaul.Models.DriverModel.Variant.A), Bake.DriverConsole, "driver_a_baked.png", -0.25f, 0.15f); Panel(o, "Driver panel B", ModuleOverhaul.Models.DriverModel.Build(ModuleOverhaul.Models.DriverModel.Variant.B), Bake.DriverPanel, "driver_b_baked.png", -0.12f, 0.25f); }
    }

    internal static (LitMesh Mesh, Bake.Maps Maps) Baked(ModuleOverhaul.Models.StereoModel.Mesh m, Bake.Finish[] f, int size, string name)
    {
        var w = Stopwatch.StartNew();
        var maps = Bake.Run(m, f, size);
        var bl = new Vector3(float.MaxValue); var bh = new Vector3(float.MinValue); foreach (var p in m.P) { bl = Vector3.Min(bl, p); bh = Vector3.Max(bh, p); }
        Console.WriteLine($"{name}: bounds {bl} .. {bh}");
        Console.WriteLine($"{name}: {m.T.Count / 3} triangles, {size}^2 atlas at {maps.TexelsPerMetre / 1000f:0.00} texels/mm, baked in {w.ElapsedMilliseconds} ms");
        var lm = new LitMesh();
        for (int i = 0; i < m.T.Count; i++) { int v = m.T[i]; lm.P.Add(m.P[v]); lm.N.Add(m.N[v]); lm.UV.Add(maps.UV[v]); }
        for (int t = 0; t < m.T.Count / 3; t++) lm.Material.Add(0);
        return (lm, maps);
    }

    /// <summary>The grime map on the model: light grey, deepening to mud brown where DPM red is high (a check view).</summary>
    internal static LitMaterial GrimeView(Bake.Maps b)
    {
        int n = b.Size * b.Size;
        var mat = new LitMaterial { Name = "grime view", W = b.Size, H = b.Size, Colour = new Vector4[n], Surface = new Vector4[n], Occlusion = new float[n] };
        var clean = new Vector3(0.55f); var mud = new Vector3(0.20f, 0.07f, 0.01f);
        for (int i = 0; i < n; i++)
        {
            float g = b.Dpm[4 * i] / 255f;
            float nx = b.Normal[4 * i + 3] / 255f * 2f - 1f, ny = b.Normal[4 * i + 1] / 255f * 2f - 1f;
            var c = Vector3.Lerp(clean, mud, Math.Clamp(g, 0f, 1f));
            mat.Colour[i] = new Vector4(c, 1f); mat.Surface[i] = new Vector4(nx, ny, 0f, 0.3f); mat.Occlusion[i] = 1f;   // no occlusion: grime alone
        }
        return mat;
    }

    /// <summary>The maps as a renderer material; condition below 1 paints the tank-paint areas as the game would.</summary>
    internal static LitMaterial Material(Bake.Maps b, float condition = 1f, float grime = 0f)
    {
        int n = b.Size * b.Size;
        var mat = new LitMaterial { Name = "baked", W = b.Size, H = b.Size, Colour = new Vector4[n], Surface = new Vector4[n], Occlusion = new float[n] };
        var paint = new Vector3(Bake.Linear(0.36f), Bake.Linear(0.38f), Bake.Linear(0.27f));
        for (int i = 0; i < n; i++)
        {
            float B(byte[] a, int c) => a[4 * i + c] / 255f;
            var col = new Vector3(Bake.Linear(B(b.Base, 0)), Bake.Linear(B(b.Base, 1)), Bake.Linear(B(b.Base, 2)));
            float nx = B(b.Normal, 3) * 2f - 1f, ny = B(b.Normal, 1) * 2f - 1f;
            float smooth = 1f - B(b.Arm, 1), metal = B(b.Arm, 2);
            float pm = B(b.Dpm, 2);
            if (pm > 0.01f && B(b.Dpm, 1) <= condition) { col = Vector3.Lerp(col, paint, pm); smooth += (0.45f - smooth) * pm; metal *= 1f - pm; }
            float dirt = Math.Clamp(B(b.Dpm, 0) * grime * 1.6f - 0.25f * (1f - grime), 0f, 1f);
            if (dirt > 0f) { col = Vector3.Lerp(col, new Vector3(Bake.Linear(0.25f), Bake.Linear(0.21f), Bake.Linear(0.16f)), dirt * 0.85f); smooth = Lerp1(smooth, 0.15f, dirt); metal *= 1f - dirt; }
            mat.Colour[i] = new Vector4(col, 1f);
            mat.Surface[i] = new Vector4(nx, ny, metal, smooth);
            mat.Occlusion[i] = B(b.Arm, 0);
        }
        return mat;
    }

    static float Lerp1(float a, float b, float t) => a + (b - a) * t;

    static void EraStates(string o, string file, string title, (string name, ModuleOverhaul.Models.StereoModel.Mesh mesh)[] items)
    {
        var cells = new List<(string, string, Image)>();
        foreach (var (name, model) in items)
        {
            var (mesh, maps) = Baked(model, Bake.Era, 1024, name);
            if (Environment.GetEnvironmentVariable("ERA_DUMP") == name)
                foreach (var (tag, buf) in new[] { ("base", maps.Base), ("normal", maps.Normal), ("arm", maps.Arm), ("dpm", maps.Dpm) })
                {
                    var c = (byte[])buf.Clone(); for (int q = 3; q < c.Length; q += 4) c[q] = 255;
                    Prerender.Road.RoadProps.SaveBytes(c, maps.Size, Path.Combine(o, "dump_" + tag + ".png"));
                }
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var s = hi - lo; var mid = (lo + hi) * 0.5f; float r = s.Length() * 0.5f;
            cells.Add((name, $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m, {model.T.Count / 3} tris", R(mesh, Material(maps, 0.85f, 0.35f), 0.75f, 0.8f, 0.9f, mid, r)));
        }
        string path = Path.Combine(o, file);
        LitRenderer.Sheet(path, title, cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void EraKits(string o, bool k1Only)
    {
        var K = typeof(ModuleOverhaul.Models.EraKit);
        (string, ModuleOverhaul.Models.StereoModel.Mesh) I(string n, ModuleOverhaul.Models.StereoModel.Mesh m) => (n, m);
        var st = new[] { ModuleOverhaul.Models.EraState.Intact, ModuleOverhaul.Models.EraState.CoverGone, ModuleOverhaul.Models.EraState.Torn, ModuleOverhaul.Models.EraState.Corners, ModuleOverhaul.Models.EraState.LooseCover };
        string[] sn = { "intact", "cover blown off", "cover split and curled", "only the corners left", "the blown-off cover" };
        var k1 = new List<(string, ModuleOverhaul.Models.StereoModel.Mesh)>();
        var st1 = new[] { ModuleOverhaul.Models.EraState.Intact, ModuleOverhaul.Models.EraState.CoverGone, ModuleOverhaul.Models.EraState.Torn, ModuleOverhaul.Models.EraState.Peeled, ModuleOverhaul.Models.EraState.LooseCover };
        string[] sn1 = { "intact", "cover blown off, base scorched", "torn off at the end bends", "hinged up on its bolt", "the blown-off cover" };
        for (int i = 0; i < st1.Length; i++) { k1.Add(I("K-1 2-plate, " + sn1[i], ModuleOverhaul.Models.EraKit.Kontakt1(2, st1[i]))); k1.Add(I("K-1 1-plate, " + sn1[i], ModuleOverhaul.Models.EraKit.Kontakt1(1, st1[i]))); }
        EraStates(o, "era_k1_baked.png", "Kontakt-1 - 2-plate and 1-plate, intact and spent", k1.ToArray());
        if (k1Only) return;
        var k5 = new List<(string, ModuleOverhaul.Models.StereoModel.Mesh)>();
        int[] k5s = { 0, 1, 2, 4 };
        string[] sp = { "intact", "plate blown off", "plate bowed and lifted", "", "the blown-off plate" };
        foreach (int i in k5s) k5.Add(I("K-5, " + sp[i], ModuleOverhaul.Models.EraKit.Kontakt5(0.30f, 0.16f, true, st[i])));
        k5.Add(I("K-5 plate bent up and twisted", ModuleOverhaul.Models.EraKit.Kontakt5(0.30f, 0.16f, true, ModuleOverhaul.Models.EraState.Peeled)));
        k5.Add(I("K-5 without bolts or poles", ModuleOverhaul.Models.EraKit.Kontakt5(0.30f, 0.16f, false, st[0])));
        k5.Add(I("K-5 resized 0.45 x 0.22: no bolts or poles", ModuleOverhaul.Models.EraKit.Kontakt5(0.45f, 0.22f, false, st[0])));
        k5.Add(I("K-5 six-sided, intact", ModuleOverhaul.Models.EraKit.Kontakt5Hex(0.30f, 0.16f, st[0])));
        k5.Add(I("K-5 six-sided, spent: poles left", ModuleOverhaul.Models.EraKit.Kontakt5Hex(0.30f, 0.16f, ModuleOverhaul.Models.EraState.Torn)));
        k5.Add(I("K-5 six-sided, the blown-off plate", ModuleOverhaul.Models.EraKit.Kontakt5Hex(0.30f, 0.16f, ModuleOverhaul.Models.EraState.LooseCover)));
        EraStates(o, "era_k5_baked.png", "Kontakt-5 - intact, spent, options", k5.ToArray());
        var bz = new List<(string, ModuleOverhaul.Models.StereoModel.Mesh)>();
        for (int i = 0; i < 5; i++) bz.Add(I("Blazer, " + sn[i], ModuleOverhaul.Models.EraKit.Blazer(0.20f, 0.20f, true, st[i])));
        bz.Add(I("Blazer no bolts", ModuleOverhaul.Models.EraKit.Blazer(0.20f, 0.20f, false, st[0])));
        bz.Add(I("Blazer resized 0.18 x 0.40", ModuleOverhaul.Models.EraKit.Blazer(0.40f, 0.18f, true, st[0])));
        bz.Add(I("Blazer resized, corners left", ModuleOverhaul.Models.EraKit.Blazer(0.40f, 0.18f, true, st[3])));
        EraStates(o, "era_blazer_baked.png", "Blazer - intact, spent, options", bz.ToArray());
    }

    static void EraSheet(string o)
    {
        var cells = new List<(string, string, Image)>();
        (ModuleOverhaul.Models.EraModel.EraKind k, string name)[] tiles = { (ModuleOverhaul.Models.EraModel.EraKind.Kontakt1, "Kontakt-1"), (ModuleOverhaul.Models.EraModel.EraKind.Kontakt5, "Kontakt-5"), (ModuleOverhaul.Models.EraModel.EraKind.Blazer, "Blazer"), (ModuleOverhaul.Models.EraModel.EraKind.Custom, "Custom") };
        (LitMesh, Bake.Maps) k5 = default;
        foreach (var (k, name) in tiles)
        {
            var model = ModuleOverhaul.Models.EraModel.Build(k);
            var (mesh, maps) = Baked(model, Bake.Era, 1024, name);
            if (k == ModuleOverhaul.Models.EraModel.EraKind.Kontakt5) k5 = (mesh, maps);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var s = hi - lo; var mid = (lo + hi) * 0.5f; float r = s.Length() * 0.5f;
            cells.Add((name, $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m, {model.P.Count / 1} verts, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", R(mesh, Material(maps, 1f, 0.4f), 0.75f, 0.85f, 0.9f, mid, r)));
            cells.Add((name + ", low and close", "", R(mesh, Material(maps, 1f, 0.4f), -0.6f, 0.35f, 1f, mid + new Vector3(0.05f, 0.02f, 0f), r * 0.55f)));
        }
        {
            var (mesh, maps) = k5;
            var mid = new Vector3(0f, 0.04f, 0f); float r = 0.19f;
            foreach (var (c, g) in new[] { (1f, 0f), (1f, 0.5f), (0.4f, 0.5f), (0.4f, 1f) })
                cells.Add(($"Kontakt-5, condition {c:0.0}, grime {g:0.0}", "", R(mesh, Material(maps, c, g), 0.75f, 0.85f, 0.9f, mid, r)));
            cells.Add(("atlas: grime (DPM red)", "", Atlas(maps.Dpm, maps.Size, 520, 0)));
            cells.Add(("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)));
        }
        string path = Path.Combine(o, "era_baked.png");
        LitRenderer.Sheet(path, "ERA tiles - tank paint, condition and grime", cells, 2);
        Console.WriteLine("written to " + path);
    }

    internal static Image Atlas(byte[] rgba, int size, int show, int channel = -1, bool srgb = false)
    {
        var img = new Image(show, show);
        for (int y = 0; y < show; y++)
            for (int x = 0; x < show; x++)
            {
                int sx = x * size / show, sy = (show - 1 - y) * size / show, i = 4 * (sy * size + sx);
                img.Px[y * show + x] = channel < 0 ? new V(rgba[i] / 255.0, rgba[i + 1] / 255.0, rgba[i + 2] / 255.0) : new V(rgba[i + channel] / 255.0, rgba[i + channel] / 255.0, rgba[i + channel] / 255.0);
            }
        return img;
    }

    static Image R(LitMesh mesh, LitMaterial mat, float x, float y, float z, Vector3 focus, float radius) =>
        LitRenderer.Render(mesh, new[] { mat }, Look(x, y, z, focus), 900, 520, BgTop, BgBottom, radius);

    static void Fcs(string o)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.FcsModel.BuildMechanical(), Bake.FcsMechanical, 1024, "Mechanical FCS");
        var mat = Material(maps);
        var mid = new Vector3(0f, 0.14f, 0f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", "baked occlusion, wear and scratches", R(mesh, mat, 0.75f, 0.45f, 1f, mid, 0.27f)),
            ("knobs, close", "worn bakelite, scuffed edges", R(mesh, mat, 0.3f, 0.25f, 1f, new Vector3(0f, 0.09f, 0.05f), 0.1f)),
            ("dials, close", "occlusion in the window", R(mesh, mat, 0.15f, 0.2f, 1f, new Vector3(0f, 0.2f, 0.05f), 0.1f)),
            ("back", "brass plate, brackets", R(mesh, mat, -0.6f, 0.35f, -1f, new Vector3(0f, 0.09f, -0.08f), 0.15f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "fcs_mechanical_baked.png");
        LitRenderer.Sheet(path, "Mechanical FCS - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    /// <summary>A sheet for a panel-faced model; (cx, cy) a detail to look at close (before centring, roughly).</summary>
    static void Panel(string o, string name, ModuleOverhaul.Models.StereoModel.Mesh model, Bake.Finish[] finishes, string file, float cx, float cy)
    {
        var (mesh, maps) = Baked(model, finishes, 1024, name);
        var mat = Material(maps);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
        var s = hi - lo; var mid = (lo + hi) * 0.5f; float r = s.Length() * 0.5f;
        var near = new Vector3(cx, cy, hi.Z - 0.06f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.7f, 0.35f, 1f, mid, r)),
            ("front", "", R(mesh, mat, 0.02f, 0.05f, 1f, mid, r * 0.92f)),
            ("close", "", R(mesh, mat, 0.45f, 0.2f, 1f, near, r * 0.38f)),
            ("close, other side", "", R(mesh, mat, -0.5f, 0.35f, 1f, new Vector3(-cx * 0.6f, mid.Y, hi.Z - 0.04f), r * 0.4f)),
            ("back, three quarters", "", R(mesh, mat, -0.7f, 0.45f, -1f, mid, r)),
            ("side and top", "", R(mesh, mat, 1f, 0.8f, 0.2f, mid, r)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, file);
        LitRenderer.Sheet(path, name + " - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Electronic(string o)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.FcsModel.Build(), Bake.FcsElectronic, 1024, "Electronic FCS");
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.FcsModel.ElectronicSize();
        var mid = new Vector3(0f, 0.16f, 0f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.75f, 0.45f, 1f, mid, 0.33f)),
            ("panel", "meters, lamps, selector, range wheels, gain, fuses, toggles, buttons, plate", R(mesh, mat, 0.02f, 0.05f, 1f, new Vector3(0f, 0.16f, 0.1f), 0.2f)),
            ("panel, close", "range wheels, guarded toggle", R(mesh, mat, 0.35f, 0.2f, 1f, new Vector3(-0.06f, 0.1f, 0.12f), 0.08f)),
            ("panel, close", "lamps and selector", R(mesh, mat, -0.3f, 0.25f, 1f, new Vector3(0.09f, 0.21f, 0.12f), 0.07f)),
            ("back, three quarters", "cables into the junction box, ground strap", R(mesh, mat, -0.7f, 0.6f, -1f, new Vector3(0f, 0.1f, -0.1f), 0.3f)),
            ("back, close", "connectors, glands", R(mesh, mat, 0.6f, 0.35f, -1f, new Vector3(0.08f, 0.12f, -0.12f), 0.12f)),
            ("side", "louvres, latches", R(mesh, mat, 1f, 0.25f, 0.3f, mid, 0.3f)),
            ("louvres, close", "pressed hoods", R(mesh, mat, 0.55f, 0.7f, 0.25f, new Vector3(0.05f, 0.3f, 0.02f), 0.09f)),
            ("side louvres, close", "", R(mesh, mat, 1f, -0.15f, 0.35f, new Vector3(0.19f, 0.17f, 0f), 0.08f)),
            ("top", "stamped vent panel", R(mesh, mat, 0.3f, 1f, 0.4f, mid, 0.33f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "fcs_electronic_baked.png");
        LitRenderer.Sheet(path, "Electronic FCS - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Elec(string o, ModuleOverhaul.Models.StabModel.Variant v, string title, string file)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.StabModel.Build(v), Bake.Stabiliser, 1024, title);
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.StabModel.ModelSize(v);
        var mid = new Vector3(0f, s.Y * 0.5f, 0f);
        float r = MathF.Max(s.X, MathF.Max(s.Y, s.Z)) * 0.66f;
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.9f, 0.45f, 0.8f, mid, r)),
            ("back, three quarters", "solenoids", R(mesh, mat, -0.9f, 0.4f, -0.7f, mid, r)),
            ("from below", "drive end, output shaft", R(mesh, mat, 0.5f, -0.9f, 0.6f, mid, r)),
            ("other side", "control box", R(mesh, mat, -0.8f, 0.35f, 0.9f, mid, r)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, file);
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Radiator(string o, ModuleOverhaul.Models.RadiatorModel.Variant v, string title, string file)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.RadiatorModel.Build(v), Bake.Radiator, 1024, title);
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.RadiatorModel.ModelSize(v);
        var mid = new Vector3(0f, s.Y * 0.5f, 0f);
        float r = MathF.Max(s.X, s.Y) * 0.62f;
        bool sq = v == ModuleOverhaul.Models.RadiatorModel.Variant.Square;
        var tank = sq ? new Vector3(-0.2f, s.Y - 0.05f, 0.02f) : new Vector3(s.X * 0.5f - 0.04f, s.Y - 0.03f, 0.02f);
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.7f, 0.35f, 1f, mid, r)),
            ("back, three quarters", "", R(mesh, mat, -0.7f, 0.3f, -1f, mid, r)),
            ("tank corner, close", "bevels and welds", R(mesh, mat, sq ? -0.8f : 0.8f, 0.6f, 0.7f, tank, 0.1f)),
            ("bottom corner, close", "end bevel", R(mesh, mat, sq ? -0.7f : 0.7f, 0.35f, 1f, sq ? new Vector3(-0.2f, 0.04f, 0.03f) : new Vector3(s.X * 0.5f - 0.04f, 0.05f, 0.03f), 0.13f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, file);
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Turbo(string o)
    {
        const string title = "Turbocharger";
        var model = ModuleOverhaul.Models.TurboModel.Build();
        var (mesh, maps) = Baked(model, Bake.Turbo, 1024, title);
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.TurboModel.ModelSize();
        var mid = new Vector3(0f, s.Y * 0.5f, 0f);
        float r = s.Length() * 0.5f;
        var cells = new List<(string, string, Image)>
        {
            ("compressor side, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, -0.8f, 0.35f, -0.7f, mid, r)),
            ("turbine side, three quarters", "", R(mesh, mat, 0.8f, 0.3f, 0.8f, mid, r)),
            ("compressor inlet, close", "wheel, hose bead", R(mesh, mat, -1f, 0.15f, -0.15f, new Vector3(-0.1f, mid.Y, 0f), r * 0.45f)),
            ("exhaust outlet, close", "turbine wheel, V-band flange", R(mesh, mat, 1f, 0.2f, 0.15f, new Vector3(0.12f, mid.Y, 0f), r * 0.45f)),
            ("from below", "turbine inlet flange, oil drain", R(mesh, mat, 0.4f, -1f, 0.5f, mid, r)),
            ("front", "wastegate actuator", R(mesh, mat, 0.05f, 0.05f, -1f, mid, r * 0.92f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "turbo_baked.png");
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Intercooler(string o)
    {
        const string title = "Intercooler";
        var (mesh, maps) = Baked(ModuleOverhaul.Models.IntercoolerModel.Build(), Bake.Intercooler, 1024, title);
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.IntercoolerModel.ModelSize();
        var mid = new Vector3(0f, s.Y * 0.5f, 0f);
        float r = s.X * 0.62f;
        var cells = new List<(string, string, Image)>
        {
            ("front, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.7f, 0.35f, 1f, mid, r)),
            ("back, three quarters", "", R(mesh, mat, -0.7f, 0.3f, -1f, mid, r)),
            ("end tank and pad, close", "bolting pad, welds", R(mesh, mat, 1f, 0.3f, 0.5f, new Vector3(s.X * 0.5f - 0.05f, mid.Y, 0f), 0.13f)),
            ("top", "", R(mesh, mat, 0.2f, 1f, 0.5f, mid, r)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "intercooler_baked.png");
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }


    /// <summary>Gasoline piston engines baked as the game will show them: one atlas per layout from its kit (start, one
    /// cylinder piece, output), every stacked or turned piece reusing its piece's uvs.</summary>
    static void Pistons(string o)
    {
        foreach (var l in new[] { ModuleOverhaul.Models.PistonEngineModel.Layout.Inline, ModuleOverhaul.Models.PistonEngineModel.Layout.V, ModuleOverhaul.Models.PistonEngineModel.Layout.Radial, ModuleOverhaul.Models.PistonEngineModel.Layout.Flat })
        {
            string onlyL = Environment.GetEnvironmentVariable("PISTON_ONLY");
            if (onlyL != null && !string.Equals(onlyL, l.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
            bool radial = l == ModuleOverhaul.Models.PistonEngineModel.Layout.Radial;
            int many = radial ? 9 : 6, few = radial ? 5 : 3;
            string unit = radial ? "cylinders" : "cylinder pieces";
            string title = $"Gasoline piston engine: {l}";
            var kit = ModuleOverhaul.Models.PistonEngineModel.Kit(l);
            var (_, maps) = Baked(kit, radial ? Bake.PistonRadial : Bake.Piston, 2048, title + " kit");
            var mat = Material(maps);
            LitMesh Engine(int n, out Vector3 lo, out Vector3 hi, out int tris)
            {
                var m = ModuleOverhaul.Models.PistonEngineModel.Assemble(l, n);
                var uv = ModuleOverhaul.Models.PistonEngineModel.KitUV(l, n, maps.UV);
                lo = new(float.MaxValue); hi = new(float.MinValue);
                foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
                var lm = new LitMesh();
                for (int i = 0; i < m.T.Count; i++) { int v = m.T[i]; lm.P.Add(m.P[v]); lm.N.Add(m.N[v]); lm.UV.Add(uv[v]); }
                for (int t = 0; t < m.T.Count / 3; t++) lm.Material.Add(0);
                tris = m.T.Count / 3;
                return lm;
            }
            var big = Engine(many, out var lo, out var hi, out int tb);
            var small = Engine(few, out var lo2, out var hi2, out int ts);
            var s = hi - lo; var mid = (lo + hi) * 0.5f; var mid2 = (lo2 + hi2) * 0.5f;
            float r = MathF.Max(s.X, MathF.Max(s.Y, s.Z)) * (radial ? 0.6f : 0.5f);
            float r2 = MathF.Max((hi2 - lo2).X, MathF.Max((hi2 - lo2).Y, (hi2 - lo2).Z)) * (radial ? 0.6f : 0.5f);
            var cells = new List<(string, string, Image)>
            {
                ($"{(radial ? "fan end" : "front")} three quarters, {many} {unit}", $"{s.X:0.00} x {s.Y:0.00} x {s.Z:0.00} m at the vanilla reference size, {tb} triangles", R(big, mat, 0.8f, 0.5f, -1f, mid, r)),
                ("output end, three quarters", "", R(big, mat, -0.8f, 0.45f, 1f, mid, r)),
                ("+x side", "", R(big, mat, 1f, 0.15f, 0.02f, mid, r)),
                ("-x side, from above", "", R(big, mat, -1f, 0.6f, 0.1f, mid, r)),
                ($"{few} {unit}", $"{ts} triangles", R(small, mat, 0.8f, 0.5f, -1f, mid2, r2)),
                (radial ? "cylinder heads, close" : "cylinder pieces, close", "", radial
                    ? R(big, mat, 0.3f, 0.5f, 1f, new Vector3(0f, 0.42f, 0f), 0.35f)
                    : R(big, mat, 0.9f, 0.6f, 0.3f, new Vector3(0f, hi.Y - 0.2f, mid.Z), 0.42f)),
                (radial ? "crankcase, close" : "block and crankcase, close", "", radial ? R(big, mat, 0.6f, 0.3f, 1f, new Vector3(0f, 0f, 0.1f), 0.3f) : R(big, mat, 1f, 0.1f, 0.25f, new Vector3(hi.X - 0.1f, lo.Y + 0.3f, mid.Z), 0.3f)),
                (radial ? "exhaust and intake, close" : "exhaust manifold, close", "", radial ? R(big, mat, -0.5f, 0.4f, -1f, new Vector3(0f, 0.3f, -0.2f), 0.3f) : R(big, mat, -1f, 0.35f, 0.3f, new Vector3(lo.X + 0.1f, hi.Y - 0.3f, mid.Z), 0.3f)),
                ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
                ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
            };
            LitRenderer.Sheet(Path.Combine(o, $"piston_{l.ToString().ToLowerInvariant()}_baked.png"), title + " - baked maps", cells, 2);
        }
    }

    static void Transmissions(string o)
    {
        TransmissionSheet(o, "Transmission: double differential, inline", "transmission_inline_baked.png", ModuleOverhaul.Models.GearboxInlineModel.Assemble);
        TransmissionSheet(o, "Transmission: double differential, transverse", "transmission_transverse_baked.png", ModuleOverhaul.Models.GearboxTransverseModel.Assemble);
        TransmissionSheet(o, "Transmission: CVT", "transmission_cvt_baked.png", ModuleOverhaul.Models.GearboxCvtModel.Assemble);
        TransmissionSheet(o, "Transmission: vanilla longitudinal", "transmission_vanilla_lon_baked.png", ModuleOverhaul.Models.GearboxVanillaModel.AssembleLongitudinal);
        TransmissionSheet(o, "Transmission: vanilla transverse", "transmission_vanilla_tra_baked.png", ModuleOverhaul.Models.GearboxVanillaModel.AssembleTransverse);
    }

    static void TransmissionSheet(string o, string title, string file, Func<int, ModuleOverhaul.Models.StereoModel.Mesh> build)
    {
        string only = Environment.GetEnvironmentVariable("TRANS_ONLY");
        if (only == null || file.Contains(only)) TransmissionSheetCore(o, title, file, build);
    }

    static void TransmissionSheetCore(string o, string title, string file, Func<int, ModuleOverhaul.Models.StereoModel.Mesh> build)
    {
        var cells = new List<(string, string, Image)>();
        foreach (int gears in new[] { 4, 7 })
        {
            var model = ModuleOverhaul.Models.FcsModel.Centred(build(gears));
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var s = hi - lo;
            int tris = model.T.Count / 3;
            var (mesh, maps) = Baked(model, Bake.Transmission, 2048, $"{title}, {gears} gears");
            var mat = Material(maps);
            var mid = (lo + hi) * 0.5f;
            float r = MathF.Max(s.Z, s.X) * 0.5f;
            cells.Add(($"{gears} gear sections, input end", $"{s.X:0.00} x {s.Y:0.00} x {s.Z:0.00} m, {tris} triangles", R(mesh, mat, 0.8f, 0.5f, -1f, mid, r)));
            cells.Add(($"{gears} gear sections, output end", "", R(mesh, mat, -0.8f, 0.5f, 1f, mid, r)));
            if (gears == 4)
            {
                cells.Add(("+x side", "", R(mesh, mat, 1f, 0.12f, 0.02f, mid, r)));
                cells.Add(("from above", "", R(mesh, mat, 0.05f, 1f, -0.25f, mid, r)));
                cells.Add(("drum and steering unit, close", "", R(mesh, mat, 0.9f, 0.35f, 0.5f, new Vector3(hi.X - 0.15f, mid.Y, hi.Z - 0.25f), 0.33f)));
                cells.Add(("input end and gear sections, close", "", R(mesh, mat, 0.8f, 0.45f, -0.8f, new Vector3(0f, mid.Y, lo.Z + 0.3f), 0.33f)));
            }
        }
        string path = Path.Combine(o, file);
        float keep = LitRenderer.Exposure;
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine($"written to {path}");
    }

    static void Driveshafts(string o)
    {
        const string title = "Driveshaft: tube, end cap, joint";
        var cells = new List<(string, string, Image)>();
        (LitMesh mesh, LitMaterial mat, Vector3 lo, Vector3 hi, int tris) Make(ModuleOverhaul.Models.StereoModel.Mesh model, string name, int size)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var (mesh, maps) = Baked(model, Bake.Driveshaft, size, name);
            return (mesh, Material(maps), lo, hi, model.T.Count / 3);
        }
        var run = Make(ModuleOverhaul.Models.DriveshaftModel.Demo(), title + ", a run", 2048);
        var mid = (run.lo + run.hi) * 0.5f;
        cells.Add(("a run: flange, shaft, joint, shaft, flange", $"{run.tris} triangles", R(run.mesh, run.mat, 0.7f, 0.6f, -0.8f, mid, 0.5f)));
        cells.Add(("the joint, close", "", R(run.mesh, run.mat, 0.6f, 0.5f, -1f, new Vector3(0f, 0f, 0.757f), 0.2f)));
        foreach (var (name, model) in new[] { ("end cap", ModuleOverhaul.Models.DriveshaftModel.EndCap()), ("joint collar", ModuleOverhaul.Models.DriveshaftModel.JointCap()),
                                              ("joint", ModuleOverhaul.Models.DriveshaftModel.Joint()), ("tube, 1 m", ModuleOverhaul.Models.DriveshaftModel.Tube()) })
        {
            var p = Make(model, title + ", " + name, 1024);
            var s = p.hi - p.lo;
            float r = MathF.Max(s.X, MathF.Max(s.Y, s.Z)) * 0.75f;
            cells.Add((name, $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m, {p.tris} triangles", R(p.mesh, p.mat, 0.7f, 0.5f, name == "end cap" || name == "joint collar" ? 1f : -1f, (p.lo + p.hi) * 0.5f, r)));
        }
        string path = Path.Combine(o, "driveshaft_baked.png");
        LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
        Console.WriteLine($"written to {path}");
    }

    static void Turbines(string o)
    {
        foreach (var st in new[] { ModuleOverhaul.Models.TurbineEngineModel.Style.Agt1500 })
        {
            bool agt = st == ModuleOverhaul.Models.TurbineEngineModel.Style.Agt1500;
            string title = agt ? "Gas turbine: AGT1500 with recuperator" : "Transaxial turbine: GTD-1000 style";
            var model = ModuleOverhaul.Models.TurbineEngineModel.Build(st);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var s = hi - lo;
            int tris = model.T.Count / 3;
            {
                // The driveshaft port should lie on the output flange's face: a face vertex sits at its radius around it.
                var (port, face) = ModuleOverhaul.Models.TurbineEngineModel.Output(st);
                int onFace = 0; float near = float.MaxValue;
                foreach (var p in model.P)
                {
                    var d = p - port;
                    float along = Vector3.Dot(d, face);
                    float across = (d - along * face).Length();
                    if (MathF.Abs(along) < 0.0005f && across < 0.13f) onFace++;
                    if (along > 0.0005f && across < 0.13f) near = MathF.Min(near, along);
                }
                Console.WriteLine($"{st}: port {port}, facing {face}, {onFace} vertices on its face within 0.13 m, nearest geometry beyond the face {near:0.####} m");
            }
            var (mesh, maps) = Baked(model, Bake.Turbine, 2048, title);
            var mat = Material(maps);
            var mid = (lo + hi) * 0.5f;
            float r = s.Z * 0.44f;
            var cells = new List<(string, string, Image)>
            {
                ("inlet end, three quarters", $"{s.X:0.00} x {s.Y:0.00} x {s.Z:0.00} m, {tris} triangles", R(mesh, mat, 0.8f, 0.5f, -1f, mid, r)),
                ("output end, three quarters", "", R(mesh, mat, -0.8f, 0.45f, 1f, mid, r)),
                ("+x side", "", R(mesh, mat, 1f, 0.15f, 0.02f, mid, r)),
                ("-x side, from above", "", R(mesh, mat, -1f, 0.6f, 0.1f, mid, r)),
                (agt ? "accessory gearbox, close" : "inlet and dust fan, close", "", agt
                    ? R(mesh, mat, 0.5f, 0.2f, -1f, new Vector3(0f, lo.Y + 0.18f, lo.Z + 0.1f), 0.35f)
                    : R(mesh, mat, 0.9f, 0.4f, -0.6f, new Vector3(hi.X - 0.12f, lo.Y + 0.4f, lo.Z + 0.15f), 0.3f)),
                (agt ? "recuperator and output, close" : "gearbox and output, close", "", agt
                    ? R(mesh, mat, -0.7f, 0.4f, 0.8f, new Vector3(-0.25f, mid.Y, hi.Z - 0.4f), 0.45f)
                    : R(mesh, mat, 0.8f, 0.3f, 0.7f, new Vector3(hi.X - 0.2f, lo.Y + 0.3f, hi.Z - 0.12f), 0.32f)),
                ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
                ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
            };
            string path = Path.Combine(o, agt ? "turbine_agt1500_baked.png" : "turbine_gtd1000_baked.png");
            LitRenderer.Sheet(path, title + " - baked maps", cells, 2);
            Console.WriteLine($"{st}: {tris} triangles, {maps.TexelsPerMetre / 1000f:0.00} texels/mm; written to {path}");
        }
    }

    static void Gyro(string o)
    {
        var v = ModuleOverhaul.Models.StabModel.Variant.Gyro;
        var (mesh, maps) = Baked(ModuleOverhaul.Models.StabModel.Build(v), Bake.Stabiliser, 1024, "Gyro Stabilizer");
        var mat = Material(maps);
        var s = ModuleOverhaul.Models.StabModel.ModelSize(v);
        var mid = new Vector3(0f, 0.12f, 0f);
        var cells = new List<(string, string, Image)>
        {
            ("outer face, three quarters", $"{s.X:0.000} x {s.Y:0.000} x {s.Z:0.000} m", R(mesh, mat, 0.9f, 0.45f, 0.8f, mid, 0.2f)),
            ("gun side, three quarters", "mounting flange", R(mesh, mat, -0.9f, 0.4f, -0.7f, mid, 0.2f)),
            ("top cover", "connector, lubrication fitting", R(mesh, mat, 0.4f, 1f, 0.5f, new Vector3(0f, 0.21f, 0f), 0.13f)),
            ("connector, close", "dust cap on its chain", R(mesh, mat, 0.6f, 0.6f, 0.8f, new Vector3(-0.02f, 0.225f, 0.045f), 0.05f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "stab_gyro_baked.png");
        LitRenderer.Sheet(path, "Gyro Stabilizer - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Battery(string o)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.BatteryModel.Build(ModuleOverhaul.Models.BatteryModel.Variant.Stacked), Bake.Battery, 1024, "Battery Stack");
        var mat = Material(maps);
        float cy = ModuleOverhaul.Models.BatteryModel.CellY;
        var cells = new List<(string, string, Image)>
        {
            ("stack", "baked occlusion, wear and scratches", R(mesh, mat, 0.9f, 0.5f, 0.6f, new Vector3(0f, cy, 0f), 0.5f)),
            ("stack, box side", "", R(mesh, mat, -0.9f, 0.4f, 0.8f, new Vector3(0f, cy, 0f), 0.5f)),
            ("terminals, close", "", R(mesh, mat, 0.6f, 0.7f, 0.8f, new Vector3(0.145f, cy * 1.9f, 0f), 0.08f)),
            ("frame and tray, close", "", R(mesh, mat, 0.8f, 0.3f, -0.9f, new Vector3(0.2f, cy, -0.1f), 0.2f)),
            ("atlas: base colour", $"{maps.Size} px, {maps.TexelsPerMetre / 1000f:0.00} texels/mm", Atlas(maps.Base, maps.Size, 520)),
            ("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)),
        };
        string path = Path.Combine(o, "battery_baked.png");
        LitRenderer.Sheet(path, "Battery Stack - baked maps", cells, 2);
        Console.WriteLine("written to " + path);
    }

    static void Stereo(string o)
    {
        var (mesh, maps) = Baked(ModuleOverhaul.Models.StereoModel.Build(ModuleOverhaul.Models.StereoModel.DefaultBaseline), Bake.Rangefinder, 1024, "Stereoscopic rangefinder");
        float hx = ModuleOverhaul.Models.StereoModel.DefaultBaseline * 0.5f - ModuleOverhaul.Models.StereoModel.HeadLength * 0.5f;
        var head = new Vector3(hx, 0.1f, 0.03f);
        var cells = new List<(string, string, Image)>();
        foreach (float c in new[] { 1f, 0.6f, 0.3f, 0.05f })
            cells.Add(($"tank paint, condition {c:0.00}", c >= 1f ? "factory new" : "worn through at edges and scratches first", R(mesh, Material(maps, c), 0.7f, 0.4f, 1f, head, 0.22f)));
        cells.Add(("atlas: wear (DPM green)", "where the paint goes first", Atlas(maps.Dpm, maps.Size, 520, 1)));
        cells.Add(("atlas: occlusion", "", Atlas(maps.Arm, maps.Size, 520, 0)));
        string path = Path.Combine(o, "stereo_baked.png");
        LitRenderer.Sheet(path, "Stereoscopic rangefinder - baked maps, paint by condition", cells, 2);
        Console.WriteLine("written to " + path);
    }
}
