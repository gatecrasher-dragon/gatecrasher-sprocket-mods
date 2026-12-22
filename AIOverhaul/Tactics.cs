using System;
using System.Collections.Generic;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using UnityEngine;
using UnityEngine.AI;

namespace AIOverhaul
{
    /// <summary>Phase 3 tactics (§6 plans 7, 8, 9, 14, 16), driven through the mod's own driver task.</summary>
    internal enum Tactic { None, Charge, PincerHold, PincerFlank, Stalk, Scout, ScoutHold, Finish }

    /// <summary>One charge (§6d): a leader at the tip and followers in Arrow or Echelon slots.</summary>
    internal sealed class ChargeGroup
    {
        public Brain Leader;
        public bool LeaderIsPlayer;
        public readonly List<Brain> Members = new();      // AI members (the player leads but is not listed)
        public readonly Dictionary<Brain, Vector3> Slots = new(); // offset: x right, z forward of the leader
        public int TargetId;
        public Vector3 TargetPos, Dir = Vector3.forward;
        public bool Echelon;
        public float EchelonSide = 1f;
        public Vector3 LeaderPos;
        public float Since;
    }

    /// <summary>One pincer (§6 plan 8): a front holder and flankers on opposite sides.</summary>
    internal sealed class PincerGroup
    {
        public int TargetId;
        public Brain Holder;
        public readonly List<Brain> Flankers = new();
        public float Since;
    }

    // ---------------------------------------------------------------------------------------------
    // The team coordinator: once per second per team (from Team.Tick).
    // ---------------------------------------------------------------------------------------------

    internal static class Coordinator
    {
        private const float GroupLink = 150f, ChargeArea = 600f;

        private sealed class TeamState
        {
            public ChargeGroup Charge;
            public float ChargeEnded = -999f;
            public readonly Dictionary<int, PincerGroup> Pincers = new();
            public readonly HashSet<(int, int)> Cleared = new(); // scouted positions (50 m cells) with nothing found
            public List<Vector3> Loop;
            public int LoopIndex = -1, LoopDir = 1;
        }

        private static readonly Dictionary<int, TeamState> states = new();
        private static readonly List<List<Brain>> groups = new();
        private static readonly List<Brain> scratch = new();

        internal static void Reset() => states.Clear();

        internal static void Tick(Team team)
        {
            if (!Settings.On || !Settings.TeamTactics.Value || !Settings.AdaptiveTactics.Value) { ClearAll(team); return; }
            if (!states.TryGetValue(team.Id, out var st)) states[team.Id] = st = new TeamState();
            BuildGroups(team);
            foreach (var g in groups)
            {
                try
                {
                    UpdateCharge(team, st, g);
                    UpdatePincers(team, st, g);
                    UpdateScouting(team, st, g);
                }
                catch (Exception e) { AiLog.Write($"Team {team.Id} coordinator failed: {e.Message}"); }
            }
        }

        private static void ClearAll(Team team)
        {
            foreach (var m in team.Members) if (m.Tactic != Tactic.None && m.Tactic != Tactic.Stalk && m.Tactic != Tactic.Finish) m.EndTactic("team tactics off");
            states.Remove(team.Id);
        }

        /// <summary>Allies each within 150 m of another member (§6d).</summary>
        private static void BuildGroups(Team team)
        {
            groups.Clear();
            scratch.Clear();
            foreach (var m in team.Members) if (m.IsActive && m.Body != null) scratch.Add(m);
            var seen = new HashSet<Brain>();
            foreach (var start in scratch)
            {
                if (!seen.Add(start)) continue;
                var g = new List<Brain> { start };
                for (int i = 0; i < g.Count; i++)
                    foreach (var o in scratch)
                        if (!seen.Contains(o) && Vector3.Distance(g[i].Pos, o.Pos) <= GroupLink) { seen.Add(o); g.Add(o); }
                groups.Add(g);
            }
        }

        private static bool Fighting(Brain b) =>
            !b.IsPlayer && !b.KnockedOut && !b.Retreating && !b.OrderActive && !b.Immobile &&
            (b.Mood == Mood.Aggressive || b.Mood == Mood.Calm);

        // --- charge (§6d) --------------------------------------------------------------------------

