using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;
using Gear = TrackExpansion.Models.RunningGearKit;

namespace Prerender;

/// <summary>
/// Lit previews of Track Expansion running gear, laid out like the user's reference sheets (TrackExpansion\design\
/// style-guide.md, "Preview sheets"). Run: dotnet run -c Release -- [out folder] tracks [model]
/// Every model passes <see cref="Gear.Check"/> before it is drawn.
/// </summary>
internal static class TracksPreview
{
    static readonly V BgTop = V.Hex("2a2d35"), BgBottom = V.Hex("23262d");

    // Sub numbers used by every running-gear model: 0 painted metal, 1 rubber, 2 bare steel.
    static LitMaterial[] Materials(float r, float g, float b) => new[]
    {
        LitMaterial.Flat("paint", r, g, b, 0f, 0.45f),
        LitMaterial.Flat("rubber", 0.03f, 0.03f, 0.032f, 0f, 0.28f),
        LitMaterial.Flat("bare steel", 0.56f, 0.56f, 0.57f, 0.65f, 0.6f),
    };

    static readonly LitMaterial[] Grey = Materials(0.30f, 0.30f, 0.30f);  // unpainted look of the reference sheets
    static readonly LitMaterial[] Sand = Materials(0.62f, 0.55f, 0.38f);  // a paint job, as the fourth view

    sealed record Model(string Name, Func<Gear.Mesh> Build, Gear.Spec Spec);

    static readonly Model[] Models =
    {
        new("kit-test", CalibrationWheel, new Gear.Spec { Name = "kit test wheel", Diameter = 0.70f, Width = 0.20f, Symmetry = 10 }),
        new("m26-roadwheel", TrackExpansion.Models.M26.RoadWheel, TrackExpansion.Models.M26.RoadWheelSpec),
        new("m26-sprocket", TrackExpansion.Models.M26.Sprocket, TrackExpansion.Models.M26.SprocketSpec),
        new("t72-roadwheel", TrackExpansion.Models.T72.RoadWheel, TrackExpansion.Models.T72.RoadWheelSpec),
        new("t55-sprocket", TrackExpansion.Models.T55.Sprocket, TrackExpansion.Models.T55.SprocketSpec),
        new("t55-idler", TrackExpansion.Models.T55Idler.Idler, TrackExpansion.Models.T55Idler.Spec),
        new("type90-sprocket", TrackExpansion.Models.Type90.Sprocket, TrackExpansion.Models.Type90.Spec),
        new("leopard2-sprocket", TrackExpansion.Models.Leopard2.Sprocket, TrackExpansion.Models.Leopard2.Spec),
        new("t72-sprocket", TrackExpansion.Models.T72.Sprocket, TrackExpansion.Models.T72.SprocketSpec),
        new("t64-roadwheel", TrackExpansion.Models.T64.CastRoadWheel, TrackExpansion.Models.T64.CastRoadWheelSpec),
        new("t64-sprocket", TrackExpansion.Models.T64.CastSprocket, TrackExpansion.Models.T64.CastSprocketSpec),
        new("bradley-roadwheel", TrackExpansion.Models.Bradley.RoadWheel, TrackExpansion.Models.Bradley.RoadWheelSpec),
        new("bradley-idler", TrackExpansion.Models.Bradley.Idler, TrackExpansion.Models.Bradley.IdlerSpec),
        new("bradley-sprocket", TrackExpansion.Models.Bradley.Sprocket, TrackExpansion.Models.Bradley.SprocketSpec),
        new("vanilla-6hole", TrackExpansion.Models.Vanilla.SixHoleWheel, TrackExpansion.Models.Vanilla.SixHoleSpec),
        new("vanilla-airtyre", TrackExpansion.Models.Vanilla.AirTyreWheel, TrackExpansion.Models.Vanilla.AirTyreSpec),
        new("vanilla-celere", TrackExpansion.Models.Vanilla.CelereWheel, TrackExpansion.Models.Vanilla.CelereSpec),
        new("vanilla-chihe", TrackExpansion.Models.Vanilla.ChiHeWheel, TrackExpansion.Models.Vanilla.ChiHeSpec),
        new("vanilla-covenanter", TrackExpansion.Models.Vanilla.CovenanterWheel, TrackExpansion.Models.Vanilla.CovenanterSpec),
        new("vanilla-italianpostwar", TrackExpansion.Models.Vanilla.ItalianPostWarWheel, TrackExpansion.Models.Vanilla.ItalianPostWarSpec),
        new("vanilla-panther", TrackExpansion.Models.Vanilla.PantherWheel, TrackExpansion.Models.Vanilla.PantherSpec),
        new("vanilla-spoked", TrackExpansion.Models.Vanilla.SpokedWheel, TrackExpansion.Models.Vanilla.SpokedSpec),
        new("vanilla-ninespoke", TrackExpansion.Models.Vanilla.NineSpokeWheel, TrackExpansion.Models.Vanilla.NineSpokeSpec),
        new("vanilla-t34", TrackExpansion.Models.Vanilla.T34Wheel, TrackExpansion.Models.Vanilla.T34Spec),
        new("t34-steel", TrackExpansion.Models.Vanilla.T34SteelWheel, TrackExpansion.Models.Vanilla.T34SteelSpec),
        new("vanilla-t55", TrackExpansion.Models.Vanilla.T55Wheel, TrackExpansion.Models.Vanilla.T55Spec),
        new("vanilla-vvss", TrackExpansion.Models.Vanilla.VvssWheel, TrackExpansion.Models.Vanilla.VvssSpec),
        new("vanilla-wheel1", TrackExpansion.Models.Vanilla.Wheel1, TrackExpansion.Models.Vanilla.Wheel1Spec),
        new("vanilla-wheel2", TrackExpansion.Models.Vanilla.Wheel2, TrackExpansion.Models.Vanilla.Wheel2Spec),
        new("vanilla-wheel3", TrackExpansion.Models.Vanilla.Wheel3, TrackExpansion.Models.Vanilla.Wheel3Spec),
        new("vanilla-comet", TrackExpansion.Models.Vanilla.Comet, TrackExpansion.Models.Vanilla.CometSpec),
        new("vanilla-m4sprocket", TrackExpansion.Models.Vanilla.M4Sprocket, TrackExpansion.Models.Vanilla.M4SprocketSpec),
        new("vanilla-tigeri", TrackExpansion.Models.Vanilla.TigerI, TrackExpansion.Models.Vanilla.TigerISpec),
        new("tiger2-sprocket", TrackExpansion.Models.Vanilla.TigerII, TrackExpansion.Models.Vanilla.TigerIISpec),
        new("vanilla-valentine", TrackExpansion.Models.Vanilla.Valentine, TrackExpansion.Models.Vanilla.ValentineSpec),
        new("vanilla-smoothdrive", TrackExpansion.Models.Vanilla.SmoothDrive, TrackExpansion.Models.Vanilla.SmoothDriveSpec),
        new("vanilla-strvm42", TrackExpansion.Models.Vanilla.StrvM42, TrackExpansion.Models.Vanilla.StrvSpec),
    };

