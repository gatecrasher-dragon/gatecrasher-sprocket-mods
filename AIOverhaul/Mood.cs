using System;
using System.Collections.Generic;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using UnityEngine;

namespace AIOverhaul
{
    internal enum Mood { Calm, Aggressive, Defensive, Fearful, Sneaky }

    /// <summary>Situation scores, mood, plan choice and fire discipline (TACTICS-DESIGN.md §3–§6).</summary>
    internal sealed partial class Brain
    {
        // What this tank learned itself: always available to it, even when cut off from the team.
        private readonly Knowledge own = new();

        public Mood Mood = Mood.Calm;
        private float moodSince, fearRecoverSince = -1f;
        private string moodReason = "spawned";
        public bool Contact;

        public float Health = 1f, Odds = 1f;
        public bool Detected;
        private int enemiesKnown, alliesNear;
        private const float OddsRadius = 1500f;

        public bool HoldFire, RetreatingNow;
        private string holdFireReason;
        private bool regrouping;
        private string activeOrder;
        public bool LastOrderIsAttack;

        private CommanderPlan? planWant;
        private string planWhy;
        private float planSince = -999f;

        // --- knowledge lookups: own findings, plus the team's when it can receive (§2c) --------------

        private bool TryArmour(string design, Side side, out Knowledge.Armour a)
        {
            bool f1 = own.ArmourOf.TryGetValue((design, side), out a);
            if (!CanShare || !Team.Know.ArmourOf.TryGetValue((design, side), out var t)) return f1;
            if (!f1) { a = t; return true; }
            a.BlockedBy = Math.Max(a.BlockedBy, t.BlockedBy);
            a.PenBy = Math.Min(a.PenBy, t.PenBy);
            return true;
        }

        private bool TryGun(string enemyDesign, Side side, out Knowledge.Gun g)
        {
            var key = (enemyDesign, Design, side);
            bool f1 = own.Guns.TryGetValue(key, out g);
            if (!CanShare || !Team.Know.Guns.TryGetValue(key, out var t)) return f1;
            if (!f1) { g = t; return true; }
            g.Pens = Math.Max(g.Pens, t.Pens);
            g.Blocked = Math.Max(g.Blocked, t.Blocked);
            g.PenMaxRange = Math.Max(g.PenMaxRange, t.PenMaxRange);
            g.BlockedMinRange = Math.Min(g.BlockedMinRange, t.BlockedMinRange);
            return true;
        }

        private bool TryDirect(string targetDesign, Side side, string weapon, string ammo, out Knowledge.Direct d)
        {
            var key = (targetDesign, side, Design, weapon ?? "?", ammo ?? "?");
            bool f1 = own.Results.TryGetValue(key, out d);
            if (!CanShare || !Team.Know.Results.TryGetValue(key, out var t)) return f1;
            if (!f1) { d = t; return true; }
            d.Pens = Math.Max(d.Pens, t.Pens);
            d.Blocked = Math.Max(d.Blocked, t.Blocked);
            d.PenMaxRange = Math.Max(d.PenMaxRange, t.PenMaxRange);
            d.BlockedMinRange = Math.Min(d.BlockedMinRange, t.BlockedMinRange);
            return true;
        }

        /// <summary>Blocked hits for this design, side, weapon and ammo at this range or closer (an allied copy of the design counts).</summary>
        private int DesignBlocked(string targetDesign, Side side, string weapon, string ammo, float dist) =>
            TryDirect(targetDesign, side, weapon, ammo, out var d) && d.Blocked > 0 && d.BlockedMinRange <= dist + 100f ? d.Blocked : 0;

        private bool KnownPenetrates(string targetDesign, Side side, string weapon, string ammo, float dist) =>
            TryDirect(targetDesign, side, weapon, ammo, out var d) && d.Pens > 0 && d.PenMaxRange >= dist - 100f;

        private int BlockedCount(TargetRecord rec, Side side, Gun gun, string ammo, float dist) =>
            Math.Max(rec.BlockedWith(side, gun.Ptr, ammo), DesignBlocked(rec.Design, side, gun.Weapon, ammo, dist));