        private static void UpdateCharge(Team team, TeamState st, List<Brain> g)
        {
            float now = Time.time;
            var c = st.Charge;
            if (c != null && !g.Contains(c.Leader) && !c.Members.Exists(g.Contains)) return; // another group's charge

            Brain player = g.Find(b => b.IsPlayer && !b.KnockedOut);
            var chargers = new List<Brain>();
            foreach (var b in g) if (Fighting(b)) chargers.Add(b);
            int size = chargers.Count + (player != null ? 1 : 0);

            // The target: the one most members are on, else the newest team sighting near the group.
            int targetId = MostCommonTarget(chargers, out Vector3 targetPos);
            if (targetId == int.MinValue && c != null) { targetId = c.TargetId; targetPos = c.TargetPos; }
            int enemies = targetId == int.MinValue ? 0 : EnemiesNear(team, g, targetPos, ChargeArea);

            if (c == null)
            {
                if (now - st.ChargeEnded < 15f || size < 3 || targetId == int.MinValue || enemies == 0 || size <= enemies) return;
                int pass = player != null ? 1 : 0;
                foreach (var b in chargers) if (b.ChargeReady(targetId)) pass++;
                if (pass * 2 <= size) return;
                c = new ChargeGroup { TargetId = targetId, TargetPos = targetPos, Since = now };
                st.Charge = c;
                c.LeaderIsPlayer = player != null;
                c.Leader = player ?? Heaviest(chargers);
                foreach (var b in chargers) if (b != c.Leader) c.Members.Add(b);
                if (!c.LeaderIsPlayer) c.Members.Insert(0, c.Leader);
                if (AiLog.On)
                    AiLog.Change($"Team {team.Id}: CHARGE: {size} tanks led by {c.Leader.Name} at {enemies} enemies around {Name(chargers, targetId)} " +
                                 $"({pass} of {size} see a clear advantage).");
            }
            else
            {
                // Members that are no longer fit to charge leave it (§6d "Leaving").
                for (int i = c.Members.Count - 1; i >= 0; i--)
                {
                    var b = c.Members[i];
                    if (!b.IsActive || b.KnockedOut || !Fighting(b))
                    {
                        c.Members.RemoveAt(i);
                        c.Slots.Remove(b);
                        if (b.Tactic == Tactic.Charge) b.EndTactic(b.Retreating || b.Mood == Mood.Fearful ? "leaves the charge to regroup" : $"leaves the charge ({b.Mood})");
                    }
                }
                foreach (var b in chargers) if (!c.Members.Contains(b)) c.Members.Add(b);
                bool leaderGone = c.LeaderIsPlayer ? (player == null) : !c.Members.Contains(c.Leader);
                if (leaderGone)
                {
                    c.LeaderIsPlayer = false;
                    c.Leader = Heaviest(c.Members);
                    if (c.Leader != null && AiLog.On) AiLog.Change($"Team {team.Id}: {c.Leader.Name} takes the lead of the charge.");
                }
                if (targetId != int.MinValue) { c.TargetId = targetId; c.TargetPos = targetPos; }
                int count = c.Members.Count + (c.LeaderIsPlayer ? 1 : 0);
                bool reached = c.Leader != null && Cover.Flat(c.Leader.Pos - c.TargetPos) < 100f;
                string end = c.Leader == null || count < 2 ? "too few tanks left"
                    : enemies == 0 && (reached || now - c.Since > 20f) ? "no enemy left around the target"
                    : count <= enemies ? "no longer outnumbers the enemy" : null;
                if (end != null) { EndCharge(team, st, end); return; }
            }
            AssignSlots(team, c);
        }

        private static void AssignSlots(Team team, ChargeGroup c)
        {
            Vector3 lead = c.Leader.Pos;
            Vector3 dir = c.TargetPos - lead; dir.y = 0f;
            if (dir.sqrMagnitude > 25f) c.Dir = dir.normalized;
            c.LeaderPos = lead;
            // Echelon when the enemies are off to one side (> 30°) of the charge direction.
            Vector3 mean = MeanEnemyPos(team, c.TargetPos, out int n);
            float off = n > 0 ? Vector3.SignedAngle(c.Dir, Flat(mean - lead), Vector3.up) : 0f;
            bool echelon = Math.Abs(off) > 30f;
            if (echelon != c.Echelon && AiLog.On) AiLog.Info($"Team {team.Id}: charge formation {(echelon ? "echelon" : "arrow")}.");
            c.Echelon = echelon;
            c.EchelonSide = off > 0f ? -1f : 1f; // the diagonal steps back away from the enemy's side

            var free = new List<Brain>();
            foreach (var b in c.Members) if (b != c.Leader) free.Add(b);
            c.Slots.Clear();
            Quaternion rot = Quaternion.LookRotation(c.Dir, Vector3.up);
            for (int k = 1; free.Count > 0; k++)
            {
                Vector3 local;
                if (c.Echelon) local = new Vector3(c.EchelonSide * 25f * k, 0f, -25f * k);
                else { int row = (k + 1) / 2; float side = k % 2 == 1 ? -1f : 1f; local = new Vector3(side * 25f * row, 0f, -25f * row); }
                Vector3 world = lead + rot * local;
                Brain best = null; float bestD = float.MaxValue;
                foreach (var b in free) { float d = Vector3.Distance(b.Pos, world); if (d < bestD) { bestD = d; best = b; } }
                free.Remove(best);
                c.Slots[best] = local;
            }
            foreach (var b in c.Members) b.JoinCharge(c);
        }

        private static void EndCharge(Team team, TeamState st, string why)
        {
            var c = st.Charge;
            st.Charge = null;
            st.ChargeEnded = Time.time;
            if (AiLog.On) AiLog.Change($"Team {team.Id}: charge over ({why}).");
            if (c == null) return;
            foreach (var b in c.Members) if (b.Tactic == Tactic.Charge) b.EndTactic("charge over");
        }

