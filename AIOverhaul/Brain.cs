using System;
using System.Collections.Generic;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using Sprocket.VehicleControl;
using Sprocket.Vehicles.CrewSystems;
using Sprocket.Vehicles.Powertrains.Layouts;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using UnityEngine;

namespace AIOverhaul
{
    internal enum Side { Front = 0, Side = 1, Rear = 2 }

    /// <summary>What one AI vehicle has learned about one enemy.</summary>
    internal sealed class TargetRecord
    {
        public int Id;
        public string Name = "?", Design = "?";
        public Rigidbody Body;
        public float MassKg = -1f;
        public int Shots, Misses, Hits, Penetrations;
        // Per cannon (the gun's pointer): each cannon has its own racks, so its own results and choices.
        public readonly Dictionary<(Side, IntPtr, string), int> Blocked = new();
        public readonly Dictionary<(Side, IntPtr, string), int> Pens = new();
        public readonly Dictionary<IntPtr, string> PreferredAmmo = new(); // what the AI chose for each cannon against this target
        public readonly Dictionary<IntPtr, string> WorkingAmmo = new();   // last type each cannon penetrated it with
        public int Escalation;           // 0 none, 1 flank, 2 close the distance, 3 futile
        public float EscalationTime = -999f;
        public int BlockedSinceEscalation;

        // Seen and judged (once per second).
        public float LastSeen = -999f, LastReported = -999f;
        public Vector3 Pos, Fwd = Vector3.forward;
        public float CanHurt = 0.5f, CanHurtMe = 0.5f;
        public bool HurtKnown, HurtMeKnown;
        public bool Ignored; // crippled and no longer shooting (§6 plan 9)

        public int BlockedWith(Side s, IntPtr gun, string label) => Blocked.TryGetValue((s, gun, label ?? "?"), out int n) ? n : 0;
        public bool Futile => Escalation >= 3;
    }

    /// <summary>One vehicle's extra state and decisions, attached to its CommanderAI (the player's vehicle has one too).</summary>
    internal sealed partial class Brain
    {
        internal static readonly Dictionary<IntPtr, Brain> All = new();
        internal static readonly Dictionary<IntPtr, Brain> ByGunner = new();
        internal static readonly Dictionary<int, Brain> ById = new();
        internal static Brain Current; // set while the vanilla commander ticks

        public readonly CommanderAI C;
        public readonly IntPtr Ptr;
        public string Name = "AI", Design = "?";
        public int OwnId = int.MinValue, TeamId = -1;
        public Team Team;
        public Rigidbody Body;
        public GameObject Root;
        private IntPtr rootPtr;
        public float OwnMassKg = -1f;

        /// <summary>The vehicle the player drives: this mod only watches it, never controls it (§2e).</summary>
        public bool IsPlayer;
        public float LastTick;
        public bool IsActive => Time.time - LastTick < 3f && !KnockedOut;
        /// <summary>Out of the fight: all crew dead, or immobile with its commander dead (latched).</summary>
        public bool KnockedOut;

        // Crew health, from the crew seats: how the AI tells a penetration from a bounce (the game's own
        // "penetrated" flag only means the shell went right through the vehicle).
        private CrewSeat[] seats = Array.Empty<CrewSeat>();
        private float lastCrewHealth = -1f;
        public float CrewFraction = 1f;

        public readonly Dictionary<int, TargetRecord> Targets = new();
        public int TargetId = int.MinValue;
        public float TargetDistance = -1f;
        public float LasedRange = -1f;   // range at the last rangefinder activation on the current target

        public sealed class Gun
        {
            public GunnerAI Gunner;
            public IGunnerControl Control;
            public IntPtr Ptr;
            public LoadTask Task;
            public string Weapon = "?";
            public GameObject Object; // the weapon, for the ammo mod's penetration estimates
            public string[] Types = Array.Empty<string>();
            public bool HadTypes;
            public string LastFired, LastLoaded;
            public float LastReload = -1f;
            public readonly Dictionary<int, string> FiredLabels = new(); // projectile id -> ammo type
            // Autocannon: one result per burst window; ammo changes weighed against the magazine.
            public bool Auto;
            public int MagMax;
            public float LastCounted = -999f, LastShotLog = -999f;
            public int LastCountedKind = -1, Uncounted;
            public string PendingWant;
            public TargetRecord PendingFor;
        }

        /// <summary>A guided missile of its own is steering on its aim line: the gunner must stay on that target.</summary>
        internal bool GuidingMissile()
        {
            for (int i = 0; i < Guns.Count; i++)
                if (Guns[i].Object != null && AmmoBridge.GuidedInFlight(Guns[i].Object) > 0) return true;
            return false;
        }

        /// <summary>Autocannon ammo changes held back while the magazine still had plenty: applied when it runs low.</summary>
        private void CheckPendingAmmo()
        {
            foreach (var g in Guns)
            {
                if (g.Task == null) continue;
                int mag = AmmoBridge.MagazineRounds(g.Task);
                g.Auto = mag >= 0;
                if (!g.Auto) continue;
                if (mag > g.MagMax) g.MagMax = mag;
                if (g.PendingWant == null || mag > Math.Max(3, g.MagMax / 4)) continue;
                string want = g.PendingWant;
                g.PendingWant = null;
                if (AmmoBridge.PreferredType(g.Task) == want) continue;
                AmmoBridge.SetPreferredType(g.Task, want);
                if (AiLog.On) AiLog.Change($"{Name}: '{g.Weapon}' magazine low ({mag} left): next magazine {want} against {g.PendingFor?.Name ?? "its target"}.");
            }
        }
        public readonly List<Gun> Guns = new();
        public Gun MainGun;
        private float nextGunRefresh;
        public bool GunOut, AmmoOut;

        // Plan override (applied through CombatStrategy inputs, see Patches).
        public CommanderPlan? Override;
        public string OverrideReason;
        public bool Retreating;
        public CommanderPlan LastPlan = CommanderPlan.None;
        public int LastPlanTarget = int.MinValue;
        public string AppliedOverrideReason;