        // --- own penetration (cached per 100 m, refreshed every 10 s) ---------------------------------

        private readonly Dictionary<int, float> penCache = new();
        private float penCacheUntil;

        private float MyBestPen(float dist)
        {
            int bucket = (int)(Math.Max(0f, dist) / 100f);
            float now = Time.time;
            if (now > penCacheUntil) { penCache.Clear(); penCacheUntil = now + 10f; }
            if (penCache.TryGetValue(bucket, out float v)) return v;
            v = -1f;
            foreach (var g in Guns)
            {
                if (g.Task == null || g.Object == null) continue;
                foreach (var t in g.Types) v = Math.Max(v, AmmoBridge.PenetrationAt(g.Object, t, bucket * 100f + 50f));
            }
            penCache[bucket] = v;
            return v;
        }

        // --- situation scores (§3) -------------------------------------------------------------------

        /// <summary>Can I penetrate this side of the target at this range? 0–1; known = from results, not a guess.</summary>
        private float CanHurt(TargetRecord rec, Side side, float dist, out bool known)
        {
            known = true;
            if (rec.Futile) return 0f;
            foreach (var k in rec.Pens.Keys) if (k.Item1 == side) return 1f;
            foreach (var g in Guns)
            {
                if (g.Task == null) continue;
                foreach (var t in g.Types) if (KnownPenetrates(rec.Design, side, g.Weapon, t, dist)) return 0.95f;
            }
            float pen = MyBestPen(dist);
            if (pen > 0f && TryArmour(rec.Design, side, out var a))
            {
                if (a.PenBy < float.MaxValue && pen >= a.PenBy) return 0.9f;
                if (a.BlockedBy > 0f && pen <= a.BlockedBy * 1.05f) return 0.1f;
                if (a.BlockedBy > 0f) return Mathf.Clamp(0.3f + (pen - a.BlockedBy) / a.BlockedBy, 0.3f, 0.8f);
            }
            // Every type of every cannon blocked on this side: no hope there.
            int threshold = Math.Max(1, Settings.BlockedHitsBeforePlanChange.Value);
            bool any = false, all = true;
            foreach (var g in Guns)
            {
                if (g.Task == null) continue;
                foreach (var t in g.Types)
                {
                    any = true;
                    if (BlockedCount(rec, side, g, t, dist) < threshold) { all = false; break; }
                }
                if (!all) break;
            }
            if (any && all) return 0.05f;
            known = false;
            float heavier = rec.MassKg > 0f && OwnMassKg > 0f ? rec.MassKg - OwnMassKg : 0f;
            return side switch
            {
                Side.Front => heavier >= Settings.FlankMassDifferenceTons.Value * 1000f ? 0.35f : heavier > 0f ? 0.5f : 0.65f,
                Side.Side => 0.75f,
                _ => 0.85f,
            };
        }

        /// <summary>Can this enemy penetrate the side I show it, at this range? Judged from hits on me and my allies (§2d).</summary>
        private float CanHurtMe(TargetRecord rec, float dist, out bool known)
        {
            var side = Util.SideFacing(Pos, Fwd, rec.Pos);
            known = true;
            if (TryGun(rec.Design, side, out var g))
            {
                if (g.Pens > 0 && g.PenMaxRange >= dist - 100f) return 1f;
                if (g.Blocked > 0 && g.BlockedMinRange <= dist + 100f) return g.Pens > 0 ? 0.4f : 0.15f;
                if (g.Pens > 0) return 0.7f; // it got through, but only from closer than this
            }
            known = false;
            float heavier = rec.MassKg > 0f && OwnMassKg > 0f ? rec.MassKg - OwnMassKg : 0f;
            float p = heavier >= Settings.FlankMassDifferenceTons.Value * 1000f ? 0.65f : heavier > 0f ? 0.55f : 0.4f;
            return side == Side.Front ? p : Math.Min(1f, p + 0.2f);
        }

