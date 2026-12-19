using System;
using Sprocket.ArtificialIntelligence;
using UnityEngine;
using UnityEngine.AI;

namespace AIOverhaul
{
    /// <summary>Phase 2 positions (§6 plans 1, 2, 3, 4, 15), driven through the vanilla hold task.</summary>
    internal enum MoveKind { None, HoldAngle, HullDown, Peek, Bound, FaceThreat, Ambush }

    internal sealed partial class Brain
    {
        public MoveKind Move;
        private string moveWhy;
        private MoveKind moveWant;
        private float moveSince, stateSince, exposedSince, lastShotTime = -999f, reloadSeconds = 99f, prevShotTime = -999f;
        private Vector3 movePoint, peekPoint, faceThreatDir, retreatPoint;
        private bool arrived, peekHit, retreatSet;
        private int pensAtArrival, shotsHere, peeksHere, peekShots, peekShotsWanted, shotCount, moveTargetId = int.MinValue;
        private float faceThreatUntil = -1f, arrivedAt, noCoverUntil, noHullDownUntil, travelDeadline;
        private Vector3 noCoverAt, badSpot = new(float.NaN, 0f, 0f);
        private CoverRequest coverAsk;
        private enum PeekStep { ToCover, Wait, Dash, Fire, Back }
        private PeekStep peek;

        // Braking: the halt point is the measured stopping distance (§6b).
        private float decel = 3f, brakeSpeed;
        private bool braking;
        private Vector3 brakeFrom;
        private bool loggedVanillaFlags;

        // --- choice (1 Hz, from the plan choice) ----------------------------------------------------

        private bool PositionsOn => Settings.On && Settings.Positions.Value && !IsPlayer;

        private bool PeekCapable()
        {
            float rev = ReverseSpeed * Util.MsToMph;
            if (rev > 0.5f) return rev >= Settings.PeekMinReverseMph.Value;
            return TopSpeed * Util.MsToMph >= 25f; // not measured yet: fast tanks usually reverse well
        }

        /// <summary>Where it fights from when its plan is to hold. Null when it should just do the vanilla hold.</summary>
        internal string ChooseMove(TargetRecord rec, bool lastTank)
        {
            if (!PositionsOn || Body == null) { EndMove(null); return null; }
            float now = Time.time;
            if (now < faceThreatUntil) return SetMoveWant(MoveKind.FaceThreat, "hit by an unseen enemy: faces the shot and backs off");
            if (rec == null || now - rec.LastSeen > 30f) { EndMove(null); return null; }

            MoveKind want;
            string why;
            bool far = TargetDistance > Settings.BoundDistance.Value;
            bool allyNear = false;
            foreach (var m in Team.Members) if (m != this && m.IsActive && m.Body != null && Vector3.Distance(m.Pos, Pos) < 200f) { allyNear = true; break; }
            if (now >= noHullDownUntil && !Detected && ((Mood == Mood.Sneaky && IsTD) || (Mood == Mood.Defensive && allyNear && !lastTank)))
                return SetMoveWant(MoveKind.Ambush, "hides beside its allies covering the enemy's approach: ambush");
            if (Mood == Mood.Defensive || Mood == Mood.Fearful || lastTank || (Mood == Mood.Sneaky && IsTD) || (IsTD && Mood == Mood.Calm))
            {
                if (PeekCapable() && now >= noCoverUntil) { want = MoveKind.Peek; why = "fights from full cover: peek and fire"; }
                else if (now >= noHullDownUntil) { want = MoveKind.HullDown; why = "fights hull-down"; }
                else { want = MoveKind.HoldAngle; why = "no cover here: holds and angles its armour"; }
            }
            else if (Mood == Mood.Calm)
            {
                if (far && !IsTD) { want = MoveKind.Bound; why = $"target at {TargetDistance:0} m: bounds forward to cover"; }
                else if (now >= noHullDownUntil) { want = MoveKind.HullDown; why = "fights hull-down"; }
                else { want = MoveKind.HoldAngle; why = "no cover here: holds and angles its armour"; }
            }
            else { EndMove(null); return null; }
            return SetMoveWant(want, why);
        }