        // Facts given to the AI (§2).
        public float TopSpeedEst = -1f, ReverseSpeedEst = -1f, TopSpeedSeen, ReverseSpeedSeen;
        public float TopSpeed => Math.Max(TopSpeedEst, TopSpeedSeen);
        public float ReverseSpeed => Math.Max(ReverseSpeedEst, ReverseSpeedSeen);
        private bool speedsRead;
        public bool IsTD;
        /// <summary>Half the main gun's traverse arc: 180 for a full turret, 0 for a casemate.</summary>
        public float TraverseHalf = 180f;
        private bool tdChecked;
        public float LastFiredTime = -999f;
        private bool reloadLogged;
        public bool GotShotResults; // its gunner AI reports its hits (AI tanks; not the player's)

        // Team data (§2c).
        public bool HasCommander, CommanderLost;
        private int commanderState; // 0 unchecked, 1 checked
        private bool commanderSeenAlive;
        private Commander commanderRole;
        public bool RadioUp = true;   // a working, powered radio (Module Overhaul), checked once a second
        private float nextRadioCheck;
        public bool CanShare => HasCommander && !CommanderLost && RadioUp;

        private bool gunLayersScaled;

        private Brain(CommanderAI c)
        {
            C = c;
            Ptr = c.Pointer;
            try
            {
                var v = c.controlTarget;
                if (v != null)
                {
                    var go = v.gameObject;
                    Name = go != null ? go.name : "AI";
                    Design = Util.Design(Name);
                    OwnId = Raw.Id(v.ID);
                    Name = Util.Tag(Name, OwnId);
                    TeamId = Util.TeamOf(OwnId);
                    Body = go != null ? go.GetComponentInParent<Rigidbody>() : null;
                    Root = go != null ? go.transform.root.gameObject : null;
                    rootPtr = Root != null ? Root.Pointer : IntPtr.Zero;
                    PublishMood();
                    OwnMassKg = Body != null ? Body.mass : -1f;
                    IsPlayer = rootPtr != IntPtr.Zero && rootPtr == Player.Root;
                    if (AiLog.On)
                        AiLog.Info($"{Name}: vehicle registered (id {OwnId:X8}, team {TeamId}, design '{Design}', {OwnMassKg / 1000f:0.0} t" +
                                   $"{(IsPlayer ? ", PLAYER: watched only, never controlled" : "")}).");
                }
            }
            catch (Exception e) { AiLog.Write($"Vehicle registration incomplete: {e.Message}"); }
            Team = Team.Of(TeamId);
            if (OwnId != int.MinValue) ById[OwnId] = this;
            try
            {
                if (Root != null) seats = Root.GetComponentsInChildren<CrewSeat>(true);
                lastCrewHealth = CrewHealth();
                if (AiLog.On) AiLog.Info($"{Name}: {seats.Length} crew seats, crew health {lastCrewHealth:0.0}.");
            }
            catch (Exception e) { AiLog.Write($"{Name}: crew seats unavailable: {e.Message}"); }
            moodSince = Time.time;
        }

        internal static Brain For(CommanderAI c)
        {
            if (c == null) return null;
            if (All.TryGetValue(c.Pointer, out var b)) return b;
            b = new Brain(c);
            All[c.Pointer] = b;
            return b;
        }

        internal static void Forget(IntPtr commander)
        {
            if (!All.TryGetValue(commander, out var b)) return;
            foreach (var g in b.Guns) ByGunner.Remove(g.Ptr);
            All.Remove(commander);
            if (b.OwnId != int.MinValue && ById.TryGetValue(b.OwnId, out var same) && same == b) ById.Remove(b.OwnId);
            AiLog.Info($"{b.Name}: AI released.");
        }

        public Vector3 Pos => Body != null ? Body.position : Vector3.zero;
        public Vector3 Fwd => Body != null ? Body.transform.forward : Vector3.forward;

        // --- fast tick (20 Hz): "just fired" and the fire gate only ------------------------------

        private const float VanillaGate = 0.6f;

        internal void FastUpdate()
        {
            long t0 = Cost.Start();
            try
            {
                CheckReload();
                Cover.Pump();
                if (!IsPlayer && Settings.On) ApplyFireGate();
            }
            catch { }
            Cost.Stop(t0);
        }

        /// <summary>A sudden drop of a gun's reload fraction means it just fired (§2a).</summary>
        private void CheckReload()
        {
            for (int i = 0; i < Guns.Count; i++)
            {
                var g = Guns[i];
                if (g.Control == null) continue;
                float rf;
                try { rf = g.Control.ReloadFraction; } catch { continue; }
                if (IsPlayer && g.Task != null)
                {
                    var l = AmmoBridge.LoadedType(g.Task);
                    if (l != null) g.LastLoaded = l;
                }
                if (g.LastReload >= 0f && rf < g.LastReload - 0.5f)
                {
                    LastFiredTime = Time.time;
                    if (IsPlayer) g.LastFired = g.LastLoaded;
                    if (!reloadLogged && AiLog.On)
                    {
                        reloadLogged = true;
                        AiLog.Info($"{Name}: fired '{g.Weapon}' (reload fraction {g.LastReload:0.00} -> {rf:0.00}); \"just fired\" detection works.");
                    }
                }
                g.LastReload = rf;
            }
        }

        private void ApplyFireGate()
        {
            bool tight = Settings.TightFireGate.Value && TargetDistance > 1f;
            float gate = VanillaGate;
            if (tight)
            {
                float deg = Mathf.Atan2(Math.Max(0.1f, Settings.FireGateHalfSize.Value), TargetDistance) * Mathf.Rad2Deg;
                gate = Mathf.Clamp(deg, Math.Max(0.01f, Settings.FireGateMinDegrees.Value), VanillaGate);
            }
            bool hold = HoldFire || TdMovingHold() || PeekMoving;
            if (PeekFiring) hold = false; // exposed on purpose: take the shot
            if (hold) gate = -1f; // never reached: the gun does not fire
            for (int i = 0; i < Guns.Count; i++)
            {
                var task = Guns[i].Gunner?.currentTask?.TryCast<FireWhenAimedGunnerAITask>();
                if (task == null) continue;
                if (Math.Abs(task.MaxFireAngleDeviation - gate) > 0.0005f) task.MaxFireAngleDeviation = gate;
            }
        }