        /// <summary>Is this enemy's gun pointed at me (within a few degrees)?</summary>
        private bool GunOnMe(Brain enemy, float degrees)
        {
            var g = enemy?.MainGun?.Object;
            if (g == null) return false;
            Vector3 to = Pos - g.transform.position;
            return to.sqrMagnitude > 1f && Vector3.Angle(g.transform.forward, to) <= degrees;
        }

        private bool ShootingAtMe(TargetRecord rec)
        {
            if (!ById.TryGetValue(rec.Id, out var eb)) return false;
            return Time.time - eb.LastFiredTime < 8f && GunOnMe(eb, 8f);
        }

        // --- once per second: scores, mood, fire discipline -----------------------------------------

        private void Think()
        {
            if (IsPlayer || Body == null) return;
            float now = Time.time;
            var combat = C.combat;
            if (combat == null) return;

            int enemies = 0;
            bool anyHurtsMe = false, allCantHurt = true, anyMetKnown = false, allMetCantHurtMe = true, gunOnMe = false;
            float weight = 0f;
            Vector3 me = Pos;
            foreach (var rec in Targets.Values)
            {
                if (now - rec.LastSeen > 20f) continue;
                float dist = Vector3.Distance(me, rec.Pos);
                if (dist > OddsRadius) continue;
                if (ById.TryGetValue(rec.Id, out var alive) && !alive.IsActive) continue; // knocked out
                enemies++;
                var side = Util.SideFacing(rec.Pos, rec.Fwd, me);
                rec.CanHurt = CanHurt(rec, side, dist, out rec.HurtKnown);
                rec.CanHurtMe = CanHurtMe(rec, dist, out rec.HurtMeKnown);
                if (rec.HurtMeKnown && rec.CanHurtMe >= 0.5f) anyHurtsMe = true;
                if (!(rec.HurtKnown && rec.CanHurt < 0.3f)) allCantHurt = false;
                if (rec.HurtMeKnown) { anyMetKnown = true; if (rec.CanHurtMe >= 0.3f) allMetCantHurtMe = false; }
                weight += (0.5f + (rec.HurtKnown ? rec.CanHurt : 0.5f)) / (0.5f + (rec.HurtMeKnown ? rec.CanHurtMe : 0.5f));
                if (now - rec.LastSeen < 2f && ById.TryGetValue(rec.Id, out var eb) && GunOnMe(eb, 6f)) gunOnMe = true;
            }
            enemiesKnown = enemies;
            if (enemies > 0 && !Contact)
            {
                Contact = true;
                if (AiLog.On) AiLog.Change($"{Name}: first contact ({enemies} enemies seen); mood now follows what it learns.");
            }

            // Allies counted over the same radius as the enemies (the game's own nearby-ally count reads 0 in formations).
            int allies = 0;
            foreach (var m in Team.Members)
                if (m != this && m.IsActive && m.Body != null && Vector3.Distance(me, m.Pos) <= OddsRadius) allies++;
            alliesNear = allies;
            // Enemies its team has reported (when it can receive), counted like its own sightings.
            if (CanShare)
            {
                foreach (var kv in Team.Know.Sightings)
                {
                    if (now - kv.Value.Time > 20f) continue;
                    if (Targets.TryGetValue(kv.Key, out var mine) && now - mine.LastSeen <= 20f) continue; // already counted
                    if (ById.TryGetValue(kv.Key, out var e) && !e.IsActive) continue;
                    if (Vector3.Distance(me, kv.Value.Pos) > OddsRadius) continue;
                    enemies++;
                    weight += 1f;
                }
            }
            enemiesKnown = enemies;
            if (enemies > 0) Odds = (1f + allies) / enemies * (weight / enemies);
            float h = 1f - Math.Min(0.6f, combat.ReceivedPenetrations * 0.25f) - Math.Min(0.3f, PensTaken * 0.08f) - (1f - CrewFraction) * 0.6f;
            if (combat.Immobile) h -= 0.2f;
            if (GunOut || AmmoOut) h = Math.Min(h, 0.2f);
            Health = Mathf.Clamp01(h);
            Detected = now - LastHitTaken < 20f || gunOnMe;

            TargetRecord target = TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var tr) ? tr : null;
            EvaluateMood(enemies, anyHurtsMe, allCantHurt, anyMetKnown && allMetCantHurtMe, target);

