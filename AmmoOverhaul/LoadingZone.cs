using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.RotatedColliderGeneration;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Where a cannon can be loaded. Vanilla sweeps the loading zone (the space behind the breech) over the
    /// gun's whole elevation range and calls the mount obstructed if anything is in that sweep. Here the
    /// sweep is switched off and the zone is tested at single elevations instead, each by a collider of the
    /// game's own kind on the same layer and with the same options, so the game's own rules decide what
    /// blocks it. Runs of clear elevations are the valid loading arcs; a cannon with none is obstructed, as
    /// before. The breech's own sweep is untouched.
    ///
    /// Each zone is one load-area TrunnionCollider of a RotationRangeArea (the trunnions). Its probes are
    /// mesh colliders owned by the area; they are read in the postfix of the register's CheckObstructions,
    /// which runs after the test and before parts are marked.
    /// </summary>
    internal static class LoadingZone
    {
        internal static ConfigEntry<bool> Enabled;
        private static ConfigEntry<float> stepDeg;
        private static ConfigEntry<int> maxSamples;

        internal static bool On => Enabled == null || Enabled.Value;

        internal static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("Loading position", "Enabled", true,
                "A cannon is loaded at an elevation where its loading zone is clear: the gun moves there to load and the gunner cannot elevate it until the round is in. Off: the vanilla rule (the whole loading arc must be clear). Needs a restart.");
            stepDeg = config.Bind("Loading position", "Elevation step (deg)", 1f,
                "Spacing of the elevations at which the loading zone is tested.");
            maxSamples = config.Bind("Loading position", "Most elevations tested", 40,
                "Upper limit on tested elevations per cannon; a wide elevation range is tested in coarser steps.");
        }

        internal sealed class Zone
        {
            public RotationRangeArea Area;
            public CannonBreech Breech;
            public IntPtr Collider, Register;
            public int Index;
            public Vector3 Centre, Extents;
            public float YMin, YMax, XMin, XMax;
            public float[] Angles = Array.Empty<float>();
            public bool[] Clear = Array.Empty<bool>();
            public int Used;
            public bool Measured;       // probes exist and match the zone
            public bool HasResult;      // the game has tested them since
            public bool LinesOk;
            public bool Exempt;         // an autocannon: fed from its magazine, no loading zone at all
            public readonly List<VehicleCollider> Probes = new();
            public readonly List<IVehicleMeshCollider> Meshes = new();
            /// <summary>Clear elevations, x = lowest, y = highest (degrees, positive = muzzle up).</summary>
            public readonly List<Vector2> Arcs = new();
            public string Logged;
        }

        private static readonly Dictionary<IntPtr, Zone> zones = new();           // by TrunnionCollider
        private static readonly Dictionary<IntPtr, Zone> byBehaviour = new();     // by CannonBehaviour
        private static readonly List<IntPtr> dead = new();
        private static bool gameMeshLogged, ownMeshLogged, gameLinesFailed;

        // ------------------------------------------------------------------ queries

        /// <summary>The zone of a breech, or null.</summary>
        internal static Zone Of(CannonBreech breech)
        {
            if (breech == null) return null;
            foreach (var z in zones.Values)
                if (z.Breech != null && z.Breech.Pointer == breech.Pointer) return z;
            return null;
        }

        /// <summary>
        /// The valid loading arcs of a weapon in battle, or null when they are not known or there are none
        /// (the gun then loads wherever it is).
        /// </summary>
        internal static List<Vector2> ArcsFor(CannonBehaviour behaviour)
        {
            if (!On || behaviour == null) return null;
            if (!byBehaviour.TryGetValue(behaviour.Pointer, out var zone) || zone.Area == null)
            {
                zone = null;
                foreach (var z in zones.Values)
                {
                    try
                    {
                        if (z.Breech == null || z.Area == null) continue;
                        var b = z.Breech.behaviour;
                        if (b != null && b.Pointer == behaviour.Pointer) { zone = z; break; }
                    }
                    catch { }
                }
                if (zone == null) return null;
                byBehaviour[behaviour.Pointer] = zone;
            }
            return !zone.Exempt && zone.HasResult && zone.Arcs.Count > 0 ? zone.Arcs : null;
        }

        // ------------------------------------------------------------------ building the probes

        private static VehicleCollider Raw(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase collider)
        {
            try { return collider?.TryCast<VehicleCollider>(); } catch { return null; }
        }

        /// <summary>Takes a collider out of each list it is in and empties its own.</summary>
        private static void Detach(VehicleCollider c)
        {
            try
            {
                var mine = c?.intersectingColliders;
                if (mine == null) return;
                for (int i = 0; i < mine.Count; i++)
                {
                    try { mine[i]?.intersectingColliders?.Remove(c); } catch { }
                }
                mine.Clear();
            }
            catch { }
        }

        /// <summary>Stops a collider from taking part in obstruction tests.</summary>
        private static void Disable(VehicleCollider c)
        {
            if (c == null) return;
            try
            {
                if (c.type == ColliderType.None) return;
                Detach(c);
                c.type = ColliderType.None;
                c.MarkModified();
            }
            catch { }
        }

        internal static void AfterAreaBuild(RotationRangeArea area)
        {
            if (!On || area == null) return;
            var list = area.trunnionColliders;
            if (list == null) return;
            var sweeps = area.rotationRangeCollider;
            for (int i = 0; i < list.Count; i++)
            {
                var tc = list[i];
                if (tc == null || (tc.flags & TrunnionColliderFlags.LoadArea) == 0) continue;
                if (sweeps != null && i < sweeps.Length) Disable(Raw(sweeps[i]));

                if (!zones.TryGetValue(tc.Pointer, out var zone))
                    zones[tc.Pointer] = zone = new Zone { Collider = tc.Pointer };
                zone.Area = area;
                zone.Index = i;
                if (zone.Breech == null) FindBreech(zone, area);
                try { if (zone.Breech != null) Disable(Raw(zone.Breech.loadAreaCollider)); } catch { }

                if (zone.Exempt)
                {
                    for (int p = 0; p < zone.Probes.Count; p++) Disable(zone.Probes[p]);
                    zone.Used = 0;
                    zone.Measured = false;
                    zone.HasResult = false;
                    zone.Arcs.Clear();
                    NoLines(zone);
                    continue;
                }
                Measure(zone, tc);
                ApplyLines(zone);
            }
        }

        private static void FindBreech(Zone zone, RotationRangeArea area)
        {
            try
            {
                foreach (var breech in area.GetComponentsInChildren<CannonBreech>(true))
                {
                    if (breech == null) continue;
                    var tc = breech.loadAreaTrunnionCollider;
                    if (tc != null && tc.Pointer == zone.Collider)
                    {
                        zone.Breech = breech;
                        zone.Exempt = Autocannons.Is(breech);
                        return;
                    }
                }
            }
            catch { }
        }

        private static bool Near(float a, float b) => Math.Abs(a - b) < 0.005f;
        private static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-8f;

        /// <summary>Lays the zone's probes out over the elevation range. Does nothing when nothing changed.</summary>
        private static void Measure(Zone zone, TrunnionCollider tc)
        {
            try
            {
                var area = zone.Area;
                Vector3 centre = tc.centre, extents = tc.extents;
                try
                {
                    var root = area.VehicleRoot;
                    if (root != null) centre = area.transform.InverseTransformPoint(root.transform.TransformPoint(centre));
                }
                catch { }
                var k = area.constraints;
                float yMin = Math.Min(k.YMin, k.YMax), yMax = Math.Max(k.YMin, k.YMax);
                float xMin = Math.Min(k.XMin, k.XMax), xMax = Math.Max(k.XMin, k.XMax);
                float range = yMax - yMin;
                float step = Math.Max(0.25f, stepDeg?.Value ?? 1f);
                int most = Math.Max(2, maxSamples?.Value ?? 40);
                int n = range < 0.01f ? 1 : Math.Min(most, Math.Max(2, (int)Math.Ceiling(range / step) + 1));

                if (zone.Measured && zone.Used == n && Near(zone.Centre, centre) && Near(zone.Extents, extents) &&
                    Near(zone.YMin, yMin) && Near(zone.YMax, yMax) && Near(zone.XMin, xMin) && Near(zone.XMax, xMax))
                    return;

                zone.Centre = centre; zone.Extents = extents;
                zone.YMin = yMin; zone.YMax = yMax; zone.XMin = xMin; zone.XMax = xMax;
                zone.Angles = new float[n];
                zone.Clear = new bool[n];
                zone.Used = n;
                zone.HasResult = false;
                zone.Arcs.Clear();

                for (int i = 0; i < n; i++)
                {
                    float angle = n == 1 ? yMin : yMin + range * i / (n - 1);
                    zone.Angles[i] = angle;
                    if (i >= zone.Probes.Count)
                    {
                        var mesh = VehicleColliders.NewMeshCollider(area, VehicleColliderLayer.WeaponLoadArea, ColliderType.RequiredSpace,
                            VehicleColliderOptions.DisableChildCollision | VehicleColliderOptions.DisableDynamicParentCollision | VehicleColliderOptions.SolidVolume);
                        var raw = Raw(mesh);
                        if (mesh == null || raw == null) throw new InvalidOperationException("the game returned no collider");
                        zone.Meshes.Add(mesh);
                        zone.Probes.Add(raw);
                        if (zone.Register == IntPtr.Zero)
                        {
                            try { var r = raw.register; if (r != null) zone.Register = r.Pointer; } catch { }
                        }
                    }
                    var probe = zone.Probes[i];
                    if (probe.type != ColliderType.RequiredSpace) probe.type = ColliderType.RequiredSpace;
                    Detach(probe);
                    SweepMesh(zone, angle, angle, out var vertices, out var triangles);
                    zone.Meshes[i].SetMesh(vertices, triangles);
                }
                for (int i = n; i < zone.Probes.Count; i++) Disable(zone.Probes[i]);
                zone.Measured = true;
            }
            catch (Exception e)
            {
                zone.Measured = false;
                Plugin.Logger.LogError($"Loading zone: could not set up the elevation test: {e.Message}");
            }
        }

        // ------------------------------------------------------------------ geometry

        private static Vector3 Corner(Zone z, int corner, float elevation, float azimuth)
        {
            var e = z.Extents;
            var local = z.Centre + new Vector3((corner & 1) == 0 ? -e.x : e.x, (corner & 2) == 0 ? -e.y : e.y, (corner & 4) == 0 ? -e.z : e.z);
            return Quaternion.Euler(-elevation, azimuth, 0f) * local;
        }

        private static readonly int[] boxTriangles =
        {
            0, 4, 6, 0, 6, 2,   1, 3, 7, 1, 7, 5,
            0, 1, 5, 0, 5, 4,   2, 7, 3, 2, 6, 7,
            0, 2, 3, 0, 3, 1,   4, 7, 6, 4, 5, 7,
        };

        /// <summary>
        /// The zone swept from one elevation to another (and over the mount's own azimuth range), as a mesh
        /// in the area's local space. The game's generator makes it; if that fails, boxes stand in.
        /// </summary>
        private static void SweepMesh(Zone z, float low, float high, out Il2CppStructArray<Vector3> vertices, out Il2CppStructArray<int> triangles)
        {
            try
            {
                var sweep = TrunnionSweepMeshGeneration.GenerateVertices(z.Centre, z.Extents, Vector3.zero, -high, -low, z.XMin, z.XMax);
                vertices = sweep.vertices;
                triangles = TrunnionSweepMeshGeneration.Tessellate(sweep.xVertexCount, sweep.yVertexCount);
                if (vertices != null && triangles != null && vertices.Length >= 8 && triangles.Length >= 36)
                {
                    if (!gameMeshLogged)
                    {
                        gameMeshLogged = true;
                        Plugin.Logger.LogInfo($"Loading zone: test meshes come from the game's generator ({vertices.Length} vertices, {triangles.Length / 3} triangles at one elevation).");
                    }
                    return;
                }
            }
            catch (Exception e)
            {
                if (!ownMeshLogged) Plugin.Logger.LogWarning($"Loading zone: the game's sweep generator failed ({e.Message}); using plain boxes.");
            }
            ownMeshLogged = true;

            // Boxes at steps close enough that neighbours overlap by half their size.
            float reach = Math.Abs(z.Centre.z) + z.Extents.z;
            int Steps(float degrees, float half) =>
                degrees < 0.01f ? 0 : Math.Min(48, Math.Max(1, (int)Math.Ceiling(degrees * Mathf.Deg2Rad * reach / Math.Max(0.005f, half))));
            int es = Steps(high - low, z.Extents.y), azs = Steps(z.XMax - z.XMin, z.Extents.x);
            int boxes = (es + 1) * (azs + 1);
            var v = new Vector3[boxes * 8];
            var t = new int[boxes * 36];
            int b = 0;
            for (int i = 0; i <= es; i++)
            for (int j = 0; j <= azs; j++, b++)
            {
                float el = es == 0 ? low : low + (high - low) * i / es;
                float az = azs == 0 ? z.XMin : z.XMin + (z.XMax - z.XMin) * j / azs;
                for (int c = 0; c < 8; c++) v[b * 8 + c] = Corner(z, c, el, az);
                for (int k = 0; k < 36; k++) t[b * 36 + k] = b * 8 + boxTriangles[k];
            }
            vertices = new Il2CppStructArray<Vector3>(v);
            triangles = new Il2CppStructArray<int>(t);
        }

        private static readonly int[] boxEdges = { 0, 1, 1, 3, 3, 2, 2, 0, 4, 5, 5, 7, 7, 6, 6, 4, 0, 4, 1, 5, 2, 6, 3, 7 };

        /// <summary>Outline of the zone swept from one elevation to another, as polylines in the area's space.</summary>
        private static void SweepLines(Zone z, float low, float high, List<Vector3[]> lines)
        {
            if (!gameLinesFailed)
            {
                try
                {
                    var sweep = TrunnionSweepMeshGeneration.GenerateVertices(z.Centre, z.Extents, Vector3.zero, -high, -low, z.XMin, z.XMax);
                    var vertices = sweep.vertices;
                    var indices = TrunnionSweepMeshGeneration.GenerateVisualization(sweep.xVertexCount, sweep.yVertexCount);
                    if (vertices != null && indices != null && indices.Length > 0)
                    {
                        int before = lines.Count;
                        for (int i = 0; i < indices.Length; i++)
                        {
                            var line = indices[i];
                            if (line == null || line.Length < 2) continue;
                            var points = new Vector3[line.Length];
                            for (int k = 0; k < points.Length; k++) points[k] = vertices[line[k]];
                            lines.Add(points);
                        }
                        if (lines.Count > before) return;
                    }
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning($"Loading zone: the game's arc outline failed ({e.Message}); drawing a plain outline.");
                }
                gameLinesFailed = true;
            }

            bool turns = z.XMax - z.XMin > 0.01f;
            int arcSteps = Math.Max(1, (int)Math.Ceiling((high - low) / 3f));
            int azSteps = turns ? Math.Max(1, (int)Math.Ceiling((z.XMax - z.XMin) / 3f)) : 0;
            for (int side = 0; side < (turns ? 2 : 1); side++)
            {
                float az = side == 0 ? z.XMin : z.XMax;
                for (int end = 0; end < (high - low > 0.01f ? 2 : 1); end++)
                {
                    float el = end == 0 ? low : high;
                    for (int e = 0; e < boxEdges.Length; e += 2)
                        lines.Add(new[] { Corner(z, boxEdges[e], el, az), Corner(z, boxEdges[e + 1], el, az) });
                }
                if (high - low > 0.01f)
                    for (int c = 0; c < 8; c++)
                    {
                        var arc = new Vector3[arcSteps + 1];
                        for (int i = 0; i <= arcSteps; i++) arc[i] = Corner(z, c, low + (high - low) * i / arcSteps, az);
                        lines.Add(arc);
                    }
            }
            if (turns)
                for (int end = 0; end < (high - low > 0.01f ? 2 : 1); end++)
                for (int c = 0; c < 8; c++)
                {
                    var arc = new Vector3[azSteps + 1];
                    for (int i = 0; i <= azSteps; i++) arc[i] = Corner(z, c, end == 0 ? low : high, z.XMin + (z.XMax - z.XMin) * i / azSteps);
                    lines.Add(arc);
                }
        }

        /// <summary>
        /// Replaces the area's drawn outline of this zone: the valid arcs only, or the whole range while
        /// there is no result or no valid arc (the game then draws it in its obstructed colour).
        /// </summary>
        private static void ApplyLines(Zone zone)
        {
            zone.LinesOk = false;
            try
            {
                var area = zone.Area;
                var all = area?.drawLines;
                if (all == null || zone.Index >= all.Length || !zone.Measured) return;
                var lines = new List<Vector3[]>();
                if (zone.HasResult && zone.Arcs.Count > 0)
                    foreach (var arc in zone.Arcs) SweepLines(zone, arc.x, arc.y, lines);
                else
                    SweepLines(zone, zone.YMin, zone.YMax, lines);
                var packed = new Il2CppReferenceArray<Il2CppStructArray<Vector3>>(lines.Count);
                for (int i = 0; i < lines.Count; i++) packed[i] = new Il2CppStructArray<Vector3>(lines[i]);
                all[zone.Index] = packed;
                zone.LinesOk = true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Loading zone: could not draw the loading arc: {e.Message}");
            }
        }

        /// <summary>Draws nothing for the zone.</summary>
        private static void NoLines(Zone zone)
        {
            zone.LinesOk = false;
            try
            {
                var all = zone.Area?.drawLines;
                if (all == null || zone.Index >= all.Length) return;
                all[zone.Index] = new Il2CppReferenceArray<Il2CppStructArray<Vector3>>(0);
                zone.LinesOk = true;
            }
            catch { }
        }

        /// <summary>Cannon panel text: the cannon's loading arcs, or null when it has no loading zone.</summary>
        internal static string RowFor(Cannon cannon)
        {
            if (!On || cannon == null) return null;
            try
            {
                int id = cannon.VUID.Value;
                foreach (var z in zones.Values)
                {
                    if (z.Breech == null || z.Area == null || z.Breech.parentCannonVuid.Value != id) continue;
                    return z.Exempt ? null : Describe(z);
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------ reading the result

        internal static void AfterCheck(VehicleColliderRegister register)
        {
            if (!On || register == null || zones.Count == 0) return;
            dead.Clear();
            foreach (var kv in zones)
            {
                var zone = kv.Value;
                bool alive = false;
                try { alive = zone.Area != null; } catch { }
                if (!alive) { dead.Add(kv.Key); continue; }
                if (!zone.Measured || (zone.Register != IntPtr.Zero && zone.Register != register.Pointer)) continue;
                try { Read(zone); }
                catch (Exception e) { Plugin.Logger.LogError($"Loading zone: could not read the elevation test: {e.Message}"); }
            }
            if (dead.Count == 0) return;
            foreach (var key in dead) zones.Remove(key);
            byBehaviour.Clear();
        }

        private static void Read(Zone zone)
        {
            bool any = false;
            for (int i = 0; i < zone.Used; i++)
            {
                var hits = zone.Probes[i].intersectingColliders;
                zone.Clear[i] = hits == null || hits.Count == 0;
                any |= zone.Clear[i];
            }
            zone.HasResult = true;
            zone.Arcs.Clear();
            for (int i = 0; i < zone.Used; i++)
            {
                if (!zone.Clear[i]) continue;
                int j = i;
                while (j + 1 < zone.Used && zone.Clear[j + 1]) j++;
                zone.Arcs.Add(new Vector2(zone.Angles[i], zone.Angles[j]));
                i = j;
            }

            // The game colours the outline from the (switched-off) sweep collider's list and marks the
            // mount from every list of its colliders, so that list carries the verdict.
            VehicleCollider sweep = null;
            try
            {
                var sweeps = zone.Area.rotationRangeCollider;
                if (sweeps != null && zone.Index < sweeps.Length) sweep = Raw(sweeps[zone.Index]);
            }
            catch { }
            var verdict = sweep?.intersectingColliders;
            if (sweep != null && verdict == null && !any)
            {
                // The game makes this list on a collider's first hit; this one never has any.
                verdict = new Il2CppSystem.Collections.Generic.List<VehicleCollider>();
                sweep.intersectingColliders = verdict;
            }
            verdict?.Clear();
            if (any)
            {
                // Loadable: blocked elevations are simply not used, and block nothing.
                for (int i = 0; i < zone.Used; i++) if (!zone.Clear[i]) Detach(zone.Probes[i]);
            }
            else if (verdict != null && zone.Used > 0)
            {
                // Nowhere to load: every part in the arc stays marked, as in the vanilla game.
                var hits = zone.Probes[0].intersectingColliders;
                for (int i = 0; hits != null && i < hits.Count; i++) verdict.Add(hits[i]);
            }

            ApplyLines(zone);

            string summary = Describe(zone);
            if (summary != zone.Logged)
            {
                zone.Logged = summary;
                string name = "cannon";
                try { if (zone.Breech != null && !string.IsNullOrEmpty(zone.Breech.cannonName)) name = zone.Breech.cannonName; } catch { }
                Plugin.Logger.LogInfo($"Loading zone of '{name}': {summary} (elevation {zone.YMin:0.#} to {zone.YMax:0.#} deg, {zone.Used} tested).");
            }
        }

        internal static string Describe(Zone zone)
        {
            if (zone == null || !zone.HasResult) return "-";
            if (zone.Arcs.Count == 0) return "Blocked";
            var parts = new List<string>();
            foreach (var arc in zone.Arcs)
                parts.Add(Math.Abs(arc.y - arc.x) < 0.01f ? $"{arc.x:0.#}°" : $"{arc.x:0.#}° to {arc.y:0.#}°");
            return string.Join(", ", parts);
        }
    }

    [HarmonyPatch(typeof(RotationRangeArea), nameof(RotationRangeArea.Build))]
    internal static class LoadingZoneAreaBuildPatch
    {
        private static void Postfix(RotationRangeArea __instance)
        {
            try { LoadingZone.AfterAreaBuild(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Loading zone build failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(VehicleColliderRegister), nameof(VehicleColliderRegister.CheckObstructions))]
    internal static class LoadingZoneCheckPatch
    {
        private static void Postfix(VehicleColliderRegister __instance)
        {
            try { LoadingZone.AfterCheck(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Loading zone check failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// The breech draws its loading zone as one box at the rest elevation. With the valid arc drawn by the
    /// mount, that box is only misleading, so it is drawn with no size.
    /// </summary>
    [HarmonyPatch(typeof(CannonBreech), nameof(CannonBreech.DrawGizmos))]
    internal static class LoadingZoneBreechGizmoPatch
    {
        private static void Prefix(CannonBreech __instance, out Vector3? __state)
        {
            __state = null;
            try
            {
                if (!LoadingZone.On) return;
                var zone = LoadingZone.Of(__instance);
                if (zone == null || !zone.LinesOk) return;
                __state = __instance.loadRequiredSpaceSize;
                __instance.loadRequiredSpaceSize = Vector3.zero;
            }
            catch { }
        }

        private static void Postfix(CannonBreech __instance, Vector3? __state)
        {
            if (__state == null) return;
            try { __instance.loadRequiredSpaceSize = __state.Value; } catch { }
        }
    }
}