        // --- pincer (§6 plan 8) ------------------------------------------------------------------

        private static void UpdatePincers(Team team, TeamState st, List<Brain> g)
        {
            float now = Time.time;
            // Existing pincers: drop dead ones.
            var ids = new List<int>(st.Pincers.Keys);
            foreach (int id in ids)
            {
                var p = st.Pincers[id];
                bool alive = p.Holder != null && Fighting(p.Holder) && p.Holder.Tactic == Tactic.PincerHold && p.Holder.SeesRecently(id, 20f);
                p.Flankers.RemoveAll(f => !Fighting(f) || f.Tactic != Tactic.PincerFlank);
                if (!alive || p.Flankers.Count == 0)
                {
                    st.Pincers.Remove(id);
                    if (p.Holder != null && p.Holder.Tactic == Tactic.PincerHold) p.Holder.EndTactic("pincer over");
                    foreach (var f in p.Flankers) if (f.Tactic == Tactic.PincerFlank) f.EndTactic("pincer over");
                    if (AiLog.On) AiLog.Change($"Team {team.Id}: pincer on {id:X8} over.");
                }
            }
            // New pincers: two or more fighting tanks (not charging) on one target whose front is too tough.
            var byTarget = new Dictionary<int, List<Brain>>();
            foreach (var b in g)
            {
                if (!Fighting(b) || b.Tactic != Tactic.None || b.TargetId == int.MinValue || !b.SeesRecently(b.TargetId, 10f)) continue;
                if (!byTarget.TryGetValue(b.TargetId, out var l)) byTarget[b.TargetId] = l = new List<Brain>();
                l.Add(b);
            }
            foreach (var kv in byTarget)
            {
                if (kv.Value.Count < 2 || st.Pincers.ContainsKey(kv.Key)) continue;
                bool tough = kv.Value.Exists(b => b.FrontTough(kv.Key));
                if (!tough) continue;
                Brain holder = kv.Value.Find(b => b.IsTD) ?? Heaviest(kv.Value);
                var p = new PincerGroup { TargetId = kv.Key, Holder = holder, Since = now };
                float side = 1f;
                foreach (var b in kv.Value)
                {
                    if (b == holder || b.IsTD) continue; // a tank destroyer is never a flanker (§6f)
                    p.Flankers.Add(b);
                    b.StartPincerFlank(kv.Key, holder, side);
                    side = -side;
                }
                if (p.Flankers.Count == 0) continue;
                holder.StartPincerHold(kv.Key);
                st.Pincers[kv.Key] = p;
                if (AiLog.On) AiLog.Change($"Team {team.Id}: PINCER on {holder.TargetName(kv.Key)}: {holder.Name} holds the front, {p.Flankers.Count} flank.");
            }
        }

        // --- scouting (§6e) ------------------------------------------------------------------------

        private static void UpdateScouting(Team team, TeamState st, List<Brain> g)
        {
            float now = Time.time;
            bool lastTank = team.Active <= 1;
            bool anySeen = team.Know.LastSighting > now - 20f;
            foreach (var b in g) if (b.SeesAnything(20f)) { anySeen = true; break; }

            var hold = new List<Brain>();
            foreach (var b in g)
                if (!b.IsPlayer && !b.KnockedOut && !b.OrderActive && !b.Retreating && b.Mood != Mood.Fearful && b.BalancedApproach &&
                    (b.Tactic == Tactic.None || b.Tactic == Tactic.Scout || b.Tactic == Tactic.ScoutHold))
                    hold.Add(b);

            if (anySeen || hold.Count == 0)
            {
                foreach (var b in g) if (b.Tactic == Tactic.Scout || b.Tactic == Tactic.ScoutHold) b.EndTactic(anySeen ? "enemy found" : "scouting stopped");
                return;
            }

            Brain scout = g.Find(b => b.Tactic == Tactic.Scout && hold.Contains(b));
            if (scout == null)
            {
                float best = float.MaxValue;
                foreach (var b in hold)
                {
                    bool fast = b.TopSpeed * Util.MsToMph > Settings.ScoutMinMph.Value;
                    if (!lastTank && (!fast || b.IsTD)) continue;
                    float m = b.OwnMassKg > 0f ? b.OwnMassKg : 1e9f;
                    if (m < best) { best = m; scout = b; }
                }
            }
            Vector3 centre = Centroid(g);
            Vector3 facing = ScoutFacing(team, st, centre);
            foreach (var b in hold)
            {
                if (b == scout)
                {
                    if (b.Tactic != Tactic.Scout || b.ScoutArrived())
                    {
                        Vector3 dest = NextScoutPoint(team, st, b, out string why);
                        b.StartScout(dest, why);
                    }
                }
                else if (b.Tactic != Tactic.ScoutHold) b.StartScoutHold(facing, scout != null ? $"{scout.Name} scouts; holds near the group" : "no tank fast enough to scout; holds near the group");
            }
        }