            RetreatingNow = Override == CommanderPlan.FallBack && Body.velocity.sqrMagnitude > 1f;
            TacticThink();
            FireRule(target);
            MoveThink();
        }

        private bool FrontBad(TargetRecord rec)
        {
            if (rec == null) return false;
            float f = CanHurt(rec, Side.Front, Math.Max(0f, TargetDistance), out bool known);
            return known && f < 0.3f;
        }

        private void EvaluateMood(int enemies, bool anyHurtsMe, bool allCantHurt, bool metCantHurtMe, TargetRecord target)
        {
            float now = Time.time;
            var approach = C.combat.AttackApproachType;
            bool lastTank = Team.Active <= 1;
            float aggrOdds = approach == AttackApproachType.Aggressive ? 1.5f : 2f;
            float defOdds = approach == AttackApproachType.Defensive || lastTank ? 1.2f : 1f;

            string fear = null;
            if (GunOut) fear = "main gun destroyed";
            else if (AmmoOut) fear = "out of ammunition";
            else if (Contact)
            {
                if (Health < 0.3f) fear = $"badly damaged (health {Health:0.00})";
                else if (enemies > 0 && anyHurtsMe && allCantHurt) fear = "the enemy gets through my armour and I can't get through its";
                else if (enemies > 0 && Odds < 0.34f) fear = $"hopelessly outnumbered (odds {Odds:0.00})";
            }
            if (fear != null)
            {
                fearRecoverSince = -1f;
                if (Mood != Mood.Fearful) SetMood(Mood.Fearful, fear);
                return;
            }
            if (Mood == Mood.Fearful)
            {
                bool recovered = Health >= 0.6f && (enemies == 0 || Odds >= defOdds) && !anyHurtsMe;
                if (!recovered) { fearRecoverSince = -1f; return; }
                if (fearRecoverSince < 0f) fearRecoverSince = now;
                if (now - fearRecoverSince < Settings.FearExitHold.Value) return;
                SetMood(Mood.Defensive, $"recovered for {Settings.FearExitHold.Value:0} s");
                return;
            }
            if (!Contact || enemies == 0) return; // no new evidence: the mood holds

            bool heavier = target != null && target.MassKg > 0f && OwnMassKg > 0f &&
                           target.MassKg - OwnMassKg >= Settings.FlankMassDifferenceTons.Value * 1000f;
            bool frontBad = FrontBad(target);
            Mood want;
            string why;
            if (Odds < defOdds) { want = Mood.Defensive; why = $"outnumbered (odds {Odds:0.00})"; }
            else if (Health < 0.6f) { want = Mood.Defensive; why = $"damaged (health {Health:0.00})"; }
            else if (frontBad && target.HurtMeKnown && target.CanHurtMe >= 0.5f) { want = Mood.Defensive; why = $"{target.Name} penetrates me and I can't penetrate its front"; }
            else if (Odds >= aggrOdds) { want = Mood.Aggressive; why = $"winning odds ({Odds:0.00})"; }
            else if (metCantHurtMe) { want = Mood.Aggressive; why = "the enemies met so far can't penetrate me"; }
            else if (!Detected && Odds >= 0.5f && (frontBad || heavier)) { want = Mood.Sneaky; why = frontBad ? $"{target.Name}'s front stops my rounds: going for its side unseen" : $"{target.Name} is much heavier: going for its side unseen"; }
            else { want = Mood.Calm; why = $"fair matchup (odds {Odds:0.00})"; }

            // Hysteresis: each mood has its own way out (§4).
            if (Mood == Mood.Aggressive && want != Mood.Defensive && Odds >= 1.5f && Health >= 0.5f) want = Mood.Aggressive;
            if (Mood == Mood.Defensive && want != Mood.Defensive && !(Odds >= 1.5f && Health >= 0.7f)) want = Mood.Defensive;
            if (Mood == Mood.Sneaky && !Detected && want == Mood.Calm) want = Mood.Sneaky;
            if (want == Mood || now - moodSince < Settings.MoodHold.Value) return;
            SetMood(want, why);
        }

