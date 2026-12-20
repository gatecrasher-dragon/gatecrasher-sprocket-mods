using System;
using HarmonyLib;
using Sprocket.ArtificialIntelligence;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace BattleOverhaul
{
    /// <summary>
    /// Replaces DriverAI.TryComputePath: builds the slope-band navmesh on the battle's first path request, then routes
    /// each tank with its own area mask and costs (ClimbProfile). A route that climbs a sustained leg steeper than the
    /// tank can drive up is retried with the strict mask. Falls back to vanilla when our query finds nothing.
    /// </summary>
    internal static class SlopeRouting
    {
        public static int Routed, StrictRetries, SteepKept, Fallbacks, Recovered;
        public static double TotalMs;
        private static int sceneHandle = int.MinValue;
        private static bool buildTried;
        public static string BuildReport = "";

        private const float Sample = 2f;        // grade sample spacing along a leg (m)
        private const float Baseline = 4f;      // grade measured over this run (m)
        private const float SustainedRun = 6f;  // a too-steep stretch shorter than this is ignored (momentum, bumps)

        public static void Patch(Harmony h)
        {
            var m = AccessTools.Method(typeof(DriverAI), nameof(DriverAI.TryComputePath));
            h.Patch(m, prefix: new HarmonyMethod(typeof(SlopeRouting), nameof(Prefix)) { priority = Priority.Low });
            h.Patch(AccessTools.Method(typeof(DriverAI), nameof(DriverAI.Step)), prefix: new HarmonyMethod(typeof(SlopeRouting), nameof(StepPrefix)), postfix: new HarmonyMethod(typeof(SlopeRouting), nameof(StepPostfix)));
        }

        /// <summary>Call on scene changes (also done lazily from the prefix).</summary>
        public static void SceneCheck()
        {
            int handle = SceneManager.GetActiveScene().handle;
            if (handle == sceneHandle) return;
            sceneHandle = handle;
            buildTried = false;
            SlopeNav.Reset();
            ClimbProfile.Reset();
            RoadPreference.Reset();
            RoadFollow.Reset();
            ReverseLock.Reset();
            Routed = StrictRetries = SteepKept = Fallbacks = Recovered = 0; Escaped = EscapeFailed = StandIns = Chained = escapeTold = 0; standIn.Clear(); ReachMap.Reset();
            whyCount = 0;
            TotalMs = 0;
            BuildReport = "";
        }

        /// <summary>
        /// Build the battle's navmesh now (generated maps call this right after replacing the terrain). bakeTrusted =
        /// false: the map's baked navmesh describes other terrain, so it must not referee sources. Without slope
        /// routing a plain rebuild is still needed, or the AI would path on the old terrain's navmesh.
        /// </summary>
        public static void BuildNow(bool bakeTrusted)
        {
            SceneCheck();
            buildTried = true;
            SlopeNav.BakeTrusted = bakeTrusted;
            BuildReport = SlopeNav.Enable(Plugin.SlopeNavStep.Value, Plugin.SlopeRoutingOn.Value);
            Plugin.Logger.LogInfo($"Navmesh built now (scene handle {sceneHandle}, bake trusted {bakeTrusted}):\n" + BuildReport);
        }

        private static void StepPrefix(DriverAI __instance) { try { ReachMap.Pump(); } catch (Exception e) { ReachMap.Abort(); Plugin.Logger.LogWarning("Reach map: " + e.Message); } try { RoadFollow.Measure(__instance); } catch { } try { if (Plugin.AiPassCorners.Value) { RoadFollow.PassCorners(__instance); RoadFollow.SkipBehind(__instance); } } catch { } try { ReverseLock.Before(__instance); } catch { } }
        private static void StepPostfix(DriverAI __instance) { try { ReverseLock.After(__instance); } catch { } try { if (!ReverseLock.PathRanOut(__instance)) RoadFollow.Guard(__instance); } catch { } }

        // Debug: why drivers re-path (the first 40 per battle): where the tank is against the path it had.
        private static int whyCount;
        internal static void WhyRepath(DriverAI d, Vector3 start, Vector3 dest)
        {
            if (whyCount >= 40) return;
            try
            {
                var old = d.pathCorners;
                if (old == null || old.Length < 2) return;
                whyCount++;
                int i = d.nextCornerIndex;
                float best = float.MaxValue;
                for (int s = 0; s < old.Length - 1; s++)
                {
                    Vector2 a = new(old[s].x, old[s].z), b = new(old[s + 1].x, old[s + 1].z), p = new(start.x, start.z), ab = b - a;
                    float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                    best = Math.Min(best, (a + ab * t - p).magnitude);
                }
                var od = d.destination;
                Plugin.Logger.LogInfo($"Re-path {whyCount}: corner {i}/{old.Length}, {best:0.0} m off old path, destination moved {Vector3.Distance(od, dest):0.0} m, recomputeFlag {d.pathRecomputeRequired}, road path {RoadFollow.IsRoad(d)}, maxDist {DriverAI.MaxDistanceFromComputedPath}");
            }
            catch { }
        }

        private static bool Prefix(DriverAI __instance, Vector3 start, Vector3 destination, ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;   // an earlier prefix (AI Overhaul: passive tanks) already declined the path
            if (!Plugin.SlopeRoutingOn.Value) return true;
            WhyRepath(__instance, start, destination);
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                SceneCheck();
                if (!buildTried && Plugin.SlopeRoutingOn.Value)
                {
                    buildTried = true;
                    BuildReport = SlopeNav.Enable(Plugin.SlopeNavStep.Value, true);
                    Plugin.Logger.LogInfo("Slope navmesh built for this battle:\n" + BuildReport);
                }
                if (!SlopeNav.Active || !NavQuery.Available) return true;

                var path = __instance.path;
                if (path == null) return true;
                var prof = ClimbProfile.For(__instance);
                var costs = RoadPreference.Costs(__instance, prof.Costs);
                int agent = SlopeNav.AgentTypeID;

                bool ok = NavQuery.CalculatePath(start, destination, agent, prof.Mask, costs, path) && path.status != NavMeshPathStatus.PathInvalid;
                bool offMesh = false;
                if (!ok)
                {
                    // A tank that slid off the navmesh (onto a slope the build left out) gets no path from where it
                    // stands, ever. Route from the nearest navmesh point instead; the tank drives straight to it first.
                    if (!SnapToMesh(start, agent, prof.Mask, out var s)) s = start;
                    var d = SnapToMesh(destination, agent, prof.Mask, out var ds) ? ds : destination;
                    if ((s - start).sqrMagnitude > 0.25f || (d - destination).sqrMagnitude > 0.25f)
                    {
                        ok = NavQuery.CalculatePath(s, d, agent, prof.Mask, costs, path) && path.status != NavMeshPathStatus.PathInvalid;
                        offMesh = ok;
                    }
                    if (!ok) { Fallbacks++; Why("no path", __instance, start, destination, s, d); return true; }
                }
                var corners = path.corners;
                if (offMesh)
                {
                    Recovered++;
                    var withStart = new Vector3[corners.Length + 1];
                    withStart[0] = start;
                    Array.Copy(corners, 0, withStart, 1, corners.Length);
                    __instance.pathCorners = withStart;
                    __instance.nextCornerIndex = 1;
                    __instance.destination = destination;
                    __instance.pathRecomputeRequired = false;
                    __result = true;
                    Routed++;
                    return false;
                }
                if (prof.StrictMask != prof.Mask && ClimbsTooSteep(corners, prof.ClimbDeg))
                {
                    if (NavQuery.CalculatePath(start, destination, agent, prof.StrictMask, costs, path) && path.status != NavMeshPathStatus.PathInvalid)
                    {
                        StrictRetries++;
                        corners = path.corners;
                    }
                    else
                    {
                        // No way around: keep the lenient route (vanilla would have sent it there anyway).
                        SteepKept++;
                        NavQuery.CalculatePath(start, destination, agent, prof.Mask, costs, path);
                        corners = path.corners;
                    }
                }
                if (corners == null || corners.Length < 2) { Fallbacks++; Why($"{corners?.Length ?? 0} corners, status {path.status}", __instance, start, destination, start, destination); return true; }

                if (Plugin.AiPocketEscape.Value && path.status == NavMeshPathStatus.PathPartial && new Vector2(corners[corners.Length - 1].x - destination.x, corners[corners.Length - 1].z - destination.z).magnitude > 40f)
                {
                    string nm = "?"; try { nm = __instance.body.transform.root.name; } catch { }
                    var esc = Escape(start, destination, corners, agent, prof.Mask, costs, path, nm);
                    if (esc != null && esc.Length >= 2) corners = esc;
                }
                corners = RoadFollow.Smooth(corners);
                RoadFollow.Mark(__instance, corners, RoadFollow.last);
                __instance.pathCorners = corners;
                __instance.nextCornerIndex = 1;
                __instance.destination = destination;
                __instance.pathRecomputeRequired = false;
                __result = true;
                Routed++;
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Slope routing: {e.GetType().Name}: {e.Message}; vanilla path used.");
                Fallbacks++;
                return true;
            }
            finally { TotalMs += t0.Elapsed.TotalMilliseconds; }
        }

        // A tank in a navmesh pocket cut off from its destination gets a partial path that ends where it stands, so it
        // never moves. Try all areas first, then navmesh points on rings 15–50 m around it with a complete path onward:
        // the tank drives straight to that point (it got into the pocket, so it can usually get out), then follows the path.
        public static int Escaped, EscapeFailed, StandIns, Chained; private static int escapeTold;
        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
        private static readonly System.Collections.Generic.Dictionary<long, Vector3> standIn = new();
        private static Vector3[] Escape(Vector3 start, Vector3 dest, Vector3[] first, int agent, int mask, float[] costs, NavMeshPath path, string name)
        {
            Vector3[] found = null; string how = ""; Vector3 end = first[first.Length - 1];
            // A long query over a fine navmesh runs out of search nodes and returns a partial path that stops short. Chain
            // queries: from each partial end on toward the destination, while every leg gets at least 30 m closer.
            {
                var legs = new System.Collections.Generic.List<Vector3>(first); var cur = end; int n = 0;
                while (n++ < 10 && NavQuery.CalculatePath(cur, dest, agent, mask, costs, path) && path.corners.Length >= 2)
                {
                    var c = path.corners; var e = c[c.Length - 1];
                    bool complete = path.status == NavMeshPathStatus.PathComplete;
                    if (!complete && Flat(e - dest) > Flat(cur - dest) - 30f) break;
                    for (int k = 1; k < c.Length; k++) legs.Add(c[k]);
                    cur = e;
                    if (complete) { found = legs.ToArray(); how = $"chained {n + 1} queries"; Chained++; break; }
                }
            }
            if (found == null && NavQuery.CalculatePath(start, dest, agent, -1, costs, path) && path.status == NavMeshPathStatus.PathComplete) { found = path.corners; how = "all areas"; }
            bool pocket = new Vector2(end.x - start.x, end.z - start.z).magnitude < 25f;
            for (float r = 15f; found == null && pocket && r <= 50f; r += 17.5f)
                for (int a = 0; a < 12 && found == null; a++)
                {
                    float ang = a * Mathf.PI / 6f;
                    var q = start + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                    if (!NavMesh.SamplePosition(q, out NavMeshHit h, 6f, mask) || float.IsInfinity(h.position.x)) continue;
                    if (!NavQuery.CalculatePath(h.position, dest, agent, mask, costs, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    var c = path.corners; found = new Vector3[c.Length + 1]; found[0] = start; Array.Copy(c, 0, found, 1, c.Length);
                    how = $"via a point {r:0} m away";
                }
            // Destination cut off (inside dense forest, which is deliberately not walkable, or an enclosed patch): drive
            // to the nearest point around it that this tank can reach. Remembered per destination, so re-paths cost one query.
            if (found == null)
            {
                long key = ((long)Mathf.RoundToInt(dest.x / 5f) << 32) ^ (uint)Mathf.RoundToInt(dest.z / 5f);
                if (standIn.TryGetValue(key, out var sIn) && NavQuery.CalculatePath(start, sIn, agent, mask, costs, path) && path.status == NavMeshPathStatus.PathComplete)
                { found = path.corners; how = $"remembered stand-in {(sIn - dest).magnitude:0} m from the destination"; }
                for (float r = 20f; found == null && r <= 300f; r = r < 40f ? r + 20f : r * 1.6f)
                    for (int a = 0; a < 16 && found == null; a++)
                    {
                        float ang = a * Mathf.PI / 8f;
                        var q = dest + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                        if (!NavMesh.SamplePosition(q, out NavMeshHit h, 8f, mask) || float.IsInfinity(h.position.x)) continue;
                        if (!NavQuery.CalculatePath(start, h.position, agent, mask, costs, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                        found = path.corners; standIn[key] = h.position;
                        how = $"stand-in {(h.position - dest).magnitude:0} m from the destination";
                    }
                if (found != null) StandIns++;
            }
            if (found == null) EscapeFailed++; else Escaped++;
            if (found == null) ReachMap.Request(start, dest, agent, mask, costs);
            if (escapeTold < 12)
            {
                escapeTold++;
                // Where the navmesh breaks along the straight line from the partial path's end to the destination.
                var sb = new System.Text.StringBuilder();
                Vector3 dir = dest - end; dir.y = 0f; float len = dir.magnitude; dir /= Math.Max(len, 1f);
                for (float t = 0f; t <= len && sb.Length < 400; t += 5f)
                {
                    var q = end + dir * t; if (Terrain.activeTerrain != null) q.y = Terrain.activeTerrain.SampleHeight(q);
                    bool m = NavMesh.SamplePosition(q, out NavMeshHit h1, 4f, mask), any = NavMesh.SamplePosition(q, out NavMeshHit h2, 4f, -1);
                    sb.Append(m ? '#' : any ? 'a' : '.');
                }
                // The first navmesh edge on that line, the destination side's own reach back toward the tank, and what
                // stands at both: a blocker ring (hedgerow, wall, house row) shows up as colliders there.
                if (NavMesh.Raycast(end, dest, out NavMeshHit edge, mask)) sb.Append($"; first edge at ({edge.position.x:0},{edge.position.z:0}){Near(edge.position)}");
                // 1 m profile across the first 40 m: navmesh within 0.6 m (any area), ground slope and what the ground is.
                sb.Append("; profile");
                bool wasOn = true;
                for (float t = 0f; t <= Math.Min(len, 40f); t += 1f)
                {
                    var q = end + dir * t;
                    bool on = NavMesh.SamplePosition(q, out NavMeshHit hp, 0.6f, -1);
                    if (on == wasOn && t > 0f && t % 5f != 0f) continue;
                    wasOn = on;
                    string g = "no ground";
                    if (Physics.Raycast(new Vector3(q.x, q.y + 60f, q.z), Vector3.down, out RaycastHit rh, 200f, ~0, QueryTriggerInteraction.Ignore))
                        g = $"y {rh.point.y:0.0} slope {Vector3.Angle(rh.normal, Vector3.up):0} {rh.collider.name}";
                    sb.Append($" | {t:0} m {(on ? "mesh a" + hp.mask : "NO MESH")} {g}");
                }
                if (NavQuery.CalculatePath(dest, start, agent, mask, costs, path) && path.corners.Length > 0)
                {
                    var back = path.corners[path.corners.Length - 1];
                    sb.Append($"; from the destination {path.status}, {path.corners.Length} corners, ends ({back.x:0},{back.z:0}){Near(back)}");
                }
                Plugin.Logger.LogInfo($"Pocket escape {escapeTold} ({name}) at ({start.x:0},{start.z:0}), destination ({dest.x:0},{dest.z:0}) {(dest - start).magnitude:0} m, partial end ({end.x:0},{end.z:0}) {(end - start).magnitude:0} m away: {(found != null ? how : pocket ? "no way out found" : "unreachable")}; line end to destination every 5 m (# mask, a other area, . none): {sb}");
            }
            return found;
        }

        private static string Near(Vector3 p)
        {
            var sb = new System.Text.StringBuilder(" near:");
            int n = 0;
            foreach (var c in Physics.OverlapSphere(p, 8f))
            {
                if (c == null || c is TerrainCollider) continue;
                if (++n > 5) { sb.Append(" …"); break; }
                sb.Append($" {c.transform.root.name}/{c.name}");
            }
            if (n == 0) sb.Append(" nothing");
            return sb.ToString();
        }

        /// <summary>Nearest navmesh point of the given areas within 25 m (agentType is unused by SamplePosition's mask overload:
        /// our build replaces the map's data for the same agent type).</summary>
        private static bool SnapToMesh(Vector3 p, int agentType, int mask, out Vector3 on)
        {
            on = p;
            if (NavMesh.SamplePosition(p, out NavMeshHit h, 25f, mask) && !float.IsInfinity(h.position.x)) { on = h.position; return true; }
            // A query from inside a hole (the tank's own obstacle cut, or a strip the build left out) can come back
            // "found" with no position. Sample a ring around the point instead and take the nearest hit.
            float best = float.MaxValue;
            for (float r = 6f; r <= 18f; r += 6f)
                for (int a = 0; a < 8; a++)
                {
                    float ang = a * Mathf.PI / 4f;
                    var q = p + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                    if (!NavMesh.SamplePosition(q, out NavMeshHit hq, 8f, mask) || float.IsInfinity(hq.position.x)) continue;
                    float d = (hq.position - p).sqrMagnitude;
                    if (d < best) { best = d; on = hq.position; }
                }
            return best < float.MaxValue;
        }

        /// <summary>True when the route climbs a stretch of at least SustainedRun metres steeper than maxDeg.</summary>
        public static bool ClimbsTooSteep(Vector3[] corners, float maxDeg)
        {
            float maxRise = Mathf.Tan(maxDeg * Mathf.Deg2Rad) * Baseline;
            for (int k = 1; k < corners.Length; k++)
            {
                var a = corners[k - 1]; var b = corners[k];
                var flat = new Vector2(b.x - a.x, b.z - a.z);
                float len = flat.magnitude;
                if (len < Baseline) continue;
                var dir = flat / len;
                float run = 0f;
                for (float d = 0f; d + Baseline <= len; d += Sample)
                {
                    if (!SlopeNav.GroundHeight(a.x + dir.x * d, a.z + dir.y * d, out float h0) ||
                        !SlopeNav.GroundHeight(a.x + dir.x * (d + Baseline), a.z + dir.y * (d + Baseline), out float h1)) { run = 0f; continue; }
                    if (h1 - h0 > maxRise) { run += Sample; if (run >= SustainedRun) return true; }
                    else run = 0f;
                }
            }
            return false;
        }

        private static void Why(string what, DriverAI d, Vector3 start, Vector3 dest, Vector3 s, Vector3 ds)
        {
            if (Fallbacks > 6) return;
            string name = "?";
            try { name = d.body != null ? d.body.transform.root.name : "?"; } catch { }
            bool onS = NavMesh.SamplePosition(start, out var hs, 3f, -1), onD = NavMesh.SamplePosition(dest, out var hd, 3f, -1);
            Plugin.Logger.LogInfo($"Slope routing fallback {Fallbacks} ({name}): {what}; start {start} (navmesh {(onS ? hs.position.ToString() + " area " + hs.mask : "none")}), dest {dest} (navmesh {(onD ? hd.position.ToString() + " area " + hd.mask : "none")}), snapped {s} -> {ds}, {(dest - start).magnitude:0} m");
        }

        public static string Summary() =>
            $"slope routing: {Routed} routed ({RoadFollow.Snapped} of {RoadFollow.Paths} put on road centrelines; {StrictRetries} rerouted around too-steep climbs, {SteepKept} kept a steep climb: no way around), " +
            $"{Recovered} from off the navmesh, {Escaped} around cut-off areas ({Chained} by chained queries, {StandIns} to a stand-in near the destination, {EscapeFailed} failed), {Fallbacks} vanilla fallbacks, {TotalMs:0.0} ms total" +
            (RoadPreference.Uses.Count > 0 ? $"; road moods {string.Join(", ", System.Linq.Enumerable.Select(RoadPreference.Uses, kv => kv.Key + " " + kv.Value))}" : "");
    }
}