        private string SetMoveWant(MoveKind want, string why)
        {
            if (want == moveWant && Move != MoveKind.None) return moveWhy;
            moveWant = want;
            switch (want)
            {
                case MoveKind.HoldAngle:
                case MoveKind.FaceThreat:
                    StartMove(want, why);
                    break;
                default:
                    // Needs cover: angle the armour while the shared finder looks.
                    if (Move != want) StartMove(MoveKind.HoldAngle, why + " (looking for cover)");
                    AskCover(want == MoveKind.Peek ? CoverKind.Full : CoverKind.HullDown, want == MoveKind.Bound);
                    break;
            }
            return moveWhy;
        }

        private void StartMove(MoveKind m, string why)
        {
            if (Move != m && AiLog.On) AiLog.Change($"{Name}: position: {Describe(m)} ({why}).");
            Move = m;
            moveWhy = why;
            moveSince = Time.time;
            arrived = false;
            shotsHere = 0;
            moveTargetId = TargetId;
            retreatSet = false;
            braking = false;
        }

        internal void EndMove(string why)
        {
            if (Move != MoveKind.None && AiLog.On && why != null) AiLog.Change($"{Name}: leaves its position ({why}).");
            Move = MoveKind.None;
            moveWant = MoveKind.None;
            moveWhy = null;
            Cover.Cancel(coverAsk);
            coverAsk = null;
        }

        private static string Describe(MoveKind m) => m switch
        {
            MoveKind.HoldAngle => "hold and angle",
            MoveKind.HullDown => "hull-down",
            MoveKind.Peek => "peek and fire",
            MoveKind.Bound => "bound forward",
            MoveKind.FaceThreat => "face the threat",
            MoveKind.Ambush => "ambush",
            _ => "none",
        };

        private void AskCover(CoverKind kind, bool bound)
        {
            if (coverAsk != null && !coverAsk.Done) return; // still searching
            if (coverAsk != null && coverAsk.Done) { TakeCover(); return; }
            var r = new CoverRequest { Owner = this, Kind = kind, From = Pos, Avoid = badSpot };
            Vector3 ground = Pos;
            if (NavMesh.SamplePosition(Pos, out NavMeshHit gh, 4f, NavMesh.AllAreas) && !float.IsInfinity(gh.position.x)) ground = gh.position;
            float gun = MainGun?.Object != null ? MainGun.Object.transform.position.y - ground.y : 2f;
            gun = Mathf.Clamp(gun, 1f, 5f);
            r.Gun = gun;
            r.Hull = Math.Max(0.8f, gun - 0.7f);
            r.Top = gun + 0.5f + 0.5f; // turret roof + margin (§6b)
            r.Speed = Math.Max(3f, (kind == CoverKind.Full ? ReverseSpeed : TopSpeed) * 0.7f);
            ThreatEyes(r);
            if (r.EyeCount == 0) return;
            Vector3 toThreat = r.Eyes[0] - Pos; toThreat.y = 0f;
            r.Center = bound && toThreat.sqrMagnitude > 1f ? Pos + toThreat.normalized * 125f : Pos;
            coverAsk = r;
            Cover.Ask(r);
        }

        /// <summary>The main threat (the target) and up to two others seen in the last 20 s.</summary>
        private void ThreatEyes(CoverRequest r)
        {
            float now = Time.time;
            r.EyeCount = 0;
            if (TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var main) && now - main.LastSeen < 30f)
                r.Eyes[r.EyeCount++] = Eye(main);
            foreach (var t in Targets.Values)
            {
                if (r.EyeCount >= 3) break;
                if (t.Id == TargetId || now - t.LastSeen > 20f) continue;
                if (ById.TryGetValue(t.Id, out var eb) && !eb.IsActive) continue;
                if (Vector3.Distance(t.Pos, Pos) > 1500f) continue;
                r.Eyes[r.EyeCount++] = Eye(t);
            }
        }

