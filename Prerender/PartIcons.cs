using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Bake = ModuleOverhaul.Models.Bake;
using M = ModuleOverhaul.Models;

namespace Prerender;

/// <summary>
/// Designer part icons for ModuleOverhaul: each part's own model and baked maps (as the game builds them), rendered
/// at 128x128 on a transparent background from the same three-quarter view as the rack icons. Transparency comes
/// from rendering twice, on black and on white: alpha = 1 - (white - black). Files are named by part name and go to
/// &lt;out&gt;/icons; copy them to ModuleOverhaul/Resources/Icons.
/// </summary>
static class PartIcons
{
    const int Size = 128, BakeSize = 512;

    public static void Run(string outDir, string only)
    {
        string o = Path.Combine(outDir, "icons");
        Directory.CreateDirectory(o);
        var parts = new List<(string[] Names, Func<M.StereoModel.Mesh> Build, Bake.Finish[] Finish)>
        {
            (new[] { "moBattery" }, () => M.BatteryModel.Build(M.BatteryModel.Variant.Single), Bake.Battery),
            (new[] { "moBatteryPair" }, () => M.BatteryModel.Build(M.BatteryModel.Variant.Pair), Bake.Battery),
            (new[] { "moBatteryStacked" }, () => M.BatteryModel.Build(M.BatteryModel.Variant.Stacked), Bake.Battery),
            (new[] { "moFcsMechanical" }, M.FcsModel.BuildMechanical, Bake.FcsMechanical),
            (new[] { "moFcs" }, M.FcsModel.Build, Bake.FcsElectronic),
            (new[] { "moFcsDigital" }, () => M.DigitalModel.Build(M.DigitalModel.Variant.A), Bake.FcsDigital),
            (new[] { "moFcsDigitalB" }, () => M.DigitalModel.Build(M.DigitalModel.Variant.B), Bake.FcsDigital),
            (new[] { "moDriverControls" }, () => M.DriverModel.Build(M.DriverModel.Variant.A), Bake.DriverConsole),
            (new[] { "moDriverControlsB" }, () => M.DriverModel.Build(M.DriverModel.Variant.B), Bake.DriverPanel),
            (new[] { "moGyroStabilizer" }, () => M.StabModel.Build(M.StabModel.Variant.Gyro), Bake.Stabiliser),
            (new[] { "moElecVertStabilizer" }, () => M.StabModel.Build(M.StabModel.Variant.ElectricalVertical), Bake.Stabiliser),
            (new[] { "moHydVertStabilizer" }, () => M.StabModel.Build(M.StabModel.Variant.HydraulicVertical), Bake.Stabiliser),
            (new[] { "moElecHorzStabilizer" }, () => M.StabModel.Build(M.StabModel.Variant.ElectricalHorizontal), Bake.Stabiliser),
            (new[] { "moHydHorzStabilizer" }, () => M.StabModel.Build(M.StabModel.Variant.HydraulicHorizontal), Bake.Stabiliser),
            (new[] { "moEraKontakt1" }, () => M.EraKit.Kontakt1(2, M.EraState.Intact), Bake.Era),
            (new[] { "moEraKontakt1Wedge" }, () => M.EraKit.Kontakt1(1, M.EraState.Intact), Bake.Era),
            (new[] { "moEraKontakt5" }, () => M.EraKit.Kontakt5(0.30f, 0.16f, true, M.EraState.Intact), Bake.Era),
            (new[] { "moEraKontakt5Unbolted" }, () => M.EraKit.Kontakt5(0.30f, 0.16f, false, M.EraState.Intact), Bake.Era),
            (new[] { "moEraKontakt5Hex" }, () => M.EraKit.Kontakt5Hex(0.30f, 0.16f, M.EraState.Intact), Bake.Era),
            (new[] { "moEraBlazer" }, () => M.EraKit.Blazer(0.20f, 0.20f, true, M.EraState.Intact), Bake.Era),
            (new[] { "moEraBlazerNoBolts" }, () => M.EraKit.Blazer(0.20f, 0.20f, false, M.EraState.Intact), Bake.Era),
            (new[] { "moEraCustom" }, () => M.EraModel.Build(M.EraModel.EraKind.Custom), Bake.Era),
            (new[] { "moStereoRangefinder" }, () => M.StereoModel.Build(M.StereoModel.DefaultBaseline), Bake.Rangefinder),
            (new[] { "moLaserRangefinder" }, M.LaserModel.Build, Bake.Rangefinder),
            (new[] { "moRadiator" }, () => M.RadiatorModel.Build(M.RadiatorModel.Variant.Square), Bake.Radiator),
            (new[] { "moRadiatorRect" }, () => M.RadiatorModel.Build(M.RadiatorModel.Variant.Rectangle), Bake.Radiator),
            (new[] { "moRadio" }, () => M.RadioModel.Build(M.RadioModel.Variant.Single), Bake.Radio),
            (new[] { "moRadioPair" }, () => M.RadioModel.Build(M.RadioModel.Variant.Pair), Bake.Radio),
            (new[] { "moExtinguisher" }, M.ExtinguisherModel.Build, Bake.Extinguisher),
            (new[] { "moTurbocharger" }, M.TurboModel.Build, Bake.Turbo),
            (new[] { "moIntercooler" }, M.IntercoolerModel.Build, Bake.Intercooler),
            (new[] { "moLaserWarning" }, M.LwsModel.Build, Bake.LaserWarning),
            (new[] { "moLaserWarningBox" }, M.LwsModel.BuildBox, Bake.LaserWarning),
            (new[] { "moApsRadar" }, M.ApsModel.BuildPanel, Bake.ApsOuter),
            (new[] { "moApsRadarMast" }, M.ApsModel.BuildMast, Bake.ApsOuter),
            (new[] { "moApsControl" }, M.ApsModel.BuildControl, Bake.ApsControl),
            (new[] { "moWedgeFuelTank" }, () => M.FuelTankModel.BuildWedge(), Bake.FuelTank),
            (new[] { "moApsLauncher" }, () => M.ApsModel.BuildFixed(), Bake.ApsOuter),
            (new[] { "moApsLauncherPainted" }, () => M.ApsModel.BuildFixed(3, true), Bake.ApsOuter),
            (new[] { "moApsLauncherTurret" }, M.ApsModel.BuildTurret, Bake.ApsOuter),
            (new[] { "moAirFilter" }, M.AirFilterModel.Build, Bake.AirFilter),
            (new[] { "moAirFilterPanel" }, M.AirFilterModel.BuildPanel, Bake.AirFilter),
            (Smokes(), M.SmokeModel.Build, Bake.Smoke),
            (new[] { "moAutoloaderT72" }, () => M.AutoloaderModel.Build(M.AutoloaderModel.Variant.T72, M.AutoloaderModel.Sample125, 1.0f, 0.75f), Bake.Autoloader),
            (new[] { "moAutoloaderT64" }, () => M.AutoloaderModel.Build(M.AutoloaderModel.Variant.T64, M.AutoloaderModel.Sample125, 1.0f, 0.75f), Bake.Autoloader),
            (new[] { "moAutoloaderBustle" }, Bustle, Bake.Autoloader),
        };
        var sheet = new List<(string, string, Image)>();
        foreach (var (names, build, finish) in parts)
        {
            if (only != "all" && Array.IndexOf(names, only) < 0) continue;
            var model = build();
            var (mesh, maps) = BakePreview.Baked(model, finish, BakeSize, names[0]);
            var mat = BakePreview.Material(maps, 1f, 0f);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in model.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            var mid = (lo + hi) * 0.5f; float r = (hi - lo).Length() * 0.5f * 1.08f;
            Icon(o, names, mesh, new[] { mat }, new Vector3(0.75f, 0.62f, 0.9f), mid, r, sheet);
        }
        if (only is "all" or "ammo") AmmoParts(o, sheet);
        if (sheet.Count > 0)
        {
            string path = Path.Combine(o, "part_icons.png");
            LitRenderer.Sheet(path, "Part icons (2x, on the designer grey)", sheet, 6);
            Console.WriteLine("written to " + path);
        }
    }