    public static void Run(string outDir, string which)
    {
        string o = Path.Combine(outDir, "tracks");
        Directory.CreateDirectory(o);
        RunLinks(o, which);
        if (which is "rubber") { RubberSheet(o); return; }
        foreach (var m in Models)
        {
            if (which != "all" && which != m.Name) continue;
            var mesh = m.Build();
            var fail = Gear.Check(mesh, m.Spec);
            if (fail.Count > 0)
            {
                Console.WriteLine($"{m.Spec.Name}: FAILS the style checks, not drawn:");
                foreach (var f in fail) Console.WriteLine("  - " + f);
                continue;
            }
            Console.WriteLine($"{m.Spec.Name}: passes (round, {m.Spec.Symmetry}-fold, {m.Spec.Diameter * 1000:0} x {m.Spec.Width * 1000:0} mm), {mesh.Triangles:N0} triangles");
            Sheet(Path.Combine(o, m.Name + ".png"), m.Spec.Name, mesh, MathF.Sqrt(m.Spec.Diameter * m.Spec.Diameter + m.Spec.Width * m.Spec.Width) * 0.5f); // fits wide parts too
        }
    }

    sealed record Link(string Name, string Title, Func<Gear.Mesh> Build, float Width, float Pitch, Func<Gear.Mesh> Alt = null);

