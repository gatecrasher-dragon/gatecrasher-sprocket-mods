using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.ArtificialIntelligence;
using Sprocket.Gameplay;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace BattleOverhaul
{
    /// <summary>Per-driver record of vanilla path computations.</summary>
    internal class PathStats
    {
        public DriverAI Driver;
        public string Name;
        public int Calls, Fails, FlagCalls;
        public double TotalMs, MaxMs;
        public float First, Last;
        public double ShiftSum; public int ShiftCount;
        public long CornerSum;
    }

    /// <summary>Times every DriverAI.TryComputePath call (the only place vanilla computes a path).</summary>
    [HarmonyPatch(typeof(DriverAI), nameof(DriverAI.TryComputePath))]
    internal static class PathTiming
    {
        internal static readonly Dictionary<IntPtr, PathStats> Stats = new();
        private static readonly Stopwatch watch = new();
        private static bool flagAtEntry;
        private static Vector3 oldDest;

        private static void Prefix(DriverAI __instance)
        {
            try
            {
                flagAtEntry = __instance.pathRecomputeRequired;
                oldDest = __instance.destination;
            }
            catch { flagAtEntry = false; oldDest = Vector3.zero; }
            watch.Restart();
        }

        private static void Postfix(DriverAI __instance, bool __result)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
            try
            {
                var key = __instance.Pointer;
                if (!Stats.TryGetValue(key, out var s))
                {
                    string name = "?";
                    try { name = __instance.body != null ? __instance.body.name : "?"; } catch { }
                    s = new PathStats { Driver = __instance, Name = name, First = Time.time };
                    Stats[key] = s;
                    NavProbe.OnFirstPath();
                }
                s.Calls++;
                s.Last = Time.time;
                s.TotalMs += ms;
                if (ms > s.MaxMs) s.MaxMs = ms;
                if (!__result) s.Fails++;
                if (flagAtEntry) s.FlagCalls++;
                else if (__result && oldDest != Vector3.zero)
                {
                    s.ShiftSum += Vector3.Distance(oldDest, __instance.destination);
                    s.ShiftCount++;
                }
                try { var c = __instance.pathCorners; if (c != null) s.CornerSum += c.Length; } catch { }
            }
            catch { }
        }
    }

    public class NavProbe : MonoBehaviour
    {
        public NavProbe(IntPtr ptr) : base(ptr) { }

        private static NavProbe instance;
        private static float firstPathTime = -1f;
        private InputAction reportAction, buildAction, slopeAction;
        private bool slopeAutoDone;
        private string scene = "";
        private bool autoReportDone;
        private float nextStatsReport, nextBeat;
        private bool failed;

        private static string LogPath => Path.Combine(Paths.BepInExRootPath, "BattleOverhaul-probe.log");

        internal static void OnFirstPath()
        {
            if (firstPathTime < 0f) { firstPathTime = Time.time; Plugin.Logger.LogInfo("Nav probe: first AI path recorded; full report in 8 s."); }
        }

        private void Awake() { instance = this; }

        private void Update()
        {
            if (failed) return;
            try
            {
                string active = SceneManager.GetActiveScene().name;
                if (active != scene)
                {
                    scene = active;
                    PathTiming.Stats.Clear();
                    SlopeRouting.SceneCheck();
                    slopeAutoDone = false; slopeStep = 0;
                    firstPathTime = -1f;
                    autoReportDone = false;
                }

                if (reportAction == null)
                {
                    reportAction = new InputAction("BO Probe Report", InputActionType.Button, Plugin.ReportKey.Value, null, null, null);
                    reportAction.Enable();
                    buildAction = new InputAction("BO Probe Full Build", InputActionType.Button, Plugin.FullBuildKey.Value, null, null, null);
                    buildAction.Enable();
                    slopeAction = new InputAction("BO Slope Nav", InputActionType.Button, Plugin.SlopeNavKey.Value, null, null, null);
                    slopeAction.Enable();
                }

                if (reportAction.WasPressedThisFrame()) Report(false);
                if (buildAction.WasPressedThisFrame()) Report(true);
                if (slopeAction.WasPressedThisFrame()) ToggleSlopeNav();
                if (Plugin.SlopeNavAuto.Value && autoReportDone && firstPathTime >= 0f) SlopeAutoStep(Time.time - firstPathTime - 12f);

                if (firstPathTime >= 0f && Time.time < firstPathTime + 60f && Time.time > nextBeat)
                {
                    nextBeat = Time.time + 1f;
                    int total = 0; foreach (var st in PathTiming.Stats.Values) total += st.Calls;
                    try { File.AppendAllText(LogPath, $"heartbeat t={Time.time:0.0} drivers={PathTiming.Stats.Count} paths={total}{Environment.NewLine}"); } catch { }
                }

                if (firstPathTime >= 0f)
                {
                    if (!autoReportDone && Time.time > firstPathTime + 8f)
                    {
                        autoReportDone = true;
                        nextStatsReport = Time.time + 30f;
                        Report(false);
                    }
                    else if (autoReportDone && Time.time > nextStatsReport)
                    {
                        nextStatsReport = Time.time + 30f;
                        var sb = new StringBuilder();
                        Section(sb, "Path statistics (periodic)", PathSection);
                        Section(sb, "Navmesh status (periodic)", NavStatusSection);
                        Section(sb, "Slope routing (periodic)", s => { s.AppendLine("  " + SlopeRouting.Summary()); foreach (var p in ClimbProfile.All) s.AppendLine($"  {p.Name}: up {p.ClimbDeg:0.0} down {p.DescendDeg:0.0} est={p.Estimated} mask 0x{p.Mask:X}/0x{p.StrictMask:X} | {p.Detail}"); });
                        Write(sb);
                    }
                }
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Nav probe stopped: {e}");
            }
        }

        // ---------------------------------------------------------------- slope navmesh

        // Auto test script: (seconds after start, action). Finds when queries on a swapped navmesh stop working.
        private int slopeStep;
        private static readonly (float t, string what)[] SlopeScript =
        {
            (0f, "bands"), (0.1f, "status"), (0.5f, "compare"), (10f, "status"),
            (12f, "restore"), (14f, "status"),
        };

        private void SlopeAutoStep(float t)
        {
            while (slopeStep < SlopeScript.Length && t >= SlopeScript[slopeStep].t)
            {
                var (at, what) = SlopeScript[slopeStep++];
                string title = $"Slope auto test +{at:0.0}s: {what}";
                switch (what)
                {
                    case "bands": Run(title, s => s.Append(SlopeNav.Enable(Plugin.SlopeNavStep.Value, true))); break;
                    case "plain": Run(title, s => s.Append(SlopeNav.Enable(Plugin.SlopeNavStep.Value, false))); break;
                    case "restore": Run(title, s => s.AppendLine("  " + SlopeNav.Disable())); break;
                    case "compare": Run(title, SlopeCompareSection); break;
                    default: Run(title, NavStatusSection); break;
                }
            }
        }

        private void ToggleSlopeNav()
        {
            if (SlopeNav.Active)
            {
                Run("Slope navmesh: restore", s => s.AppendLine("  " + SlopeNav.Disable()));
                return;
            }
            Run("Slope navmesh: build and swap", s => s.Append(SlopeNav.Enable(Plugin.SlopeNavStep.Value)));
            if (SlopeNav.Active) Run("Slope navmesh: path comparison", SlopeCompareSection);
        }

        /// <summary>Whether our navmesh is still loaded, and whether a vanilla query from each AI tank to its destination works.</summary>
        private static void NavStatusSection(StringBuilder sb)
        {
            sb.AppendLine($"  {SlopeNav.Status()}");
            var path = new NavMeshPath();
            foreach (var d in Drivers())
            {
                try
                {
                    var body = d.body;
                    if (body == null) continue;
                    var pos = body.position;
                    bool hitOk = NavMesh.SamplePosition(pos, out NavMeshHit h, 5f, -1);
                    var dest = d.destination;
                    bool ok = NavMesh.CalculatePath(hitOk ? h.position : pos, dest, -1, path);
                    sb.AppendLine($"  sample ok={hitOk} hit={h.position.ToString("F1")} mask=0x{h.mask:X} | vanilla path to dest ok={ok} {path.status} corners={path.corners.Length}");
                    if (path.status == NavMeshPathStatus.PathComplete && SlopeNav.KeptInfo.Count > 0)
                    {
                        // Walk the (baked) path every 1 m; any kept collider of our last build lying on it seals a gap.
                        var c = path.corners;
                        var hits = new Dictionary<string, Vector3>();
                        for (int k = 1; k < c.Length; k++)
                        {
                            float len = Vector3.Distance(c[k - 1], c[k]);
                            for (float t = 0; t <= len; t += 1f)
                            {
                                var p = Vector3.Lerp(c[k - 1], c[k], len > 0 ? t / len : 0);
                                foreach (var (b, w) in SlopeNav.KeptInfo)
                                {
                                    var bb = b; bb.Expand(new Vector3(1f, 2f, 1f));
                                    if (bb.Contains(p) && !hits.ContainsKey(w)) hits[w] = p;
                                }
                            }
                        }
                        if (hits.Count == 0) sb.AppendLine("      baked path crosses none of our kept colliders");
                        foreach (var kv in hits.Take(6)) sb.AppendLine($"      baked path passes {kv.Key} at {kv.Value.ToString("F1")}");
                    }
                    if (path.status == NavMeshPathStatus.PathPartial)
                    {
                        var c = path.corners;
                        var end = c[c.Length - 1];
                        bool destOn = NavMesh.SamplePosition(dest, out NavMeshHit dh, 5f, -1);
                        sb.AppendLine($"      partial: ends at {end.ToString("F0")}, {Vector3.Distance(end, dest):0} m short of dest {dest.ToString("F0")}; dest on navmesh={destOn && !float.IsInfinity(dh.position.x)}");
                        var near = new List<(float d, string w)>();
                        foreach (var (b, w) in SlopeNav.KeptInfo)
                        {
                            float dd = Mathf.Sqrt(b.SqrDistance(end));
                            if (dd < 25f) near.Add((dd, w));
                        }
                        near.Sort((x, y) => x.d.CompareTo(y.d));
                        for (int k = 0; k < Math.Min(4, near.Count); k++) sb.AppendLine($"      near end ({near[k].d:0} m): {near[k].w}");
                        if (near.Count == 0) sb.AppendLine("      no kept collider within 25 m of the end (terrain itself or a gap in the mesh)");
                    }
                }
                catch (Exception e) { sb.AppendLine($"  {e.GetType().Name}: {e.Message}"); }
            }
        }

        /// <summary>Same point pairs with the slope limit at 45 (everything), 23 (vanilla's agent) and 15 degrees.</summary>
        private static void SlopeCompareSection(StringBuilder sb)
        {
            var pts = SamplePoints().FindAll(p => !float.IsNaN(p.x) && !float.IsInfinity(p.x));
            int agentType = NavMeshSurface.activeSurfaces.Count > 0 ? NavMeshSurface.activeSurfaces[0].agentTypeID : 0;
            var costs = new float[NavQuery.AreaCount];
            for (int i = 0; i < costs.Length; i++) costs[i] = NavMesh.GetAreaCost(i);
            float[] limits = { 45f, 23f, 15f };
            var path = new NavMeshPath();
            int runs = 0;
            for (int i = 0; i < pts.Count && runs < 10; i++)
            {
                var a = pts[i];
                var b = pts[(i + pts.Count / 2) % pts.Count];
                if (Vector3.Distance(a, b) < 100f) continue;
                runs++;
                var line = new StringBuilder($"  {Vector3.Distance(a, b),5:0}m:");
                foreach (var lim in limits)
                {
                    var sw = Stopwatch.StartNew();
                    bool ok = NavQuery.CalculatePath(a, b, agentType, SlopeNav.MaskUpTo(lim), costs, path);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    var c = path.corners;
                    float len = 0f;
                    for (int k = 1; k < c.Length; k++) len += Vector3.Distance(c[k - 1], c[k]);
                    // Steepest slope band the path crosses: navmesh area every 2 m along it.
                    float steepest = 0f;
                    for (int k = 1; k < c.Length; k++)
                    {
                        float segLen = Vector3.Distance(c[k - 1], c[k]);
                        for (float d = 0f; d < segLen; d += 2f)
                        {
                            if (!NavMesh.SamplePosition(Vector3.Lerp(c[k - 1], c[k], d / segLen), out NavMeshHit h, 1f, -1)) continue;
                            for (int band = SlopeNav.BandArea.Length - 1; band >= 0; band--)
                                if ((h.mask & (1 << SlopeNav.BandArea[band])) != 0) { steepest = Math.Max(steepest, SlopeNav.BandMaxDeg[band]); break; }
                        }
                    }
                    line.Append($"  <= {lim:0}deg: {(ok ? path.status.ToString().Replace("Path", "") : "none")} {len:0}m {c.Length}c band<={steepest:0} {ms:0.00}ms |");
                }
                sb.AppendLine(line.ToString());
            }
            if (runs == 0) sb.AppendLine("  no point pairs 100 m apart");
        }

        // ---------------------------------------------------------------- report

        private void Report(bool fullBuild)
        {
            // Each section is written as soon as it finishes, after a "starting" marker, so a native
            // crash inside one shows up in the log as the last marker without a result.
            Write(new StringBuilder($"==================== Battle Overhaul nav probe  {DateTime.Now:yyyy-MM-dd HH:mm:ss}  scene '{scene}'  t={Time.time:0.0}s"));
            Run("Driver settings", DriverSection);
            Run("Path statistics", PathSection);
            Run("Terrain and slopes", TerrainSection);
            Run("Navmesh surfaces and agent types", SurfaceSection);
            Run("Path query benchmark", BenchmarkSection);
            Run("Builder test (200 m box)", s => BuildSection(s, false));
            if (fullBuild) Run("Builder test (full map)", s => BuildSection(s, true));
            Run("Filtered path query (direct icall)", FilteredSection);
            Write(new StringBuilder("==================== report complete"));
        }

        private static void Run(string title, Action<StringBuilder> body)
        {
            Write(new StringBuilder($"--- {title} (starting)"));
            var sb = new StringBuilder();
            Section(sb, title, body);
            Write(sb);
        }

        private static void Section(StringBuilder sb, string title, Action<StringBuilder> body)
        {
            sb.AppendLine($"--- {title}");
            try { body(sb); }
            catch (Exception e) { sb.AppendLine($"  FAILED: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Write(StringBuilder sb)
        {
            string text = sb.ToString();
            try { File.AppendAllText(LogPath, text + Environment.NewLine); } catch { }
            foreach (var line in text.Split('\n')) Plugin.Logger.LogInfo(line.TrimEnd('\r'));
        }

        private static IEnumerable<DriverAI> Drivers() =>
            PathTiming.Stats.Values.Select(s => s.Driver).Where(d => d != null);

        private static void Try(StringBuilder sb, string label, Func<object> get)
        {
            try { sb.AppendLine($"  {label} = {get()}"); }
            catch (Exception e) { sb.AppendLine($"  {label} = <{e.GetType().Name}>"); }
        }

        // ---------------------------------------------------------------- sections

        private static void DriverSection(StringBuilder sb)
        {
            Try(sb, "MaxDistanceFromComputedPath (static)", () => DriverAI.MaxDistanceFromComputedPath);
            Try(sb, "AvoidanceTickInterval (static)", () => DriverAI.AvoidanceTickInterval);
            var d = Drivers().FirstOrDefault();
            if (d == null) { sb.AppendLine("  no DriverAI has computed a path yet (start a battle with AI tanks)"); return; }
            Try(sb, "minDestinationDistance", () => d.minDestinationDistance);
            Try(sb, "minThrottleDist", () => d.minThrottleDist);
            Try(sb, "maxThrottleDist", () => d.maxThrottleDist);
            Try(sb, "predictionTime", () => d.predictionTime);
            Try(sb, "stopAndRotateEnter / Exit", () => $"{d.stopAndRotateEnter} / {d.stopAndRotateExit}");
            Try(sb, "maxReverseDistance / reverseAngle", () => $"{d.maxReverseDistance} / {d.reverseAngle}");
            Try(sb, "AvoidanceDetectionRange (static)", () => DriverAI.AvoidanceDetectionRange);
            // Do all drivers share the same threshold?
            var mins = new HashSet<string>();
            foreach (var x in Drivers()) { try { mins.Add(x.minDestinationDistance.ToString("0.###")); } catch { } }
            sb.AppendLine($"  distinct minDestinationDistance values across {PathTiming.Stats.Count} drivers: {string.Join(", ", mins)}");
        }

        private static void SurfaceSection(StringBuilder sb)
        {
            var surfaces = NavMeshSurface.activeSurfaces;
            int n = surfaces == null ? 0 : surfaces.Count;
            sb.AppendLine($"  active NavMeshSurfaces: {n}");
            for (int i = 0; i < n; i++)
            {
                var s = surfaces[i];
                sb.AppendLine($"  [{i}] '{s.name}' agentTypeID={s.agentTypeID} collect={s.collectObjects} geometry={s.useGeometry} layerMask=0x{s.layerMask.value:X} defaultArea={s.defaultArea}");
                sb.AppendLine($"       centre={s.center} size={s.size} overrideVoxel={s.overrideVoxelSize} voxel={s.voxelSize} overrideTile={s.overrideTileSize} tile={s.tileSize} minRegion={s.minRegionArea} heightMesh={s.buildHeightMesh} hasData={(s.navMeshData != null)}");
                try
                {
                    var data = s.navMeshData;
                    if (data != null) sb.AppendLine($"       data bounds={data.sourceBounds}");
                }
                catch { }
            }
            int count = NavMesh.GetSettingsCount();
            sb.AppendLine($"  agent types: {count}");
            for (int i = 0; i < count; i++)
            {
                var a = NavMesh.GetSettingsByIndex(i);
                sb.AppendLine($"  type {a.agentTypeID}: radius={a.agentRadius} height={a.agentHeight} slope={a.agentSlope} climb={a.agentClimb} ledgeDrop={a.ledgeDropHeight} jump={a.maxJumpAcrossDistance} minRegion={a.minRegionArea} voxel={(a.overrideVoxelSize ? a.voxelSize.ToString() : "auto")} tile={(a.overrideTileSize ? a.tileSize.ToString() : "auto")}");
            }
            for (int area = 0; area < 32; area++)
            {
                float cost = NavMesh.GetAreaCost(area);
                if (area < 3 || cost != 1f) sb.AppendLine($"  area {area} cost={cost}");
            }
        }

        private static WorldBounds Bounds()
        {
            var all = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<WorldBounds>());
            return all != null && all.Length > 0 ? all[0].TryCast<WorldBounds>() : null;
        }

        private static void TerrainSection(StringBuilder sb)
        {
            var wb = Bounds();
            if (wb != null) sb.AppendLine($"  WorldBounds centre={wb.centre} size={wb.size} thickness={wb.thickness}");
            else sb.AppendLine("  no WorldBounds found");

            float agentSlope = 45f;
            var surfaces = NavMeshSurface.activeSurfaces;
            if (surfaces != null && surfaces.Count > 0) agentSlope = NavMesh.GetSettingsByID(surfaces[0].agentTypeID).agentSlope;

            var terrains = Terrain.activeTerrains;
            sb.AppendLine($"  active terrains: {terrains?.Length ?? 0}");
            if (terrains == null) return;
            int[] edges = { 5, 10, 15, 20, 25, 30, 35, 40, 45, 60, 90 };
            foreach (var t in terrains)
            {
                var td = t.terrainData;
                var pos = t.transform.position;
                bool inPlay = wb == null || (Math.Abs(pos.x + td.size.x * 0.5f - wb.centre.x) < wb.size.x * 0.5f + td.size.x * 0.5f
                                           && Math.Abs(pos.z + td.size.z * 0.5f - wb.centre.z) < wb.size.z * 0.5f + td.size.z * 0.5f);
                sb.AppendLine($"  '{t.name}' pos={pos} size={td.size} heightmap={td.heightmapResolution} alphamap={td.alphamapResolution}x{td.alphamapLayers} trees={td.treeInstanceCount} overlapsBounds={inPlay}");
                if (!inPlay) continue;
                // Slope histogram from Unity's own steepness (degrees), 128x128 samples.
                const int N = 128;
                var bins = new int[edges.Length];
                int over = 0;
                float max = 0f;
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float deg = td.GetSteepness((x + 0.5f) / N, (y + 0.5f) / N);
                        if (deg > max) max = deg;
                        if (deg > agentSlope) over++;
                        for (int b = 0; b < edges.Length; b++) if (deg <= edges[b]) { bins[b]++; break; }
                    }
                var parts = new List<string>();
                int lo = 0;
                for (int b = 0; b < edges.Length; b++)
                {
                    if (bins[b] > 0) parts.Add($"{lo}-{edges[b]}:{100f * bins[b] / (N * N):0.0}%");
                    lo = edges[b];
                }
                sb.AppendLine($"       slopes {string.Join("  ", parts)}  max={max:0.0}  steeper than agentSlope {agentSlope}: {100f * over / (N * N):0.00}%");
            }
        }

        private static List<Vector3> SamplePoints()
        {
            var pts = new List<Vector3>();
            foreach (var d in Drivers())
            {
                try { if (d.body != null) pts.Add(d.body.position); } catch { }
            }
            var wb = Bounds();
            var rng = new System.Random(1234);
            if (wb != null)
            {
                for (int i = 0; i < 12; i++)
                {
                    var p = wb.centre + new Vector3((float)(rng.NextDouble() - 0.5) * wb.size.x * 0.9f, 0f,
                                                    (float)(rng.NextDouble() - 0.5) * wb.size.z * 0.9f);
                    pts.Add(p);
                }
            }
            var snapped = new List<Vector3>();
            foreach (var p in pts)
            {
                var probe = p;
                var t = Terrain.activeTerrain;
                if (t != null) probe.y = t.SampleHeight(p) + t.transform.position.y;
                if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 30f, -1)) snapped.Add(hit.position);
            }
            return snapped;
        }

        private static (Vector3 a, Vector3 b)? LongPair(List<Vector3> pts)
        {
            for (int i = 0; i < pts.Count; i++)
            {
                var b = pts[(i + pts.Count / 2) % pts.Count];
                if (Vector3.Distance(pts[i], b) >= 50f) return (pts[i], b);
            }
            return null;
        }

        private static void BenchmarkSection(StringBuilder sb)
        {
            var pts = SamplePoints();
            sb.AppendLine($"  points on navmesh: {pts.Count}");
            if (pts.Count < 2) return;
            var path = new NavMeshPath();
            var times = new List<double>();
            var sw = new Stopwatch();
            int runs = 0;
            for (int i = 0; i < pts.Count && runs < 12; i++)
            {
                var a = pts[i];
                var b = pts[(i + pts.Count / 2) % pts.Count];
                float straight = Vector3.Distance(a, b);
                if (straight < 50f) continue;
                runs++;
                sw.Restart();
                bool ok = NavMesh.CalculatePath(a, b, -1, path);
                double ms = sw.Elapsed.TotalMilliseconds;
                times.Add(ms);
                var corners = path.corners;
                float len = 0f;
                for (int c = 1; c < corners.Length; c++) len += Vector3.Distance(corners[c - 1], corners[c]);
                sb.AppendLine($"  {straight,6:0}m straight: ok={ok} {path.status} {ms:0.000}ms corners={corners.Length} length={len:0}m");
            }
            if (times.Count > 0)
            {
                times.Sort();
                sb.AppendLine($"  CalculatePath median={times[times.Count / 2]:0.000}ms max={times[^1]:0.000}ms over {times.Count} runs");
            }
        }

        private static void FilteredSection(StringBuilder sb)
        {
            sb.AppendLine($"  icall available: {NavQuery.Available}");
            if (!NavQuery.Available) return;
            var pts = SamplePoints().FindAll(p => !float.IsNaN(p.x) && !float.IsInfinity(p.x));
            int agentType = 0;
            var surfaces = NavMeshSurface.activeSurfaces;
            if (surfaces != null && surfaces.Count > 0) agentType = surfaces[0].agentTypeID;
            var costs = new float[NavQuery.AreaCount];
            for (int i = 0; i < costs.Length; i++) costs[i] = NavMesh.GetAreaCost(i);

            var plain = new NavMeshPath();
            var filtered = new NavMeshPath();
            var sw = new Stopwatch();
            int runs = 0, same = 0;
            for (int i = 0; i < pts.Count && runs < 8; i++)
            {
                var a = pts[i];
                var b = pts[(i + pts.Count / 2) % pts.Count];
                if (Vector3.Distance(a, b) < 50f) continue;
                runs++;
                bool ok1 = NavMesh.CalculatePath(a, b, -1, plain);
                sw.Restart();
                bool ok2 = NavQuery.CalculatePath(a, b, agentType, -1, costs, filtered);
                double ms = sw.Elapsed.TotalMilliseconds;
                int c1 = plain.corners.Length, c2 = filtered.corners.Length;
                if (ok1 == ok2 && c1 == c2 && plain.status == filtered.status) same++;
                sb.AppendLine($"  {Vector3.Distance(a, b),6:0}m  vanilla ok={ok1} {plain.status} corners={c1}  |  icall ok={ok2} {filtered.status} corners={c2} {ms:0.000}ms");
            }
            sb.AppendLine($"  identical results: {same}/{runs}");

            if (pts.Count >= 2)
            {
                var a = pts[0];
                var b = pts[pts.Count / 2];
                bool blocked = NavQuery.CalculatePath(a, b, agentType, ~1, costs, filtered);
                sb.AppendLine($"  mask without area 0 (Walkable): ok={blocked} {filtered.status} corners={filtered.corners.Length} (expect no path)");
                bool wrongAgent = NavQuery.CalculatePath(a, b, agentType + 12345, -1, costs, filtered);
                sb.AppendLine($"  unknown agent type: ok={wrongAgent} {filtered.status} (expect no path)");
            }
        }

        private static void BuildSection(StringBuilder sb, bool full)
        {
            var surfaces = NavMeshSurface.activeSurfaces;
            if (surfaces == null || surfaces.Count == 0) { sb.AppendLine("  no surface"); return; }
            var surf = surfaces[0];
            var settings = NavMesh.GetSettingsByID(surf.agentTypeID);
            if (surf.overrideVoxelSize) { settings.overrideVoxelSize = true; settings.voxelSize = surf.voxelSize; }
            if (surf.overrideTileSize) { settings.overrideTileSize = true; settings.tileSize = surf.tileSize; }

            Bounds bounds;
            if (full)
            {
                var wb = Bounds();
                if (wb == null) { sb.AppendLine("  no WorldBounds for full build"); return; }
                bounds = new Bounds(wb.centre, new Vector3(wb.size.x, 1000f, wb.size.z));
            }
            else
            {
                var pts = SamplePoints();
                var c = pts.Count > 0 ? pts[0] : Vector3.zero;
                bounds = new Bounds(c, new Vector3(200f, 400f, 200f));
            }

            var markups = new Il2CppSystem.Collections.Generic.List<NavMeshBuildMarkup>();
            var sources = new Il2CppSystem.Collections.Generic.List<NavMeshBuildSource>();
            var sw = Stopwatch.StartNew();
            NavMeshBuilder.CollectSources(bounds, surf.layerMask.value, surf.useGeometry, surf.defaultArea, markups, sources);
            double collectMs = sw.Elapsed.TotalMilliseconds;
            var shapes = new Dictionary<string, int>();
            for (int i = 0; i < sources.Count; i++)
            {
                string k = sources[i].shape.ToString();
                shapes[k] = shapes.TryGetValue(k, out int v) ? v + 1 : 1;
            }
            sb.AppendLine($"  bounds={bounds}  CollectSources: {sources.Count} sources ({string.Join(", ", shapes.Select(kv => $"{kv.Key} {kv.Value}"))}) in {collectMs:0.0}ms");

            sw.Restart();
            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            double buildMs = sw.Elapsed.TotalMilliseconds;
            sb.AppendLine($"  BuildNavMeshData: {(data != null ? "OK" : "null")} in {buildMs:0.0}ms (slope={settings.agentSlope} climb={settings.agentClimb} radius={settings.agentRadius})");
            if (data != null)
            {
                try { sb.AppendLine($"  built data bounds={data.sourceBounds}"); } catch { }
                UnityEngine.Object.Destroy(data);
            }
        }

        /// <summary>Which vehicle a driver belongs to (matched by rigidbody), who controls it, and its driving state.</summary>
        private static string Identify(DriverAI d)
        {
            if (d == null) return "driver gone";
            var parts = new List<string>();
            Vector3 pos = Vector3.zero;
            try
            {
                var body = d.body;
                if (body != null) pos = body.position;
                Sprocket.Vehicles.VehicleBehaviour match = null;
                var all = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Sprocket.Vehicles.VehicleBehaviour>());
                if (body != null && all != null)
                    foreach (var o in all)
                    {
                        var vb = o.TryCast<Sprocket.Vehicles.VehicleBehaviour>();
                        if (vb != null && vb.Rigidbody != null && vb.Rigidbody.Pointer == body.Pointer) { match = vb; break; }
                    }
                if (match == null) parts.Add("vehicle=? (no VehicleBehaviour with this rigidbody)");
                else parts.Add($"control={match.ControlType} team={match.ID.TeamID} flags={match.Flags}");
            }
            catch (Exception e) { parts.Add($"vehicle lookup failed: {e.GetType().Name}"); }

            try
            {
                var task = d.CurrentTask;
                parts.Add($"task={(task == null ? "none" : task.Name)}");
            }
            catch { parts.Add("task=?"); }
            try { parts.Add($"immobilized={d.immobilized}"); } catch { }
            try
            {
                var dest = d.destination;
                parts.Add($"pos={pos.ToString("F0")} dest={dest.ToString("F0")} ({Vector3.Distance(pos, dest):0}m)");
                bool onMesh = NavMesh.SamplePosition(pos, out NavMeshHit h, 5f, -1);
                parts.Add(onMesh ? $"onNavmesh({Vector3.Distance(pos, h.position):0.0}m)" : "OFF NAVMESH (>5 m)");
            }
            catch { }
            return string.Join("  ", parts);
        }

        private static void PathSection(StringBuilder sb)
        {
            var all = PathTiming.Stats.Values.ToList();
            if (all.Count == 0) { sb.AppendLine("  no path computations recorded yet"); return; }
            float now = Time.time;
            int calls = 0, fails = 0, flags = 0; double total = 0, max = 0;
            foreach (var s in all)
            {
                float span = Math.Max(1f, now - s.First);
                sb.AppendLine($"  {s.Name,-28} calls={s.Calls,5} rate={s.Calls / span,6:0.00}/s fails={s.Fails} offPath={s.FlagCalls} meanShift={(s.ShiftCount > 0 ? s.ShiftSum / s.ShiftCount : 0),6:0.0}m mean={s.TotalMs / Math.Max(1, s.Calls):0.000}ms max={s.MaxMs:0.000}ms corners/path={(double)s.CornerSum / Math.Max(1, s.Calls):0.0}");
                sb.AppendLine($"      {Identify(s.Driver)}");
                calls += s.Calls; fails += s.Fails; flags += s.FlagCalls; total += s.TotalMs; if (s.MaxMs > max) max = s.MaxMs;
            }
            float window = Math.Max(1f, now - all.Min(s => s.First));
            sb.AppendLine($"  TOTAL {all.Count} drivers over {window:0}s: {calls} paths = {calls / window:0.00}/s, offPath-triggered {flags}, fails {fails}, CPU {total:0.0}ms total = {total / window:0.000}ms per second, worst single {max:0.000}ms");
        }
    }
}
