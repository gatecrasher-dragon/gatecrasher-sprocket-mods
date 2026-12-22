using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Rounds in a magazine can be destroyed; the magazine itself cannot (it never loses health).
    ///
    /// Every shell, fragment, spall piece and jet deals its module damage in
    /// PenetrationSimulation.ApplyFragmentHits, from each fragment's list of objects hit. Before that runs:
    ///  - hits on a Magazine, or on a rack carrying spare magazines, are taken out of the lists (no health loss);
    ///  - the fragment's path (spawn point, direction, travel distance, in world space) is tested against every
    ///    round still in the magazine (each round's own drawn position: a cylinder of the round's size);
    ///  - rounds the path crosses are destroyed in order along the path, as far as the fragment's damage
    ///    reaches (each round takes "Round toughness" x (round width / 20 mm)^2 of it; the first one crossed is
    ///    always lost);
    ///  - a destroyed round with an explosive filler can set the magazine off: the game's own ammunition
    ///    explosion (AmmoRackBehaviour.Detonate), which scales with the rounds left.
    /// Destroyed slots stay empty: the rounds left are the lowest intact slots, the gun fires the highest of
    /// them, and the drawn rounds follow (ObjectArray3D.SetVisualizationCount postfix). A fresh magazine clears
    /// its destroyed slots.
    /// Blast and other damage that does not come from a fragment path is left to the game.
    /// </summary>
    internal static class MagazineDamage
    {
        internal static ConfigEntry<bool> enabled;
        internal static ConfigEntry<float> toughness, cookoffChance;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Autocannon";
            enabled = config.Bind(s, "Destroyable rounds", true,
                "Shells, fragments and spall passing through a magazine destroy the rounds in their path. The magazine itself takes no damage.");
            toughness = config.Bind(s, "Round toughness", 4f,
                "Fragment damage one 20 mm round absorbs when it is destroyed; grows with the square of the round's width. Higher = fewer rounds lost per hit.");
            cookoffChance = config.Bind(s, "Round cook-off chance", 0.15f,
                "Chance that a destroyed round with an explosive filler sets off the magazine (0-1).");
        }

        private sealed class State
        {
            public AmmoRack Rack;
            public AmmoRackModel Model;
            public bool[] Dead = Array.Empty<bool>();
            public int DeadCount;
        }

        private static readonly Dictionary<int, State> byId = new();
        private static readonly Dictionary<IntPtr, State> byArray = new();
        private static readonly Dictionary<IntPtr, State> byRack = new();
        private static readonly System.Random rng = new();

        /// <summary>A rack entered battle (AmmoRack.EnableBehaviour).</summary>
        internal static void Register(AmmoRack rack, AmmoRackModel model)
        {
            try
            {
                if (rack == null || model == null) return;
                var st = new State { Rack = rack, Model = model };
                byId[rack.VUID.Value] = st;
                byRack[rack.Pointer] = st;
                var array = model.shellVisualizations;
                if (array != null) byArray[array.Pointer] = st;
                if (byId.Count > 4096) Prune();
            }
            catch (Exception e) { Plugin.Verb($"Magazine damage: register failed ({e.Message})."); }
        }

        private static bool Alive(State st)
        {
            try { return st.Rack != null && !st.Rack.WasCollected && st.Rack.behaviour != null; } catch { return false; }
        }

        private static void Prune()
        {
            var gone = new List<int>();
            foreach (var kv in byId) if (!Alive(kv.Value)) gone.Add(kv.Key);
            foreach (int id in gone) byId.Remove(id);
            var dead = new List<IntPtr>();
            foreach (var kv in byArray) if (!Alive(kv.Value)) dead.Add(kv.Key);
            foreach (var p in dead) byArray.Remove(p);
            dead.Clear();
            foreach (var kv in byRack) if (!Alive(kv.Value)) dead.Add(kv.Key);
            foreach (var p in dead) byRack.Remove(p);
        }

        private static Magazines.Layout LayoutOf(State st)
        {
            if (Magazines.IsMagazine(st.Rack)) return Magazines.LayoutOf(st.Rack);
            return MagazineSpares.Of(st.Rack)?.Magazine;
        }

        /// <summary>A fresh magazine was fitted: no destroyed slots.</summary>
        internal static void Reset(AmmoRackBehaviour behaviour)
        {
            try
            {
                if (behaviour == null || !RackCookoff.RackByBehaviour.TryGetValue(behaviour.Pointer, out var rack) || rack == null) return;
                if (!byRack.TryGetValue(rack.Pointer, out var st) || st.DeadCount == 0) return;
                Array.Clear(st.Dead, 0, st.Dead.Length);
                st.DeadCount = 0;
                Show(st);
            }
            catch { }
        }

        // ------------------------------------------------------------------ hits

        internal static void BeforeApply(PenetrationSimulation ps)
        {
            if (byId.Count == 0 || ps == null || (enabled != null && !enabled.Value)) return;
            var sim = new IPenetrationSimulation(ps.Pointer);
            var hits = SimInterop.ReadHits(sim);
            if (hits.Count == 0) return;
            HashSet<int> mine = null;
            foreach (var h in hits)
                foreach (int id in h.Ids)
                {
                    if (!byId.TryGetValue(id, out var st)) continue;
                    if (!Alive(st)) { byId.Remove(id); continue; }
                    var l = LayoutOf(st);
                    if (l == null) continue; // an ordinary rack: the game's own damage
                    (mine ??= new HashSet<int>()).Add(id);
                    try { Hit(st, l, sim, h); }
                    catch (Exception e) { Plugin.Verb($"Magazine damage: hit failed ({e.Message})."); }
                }
            if (mine != null) SimInterop.RemoveHits(sim, mine);
        }

        private static void Hit(State st, Magazines.Layout l, IPenetrationSimulation sim, SimInterop.FragmentHit h)
        {
            var b = st.Rack.behaviour;
            int stored = b.AmountStored;
            if (stored <= 0) return;
            var f = SimInterop.GetFragment(sim, h.Index);
            if (f == null) return;
            Vector3 a = sim.SimToWorldSpacePoint(f.SpawnPoint);
            Vector3 d = sim.SimToWorldSpaceDirection(f.Direction);
            if (!float.IsFinite(a.x) || d.sqrMagnitude < 1e-10f) return;
            d.Normalize();
            float travel = f.TravelDistance;
            if (!float.IsFinite(travel) || travel > 20f) travel = 3f;
            if (travel <= 0f) return;
            Vector3 e = a + d * travel;
            float reach = l.RoundDia * 0.5f + Mathf.Clamp(f.Diameter * 0.5f, 0f, 0.1f);

            var layout = st.Model.shellVisualizations?.layout;
            int n = layout != null ? layout.Length : 0;
            if (n == 0) return;
            Ensure(st, n);

            // The rounds present are the lowest intact slots.
            var crossed = new List<(float t, int slot)>();
            int seen = 0;
            for (int i = 0; i < n && seen < stored; i++)
            {
                if (st.Dead[i]) continue;
                seen++;
                var tr = layout[i];
                if (tr == null) continue;
                Vector3 p0 = tr.position, p1 = p0 + tr.forward * l.RoundLen;
                if (SegmentDistance(a, e, p0, p1, out float t) <= reach) crossed.Add((t, i));
            }
            if (crossed.Count == 0) return;
            crossed.Sort((x, y) => x.t.CompareTo(y.t));

            float each = Math.Max(0.01f, toughness?.Value ?? 4f) * (l.RoundDia / 0.02f) * (l.RoundDia / 0.02f);
            float budget = h.Damage;
            int lost = 0;
            bool explosive = false;
            try { explosive = !AmmoKinds.IsKinetic(AmmoKinds.OfTypeId(b.StoredTypeID.Value)); } catch { }
            bool cookoff = false;
            foreach (var (_, slot) in crossed)
            {
                if (lost > 0 && budget <= 0f) break;
                if (!b.TakeShell()) break;
                st.Dead[slot] = true;
                st.DeadCount++;
                lost++;
                budget -= each;
                if (explosive && rng.NextDouble() < Mathf.Clamp01(cookoffChance?.Value ?? 0.15f)) cookoff = true;
            }
            if (lost == 0) return;
            Show(st);
            int left = b.AmountStored;
            Plugin.Logger.LogInfo($"Magazine hit: {lost} round(s) destroyed of {crossed.Count} in the path (fragment damage {h.Damage:0.#}), {left} left" +
                                  $"{(cookoff ? "; an explosive round set it off" : "")}.");
            try { ShellFeed.Current?.AddDamage("Magazine rounds", lost, left, b.Capacity, left <= 0, ShellFeed.Phase ?? "shell"); } catch { }
            if (cookoff && left > 0)
            {
                try { b.Detonate(); }
                catch (Exception ex) { Plugin.Verb($"Magazine cook-off failed: {ex.Message}"); }
            }
        }

        private static void Ensure(State st, int n)
        {
            if (st.Dead.Length == n) return;
            var dead = new bool[n];
            int count = 0;
            for (int i = 0; i < Math.Min(n, st.Dead.Length); i++) if (dead[i] = st.Dead[i]) count++;
            st.Dead = dead;
            st.DeadCount = count;
        }

        /// <summary>Shortest distance between segments a-b and c-d; t is how far along a-b (0-1) the closest point is.</summary>
        internal static float SegmentDistance(Vector3 a, Vector3 b, Vector3 c, Vector3 d, out float t)
        {
            Vector3 u = b - a, v = d - c, w = a - c;
            float uu = Vector3.Dot(u, u), uv = Vector3.Dot(u, v), vv = Vector3.Dot(v, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float den = uu * vv - uv * uv;
            float s;
            t = den > 1e-12f ? Mathf.Clamp01((uv * vw - vv * uw) / den) : 0f;
            s = vv > 1e-12f ? Mathf.Clamp01((uv * t + vw) / vv) : 0f;
            t = uu > 1e-12f ? Mathf.Clamp01((uv * s - uw) / uu) : 0f;
            return Vector3.Distance(a + u * t, c + v * s);
        }

        // ------------------------------------------------------------------ drawn rounds

        /// <summary>ObjectArray3D.SetVisualizationCount postfix: the game showed the first N slots; skip the destroyed ones.</summary>
        internal static void AfterCount(ObjectArray3D array)
        {
            if (byArray.Count == 0 || array == null) return;
            if (!byArray.TryGetValue(array.Pointer, out var st) || st.DeadCount == 0) return;
            if (!Alive(st)) { byArray.Remove(array.Pointer); return; }
            Show(st);
        }

        private static void Show(State st)
        {
            try
            {
                var layout = st.Model.shellVisualizations?.layout;
                int n = layout != null ? layout.Length : 0;
                if (n == 0) return;
                Ensure(st, n);
                int stored = st.Rack.behaviour.AmountStored;
                // Restocked past the intact slots: the lowest destroyed slots are filled again.
                for (int i = 0; i < n && stored > n - st.DeadCount; i++)
                    if (st.Dead[i]) { st.Dead[i] = false; st.DeadCount--; }
                int shown = 0;
                for (int i = 0; i < n; i++)
                {
                    bool on = !st.Dead[i] && shown < stored;
                    if (on) shown++;
                    var go = layout[i] != null ? layout[i].gameObject : null;
                    if (go != null && go.activeSelf != on) go.SetActive(on);
                }
            }
            catch (Exception e) { Plugin.Verb($"Magazine damage: drawing rounds failed ({e.Message})."); }
        }
    }

    [HarmonyPatch(typeof(PenetrationSimulation), nameof(PenetrationSimulation.ApplyFragmentHits))]
    internal static class MagazineDamageApplyPatch
    {
        private static void Prefix(PenetrationSimulation __instance)
        {
            try { MagazineDamage.BeforeApply(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Magazine damage failed: {e}"); }
            try { LoaderDamage.BeforeApply(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Autoloader round damage failed: {e}"); }
        }
    }

    [HarmonyPatch(typeof(ObjectArray3D), nameof(ObjectArray3D.SetVisualizationCount))]
    internal static class MagazineDamageCountPatch
    {
        private static void Postfix(ObjectArray3D __instance)
        {
            try { MagazineDamage.AfterCount(__instance); } catch { }
        }
    }
}