        /// <summary>The next place to look: a vantage point on the newest uncleared sighting, else the map's outskirts loop.</summary>
        private static Vector3 NextScoutPoint(Team team, TeamState st, Brain scout, out string why)
        {
            // The spot it just reached had nothing: clear it.
            if (scout.Tactic == Tactic.Scout && scout.ScoutLooking.HasValue)
                st.Cleared.Add(Cell(scout.ScoutLooking.Value));
            scout.ScoutLooking = null;

            Vector3? best = null; float bestT = -1f;
            if (scout.CanShare)   // a scout cut off from the team (no commander or radio) only goes on what it saw itself
            foreach (var kv in team.Know.Sightings)
                if (kv.Value.Time > bestT && !st.Cleared.Contains(Cell(kv.Value.Pos))) { bestT = kv.Value.Time; best = kv.Value.Pos; }
            foreach (var t in scout.Targets.Values)
                if (t.LastSeen > bestT && t.LastSeen > 0f && !st.Cleared.Contains(Cell(t.Pos))) { bestT = t.LastSeen; best = t.Pos; }
            if (best.HasValue)
            {
                scout.ScoutLooking = best.Value;
                why = $"last enemy sighting {Time.time - bestT:0} s ago";
                return Vantage(scout, best.Value);
            }
            // Never seen (or every spot cleared): tour the outskirts.
            if (st.Loop == null) st.Loop = OutskirtsLoop();
            if (st.Loop == null || st.Loop.Count == 0) { why = "no map bounds: drives toward the map centre"; return Vector3.zero; }
            if (st.LoopIndex < 0)
            {
                Vector3 me = scout.Pos;
                int nearest = 0; float nd = float.MaxValue;
                for (int i = 0; i < st.Loop.Count; i++) { float d = Vector3.Distance(me, st.Loop[i]); if (d < nd) { nd = d; nearest = i; } }
                // Head toward the far (enemy) half first: the neighbour farther from the group.
                int a = (nearest + 1) % st.Loop.Count, b = (nearest - 1 + st.Loop.Count) % st.Loop.Count;
                st.LoopDir = Vector3.Distance(me, st.Loop[a]) >= Vector3.Distance(me, st.Loop[b]) ? 1 : -1;
                st.LoopIndex = nearest;
            }
            else st.LoopIndex = (st.LoopIndex + st.LoopDir + st.Loop.Count) % st.Loop.Count;
            why = $"no enemy known: tours the map's outskirts (point {st.LoopIndex + 1} of {st.Loop.Count})";
            return st.Loop[st.LoopIndex];
        }

        /// <summary>A reachable spot that sees the old enemy position, on the scout's side of it, nearest the scout (§6e).</summary>
        private static Vector3 Vantage(Brain scout, Vector3 enemy)
        {
            Vector3 toMe = Flat(scout.Pos - enemy);
            if (toMe.sqrMagnitude < 1f) toMe = Vector3.forward;
            toMe.Normalize();
            Vector3 eye = enemy + Vector3.up * 2f;
            Vector3 best = enemy + toMe * 400f; float bestD = float.MaxValue;
            int checks = 0;
            foreach (float dist in new[] { 300f, 500f, 700f })
                foreach (float ang in new[] { 0f, -25f, 25f, -50f, 50f })
                {
                    if (checks++ >= 24) break;
                    Vector3 p = enemy + Quaternion.AngleAxis(ang, Vector3.up) * toMe * dist;
                    if (!NavMesh.SamplePosition(p, out NavMeshHit h, 10f, NavMesh.AllAreas) || float.IsInfinity(h.position.x)) continue;
                    if (!Cover.Clear(eye, h.position + Vector3.up * 2.5f)) continue;
                    float d = Vector3.Distance(scout.Pos, h.position);
                    if (d < bestD) { bestD = d; best = h.position; }
                }
            return best;
        }

        private static Sprocket.Gameplay.WorldBounds bounds;
        private static float nextBoundsSearch;

        /// <summary>Waypoints on a loop 150 m inside the map edge (§6e).</summary>
        private static List<Vector3> OutskirtsLoop()
        {
            try
            {
                if ((bounds == null || bounds.WasCollected) && Time.time >= nextBoundsSearch)
                {
                    nextBoundsSearch = Time.time + 10f;
                    bounds = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.WorldBounds>();
                }
                if (bounds == null) return null;
                Vector3 c = bounds.centre, s = bounds.size;
                try { c = bounds.transform.TransformPoint(c); } catch { }
                float hx = Math.Max(50f, s.x * 0.5f - 150f), hz = Math.Max(50f, s.z * 0.5f - 150f);
                var loop = new List<Vector3>();
                foreach (var (x, z) in new[] { (-1f, -1f), (0f, -1f), (1f, -1f), (1f, 0f), (1f, 1f), (0f, 1f), (-1f, 1f), (-1f, 0f) })
                {
                    Vector3 p = new(c.x + x * hx, c.y, c.z + z * hz);
                    if (NavMesh.SamplePosition(p, out NavMeshHit h, 60f, NavMesh.AllAreas) && !float.IsInfinity(h.position.x)) loop.Add(h.position);
                }
                if (AiLog.On) AiLog.Info($"Scouting: outskirts loop of {loop.Count} points (map {s.x:0} x {s.z:0} m).");
                return loop;
            }
            catch (Exception e) { AiLog.Write($"Scouting: map bounds unavailable: {e.Message}"); return null; }
        }