        /// <summary>Tank destroyers never fire on the move, except while retreating (§6f).</summary>
        private bool TdMovingHold()
        {
            if (!IsTD || RetreatingNow || !Settings.FireDiscipline.Value || Body == null) return false;
            return Body.velocity.sqrMagnitude > 1f; // over 1 m/s
        }

        // --- slow tick (1 Hz) --------------------------------------------------------------------

        private float nextStatus;

        internal void SlowUpdate()
        {
            long t0 = Cost.Start();
            LastTick = Time.time;
            Team.Tick();
            IsPlayer = rootPtr != IntPtr.Zero && rootPtr == Player.Root;
            RefreshGuns();
            CheckPendingAmmo();
            if (!IsPlayer) ScaleGunLayers();
            CheckCommander();
            CheckRadio();
            CheckKnockedOut();
            ReadSpeeds();
            Think();
            if (AiLog.On && Time.time >= nextStatus)
            {
                nextStatus = Time.time + 10f;
                LogStatus();
            }
            Cost.Stop(t0);
        }

        /// <summary>A tank without a commander, or whose commander died, is cut off from team data (§2c).</summary>
        private void CheckCommander()
        {
            try
            {
                if (commanderState == 0)
                {
                    commanderState = 1;
                    var crew = C.crew;
                    Commander role = null;
                    HasCommander = crew != null && crew.TryGetRole(out role) && role != null;
                    commanderRole = role;
                    if (AiLog.On)
                        AiLog.Info($"{Name}: {(HasCommander ? "has a commander: shares data with the team" : "NO COMMANDER: can never send or receive team data")}.");
                }
                if (!HasCommander || CommanderLost || commanderRole == null) return;
                int n = commanderRole.OperateCount;
                if (n > 0) { commanderSeenAlive = true; return; }
                if (!commanderSeenAlive) return;
                CommanderLost = true;
                float eff = -1f;
                try { eff = C.crew.CommandEfficiency; } catch { }
                if (AiLog.On) AiLog.Change($"{Name}: commander killed (command efficiency {eff:0.00}): cut off from allies for the rest of the match.");
            }
            catch (Exception e)
            {
                if (commanderState == 1 && commanderRole == null && !HasCommander) return;
                AiLog.Write($"{Name}: commander check failed: {e.Message}");
                commanderRole = null;
            }
        }

        /// <summary>Team data travels only through a working radio (§2c): a destroyed or unpowered radio cuts the tank off
        /// while it is down; a repaired one reconnects it.</summary>
        private void CheckRadio()
        {
            if (Time.time < nextRadioCheck) return;
            nextRadioCheck = Time.time + 1f;
            bool up = ModuleBridge.RadioWorking(Root);
            if (up == RadioUp) return;
            RadioUp = up;
            if (AiLog.On) AiLog.Change($"{Name}: radio {(up ? "working again: reconnected to the team" : "out (destroyed, missing or unpowered): cut off from team data")}.");
        }

        private float CrewHealth()
        {
            float s = 0f;
            for (int i = 0; i < seats.Length; i++)
            {
                var seat = seats[i];
                if (seat == null) continue;
                try { s += Mathf.Clamp01(seat.HealthFraction); } catch { }
            }
            return s;
        }

        private void CheckKnockedOut()
        {
            if (seats.Length > 0) CrewFraction = CrewHealth() / seats.Length;
            if (KnockedOut) return;
            bool immobile = false;
            try { immobile = C.combat != null && C.combat.Immobile; } catch { }
            if (!((seats.Length > 0 && CrewFraction <= 0.01f) || (CommanderLost && immobile))) return;
            KnockedOut = true;
            if (AiLog.On) AiLog.Change($"{Name}: KNOCKED OUT ({(CrewFraction <= 0.01f ? "crew dead" : "immobile, commander dead")}).");
        }

        /// <summary>Did the last hit hurt the crew (a penetration)? Compares crew health with the last hit's reading.</summary>
        internal bool HurtSinceLastHit()
        {
            float now = CrewHealth();
            bool hurt = lastCrewHealth >= 0f && now < lastCrewHealth - 0.01f;
            lastCrewHealth = now;
            return hurt;
        }

        /// <summary>Own top and reverse speed: the game's design estimate, corrected upward by the fastest seen.</summary>
        private void ReadSpeeds()
        {
            if (Body != null)
            {
                float v = Vector3.Dot(Body.velocity, Body.transform.forward);
                if (v > TopSpeedSeen) TopSpeedSeen = v;
                if (-v > ReverseSpeedSeen) ReverseSpeedSeen = -v;
            }
            if (speedsRead || Root == null) return;
            speedsRead = true;
            try
            {
                var pt = Root.GetComponentInChildren<VehiclePowertrain>();
                if (pt == null) { AiLog.Info($"{Name}: no powertrain found; speeds will be measured."); return; }
                var ri = pt.RunInfoEstimation;
                TopSpeedEst = ri.MaxSpeed;
                if (ri.minOutputRPM < 0f && ri.maxOutputRPM > 0f) ReverseSpeedEst = TopSpeedEst * -ri.minOutputRPM / ri.maxOutputRPM;
                if (AiLog.On)
                    AiLog.Info($"{Name}: top speed {TopSpeedEst * Util.MsToMph:0} mph, reverse " +
                               $"{(ReverseSpeedEst > 0f ? $"{ReverseSpeedEst * Util.MsToMph:0} mph" : "unknown (measured in battle)")}" +
                               $"{(TopSpeedEst * Util.MsToMph < Settings.ScoutMinMph.Value ? " -> too slow to scout" : "")}" +
                               $"{(ReverseSpeedEst > 0f && ReverseSpeedEst * Util.MsToMph < Settings.PeekMinReverseMph.Value ? " -> no peek and fire" : "")}" +
                               $" (design estimate {ri.MaxSpeed:0.0}, output rpm {ri.minOutputRPM:0}..{ri.maxOutputRPM:0}, circumference {ri.outputCircumference:0.00}).");
            }
            catch (Exception e) { AiLog.Write($"{Name}: speed estimate failed: {e.Message}"); }
        }