    /// <summary>Renders one icon (on black and on white for the alpha) and saves it under every name.</summary>
    internal static void Icon(string o, string[] names, LitMesh mesh, IReadOnlyList<LitMaterial> mats, Vector3 dir, Vector3 focus, float r, List<(string, string, Image)> sheet)
    {
        var view = new LitView(dir, 1f, focus);
        var black = LitRenderer.Render(mesh, mats, view, Size, Size, new V(0, 0, 0), new V(0, 0, 0), r);
        var white = LitRenderer.Render(mesh, mats, view, Size, Size, new V(1, 1, 1), new V(1, 1, 1), r);
        var rgba = new byte[Size * Size * 4];
        var shown = new Image(Size, Size);
        var bg = new V(38 / 255.0, 43 / 255.0, 49 / 255.0);
        for (int i = 0; i < Size * Size; i++)
        {
            var b = black.Px[i]; var w = white.Px[i];
            double a = Math.Clamp(1.0 - ((w.X - b.X) + (w.Y - b.Y) + (w.Z - b.Z)) / 3.0, 0.0, 1.0);
            V c = a > 0.002 ? b * (1.0 / a) : new V(0, 0, 0);
            // System.Drawing's 32bpp ARGB is BGRA in memory.
            rgba[4 * i] = B(c.Z); rgba[4 * i + 1] = B(c.Y); rgba[4 * i + 2] = B(c.X); rgba[4 * i + 3] = B(a);
            shown.Px[i] = c * a + bg * (1 - a);
        }
        foreach (var n in names) Prerender.Road.RoadProps.SaveBytes(rgba, Size, Path.Combine(o, n + ".png"));
        sheet.Add((Titles.TryGetValue(names[0], out var t) ? t : names[0], "", Upscale(shown, 2)));
    }