        private static Vector3 Eye(TargetRecord t)
        {
            if (ById.TryGetValue(t.Id, out var eb) && eb.MainGun?.Object != null && eb.Body != null)
                return t.Pos + Vector3.up * Mathf.Clamp(eb.MainGun.Object.transform.position.y - eb.Pos.y, 0.5f, 4f) + Vector3.up * 1f;
            return t.Pos + Vector3.up * 2.5f;
        }

        private void TakeCover()
        {
            var r = coverAsk;
            coverAsk = null;
            float now = Time.time;
            if (r == null) return;
            if (!r.Found)
            {
                if (r.Kind == CoverKind.Full) { noCoverUntil = now + 20f; noCoverAt = Pos; }
                else noHullDownUntil = now + 20f;
                if (AiLog.On) AiLog.Info($"{Name}: no {(r.Kind == CoverKind.Full ? "full cover with a firing point" : "hull-down spot")} found ({r.Candidates.Count} spots tested).");
                return; // the next choice falls back (Peek -> hull-down -> hold and angle)
            }
            var m = moveWant;
            StartMove(m, moveWhy ?? Describe(m));
            movePoint = r.Point;
            peekPoint = r.Peek;
            peek = PeekStep.ToCover;
            peeksHere = 0;
            stateSince = now;
            float trip = Cover.Flat(movePoint - Pos);
            travelDeadline = now + 15f + trip / Math.Max(2f, TopSpeed * 0.4f);
            if (AiLog.On)
                AiLog.Change($"{Name}: {Describe(m)} spot found {trip:0} m away" +
                             (m == MoveKind.Peek ? $", firing point {Cover.Flat(peekPoint - movePoint):0} m in front of it" : "") + ".");
        }

        // --- 1 Hz upkeep: arrivals, break conditions -----------------------------------------------