        private static Vector3 ScoutFacing(Team team, TeamState st, Vector3 centre)
        {
            Vector3? last = null; float t = -1f;
            foreach (var kv in team.Know.Sightings) if (kv.Value.Time > t) { t = kv.Value.Time; last = kv.Value.Pos; }
            Vector3 toward = last ?? (bounds != null ? bounds.centre : centre + Vector3.forward);
            Vector3 d = Flat(toward - centre);
            return d.sqrMagnitude > 1f ? d.normalized : Vector3.forward;
        }

        // --- helpers ---------------------------------------------------------------------------------

        private static int MostCommonTarget(List<Brain> members, out Vector3 pos)
        {
            pos = default;
            var counts = new Dictionary<int, int>();
            int best = int.MinValue, bestN = 0;
            foreach (var b in members)
            {
                if (b.TargetId == int.MinValue || !b.SeesRecently(b.TargetId, 20f)) continue;
                counts.TryGetValue(b.TargetId, out int n);
                counts[b.TargetId] = ++n;
                if (n > bestN) { bestN = n; best = b.TargetId; pos = b.Targets[b.TargetId].Pos; }
            }
            return best;
        }

        /// <summary>Enemies seen in the last 20 s (by the group or reported to the team) within this radius.</summary>
        private static int EnemiesNear(Team team, List<Brain> g, Vector3 at, float radius)
        {
            float now = Time.time;
            var ids = new HashSet<int>();
            foreach (var b in g)
                foreach (var t in b.Targets.Values)
                    if (now - t.LastSeen <= 20f && Vector3.Distance(t.Pos, at) <= radius && !Gone(t.Id)) ids.Add(t.Id);
            foreach (var kv in team.Know.Sightings)
                if (now - kv.Value.Time <= 20f && Vector3.Distance(kv.Value.Pos, at) <= radius && !Gone(kv.Key)) ids.Add(kv.Key);
            return ids.Count;
        }

        private static Vector3 MeanEnemyPos(Team team, Vector3 at, out int n)
        {
            float now = Time.time;
            Vector3 sum = Vector3.zero; n = 0;
            foreach (var kv in team.Know.Sightings)
                if (now - kv.Value.Time <= 20f && Vector3.Distance(kv.Value.Pos, at) <= ChargeArea && !Gone(kv.Key)) { sum += kv.Value.Pos; n++; }
            return n > 0 ? sum / n : at;
        }

        private static bool Gone(int id) => Brain.ById.TryGetValue(id, out var e) && !e.IsActive;

        private static Brain Heaviest(List<Brain> l)
        {
            Brain best = null; float m = -1f;
            foreach (var b in l) if (b.OwnMassKg > m) { m = b.OwnMassKg; best = b; }
            return best;
        }

        private static Vector3 Centroid(List<Brain> g)
        {
            Vector3 s = Vector3.zero;
            foreach (var b in g) s += b.Pos;
            return g.Count > 0 ? s / g.Count : s;
        }

        private static string Name(List<Brain> members, int id)
        {
            foreach (var b in members) if (b.Targets.TryGetValue(id, out var t)) return t.Name;
            return id.ToString("X8");
        }

        private static (int, int) Cell(Vector3 p) => ((int)Math.Floor(p.x / 50f), (int)Math.Floor(p.z / 50f));
        internal static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }

    // ---------------------------------------------------------------------------------------------
    // The brain side: the own driver task and each tactic's driving.
    // ---------------------------------------------------------------------------------------------

    internal sealed partial class Brain
    {
        public Tactic Tactic;
        private string tacticWhy;
        private float tacticSince, ownTaskTick = -999f;
        private int tacticTarget = int.MinValue;
        private MoveToPositionTask ownTask;
        private IntPtr ownTaskPtr;
        private ChargeGroup charge;
        private Brain pincerHolder;
        private float pincerSide = 1f;
        private readonly List<Vector3> waypoints = new();
        private int waypoint;
        private Vector3 scoutDest, holdFacing;
        public Vector3? ScoutLooking;
        private float scoutArrivedAt = -1f;
        private AttackEngageMode? savedEngage;
        public bool OrderActive, Immobile, BalancedApproach;

        private readonly HashSet<IntPtr> oldTasks = new();

        internal bool IsOwnTask(IntPtr p) => ownTaskPtr != IntPtr.Zero && (p == ownTaskPtr || oldTasks.Contains(p));
        internal bool IsCurrentOwnTask(IntPtr p) => p == ownTaskPtr;