    /// <summary>
    /// AmmoOverhaul's own parts: the autocannon (the small breech from the shared art code, with a barrel stub), its
    /// box magazine (the shared magazine model in the breeches' black), and the Launcher (a 2 x 2 block of tubes as
    /// LauncherModel builds them, in olive paint). Scenes are in calibres.
    /// </summary>
    static void AmmoParts(string o, List<(string, string, Image)> sheet)
    {
        Breeches.BreechPreview.BuildMaterials();
        var mats = new List<LitMaterial>(Breeches.BreechPreview.materials);
        var edge = mats[(int)Breeches.Look.BlackEdge];
        mats.Add(new LitMaterial { Name = "magazine edge", W = edge.W, H = edge.H, Colour = edge.Colour, Surface = edge.Surface, Occlusion = edge.Occlusion, UScale = edge.UScale, VScale = edge.VScale, Overlay = true, Opaque = true });
        int black = (int)Breeches.Look.Black, edgeMat = mats.Count - 1;
        mats.Add(LitMaterial.Flat("olive", 0.30f, 0.33f, 0.20f, 0f, 0.35f));
        int olive = mats.Count - 1;
        mats.Add(LitMaterial.Flat("bore", 0.05f, 0.05f, 0.05f, 0f, 0.1f));
        int bore = mats.Count - 1;
        float exposure = LitRenderer.Exposure;
        LitRenderer.Exposure = 1.6f;   // black gloss paint: lit brighter so the parts read
        try
        {
            const float propellant = 4f;
            float depth = Breeches.Breech.DefaultBlockDepth + propellant;

            // Autocannon: the breech and a barrel stub along the bore (+z), the barrel in the black paint.
            var ac = Breeches.BreechPreview.ForRender(Breeches.Autocannon.BuildSmall(propellant));
            Tube(ac, Vector2.Zero, 0f, 9f, 0.75f, 0.5f, black, bore);
            Tube(ac, Vector2.Zero, 7.6f, 9f, 0.95f, 0.5f, black, bore);   // muzzle collar
            Icon(o, new[] { "autocannon" }, ac, mats, new Vector3(-0.8f, 0.55f, -0.6f), new Vector3(0f, -0.3f, (9f - depth) / 2f), (9f + depth) * 0.5f * 0.8f, sheet);

            // Magazine: a box magazine for a 1.3-calibre round, 3 rounds deep.
            const float m = Breeches.BreechArt.RefCalibre, units = 1f / m, roundDia = 1.3f * m, roundLen = 7f * m;
            var box = Breeches.MagazineModel.Box(roundDia, roundLen, 1, 3);
            var mag = new LitMesh();
            float edgeV = m / Breeches.MagazineModel.EdgeTile / edge.VScale;
            Breeches.MagazineModel.Append(mag, box, p => { var q = p * units; return new Vector3(-q.X, q.Y, q.Z); }, units, black, edgeMat, edgeV);
            Bounds(mag, out var mlo, out var mhi);
            Icon(o, new[] { "magazine" }, mag, mats, new Vector3(0.75f, 0.55f, 0.85f), (mlo + mhi) * 0.5f, (mhi - mlo).Length() * 0.5f * 1.08f, sheet);

            // Launcher: four tubes, 1 calibre bore, the walls LauncherGeometry gives (6 %), 8 calibres long.
            var lm = new LitMesh();
            float wall = 0.06f, ro = 0.5f + wall, pitch = 2f * ro;
            foreach (var c in new[] { new Vector2(-0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f) })
                Tube(lm, c * pitch, 0f, 8f, ro, 0.5f, olive, bore);
            Bounds(lm, out var llo, out var lhi);
            Icon(o, new[] { "launcher" }, lm, mats, new Vector3(0.7f, 0.5f, 0.9f), (llo + lhi) * 0.5f, (lhi - llo).Length() * 0.5f * 1.05f, sheet);
        }
        finally { LitRenderer.Exposure = exposure; }
    }