        internal void MoveThink()
        {
            if (Move == MoveKind.None) return;
            if (!PositionsOn) { EndMove("positions turned off"); return; }
            float now = Time.time;
            if (coverAsk != null && coverAsk.Done) TakeCover();

            if (Move == MoveKind.FaceThreat)
            {
                if (now >= faceThreatUntil || (TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var tr) && now - tr.LastSeen < 1.5f))
                {
                    faceThreatUntil = -1f;
                    EndMove("the shooter is found or gone");
                }
                return;
            }
            if (Move == MoveKind.Ambush && Detected) { noHullDownUntil = now + 10f; EndMove("spotted in its ambush"); return; }
            if ((Move == MoveKind.HullDown || Move == MoveKind.Bound || Move == MoveKind.Ambush || (Move == MoveKind.Peek && peek == PeekStep.ToCover)) && !arrived && now > travelDeadline)
            {
                badSpot = movePoint;
                if (AiLog.On) AiLog.Change($"{Name}: could not reach its {Describe(Move)} spot in time: looks for another.");
                StartMove(MoveKind.HoldAngle, "spot unreachable");
                moveWant = MoveKind.HoldAngle;
                return;
            }
            if (Move == MoveKind.HullDown || Move == MoveKind.Bound)
            {
                if (arrived && PensTaken > pensAtArrival)
                {
                    badSpot = movePoint;
                    if (AiLog.On) AiLog.Change($"{Name}: penetrated in its hull-down spot: moves to another.");
                    StartMove(MoveKind.HoldAngle, "penetrated there");
                    moveWant = MoveKind.HoldAngle;
                    noHullDownUntil = 0f;
                }
                else if (Move == MoveKind.Bound && arrived && now - arrivedAt > 10f && TargetDistance > Settings.BoundDistance.Value)
                    moveWant = MoveKind.None; // still too far: the next choice bounds again
                else if (arrived && now - arrivedAt > 20f && now - lastShotTime > 20f)
                {
                    noHullDownUntil = now + 15f;
                    EndMove("no shot from its hull-down spot for 20 s");
                }
            }
            else if (Move == MoveKind.HoldAngle)
            {
                if (shotsHere >= 4)
                {
                    if (AiLog.On) AiLog.Change($"{Name}: {shotsHere} shots from one spot: moves.");
                    noHullDownUntil = 0f;
                    shotsHere = 0;
                    moveWant = MoveKind.None; // the next choice asks for a hull-down spot again
                }
            }
            else if (Move == MoveKind.Peek)
            {
                bool lost = moveTargetId == int.MinValue || !Targets.TryGetValue(moveTargetId, out var tr) || now - tr.LastSeen > 45f;
                if (lost) { EndMove("lost its target"); return; }
                if (peek == PeekStep.Wait && (peeksHere >= 3 || peekHit) && coverAsk == null)
                {
                    if (AiLog.On) AiLog.Change($"{Name}: {(peekHit ? "hit while peeking" : $"{peeksHere} peeks from one spot")}: shifts to another cover.");
                    badSpot = movePoint;
                    peekHit = false;
                    peeksHere = 0;
                    AskCover(CoverKind.Full, false);
                }
            }
        }

        internal void OnOwnShot()
        {
            float now = Time.time;
            if (prevShotTime > 0f)
            {
                float gap = now - prevShotTime;
                if (gap > 0.3f && gap < reloadSeconds) reloadSeconds = gap; // shortest seen = the reload
            }
            prevShotTime = now;
            lastShotTime = now;
            shotsHere++;
            shotCount++;
            if (Move == MoveKind.Peek && peek == PeekStep.Fire) peekShots++;
        }

        /// <summary>Hit by an enemy it could not see: turn to the shot and back toward allies (plan 15).</summary>
        internal void OnUnseenHit(Vector3 from)
        {
            if (!PositionsOn || Body == null) return;
            Vector3 d = from - Pos; d.y = 0f;
            if (d.sqrMagnitude < 1f) return;
            faceThreatDir = d.normalized;
            faceThreatUntil = Time.time + 12f;
        }

        // --- per frame: the driver instructions --------------------------------------------------

        private Vector3 ThreatDir()
        {
            if (Move == MoveKind.FaceThreat) return faceThreatDir;
            int id = moveTargetId != int.MinValue ? moveTargetId : TargetId;
            if (id != int.MinValue && Targets.TryGetValue(id, out var t))
            {
                Vector3 d = t.Pos - Pos; d.y = 0f;
                if (d.sqrMagnitude > 1f) return d.normalized;
            }
            Vector3 f = Fwd; f.y = 0f;
            return f.sqrMagnitude > 0.01f ? f.normalized : Vector3.forward;
        }

        /// <summary>Hull turned 25–35° off the threat (§6 plan 1); a tank destroyer only as far as its gun still reaches.</summary>
        private Vector3 Angled(Vector3 threat)
        {
            float max = Math.Min(Settings.AngleDegrees.Value, TraverseHalf - 5f);
            if (max <= 1f) return threat;
            Vector3 f = Fwd; f.y = 0f;
            float side = Vector3.SignedAngle(threat, f, Vector3.up) >= 0f ? 1f : -1f; // the side needing the least turn
            return Quaternion.AngleAxis(side * max, Vector3.up) * threat;
        }

        private static DriverTaskFlags F(DriverTaskFlags a, DriverTaskFlags b = DriverTaskFlags.None) => (DriverTaskFlags)((byte)a | (byte)b);

        private void Face(ref DriverInstructions o, Vector3 dir, bool halt)
        {
            Vector3 f = Fwd; f.y = 0f;
            bool aligned = f.sqrMagnitude > 0.01f && Vector3.Angle(f, dir) < 4f;
            o.DestinationFaceDirection = dir;
            o.Destination = Pos;
            o.InstructionFlags = aligned && halt ? DriverTaskFlags.Halt : F(DriverTaskFlags.FaceDirection, DriverTaskFlags.StopAndRotate);
        }

        private void GoTo(ref DriverInstructions o, Vector3 dest, bool reverse)
        {
            o.Destination = dest;
            o.InstructionFlags = reverse ? F(DriverTaskFlags.MoveToDestination, DriverTaskFlags.ForceReverse) : DriverTaskFlags.MoveToDestination;
        }

        private float Speed => Body != null ? Body.velocity.magnitude : 0f;
        private float StopDistance => Speed * Speed / (2f * decel) + 0.5f;

        private void Halt(ref DriverInstructions o)
        {
            o.InstructionFlags = DriverTaskFlags.Halt;
            o.Destination = Pos;
            if (!braking && Speed > 2f) { braking = true; brakeSpeed = Speed; brakeFrom = Pos; }
            else if (braking && Speed < 0.3f)
            {
                braking = false;
                float d = Cover.Flat(Pos - brakeFrom);
                if (d > 0.5f) decel = Mathf.Lerp(decel, Mathf.Clamp(brakeSpeed * brakeSpeed / (2f * d), 1f, 12f), 0.5f);
            }
        }

        /// <summary>Rewrites the vanilla hold task's instructions while a position is active. False: leave vanilla alone.</summary>
        internal bool Drive(ref DriverInstructions o)
        {
            if (Move == MoveKind.None || Body == null || IsPlayer) return false;
            if (!loggedVanillaFlags && AiLog.On)
            {
                loggedVanillaFlags = true;
                AiLog.Info($"{Name}: vanilla hold task instructions {o.InstructionFlags} (taken over for {Describe(Move)}).");
            }
            float now = Time.time;
            Vector3 threat = ThreatDir();
            switch (Move)
            {
                case MoveKind.HoldAngle:
                    Face(ref o, Angled(threat), true);
                    return true;

                case MoveKind.FaceThreat:
                    if (!retreatSet)
                    {
                        retreatSet = true;
                        retreatPoint = Pos - threat * 25f;
                        if (NavMesh.SamplePosition(retreatPoint, out NavMeshHit h, 8f, NavMesh.AllAreas) && !float.IsInfinity(h.position.x)) retreatPoint = h.position;
                    }
                    if (Cover.Flat(retreatPoint - Pos) > 3f) GoTo(ref o, retreatPoint, true);
                    else Face(ref o, threat, true);
                    return true;

                case MoveKind.HullDown:
                case MoveKind.Bound:
                case MoveKind.Ambush:
                    if (!arrived && movePoint != Vector3.zero)
                    {
                        if (Cover.Flat(movePoint - Pos) <= Math.Max(3f, StopDistance))
                        {
                            arrived = true;
                            arrivedAt = now;
                            pensAtArrival = PensTaken;
                            shotsHere = 0;
                            if (AiLog.On) AiLog.Change($"{Name}: in its {Describe(Move)} spot.");
                        }
                        else
                        {
                            // Cover behind it: reverse there, front still toward the enemy.
                            bool back = Vector3.Dot(movePoint - Pos, threat) < 0f && Cover.Flat(movePoint - Pos) < 80f;
                            GoTo(ref o, movePoint, back);
                            return true;
                        }
                    }
                    if (Speed > 0.5f) { Halt(ref o); return true; }
                    Face(ref o, Angled(threat), true);
                    return true;

                case MoveKind.Peek:
                    return DrivePeek(ref o, threat, now);
            }
            return false;
        }

        private bool DrivePeek(ref DriverInstructions o, Vector3 threat, float now)
        {
            Brain enemy = moveTargetId != int.MinValue && ById.TryGetValue(moveTargetId, out var eb) ? eb : null;
            switch (peek)
            {
                case PeekStep.ToCover:
                    if (Cover.Flat(movePoint - Pos) <= Math.Max(3f, StopDistance))
                    {
                        arrived = true;
                        peek = PeekStep.Wait;
                        stateSince = now;
                        if (AiLog.On) AiLog.Change($"{Name}: in full cover, waiting for its moment.");
                        Halt(ref o);
                        return true;
                    }
                    GoTo(ref o, movePoint, Vector3.Dot(movePoint - Pos, threat) < 0f);
                    return true;

                case PeekStep.Wait:
                {
                    if (Speed > 0.5f) { Halt(ref o); return true; }
                    bool loaded = MainGun?.Control == null || SafeReload(MainGun) >= 0.99f;
                    bool justFired = enemy != null && enemy.LastFiredTime > stateSince && now - enemy.LastFiredTime < 2f;
                    bool away = enemy != null && !GunOnMe(enemy, 10f);
                    bool timeUp = now - stateSince >= Settings.PeekWaitMax.Value;
                    if (loaded && coverAsk == null && (justFired || away || timeUp))
                    {
                        peekShotsWanted = reloadSeconds <= 4f ? (justFired || away ? 3 : 2) : 1;
                        peek = PeekStep.Dash;
                        stateSince = now;
                        if (AiLog.On)
                            AiLog.Info($"{Name}: peeks ({(justFired ? "target just fired" : away ? "target's gun points away" : "waited long enough")}), " +
                                       $"{peekShotsWanted} shot(s).");
                    }
                    Face(ref o, threat, true);
                    return true;
                }

                case PeekStep.Dash:
                {
                    // Full throttle past the firing point, halt at the measured stopping distance.
                    if (Cover.Flat(peekPoint - Pos) <= StopDistance || Vector3.Dot(peekPoint - Pos, peekPoint - movePoint) < 0f)
                    {
                        peek = PeekStep.Fire;
                        stateSince = now;
                        exposedSince = now;
                        peekShots = 0;
                        Halt(ref o);
                        return true;
                    }
                    Vector3 on = peekPoint - movePoint; on.y = 0f;
                    GoTo(ref o, peekPoint + (on.sqrMagnitude > 0.01f ? on.normalized : threat) * 10f, false);
                    return true;
                }

                case PeekStep.Fire:
                {
                    if (LastHitTaken > exposedSince) peekHit = true;
                    float since = now - Math.Max(exposedSince, lastShotTime > exposedSince ? lastShotTime : exposedSince);
                    bool done = peekShots >= peekShotsWanted && now - lastShotTime > 0.3f;
                    if (done || peekHit || since > 4f)
                    {
                        peek = PeekStep.Back;
                        stateSince = now;
                    }
                    if (Speed > 0.5f) Halt(ref o); else Face(ref o, threat, true);
                    return true;
                }

                case PeekStep.Back:
                {
                    if (Cover.Flat(movePoint - Pos) <= StopDistance || Vector3.Dot(movePoint - Pos, movePoint - peekPoint) < 0f)
                    {
                        peek = PeekStep.Wait;
                        stateSince = now;
                        peeksHere++;
                        Halt(ref o);
                        return true;
                    }
                    Vector3 back = movePoint - peekPoint; back.y = 0f;
                    GoTo(ref o, movePoint + (back.sqrMagnitude > 0.01f ? back.normalized : -threat) * 10f, true);
                    return true;
                }
            }
            return false;
        }

        private static float SafeReload(Gun g)
        {
            try { return g.Control.ReloadFraction; } catch { return 1f; }
        }

        /// <summary>Peek steps where the gun must not fire (moving in or out of cover).</summary>
        internal bool PeekMoving => Move == MoveKind.Peek && (peek == PeekStep.Dash || peek == PeekStep.Back || peek == PeekStep.ToCover);
        internal bool PeekFiring => Move == MoveKind.Peek && peek == PeekStep.Fire;

        /// <summary>Is the main gun already laid on this target's last known position (§6b, 0.3 s re-acquire)?</summary>
        internal bool GunLaidOn(int id)
        {
            var g = MainGun?.Object;
            if (g == null || !Targets.TryGetValue(id, out var t) || Time.time - t.LastSeen > 30f) return false;
            Vector3 to = t.Pos + Vector3.up * 1.5f - g.transform.position;
            return to.sqrMagnitude > 4f && Vector3.Angle(g.transform.forward, to) <= 2.5f;
        }
    }
}