        /// <summary>A tank whose main gun has no turret, or a turret that can't turn all the way round, is a tank destroyer (§6f).</summary>
        private void DetectTD(GameObject weapon)
        {
            tdChecked = true;
            string why = null;
            try
            {
                bool casemate = false;
                try { casemate = C.combat != null && C.combat.Casemate; } catch { }
                if (casemate) why = "casemate";
                else if (Root != null && weapon != null)
                {
                    TraverseMotor ring = null;
                    var motors = Root.GetComponentsInChildren<TraverseMotor>(true);
                    for (int i = 0; i < motors.Length; i++)
                    {
                        var m = motors[i];
                        var ct = m?.ControlledTransform;
                        if (ct == null || !weapon.transform.IsChildOf(ct.transform)) continue;
                        // The main ring: the one nearest the hull (not itself carried by another ring found).
                        if (ring == null || ring.ControlledTransform.transform.IsChildOf(ct.transform)) ring = m;
                    }
                    if (ring == null) why = "no turret";
                    else
                    {
                        var bp = ring.TraverseBlueprintSlot?.Blueprint;
                        int min = bp != null ? bp.MinAngle : 0, max = bp != null ? bp.MaxAngle : 0;
                        bool limited = !(min == 0 && max == 0) && max - min < 359;
                        if (AiLog.On) AiLog.Info($"{Name}: main gun turret ring traverse limits {min}..{max} (raw values).");
                        if (limited) { why = $"turret limited to {min}..{max} degrees"; TraverseHalf = (max - min) * 0.5f; }
                    }
                }
            }
            catch (Exception e) { AiLog.Write($"{Name}: tank destroyer check failed: {e.Message}"); }
            IsTD = why != null;
            if (IsTD && TraverseHalf >= 180f) TraverseHalf = 0f; // casemate or no turret: the hull aims the gun
            if (AiLog.On) AiLog.Change($"{Name}: {(IsTD ? $"TANK DESTROYER ({why}): never flanks, never fires on the move" : "full-traverse turret")}.");
        }

        /// <summary>A periodic summary of what this vehicle is doing and what it knows.</summary>
        private void LogStatus()
        {
            try
            {
                var c = C.combat;
                if (c == null) return;
                string target = "no target";
                if (TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var r))
                    target = $"target {r.Name} at {TargetDistance:0} m ({r.Shots} shots, {r.Hits} hits, {r.Penetrations} penetrations" +
                             $"{(r.Escalation > 0 ? $", escalation {r.Escalation}" : "")}; can hurt it {Judged(r.CanHurt, r.HurtKnown)}, " +
                             $"it can hurt me {Judged(r.CanHurtMe, r.HurtMeKnown)})";
                if (IsPlayer)
                {
                    AiLog.Info($"{Name} STATUS (player): {target}; commander {(CanShare ? "alive" : "none/killed")}.");
                    return;
                }
                AiLog.Info($"{Name} STATUS: mood {Mood}{(Contact ? "" : " (no contact yet)")}, plan {c.Plan}{(Override != null ? $" (mod: {OverrideReason})" : "")}, " +
                           $"approach {c.AttackApproachType}{(activeOrder != null ? $", order: {activeOrder}" : "")}; {target}; " +
                           $"odds {Odds:0.00}, health {Health:0.00}{(Detected ? ", detected" : "")}; " +
                           $"sees {c.VisibleHostileVehicleCount} enemies, {c.NearbyActiveAllyCount}/{c.NearbyAllyCount} allies active, team {Team.Active} active; " +
                           $"taken penetrations {c.ReceivedPenetrations:0.0}" +
                           $"{(HoldFire ? $"; HOLDING FIRE ({holdFireReason})" : "")}{(IsTD ? "; tank destroyer" : "")}" +
                           $"{(CanShare ? "" : "; cut off from team data")}{(c.Immobile ? "; IMMOBILE" : "")}{(Retreating ? "; RETREATING" : "")}.");
            }
            catch (Exception e) { AiLog.Write($"{Name}: status failed: {e.Message}"); }
        }

        private static string Judged(float v, bool known) => known ? $"{v:0.00}" : $"~{v:0.00} (guess)";

        /// <summary>Why the game's own plan logic (inlined in CommanderAI.CombatUpdate) picked this plan.</summary>
        internal static string VanillaReason(CombatStrategy c, CommanderPlan plan)
        {
            try
            {
                if (c.Immobile) return "game: vehicle cannot move, holds position";
                int hostiles = c.NearbyActiveHostileCount;
                switch (c.AttackApproachType)
                {
                    case AttackApproachType.Passive:
                        return "game: passive approach, no manoeuvre";
                    case AttackApproachType.Aggressive:
                        return hostiles > 0 ? $"game: aggressive, {hostiles} active enemies nearby -> flank"
                                            : "game: aggressive, no active enemy nearby -> close in";
                    case AttackApproachType.Defensive:
                        if (plan == CommanderPlan.FallBack)
                        {
                            if (c.ReceivedPenetrations > 0f) return $"game: defensive and penetrated recently ({c.ReceivedPenetrations:0.0}) -> fall back";
                            if (hostiles > c.NearbyActiveAllyCount + 1) return $"game: defensive, outnumbered ({hostiles} enemies vs {c.NearbyActiveAllyCount} allies) -> fall back";
                            return "game: defensive, most nearby allies knocked out -> fall back";
                        }
                        return "game: defensive, not threatened -> hold";
                    default: // Balanced
                        if (hostiles > 0) return $"game: balanced, {hostiles} active enemies nearby -> flank";
                        if (plan == CommanderPlan.CloseDistance)
                            return c.AttacksFromCurrentPosition > c.MaxAttacksFromCurrentPosition
                                ? $"game: balanced, fired {c.AttacksFromCurrentPosition} shots from this spot (limit {c.MaxAttacksFromCurrentPosition}) -> relocate closer"
                                : $"game: balanced, no shot from this spot in {c.TimeSincePositionEnter:0} s -> close in";
                        return "game: balanced, firing from current spot -> hold";
                }
            }
            catch { return "game"; }
        }

        // --- targets -----------------------------------------------------------------------------