    static void Bounds(LitMesh m, out Vector3 lo, out Vector3 hi)
    {
        lo = new(float.MaxValue); hi = new(float.MinValue);
        foreach (var p in m.P) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
    }

    /// <summary>An open tube along z: outer wall, bore wall (facing in) and the two end rings.</summary>
    static void Tube(LitMesh m, Vector2 c, float z0, float z1, float ro, float ri, int outMat, int inMat, int seg = 40)
    {
        void Tri(Vector3 a, Vector3 b, Vector3 d, Vector3 na, Vector3 nb, Vector3 nd, int mat)
        {
            m.P.Add(a); m.P.Add(b); m.P.Add(d); m.N.Add(na); m.N.Add(nb); m.N.Add(nd);
            m.UV.Add(new Vector2(a.X, a.Z)); m.UV.Add(new Vector2(b.X, b.Z)); m.UV.Add(new Vector2(d.X, d.Z));
            m.Material.Add(mat);
        }
        for (int i = 0; i < seg; i++)
        {
            float a0 = i * MathF.Tau / seg, a1 = (i + 1) * MathF.Tau / seg;
            var d0 = new Vector3(MathF.Cos(a0), MathF.Sin(a0), 0f); var d1 = new Vector3(MathF.Cos(a1), MathF.Sin(a1), 0f);
            var cc = new Vector3(c.X, c.Y, 0f);
            Vector3 P(Vector3 d, float r, float z) => cc + d * r + new Vector3(0f, 0f, z);
            // Outer wall (normals out), bore wall (normals in), end rings (normals along z).
            Tri(P(d0, ro, z0), P(d1, ro, z0), P(d1, ro, z1), d0, d1, d1, outMat); Tri(P(d0, ro, z0), P(d1, ro, z1), P(d0, ro, z1), d0, d1, d0, outMat);
            Tri(P(d0, ri, z0), P(d1, ri, z1), P(d1, ri, z0), -d0, -d1, -d1, inMat); Tri(P(d0, ri, z0), P(d0, ri, z1), P(d1, ri, z1), -d0, -d0, -d1, inMat);
            var zf = Vector3.UnitZ; var zb = -Vector3.UnitZ;
            Tri(P(d0, ri, z1), P(d0, ro, z1), P(d1, ro, z1), zf, zf, zf, outMat); Tri(P(d0, ri, z1), P(d1, ro, z1), P(d1, ri, z1), zf, zf, zf, outMat);
            Tri(P(d0, ri, z0), P(d1, ro, z0), P(d0, ro, z0), zb, zb, zb, outMat); Tri(P(d0, ri, z0), P(d1, ri, z0), P(d1, ro, z0), zb, zb, zb, outMat);
        }
    }

