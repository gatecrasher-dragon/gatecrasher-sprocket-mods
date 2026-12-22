using System;
using System.Collections.Generic;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Rounds sitting in a mechanical loader (another mod's carousel or bustle) are only drawn pieces: the loader part takes
    /// the hit, the rounds would not. Before the game applies a penetration's fragment hits, each fragment's path is tested
    /// against every seated round's projectile and charge (the drawn pieces, as cylinders); crossed rounds are destroyed in
    /// order along the path as far as the fragment's damage reaches (magazine round toughness; the first is always lost).
    /// A destroyed explosive projectile or a struck charge can set the loader off ("Round cook-off chance"): the vehicle's
    /// own ammunition flameout, sized by the propellant of the rounds left, as the game sizes a rack's.
    /// </summary>
    internal static class LoaderDamage
    {
        /// <summary>Drawn piece holder -> its length along +z and width (m), from AutoloaderApi.SpawnPiece.</summary>
        private static readonly Dictionary<IntPtr, (GameObject Go, float Length, float Width)> Pieces = new();

        /// <summary>A seated round's piece (projectile or charge), for the fragment test. Destroyed pieces are pruned as the table grows.</summary>
        internal static void Register(GameObject piece, float length, float width)
        {
            if (Pieces.Count >= 512)
            {
                var dead = new List<IntPtr>();
                foreach (var kv in Pieces) if (kv.Value.Go == null || kv.Value.Go.WasCollected) dead.Add(kv.Key);
                foreach (var k in dead) Pieces.Remove(k);
            }
            Pieces[piece.Pointer] = (piece, length, width);
        }
        private static readonly System.Random rng = new();

        internal static void BeforeApply(PenetrationSimulation ps)
        {
            if (ps == null || (MagazineDamage.enabled != null && !MagazineDamage.enabled.Value)) return;
            List<(Sprocket.Vehicles.Cannons.Cannon Cannon, AutoloaderFeed Feed)> feeds = null;
            foreach (var f in AutoloaderFeeds.All()) if (f.Feed.Rounds != null) (feeds ??= new()).Add(f);
            if (feeds == null) return;
            var sim = new IPenetrationSimulation(ps.Pointer);
            var hits = SimInterop.ReadHits(sim);
            if (hits.Count == 0) return;
            var done = new HashSet<int>();
            foreach (var h in hits)
            {
                if (!done.Add(h.Index)) continue;
                var frag = SimInterop.GetFragment(sim, h.Index);
                if (frag == null) continue;
                Vector3 a = sim.SimToWorldSpacePoint(frag.SpawnPoint);
                Vector3 d = sim.SimToWorldSpaceDirection(frag.Direction);
                if (!float.IsFinite(a.x) || d.sqrMagnitude < 1e-10f) continue;
                d.Normalize();
                float travel = frag.TravelDistance;
                if (!float.IsFinite(travel) || travel > 20f) travel = 3f;
                if (travel <= 0f) continue;
                float fragR = Mathf.Clamp(frag.Diameter * 0.5f, 0f, 0.1f);
                foreach (var (cannon, feed) in feeds)
                {
                    try { Hit(cannon, feed, a, a + d * travel, fragR, h.Damage); }
                    catch (Exception e) { Plugin.Verb($"Autoloader round damage: hit failed ({e.Message})."); }
                }
            }
        }

        private static bool Crosses(GameObject piece, Vector3 a, Vector3 e, float fragR, out float t, out float width)
        {
            t = 0f; width = 0f;
            if (piece == null || piece.WasCollected || !Pieces.TryGetValue(piece.Pointer, out var dim) || dim.Go != piece) return false;
            var tr = piece.transform;
            Vector3 p0 = tr.position, p1 = p0 + tr.forward * dim.Length;
            width = dim.Width;
            return MagazineDamage.SegmentDistance(a, e, p0, p1, out t) <= dim.Width * 0.5f + fragR;
        }

        private static void Hit(Sprocket.Vehicles.Cannons.Cannon cannon, AutoloaderFeed feed, Vector3 a, Vector3 e, float fragR, float damage)
        {
            var rounds = feed.Rounds();
            if (rounds == null || rounds.Count == 0) return;
            var crossed = new List<(float t, SeatRound r, bool charge, float width)>();
            foreach (var r in rounds)
            {
                if (r == null || r.Type < 0) continue;
                bool p = Crosses(r.Projectile, a, e, fragR, out float tp, out float wp);
                bool c = Crosses(r.Charge, a, e, fragR, out float tc, out float wc);
                if (p || c) crossed.Add(p && (!c || tp <= tc) ? (tp, r, false, wp) : (tc, r, true, wc));
            }
            if (crossed.Count == 0) return;
            crossed.Sort((x, y) => x.t.CompareTo(y.t));

            float tough = Math.Max(0.01f, MagazineDamage.toughness?.Value ?? 4f);
            float chance = Mathf.Clamp01(MagazineDamage.cookoffChance?.Value ?? 0.15f);
            float budget = damage;
            int lost = 0;
            bool cookoff = false;
            foreach (var (_, r, charge, width) in crossed)
            {
                if (lost > 0 && budget <= 0f) break;
                if (r.Type < feed.Stock.Length && feed.Stock[r.Type] > 0) feed.Stock[r.Type]--;
                try { feed.Destroyed?.Invoke(r.Seat); } catch { }
                lost++;
                budget -= tough * (width / 0.02f) * (width / 0.02f);
                // A struck charge is propellant; a projectile only with an explosive filler.
                if ((charge || !AmmoKinds.IsKinetic(r.Type)) && rng.NextDouble() < chance) cookoff = true;
            }
            int left = 0; foreach (int s in feed.Stock) left += s;
            Plugin.Logger.LogInfo($"{feed.Name} hit: {lost} round(s) destroyed of {crossed.Count} in the path (fragment damage {damage:0.#}), {left} left" +
                                  $"{(cookoff ? "; it cooks off" : "")}.");
            try { ShellFeed.Current?.AddDamage($"{feed.Name} rounds", lost, left, left + lost, left <= 0, ShellFeed.Phase ?? "shell"); } catch { }
            if (cookoff) CookOff(cannon, feed, left + 1);
        }

        /// <summary>The vehicle's ammunition flameout, sized as the game sizes a rack's: per round pi r^2 x charge length (m^3);
        /// the struck round ignited, the rest unignited.</summary>
        private static void CookOff(Sprocket.Vehicles.Cannons.Cannon cannon, AutoloaderFeed feed, int rounds)
        {
            try
            {
                var slot = cannon.ShellBlueprint;
                float r = slot != null ? slot.Diameter / 2000f : 0.06f;
                float len = slot != null ? Math.Max(0.05f, slot.PropellantLength / 1000f) : 0.5f;
                float each = Mathf.PI * r * r * len;
                var vehicle = cannon.GetComponentInParent<Sprocket.Vehicles.VehicleBehaviour>();
                FlameoutControlVehicleModule flame = null;
                var mods = vehicle?.modules;
                if (mods != null)
                    for (int i = 0; i < mods.Count && flame == null; i++) flame = mods[i]?.TryCast<FlameoutControlVehicleModule>();
                if (flame == null) { Plugin.Logger.LogWarning($"{feed.Name} cook-off: the vehicle has no flameout module."); return; }
                flame.StartFlameout(each * Math.Max(0, rounds - 1), each);
                try { ShellSounds.AmmoExplosion(cannon.transform.position); } catch { }
                Plugin.Logger.LogInfo($"{feed.Name} cook-off: {rounds} round(s), propellant {each * rounds * 1000f:0.#} L.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"{feed.Name} cook-off failed: {e.Message}"); }
        }
    }
}