        /// <summary>Notes every target in the vanilla priority list as seen (position, facing) and reports sightings.</summary>
        internal void SeeTargets(IntPtr buffer)
        {
            int n = Math.Min(8, Raw.PrioritizedCount(buffer));
            if (n < 1) return;
            IntPtr array = Raw.PrioritizedArray(buffer);
            float now = Time.time;
            for (int i = 0; i < n; i++)
            {
                if (!Raw.ReadTarget(array, i, out var t)) continue;
                var rec = Record(t.Id, t.Transform);
                rec.LastSeen = now;
                if (rec.Body != null) { rec.Pos = rec.Body.position; rec.Fwd = rec.Body.transform.forward; }
                else rec.Pos = t.Centroid;
                if (now - rec.LastReported >= 5f)
                {
                    rec.LastReported = now;
                    var r = new Report { Kind = ReportKind.Sighting, EnemyId = t.Id, Position = rec.Pos, Time = now };
                    own.Apply(r);
                    Team.Transmit(this, r);
                }
            }
        }

        /// <summary>Reads the highest-priority target (after any re-ordering) and reacts to a change.</summary>
        internal void UpdateTarget()
        {
            if (Raw.TopTarget(SafePtr(() => C.prioritizedTargets), out var t))
            {
                TargetDistance = t.Distance;
                var rec = Record(t.Id, t.Transform);
                if (t.Id != TargetId)
                {
                    int old = TargetId;
                    TargetId = t.Id;
                    if (AiLog.On)
                        AiLog.Info($"{Name}: target -> {rec.Name} ({t.Id:X8}) at {t.Distance:0} m" +
                                   $"{(rec.MassKg > 0 ? $", {rec.MassKg / 1000f:0.0} t vs own {OwnMassKg / 1000f:0.0} t" : "")}" +
                                   $"{(old != int.MinValue ? $" (was {old:X8})" : "")}.");
                    UseKnownAmmo(rec);
                    ApplyAmmoFor(rec, "target changed");
                    LasedRange = -1f;
                }
                // Ranging: once on a new target, again when its range has changed by more than 15 %.
                if (!IsPlayer && Root != null && rec.Body != null && Body != null &&
                    (LasedRange < 0f || Math.Abs(t.Distance - LasedRange) > 0.15f * LasedRange))
                {
                    LasedRange = Math.Max(1f, t.Distance);
                    Vector3 from = Body.position + Vector3.up * 2f;
                    ModuleBridge.LaserRangefinderActivated(Root, from, rec.Body.worldCenterOfMass - from);
                }
            }
            else if (TargetId != int.MinValue)
            {
                AiLog.Info($"{Name}: no target in sight.");
                TargetId = int.MinValue;
                TargetDistance = -1f;
            }
        }

        internal TargetRecord Record(int id, IntPtr transform = default)
        {
            if (!Targets.TryGetValue(id, out var r)) Targets[id] = r = new TargetRecord { Id = id };
            if (r.Body == null && transform == IntPtr.Zero && ById.TryGetValue(id, out var other) && other.Body != null)
            {
                r.Body = other.Body;
                r.Name = other.Name;
                r.Design = other.Design;
                r.MassKg = other.OwnMassKg;
            }
            if (r.Body == null && transform != IntPtr.Zero)
            {
                try
                {
                    var tr = new Transform(transform);
                    r.Body = tr.GetComponentInParent<Rigidbody>();
                    r.Name = r.Body != null ? r.Body.gameObject.name : tr.root.gameObject.name;
                    r.Design = Util.Design(r.Name);
                    r.Name = Util.Tag(r.Name, id);
                    r.MassKg = r.Body != null ? r.Body.mass : -1f;
                }
                catch { }
            }
            return r;
        }

        private static IntPtr SafePtr(Func<Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase> get)
        {
            try { var o = get(); return o == null ? IntPtr.Zero : o.Pointer; } catch { return IntPtr.Zero; }
        }

        private void RefreshGuns()
        {
            if (Time.time < nextGunRefresh) return;
            nextGunRefresh = Time.time + 5f;
            try
            {
                var gunners = C.gunners;
                if (gunners == null) return;
                for (int i = 0; i < gunners.Length; i++)
                {
                    var g = gunners[i];
                    if (g == null) continue;
                    var gun = Guns.Find(x => x.Ptr == g.Pointer);
                    if (gun == null)
                    {
                        gun = new Gun { Gunner = g, Ptr = g.Pointer };
                        Guns.Add(gun);
                        ByGunner[g.Pointer] = this;
                    }
                    try { gun.Control = g.Gunner; } catch { gun.Control = null; }
                    if (gun.Task != null && !gun.Task.WasCollected)
                    {
                        gun.Types = AmmoBridge.AvailableTypes(gun.Task);
                        if (gun.Types.Length > 0) gun.HadTypes = true;
                        continue;
                    }
                    GameObject weapon = null;
                    try { weapon = gun.Control?.WeaponGameObject; } catch { }
                    if (weapon != null) { gun.Weapon = weapon.name; gun.Object = weapon; }
                    gun.Task = AmmoBridge.TaskForWeapon(weapon);
                    if (gun.Task != null)
                    {
                        gun.Types = AmmoBridge.AvailableTypes(gun.Task);
                        if (gun.Types.Length > 0) gun.HadTypes = true;
                        if (AiLog.On)
                            AiLog.Info($"{Name}: weapon '{gun.Weapon}' loads {string.Join("/", gun.Types)} " +
                                       $"(next: {AmmoBridge.WantedType(gun.Task) ?? "none"}).");
                    }
                }
                // Main gun: the first cannon (a weapon the ammo mod loads), else the first weapon.
                MainGun = Guns.Find(x => x.Task != null && x.Object != null) ?? Guns.Find(x => x.Object != null);
                if (!tdChecked && MainGun != null) DetectTD(MainGun.Object);

                bool anyGun = false, anyCannon = false, anyAmmo = false, everAmmo = false;
                foreach (var g in Guns)
                {
                    bool alive = g.Control != null && g.Object != null;
                    if (alive) anyGun = true;
                    if (g.Task == null) continue;
                    anyCannon = true;
                    if (g.Types.Length > 0) anyAmmo = true;
                    if (g.HadTypes) everAmmo = true;
                }
                GunOut = Guns.Count > 0 && !anyGun;
                AmmoOut = AmmoBridge.Available && anyCannon && everAmmo && !anyAmmo;
            }
            catch (Exception e) { AiLog.Write($"{Name}: weapon refresh failed: {e.Message}"); }
        }

