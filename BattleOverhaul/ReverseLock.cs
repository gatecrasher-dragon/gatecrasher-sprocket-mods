using System;
using Sprocket.ArtificialIntelligence;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Vanilla DriverAI.Step drives backwards when (ForceReverse or PreferReverse) or, with reverse allowed, when
    /// (destination nearer than maxReverseDistance OR the steering point nearer than 10 m) and the steering point is more
    /// than reverseAngle off the nose. On a path whose corners are under 10 m apart the second clause holds at every
    /// corner once the tank's rear faces along the path: it turns round and reverses the whole way. While the
    /// destination is farther than maxReverseDistance, reverse is switched off for that step (forced reverse still works).
    /// </summary>
    internal static class ReverseLock
    {
        private static DriverAI held;
        public static int Blocked, FarReverse, Moving;
        private static DriverAI turnHeld;
        public static int TurnedRound;
        // Automatic reverse only when blocked (AIOverhaul's tactics ask for reverse through the task flags, which still work).
        // Blocked: a destination over 8 m away, no ordered halt, and for 2.5 s neither moving (under 0.6 m/s) nor turning
        // (under 0.15 rad/s), or crawling (under 1.5 m/s) with a solid collider within 6 m ahead. Then 4 s of reverse.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, (float since, float until)> rev = new();
        public static int BlockedWindows;
        private static bool ReverseNeeded(DriverAI d, float dist)
        {
            float now = Time.time;
            rev.TryGetValue(d.Pointer, out var r);
            if (now < r.until) return true;
            var b = d.body;
            float speed = b.velocity.magnitude, turn = Math.Abs(b.angularVelocity.y);
            bool halted = false;
            try { if (MoveOrders.ByDriver.TryGetValue(d.Pointer, out var ca) && ca != null && ca.HaltReason != Sprocket.ArtificialIntelligence.HaltReason.None) halted = true; } catch { }
            bool stopped = speed < 0.6f && turn < 0.15f;
            bool wall = speed < 1.5f && Ahead(d);
            if (dist < 8f || halted || !(stopped || wall)) { if (r.since != 0f) rev[d.Pointer] = (0f, 0f); return false; }
            if (r.since == 0f) { rev[d.Pointer] = (now, 0f); return false; }
            if (now - r.since < 2.5f) return false;
            rev[d.Pointer] = (0f, now + 4f);
            BlockedWindows++;
            return true;
        }

        // A solid collider in the 2.5 m sphere just ahead of the bow (OverlapSphere: the cast methods may be stripped).
        private static bool Ahead(DriverAI d)
        {
            var tr = d.body.transform; var root = tr.root;
            var f = tr.forward; f.y = 0f; f.Normalize();
            var at = d.body.worldCenterOfMass + Vector3.up * 0.5f + f * (d.LocalBounds.extents.z + 3f);
            foreach (var c in Physics.OverlapSphere(at, 2.5f))
            {
                if (c == null || c.isTrigger || c is TerrainCollider || c.transform.root == root) continue;
                var rb = c.attachedRigidbody;
                if (rb != null && rb.mass < 2000f) continue; // poles, bushes, small trees break
                return true;
            }
            return false;
        }
        private static bool noted;

        // First 40 far-reverse cases per battle (one per tank every 8 s): what the driver was steering at.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, float> whyAt = new();
        private static int whyTold;
        private static void WhyReverse(DriverAI d, float dist)
        {
            float now = Time.time;
            if (whyTold >= 40 || (whyAt.TryGetValue(d.Pointer, out var t) && now - t < 8f)) return;
            whyAt[d.Pointer] = now; whyTold++;
            var pos = d.body.position; var fwd = d.body.transform.forward;
            var c = d.pathCorners; int ci = d.nextCornerIndex;
            string corner = "no path";
            if (c != null && ci >= 0 && ci < c.Length)
            {
                var to = c[ci] - pos; to.y = 0f;
                string next = ci + 1 < c.Length ? $", following corner {Vector3.Distance(c[ci + 1], pos):0} m at {Vector3.SignedAngle(fwd, c[ci + 1] - pos, Vector3.up):0}°" : "";
                corner = $"corner {ci}/{c.Length} {to.magnitude:0.0} m at {Vector3.SignedAngle(fwd, to, Vector3.up):0}°{next}";
            }
            string av = "";
            try { av = d.avoidanceActive ? $", avoidance on ({d.avoidanceVector.x:0.0},{d.avoidanceVector.z:0.0})" : ", avoidance off"; } catch { }
            string task = "";
            try { var ts = d.taskStack; if (ts != null) { task = ", tasks"; for (int k = 0; k < ts.Count; k++) { var tk = ts[k]; var mt = tk?.TryCast<Sprocket.ArtificialIntelligence.MoveToPositionTask>(); if (mt != null) { var o = mt.Objective.Position; task += $" [move FR {mt.ForceReverse} to {Vector3.Distance(o, pos):0} m at {Vector3.SignedAngle(fwd, o - pos, Vector3.up):0}°]"; } else task += " " + tk?.GetIl2CppType()?.Name; } }
            try { if (MoveOrders.ByDriver.TryGetValue(d.Pointer, out var ca) && ca != null) task += $", plan {ca.combat.Plan}, hostiles {ca.combat.VisibleHostileVehicleCount}"; } catch { } } catch (Exception e) { task = ", tasks ?" + e.Message; }
            string road = Roads.Current != null && Roads.Current.Query(pos.x, pos.z, 40f, out float off, out _) ? $"{off:0.0} m from road" : "off road";
            Plugin.Logger.LogInfo($"Far reverse {whyTold}: {d.body.transform.root.name} at ({pos.x:0},{pos.z:0}) {d.body.velocity.magnitude * 3.6f:0} km/h, destination {dist:0} m at {Vector3.SignedAngle(fwd, d.destination - pos, Vector3.up):0}°, {corner}, state {(int)d.movementState}{av}{task}, {road}");
        }

        // A driver whose path has run out (no corners, or every corner passed) while its destination is still far away
        // sits still until its commander picks a new destination. After 3 s it re-paths; again every 5 s while it lasts.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, float> noPath = new();
        public static int NoPathRepaths; private static int noPathTold;
        internal static bool PathRanOut(DriverAI d) => noPath.ContainsKey(d.Pointer);
        private static void NoPath(DriverAI d, float dist)
        {
            var c = d.pathCorners; int i = d.nextCornerIndex;
            bool none = c == null || c.Length < 2 || i >= c.Length;
            if (!none || dist < 30f) { noPath.Remove(d.Pointer); return; }
            float now = Time.time;
            if (!noPath.TryGetValue(d.Pointer, out var since)) { noPath[d.Pointer] = now; return; }
            if (now - since < 3f) return;
            noPath[d.Pointer] = now + 2f;
            if (noPathTold < 20)
            {
                noPathTold++;
                var pos = d.body.position;
                string end = c != null && c.Length > 0 ? $"path end {Vector3.Distance(c[c.Length - 1], d.destination):0} m short of the destination" : "no corners";
                string st = "?"; try { st = d.path != null ? d.path.status.ToString() : "null"; } catch { }
                Plugin.Logger.LogInfo($"Path ran out {noPathTold}: {d.body.transform.root.name} at ({pos.x:0},{pos.z:0}), destination {dist:0} m at ({d.destination.x:0},{d.destination.z:0}), corners {c?.Length ?? -1}, index {i}, {end}, status {st}, re-path flagged {d.pathRecomputeRequired}");
            }
            d.pathRecomputeRequired = true; NoPathRepaths++;
        }
        public static void Before(DriverAI d)
        {
            held = null;
            if (d.body == null) return;
            var v = d.body.velocity; var fwd = d.body.transform.forward;
            float along = Vector3.Dot(v, fwd);
            float dist = Vector3.Distance(d.body.position, d.destination);
            if (!noted) { noted = true; Plugin.Logger.LogInfo($"Driver reverse settings: allowed {d.reverseAllowed}, max distance {d.maxReverseDistance:0.#} m, angle {d.reverseAngle:0.#}; stop and rotate enter {d.stopAndRotateEnter:0.#}, exit {d.stopAndRotateExit:0.#}, max speed {d.stopAndRotateMaxSpeed:0.#}, exit speed {d.stopAndRotateExitSpeed:0.#}"); }
            Drive(d, dist);
            try { NoPath(d, dist); } catch { }
            try { Stuck(d, dist); } catch { }
            if (v.magnitude > 1.5f) { Moving++; if (along < -1.5f && dist > d.maxReverseDistance) { FarReverse++; try { WhyReverse(d, dist); } catch { } } }
            // Vanilla throttle sign is the sign of (hull forward · direction to the steer point): a steer point more than 90°
            // off the nose drives the tank backwards until the angle passes stopAndRotateEnter. Far from the destination the
            // tank turns on the spot instead.
            turnHeld = null;
            if (Plugin.AiTurnRound.Value && d.reverseAllowed && !ReverseNeeded(d, dist)) { d.reverseAllowed = false; turnHeld = d; TurnedRound++; }
            if (!Plugin.AiReverseFix.Value || !d.reverseAllowed || dist <= d.maxReverseDistance) return;
            d.reverseAllowed = false; held = d; Blocked++;
        }

        // Driving telemetry (every 20 s): stop-and-go on the way to a far destination.
        private static int dSamples, dStill, dPivot, dStarts, dDestJumps; private static float dSpeed, dNext = -1f;
        private static readonly System.Collections.Generic.Dictionary<IntPtr, (bool moving, Vector3 dest)> dLast = new();
        private static void Drive(DriverAI d, float dist)
        {
            float sp = d.body.velocity.magnitude;
            if (dist < 30f) return;
            dSamples++; dSpeed += sp;
            if (sp < 0.5f) dStill++;
            if ((int)d.movementState == 1) dPivot++;
            bool moving = sp > 1.5f;
            if (dLast.TryGetValue(d.Pointer, out var l)) { if (moving && !l.moving) dStarts++; if (Vector3.Distance(l.dest, d.destination) > 20f) dDestJumps++; }
            dLast[d.Pointer] = (sp > 1.5f || (l.moving && sp > 0.5f), d.destination);
            float now = Time.time;
            if (dNext < 0f) dNext = now + 20f;
            if (now < dNext || dSamples == 0) return;
            Plugin.Logger.LogInfo($"Driving: {dLast.Count} drivers, {dSamples} samples with a destination over 30 m away: still {100f * dStill / dSamples:0}%, pivoting {100f * dPivot / dSamples:0}%, {dStarts} starts from still, {dDestJumps} destination jumps over 20 m, mean speed {3.6f * dSpeed / dSamples:0} km/h, {RoadFollow.Passed} corners passed, {RoadFollow.BehindSkipped} close corners behind skipped, {BlockedWindows} reverse windows for blocked tanks, {NoPathRepaths} re-paths after the path ran out");
            dSamples = dStill = dPivot = dStarts = dDestJumps = 0; dSpeed = 0f; dNext = now + 20f;
        }

        // Stuck report: a tank with a far destination that has not moved 3 m in 12 s (first 25 per battle). Names what
        // is around it: colliders within 7 m, road distance, slope, path state.
        private static readonly System.Collections.Generic.Dictionary<IntPtr, (Vector3 p, float t, bool told)> stuck = new();
        private static int stuckTold;
        private static void Stuck(DriverAI d, float dist)
        {
            var pos = d.body.position; float now = Time.time;
            if (!stuck.TryGetValue(d.Pointer, out var s) || Vector3.Distance(s.p, pos) > 3f || dist < 30f) { stuck[d.Pointer] = (pos, now, false); return; }
            if (s.told || now - s.t < 12f || stuckTold >= 25) return;
            stuck[d.Pointer] = (s.p, s.t, true); stuckTold++;
            var sb = new System.Text.StringBuilder();
            try
            {
                var root = d.body.transform.root;
                foreach (var c in Physics.OverlapSphere(pos, 7f))
                {
                    if (c == null || c.transform.root == root || c is TerrainCollider) continue;
                    if (sb.Length > 300) { sb.Append(" …"); break; }
                    sb.Append($" {c.transform.root.name}/{c.name}@{Vector3.Distance(c.ClosestPoint(pos), pos):0.0}m");
                }
            }
            catch { }
            string road = Roads.Current != null && Roads.Current.Query(pos.x, pos.z, 40f, out float off, out _) ? $"{off:0.0} m from a road" : "no road within 40 m";
            float slope = Vector3.Angle(d.body.transform.up, Vector3.up);
            var c2 = d.pathCorners; int ci = d.nextCornerIndex;
            string corner = c2 != null && ci >= 0 && ci < c2.Length ? $"corner {ci}/{c2.Length} {Vector3.Distance(c2[ci], pos):0} m away at {Vector3.SignedAngle(d.body.transform.forward, c2[ci] - pos, Vector3.up):0}°" : "no path";
            string cmd = "";
            try { if (MoveOrders.ByDriver.TryGetValue(d.Pointer, out var ca) && ca != null) { var cb = ca.combat; cmd = $", halt {ca.halt}, plan {cb.Plan}, approach {cb.AttackApproachType}/{cb.EngagementMode}, visible hostiles {cb.VisibleHostileVehicleCount}, last stop-to-fire {Time.time - ca.lastStopToFireTime:0} s ago, task {d.taskStack?.Count ?? -1}"; } } catch (Exception e) { cmd = ", commander ?" + e.Message; }
            Plugin.Logger.LogInfo($"Stuck {stuckTold}: {d.body.transform.root.name} at ({pos.x:0},{pos.z:0}) {now - s.t:0} s, destination {dist:0} m, {corner}, state {(int)d.movementState}, tilt {slope:0}°, {road}{cmd}; near:{(sb.Length > 0 ? sb.ToString() : " nothing")}");
        }

        public static void After(DriverAI d)
        {
            if (held != null && held.Pointer == d.Pointer) d.reverseAllowed = true;
            if (turnHeld != null && turnHeld.Pointer == d.Pointer) d.reverseAllowed = true;
            turnHeld = null;
            held = null;
        }

        public static string Stats() => $"reversing far from destination {(Moving > 0 ? 100f * FarReverse / Moving : 0f):0.#}% of moving samples";
        public static void Reset() { Blocked = FarReverse = Moving = 0; noted = false; held = null; dLast.Clear(); stuck.Clear(); stuckTold = 0; whyAt.Clear(); whyTold = 0; rev.Clear(); TurnedRound = 0; BlockedWindows = 0; noPath.Clear(); NoPathRepaths = 0; noPathTold = 0; dNext = -1f; dSamples = dStill = dPivot = dStarts = dDestJumps = 0; dSpeed = 0f; }
    }
}