    static readonly Dictionary<string, string> Titles = new()
    {
        ["moBattery"] = "Battery", ["moBatteryPair"] = "Battery Pair", ["moBatteryStacked"] = "Battery Stack",
        ["moFcsMechanical"] = "Mech. FCS", ["moFcs"] = "Electronic FCS", ["moFcsDigital"] = "Digital FCS", ["moFcsDigitalB"] = "Digital FCS cab.",
        ["moDriverControls"] = "Driver console", ["moDriverControlsB"] = "Driver panel",
        ["moGyroStabilizer"] = "Gyro stab.", ["moElecVertStabilizer"] = "Elec. vert. stab.", ["moHydVertStabilizer"] = "Hyd. vert. stab.",
        ["moElecHorzStabilizer"] = "Elec. horz. stab.", ["moHydHorzStabilizer"] = "Hyd. horz. stab.", ["moEraKontakt1"] = "Kontakt-1",
        ["moEraKontakt1Wedge"] = "Kontakt-1 wedge", ["moEraKontakt5"] = "Kontakt-5", ["moEraKontakt5Unbolted"] = "K-5 unbolted",
        ["moEraKontakt5Hex"] = "K-5 six-sided", ["moEraBlazer"] = "Blazer", ["moEraBlazerNoBolts"] = "Blazer unbolted", ["moEraCustom"] = "Custom ERA",
        ["moStereoRangefinder"] = "Stereo RF", ["moLaserRangefinder"] = "Laser RF", ["moRadiator"] = "Radiator", ["moRadiatorRect"] = "Radiator rect.",
        ["moRadio"] = "Radio", ["moRadioPair"] = "Radio pair", ["moExtinguisher"] = "Extinguisher", ["moTurbocharger"] = "Turbocharger", ["moIntercooler"] = "Intercooler", ["moAirFilter"] = "Air filter", ["moLaserWarning"] = "Laser warning", ["moApsRadar"] = "APS radar", ["moApsRadarMast"] = "APS radar mast", ["moApsControl"] = "APS control", ["moWedgeFuelTank"] = "Wedge fuel tank", ["moApsLauncher"] = "APS launcher", ["moApsLauncher4"] = "APS launcher 4", ["moApsLauncherTurret"] = "APS turret", ["moLaserWarningBox"] = "Laser warning box", ["moAirFilterPanel"] = "Panel air filter", ["moSmokeLauncher"] = "Smoke launcher",
        ["moAutoloaderT72"] = "AZ carousel", ["moAutoloaderT64"] = "MZ carousel", ["moAutoloaderBustle"] = "Bustle autoloader", ["autocannon"] = "Autocannon", ["magazine"] = "Magazine", ["launcher"] = "Launcher",
    };

    static string[] Smokes()
    {
        var n = new string[11];
        n[0] = "moSmokeLauncher";
        for (int s = 1; s <= 10; s++) n[s] = "moSmokeLauncher" + s;
        return n;
    }

    static M.StereoModel.Mesh Bustle()
    {
        var br = new M.AutoloaderModel.Round { Cal = 0.12f, Proj = 0.36f, Charge = 0.57f };
        var bi = M.BustleModel.Measure(br, new Vector3(1.6f, 0.45f, 1.03f), 0.42f);
        return M.BustleModel.Build(br, bi);
    }

    static byte B(double v) => (byte)Math.Clamp((int)Math.Round(v * 255.0), 0, 255);

    static Image Upscale(Image s, int k)
    {
        var d = new Image(s.W * k, s.H * k);
        for (int y = 0; y < d.H; y++) for (int x = 0; x < d.W; x++) d.Px[y * d.W + x] = s.Px[(y / k) * s.W + x / k];
        return d;
    }
}