    static readonly Link[] Links =
    {
        new("m26-t80e1", "T80E1 track link", TrackExpansion.Models.M26.TrackLink, TrackExpansion.Models.M26.LinkWidth, TrackExpansion.Models.M26.LinkPitch),
        new("t64-link", "T-64 track link", TrackExpansion.Models.T64.TrackLink, TrackExpansion.Models.T64.LinkWidth, TrackExpansion.Models.T64.LinkPitch),
        new("2s3-link", "2S3 track link", TrackExpansion.Models.S2S3.TrackLink, TrackExpansion.Models.S2S3.LinkWidth, TrackExpansion.Models.S2S3.LinkPitch),
        new("t72-link", "T-72 track link", TrackExpansion.Models.T72.TrackLink, TrackExpansion.Models.T72.LinkWidth, TrackExpansion.Models.T72.LinkPitch),
        new("bmp-link", "BMP-1 track link", TrackExpansion.Models.Bmp.TrackLink, TrackExpansion.Models.Bmp.LinkWidth, TrackExpansion.Models.Bmp.LinkPitch),
        new("t157i-link", "T157I track link", TrackExpansion.Models.T157.TrackLink, TrackExpansion.Models.T157.LinkWidth, TrackExpansion.Models.T157.LinkPitch),
        new("t161-link", "T161 track link", TrackExpansion.Models.T161.TrackLink, TrackExpansion.Models.T161.LinkWidth, TrackExpansion.Models.T161.LinkPitch),
        new("vanilla-amx13", "AMX-13 track link", TrackExpansion.Models.Vanilla.Amx13Link, TrackExpansion.Models.Vanilla.Amx13Width, TrackExpansion.Models.Vanilla.Amx13Pitch),
        new("vanilla-b1", "B1 track link", TrackExpansion.Models.Vanilla.B1Link, TrackExpansion.Models.Vanilla.B1Width, TrackExpansion.Models.Vanilla.B1Pitch),
        new("vanilla-bigcat", "Panther track link", TrackExpansion.Models.Vanilla.BigCatLink, TrackExpansion.Models.Vanilla.BigCatWidth, TrackExpansion.Models.Vanilla.BigCatPitch),
        new("vanilla-centred", "Valentine track link", TrackExpansion.Models.Vanilla.CentredLink, TrackExpansion.Models.Vanilla.CentredWidth, TrackExpansion.Models.Vanilla.CentredPitch),
        new("vanilla-markiv", "Mark IV track link", TrackExpansion.Models.Vanilla.MarkIVLink, TrackExpansion.Models.Vanilla.MarkIVWidth, TrackExpansion.Models.Vanilla.MarkIVPitch),
        new("vanilla-reinforced", "Reinforced track link", TrackExpansion.Models.Vanilla.ReinforcedLink, TrackExpansion.Models.Vanilla.ReinforcedWidth, TrackExpansion.Models.Vanilla.ReinforcedPitch),
        new("vanilla-sherman", "Sherman track link", TrackExpansion.Models.Vanilla.ShermanLink, TrackExpansion.Models.Vanilla.ShermanWidth, TrackExpansion.Models.Vanilla.ShermanPitch),
        new("sherman-t51", "Sherman T51 track link", TrackExpansion.Models.Vanilla.ShermanSmoothLink, TrackExpansion.Models.Vanilla.ShermanWidth, TrackExpansion.Models.Vanilla.ShermanPitch),
        new("vanilla-soviet", "Soviet track link", TrackExpansion.Models.Vanilla.SovietLink, TrackExpansion.Models.Vanilla.SovietWidth, TrackExpansion.Models.Vanilla.SovietPitch, TrackExpansion.Models.Vanilla.SovietPlainLink),
        new("vanilla-soviet-plain", "Soviet track link, plain", TrackExpansion.Models.Vanilla.SovietPlainLink, TrackExpansion.Models.Vanilla.SovietWidth, TrackExpansion.Models.Vanilla.SovietPitch),
        new("vanilla-t66", "T66 track link", TrackExpansion.Models.Vanilla.T66Link, TrackExpansion.Models.Vanilla.T66Width, TrackExpansion.Models.Vanilla.T66Pitch),
        new("vanilla-triplepad", "Triple-pad track link", TrackExpansion.Models.Vanilla.TriplePadLink, TrackExpansion.Models.Vanilla.TriplePadWidth, TrackExpansion.Models.Vanilla.TriplePadPitch),
        new("vanilla-bthorn", "BT track link, horn", TrackExpansion.Models.Vanilla.BtHornLink, TrackExpansion.Models.Vanilla.BtWidth, TrackExpansion.Models.Vanilla.BtPitch),
        new("vanilla-btblank", "BT track link, plain", TrackExpansion.Models.Vanilla.BtBlankLink, TrackExpansion.Models.Vanilla.BtWidth, TrackExpansion.Models.Vanilla.BtPitch),
    };

