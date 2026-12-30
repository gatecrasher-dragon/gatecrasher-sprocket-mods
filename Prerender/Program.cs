using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace Prerender
{
    internal static partial class Program
    {
        private const int CellW = 820, CellH = 430, Label = 56;
        private static readonly V BgTop = V.Hex("3a3d42"), BgBottom = V.Hex("232528"), Text = V.Hex("e8e8e8"), Sub = V.Hex("a8adb2");

        private static Mesh Build(string name, params Action<Mesh>[] parts)
        {
            var m = new Mesh { Name = name };
            foreach (var p in parts) p(m);
            return m;
        }

        private static Action<Mesh> At(V o, Action<Mesh> part) => m => { var old = m.Origin; m.Origin = old + o; part(m); m.Origin = old; };

        private static void Main(string[] args)
        {
            string outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "out");
            if (args.Length > 1 && args[1] == "two-piece") { ShellLineup.Run(outDir, false, new[] { ("COMB. CASE", "bag:3.4"), ("CASE CHG", "charge:4"), ("APFSDS", "rack-apfsds-twopiece-bag:0.22:4.5"), ("3BM42", "rack-apfsds-twopiece-bag:0.25:4.25"), ("3BM60", "rack-apfsds-twopiece-bag:0.2:5.9"), ("HEAT-FS", "rack-heatfs-twopiece"), ("AP", "shell-ap") }, "TWO-PIECE PIECES", "two-piece.png"); return; }
            if (args.Length > 1 && args[1] == "fixed-rounds") { FixedRounds.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "shell-dims") { ShellLineup.PrintDims(outDir); return; }
            if (args.Length > 1 && args[1].StartsWith("shell-lineup")) { ShellLineup.Run(outDir, args[1].EndsWith("clay")); return; }
            if (args.Length > 1 && args[1].StartsWith("shells")) { Shells(outDir, args[1] == "shells-clay"); return; }
            if (args.Length > 1 && args[1] == "flangecheck") { FlangeCheck.Run(); return; }
            if (args.Length > 1 && args[1] == "racks") { Racks(outDir); return; }
            if (args.Length > 1 && args[1] == "eracheck") { EraCheck(); return; }
            if (args.Length > 2 && args[1] == "cardpack") { Cards.CardPack.Run(outDir, args[2]); return; }
            if (args.Length > 2 && args[1] == "trees") { Trees.TreeGen.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "houses") { Houses.HouseGen.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "rocks") { Rocks.RockGen.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "props") { Props.PropGen.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "kit") { Kit.KitGen.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "roadprops") { Road.RoadProps.Run(outDir, args[2], args.Length > 3 ? args[3] : null); return; }
            if (args.Length > 2 && args[1] == "grounds") { Grounds.GroundPreview.Run(outDir, args.Skip(2).ToList()); return; }
            if (args.Length > 1 && args[1] == "trackbake") { TrackBake.Run(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 2 && args[1] == "wire") { Wire.Run(outDir, args[2], args.Length > 3 ? args[3] : "ground"); return; }
            if (args.Length > 1 && args[1] == "tracks") { TracksPreview.Run(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 1 && args[1] == "fcsmech") { StereoPreview.RunFcsMechanical(outDir); return; }
            if (args.Length > 1 && args[1] == "fcs") { StereoPreview.RunFcs(outDir); return; }
            if (args.Length > 3 && args[1] == "obj") { ObjPreview.Run(outDir, args[2], args.Skip(3)); return; }
            if (args.Length > 5 && args[1] == "objtex") { ObjPreview.RunTextured(outDir, args[2], args[3], args[4], args[5]); return; }
            if (args.Length > 2 && args[1] == "depth") { DepthMap.Run(outDir, args[2]); return; }
            if (args.Length > 2 && args[1] == "linkpart") { LinkPart(outDir, args[2], args.Length > 3 ? float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : -1f); return; }
            if (args.Length > 8 && args[1] == "sdfslice") { var ci = System.Globalization.CultureInfo.InvariantCulture; SdfSlice(args[2], float.Parse(args[3], ci), float.Parse(args[4], ci), float.Parse(args[5], ci), float.Parse(args[6], ci), float.Parse(args[7], ci), float.Parse(args[8], ci)); return; }
            if (args.Length > 1 && args[1] == "turbines") { StereoPreview.RunTurbines(outDir); return; }
            if (args.Length > 1 && args[1] == "pistons") { StereoPreview.RunPistons(outDir); return; }
            if (args.Length > 1 && args[1] == "pistoncheck") { PistonCheck.Run(); return; }
            if (args.Length > 1 && args[1] == "stab") { StereoPreview.RunStabilisers(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 1 && args[1] == "belt") { BeltPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "trackicons") { TrackIcons.Run(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 1 && args[1] == "parts") { PartIcons.Run(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 1 && args[1] == "baked") { BakePreview.Run(outDir, args.Length > 2 ? args[2] : "all"); return; }
            if (args.Length > 1 && args[1] == "battery") { StereoPreview.RunBattery(outDir); return; }
            if (args.Length > 1 && args[1] == "laser") { StereoPreview.RunLaser(outDir); return; }
            if (args.Length > 1 && args[1] == "stereo") { StereoPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "breeches") { Breeches.BreechPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "autocannons") { Breeches.AutocannonPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "autocannons-clay") { Breeches.AutocannonPreview.Clay(outDir); return; }
            if (args.Length > 1 && args[1] == "all-breeches") { Breeches.AutocannonPreview.Together(outDir); return; }
            if (args.Length > 1 && args[1] == "feed") { Breeches.FeedPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "ammobox") { Breeches.AmmoBoxPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "acbelt") { Breeches.AutocannonBeltPreview.Run(outDir); return; }
            if (args.Length > 1 && args[1] == "breech-example") { Breeches.BreechPreview.Example(outDir, args.Length > 2 ? int.Parse(args[2]) : 0); return; }
            string texDir = Path.Combine(outDir, "textures");
            Directory.CreateDirectory(texDir);
            var textures = new List<(string, Mesh)>();

            void Sheet(string file, string title, List<(string Name, string Note, Mesh Mesh)> cells, bool rear = false)
            {
                int cols = 2, rows = (cells.Count + 1) / 2, top = 70;
                var sheet = new Image(cols * CellW, top + rows * (CellH + Label));
                sheet.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
                Font.Draw(sheet, title, 24, 20, 5, Text);
                for (int i = 0; i < cells.Count; i++)
                {
                    int cx = (i % cols) * CellW, cy = top + (i / cols) * (CellH + Label);
                    sheet.Blit(rear ? Renderer.Render(cells[i].Mesh, CellW - 16, CellH - 8, BgTop, BgBottom, 64, 18, 10) : Renderer.Render(cells[i].Mesh, CellW - 16, CellH - 8, BgTop, BgBottom), cx + 8, cy + Label);
                    Font.Draw(sheet, cells[i].Name, cx + 12, cy + 6, 3, Text);
                    Font.Draw(sheet, cells[i].Note, cx + 12, cy + 34, 2, Sub);
                    cells[i].Mesh.PadAtlas(); cells[i].Mesh.UsedAtlas().Save(Path.Combine(texDir, cells[i].Mesh.Name + ".png")); if (cells[i].Mesh.HeightMap != null) { cells[i].Mesh.MapImage("normal").Save(Path.Combine(texDir, cells[i].Mesh.Name + "-normal.png")); cells[i].Mesh.MapImage("mask").Save(Path.Combine(texDir, cells[i].Mesh.Name + "-mask.png")); }
                    textures.Add((cells[i].Name, cells[i].Mesh));
                }
                string path = Path.Combine(outDir, file);
                sheet.Save(path);
                Console.WriteLine($"{path} ({cells.Count} models)");
            }

            Sheet("1-rockets.png", "ROCKETS (UNGUIDED)", new()
            {
                ("RAIL, HE: HVAR-STYLE", "UNDER 127 MM", Build("hvar-rail", Shapes.Hvar, m => Shapes.RocketRail(m, 13.6))),
                ("RAIL, HEAT: RP-3-STYLE", "UNDER 127 MM", Build("rp3-rail", At(new V(0, 0.2, 0), Shapes.Rp3), m => Shapes.RocketRail(m, 12.2))),
                ("TUBE, HE OR HEAT: HYDRA-70-STYLE", "FINS DEPLOYED (IN FLIGHT)", Build("hydra", m => Shapes.Hydra(m))),
                ("TUBE LAUNCHER", "HYDRA-STYLE ROUND INSIDE", Build("rocket-tube", m => Shapes.RocketTube(m, 15.0), At(new V(0.4, 0, 0), m => Shapes.Hydra(m, false)))),
                ("127 MM AND UP: ZUNI-STYLE", "ANY WARHEAD, RAIL OR TUBE", Build("zuni", Shapes.Zuni)),
                ("RAIL LAUNCHER", "RAIL ONLY", Build("rocket-rail", m => Shapes.RocketRail(m, 14.0))),
            });

            Sheet("2-mclos.png", "MCLOS (RAIL ONLY)", new()
            {
                ("MCLOS: MALYUTKA-STYLE", "UNDER 150 MM, WIRE SPOOL AT THE TAIL", Build("malyutka", Shapes.Malyutka)),
                ("MALYUTKA-STYLE RAIL", "RAIL ONLY", Build("malyutka-rail", Shapes.MalyutkaRail, At(new V(0.2, 0, 0), Shapes.Malyutka))),
                ("LARGE MCLOS: TYPE 64 MAT-STYLE", "150 MM AND UP, TWIN WIRE SPOOLS", Build("type64", Shapes.Type64)),
                ("TYPE 64-STYLE RAIL", "RAIL ONLY", Build("type64-rail", Shapes.Type64Rail, At(new V(0.3, 0, 0), Shapes.Type64))),
            });

            Sheet("3-saclos.png", "SACLOS", new()
            {
                ("SACLOS TUBE: KONKURS-STYLE", "UNDER 150 MM, WIRE SPOOL AT THE TAIL", Build("konkurs", Shapes.Konkurs)),
                ("KONKURS-STYLE CONTAINER", "WITH GUIDANCE UNIT", Build("konkurs-tube", Shapes.KonkursTube)),
                ("SACLOS TUBE: TOW-STYLE", "150 TO 170 MM, TWIN WIRE SPOOLS", Build("tow", Shapes.Tow)),
                ("TOW-STYLE TUBE", "WITH GUIDANCE UNIT", Build("tow-tube", Shapes.TowTube)),
                ("LARGE SACLOS RACK: IT-1-STYLE", "170 MM AND UP", Build("it1", Shapes.ItOne)),
                ("IT-1-STYLE BEAM", "WITH GUIDANCE UNIT", Build("it1-beam", Shapes.ItOneBeam, At(new V(0.2, 0, 0), Shapes.ItOne))),
            });

            Sheet("4-beam-tv.png", "BEAM-RIDING AND TV", new()
            {
                ("BEAM-RIDING TUBE: KORNET-STYLE", "ANY CALIBRE, REAR SENSOR WINDOW", Build("kornet", Shapes.Kornet)),
                ("KORNET-STYLE CONTAINER", "WITH GUIDANCE UNIT", Build("kornet-tube", Shapes.KornetTube)),
                ("TV, SMALL: COMPACT TV MISSILE", "UNDER 200 MM", Build("compact-tv", Shapes.CompactTv)),
                ("TV, LARGE: MAVERICK-STYLE", "200 MM AND UP, ON RAIL", Build("maverick-rail", At(new V(0.2, 0, 0), Shapes.Maverick), m => Shapes.GuidedRail(m, 7.0))),
            });

            // Rear views of the tails that carry the spool and the beam sensor.
            Sheet("7-folded.png", "FOLDED FOR TUBE STOWAGE", new()
            {
                ("ZUNI-STYLE, FOLDED", "FINS FORWARD ALONG THE MOTOR", Build("zuni-folded", m => Shapes.Zuni(m, true))),
                ("KONKURS-STYLE, FOLDED", "WRAPPED FINS, CANARDS FLAT", Build("konkurs-folded", m => Shapes.Konkurs(m, true))),
                ("TOW-STYLE, FOLDED", "WINGS FLAT, PROBE IN", Build("tow-folded", m => Shapes.Tow(m, true))),
                ("KORNET-STYLE, FOLDED", "WRAPPED FINS, CANARDS FLAT", Build("kornet-folded", m => Shapes.Kornet(m, true))),
            });

            Sheet("5-tails.png", "TAIL DETAIL (REAR VIEWS)", new()
            {
                ("MALYUTKA-STYLE TAIL", "WIRE SPOOL", Build("malyutka-tail", Shapes.Malyutka)),
                ("TOW-STYLE TAIL", "TWIN WIRE SPOOLS", Build("tow-tail", Shapes.Tow)),
                ("KONKURS-STYLE TAIL", "WIRE SPOOL", Build("konkurs-tail", Shapes.Konkurs)),
                ("KORNET-STYLE TAIL", "REAR SENSOR WINDOW", Build("kornet-tail", Shapes.Kornet)),
            }, rear: true);

            // Texture sheet: a few model atlases side by side.
            var pick = new[] { "hvar-rail", "malyutka", "tow", "kornet" };
            int tw = 1024, y = 70;
            var parts = new List<Image>();
            foreach (var (_, mesh) in textures) if (Array.IndexOf(pick, mesh.Name) >= 0) parts.Add(Half(mesh.UsedAtlas()));
            int total = 70;
            foreach (var p in parts) total += p.H + 50;
            var sheetT = new Image(tw, total);
            sheetT.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
            Font.Draw(sheetT, "TEXTURES (ATLAS PER MODEL)", 24, 20, 5, Text);
            for (int i = 0; i < parts.Count; i++)
            {
                Font.Draw(sheetT, pick[i], 12, y + 10, 3, Sub);
                sheetT.Blit(parts[i], 0, y + 40);
                y += parts[i].H + 50;
            }
            sheetT.Save(Path.Combine(outDir, "6-textures.png"));
            Console.WriteLine("textures written to " + texDir);
        }

        /// <summary>
        /// Review sheets for the cannon ammunition: textured (paint kept as layers: base slots, detail,
        /// stencils), or plain clay for shape review. Each model's layers are also written to layers\.
        /// </summary>
        /// <summary>
        /// Rack check: every ammo type in every rack type, straight / necked case, case / bag charge, through the
        /// same chooser and builder the mod uses. Prints each choice; renders the two-piece rounds put together.
        /// </summary>
        /// <summary>Builds every ERA variant in every state at a few sizes and bakes each once: catches a state that throws.</summary>
        private static void EraCheck()
        {
            var S = new[] { ModuleOverhaul.Models.EraState.Intact, ModuleOverhaul.Models.EraState.CoverGone, ModuleOverhaul.Models.EraState.Torn,
                            ModuleOverhaul.Models.EraState.Peeled, ModuleOverhaul.Models.EraState.Corners, ModuleOverhaul.Models.EraState.LooseCover };
            var cases = new List<(string, Func<ModuleOverhaul.Models.EraState, ModuleOverhaul.Models.StereoModel.Mesh>)>();
            foreach (int p in new[] { 1, 2 }) cases.Add(($"K1 {p}", s => ModuleOverhaul.Models.EraKit.Kontakt1(p, s)));
            foreach (var (L, W) in new[] { (0.20f, 0.10f), (0.30f, 0.16f), (0.60f, 0.30f) })
            {
                foreach (bool b in new[] { true, false }) cases.Add(($"K5 {(b ? "bolted" : "unbolted")} {L}x{W}", s => ModuleOverhaul.Models.EraKit.Kontakt5(L, W, b, s)));
                cases.Add(($"K5 hex {L}x{W}", s => ModuleOverhaul.Models.EraKit.Kontakt5Hex(L, W, s)));
            }
            foreach (var (L, W) in new[] { (0.10f, 0.10f), (0.20f, 0.20f), (0.50f, 0.50f), (0.50f, 0.10f) })
                foreach (bool b in new[] { true, false }) cases.Add(($"Blazer {(b ? "bolts" : "none")} {L}x{W}", s => ModuleOverhaul.Models.EraKit.Blazer(L, W, b, s)));
            int bad = 0;
            foreach (var (name, f) in cases)
                foreach (var s in S)
                    try
                    {
                        var m = f(s);
                        var maps = ModuleOverhaul.Models.Bake.Run(m, ModuleOverhaul.Models.Bake.Era, 256);
                        if (m.T.Count == 0 || maps.UV.Length != m.P.Count) { bad++; Console.WriteLine($"{name} {s}: {m.T.Count / 3} tris, uv {maps.UV.Length} vs {m.P.Count}"); }
                    }
                    catch (Exception e) { bad++; Console.WriteLine($"{name} {s}: {e.GetType().Name} {e.Message}"); }
            foreach (var (L, W) in new[] { (0.20f, 0.10f), (0.30f, 0.16f), (0.60f, 0.30f) })
                foreach (var (n, m) in new[] { ("K5", ModuleOverhaul.Models.EraKit.Kontakt5(L, W, true, S[5])), ("K5 hex", ModuleOverhaul.Models.EraKit.Kontakt5Hex(L, W, S[5])), ("Blazer", ModuleOverhaul.Models.EraKit.Blazer(L, W, true, S[5])) })
                {
                    float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
                    foreach (var p in m.P) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); z0 = Math.Min(z0, p.Z); z1 = Math.Max(z1, p.Z); }
                    Console.WriteLine($"{n} tile {L:0.00} x {W:0.00}: thrown cover {x1 - x0:0.000} x {z1 - z0:0.000} m");
                }
            Console.WriteLine($"ERA check: {cases.Count * S.Length - bad} ok, {bad} bad.");
        }

        private static void Racks(string outDir)
        {
            Directory.CreateDirectory(outDir);
            string[] ammo = { "shell-ap", "shell-aphe", "shell-apc", "shell-apche", "shell-apcbc", "shell-apcbche", "shell-he", "shell-heat", "shell-heatfs", "shell-apcr", "apds", "apfsds" };
            const double caseCal = 6.25;
            int bad = 0, n = 0;
            var seen = new HashSet<string>();
            foreach (var a in ammo)
                foreach (RackKeys.Rack r in Enum.GetValues(typeof(RackKeys.Rack)))
                    foreach (bool necked in new[] { false, true })
                        foreach (bool bag in new[] { false, true })
                        {
                            string pk = RackKeys.Projectile(a, r, necked, bag, 0.22, 4.5);
                            string ck = RackKeys.Casing(r, necked, bag, caseCal);
                            string ok(string k)
                            {
                                if (k == null) return "-";
                                if (!seen.Add(k)) return k;
                                var m = new Mesh { Name = k };
                                bool built = RackKeys.Build(k, m) && m.Tris.Count > 0;
                                if (!built) bad++;
                                return built ? k : k + " (NOT BUILT)";
                            }
                            n++;
                            Console.WriteLine($"{a,-14} {r,-10} {(necked ? "necked" : "straight"),-8} {(bag ? "bag" : "case"),-4} -> projectile {ok(pk)}, casing {ok(ck)}");
                        }
            Console.WriteLine($"{n} combinations, {seen.Count} models, {bad} failed.");

            var cells = new List<(string, string, Mesh)>();
            Mesh Pair(string name, string charge, string proj) => Build(name, m => RackKeys.Build(charge, m), At(new V(caseCal + 0.3, 0, 0), m => RackKeys.Build(proj, m)));
            cells.Add(("TWO-PIECE AP", "CASE CHARGE + PROJECTILE", Pair("2p-ap", RackKeys.Casing(RackKeys.Rack.Charge, false, false, caseCal), RackKeys.Projectile("shell-ap", RackKeys.Rack.Projectile, false, false, 0, 0))));
            cells.Add(("TWO-PIECE AP, BAG", "BAG CHARGE + PROJECTILE", Pair("2p-ap-bag", RackKeys.Casing(RackKeys.Rack.Charge, false, true, caseCal), RackKeys.Projectile("shell-ap", RackKeys.Rack.Projectile, false, true, 0, 0))));
            cells.Add(("TWO-PIECE APFSDS", "CASE CHARGE + CASED ROD", Pair("2p-apfsds", RackKeys.Casing(RackKeys.Rack.Charge, false, false, caseCal), RackKeys.Projectile("apfsds", RackKeys.Rack.Projectile, false, false, 0.22, 4.5))));
            cells.Add(("TWO-PIECE APFSDS, BAG", "BAG CHARGE + BAGGED ROD", Pair("2p-apfsds-bag", RackKeys.Casing(RackKeys.Rack.Charge, false, true, caseCal), RackKeys.Projectile("apfsds", RackKeys.Rack.Projectile, false, true, 0.22, 4.5))));
            cells.Add(("TWO-PIECE, NECKED CASE", "NECKED CASE + ROD AND SABOT", Pair("2p-necked", RackKeys.Casing(RackKeys.Rack.Charge, true, true, caseCal), RackKeys.Projectile("apfsds", RackKeys.Rack.Projectile, true, true, 0.22, 4.5))));
            cells.Add(("TWO-PIECE HEAT-FS, BAG", "BAG CHARGE + PROJECTILE", Pair("2p-heatfs-bag", RackKeys.Casing(RackKeys.Rack.Charge, false, true, caseCal), RackKeys.Projectile("shell-heatfs", RackKeys.Rack.Projectile, false, true, 0, 0))));
            int cols = 2, rows = (cells.Count + 1) / 2, top = 70;
            var sheet = new Image(cols * CellW, top + rows * (CellH + Label));
            sheet.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
            Font.Draw(sheet, "RACK CHECK: TWO-PIECE ROUNDS", 24, 20, 5, Text);
            for (int i = 0; i < cells.Count; i++)
            {
                int cx = (i % cols) * CellW, cy = top + (i / cols) * (CellH + Label);
                sheet.Blit(Renderer.Render(cells[i].Item3, CellW - 16, CellH - 8, BgTop, BgBottom), cx + 8, cy + Label);
                Font.Draw(sheet, cells[i].Item1, cx + 12, cy + 6, 3, Text);
                Font.Draw(sheet, cells[i].Item2, cx + 12, cy + 34, 2, Sub);
            }
            string path = Path.Combine(outDir, "r1-two-piece.png");
            sheet.Save(path);
            Console.WriteLine(path);
        }

        private static void Shells(string outDir, bool clay)
        {
            Mesh.Clay = clay;
            Mesh.Layered = false; // approved: every model paints straight into one stacked texture
            string tag = clay ? "SHAPE REVIEW" : "TEXTURED";
            string pre = clay ? "s" : "t";
            Directory.CreateDirectory(outDir);
            string texDir = Path.Combine(outDir, "textures");
            if (!clay) Directory.CreateDirectory(texDir);
            void Sheet(string file, string title, List<(string Name, string Note, Mesh Mesh)> cells, bool rear = false)
            {
                int cols = 2, rows = (cells.Count + 1) / 2, top = 70;
                var sheet = new Image(cols * CellW, top + rows * (CellH + Label));
                sheet.Fill(V.Hex("1b1c1e"), V.Hex("1b1c1e"));
                Font.Draw(sheet, $"{title} ({tag})", 24, 20, 5, Text);
                for (int i = 0; i < cells.Count; i++)
                {
                    int cx = (i % cols) * CellW, cy = top + (i / cols) * (CellH + Label);
                    bool side = cells[i].Name.EndsWith(" SIDE"); // straight side view, nose left, +y up
                    var img = rear ? Renderer.Render(cells[i].Mesh, CellW - 16, CellH - 8, BgTop, BgBottom, 64, 18, 10)
                            : side ? Renderer.Render(cells[i].Mesh, CellW - 16, CellH - 8, BgTop, BgBottom, 0, 0, 0)
                            : Renderer.Render(cells[i].Mesh, CellW - 16, CellH - 8, BgTop, BgBottom);
                    sheet.Blit(img, cx + 8, cy + Label);
                    Font.Draw(sheet, cells[i].Name, cx + 12, cy + 6, 3, Text);
                    Font.Draw(sheet, cells[i].Note, cx + 12, cy + 34, 2, Sub);
                    if (!clay && !rear && !side) { cells[i].Mesh.PadAtlas(); cells[i].Mesh.UsedAtlas().Save(Path.Combine(texDir, cells[i].Mesh.Name + ".png")); } if (!clay && !rear && !side && cells[i].Mesh.HeightMap != null) { cells[i].Mesh.MapImage("normal").Save(Path.Combine(texDir, cells[i].Mesh.Name + "-normal.png")); cells[i].Mesh.MapImage("mask").Save(Path.Combine(texDir, cells[i].Mesh.Name + "-mask.png")); }
                }
                string path = Path.Combine(outDir, pre + file);
                sheet.Save(path);
                Console.WriteLine($"{path} ({cells.Count} models)");
            }

            Sheet("1-ap-family.png", "FULL-CALIBRE AP FAMILY", new()
            {
                ("AP", "AP BODY, DRIVING BAND", Build("ap", ShellShapes.Ap)),
                ("APHE", "FILLER STRIPE, BASE FUZE", Build("aphe", ShellShapes.Aphe)),
                ("APC", "STEEL CAP", Build("apc", ShellShapes.Apc)),
                ("APC-HE", "STEEL CAP, FILLER STRIPE", Build("apc-he", ShellShapes.ApcHe)),
                ("APCBC", "STEEL CAP, WINDSCREEN", Build("apcbc", ShellShapes.Apcbc)),
                ("APCBC-HE", "WINDSCREEN, FILLER STRIPE", Build("apcbc-he", ShellShapes.ApcbcHe)),
            });
            Sheet("2-he-heat.png", "HE, HEAT AND APCR", new()
            {
                ("HE", "OLIVE, RED STRIPE, NOSE FUZE", Build("he", ShellShapes.He)),
                ("APCR", "FADED BLUE BODY, STEEL CONE", Build("apcr", ShellShapes.Apcr)),
                ("HEAT", "TEAL, LIGHT STRIPE", Build("heat", ShellShapes.Heat)),
                ("HEAT-FS", "TEAL, DULL GOLD FIN STRUCTURE", Build("heat-fs", ShellShapes.HeatFs)),
            });
            Sheet("5-sabot.png", "SABOT ROUNDS", new()
            {
                ("APDS", "FADED BLUE POT", Build("apds", ShellShapes.Apds)),
                ("APDS (FLIGHT)", "GREY CORE", Build("apds-flight", ShellShapes.ApdsFlight)),
                ("APFSDS", "GREY ROD, FADED BLUE SABOT AND FINS", Build("apfsds", m => ShellShapes.Apfsds(m))),
                ("APFSDS, THIN LONG ROD", "0.18 CAL X 7 CAL", Build("apfsds-long", m => ShellShapes.Apfsds(m, 0.18, 7.0))),
                ("APFSDS, THICK SHORT ROD", "0.32 CAL X 3 CAL", Build("apfsds-short", m => ShellShapes.Apfsds(m, 0.32, 3.0))),
                ("APFSDS (FLIGHT)", "GREY ROD, FADED BLUE FINS", Build("apfsds-flight", m => ShellShapes.ApfsdsFlight(m))),
                ("APFSDS TWO-PIECE", "STRAIGHT-CASE CHARGE LOOK", Build("apfsds-2p-case", m => ShellShapes.ApfsdsTwoPiece(m, false))),
                ("APFSDS TWO-PIECE", "BAG CHARGE LOOK", Build("apfsds-2p-bag", m => ShellShapes.ApfsdsTwoPiece(m, true))),
            });
            Sheet("6-fixed-apfsds.png", "FIXED APFSDS IN A NECKED CASE", new()
            {
                ("FIXED APFSDS", "BRASS CASE, SABOT AT THE MOUTH", Build("fixed-apfsds", m => ShellShapes.Fixed(m, x => ShellShapes.Apfsds(x), 5.0, ShellShapes.ApfsdsSeat(ShellShapes.RodDiaDefault, ShellShapes.RodLenDefault)))),
                ("FIXED APFSDS, LONG ROD", "0.18 CAL X 7 CAL", Build("fixed-apfsds-long", m => ShellShapes.Fixed(m, x => ShellShapes.Apfsds(x, 0.18, 7.0), 5.0, ShellShapes.ApfsdsSeat(0.18, 7.0)))),
                ("FIXED HEAT-FS", "BRASS CASE, CHARGE BODY AT THE MOUTH", Build("fixed-heatfs", m => ShellShapes.Fixed(m, ShellShapes.HeatFs, 5.0, ShellShapes.HeatFsSeat))),
                ("NECKED CASE SIDE", "RIMLESS BASE, EXTRACTOR GROOVE", Build("case-necked-side", m => ShellShapes.Case(m, 5.0, true))),
                ("FIXED APCBC", "BRASS CASE", Build("fixed-apcbc", m => ShellShapes.Fixed(m, ShellShapes.Apcbc))),
            });
            Sheet("3-cases.png", "CASES AND CHARGES", new()
            {
                ("CARTRIDGE CASE", "BRASS, PRIMER", Build("case", m => ShellShapes.Case(m))),
                ("CASE CHARGE", "BRASS, FELT WAD", Build("case-charge", m => ShellShapes.CaseCharge(m))),
                ("BAG CHARGE", "CLOTH, IGNITER PAD", Build("bag-charge", m => ShellShapes.BagCharge(m))),
            });
            Sheet("9-replay-pieces.png", "PENETRATION REPLAY PIECES", new()
            {
                ("FRAGMENT A", "ARMOUR STEEL CHUNK", Build("fragment-0", m => ShellShapes.Fragment(m, 0))),
                ("FRAGMENT B", "ARMOUR STEEL CHUNK", Build("fragment-1", m => ShellShapes.Fragment(m, 1))),
                ("FRAGMENT C", "ARMOUR STEEL CHUNK", Build("fragment-2", m => ShellShapes.Fragment(m, 2))),
                ("FRAGMENT D", "ARMOUR STEEL CHUNK", Build("fragment-3", m => ShellShapes.Fragment(m, 3))),
                ("APHE SLUG", "THE NOSE AFTER THE FILLER BURSTS", Build("aphe-slug", ShellShapes.ApheSlug)),
                ("APFSDS (BENT)", "TIP GONE, BENT, FIN ROOTS", Build("apfsds-bent", m => ShellShapes.ApfsdsBent(m))),
                ("APFSDS (BENT) SIDE", "ENDS LEVEL ON THE AXIS, NOSE TURNED UP", Build("apfsds-bent-side", m => ShellShapes.ApfsdsBent(m))),
            });
            Sheet("4-bases.png", "BASES (REAR VIEWS)", new()
            {
                ("HEAT", "BASE FUZE PLUG", Build("heat-base", ShellShapes.Heat)),
                ("HEAT-FS", "FINS AND TRACER", Build("heat-fs-base", ShellShapes.HeatFs)),
                ("APDS", "POT AND TRACER", Build("apds-base", ShellShapes.Apds)),
                ("APFSDS (FLIGHT)", "FINS AND TRACER", Build("apfsds-flight-base", m => ShellShapes.ApfsdsFlight(m))),
            }, rear: true);

        }
        private static Image Half(Image a)
        {
            var r = new Image(a.W / 2, a.H / 2);
            for (int y = 0; y < r.H; y++)
                for (int x = 0; x < r.W; x++)
                    r.Px[y * r.W + x] = (a.Px[2 * y * a.W + 2 * x] + a.Px[2 * y * a.W + 2 * x + 1] + a.Px[(2 * y + 1) * a.W + 2 * x] + a.Px[(2 * y + 1) * a.W + 2 * x + 1]) * 0.25;
            return r;
        }
    }
}