        /// <summary>Shares the mood with other plugins (Battle Overhaul's road preference) without an assembly reference.</summary>
        private void PublishMood()
        {
            try { if (Root != null) AppDomain.CurrentDomain.SetData("Sprocket.AIMood." + Root.GetInstanceID(), Mood.ToString()); } catch { }
        }

        private void SetMood(Mood m, string why)
        {
            if (AiLog.On)
                AiLog.Change($"{Name}: mood {Mood} -> {m} ({why}); odds {Odds:0.00}, health {Health:0.00}, {enemiesKnown} enemies vs {alliesNear} allies within {OddsRadius:0} m" +
                           $"{(Detected ? ", detected" : "")}.");
            Mood = m;
            moodReason = why;
            moodSince = Time.time;
            PublishMood();
        }

        // --- fire discipline (§5, §6c, §6f) ------------------------------------------------------

        private void FireRule(TargetRecord rec)
        {
            string hold = null;
            if (Settings.On && Settings.FireDiscipline.Value && rec != null && !RetreatingNow)
            {
                float dist = Math.Max(0f, TargetDistance);
                if (rec.Futile) hold = $"{rec.Name} can't be penetrated anywhere";
                else switch (Mood)
                {
                    case Mood.Calm:
                        if (rec.HurtKnown && rec.CanHurt < 0.3f) hold = $"can't penetrate the side {rec.Name} shows";
                        break;
                    case Mood.Defensive:
                        if (rec.HurtKnown && rec.CanHurt < 0.3f && !ShootingAtMe(rec)) hold = $"can't penetrate the side {rec.Name} shows";
                        break;
                    case Mood.Fearful:
                        // Hiding only helps while unseen: once spotted it fights back. Also self-defence at point blank.
                        if (!Detected && !ShootingAtMe(rec) && dist > 150f) hold = "fearful: unseen, not giving its position away";
                        break;
                    case Mood.Sneaky:
                        if (Util.SideFacing(rec.Pos, rec.Fwd, Pos) == Side.Front || dist > 600f) hold = "sneaky: waiting for a side shot within 600 m";
                        break;
                }
                hold ??= TacticHold(rec);
                if (hold == null && Move == MoveKind.Ambush && Util.SideFacing(rec.Pos, rec.Fwd, Pos) == Side.Front && dist > Settings.AmbushKillRange.Value)
                    hold = $"ambush: waiting for a side shot or {Settings.AmbushKillRange.Value:0} m";
            }
            bool h = hold != null;
            if (h != HoldFire || (h && hold != holdFireReason))
            {
                if (AiLog.On) AiLog.Change(h ? $"{Name}: holds fire ({hold})." : $"{Name}: free to fire{(RetreatingNow ? " (retreating: takes any shot it gets)" : "")}.");
            }
            HoldFire = h;
            holdFireReason = hold;
        }

        // --- plan choice (called from CollectCombatInfo, inside the vanilla tick) --------------------

