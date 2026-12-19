using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// AI tanks on roads: the navmesh path's corners cut across and hug the road edges, so drivers weave between them and
    /// drop into the ditch. Stretches of a path that run along a road are resampled onto the road's centreline, with corners
    /// evenly spaced, so the driver sees a smooth line with small steering angles (no braking, no pivot turns).
    /// The path's ends stay where they were; a tank joining the road merges onto the centreline over the first spacing.
    /// </summary>
    internal static class RoadFollow
    {
        public static int Paths, Snapped;
        public static bool last; // whether the last Smooth put the path on a road
        private const float Sample = 2f;      // metres between test points along the original path
        private const float MinRun = 16f;     // shorter road stretches are left alone (crossings)

        public static Vector3[] Smooth(Vector3[] corners)
        {
            var roads = Roads.Current;
            last = false;
            if (roads == null || corners == null || corners.Length < 2) return corners;
            float spacing = Math.Max(4f, Plugin.AiRoadSpacing.Value);
            float reach = Roads.HalfWidth + 3f;

            // Dense samples of the original path, each marked on-road (with its centreline point) or not.
            var pts = new List<(Vector3 p, bool on, Vector3 c)>();
            for (int i = 0; i < corners.Length - 1; i++)
            {
                Vector3 a = corners[i], b = corners[i + 1];
                float len = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                int n = Math.Max(1, (int)Math.Ceiling(len / Sample));
                for (int k = 0; k < n; k++)
                {
                    var p = Vector3.Lerp(a, b, k / (float)n);
                    bool on = roads.Query(p.x, p.z, reach, out _, out float level);
                    pts.Add((p, on, on ? new Vector3(roads.LastPoint.x, Math.Max(level, p.y), roads.LastPoint.y) : p));
                }
            }
            pts.Add((corners[^1], false, corners[^1]));

            var outp = new List<Vector3> { corners[0] };
            bool any = false;
            int idx = 1;
            while (idx < pts.Count - 1)
            {
                if (!pts[idx].on) { if (IsCorner(corners, pts[idx].p)) outp.Add(pts[idx].p); idx++; continue; }
                int end = idx;
                while (end < pts.Count - 1 && pts[end].on) end++;
                float runLen = (end - idx) * Sample;
                if (runLen < MinRun)
                {
                    for (int k = idx; k < end; k++) if (IsCorner(corners, pts[k].p)) outp.Add(pts[k].p);
                    idx = end;
                    continue;
                }
                // Centreline points every 'spacing' metres along the run, the run's last one included.
                any = true;
                float acc = spacing; // first centreline corner one spacing in: the merge
                Vector3 prev = pts[idx].c;
                for (int k = idx; k < end; k++)
                {
                    var c = pts[k].c;
                    acc += Vector2.Distance(new Vector2(prev.x, prev.z), new Vector2(c.x, c.z));
                    prev = c;
                    if (acc >= spacing || k == end - 1) { outp.Add(c); acc = 0f; }
                }
                idx = end;
            }
            outp.Add(corners[^1]);
            Paths++;
            if (!any) { last = false; return corners; }
            Snapped++; last = true;
            if (!Plugin.AiRoadFollow.Value) return corners; // measured, not changed
            // Drop corners closer than a metre to the previous one (the driver would spin on them).
            var clean = new List<Vector3> { outp[0] };
            for (int i = 1; i < outp.Count; i++)
                if (i == outp.Count - 1 || Vector2.Distance(new Vector2(outp[i].x, outp[i].z), new Vector2(clean[^1].x, clean[^1].z)) > 1f) clean.Add(outp[i]);
            return Simplify(clean, 0.6f).ToArray();
        }


        // ---------------------------------------------------------------- look-ahead
        // Drivers on a road path aim at a point down the centreline, not at the next corner a few metres off: aiming
        // close makes them over-correct and sway. The target corner moves on as the tank does, further when faster.
        private static readonly Dictionary<IntPtr, Vector3[]> roadPaths = new();

        public static void Mark(Sprocket.ArtificialIntelligence.DriverAI d, Vector3[] corners, bool road)
        {
            if (road) roadPaths[d.Pointer] = corners; else roadPaths.Remove(d.Pointer);
        }

        public static bool IsRoad(Sprocket.ArtificialIntelligence.DriverAI d) => roadPaths.ContainsKey(d.Pointer);
        public static void Reset() { roadPaths.Clear(); nextSample.Clear(); Paths = Snapped = 0; }

        public static void LookAhead(Sprocket.ArtificialIntelligence.DriverAI d)
        {
            if (!Plugin.AiRoadFollow.Value || !roadPaths.TryGetValue(d.Pointer, out var c)) return;
            var live = d.pathCorners;
            if (live == null || live.Length != c.Length) { roadPaths.Remove(d.Pointer); return; }
            var body = d.body;
            if (body == null) return;
            int i = d.nextCornerIndex;
            if (i < 1 || i >= c.Length - 1) return;
            Vector3 pos = body.position;
            float speed = new Vector2(body.velocity.x, body.velocity.z).magnitude;
            float look = Math.Clamp(Plugin.AiRoadLookAhead.Value + speed * 1.2f, 6f, 40f);
            // Nearest point on the path around the current corner, then 'look' metres on from it.
            int seg = Math.Max(0, i - 1);
            float bestD = float.MaxValue; int bestSeg = seg; float bestT = 0f;
            for (int s = Math.Max(0, i - 2); s < Math.Min(c.Length - 1, i + 3); s++)
            {
                Vector2 a = new(c[s].x, c[s].z), b = new(c[s + 1].x, c[s + 1].z), p = new(pos.x, pos.z);
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                float dd = (a + ab * t - p).sqrMagnitude;
                if (dd < bestD) { bestD = dd; bestSeg = s; bestT = t; }
            }
            float left = look - Vector2.Distance(new Vector2(c[bestSeg].x, c[bestSeg].z), new Vector2(c[bestSeg + 1].x, c[bestSeg + 1].z)) * (1f - bestT);
            int target = bestSeg + 1;
            while (left > 0f && target < c.Length - 1)
            {
                left -= Vector2.Distance(new Vector2(c[target].x, c[target].z), new Vector2(c[target + 1].x, c[target + 1].z));
                target++;
            }
            if (target <= i) return;
            // Vanilla re-paths when the tank strays from the segment into its target corner: that segment now starts at
            // the tank's own point on the path, so skipping ahead never reads as straying (no stop and re-path).
            Vector3 a0 = c[bestSeg], b0 = c[bestSeg + 1];
            live[target - 1] = Vector3.Lerp(a0, b0, bestT);
            d.nextCornerIndex = target;
        }

        // ---------------------------------------------------------------- telemetry
        private static readonly Dictionary<IntPtr, float> nextSample = new();
        private static int samples, inDitch, pivots, slow, slowAll;
        private static double offSum; private static float offMax, speedSum, lastLog;

        public static void Measure(Sprocket.ArtificialIntelligence.DriverAI d)
        {
            var roads = Roads.Current;
            if (roads == null || !roadPaths.ContainsKey(d.Pointer) || d.body == null) return;
            float now = Time.time;
            if (nextSample.TryGetValue(d.Pointer, out float t) && now < t) return;
            nextSample[d.Pointer] = now + 1f;
            var p = d.body.position;
            float v = new Vector2(d.body.velocity.x, d.body.velocity.z).magnitude;
            if (v < 2f) { slowAll++; return; } // standing or creeping: not road driving
            var lc = d.pathCorners; int ci = d.nextCornerIndex;
            if (lc == null || ci < 0 || ci >= lc.Length || !roads.Query(lc[ci].x, lc[ci].z, 0.5f, out _, out _)) return; // heading for an off-road corner: not road driving
            if (!roads.Query(p.x, p.z, 30f, out float off, out _)) off = 30f;
            samples++; offSum += off; offMax = Math.Max(offMax, off); speedSum += v;
            if (off > Roads.HalfWidth) inDitch++;
            if (d.movementState == Sprocket.ArtificialIntelligence.DriverAI.MovementState.StopAndRotate) pivots++;
            if (v < 1.5f) slow++;
            if (now - lastLog > 20f && samples > 0)
            {
                lastLog = now;
                Plugin.Logger.LogInfo($"Road driving: {samples} samples, centreline offset mean {offSum / samples:0.0} m max {offMax:0.0} m, off the road {100f * inDitch / samples:0}%, pivot turns {100f * pivots / samples:0}%, {slowAll} slow samples skipped, mean speed {speedSum / samples * 3.6f:0} km/h ({Snapped}/{Paths} paths on roads, {RoadColumn.Stats()}, {MoveOrders.Ordered} rally orders, {Suppressed} re-paths cancelled); {ReverseLock.Stats()}");
                samples = inDitch = pivots = slow = slowAll = 0; offSum = 0; offMax = speedSum = 0f;
            }
        }


        // ---------------------------------------------------------------- passed corners
        // The driver only moves on to the next corner once it is within reach of the current one. A tank that passes a
        // corner a few metres wide then has it behind: it stops, pivots or reverses back to it. A corner the tank is past
        // along the path (its position projects beyond the corner onto the next segment, close to that segment) counts
        // as reached.
        public static int Passed;
        public static void PassCorners(Sprocket.ArtificialIntelligence.DriverAI d)
        {
            var c = d.pathCorners;
            if (c == null || d.body == null) return;
            int i = d.nextCornerIndex;
            Vector3 pos = d.body.position; Vector2 p = new(pos.x, pos.z);
            while (i >= 1 && i < c.Length - 1)
            {
                Vector2 a = new(c[i].x, c[i].z), b = new(c[i + 1].x, c[i + 1].z), ab = b - a;
                if (ab.sqrMagnitude < 1e-4f) { i++; continue; }
                float t = Vector2.Dot(p - a, ab) / ab.sqrMagnitude;
                float off = (a + ab * Mathf.Clamp01(t) - p).magnitude;
                if (t <= 0f || off > 8f) break;
                i++; Passed++;
            }
            if (i != d.nextCornerIndex) d.nextCornerIndex = i;
        }

        // Vanilla reverses when the steer point is under 10 m away and over 120° off the nose. A path corner left close
        // behind the tank (it drifted wide of the road and never passed the corner) therefore makes it reverse along the
        // road toward the enemy. While the destination is far, such a corner is skipped instead; reversing stays allowed.
        public static int BehindSkipped;
        public static void SkipBehind(Sprocket.ArtificialIntelligence.DriverAI d)
        {
            var c = d.pathCorners;
            if (c == null || d.body == null) return;
            var fwd = d.body.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) return;
            Vector3 pos = d.body.position;
            var dest = c[c.Length - 1];
            if (new Vector2(dest.x - pos.x, dest.z - pos.z).magnitude < Math.Max(30f, d.maxReverseDistance + 10f)) return;
            int i = d.nextCornerIndex, start = i;
            while (i >= 1 && i < c.Length - 1)
            {
                var to = c[i] - pos; to.y = 0f;
                if (to.magnitude > 14f || Vector3.Angle(fwd, to) < 100f) break;
                i++;
            }
            if (i != start) { d.nextCornerIndex = i; BehindSkipped += i - start; }
        }
        // ---------------------------------------------------------------- re-path guard
        // Vanilla flags a re-path when the tank's predicted position (velocity × prediction time ahead) is over 10 m from
        // the line through its current path segment. Along a curving road that fires on every bend, though the tank is on
        // its path: the flag is cleared while the tank is within a few metres of the road path.
        public static int Suppressed;
        public static void Guard(Sprocket.ArtificialIntelligence.DriverAI d)
        {
            if (!Plugin.AiRoadFollow.Value || !d.pathRecomputeRequired || !roadPaths.TryGetValue(d.Pointer, out var c)) return;
            var live = d.pathCorners;
            if (live == null || live.Length != c.Length || d.body == null) return;
            int i = d.nextCornerIndex;
            if (i < 1 || i >= c.Length) return;
            Vector3 pos = d.body.position;
            Vector2 p = new(pos.x, pos.z);
            float best = float.MaxValue;
            for (int s = Math.Max(0, i - 3); s < Math.Min(c.Length - 1, i + 3); s++)
            {
                Vector2 a = new(c[s].x, c[s].z), b = new(c[s + 1].x, c[s + 1].z), ab = b - a;
                float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                best = Math.Min(best, (a + ab * t - p).magnitude);
            }
            if (best < 5f) { d.pathRecomputeRequired = false; Suppressed++; }
        }

        /// <summary>Douglas–Peucker: centreline points that sit within tol of a straight line are dropped.</summary>
        private static List<Vector3> Simplify(List<Vector3> pts, float tol)
        {
            if (pts.Count < 3) return pts;
            var keep = new bool[pts.Count]; keep[0] = keep[^1] = true;
            var stack = new Stack<(int, int)>(); stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                Vector2 A = new(pts[a].x, pts[a].z), B = new(pts[b].x, pts[b].z), AB = B - A;
                float best = 0f; int bi = -1;
                for (int k = a + 1; k < b; k++)
                {
                    Vector2 P = new(pts[k].x, pts[k].z);
                    float t = AB.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(P - A, AB) / AB.sqrMagnitude) : 0f;
                    float dd = (A + AB * t - P).magnitude;
                    if (dd > best) { best = dd; bi = k; }
                }
                if (bi >= 0 && best > tol) { keep[bi] = true; stack.Push((a, bi)); stack.Push((bi, b)); }
            }
            var o = new List<Vector3>();
            for (int k = 0; k < pts.Count; k++) if (keep[k]) o.Add(pts[k]);
            return o;
        }
        private static bool IsCorner(Vector3[] corners, Vector3 p)
        {
            foreach (var c in corners) if ((c - p).sqrMagnitude < 0.01f) return true;
            return false;
        }
    }
}