        /// <summary>1 Hz upkeep: facts the coordinator reads, the own task kept in the driver's stack.</summary>
        internal void TacticThink()
        {
            try
            {
                OrderActive = ActiveOrder() != null;
                Immobile = C.combat != null && C.combat.Immobile;
                BalancedApproach = C.combat != null && C.combat.AttackApproachType == AttackApproachType.Balanced;
            }
            catch { }
            if (Tactic == Tactic.None) return;
            if (!Settings.On || !Settings.AdaptiveTactics.Value || IsPlayer) { EndTactic("tactics off"); return; }
            if (OrderActive) { EndTactic("mission order"); return; }
            if (Immobile || KnockedOut) { EndTactic("immobile"); return; }
            if ((Retreating || Mood == Mood.Fearful) && Tactic != Tactic.None) { EndTactic("must regroup"); return; }
            EndMove(null); // phase 2 positions give way to the tactic
            EnsureOwnTask();
            float now = Time.time;
            switch (Tactic)
            {
                case Tactic.Stalk:
                    if (Detected) { EndTactic("spotted while stalking"); return; }
                    if (!SeesRecently(tacticTarget, 45f)) { EndTactic("lost its target"); return; }
                    if (waypoint >= waypoints.Count)
                    {
                        SetMood(Mood.Aggressive, "in position for its side shot");
                        EndTactic("in position");
                    }
                    break;
                case Tactic.PincerFlank:
                    if (waypoint >= waypoints.Count && now - tacticSince > 5f && !SeesRecently(tacticTarget, 10f)) EndTactic("in position, target gone");
                    break;
                case Tactic.Finish:
                    if (!ById.TryGetValue(tacticTarget, out var e) || !e.IsActive || now - e.LastFiredTime > 12f)
                    {
                        if (Targets.TryGetValue(tacticTarget, out var tr)) tr.Ignored = true;
                        EndTactic("the crippled target stopped shooting: ignores it");
                    }
                    break;
            }
        }

        private void EnsureOwnTask()
        {
            if (ownTask != null && Time.time - ownTaskTick < 2f) return;
            try
            {
                var driver = C.driver;
                if (driver == null) return;
                var pt = new PositionTarget(Pos, 5f, 1e9f);
                var t = new MoveToPositionTask(ref pt);
                t.Priority = 250; // above the combat plan; it passes through whenever no tactic is active
                driver.AddTask(t);
                if (ownTaskPtr != IntPtr.Zero) { oldTasks.Add(ownTaskPtr); if (oldTasks.Count > 32) oldTasks.Clear(); }
                ownTask = t;
                ownTaskPtr = t.Pointer;
                ownTaskTick = Time.time;
                if (AiLog.On) AiLog.Info($"{Name}: tactic driver task added.");
            }
            catch (Exception e) { AiLog.Write($"{Name}: tactic driver task failed: {e.Message}"); }
        }

        internal void OwnTaskSeen() => ownTaskTick = Time.time;

        private void StartTactic(Tactic t, string why, int target)
        {
            if (Tactic != t && AiLog.On) AiLog.Change($"{Name}: tactic {t} ({why}).");
            Tactic = t;
            tacticWhy = why;
            tacticSince = Time.time;
            tacticTarget = target;
            waypoints.Clear();
            waypoint = 0;
            EndMove(null);
            EnsureOwnTask();
        }

        internal void EndTactic(string why)
        {
            if (Tactic == Tactic.None) return;
            if (AiLog.On && why != null) AiLog.Change($"{Name}: ends {Tactic} ({why}).");
            Tactic = Tactic.None;
            tacticWhy = null;
            charge = null;
            pincerHolder = null;
            waypoints.Clear();
            RestoreEngage();
        }

        // --- facts for the coordinator ----------------------------------------------------------------

        internal bool SeesRecently(int id, float seconds) =>
            id != int.MinValue && Targets.TryGetValue(id, out var t) && Time.time - t.LastSeen <= seconds;

        internal bool SeesAnything(float seconds)
        {
            float now = Time.time;
            foreach (var t in Targets.Values) if (now - t.LastSeen <= seconds && !(ById.TryGetValue(t.Id, out var e) && !e.IsActive)) return true;
            return false;
        }

        internal string TargetName(int id) => Targets.TryGetValue(id, out var t) ? t.Name : id.ToString("X8");

        /// <summary>Its front stops this tank's rounds, or it is much heavier (a pincer target).</summary>
        internal bool FrontTough(int id)
        {
            if (!Targets.TryGetValue(id, out var rec)) return false;
            bool heavier = rec.MassKg > 0f && OwnMassKg > 0f && rec.MassKg - OwnMassKg >= Settings.FlankMassDifferenceTons.Value * 1000f;
            return heavier || rec.Escalation >= 1 || FrontBad(rec);
        }

        /// <summary>Does this tank see a clear advantage for a charge (§6d mood gate)?</summary>
        internal bool ChargeReady(int targetId)
        {
            if (Mood == Mood.Aggressive) return true;
            if (Mood != Mood.Calm) return false;
            if (Odds >= 2f) return true;
            return Targets.TryGetValue(targetId, out var rec) && rec.HurtKnown && rec.CanHurt >= 0.6f && rec.HurtMeKnown && rec.CanHurtMe < 0.3f;
        }