    static void RunLinks(string o, string which)
    {
        foreach (var l in Links)
        {
            if (which != "all" && which != l.Name) continue;
            var m = l.Build();
            var fail = Gear.CheckLink(m, l.Width);
            if (fail.Count > 0)
            {
                Console.WriteLine($"{l.Title}: FAILS the style checks, not drawn:");
                foreach (var f in fail) Console.WriteLine("  - " + f);
                continue;
            }
            Console.WriteLine($"{l.Title}: passes (mirror-symmetric, {l.Width * 1000:0} mm wide, pitch {l.Pitch * 1000:0.0} mm), {m.Triangles:N0} triangles");
            { float y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue; foreach (var p in m.P) { y0 = MathF.Min(y0, p.Y); y1 = MathF.Max(y1, p.Y); z0 = MathF.Min(z0, p.Z); z1 = MathF.Max(z1, p.Z); } Console.WriteLine($"  bounds y {y0 * 1000:0.0} to {y1 * 1000:0.0} mm, z {z0 * 1000:0.0} to {z1 * 1000:0.0} mm"); }
            var run = new Gear.Mesh();
            var alt = l.Alt?.Invoke();   // an alternating pair: every other link the other mesh, as the game lays them
            for (int i = 0; i < 5; i++) run.Append(alt != null && i % 2 == 1 ? alt : m, Matrix4x4.CreateTranslation(0f, 0f, (2 - i) * l.Pitch));
            var one = Lit(m); var five = Lit(run);
            float fit = l.Width * 0.62f;
            Image R(LitMesh x, Vector3 dir, LitMaterial[] mats, float f) => LitRenderer.Render(x, mats, new LitView(dir), 600, 600, BgTop, BgBottom, f);
            var cells = new List<(string, string, Image)>
            {
                ("three quarters", $"{m.Triangles:N0} triangles", R(one, new Vector3(0.8f, -0.9f, 1f), Grey, fit)),
                ("inner face", "wheel side", R(one, new Vector3(0.02f, -1f, 0.05f), Grey, fit)),
                ("ground face", "", R(one, new Vector3(0.02f, 1f, 0.05f), Grey, fit)),
                ("side", "game frame: origin mid-pins on the running face", R(one, new Vector3(1f, 0.02f, 0.02f), Grey, MathF.Max(0.24f, l.Pitch * 0.75f))),
                ("run of five", "inner face", R(five, new Vector3(0.7f, -1f, 0.6f), Grey, fit * 1.2f)),
                ("run of five", "ground face", R(five, new Vector3(0.7f, 1f, 0.6f), Grey, fit * 1.2f)),
            };
            string path = Path.Combine(o, l.Name + ".png");
            LitRenderer.Sheet(path, l.Title + " - model (flat colours; maps come from the bake)", cells, 6);
            Console.WriteLine("written to " + path);
        }
    }

    /// <summary>The shared rubber finish (TrackExpansion Rubber.cs) on the M26 road wheel.</summary>
    static void RubberSheet(string o)
    {
        const int N = 512;
        var (col, surf) = TrackExpansion.Models.Rubber.Tile(N);
        var rubber = new LitMaterial
        {
            Name = "rubber", W = N, H = N,
            Colour = Array.ConvertAll(col, c => new Vector4(LitRenderer.Linear(c.X), LitRenderer.Linear(c.Y), LitRenderer.Linear(c.Z), 1f)),
            Surface = surf, UScale = 1f / TrackExpansion.Models.Rubber.TileMetres, VScale = 1f / TrackExpansion.Models.Rubber.TileMetres,
        };
        LitMaterial[] Mats(LitMaterial[] b) => new[] { b[0], rubber, b[2] };
        var wheel = Lit(TrackExpansion.Models.M26.RoadWheel());
        Image R(LitMesh m, Vector3 dir, LitMaterial[] mats, float fit) => LitRenderer.Render(m, mats, new LitView(dir), 600, 600, BgTop, BgBottom, fit);
        var c = TrackExpansion.Models.Rubber.Colour;
        var cells = new List<(string, string, Image)>
        {
            ("road wheel", $"rubber #{(int)(c.X * 255):X2}{(int)(c.Y * 255):X2}{(int)(c.Z * 255):X2}", R(wheel, new Vector3(0.8f, 0.35f, 1f), Mats(Sand), 0.38f)),
            ("tyre close-up", "grain and hairline cracks", LitRenderer.Render(wheel, Mats(Sand), new LitView(new Vector3(0.3f, 0.5f, 1f), 1f, new Vector3(-0.02f, 0.22f, 0.22f)), 600, 600, BgTop, BgBottom, 0.10f)),
            ("unpainted", "rubber against bare grey", R(wheel, new Vector3(1f, 0.25f, 0.6f), Mats(Grey), 0.38f)),
        };
        string path = Path.Combine(o, "rubber.png");
        LitRenderer.Sheet(path, "Track Expansion rubber - one finish for every part", cells, 3);
        Console.WriteLine("written to " + path);
    }