        internal void DecidePlan(CombatStrategy combat)
        {
            Override = null;
            OverrideReason = null;
            if (!Settings.On || !Settings.AdaptiveTactics.Value || combat == null || IsPlayer) return;
            if (combat.Immobile) { Retreating = false; EndMove("immobile"); return; } // vanilla holds position

            // Mission orders are always carried out (§4).
            string order = ActiveOrder();
            if (order != activeOrder)
            {
                if (AiLog.On) AiLog.Change(order != null ? $"{Name}: mission order '{order}' active: carried out as ordered." : $"{Name}: mission order finished.");
                activeOrder = order;
            }
            if (order != null) { EndMove($"mission order '{order}'"); return; }
            if (combat.AttackApproachType == AttackApproachType.Passive && !Settings.ApplyToPassive.Value) { EndMove(null); return; }

            var plan = ChoosePlan(combat, out string why, out bool urgent);
            var chosen = plan;
            float now = Time.time;
            if (plan != planWant || why != planWhy)
            {
                if (plan != planWant && !urgent && now - planSince < Settings.PlanHold.Value) { plan = planWant; why = planWhy; }
                else
                {
                    if (plan != planWant) planSince = now;
                    planWant = plan;
                    planWhy = why;
                }
            }
            if (plan == CommanderPlan.FallBack && !regrouping) OnRetreatStarted(why);
            regrouping = plan == CommanderPlan.FallBack;
            // A position waits out the plan hold; it ends only when the hold plan is no longer wanted at all.
            if (plan != CommanderPlan.HoldPosition && chosen != CommanderPlan.HoldPosition) EndMove(plan.HasValue ? $"plan {plan.Value}" : "vanilla plan");
            if (plan.HasValue) Set(plan.Value, why);
        }

        internal string ActiveOrder()
        {
            try { if (C.HaltReason == HaltReason.Ordered) return "halt"; } catch { }
            // The latest order wins: after an attack order the tank is fighting, even inside a formation.
            if (LastOrderIsAttack) return null;
            try { if (C.formation != null) return "join formation"; } catch { }
            try
            {
                var cts = C.oneOffMoveOrderCts;
                if (cts != null && !cts.IsCancellationRequested) return "move";
            }
            catch { }
            return null;
        }

        private float RetreatThreshold(AttackApproachType approach)
        {
            float t = Mood switch
            {
                Mood.Aggressive => Settings.RetreatLevelAggressive.Value,
                Mood.Defensive or Mood.Sneaky => Settings.RetreatLevelDefensive.Value,
                _ => Settings.RetreatLevel.Value,
            };
            if (approach == AttackApproachType.Aggressive) t += 0.5f;
            return t;
        }

        private CommanderPlan? ChoosePlan(CombatStrategy combat, out string why, out bool urgent)
        {
            urgent = false;
            why = null;
            float pen = combat.ReceivedPenetrations;
            float thr = RetreatThreshold(combat.AttackApproachType);
            if (Mood != Mood.Fearful && thr > 0f)
            {
                if (!Retreating && pen >= thr)
                {
                    Retreating = true;
                    if (AiLog.On) AiLog.Change($"{Name}: penetrated repeatedly (level {pen:0.0}, {Mood} limit {thr:0.0}).");
                }
                else if (Retreating && pen < Settings.RecoverLevel.Value)
                {
                    Retreating = false;
                    if (AiLog.On) AiLog.Change($"{Name}: recovered (level {pen:0.0}); re-engaging.");
                }
            }
            bool lastTank = Team.Active <= 1;
            TargetRecord rec = TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var r) ? r : null;
            string mv;

            if (Mood == Mood.Fearful || Retreating)
            {
                urgent = true;
                EndTactic("must regroup");
                if (lastTank) { mv = ChooseMove(rec, true); why = "last tank on the team: holds here and fights" + (mv != null ? $"; {mv}" : ""); return CommanderPlan.HoldPosition; }
                why = Mood == Mood.Fearful ? $"fearful ({moodReason}): regroup with allies" : $"penetrated {pen:0.0} times: fall back to allies";
                return CommanderPlan.FallBack;
            }
            if (Time.time < faceThreatUntil && (mv = ChooseMove(rec, lastTank)) != null) { urgent = true; why = mv; return CommanderPlan.HoldPosition; }
            // Team tactics (charge, pincer, scouting) are set by the coordinator; the plan underneath is a quiet hold.
            if (Tactic == Tactic.Charge || Tactic == Tactic.PincerHold || Tactic == Tactic.PincerFlank || Tactic == Tactic.Scout || Tactic == Tactic.ScoutHold)
            { why = $"{Tactic}: {tacticWhy}"; return CommanderPlan.HoldPosition; }
            if (!Contact) return TdGuard(combat, out why);