        // --- starting tactics -----------------------------------------------------------------------

        internal void JoinCharge(ChargeGroup c)
        {
            charge = c;
            if (Tactic != Tactic.Charge) StartTactic(Tactic.Charge, c.Leader == this ? "leads the charge" : $"charges with {c.Leader.Name}", c.TargetId);
            tacticTarget = c.TargetId;
            // No stop-to-fire halts in a charge (they would break the formation); a tank destroyer still halts to fire (§6f).
            try
            {
                var combat = C.combat;
                if (!IsTD && combat != null && combat.EngagementMode != AttackEngageMode.FireOnTheMove)
                {
                    if (!savedEngage.HasValue) savedEngage = combat.EngagementMode;
                    combat.EngagementMode = AttackEngageMode.FireOnTheMove;
                }
            }
            catch { }
        }

        private void RestoreEngage()
        {
            if (!savedEngage.HasValue) return;
            try { if (C.combat != null) C.combat.EngagementMode = savedEngage.Value; } catch { }
            savedEngage = null;
        }

        internal void StartPincerHold(int target)
        {
            StartTactic(Tactic.PincerHold, "holds the target's front for the pincer", target);
        }

        internal void StartPincerFlank(int target, Brain holder, float side)
        {
            StartTactic(Tactic.PincerFlank, $"flanks on the {(side > 0 ? "right" : "left")} while {holder.Name} holds the front", target);
            pincerHolder = holder;
            pincerSide = side;
            if (!Targets.TryGetValue(target, out var t)) return;
            Vector3 line = Coordinator.Flat(t.Pos - holder.Pos);
            line = line.sqrMagnitude > 1f ? line.normalized : Fwd;
            Vector3 perp = Vector3.Cross(Vector3.up, line) * side;
            float d = Mathf.Clamp(Vector3.Distance(Pos, t.Pos) * 0.6f, 120f, 300f);
            AddWaypoint(t.Pos - line * d * 0.5f + perp * d);         // wide, still on our side
            AddWaypoint(t.Pos + perp * Math.Min(d, 150f));            // the target's side
        }

        /// <summary>Sneaky: a wide route outside the target's view to its side or rear (§6 plan 7).</summary>
        internal string StartStalk(TargetRecord rec)
        {
            if (Tactic == Tactic.Stalk && tacticTarget == rec.Id) return tacticWhy;
            Vector3 toMe = Coordinator.Flat(Pos - rec.Pos);
            float dist = toMe.magnitude;
            if (dist < 1f) return null;
            toMe /= dist;
            Vector3 fwd = Coordinator.Flat(rec.Fwd); fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : -toMe;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            if (Vector3.Dot(side, toMe) < 0f) side = -side; // swing round on the side it is already on
            float wide = Math.Max(250f, dist * 0.7f);
            StartTactic(Tactic.Stalk, $"works round {rec.Name} outside its view", rec.Id);
            AddWaypoint(rec.Pos + side * wide + toMe * wide * 0.3f);
            AddWaypoint(rec.Pos + side * 160f - fwd * 80f); // side / rear
            return tacticWhy;
        }

        /// <summary>A crippled target that still shoots: close in from outside its gun's arc (§6 plan 9).</summary>
        internal string StartFinish(TargetRecord rec, Brain enemy)
        {
            if (Tactic == Tactic.Finish && tacticTarget == rec.Id) return tacticWhy;
            Vector3 gun = enemy.MainGun?.Object != null ? Coordinator.Flat(enemy.MainGun.Object.transform.forward) : Coordinator.Flat(rec.Fwd);
            gun = gun.sqrMagnitude > 0.01f ? gun.normalized : Vector3.forward;
            Vector3 a = Quaternion.AngleAxis(100f, Vector3.up) * gun, b = Quaternion.AngleAxis(-100f, Vector3.up) * gun;
            Vector3 toMe = Coordinator.Flat(Pos - rec.Pos).normalized;
            Vector3 off = Vector3.Dot(a, toMe) > Vector3.Dot(b, toMe) ? a : b;
            StartTactic(Tactic.Finish, $"{rec.Name} is crippled but still shooting: finishes it from outside its gun's arc", rec.Id);
            AddWaypoint(rec.Pos + off * Math.Min(200f, Math.Max(80f, Vector3.Distance(Pos, rec.Pos))));
            return tacticWhy;
        }

        internal void StartScout(Vector3 dest, string why)
        {
            if (Tactic != Tactic.Scout) StartTactic(Tactic.Scout, why, int.MinValue);
            else if (AiLog.On) AiLog.Change($"{Name}: scouts on ({why}).");
            waypoints.Clear();
            waypoint = 0;
            scoutDest = dest == Vector3.zero ? Pos + Fwd * 300f : dest;
            AddWaypoint(scoutDest);
            scoutArrivedAt = -1f;
        }