    static LitMesh Lit(Gear.Mesh m)
    {
        var o = new LitMesh();
        o.P.AddRange(m.P); o.N.AddRange(m.N); o.UV.AddRange(m.UV); o.Material.AddRange(m.Sub);
        return o;
    }

    /// <summary>The half of a model on z >= 0: every revolved surface has a seam at angles 0 and 180 degrees, so
    /// whole triangles split cleanly and the cut shows the profile (the wheel's depth).</summary>
    static LitMesh Half(Gear.Mesh m)
    {
        var o = new LitMesh();
        for (int t = 0; t < m.T.Count; t += 3)
        {
            int a = m.T[t], b = m.T[t + 1], c = m.T[t + 2];
            if ((m.P[a].Z + m.P[b].Z + m.P[c].Z) / 3f < 0f) continue;
            foreach (int i in new[] { a, b, c }) { o.P.Add(m.P[i]); o.N.Add(m.N[i]); o.UV.Add(m.UV[i]); }
            o.Material.Add(m.Sub[t / 3]);
        }
        return o;
    }

    static void Sheet(string path, string title, Gear.Mesh m, float radius)
    {
        var mesh = Lit(m);
        float fit = radius * 1.15f;
        Image R(Vector3 dir, LitMaterial[] mats) => LitRenderer.Render(mesh, mats, new LitView(dir), 600, 600, BgTop, BgBottom, fit);
        var cells = new List<(string, string, Image)>
        {
            ("three quarters", $"{m.Triangles:N0} triangles", R(new Vector3(0.8f, 0.35f, 1f), Grey)),
            ("face", "", R(new Vector3(1f, 0.02f, 0.02f), Grey)),
            ("edge", "", R(new Vector3(0.02f, 0.05f, 1f), Grey)),
            ("painted", "paint job applied", R(new Vector3(1f, 0.35f, 0.75f), Sand)),
            ("section", "cut through the axle; outer face to the right", LitRenderer.Render(Half(m), Grey, new LitView(new Vector3(0.12f, 0.08f, -1f)), 600, 600, BgTop, BgBottom, fit)),
            ("hub close-up", "", LitRenderer.Render(mesh, Grey, new LitView(new Vector3(0.8f, 0.45f, 1f)), 600, 600, BgTop, BgBottom, radius * 0.5f)),
        };
        LitRenderer.Sheet(path, title + " - model (flat colours; maps come from the bake)", cells, 6);
        Console.WriteLine("written to " + path);
    }

    /// <summary>
    /// Calibration only, not a mod asset: a plain rubber-tyred disc wheel with a hub, ten hub bolts and a cap,
    /// to prove the kit, the checks and the sheet layout.
    /// </summary>
    static Gear.Mesh CalibrationWheel()
    {
        var m = new Gear.Mesh();
        const int Seg = 120; // multiple of the 10 bolts (96 is not)
        const float H = 0.10f, R = 0.35f, Rim = 0.265f, Tyre = 0.27f;
        m.Current = 1; // tyre: up the inner side, across the tread with chamfered shoulders, down the outer side
        Gear.Lathe(m, new List<Vector2> { new(-H, Tyre), new(-H, R - 0.015f), new(-H + 0.006f, R), new(H - 0.006f, R), new(H, R - 0.015f), new(H, Tyre) }, Seg);
        m.Current = 0; // rim, disc and hub, from the tyre's outer side round to the axis on the outer face
        Gear.Lathe(m, new List<Vector2>
        {
            new(H, Tyre), new(H, Rim), new(0.02f, Rim),   // outer rim edge, the rim's bore
            new(0.02f, 0.10f), new(0.06f, 0.10f),          // disc face, the hub boss side
            new(0.06f, 0.055f), new(0.07f, 0.05f), new(0.085f, 0.03f), new(0.09f, 0f), // hub face, domed cap
        }, Seg);
        Gear.Lathe(m, new List<Vector2>
        {
            new(-0.06f, 0f), new(-0.06f, 0.10f), new(-0.02f, 0.10f), // inner hub face, boss side
            new(-0.02f, Rim), new(-H, Rim), new(-H, Tyre),            // inner disc face, rim bore
        }, Seg);
        m.Current = 2;
        Gear.BoltCircle(m, 10, 0.08f, 0.06f, across: 0.019f, headH: 0.011f, washerR: 0.0145f, washerH: 0.003f);
        return m;
    }
}