            // A crippled target that still shoots is finished from outside its gun's arc (§6 plan 9).
            if (rec != null && (Mood == Mood.Aggressive || Mood == Mood.Calm) && Settings.TeamTactics.Value && ById.TryGetValue(rec.Id, out var eb) && eb.IsActive)
            {
                bool crippled = eb.Immobile || eb.GunOut;
                if (crippled && Time.time - eb.LastFiredTime < 10f) { why = StartFinish(rec, eb); return CommanderPlan.HoldPosition; }
                if (Tactic == Tactic.Finish && !crippled) EndTactic("target no longer crippled");
            }
            if (Tactic == Tactic.Finish || Tactic == Tactic.Stalk) { why = $"{Tactic}: {tacticWhy}"; return CommanderPlan.HoldPosition; }

            if (rec != null)
            {
                if (rec.Futile)
                {
                    if (lastTank) { mv = ChooseMove(rec, true); why = $"can't penetrate {rec.Name} anywhere; last tank: holds" + (mv != null ? $"; {mv}" : ""); return CommanderPlan.HoldPosition; }
                    why = $"can't penetrate {rec.Name} anywhere: avoid it, back to allies";
                    return CommanderPlan.FallBack;
                }
                if (rec.Escalation == 2) { why = $"hits on {rec.Name} not penetrating: closing in"; return CommanderPlan.CloseDistance; }
                if (rec.Escalation == 1)
                {
                    if (IsTD) { why = $"front of {rec.Name} not penetrable; tank destroyer never flanks: closing in"; return CommanderPlan.CloseDistance; }
                    why = $"front of {rec.Name} not penetrable: flanking";
                    return CommanderPlan.Flank;
                }
            }
            bool heavier = rec != null && rec.MassKg > 0f && OwnMassKg > 0f &&
                           rec.MassKg - OwnMassKg >= Settings.FlankMassDifferenceTons.Value * 1000f;
            switch (Mood)
            {
                case Mood.Aggressive:
                    if (rec == null) { why = "aggressive: advancing on the enemy"; return CommanderPlan.CloseDistance; }
                    if (!IsTD && (heavier || FrontBad(rec))) { why = $"aggressive: {rec.Name} is too tough frontally, flanking"; return CommanderPlan.Flank; }
                    if (TargetDistance > 400f) { why = "aggressive: pushing to close range"; return CommanderPlan.CloseDistance; }
                    if (IsTD) { why = "aggressive tank destroyer: holds at close range and fires"; return CommanderPlan.HoldPosition; }
                    why = "aggressive: brawling, keeps moving to its side";
                    return CommanderPlan.Flank;
                case Mood.Calm:
                    if (heavier && !IsTD) { why = $"{rec.Name} is {(rec.MassKg - OwnMassKg) / 1000f:0.0} t heavier: flanking"; return CommanderPlan.Flank; }
                    if ((mv = ChooseMove(rec, lastTank)) != null) { why = $"calm: {mv}"; return CommanderPlan.HoldPosition; }
                    return TdGuard(combat, out why);
                case Mood.Defensive:
                    if (Odds < 1f && !lastTank) { urgent = true; why = $"outnumbered (odds {Odds:0.00}): regroup with allies"; return CommanderPlan.FallBack; }
                    mv = ChooseMove(rec, lastTank);
                    why = mv != null ? $"defensive: {mv}" : "defensive: holds its position";
                    return CommanderPlan.HoldPosition;
                case Mood.Sneaky:
                    if (IsTD) { mv = ChooseMove(rec, lastTank); why = mv != null ? $"sneaky tank destroyer: {mv}" : "sneaky tank destroyer: waits in position"; return CommanderPlan.HoldPosition; }
                    if (Settings.TeamTactics.Value && rec != null && (why = StartStalk(rec)) != null) return CommanderPlan.HoldPosition;
                    why = "sneaky: working around to its side";
                    return CommanderPlan.Flank;
            }
            return null;
        }

        /// <summary>Vanilla plan, except a tank destroyer never flanks (vanilla flanks whenever enemies are near).</summary>
        private CommanderPlan? TdGuard(CombatStrategy combat, out string why)
        {
            why = null;
            if (!IsTD) return null;
            var a = combat.AttackApproachType;
            if ((a == AttackApproachType.Aggressive || a == AttackApproachType.Balanced) && combat.NearbyActiveHostileCount > 0)
            {
                why = "tank destroyer: never flanks, holds";
                return CommanderPlan.HoldPosition;
            }
            return null;
        }

        private void Set(CommanderPlan plan, string reason)
        {
            Override = plan;
            OverrideReason = reason;
        }

        // --- retreat destination: always back to allies (§6c) ---------------------------------

        private float nextRegroupLog;

        internal void RegroupPoint(ref PositionTarget info)
        {
            Vector3 me = Pos;
            Vector3 enemy = TargetId != int.MinValue && Targets.TryGetValue(TargetId, out var rec) && Time.time - rec.LastSeen < 30f
                ? rec.Pos : me + Fwd * 200f;
            Brain best = null;
            float bestD = float.MaxValue;
            foreach (var m in Team.Members)
            {
                if (m == this || !m.IsActive || m.Body == null) continue;
                float d = Vector3.Distance(me, m.Pos);
                if (m.Mood == Mood.Fearful && !m.IsPlayer) d *= 1.5f; // prefer allies that are still fighting
                if (d < bestD) { bestD = d; best = m; }
            }
            bool log = AiLog.On && Time.time >= nextRegroupLog;
            if (log) nextRegroupLog = Time.time + 10f;
            if (best != null && bestD < 2000f)
            {
                Vector3 ally = best.Pos;
                Vector3 away = ally - enemy; away.y = 0f;
                away = away.sqrMagnitude > 1f ? away.normalized : -Fwd;
                Vector3 side = Vector3.Cross(Vector3.up, away);
                if (Vector3.Dot(side, me - ally) < 0f) side = -side;
                SetPosition(ref info, ally + away * 15f + side * 15f);
                if (log) AiLog.Info($"{Name}: regrouping beside {best.Name} ({bestD:0} m away).");
                return;
            }
            Vector3 dv = info.Position - me;
            if (dv.magnitude > 150f) SetPosition(ref info, me + dv.normalized * 150f);
            if (log) AiLog.Info($"{Name}: no ally to regroup with: falls back at most 150 m.");
        }

        /// <summary>PositionTarget's fields are read-only in the interop layer; Position is its first field.</summary>
        private static void SetPosition(ref PositionTarget info, Vector3 p) =>
            System.Runtime.CompilerServices.Unsafe.As<PositionTarget, Vector3>(ref info) = p;

        // --- target ordering -------------------------------------------------------------------

        internal float Score(in Raw.Target t, IntPtr longBuffer)
        {
            float s = Math.Max(1f, t.Distance);
            Targets.TryGetValue(t.Id, out var rec);
            if (rec == null) rec = Record(t.Id, t.Transform);
            if (rec.Futile) s *= 4f;
            if (rec.Ignored) s *= 5f;
            if (rec.Penetrations > 0) s *= 0.8f;
            if (t.Id == TargetId) s *= 0.8f; // keep the current target unless another is clearly better
            byte features = Raw.LongFeatures(longBuffer, t.Id);
            if ((features & (byte)TargetFeatures.OnFire) != 0) s *= 3f;
            s *= 1.6f - rec.CanHurt;                                                      // prefer what it can penetrate
            if (Mood == Mood.Defensive || Mood == Mood.Fearful) s *= 1.3f - 0.6f * rec.CanHurtMe; // the biggest threat first

            // Which side of the target faces us: its flank or rear is easier to penetrate.
            try
            {
                if (rec.Body != null && Body != null)
                {
                    var side = Util.SideFacing(rec.Body.position, rec.Body.transform.forward, Body.position);
                    if (side == Side.Rear) s *= 0.6f;
                    else if (side == Side.Side) s *= 0.75f;
                }
            }
            catch { }
            return s;
        }
    }
}