        internal bool ScoutArrived()
        {
            if (Tactic != Tactic.Scout) return true;
            if (waypoint < waypoints.Count)
            {
                // Stuck: no progress for a long time.
                return Time.time - tacticSince > 120f;
            }
            if (scoutArrivedAt < 0f) scoutArrivedAt = Time.time;
            return Time.time - scoutArrivedAt > 5f; // looked around for 5 s: nothing there
        }

        internal void StartScoutHold(Vector3 facing, string why)
        {
            StartTactic(Tactic.ScoutHold, why, int.MinValue);
            holdFacing = facing;
        }

        private void AddWaypoint(Vector3 p)
        {
            if (NavMesh.SamplePosition(p, out NavMeshHit h, 40f, NavMesh.AllAreas) && !float.IsInfinity(h.position.x)) p = h.position;
            waypoints.Add(p);
        }

        // --- per frame: the own task's instructions --------------------------------------------------

        /// <summary>False: pass through to the vanilla tasks below.</summary>
        internal bool DriveOwn(ref DriverInstructions o)
        {
            if (Tactic == Tactic.None || Body == null || IsPlayer || OrderActive) return false;
            Vector3 threat = TacticThreatDir();
            switch (Tactic)
            {
                case Tactic.Charge: return DriveCharge(ref o, threat);
                case Tactic.PincerHold:
                    Face(ref o, Angled(threat), true);
                    return true;
                case Tactic.ScoutHold:
                    if (Speed > 0.5f) { Halt(ref o); return true; }
                    Face(ref o, holdFacing, true);
                    return true;
                case Tactic.PincerFlank:
                case Tactic.Stalk:
                case Tactic.Finish:
                case Tactic.Scout:
                    if (FollowWaypoints(ref o)) return true;
                    if (Tactic == Tactic.Scout) { if (Speed > 0.5f) Halt(ref o); else Face(ref o, Coordinator.Flat(scoutDest - Pos).sqrMagnitude > 1f ? Coordinator.Flat(scoutDest - Pos).normalized : Fwd, true); return true; }
                    if (Speed > 0.5f) { Halt(ref o); return true; }
                    Face(ref o, threat, true);
                    return true;
            }
            return false;
        }

        private bool FollowWaypoints(ref DriverInstructions o)
        {
            while (waypoint < waypoints.Count && Cover.Flat(waypoints[waypoint] - Pos) < 12f) waypoint++;
            if (waypoint >= waypoints.Count) return false;
            GoTo(ref o, waypoints[waypoint], false);
            return true;
        }

        private Vector3 TacticThreatDir()
        {
            if (tacticTarget != int.MinValue && Targets.TryGetValue(tacticTarget, out var t))
            {
                Vector3 d = Coordinator.Flat(t.Pos - Pos);
                if (d.sqrMagnitude > 1f) return d.normalized;
            }
            return ThreatDir();
        }

        private bool DriveCharge(ref DriverInstructions o, Vector3 threat)
        {
            var c = charge;
            if (c == null || c.Leader == null) return false;
            Vector3 target = c.TargetPos;
            if (Targets.TryGetValue(c.TargetId, out var tr) && Time.time - tr.LastSeen < 20f) target = tr.Pos;
            float toTarget = Cover.Flat(target - Pos);

            // Close in: within 150 m each tank goes for the target's side (a tank destroyer drives straight at it, §6f).
            if (toTarget < 150f && !IsTD && tr != null)
            {
                Vector3 side = Vector3.Cross(Vector3.up, Coordinator.Flat(tr.Fwd).normalized);
                if (Vector3.Dot(side, Pos - target) < 0f) side = -side;
                GoTo(ref o, target + side * 40f, false);
                return true;
            }
            if (c.Leader == this || IsTD)
            {
                GoTo(ref o, target, false);
                return true;
            }
            // Follower: the slot, recomputed from the leader's live position, with a lead so it keeps driving.
            if (!c.Slots.TryGetValue(this, out var local)) { GoTo(ref o, target, false); return true; }
            Quaternion rot = Quaternion.LookRotation(c.Dir, Vector3.up);
            Vector3 slot = c.Leader.Pos + rot * local;
            GoTo(ref o, slot + c.Dir * 20f, false);
            return true;
        }

        /// <summary>The charge leader's 20 mph governor (§6d). Never the player.</summary>
        internal bool SpeedCapped(out float capMs)
        {
            capMs = Settings.ChargeLeaderMph.Value / Util.MsToMph;
            return Tactic == Tactic.Charge && charge != null && charge.Leader == this && !IsPlayer && capMs > 0f;
        }

        /// <summary>Fire rule additions for the tactics; null when the tactic has no say.</summary>
        internal string TacticHold(TargetRecord rec)
        {
            switch (Tactic)
            {
                case Tactic.Stalk:
                    return "stalking: not giving itself away";
                case Tactic.Scout:
                    if (Detected) return null;
                    if (rec != null && rec.HurtKnown && rec.CanHurt >= 0.8f) return null;
                    return "scouting: its job is to find, not to fight";
            }
            return null;
        }
    }
}