        private void ScaleGunLayers()
        {
            if (gunLayersScaled) return;
            gunLayersScaled = true;
            try
            {
                var layers = C.gunLayers;
                if (layers == null) return;
                float k = Math.Max(0f, Settings.AimErrorScale.Value);
                for (int i = 0; i < layers.Length; i++)
                {
                    var l = layers[i];
                    if (l == null) continue;
                    float r = l.maxRangeError, v = l.maxVelocityError;
                    if (AiLog.On)
                        AiLog.Info($"{Name}: gun layer {i}: range error {r:0.###}, speed error {v:0.###}, lead speed {l.LeadSpeed:0} m/s" +
                                   $"{(Math.Abs(k - 1f) > 0.001f ? $" -> scaled x{k:0.##}" : "")}.");
                    if (Math.Abs(k - 1f) <= 0.001f) continue;
                    l.maxRangeError = r * k;
                    l.maxVelocityError = v * k;
                }
            }
            catch (Exception e) { AiLog.Write($"{Name}: gun layer setup failed: {e.Message}"); }
        }

        internal Gun GunOf(IntPtr gunner) => Guns.Find(g => g.Ptr == gunner);

        /// <summary>True for guns whose hits should steer ammo and tactics (cannons when the ammo mod is present).</summary>
        private static bool Counts(Gun g) => g == null || !AmmoBridge.Available || g.Task != null;

        // --- shots and results (shooter side) ----------------------------------------------------

        internal void OnFired(Gun gun, int projectileId)
        {
            string label = gun.Task != null ? AmmoBridge.LoadedType(gun.Task) : null;
            gun.LastFired = label;
            LastFiredTime = Time.time;
            if (gun.FiredLabels.Count > 64) gun.FiredLabels.Clear();
            gun.FiredLabels[projectileId] = label;
            if (gun == MainGun) OnOwnShot();
            if (!Counts(gun)) return;
            if (TargetId != int.MinValue)
            {
                var rec = Record(TargetId);
                rec.Shots++;
                float now = Time.time;
                bool quiet = gun.Auto && now - gun.LastShotLog < Settings.AutocannonBurstWindow.Value;
                if (!quiet) gun.LastShotLog = now;
                if (AiLog.On && !quiet)
                    AiLog.Info($"{Name}: fired {label ?? "round"} from '{gun.Weapon}' at {rec.Name} ({TargetDistance:0} m), " +
                               $"shot {rec.Shots} at it ({rec.Hits} hits, {rec.Penetrations} penetrations so far).");
            }
        }

        internal static Side SideOf(short bearing)
        {
            int b = ((bearing % 360) + 540) % 360 - 180; // -180..179
            int a = Math.Abs(b);
            return a <= 45 ? Side.Front : a >= 135 ? Side.Rear : Side.Side;
        }

        internal void OnResult(Gun gun, int targetId, bool hit, short bearing, bool penetrated, string label)
        {
            GotShotResults = true;
            var rec = Record(targetId);
            ById.TryGetValue(targetId, out var victim);
            if (hit && victim != null)
            {
                // The game reports "penetrated" only when the shell left the far side: crew hurt counts too.
                bool passedThrough = penetrated;
                penetrated = victim.HurtSinceLastHit() || passedThrough || victim.KnockedOut;
                float r = Body != null ? Vector3.Distance(victim.Pos, Pos) : Math.Max(0f, TargetDistance);
                victim.HitBy(this, SideOf(bearing), r, penetrated);
            }
            // An autocannon's burst counts as one result: same outcome inside the window is skipped.
            if (gun != null && gun.Auto)
            {
                float now = Time.time;
                int kind = !hit ? 0 : penetrated ? 2 : 1;
                if (kind == gun.LastCountedKind && now - gun.LastCounted < Settings.AutocannonBurstWindow.Value)
                {
                    gun.Uncounted++;
                    if (hit) rec.Hits++; else rec.Misses++;
                    if (penetrated) rec.Penetrations++;
                    return;
                }
                if (gun.Uncounted > 0 && AiLog.On) AiLog.Info($"{Name}: '{gun.Weapon}' burst: {gun.Uncounted} more rounds with the same result, counted once.");
                gun.Uncounted = 0;
                gun.LastCounted = now;
                gun.LastCountedKind = kind;
            }
            if (!Counts(gun))
            {
                if (AiLog.On) AiLog.Info($"{Name}: secondary weapon '{gun?.Weapon}' {(hit ? penetrated ? "penetrated" : "hit (blocked)" : "missed")} {rec.Name}.");
                return;
            }
            if (!hit)
            {
                rec.Misses++;
                if (AiLog.On) AiLog.Info($"{Name}: {label ?? "round"} missed {rec.Name}.");
                return;
            }
            rec.Hits++;
            var side = SideOf(bearing);
            string key = label ?? "?";
            IntPtr gp = gun?.Ptr ?? IntPtr.Zero;

            // What it learned about that design's armour: kept, and passed to the team (§2b, §2c).
            float range = rec.Body != null && Body != null ? Vector3.Distance(rec.Body.position, Body.position) : Math.Max(0f, TargetDistance);
            float penMm = gun?.Object != null && label != null ? AmmoBridge.PenetrationAt(gun.Object, label, range) : -1f;
            var report = new Report
            {
                Kind = ReportKind.Armour, TargetDesign = rec.Design, OwnDesign = Design, Weapon = gun?.Weapon ?? "?", Ammo = key,
                Side = side, Range = range, PenMm = penMm, Penetrated = penetrated, Time = Time.time,
            };
            own.Apply(report);
            Team.Transmit(this, report);

            if (penetrated)
            {
                rec.Penetrations++;
                rec.Pens[(side, gp, key)] = rec.Pens.TryGetValue((side, gp, key), out int p) ? p + 1 : 1;
                if (label != null) rec.WorkingAmmo[gp] = label;
                rec.BlockedSinceEscalation = 0;
                if (AiLog.On) AiLog.Info($"{Name}: {key} from '{gun?.Weapon}' PENETRATED {rec.Name} ({side}, bearing {bearing}, {range:0} m, round {penMm:0} mm).");
                return;
            }
            int blocked = rec.Blocked[(side, gp, key)] = rec.BlockedWith(side, gp, key) + 1;
            rec.BlockedSinceEscalation++;
            if (AiLog.On)
                AiLog.Info($"{Name}: {key} from '{gun?.Weapon}' blocked by {rec.Name} ({side}, bearing {bearing}, {range:0} m, round {penMm:0} mm); " +
                           $"{blocked} blocked with it on that side.");

            if (!Settings.On || IsPlayer) return;
            // Only the cannon that was blocked switches, and only to a type its own racks hold.
            string better = gun != null ? BetterAmmo(rec, side, gun, label) : null;
            if (Settings.AmmoSwitching.Value && better != null && blocked >= Math.Max(1, Settings.BlockedHitsBeforeAmmoSwitch.Value))
            {
                rec.PreferredAmmo[gp] = better;
                ApplyAmmoFor(rec, $"{key} cannot penetrate its {side.ToString().ToLower()} at {TargetDistance:0} m");
                return;
            }
            if (Settings.AdaptiveTactics.Value && better == null &&
                rec.BlockedSinceEscalation >= Math.Max(1, Settings.BlockedHitsBeforePlanChange.Value))
                Escalate(rec, side);
        }

        // --- hits taken (victim side, §2d) -------------------------------------------------------

        public float LastHitTaken = -999f;
        public int PensTaken;

        /// <summary>The victim's side of a hit reported by the shooter's gunner (§2d).</summary>
        internal void HitBy(Brain shooter, Side side, float range, bool pen)
        {
            float now = Time.time;
            bool burst = now - LastHitTaken < 1f && !pen; // autocannon rounds: learn once per burst
            LastHitTaken = now;
            if (burst) return;
            if (pen) PensTaken++;
            // It only learns about the gun if it knows who fired: an enemy it has seen recently.
            if (!Targets.TryGetValue(shooter.OwnId, out var known) || now - known.LastSeen > 30f)
            {
                if (AiLog.On) AiLog.Info($"{Name}: hit on its {side.ToString().ToLower()} by an unseen enemy ({(pen ? "penetrated" : "blocked")}).");
                if (shooter.Body != null) OnUnseenHit(shooter.Pos); // the shot's direction, not the shooter's identity
                return;
            }
            var r = new Report
            {
                Kind = ReportKind.Gun, TargetDesign = shooter.Design, OwnDesign = Design, Side = side,
                Range = range, Penetrated = pen, Time = now,
            };
            own.Apply(r);
            Team.Transmit(this, r);
            if (AiLog.On)
                AiLog.Info($"{Name}: was hit on its {side.ToString().ToLower()} by {shooter.Name} at {range:0} m: " +
                           $"its gun {(pen ? "GOT THROUGH" : "was blocked")}.");
        }

        internal void OnHitTaken(Sprocket.Vehicles.ControlHitEventArgs e)
        {
            float now = Time.time;
            if (now - LastHitTaken < 0.25f) return; // already learned from the shooter's report
            LastHitTaken = now;
            bool pen = e.Effectiveness != Sprocket.Vehicles.HitEffectiveness.Ineffective;
            if (pen) PensTaken++;

            // Who fired: an enemy it knows of that has just fired.
            Brain shooter = null;
            float best = 1.5f;
            foreach (var rec in Targets.Values)
            {
                if (now - rec.LastSeen > 30f || !ById.TryGetValue(rec.Id, out var eb)) continue;
                float dt = now - eb.LastFiredTime;
                if (dt >= 0f && dt < best) { best = dt; shooter = eb; }
            }
            if (shooter == null)
            {
                if (AiLog.On) AiLog.Info($"{Name}: was hit ({e.Effectiveness}) by an unknown shooter.");
                return;
            }
            Vector3 me = Pos, them = shooter.Pos;
            float range = Vector3.Distance(me, them);
            var side = Util.SideFacing(me, Fwd, them);
            var r = new Report
            {
                Kind = ReportKind.Gun, TargetDesign = shooter.Design, OwnDesign = Design, Side = side,
                Range = range, Penetrated = pen, Time = now,
            };
            own.Apply(r);
            Team.Transmit(this, r);
            if (AiLog.On)
                AiLog.Info($"{Name}: was hit ({e.Effectiveness}) on its {side.ToString().ToLower()} by {shooter.Name} at {range:0} m: " +
                           $"its gun {(pen ? "CAN" : "could not")} get through.");

            // The player's tank has no gunner AI reporting its hits, so its result is taken from here (§2e).
            if (shooter.IsPlayer && !shooter.GotShotResults) shooter.ReportPlayerHit(this, pen, range);
        }

        private void ReportPlayerHit(Brain victim, bool pen, float range)
        {
            var gun = MainGun;
            string label = gun?.LastFired;
            float penMm = gun?.Object != null && label != null ? AmmoBridge.PenetrationAt(gun.Object, label, range) : -1f;
            var r = new Report
            {
                Kind = ReportKind.Armour, TargetDesign = victim.Design, OwnDesign = Design, Weapon = gun?.Weapon ?? "?", Ammo = label ?? "?",
                Side = Util.SideFacing(victim.Pos, victim.Fwd, Pos), Range = range, PenMm = penMm, Penetrated = pen, Time = Time.time,
            };
            own.Apply(r);
            Team.Transmit(this, r);
        }

        // --- ammunition --------------------------------------------------------------------------

        /// <summary>
        /// The type in this cannon's own racks that penetrates most at the target's distance, if it beats
        /// `label` by 5% and has not yet failed on this side; null otherwise. Falls back to the fixed
        /// ranking when the ammo mod cannot estimate penetration.
        /// </summary>
        private string BetterAmmo(TargetRecord rec, Side side, Gun gun, string label)
        {
            if (!AmmoBridge.Available || gun?.Task == null || gun.Task.WasCollected) return null;
            int threshold = Math.Max(1, Settings.BlockedHitsBeforeAmmoSwitch.Value);
            var types = gun.Types;
            float distance = Math.Max(0f, TargetDistance);

            float current = label != null ? AmmoBridge.PenetrationAt(gun.Object, label, distance) : 0f;
            if (current >= 0f)
            {
                string best = null;
                float bestPen = current * 1.05f;
                var seen = AiLog.On ? new List<string>() : null;
                bool estimates = true;
                foreach (var t in types)
                {
                    float pen = AmmoBridge.PenetrationAt(gun.Object, t, distance);
                    if (pen < 0f) { best = null; estimates = false; break; } // no estimate: use the ranking
                    seen?.Add($"{t} {pen:0}");
                    if (pen <= bestPen || BlockedCount(rec, side, gun, t, distance) >= threshold) continue;
                    best = t;
                    bestPen = pen;
                }
                if (estimates)
                {
                    if (seen != null)
                        AiLog.Info($"{Name}: '{gun.Weapon}' penetration at {distance:0} m: {string.Join(", ", seen)} mm" +
                                   $" (current {label ?? "?"} {current:0} mm).");
                    return best;
                }
            }

            int rank = AmmoBridge.PenetrationRank(label);
            string bestRanked = null;
            foreach (var t in types)
            {
                int r = AmmoBridge.PenetrationRank(t);
                if (r <= rank || BlockedCount(rec, side, gun, t, distance) >= threshold) continue;
                bestRanked = t;
                rank = r;
            }
            return bestRanked;
        }

        /// <summary>Before firing: if this or an allied tank of the same design already learned a type won't work on the side shown, start with a better one.</summary>
        private void UseKnownAmmo(TargetRecord rec)
        {
            if (!Settings.On || IsPlayer || !Settings.AmmoSwitching.Value || !AmmoBridge.Available || Body == null) return;
            float dist = Math.Max(0f, TargetDistance);
            var side = rec.Body != null ? Util.SideFacing(rec.Body.position, rec.Body.transform.forward, Body.position) : Side.Front;
            int threshold = Math.Max(1, Settings.BlockedHitsBeforeAmmoSwitch.Value);
            foreach (var gun in Guns)
            {
                if (gun.Task == null || gun.Task.WasCollected || rec.PreferredAmmo.ContainsKey(gun.Ptr)) continue;
                foreach (var t in gun.Types)
                    if (KnownPenetrates(rec.Design, side, gun.Weapon, t, dist)) { rec.WorkingAmmo[gun.Ptr] = t; break; }
                if (rec.WorkingAmmo.ContainsKey(gun.Ptr)) continue;
                string now = AmmoBridge.WantedType(gun.Task) ?? AmmoBridge.LoadedType(gun.Task);
                if (now == null || DesignBlocked(rec.Design, side, gun.Weapon, now, dist) < threshold) continue;
                string better = BetterAmmo(rec, side, gun, now);
                if (better == null) continue;
                rec.PreferredAmmo[gun.Ptr] = better;
                if (AiLog.On) AiLog.Change($"{Name}: knows {now} is blocked by the {rec.Design}'s {side.ToString().ToLower()}: starts with {better}.");
            }
        }

        /// <summary>Tells each cannon what to load against this target (null: the ammo mod's defaults).</summary>
        internal void ApplyAmmoFor(TargetRecord rec, string why)
        {
            if (!Settings.On || IsPlayer || !Settings.AmmoSwitching.Value || !AmmoBridge.Available) return;
            foreach (var gun in Guns)
            {
                if (gun.Task == null || gun.Task.WasCollected) continue;
                if (!rec.PreferredAmmo.TryGetValue(gun.Ptr, out string want)) rec.WorkingAmmo.TryGetValue(gun.Ptr, out want);
                // Never ask a cannon for a type its own racks do not hold.
                if (want != null && Array.IndexOf(gun.Types, want) < 0) want = null;
                string before = AmmoBridge.PreferredType(gun.Task);
                if (before == want) continue;
                if (want != null && !Autocannon(gun, rec, want, before)) continue;
                AmmoBridge.SetPreferredType(gun.Task, want);
                if (AiLog.On) AiLog.Change($"{Name}: '{gun.Weapon}' now loads {want ?? "its default ammunition"} against {rec.Name} ({why}).");
            }
        }

        /// <summary>
        /// Whether an autocannon changes to this type now. A change empties the gun for the whole magazine
        /// swap, so it happens at once only when the mounted type keeps failing; otherwise it waits for the
        /// magazine to run low. False also when no magazine of the type is left.
        /// </summary>
        private bool Autocannon(Gun gun, TargetRecord rec, string want, string before)
        {
            float cost = AmmoBridge.SwitchSeconds(gun.Task, want);
            if (cost < 0f) return false;
            if (cost == 0f) { gun.PendingWant = null; return true; }
            int mag = AmmoBridge.MagazineRounds(gun.Task);
            bool failing = rec.PreferredAmmo.TryGetValue(gun.Ptr, out var p) && p == want;
            if (mag <= 0 || failing) { gun.PendingWant = null; return true; }
            if (gun.PendingWant != want && AiLog.On)
                AiLog.Info($"{Name}: '{gun.Weapon}' keeps its magazine ({mag} rounds) and changes to {want} when it runs low (change takes {cost:0.#} s).");
            gun.PendingWant = want;
            gun.PendingFor = rec;
            return false;
        }

        private void Escalate(TargetRecord rec, Side side)
        {
            float now = Time.time;
            if (now - rec.EscalationTime < Settings.PlanChangeInterval.Value) return;
            int next = rec.Escalation switch
            {
                0 => side == Side.Front ? 1 : 2,
                1 => 2,
                _ => 3,
            };
            if (next == rec.Escalation) return;
            rec.Escalation = next;
            rec.EscalationTime = now;
            rec.BlockedSinceEscalation = 0;
            string what = next switch { 1 => IsTD ? "close in (a tank destroyer never flanks)" : "flank it", 2 => "close the distance", _ => "give up on it (futile)" };
            if (AiLog.On)
                AiLog.Change($"{Name}: {rec.Hits - rec.Penetrations} hits failed to penetrate {rec.Name} (last on its {side.ToString().ToLower()}), " +
                           $"no better ammunition: will {what}.");
        }

        /// <summary>The smoke hook (planned, inactive): a retreat would be covered with smoke grenades fired toward the threat.</summary>
        private void OnRetreatStarted(string why)
        {
            // No smoke module exists yet. When it does:
            // var smoke = SmokeLaunchers.For(this);
            // if (smoke != null && smoke.Ready) smoke.FireToward(threatDirection);
            if (AiLog.On) AiLog.Change($"{Name}: retreat started ({why}); retreat: no smoke module.");
        }
    }
}
