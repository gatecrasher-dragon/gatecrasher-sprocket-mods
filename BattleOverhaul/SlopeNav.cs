using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Il2CppInterop.Runtime;
using Sprocket.Gameplay;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace BattleOverhaul
{
    /// <summary>
    /// Rebuilds the map's navmesh with terrain split into slope bands, each band its own navmesh area,
    /// so a path query can allow or price ground by steepness (see NavQuery for per-tank filters).
    ///
    /// Terrain is fed to the builder as meshes generated from the heightmap (one mesh per band), replacing the
    /// Terrain sources; every other static collider is kept. Dynamic rigidbodies (vehicles) are left out.
    /// The result goes in through the map's own NavMeshSurface (RemoveData / navMeshData / AddData), built in the
    /// surface's local space as NavMeshSurface itself does.
    /// </summary>
    internal static class SlopeNav
    {
        /// <summary>Upper edge (degrees) of each band and its navmesh area. Band 0 keeps area 0 (Walkable).</summary>
        public static readonly float[] BandMaxDeg = { 15f, 23f, 30f, 38f, 45f };
        public static readonly int[] BandArea = { 0, 8, 9, 10, 11 };
        public static readonly float[] BandCost = { 1f, 1.5f, 3f, 6f, 12f };

        /// <summary>Area mask for ground no steeper than maxDeg, plus every non-band area (roads, vanilla areas).</summary>
        public static int MaskUpTo(float maxDeg)
        {
            int mask = -1;
            for (int b = 0; b < BandMaxDeg.Length; b++)
            {
                float lower = b == 0 ? 0f : BandMaxDeg[b - 1];
                if (lower >= maxDeg && BandArea[b] != 0) mask &= ~(1 << BandArea[b]);
            }
            return mask;
        }

        public static bool Active => built != null;

        private static NavMeshData built, original;
        private static NavMeshSurface surface;
        public static int AgentTypeID => surface != null ? surface.agentTypeID : 0;
        private static readonly List<Mesh> meshes = new();
        /// <summary>Kept non-terrain sources of the last build (bounds, description), for diagnostics.</summary>
        public static readonly List<(Bounds b, string what)> KeptInfo = new();

        /// <summary>Builds and swaps in the slope-band navmesh. Returns a report.</summary>
        public static string Enable(int sampleStep, bool bands = true)
        {
            var sb = new StringBuilder();
            var total = Stopwatch.StartNew();
            var surfaces = NavMeshSurface.activeSurfaces;
            if (surfaces == null || surfaces.Count == 0) return "no NavMeshSurface in this scene";
            surface = surfaces[0];

            // Build area = what the map's baked navmesh covers (its sourceBounds are in the surface's local space).
            // WorldBounds.centre is not a world-space play area (No Tank's Land: tanks spawn outside it).
            var st0 = surface.transform;
            var baked = original ?? surface.navMeshData;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            if (AreaOverride.HasValue)
            {
                (minX, minZ, maxX, maxZ) = AreaOverride.Value;
                sb.AppendLine($"  area from the generated battle area: x {minX:0}..{maxX:0}, z {minZ:0}..{maxZ:0}");
            }
            else if (baked != null)
            {
                var lb = baked.sourceBounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    var w = st0.TransformPoint(corner);
                    minX = Math.Min(minX, w.x); maxX = Math.Max(maxX, w.x); minZ = Math.Min(minZ, w.z); maxZ = Math.Max(maxZ, w.z);
                }
                sb.AppendLine($"  area from baked navmesh: x {minX:0}..{maxX:0}, z {minZ:0}..{maxZ:0}");
            }
            else
            {
                foreach (var t in Terrain.activeTerrains)
                {
                    var p = t.transform.position; var s = t.terrainData.size;
                    minX = Math.Min(minX, p.x); maxX = Math.Max(maxX, p.x + s.x); minZ = Math.Min(minZ, p.z); maxZ = Math.Max(maxZ, p.z + s.z);
                }
                sb.AppendLine($"  area from terrains (no baked navmesh): x {minX:0}..{maxX:0}, z {minZ:0}..{maxZ:0}");
            }
            if (minX > maxX) return "no build area (no baked navmesh and no terrain)";

            // 1. Terrain -> per-band meshes.
            grids.Clear();
            var sw = Stopwatch.StartNew();
            var bandTris = new long[BandMaxDeg.Length];
            long steeper = 0;
            float minY = float.MaxValue, maxY = float.MinValue;
            var terrainSources = new List<NavMeshBuildSource>();
            foreach (var t in Terrain.activeTerrains) if (bands)
            {
                var td = t.terrainData;
                var tp = t.transform.position;
                if (tp.x > maxX || tp.x + td.size.x < minX || tp.z > maxZ || tp.z + td.size.z < minZ) continue;
                var r = BuildTerrainMeshes(t, sampleStep, minX, maxX, minZ, maxZ, bandTris, ref steeper, ref minY, ref maxY);
                terrainSources.AddRange(r);
            }
            sb.AppendLine($"  terrain meshes: {terrainSources.Count} band meshes in {sw.Elapsed.TotalMilliseconds:0} ms (step {sampleStep} samples, {LastGapInfo})");
            long all = steeper; foreach (var n in bandTris) all += n;
            for (int b = 0; b < BandMaxDeg.Length; b++)
                sb.AppendLine($"    band {(b == 0 ? 0 : BandMaxDeg[b - 1]),2:0}-{BandMaxDeg[b],2:0} deg area {BandArea[b],2}: {bandTris[b],8} tris ({100.0 * bandTris[b] / Math.Max(1, all):0.00}%)");
            sb.AppendLine($"    steeper than {BandMaxDeg[^1]:0} deg (left out, unwalkable): {steeper} tris ({100.0 * steeper / Math.Max(1, all):0.00}%)");
            if (bands && terrainSources.Count == 0) return sb.Append("  no terrain inside the world bounds").ToString();
            if (minY > maxY) { minY = -100f; maxY = 300f; }

            // 2. Every other source the surface would use, minus terrains and moving bodies.
            sw.Restart();
            var bounds = new Bounds(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f),
                                    new Vector3(maxX - minX, (maxY - minY) + 200f, maxZ - minZ));
            // The surface's own collection: applies NavMeshModifier / ModifierVolume markups and its agent/obstacle
            // filters, exactly as the map's editor bake did. (A bare NavMeshBuilder.CollectSources without the markups
            // gave partial paths everywhere.)
            var collected = surface.CollectSources();
            int modifiers = 0; try { var am = Unity.AI.Navigation.NavMeshModifier.activeModifiers; modifiers = am == null ? 0 : am.Count; } catch { }
            sb.AppendLine($"  surface.CollectSources: {collected.Count} sources, {modifiers} active NavMeshModifiers");
            var sources = new Il2CppSystem.Collections.Generic.List<NavMeshBuildSource>();
            int keptOther = 0, droppedTerrain = 0, droppedDynamic = 0, droppedTrigger = 0, droppedBounds = 0;
            var boundsColliders = new HashSet<IntPtr>();
            try
            {
                var wbs = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<WorldBounds>());
                if (wbs != null)
                    foreach (var o in wbs)
                    {
                        var wb = o.TryCast<WorldBounds>();
                        if (wb?.colliders == null) continue;
                        foreach (var c in wb.colliders) if (c != null) boundsColliders.Add(c.Pointer);
                    }
            }
            catch { }
            var biggest = new List<(float size, string what)>();
            KeptInfo.Clear();
            // The editor bake ignored some colliders (No Tank's Land: every WoodenTrench wall box, which closes all the
            // trench lines if kept). Nothing marks them at runtime, so ask the baked navmesh while it is still loaded.
            int droppedByBake = 0, keptDynamic = 0;
            var keptDynamicNames = new List<string>();
            var bakeDropNames = new List<string>();
            var carveSources = new List<NavMeshBuildSource>();
            int carvedWalls = 0; float carvedMetres = 0f, carvedOpenMetres = 0f;
            bool bakedLoaded = false;
            try { bakedLoaded = BakeTrusted && !Active && surface.navMeshData != null && surface.navMeshDataInstance.valid; } catch { }
            for (int i = 0; i < collected.Count; i++)
            {
                var s = collected[i];
                if (bands && s.shape == NavMeshBuildSourceShape.Terrain) { droppedTerrain++; continue; }
                Collider col = null;
                try { col = s.component != null ? s.component.TryCast<Collider>() : null; } catch { }
                // Things the game creates at runtime, absent from the editor bake.
                if (col != null && boundsColliders.Contains(col.Pointer)) { droppedBounds++; continue; }
                if (col != null && col.isTrigger) { droppedTrigger++; continue; }
                if (col != null && col.gameObject.name.StartsWith(RoadProps.Marker)) { droppedDynamic++; continue; } // breakable road props: driven through
                // The map's own bake is the referee: navmesh running over a collider = the bake ignored it (trench
                // walls, tanks); no navmesh around it = it was an obstacle (hedgehogs, barn). Moving bodies stay only
                // when the bake routed around them.
                if (col != null && IsVehiclePart(col)) { droppedDynamic++; continue; }
                bool dyn = IsDynamic(s);
                string why = "";
                bool raised = false;
                int found = col != null && bakedLoaded ? BakeProbe(col, out why, out raised) : -1;
                if (dyn)
                {
                    if (found != 0) { droppedDynamic++; continue; }
                    if (keptDynamicNames.Count < 8) keptDynamicNames.Add(col.gameObject.name);
                    keptDynamic++;
                }
                // Only flush-with-the-ground colliders (trench walls, pads) may go: anything standing clear of the ground is
                // solid whatever the bake did (Taiga: the bake runs straight through the storage tanks).
                // Flush walls (trench revetments): the gap fill makes the ground over them flat, so crossing is decided by
                // the bake alone. Stretches where the bake has no navmesh become not-walkable boxes; its gaps stay open.
                else if (bakedLoaded && TryCarve(col, carveSources, ref carvedMetres, ref carvedOpenMetres)) { carvedWalls++; KeptInfo.Add((col.bounds, $"[carved] '{col.gameObject.name}'")); if (!raised) continue; }
                else if (found >= 3 && !raised) { droppedByBake++; if (bakeDropNames.Count < 6) bakeDropNames.Add($"{col.gameObject.name} ({why})"); continue; }
                sources.Add(s);
                keptOther++;
                if (col != null)
                {
                    try
                    {
                        var e = col.bounds.size;
                        biggest.Add((Math.Max(e.x, e.z), $"{s.shape} '{col.gameObject.name}' layer {col.gameObject.layer} size {e.ToString("F0")} at {col.bounds.center.ToString("F0")}"));
                        KeptInfo.Add((col.bounds, $"{(dyn ? "[moving] " : "")}{s.shape} '{col.gameObject.name}' layer {col.gameObject.layer} size {e.ToString("F0")}"));
                    }
                    catch { }
                }
            }
            foreach (var s in terrainSources) sources.Add(s);
            foreach (var s in carveSources) sources.Add(s);
            // Dense forest: whole blocks not walkable; tanks keep to its edges, roads and clearings.
            foreach (var (c, size) in ForestBlocks)
            {
                var src = new NavMeshBuildSource();
                src.shape = NavMeshBuildSourceShape.ModifierBox;
                src.transform = Matrix4x4.TRS(c, Quaternion.identity, Vector3.one);
                src.size = size;
                src.area = 1; // Not Walkable
                sources.Add(src);
            }
            // Generated trees: one not-walkable box per trunk (vanilla maps carve theirs with per-tree NavMeshObstacles).
            foreach (var (p, r) in Blockers)
            {
                var src = new NavMeshBuildSource();
                src.shape = NavMeshBuildSourceShape.ModifierBox;
                src.transform = Matrix4x4.TRS(p + Vector3.up * 3f, Quaternion.identity, Vector3.one);
                src.size = new Vector3(r * 2f, 10f, r * 2f);
                src.area = 1; // Not Walkable
                sources.Add(src);
            }
            int roadBoxes = 0;
            if (Roads.Current != null && GeneratedMap.Active)
                foreach (var (c, rot, size) in Roads.Current.NavBoxes(Roads.Current.BaseY))
                {
                    var src = new NavMeshBuildSource();
                    src.shape = NavMeshBuildSourceShape.ModifierBox;
                    src.transform = Matrix4x4.TRS(c, rot, Vector3.one);
                    src.size = size;
                    src.area = Roads.NavArea;
                    sources.Add(src);
                    roadBoxes++;
                }
            if (roadBoxes > 0) sb.AppendLine($"  generated roads: {roadBoxes} road-area boxes (area {Roads.NavArea})");
            if (Blockers.Count > 0) sb.AppendLine($"  generated trees: {Blockers.Count} not-walkable trunk boxes");
            if (ForestBlocks.Count > 0) sb.AppendLine($"  dense forest: {ForestBlocks.Count} not-walkable boxes");
            sb.AppendLine($"  sources: kept {keptOther} other, replaced {droppedTerrain} terrain, dropped {droppedBounds} world-bounds walls, {droppedTrigger} triggers, {droppedDynamic} moving bodies, {droppedByBake} the bake ignored; kept {keptDynamic} moving bodies the bake avoided ({string.Join(", ", keptDynamicNames)}){(bakedLoaded ? "" : " (bake check off: baked navmesh not loaded)")}; collect {sw.Elapsed.TotalMilliseconds:0} ms");
            sb.AppendLine($"  flush walls: {carvedWalls} follow the bake: {carvedMetres:0} m blocked ({carveSources.Count} boxes), {carvedOpenMetres:0} m crossable");
            foreach (var n in bakeDropNames) sb.AppendLine($"    bake ignored: {n}");
            biggest.Sort((a, b) => b.size.CompareTo(a.size));
            for (int i = 0; i < Math.Min(8, biggest.Count); i++) sb.AppendLine($"    big kept source: {biggest[i].what}");

            // 3. Build in the surface's local space, with the slope limit raised to the steepest band.
            var settings = NavMesh.GetSettingsByID(surface.agentTypeID);
            float vanillaSlope = settings.agentSlope;
            if (bands) settings.agentSlope = BandMaxDeg[^1];
            if (surface.overrideVoxelSize) { settings.overrideVoxelSize = true; settings.voxelSize = surface.voxelSize; }
            if (surface.overrideTileSize) { settings.overrideTileSize = true; settings.tileSize = surface.tileSize; }
            var st = surface.transform;
            var localBounds = new Bounds(Quaternion.Inverse(st.rotation) * (bounds.center - st.position), bounds.size);
            sw.Restart();
            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, localBounds, st.position, st.rotation);
            sb.AppendLine($"  build: {(data != null ? "OK" : "FAILED")} in {sw.Elapsed.TotalMilliseconds:0} ms (slope {vanillaSlope} -> {settings.agentSlope}, climb {settings.agentClimb}, radius {settings.agentRadius})");
            if (data == null) { FreeMeshes(); return sb.ToString(); }

            // 4. Swap through the surface, keep the original to restore.
            var checks = PickStructures();
            var bakeWalk = new List<bool[]>();
            if (bakedLoaded) foreach (var c in checks) bakeWalk.Add(WalkGrid(c.b));
            if (original == null) original = surface.navMeshData;
            surface.RemoveData();
            if (built != null) UnityEngine.Object.Destroy(built);
            built = data;
            built.hideFlags = HideFlags.DontUnloadUnusedAsset;
            surface.navMeshData = built;
            surface.AddData();
            for (int b = 0; b < BandArea.Length; b++) if (BandArea[b] != 0) NavMesh.SetAreaCost(BandArea[b], BandCost[b]);
            sb.AppendLine($"  swapped in; band costs {string.Join(" / ", BandCost)}; total {total.Elapsed.TotalMilliseconds:0} ms");
            if (bakedLoaded) StructureReport(sb, checks, bakeWalk);
            return sb.ToString();
        }

        /// <summary>Puts the map's baked navmesh back.</summary>
        public static string Disable()
        {
            if (surface == null || built == null) return "slope navmesh not active";
            surface.RemoveData();
            surface.navMeshData = original;
            surface.AddData();
            UnityEngine.Object.Destroy(built);
            built = null;
            FreeMeshes();
            return "restored the map's baked navmesh";
        }

        /// <summary>One line: is our data still alive and loaded in the surface.</summary>
        public static string Status()
        {
            if (built == null && original == null) return "slope navmesh never built in this scene";
            string builtAlive = "no";
            try { builtAlive = built != null ? $"yes ('{built.name}')" : "null"; } catch (Exception e) { builtAlive = "destroyed (" + e.GetType().Name + ")"; }
            string surfData = "?";
            try
            {
                var d = surface != null ? surface.navMeshData : null;
                surfData = d == null ? "null" : (built != null && d.Pointer == built.Pointer ? "ours" : (original != null && d.Pointer == original.Pointer ? "original" : "other"));
            }
            catch (Exception e) { surfData = e.GetType().Name; }
            string inst = "?";
            try { inst = surface != null ? surface.navMeshDataInstance.valid.ToString() : "no surface"; } catch (Exception e) { inst = e.GetType().Name; }
            return $"active={Active} built={builtAlive} surface.navMeshData={surfData} instanceValid={inst}";
        }

        /// <summary>Forget everything on scene change (the scene's objects are gone).</summary>
        /// <summary>False when the map's baked navmesh no longer matches the terrain (generated maps).</summary>
        public static bool BakeTrusted = true;

        /// <summary>Generated map trees: trunk base and blocking radius, added as not-walkable boxes to the next build.</summary>
        public static readonly List<(Vector3 p, float r)> Blockers = new();

        /// <summary>Generated map: dense forest, as not-walkable boxes (rows of 8 m cells). Trunk blockers inside them are dropped.</summary>
        public static readonly List<(Vector3 c, Vector3 size)> ForestBlocks = new();

        /// <summary>Generated map: build the navmesh over this square (the resized battle area) instead of the template's bake.</summary>
        public static (float x0, float z0, float x1, float z1)? AreaOverride;

        public static void Reset()
        {
            built = null; original = null; surface = null;
            vehicleBodies.Clear();
            BakeTrusted = true;
            grids.Clear();
            meshes.Clear();
        }

        private static void FreeMeshes()
        {
            foreach (var m in meshes) if (m != null) UnityEngine.Object.Destroy(m);
            meshes.Clear();
        }

        /// <summary>
        /// How many of 5 probes along the collider's long axis find the map's baked navmesh inside the band a real
        /// obstacle would have eroded (half thickness + 2 m of the 2.5 m agent radius), from its bottom to just above
        /// its top. 0 = the bake routed around it; 3+ = the bake drove over or through it.
        /// </summary>
        private static int BakeProbe(Collider col, out string why, out bool raised)
        {
            var b = col.bounds;
            bool alongX = b.size.x >= b.size.z;
            float half = (alongX ? b.extents.x : b.extents.z) * 0.8f;
            float halfThick = alongX ? b.extents.z : b.extents.x;
            int found = 0;
            var info = new StringBuilder();
            // Navmesh on top of something that stands clear of the ground is an unreachable island (the agent climbs
            // 0.5 m), not a sign the bake drove over it: then only navmesh through its body counts.
            float ground = float.MaxValue;
            float rx = b.extents.x + 3f, rz = b.extents.z + 3f;
            foreach (var (dx, dz) in new[] { (rx, 0f), (-rx, 0f), (0f, rz), (0f, -rz) })
                if (GroundHeight(b.center.x + dx, b.center.z + dz, out float gh)) ground = Math.Min(ground, gh);
            raised = ground != float.MaxValue && b.max.y - ground > 1.0f;
            for (int i = 0; i < 5; i++)
            {
                float o = -half + half * 0.5f * i;
                var probe = new Vector3(b.center.x + (alongX ? o : 0), b.min.y, b.center.z + (alongX ? 0 : o));
                bool ok = NavMesh.SamplePosition(probe, out NavMeshHit hit, b.size.y + 1.5f, -1);
                var p = hit.position;
                bool valid = ok && !float.IsInfinity(p.x) && !float.IsNaN(p.x);
                float horiz = valid ? new Vector2(p.x - probe.x, p.z - probe.z).magnitude : -1f;
                if (valid && horiz <= halfThick + 2.0f && p.y <= (raised ? b.max.y - 0.3f : b.max.y + 0.6f)) found++;
                if (i == 2) info.Append($"y {b.min.y:0.0}..{b.max.y:0.0}; mid probe ok={ok} hit={p.ToString("F1")} horiz={horiz:0.0}");
            }
            why = info.Append($"; {found}/5 probes on navmesh{(raised ? ", raised " + (b.max.y - ground).ToString("0.0") + " m" : "")}").ToString();
            return found;
        }

        /// <summary>
        /// A flush box wall (trench revetment): walk its long axis 1 m at a time and ask the bake whether its navmesh
        /// crosses there. Stretches it does not cross become NotWalkable ModifierBox sources (they erode like a wall);
        /// crossings stay open. False when the collider is not a suitable box (the caller then uses the old rule).
        /// </summary>
        private static bool TryCarve(Collider col, List<NavMeshBuildSource> carve, ref float blockedM, ref float openM)
        {
            var box = col.TryCast<BoxCollider>();
            if (box == null) return false;
            var tr = col.transform;
            var ls = tr.lossyScale;
            var ws = new Vector3(Math.Abs(box.size.x * ls.x), Math.Abs(box.size.y * ls.y), Math.Abs(box.size.z * ls.z));
            bool alongX = ws.x >= ws.z;
            float len = alongX ? ws.x : ws.z, thick = alongX ? ws.z : ws.x;
            if (len > 40f || thick > 6f || ws.y < 0.5f || len < 1f) return false;

            var centre = tr.TransformPoint(box.center);
            var axis = (alongX ? tr.right : tr.forward); axis.y = 0f;
            if (axis.sqrMagnitude < 1e-4f) return false;
            axis.Normalize();
            var bounds = col.bounds;
            int n = Math.Max(1, Mathf.CeilToInt(len));
            float step = len / n;
            var blocked = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var p = centre + axis * (-len * 0.5f + step * (i + 0.5f));
                // A crossing = the bake's navmesh lies on the wall line itself (within 0.6 m), not merely beside it.
                float gy = GroundHeight(p.x, p.z, out float gh) ? gh : bounds.max.y;
                var probe = new Vector3(p.x, Math.Min(gy, bounds.max.y + 0.5f) + 0.5f, p.z);
                bool ok = NavMesh.SamplePosition(probe, out NavMeshHit hit, 2.5f, -1);
                var q = hit.position;
                bool walk = ok && !float.IsInfinity(q.x) && !float.IsNaN(q.x)
                            && new Vector2(q.x - p.x, q.z - p.z).magnitude < 0.6f;
                blocked[i] = !walk;
            }
            var rot = Quaternion.LookRotation(axis, Vector3.up); // local z = wall axis
            for (int i = 0; i < n;)
            {
                if (!blocked[i]) { openM += step; i++; continue; }
                int j = i;
                while (j < n && blocked[j]) j++;
                // The bake's gap navmesh is already shrunk by the agent radius, and our build erodes the boxes again:
                // pull each blocked run back 2 m from any end that borders a crossing so the gap keeps its width.
                float trimL = i > 0 ? 2f : 0f, trimR = j < n ? 2f : 0f;
                float runLen = (j - i) * step - trimL - trimR;
                if (runLen <= 0.3f) { openM += (j - i) * step; i = j; continue; }
                var mid = centre + axis * (-len * 0.5f + step * i + trimL + runLen * 0.5f);
                // From the wall's bottom to 2 m above its top, so the (gap-filled) ground over it is inside.
                float bottom = bounds.min.y - 0.5f, top = bounds.max.y + 2f;
                var src = new NavMeshBuildSource();
                src.shape = NavMeshBuildSourceShape.ModifierBox;
                src.transform = Matrix4x4.TRS(new Vector3(mid.x, (bottom + top) * 0.5f, mid.z), rot, Vector3.one);
                src.size = new Vector3(Math.Max(1f, thick), top - bottom, runLen);
                src.area = 1; // Not Walkable
                carve.Add(src);
                blockedM += runLen;
                i = j;
            }
            return true;
        }

        private static readonly Dictionary<IntPtr, bool> vehicleBodies = new();

        /// <summary>Any collider on a vehicle (its rigidbody's root carries a powertrain). Tanks are never obstacles.</summary>
        private static bool IsVehiclePart(Collider col)
        {
            try
            {
                var rb = col.attachedRigidbody;
                if (rb == null) return false;
                if (vehicleBodies.TryGetValue(rb.Pointer, out bool v)) return v;
                v = rb.transform.root.GetComponentInChildren<Sprocket.Vehicles.Powertrains.Layouts.VehiclePowertrain>() != null;
                vehicleBodies[rb.Pointer] = v;
                return v;
            }
            catch { return false; }
        }

        private static bool IsDynamic(NavMeshBuildSource s)
        {
            try
            {
                var comp = s.component;
                if (comp == null) return false;
                var col = comp.TryCast<Collider>();
                var rb = col != null ? col.attachedRigidbody : null;
                return rb != null && !rb.isKinematic;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ structure check (bake vs ours)

        /// <summary>Moving bodies we kept, then the largest static structures (at least 1.5 m tall).</summary>
        private static List<(Bounds b, string what)> PickStructures()
        {
            var moving = KeptInfo.FindAll(k => k.what.StartsWith("[moving]"));
            if (moving.Count > 8) moving.RemoveRange(8, moving.Count - 8);
            var stat = KeptInfo.FindAll(k => !k.what.StartsWith("[moving]") && !k.what.StartsWith("[carved]") && k.b.size.y >= 1.5f && Math.Max(k.b.size.x, k.b.size.z) >= 1f);
            stat.Sort((x, y) => (y.b.size.x * y.b.size.z).CompareTo(x.b.size.x * x.b.size.z));
            if (stat.Count > 10) stat.RemoveRange(10, stat.Count - 10);
            moving.AddRange(stat);
            var carved = KeptInfo.FindAll(k => k.what.StartsWith("[carved]"));
            for (int i = 0; i < carved.Count && i < 12; i++) moving.Add(carved[i * Math.Max(1, carved.Count / 12)]);
            return moving;
        }

        /// <summary>Walkable navmesh at a grid over the footprint plus 4 m, up to 24 x 24 points.</summary>
        private static bool[] WalkGrid(Bounds b)
        {
            const float pad = 4f;
            float w = b.size.x + 2 * pad, d = b.size.z + 2 * pad;
            int nx = Math.Min(24, Math.Max(2, (int)w + 1)), nz = Math.Min(24, Math.Max(2, (int)d + 1));
            var res = new bool[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    var p = new Vector3(b.min.x - pad + w * i / (nx - 1), b.min.y + 0.5f, b.min.z - pad + d * j / (nz - 1));
                    float gy = p.y;
                    if (GroundHeight(p.x, p.z, out float h)) gy = h;
                    var q = new Vector3(p.x, Math.Min(gy, b.max.y) + 0.5f, p.z);
                    res[j * nx + i] = NavMesh.SamplePosition(q, out NavMeshHit hit, 2.5f, -1) && !float.IsInfinity(hit.position.x)
                                      && new Vector2(hit.position.x - q.x, hit.position.z - q.z).magnitude < 0.6f;
                }
            return res;
        }

        private static void StructureReport(StringBuilder sb, List<(Bounds b, string what)> checks, List<bool[]> bake)
        {
            sb.AppendLine($"  structure check (walkable grid around each, map bake vs ours):");
            for (int i = 0; i < checks.Count && i < bake.Count; i++)
            {
                var ours = WalkGrid(checks[i].b);
                int bw = 0, ow = 0, leak = 0, blocked = 0;
                for (int k = 0; k < ours.Length; k++)
                {
                    if (bake[i][k]) bw++;
                    if (ours[k]) ow++;
                    if (ours[k] && !bake[i][k]) leak++;
                    if (!ours[k] && bake[i][k]) blocked++;
                }
                string verdict = leak <= ours.Length / 20 && blocked <= ours.Length / 10 ? "ok" : leak > blocked ? "LEAK" : "MORE BLOCKED";
                sb.AppendLine($"    {verdict,-12} {checks[i].what} at {checks[i].b.center.ToString("F0")}: walkable bake {bw}/{ours.Length}, ours {ow}; ours-only {leak}, bake-only {blocked}");
            }
        }

        // Gap-filled height grids of the last build, for grade checks along routes.
        private sealed class Grid { public float ox, oz, cell, baseY; public int nx, nz; public float[] h; }
        private static readonly List<Grid> grids = new();

        /// <summary>Ground height (gap-filled, so narrow trenches read as flat) at a world point.</summary>
        public static bool GroundHeight(float x, float z, out float y)
        {
            foreach (var g in grids)
            {
                float fx = (x - g.ox) / g.cell, fz = (z - g.oz) / g.cell;
                if (fx < 0f || fz < 0f || fx > g.nx - 1 || fz > g.nz - 1) continue;
                int i = Math.Min((int)fx, g.nx - 2), j = Math.Min((int)fz, g.nz - 2);
                float tx = fx - i, tz = fz - j;
                float h00 = g.h[j * g.nx + i], h10 = g.h[j * g.nx + i + 1], h01 = g.h[(j + 1) * g.nx + i], h11 = g.h[(j + 1) * g.nx + i + 1];
                y = g.baseY + Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
                return true;
            }
            y = 0f;
            return false;
        }

        /// <summary>Ditch width (m) filled before slopes are measured; set from config.</summary>
        public static float GapFill = 4f;
        public static string LastGapInfo = "";

        /// <summary>Separable square max (or min) filter of radius r cells, clamped at the edges.</summary>
        private static float[] Filter(float[] src, int nx, int nz, int r, bool max)
        {
            var tmp = new float[src.Length];
            var dst = new float[src.Length];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float v = src[j * nx + i];
                    for (int k = Math.Max(0, i - r); k <= Math.Min(nx - 1, i + r); k++)
                    { float w = src[j * nx + k]; v = max ? Math.Max(v, w) : Math.Min(v, w); }
                    tmp[j * nx + i] = v;
                }
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float v = tmp[j * nx + i];
                    for (int k = Math.Max(0, j - r); k <= Math.Min(nz - 1, j + r); k++)
                    { float w = tmp[k * nx + i]; v = max ? Math.Max(v, w) : Math.Min(v, w); }
                    dst[j * nx + i] = v;
                }
            return dst;
        }

        /// <summary>Heightmap -> one world-space mesh per slope band, each wrapped as a navmesh build source.</summary>
        private static List<NavMeshBuildSource> BuildTerrainMeshes(Terrain t, int step, float minX, float maxX, float minZ, float maxZ,
                                                                   long[] bandTris, ref long steeper, ref float minY, ref float maxY)
        {
            var td = t.terrainData;
            var tp = t.transform.position;
            int res = td.heightmapResolution;
            var scale = td.heightmapScale; // x/z metres per sample, y = height range
            step = Math.Max(1, step);

            // Sample range clipped to the bounds.
            int x0 = Math.Max(0, (int)Math.Floor((minX - tp.x) / scale.x));
            int x1 = Math.Min(res - 1, (int)Math.Ceiling((maxX - tp.x) / scale.x));
            int z0 = Math.Max(0, (int)Math.Floor((minZ - tp.z) / scale.z));
            int z1 = Math.Min(res - 1, (int)Math.Ceiling((maxZ - tp.z) / scale.z));
            int nx = (x1 - x0) / step + 1, nz = (z1 - z0) / step + 1;
            if (nx < 2 || nz < 2) return new List<NavMeshBuildSource>();

            var hgt = new float[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                    hgt[j * nx + i] = td.GetHeight(Math.Min(x0 + i * step, res - 1), Math.Min(z0 + j * step, res - 1));

            // Morphological closing (max filter, then min filter): fills ditches and trenches narrower than GapFill
            // metres, which a tank bridges, while hills and wide valleys keep their shape.
            int r = GapFill > 0f ? Math.Max(1, (int)Math.Ceiling(GapFill * 0.5f / (scale.x * step))) : 0;
            if (r > 0)
            {
                hgt = Filter(Filter(hgt, nx, nz, r, true), nx, nz, r, false);
                LastGapInfo = $"gap fill {GapFill:0.#} m = {r} cell(s) of {scale.x * step:0.##} m";
            }
            else LastGapInfo = "gap fill off";
            grids.Add(new Grid { ox = tp.x + x0 * scale.x, oz = tp.z + z0 * scale.z, cell = scale.x * step, baseY = tp.y, nx = nx, nz = nz, h = hgt });

            var pos = new Vector3[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int sx = Math.Min(x0 + i * step, res - 1), sz = Math.Min(z0 + j * step, res - 1);
                    float h = hgt[j * nx + i];
                    var p = new Vector3(tp.x + sx * scale.x, tp.y + h, tp.z + sz * scale.z);
                    pos[j * nx + i] = p;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }

            int bands = BandMaxDeg.Length;
            var verts = new List<Vector3>[bands];
            var tris = new List<int>[bands];
            var remap = new int[bands][];
            for (int b = 0; b < bands; b++) { verts[b] = new List<Vector3>(); tris[b] = new List<int>(); remap[b] = new int[nx * nz]; Array.Fill(remap[b], -1); }

            long steepCount = 0;
            float[] cosEdge = new float[bands];
            for (int b = 0; b < bands; b++) cosEdge[b] = Mathf.Cos(BandMaxDeg[b] * Mathf.Deg2Rad);

            void Tri(int a, int bIdx, int c)
            {
                var n = Vector3.Cross(pos[bIdx] - pos[a], pos[c] - pos[a]);
                float len = n.magnitude;
                if (len < 1e-6f) return;
                float cosSlope = Math.Abs(n.y) / len;
                int band = -1;
                for (int k = 0; k < bands; k++) if (cosSlope >= cosEdge[k]) { band = k; break; }
                if (band < 0) { steepCount++; return; }
                bandTris[band]++;
                var map = remap[band]; var vl = verts[band]; var tl = tris[band];
                int Add(int g) { if (map[g] < 0) { map[g] = vl.Count; vl.Add(pos[g]); } return map[g]; }
                // Clockwise seen from above (Unity's front face), so the builder treats it as walkable ground.
                tl.Add(Add(a)); tl.Add(Add(c)); tl.Add(Add(bIdx));
            }

            for (int j = 0; j < nz - 1; j++)
                for (int i = 0; i < nx - 1; i++)
                {
                    int g00 = j * nx + i, g10 = g00 + 1, g01 = g00 + nx, g11 = g01 + 1;
                    Tri(g00, g10, g11);
                    Tri(g00, g11, g01);
                }

            steeper += steepCount;
            var result = new List<NavMeshBuildSource>();
            for (int b = 0; b < bands; b++)
            {
                if (tris[b].Count == 0) continue;
                var mesh = new Mesh();
                mesh.name = $"BattleOverhaul slope band {b} ({t.name})";
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(verts[b].ToArray());
                mesh.triangles = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(tris[b].ToArray());
                mesh.RecalculateBounds();
                mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                meshes.Add(mesh);

                var src = new NavMeshBuildSource();
                src.shape = NavMeshBuildSourceShape.Mesh;
                src.transform = Matrix4x4.identity; // vertices are already in world space
                src.area = BandArea[b];
                src.m_InstanceID = mesh.GetInstanceID(); // the sourceObject setter was stripped from the build
                result.Add(src);
            }
            return result;
        }
    }
}
