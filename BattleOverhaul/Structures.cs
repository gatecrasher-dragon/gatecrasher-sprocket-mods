using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Places the asset folder's models on a generated map, by kind:
    ///   Buildings (House, Barn, Shed...): villages of 2-6 along a road, set back past the ditch, facing it, each on a
    ///     levelled pad (MapGen pads), in open minibiomes, away from spawns and other villages.
    ///   Props (any other kind: Crate, Barrel, Cart...): 0-2 beside each building.
    ///   Fences (Fence, Wall, Hedge): a run along the village's stretch of road, outside the ditch.
    ///   Rocks (Rock, Stone, Boulder): scattered, more in bare minibiomes (DryHeath, Tundra), sunk a little.
    /// Planned before the heightmap is written (pads), instantiated after it, before the navmesh is built (their colliders
    /// go into it). Trees and grass keep clear of every placement.
    /// </summary>
    internal static class Structures
    {
        /// <summary>Origin: the model's own origin goes on the ground (posts and trenches reach below it), Sink in metres; else
        /// its bounds sit on the ground, Sink a share of its height. HasY: that ground height, measured before trench cuts.</summary>
        private struct Placement { public FolderAsset A, Wreck; public bool Soft, Origin, HasY; public float X, Z, Yaw, Scale, Sink, GroundY; public float Pitch; public string Role; }

        private static readonly List<Placement> plan = new();
        private static readonly Dictionary<long, List<(float x, float z, float r)>> clear = new();
        private const float Bucket = 32f;
        public static readonly List<(float x, float z, string role)> Placed = new();
        /// <summary>Buildings placed, as rotated rectangles on the ground (minimap): centre, half size, yaw in degrees.</summary>
        public static readonly List<(Vector2 c, Vector2 half, float yaw)> Footprints = new();
        /// <summary>Centres of the farmsteads, depots, trench lines and villages planned (debug cameras).</summary>
        public static readonly List<(Vector2 c, string what)> Sites = new();
        public static string Report = "";
        /// <summary>Kinds placed on their own (wrecks, end posts, field stacks): never scattered as village props.</summary>
        private static readonly string[] Placed2 = { "FenceBroken", "FencePost", "Haystack", "HaystackFlat",
            "LinkFence", "LinkFenceBroken", "LinkFencePost", "Watchtower", "Barrier", "Crates", "CratesBroken", "Sandbags", "SandbagsFlat", "SandbagWall", "SandbagWallFlat",
            "Trench", "TrenchEnd", "StoneWall", "StoneWallBroken", "Shrine", "BalesFlat", "WoodpileFlat", "Lamp", "LampBroken", "Sign", "SignBroken", "WaterTower" };

        public static void Reset() { plan.Clear(); clear.Clear(); Placed.Clear(); Footprints.Clear(); Sites.Clear(); Report = ""; HouseDamage.Reset(); }

        private static long Key(int bx, int bz) => ((long)bx << 32) ^ (uint)bz;

        private static void AddClear(float x, float z, float r)
        {
            int bx0 = (int)Math.Floor((x - r) / Bucket), bx1 = (int)Math.Floor((x + r) / Bucket);
            int bz0 = (int)Math.Floor((z - r) / Bucket), bz1 = (int)Math.Floor((z + r) / Bucket);
            for (int bz = bz0; bz <= bz1; bz++)
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    long k = Key(bx, bz);
                    if (!clear.TryGetValue(k, out var l)) clear[k] = l = new List<(float, float, float)>();
                    l.Add((x, z, r));
                }
        }

        /// <summary>True where a placed model stands (trees and grass keep off; pad = extra margin).</summary>
        public static bool Blocks(float x, float z, float pad = 0f)
        {
            if (Ways.Current != null && Ways.Current.Near(x, z, pad)) return true;
            if (clear.Count == 0) return false;
            if (!clear.TryGetValue(Key((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket)), out var l)) return false;
            foreach (var (cx, cz, r) in l) { float dx = x - cx, dz = z - cz, rr = r + pad; if (dx * dx + dz * dz < rr * rr) return true; }
            return false;
        }

        // ---------------------------------------------------------------- plan

        public static void Plan(MapGen gen, (float x0, float z0, float x1, float z1) a, List<(float x, float z)> spawns, string biome, int seed)
        {
            Reset();
            var assets = AssetFolder.For(biome);
            var buildings = assets.FindAll(x => AssetFolder.Is(x.Kind, AssetFolder.BuildingKinds));
            // Villages are houses; barns, stables, huts and warehouses go to farmsteads and depots below.
            var villageHouses = assets.FindAll(x => string.Equals(x.Kind, "House", StringComparison.OrdinalIgnoreCase));
            if (villageHouses.Count == 0) villageHouses = buildings;
            var fences = assets.FindAll(x => AssetFolder.Is(x.Kind, AssetFolder.FenceKinds));
            // Fence bays come with their wreck (Fence_01 + FenceBroken_01) and the post that closes a run (FencePost_01).
            FolderAsset Named(string n) => assets.Find(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            FolderAsset Partner(FolderAsset bay, string what) { int u = bay.Name.LastIndexOf('_'); return u < 0 ? null : Named(bay.Name.Substring(0, u) + what + bay.Name.Substring(u)); }
            var rail = fences.Find(x => x.Name.EndsWith("_01")) ?? (fences.Count > 0 ? fences[0] : null);
            var picket = fences.Find(x => x.Name.EndsWith("_02")) ?? rail;
            var hay = assets.Find(x => string.Equals(x.Kind, "Haystack", StringComparison.OrdinalIgnoreCase));
            var hayFlat = hay != null ? Partner(hay, "Flat") : null;
            var rocks = assets.FindAll(x => AssetFolder.Is(x.Kind, AssetFolder.RockKinds));
            var props = assets.FindAll(x => !AssetFolder.Is(x.Kind, AssetFolder.BuildingKinds) && !AssetFolder.Is(x.Kind, AssetFolder.FenceKinds) && !AssetFolder.Is(x.Kind, AssetFolder.RockKinds) && !AssetFolder.Is(x.Kind, RoadProps.Kinds) && !AssetFolder.Is(x.Kind, Placed2)); // road props go along the roads (RoadProps); the rest are placed below
            if (assets.Count == 0) { Report = AssetFolder.LastReport; return; }
            var rng = new System.Random(seed * 977 + 31);
            float km2 = (a.x1 - a.x0) * (a.z1 - a.z0) / 1e6f;
            int villages = 0, houses = 0, propN = 0, fenceN = 0, rockN = 0, hayN = 0, farms = 0, depots = 0, trenches = 0, dressN = 0;

            bool NearSpawn(float x, float z, float d)
            {
                foreach (var s in spawns) { float dx = s.x - x, dz = s.z - z; if (dx * dx + dz * dz < d * d) return true; }
                return false;
            }
            bool Inside(float x, float z, float m) => x > a.x0 + m && x < a.x1 - m && z > a.z0 + m && z < a.z1 - m;

            // The Meadow kit by name (null on maps whose folder lacks it).
            FolderAsset Kit(string n) => Named("Meadow" + n);
            // Model +z along d; a building's front (its -z face, doors) toward d.
            float YawTo(Vector2 d) => Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
            float FrontTo(Vector2 d) => YawTo(-d);
            bool Away(Vector2 p, List<Vector2> others, float d) { foreach (var o in others) if ((o - p).sqrMagnitude < d * d) return true; return false; }
            // Ground within tol metres over a disc of radius r (centre and 8 round it); avg its mean.
            bool Level(Vector2 c, float r, float tol, out float avg)
            {
                float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
                for (int q = 0; q < 9; q++)
                {
                    float an = q * Mathf.PI / 4f, rr = q == 8 ? 0f : r;
                    float hh = gen.Height(c.x + Mathf.Cos(an) * rr, c.y + Mathf.Sin(an) * rr);
                    lo = Math.Min(lo, hh); hi = Math.Max(hi, hh); sum += hh;
                }
                avg = sum / 9f; return hi - lo <= tol;
            }
            // One kit piece: origin on the ground (posts reach below), soft ones with their wreck partner.
            void Put(FolderAsset pa, Vector2 at, float yaw, string role, bool soft, string wreckWord, float clearR, bool origin = true)
            {
                if (pa == null) return;
                var w = soft && wreckWord != null ? Partner(pa, wreckWord) : null;
                plan.Add(new Placement { A = pa, Wreck = w, Soft = soft && w != null, Origin = origin, X = at.x, Z = at.y, Yaw = yaw, Scale = 1f, Role = role });
                AddClear(at.x, at.y, clearR >= 0f ? clearR : pa.Radius + 1f);
            }

            // Villages along roads.
            var roads = gen.Roads;
            var centres = new List<Vector2>();
            if (buildings.Count > 0 && roads != null && roads.Lines.Count > 0)
            {
                int want = Math.Clamp((int)Math.Round(km2 * 1.2f), 1, 10);
                for (int tries = 0; tries < want * 25 && villages < want; tries++)
                {
                    int li = rng.Next(roads.Lines.Count);
                    var line = roads.Lines[li];
                    if (line.Length < 40) continue;
                    int ci = 15 + rng.Next(line.Length - 30);
                    var c = line[ci];
                    if (!Inside(c.x, c.y, 80f) || NearSpawn(c.x, c.y, 220f)) continue;
                    var mb = Regions.At(c.x, c.y);
                    if (mb.Forest(gen.Forest(c.x, c.y)) * mb.Max > 0.35f) continue; // not in thick forest
                    bool far = true;
                    foreach (var o in centres) if ((o - c).sqrMagnitude < 260f * 260f) far = false;
                    if (!far) continue;
                    int n = 2 + rng.Next(5), made = 0;
                    int along = (int)(26f / Roads.Step);
                    int first = int.MaxValue, last = int.MinValue;
                    for (int k = 0; k < n * 3 && made < n; k++)
                    {
                        int idx = ci + ((k % 2 == 0) ? 1 : -1) * (k / 2) * along / 2 + rng.Next(-2, 3);
                        if (idx < 2 || idx >= line.Length - 2) continue;
                        var p = line[idx];
                        var dir = (line[idx + 1] - line[idx - 1]).normalized;
                        var side = new Vector2(dir.y, -dir.x) * (rng.Next(2) == 0 ? 1f : -1f);
                        var b = villageHouses[rng.Next(villageHouses.Count)];
                        float set = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 3f + b.Size.z * 0.5f + (float)rng.NextDouble() * 6f;
                        var at = p + side * set;
                        if (!Inside(at.x, at.y, 40f) || NearSpawn(at.x, at.y, 90f) || Blocks(at.x, at.y, b.Radius + 3f)) continue;
                        if (roads.Query(at.x, at.y, b.Radius + Roads.HalfWidth + 3f, out float rd, out _) && rd < b.Radius * 0.75f + Roads.HalfWidth + 3f) continue;
                        // Gentle ground only: corner heights within 3 m.
                        float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
                        for (int q = 0; q < 5; q++)
                        {
                            float ox = q == 0 ? 0 : (q % 2 == 0 ? 1 : -1) * b.Radius, oz = q == 0 ? 0 : (q < 3 ? 1 : -1) * b.Radius;
                            float hh = gen.Height(at.x + ox, at.y + oz);
                            lo = Math.Min(lo, hh); hi = Math.Max(hi, hh); sum += hh;
                        }
                        if (hi - lo > 3f) continue;
                        // Faces the road: model +Z towards it.
                        float yaw = Mathf.Atan2(-side.x, -side.y) * Mathf.Rad2Deg;
                        gen.AddPad(at.x, at.y, b.Radius + 1.5f, sum / 5f);
                        plan.Add(new Placement { A = b, X = at.x, Z = at.y, Yaw = yaw, Scale = 1f, Role = "building" });
                        AddClear(at.x, at.y, b.Radius + 2f);
                        made++; houses++;
                        first = Math.Min(first, idx); last = Math.Max(last, idx);
                        // Props beside it.
                        int pn = props.Count > 0 ? rng.Next(3) : 0;
                        for (int q = 0; q < pn; q++)
                        {
                            var pa = props[rng.Next(props.Count)];
                            float ang = (float)(rng.NextDouble() * Math.PI * 2), dist = b.Radius + 2f + pa.Radius + (float)rng.NextDouble() * 5f;
                            float px = at.x + (float)Math.Cos(ang) * dist, pz = at.y + (float)Math.Sin(ang) * dist;
                            if (Blocks(px, pz, pa.Radius) || (roads.Query(px, pz, Roads.HalfWidth + 4f, out _, out _))) continue;
                            var paFlat = Partner(pa, "Flat");
                            plan.Add(new Placement { A = pa, Wreck = paFlat, Soft = paFlat != null, X = px, Z = pz, Yaw = (float)rng.NextDouble() * 360f, Scale = 1f, Role = "prop" });
                            AddClear(px, pz, pa.Radius + 0.5f);
                            propN++;
                        }
                    }
                    if (made == 0) continue;
                    centres.Add(c); Sites.Add((c, "village"));
                    villages++;

                    // Post-and-rail along the village stretch, one side, outside the ditch.
                    float sideSign = rng.Next(2) == 0 ? 1f : -1f;
                    if (rail != null)
                    {
                        float off = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 1.2f;
                        int i0 = Math.Max(1, first - (int)(30f / Roads.Step)), i1 = Math.Min(line.Length - 2, last + (int)(30f / Roads.Step));
                        var pts = new List<Vector2>();
                        for (int i = i0; i <= i1; i++)
                        {
                            var dirn = (line[i + 1] - line[i - 1]).normalized;
                            pts.Add(line[i] + new Vector2(dirn.y, -dirn.x) * sideSign * off);
                        }
                        fenceN += Run(pts, rail, false);
                    }

                    // Place-name boards facing the traffic coming in at both ends, concrete lamps along the other side,
                    // a finger post in the middle, now and then a wayside shrine at the edge of the village.
                    float edge = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 0.9f;
                    int ia = Math.Max(2, first - (int)(40f / Roads.Step)), ib = Math.Min(line.Length - 3, last + (int)(40f / Roads.Step));
                    foreach (var (ix, inward) in new[] { (ia, 1f), (ib, -1f) })
                    {
                        var dd = (line[ix + 1] - line[ix - 1]).normalized * inward;
                        var at = line[ix] + new Vector2(dd.y, -dd.x) * edge; // a driver's right
                        if (Inside(at.x, at.y, 20f) && !Blocks(at.x, at.y, 0.8f)) { Put(Kit("Sign_01"), at, YawTo(dd), "sign", true, "Broken", 0.8f); dressN++; }
                    }
                    var lampA = Kit("Lamp_01");
                    if (lampA != null)
                        for (int i = Math.Max(2, first - 2); i <= Math.Min(line.Length - 3, last + 2); i += Math.Max(1, (int)(32f / Roads.Step)))
                        {
                            var dirn = (line[i + 1] - line[i - 1]).normalized;
                            var sv = new Vector2(dirn.y, -dirn.x) * -sideSign;
                            var at = line[i] + sv * edge;
                            if (!Inside(at.x, at.y, 20f) || Blocks(at.x, at.y, 1f)) continue;
                            Put(lampA, at, YawTo(sv), "lamp", true, "Broken", 0.6f); dressN++; // the arm (-z) reaches over the road
                        }
                    {
                        var dirn = (line[ci + 1] - line[ci - 1]).normalized; var sv = new Vector2(dirn.y, -dirn.x) * sideSign;
                        var at = line[ci] + sv * (edge + 0.6f);
                        if (!Blocks(at.x, at.y, 1.2f)) { Put(Kit("Sign_02"), at, YawTo(-sv), "sign", true, "Broken", 1.2f); dressN++; }
                    }
                    if (rng.NextDouble() < 0.6)
                    {
                        int ix = rng.Next(2) == 0 ? ia : ib;
                        var dirn = (line[ix + 1] - line[ix - 1]).normalized; var sv = new Vector2(dirn.y, -dirn.x) * -sideSign;
                        var at = line[ix] + sv * (edge + 2.5f);
                        if (!Blocks(at.x, at.y, 1.5f)) { Put(Kit("Shrine_01"), at, YawTo(sv), "shrine", false, null, 1f); dressN++; }
                    }
                }
            }

            // Farmsteads: the Hessian three-sided yard off a road. House gable-on to the street on one side, stable on the
            // other, the Fachwerk barn closing the back; a stone wall with a gateway across the front, a well in the yard,
            // firewood behind the house, bales by the barn, now and then a water tower behind.
            var farmCentres = new List<Vector2>();
            var barnA = Kit("Barn_01"); var stableA = Kit("Stable_01");
            if (barnA != null && roads != null && roads.Lines.Count > 0)
            {
                int want = Math.Clamp((int)Math.Round(km2 * 0.7f), 1, 6);
                for (int tries = 0; tries < want * 40 && farms < want; tries++)
                {
                    var line = roads.Lines[rng.Next(roads.Lines.Count)];
                    if (line.Length < 30) continue;
                    int ci = 10 + rng.Next(line.Length - 20);
                    var T = (line[ci + 1] - line[ci - 1]).normalized; var R = new Vector2(T.y, -T.x) * (rng.Next(2) == 0 ? 1f : -1f);
                    var C = line[ci] + R * (Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 14f);
                    if (!Inside(C.x, C.y, 70f) || NearSpawn(C.x, C.y, 200f) || Blocks(C.x, C.y, 22f) || Away(C, centres, 200f) || Away(C, farmCentres, 300f)) continue;
                    var mb = Regions.At(C.x, C.y);
                    if (mb.Forest(gen.Forest(C.x, C.y)) * mb.Max > 0.35f) continue;
                    if (roads.Query(C.x, C.y, 30f, out float rd, out _) && rd < Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 13f) continue;
                    if (!Level(C, 20f, 3.5f, out float avg)) continue;
                    gen.AddPad(C.x, C.y, 20f, avg);
                    Vector2 L(float t, float r) => C + T * t + R * r;
                    Put(barnA, L(0f, 12f), FrontTo(-R), "building", false, null, -1f, false);
                    var hs = villageHouses[rng.Next(villageHouses.Count)];
                    Put(hs, L(-11.5f, -1f), FrontTo(T), "building", false, null, -1f, false);
                    if (stableA != null) Put(stableA, L(11f, -1.5f), FrontTo(-T), "building", false, null, -1f, false);
                    var wall = Kit("StoneWall_01");
                    if (wall != null) fenceN += Run(new List<Vector2> { L(-8f, -9.5f), L(-2f, -9.5f) }, wall, true) + Run(new List<Vector2> { L(2f, -9.5f), L(8f, -9.5f) }, wall, true);
                    Put(Kit("Well_01"), L(-3f, 2f), YawTo(T), "prop", false, null, 1.2f);
                    Put(Kit("Woodpile_01"), L(-17.2f, -1f), YawTo(R), "prop", true, "Flat", 1.4f);
                    Put(Kit("Bales_01"), L(5.5f, 5.5f), YawTo(T), "prop", true, "Flat", 1.2f);
                    if (rng.NextDouble() < 0.35) Put(Kit("WaterTower_01"), L(14f, 15f), (float)rng.NextDouble() * 360f, "tower", false, null, 3.2f);
                    AddClear(C.x, C.y, 19f);
                    farmCentres.Add(C); farms++; Sites.Add((C, "farm"));
                }
            }

            // Depot: a fenced Bundeswehr compound off a road. Chain link on concrete posts round it, a gateway with
            // concrete blocks and a sandbagged post, a watchtower in the far corner, two warehouses at the back, barracks
            // huts down the sides, ammunition stacked by the sheds, lamps over the yard, tank crossing signs on the road.
            var linkA = Kit("LinkFence_01"); var whA = Kit("Warehouse_01"); var hutA = Kit("Hut_01");
            if (linkA != null && whA != null && roads != null && roads.Lines.Count > 0)
            {
                int want = km2 > 6f ? 2 : 1;
                const float HT = 42f, HR = 32f;
                for (int tries = 0; tries < want * 80 && depots < want; tries++)
                {
                    var line = roads.Lines[rng.Next(roads.Lines.Count)];
                    if (line.Length < 60) continue;
                    int ci = 25 + rng.Next(line.Length - 50);
                    var T = (line[ci + 1] - line[ci - 1]).normalized; var R = new Vector2(T.y, -T.x) * (rng.Next(2) == 0 ? 1f : -1f);
                    float r0 = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 6f;
                    var C = line[ci] + R * (r0 + HR);
                    if (!Inside(C.x, C.y, 110f) || NearSpawn(C.x, C.y, 280f) || Blocks(C.x, C.y, 50f) || Away(C, centres, 220f) || Away(C, farmCentres, 180f)) continue;
                    var mb = Regions.At(C.x, C.y);
                    if (mb.Forest(gen.Forest(C.x, C.y)) * mb.Max > 0.3f) continue;
                    if (roads.Query(C.x, C.y, 70f, out float rd, out _) && rd < r0 + HR - 2f) continue;
                    if (!Level(C, 48f, 5f, out float avg)) continue;
                    gen.AddPad(C.x, C.y, 53f, avg);
                    Vector2 L(float t, float r) => C + T * t + R * r;
                    // Perimeter, walked so the inside is on the left: the outriggers (+x) lean out.
                    var path = new List<Vector2> { L(5f, -HR), L(HT, -HR), L(HT, HR), L(-HT, HR), L(-HT, -HR), L(-5f, -HR) };
                    float area = 0f; for (int i = 0; i + 1 < path.Count; i++) area += path[i].x * path[i + 1].y - path[i + 1].x * path[i].y;
                    if (area < 0f) path.Reverse();
                    fenceN += Run(path, linkA, true);
                    Put(Kit("Watchtower_01"), L(HT - 4f, HR - 4f), FrontTo(-R), "tower", false, null, 2.5f);
                    Put(whA, L(-17f, HR - 9f), FrontTo(-R), "building", false, null, -1f, false);
                    Put(whA, L(17f, HR - 9f), FrontTo(-R), "building", false, null, -1f, false);
                    if (hutA != null) { Put(hutA, L(-HT + 7f, -2f), FrontTo(T), "building", false, null, -1f, false); Put(hutA, L(HT - 7f, -4f), FrontTo(-T), "building", false, null, -1f, false); }
                    foreach (var (t, r) in new[] { (-25f, 9f), (-10f, 10f), (9f, 9.5f), (24f, 10.5f) })
                    {
                        var crates = Kit(rng.Next(2) == 0 ? "Crates_01" : "Crates_02");
                        Put(crates, L(t, r), YawTo(T) + (float)rng.NextDouble() * 20f - 10f, "prop", true, "Broken", 1.4f);
                    }
                    foreach (var (t, r) in new[] { (-12f, -14f), (12f, -14f), (0f, 4f), (-24f, -2f), (24f, -2f) }) Put(Kit("Lamp_01"), L(t, r), (float)rng.NextDouble() * 360f, "lamp", true, "Broken", 0.6f);
                    Put(Kit("Barrier_01"), L(-6.5f, -HR - 3.5f), YawTo(T) + 20f, "barrier", false, null, 1f);
                    Put(Kit("Barrier_01"), L(6.5f, -HR - 3.5f), YawTo(T) - 20f, "barrier", false, null, 1f);
                    Put(Kit("Sandbags_01"), L(-10f, -HR + 5f), YawTo(-R), "defence", true, "Flat", 2.3f);
                    float sideOff = Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 0.9f;
                    foreach (int sgn in new[] { -1, 1 })
                    {
                        int ix = ci + sgn * (int)(70f / Roads.Step);
                        if (ix < 2 || ix > line.Length - 3) continue;
                        var dd = (line[ix + 1] - line[ix - 1]).normalized * -sgn; // toward the gate
                        var at = line[ix] + new Vector2(dd.y, -dd.x) * sideOff;
                        if (!Blocks(at.x, at.y, 0.8f)) Put(Kit("Sign_03"), at, YawTo(dd), "sign", true, "Broken", 0.8f);
                    }
                    centres.Add(C); Sites.Add((C, "depot"));
                    depots++;
                }
            }

            // Field works: zigzag fire trenches dug into open ground away from the roads, the parapet toward the far side
            // of the map from the nearest spawn, a sandbagged gun position off each end.
            var trenchA = Kit("Trench_01");
            if (trenchA != null)
            {
                var endA = Kit("TrenchEnd_01") ?? trenchA; var endB = Kit("TrenchEnd_02") ?? trenchA; var gun = Kit("Sandbags_01");
                int want = Math.Clamp((int)Math.Round(km2 * 0.5f), 1, 5);
                for (int tries = 0; tries < want * 60 && trenches < want; tries++)
                {
                    float x = a.x0 + (float)rng.NextDouble() * (a.x1 - a.x0), z = a.z0 + (float)rng.NextDouble() * (a.z1 - a.z0);
                    if (!Inside(x, z, 90f) || NearSpawn(x, z, 150f) || Blocks(x, z, 30f)) continue;
                    var mb = Regions.At(x, z);
                    if (mb.Forest(gen.Forest(x, z)) * mb.Max > 0.3f) continue;
                    int segs = 6 + rng.Next(6);
                    float head = (float)(rng.NextDouble() * Math.PI * 2);
                    var pts = new List<Vector2> { new Vector2(x, z) };
                    for (int s = 0; s < segs; s++)
                    {
                        float h = head + ((s / 2) % 2 == 0 ? 0.45f : -0.45f);
                        pts.Add(pts[^1] + new Vector2(Mathf.Sin(h), Mathf.Cos(h)) * 4f);
                    }
                    bool ok = true;
                    var hs = new float[pts.Count];
                    for (int i = 0; i < pts.Count && ok; i++)
                    {
                        var q = pts[i];
                        hs[i] = gen.Height(q.x, q.y);
                        if (!Inside(q.x, q.y, 60f) || Blocks(q.x, q.y, 4f) || (roads != null && roads.Query(q.x, q.y, Roads.HalfWidth + 14f, out _, out _))) ok = false;
                        if (i > 0 && Math.Abs(hs[i] - hs[i - 1]) > 1.2f) ok = false;
                    }
                    if (!ok) continue;
                    // Parapet (+x, the right of the run) away from the nearest spawn.
                    var mid = pts[pts.Count / 2]; Vector2 home = mid; float best = float.MaxValue;
                    foreach (var sp in spawns) { float d = (new Vector2(sp.x, sp.z) - mid).sqrMagnitude; if (d < best) { best = d; home = new Vector2(sp.x, sp.z); } }
                    var d0 = (pts[^1] - pts[0]).normalized;
                    if (Vector2.Dot(new Vector2(d0.y, -d0.x), home - mid) > 0f) { pts.Reverse(); Array.Reverse(hs); }
                    for (int i = 0; i < segs; i++)
                    {
                        var p0 = pts[i]; var p1 = pts[i + 1]; var dir = (p1 - p0).normalized;
                        float pitch = Mathf.Clamp(-Mathf.Atan2(hs[i + 1] - hs[i], 4f) * Mathf.Rad2Deg, -15f, 15f);
                        var asset = i == 0 ? endA : i == segs - 1 ? endB : trenchA;
                        plan.Add(new Placement { A = asset, X = p0.x, Z = p0.y, Yaw = YawTo(dir), Pitch = pitch, Scale = 1f, Origin = true, HasY = true, GroundY = hs[i], Sink = 0.02f, Role = "trench" });
                        gen.AddCut(p0.x, p0.y, p1.x, p1.y, i == 0, i == segs - 1);
                        var m = (p0 + p1) * 0.5f; AddClear(m.x, m.y, 3.2f);
                    }
                    if (gun != null)
                        foreach (var (p, dir) in new[] { (pts[0], (pts[0] - pts[1]).normalized), (pts[^1], (pts[^1] - pts[^2]).normalized) })
                        {
                            var right = new Vector2(dir.y, -dir.x);
                            if (Vector2.Dot(right, home - mid) > 0f) right = -right;
                            var at = p + dir * 5f + right * 3f;
                            if (Blocks(at.x, at.y, 2.5f)) continue;
                            Put(gun, at, YawTo(right), "defence", true, "Flat", 2.4f);
                        }
                    trenches++; Sites.Add((mid, "trench"));
                }
            }

            // Garden fences: pickets across the front of some houses, a gap for the gate in front of the door.
            if (picket != null)
                foreach (var h in new List<Placement>(plan))
                {
                    if (h.Role != "building" || rng.NextDouble() > 0.6) continue;
                    float yr = h.Yaw * Mathf.Deg2Rad;
                    var fwd = new Vector2(Mathf.Sin(yr), Mathf.Cos(yr)); var right = new Vector2(fwd.y, -fwd.x);
                    float half = h.A.Size.x * 0.5f + 1.5f, depth = h.A.Size.z * 0.5f + 2.5f;
                    var c = new Vector2(h.X, h.Z) + fwd * depth;
                    var leftRun = new List<Vector2> { c - right * half, c - right * 1.1f };
                    var rightRun = new List<Vector2> { c + right * 1.1f, c + right * half };
                    // Round the corners back along the sides, half the house deep.
                    leftRun.Insert(0, c - right * half - fwd * depth);
                    rightRun.Add(c + right * half - fwd * depth);
                    fenceN += Run(leftRun, picket, true) + Run(rightRun, picket, true);
                }

            // Haystacks: a few to a stubble or ley field, well inside it.
            if (hay != null && Regions.Current != null)
            {
                int want = Math.Max(1, (int)(km2 * 5f)), fields = 0;
                for (int tries = 0; tries < want * 60 && fields < want; tries++)
                {
                    float x = a.x0 + (float)rng.NextDouble() * (a.x1 - a.x0), z = a.z0 + (float)rng.NextDouble() * (a.z1 - a.z0);
                    var mb = Regions.At(x, z);
                    var kind = Farmland.At(gen, x, z, mb, out float inside, out _);
                    if ((kind != Farmland.Kind.Stubble && kind != Farmland.Kind.Ley) || inside < 9f) continue;
                    if (!Inside(x, z, 30f) || NearSpawn(x, z, 60f) || Blocks(x, z, 6f)) continue;
                    if (roads != null && roads.Query(x, z, Roads.HalfWidth + 12f, out _, out _)) continue;
                    fields++;
                    int n = 1 + rng.Next(3);
                    float ang = (float)(rng.NextDouble() * Math.PI * 2);
                    for (int q = 0; q < n; q++)
                    {
                        float hx = x + Mathf.Cos(ang) * q * 7f, hz = z + Mathf.Sin(ang) * q * 7f;
                        if (Farmland.At(gen, hx, hz, Regions.At(hx, hz), out float inn, out _) != kind || inn < 5f || Blocks(hx, hz, 2.5f)) continue;
                        plan.Add(new Placement { A = hay, Wreck = hayFlat, Soft = true, X = hx, Z = hz, Yaw = (float)rng.NextDouble() * 360f, Scale = 0.9f + (float)rng.NextDouble() * 0.2f, Sink = 0.02f, Role = "haystack" });
                        AddClear(hx, hz, 3f);
                        hayN++;
                    }
                }
            }

            // Bays of a fence along a polyline, end to end, each pitched to the ground under it; a post closes each run.
            int Run(List<Vector2> path, FolderAsset bay, bool garden)
            {
                var wreck = Partner(bay, "Broken"); var post = Partner(bay, "Post");
                float len = Math.Max(1f, Math.Max(bay.Size.x, bay.Size.z)) - 0.05f;
                bool alongX = bay.Size.x > bay.Size.z;
                int made = 0; Vector2? open = null; Vector2 lastEnd = default, lastDir = default;
                float carry = 0f; int seg = 0; var at = path[0];
                while (seg < path.Count - 1)
                {
                    // Walk len metres along the path from 'at'.
                    var start = at; float need = len;
                    while (seg < path.Count - 1)
                    {
                        float d = Vector2.Distance(at, path[seg + 1]);
                        if (d >= need) { at += (path[seg + 1] - at).normalized * need; need = 0f; break; }
                        need -= d; at = path[seg + 1]; seg++;
                    }
                    if (need > 0.5f) break; // the last part bay
                    var dirn = (at - start).normalized; var mid = (start + at) * 0.5f;
                    bool ok = Inside(mid.x, mid.y, 20f) && !NearSpawn(mid.x, mid.y, 40f)
                              && (garden || !Blocks(mid.x, mid.y, 1f))
                              && (roads == null || !roads.Query(mid.x, mid.y, Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + 0.3f, out _, out _));
                    if (ok)
                    {
                        float h0 = gen.Height(start.x, start.y), h1 = gen.Height(at.x, at.y);
                        float pitch = Mathf.Clamp(-Mathf.Atan2(h1 - h0, len) * Mathf.Rad2Deg, -20f, 20f);
                        float yaw = Mathf.Atan2(dirn.x, dirn.y) * Mathf.Rad2Deg + (alongX ? -90f : 0f);
                        plan.Add(new Placement { A = bay, Wreck = wreck, Soft = true, Origin = true, X = start.x, Z = start.y, Yaw = yaw, Pitch = alongX ? 0f : pitch, Scale = 1f, Sink = 0.02f, Role = "fence" });
                        if (!garden) AddClear(mid.x, mid.y, len * 0.5f);
                        made++; open = at; lastEnd = at; lastDir = dirn;
                    }
                    else if (open.HasValue) { Close(post, open.Value, lastDir); open = null; }
                    carry += len;
                }
                if (open.HasValue) Close(post, lastEnd, lastDir);
                return made;
            }

            void Close(FolderAsset post, Vector2 at, Vector2 dirn)
            {
                if (post == null) return;
                plan.Add(new Placement { A = post, Soft = true, Origin = true, X = at.x, Z = at.y, Yaw = Mathf.Atan2(dirn.x, dirn.y) * Mathf.Rad2Deg, Scale = 1f, Sink = 0.02f, Role = "fence" });
            }

            // Rocks.
            if (rocks.Count > 0)
            {
                int want = (int)(km2 * 7f); // boulders are the odd landmark, not a scatter
                for (int tries = 0; tries < want * 4 && rockN < want; tries++)
                {
                    float x = a.x0 + (float)rng.NextDouble() * (a.x1 - a.x0), z = a.z0 + (float)rng.NextDouble() * (a.z1 - a.z0);
                    var mb = Regions.At(x, z);
                    float keep = 0.25f + mb.Bare * 2f + (1f - mb.Max) * 0.3f;
                    if (rng.NextDouble() > keep) continue;
                    var r = rocks[rng.Next(rocks.Count)];
                    float s = 0.75f + (float)rng.NextDouble() * 0.5f;
                    if (NearSpawn(x, z, 70f) || Blocks(x, z, r.Radius * s + 2f)) continue;
                    if (roads != null && roads.Query(x, z, Roads.HalfWidth + Roads.DitchOffset + Roads.DitchHalf + r.Radius * s + 1f, out _, out _)) continue;
                    plan.Add(new Placement { A = r, X = x, Z = z, Yaw = (float)rng.NextDouble() * 360f, Scale = s, Sink = 0.12f, Pitch = (float)(rng.NextDouble() * 10 - 5), Role = "rock" });
                    AddClear(x, z, r.Radius * s);
                    rockN++;
                }
            }
            Report = $"{AssetFolder.LastReport}; planned {villages} villages ({houses} buildings, {propN} props, {fenceN} fence bays, {dressN} signs/lamps/shrines), {farms} farmsteads, {depots} depots, {trenches} trench lines, {rockN} rocks, {hayN} haystacks; trench centres {string.Join(" ", Sites.FindAll(s => s.what == "trench").ConvertAll(s => $"({s.c.x:0},{s.c.y:0})"))}";
        }

        // ---------------------------------------------------------------- spawn

        public static void Spawn(MapGen gen, float baseY)
        {
            if (plan.Count == 0) return;
            var parent = new GameObject("BattleOverhaul structures");
            int made = 0, failedN = 0;
            foreach (var p in plan)
            {
                try
                {
                    float ground = baseY + gen.Height(p.X, p.Z);
                    var rot = Quaternion.Euler(p.Pitch, p.Yaw, 0f);
                    var a = p.A;
                    float bottom = (a.Centre.y - a.Size.y * 0.5f) * p.Scale;
                    var offset = rot * new Vector3(a.Centre.x, 0f, a.Centre.z) * p.Scale;
                    var pos = p.Origin ? new Vector3(p.X, (p.HasY ? baseY + p.GroundY : ground) - p.Sink, p.Z)
                                       : new Vector3(p.X, ground - bottom - a.Size.y * p.Scale * p.Sink, p.Z) - new Vector3(offset.x, 0f, offset.z);
                    // Fences and haystacks are soft obstacles: a tank drives through and they turn into their wreck.
                    var src = p.Soft ? (RoadProps.Soft(a, p.Wreck) ?? a.Prefab) : a.Prefab;
                    var go = UnityEngine.Object.Instantiate(src, pos, rot, parent.transform);
                    go.name = p.Soft ? RoadProps.Marker + a.Name : a.Name; // soft: out of the navmesh, like the road props
                    go.transform.localScale = Vector3.one * p.Scale;
                    go.SetActive(true);
                    if (Plugin.HousesDestructible.Value && go.transform.Find("section0") != null) HouseDamage.Register(go);
                    Placed.Add((p.X, p.Z, p.Role));
                    if (AssetFolder.Is(a.Kind, AssetFolder.BuildingKinds) || a.Kind == "Watchtower" || a.Kind == "WaterTower")
                    {
                        var fc = pos + rot * (a.Centre * p.Scale);
                        Footprints.Add((new Vector2(fc.x, fc.z), new Vector2(a.Size.x, a.Size.z) * (0.5f * p.Scale), p.Yaw));
                    }
                    made++;
                }
                catch { failedN++; }
            }
            Report += $"; placed {made}{(failedN > 0 ? $", {failedN} failed" : "")}{(HouseDamage.Count > 0 ? $", {HouseDamage.Count} destructible house sections" : "")}";
        }
    }
}
