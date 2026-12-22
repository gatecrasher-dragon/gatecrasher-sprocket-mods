using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

namespace BattleOverhaul
{
    /// <summary>
    /// Smoke grenades (white phosphorus), fired by Module Overhaul's smoke launchers through SmokeApi.
    /// The grenade flies out along the tube with a faint trail and bursts in the air: a white flash ball, then a spray
    /// of burning pieces that arc out and fall, each a bright ember trailing white smoke. The smoke graph simulates in
    /// world space, so a moving emitter leaves its particles behind as a trail; the trails hang, spread and sink into
    /// a curtain, thickened near the ground by a few slow banks, and the cloud hides tanks from the AI.
    /// </summary>
    internal static class SmokeFx
    {
        private sealed class Mover
        {
            public GameObject Go;
            public VisualEffect Trail, Ember;
            public Vector3 Pos, Vel;
            public float Drag, BurnUntil, KillAt, Born;
            public bool Grenade, Landed, Burst;
        }

        private static readonly List<Mover> movers = new();
        private const int MaxMovers = 160;
        private const float Gravity = 9.81f;

        internal static int Live => movers.Count;

        internal static void Reset()
        {
            foreach (var m in movers) if (m.Go != null) UnityEngine.Object.Destroy(m.Go);
            movers.Clear();
        }

        /// <summary>A grenade leaves the muzzle along dir at speed and bursts after fuse seconds (or on hitting something).</summary>
        internal static bool Fire(Vector3 muzzle, Vector3 dir, float speed, float fuse)
        {
            if (HouseFx.Smoke() == null || movers.Count >= MaxMovers) return false;
            var m = NewMover("BO smoke grenade", muzzle, dir.normalized * speed, 0.05f);
            if (m == null) return false;
            m.Grenade = true;
            m.BurnUntil = Time.time + fuse;
            m.KillAt = Time.time + fuse + 8f;
            Configure(m.Trail, rate: 14f, life: 3f, size0: 0.15f, size1: 1.2f, alpha: 0.35f);
            Configure(m.Ember, rate: 40f, life: 0.08f, size0: 0.3f, size1: 0.15f, alpha: 1f, ember: true);
            // Launch puff at the muzzle.
            HouseFx.Emit(muzzle, dir.normalized * 3f, 1.2f, 0.3f, 1.6f, 0f, 0.12f, 2.5f, 120f, Vector3.up * 0.1f, 0.7f, White(0.9f));
            return true;
        }

        private static Mover NewMover(string name, Vector3 at, Vector3 vel, float drag)
        {
            try
            {
                var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
                go.transform.position = at;
                var trail = new GameObject("trail") { hideFlags = HideFlags.DontSave };
                trail.transform.SetParent(go.transform, false);
                var ember = new GameObject("ember") { hideFlags = HideFlags.DontSave };
                ember.transform.SetParent(go.transform, false);
                var m = new Mover { Born = Time.time, Go = go, Trail = trail.AddComponent<VisualEffect>(), Ember = ember.AddComponent<VisualEffect>(), Pos = at, Vel = vel, Drag = drag };
                m.Trail.visualEffectAsset = HouseFx.Smoke();
                m.Ember.visualEffectAsset = HouseFx.Smoke();
                movers.Add(m);
                return m;
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Smoke grenade: " + e.Message); return null; }
        }

        private static void Configure(VisualEffect v, float rate, float life, float size0, float size1, float alpha, bool ember = false)
        {
            v.SetFloat("Spawn Rate", rate);
            v.SetVector3("Initial Velocity_vector", ember ? Vector3.zero : new Vector3(0f, 0.15f, 0f));
            v.SetFloat("Initial Velocity Divergence", ember ? 0.05f : 0.35f);
            v.SetVector3("Global Force_vector", ember ? Vector3.zero : new Vector3(0.12f, -0.03f, 0.08f));
            v.SetFloat("Drag", 1.2f);
            v.SetVector3("Bounds_center", Vector3.zero); v.SetVector3("Bounds_size", new Vector3(80f, 40f, 80f));
            v.SetFloat("LifeTime", life);
            v.SetAnimationCurve("Size Over Life", ember
                ? new AnimationCurve(new Keyframe(0f, size0), new Keyframe(1f, size1))
                : new AnimationCurve(new Keyframe(0f, size0), new Keyframe(0.2f, Mathf.Lerp(size0, size1, 0.55f)), new Keyframe(1f, size1)));
            v.SetGradient("Color Over Life", ember ? Ember() : White(alpha));
            v.Play();
        }

        /// <summary>Phosphorus smoke: a dense, bright white.</summary>
        private static Gradient White(float alpha)
        {
            float k = Plugin.HouseDustBrightness.Value * 1.3f;
            var c0 = new Color(0.92f, 0.92f, 0.9f) * k; var c1 = new Color(0.82f, 0.83f, 0.84f) * k;
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.95f * alpha, 0.04f), new GradientAlphaKey(0.75f * alpha, 0.6f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>Burning phosphorus: a hot yellow-white core, well into HDR so it glows.</summary>
        private static Gradient Ember()
        {
            var c0 = new Color(1f, 0.85f, 0.55f) * 60f; var c1 = new Color(1f, 0.6f, 0.25f) * 30f;
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(new[] { new GradientColorKey(c0, 0f), new GradientColorKey(c1, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.5f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static void Burst(Mover g)
        {
            var at = g.Pos;
            var fwd = new Vector3(g.Vel.x, 0f, g.Vel.z);
            fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            var side = Vector3.Cross(Vector3.up, fwd);
            // Flash ball: brief and bright, then the white head of the burst.
            HouseFx.Emit(at, Vector3.zero, 2.5f, 1.5f, 4f, 0f, 0.15f, 0.5f, 200f, Vector3.zero, 1f, Flash());
            HouseFx.Emit(at, Vector3.up * 0.4f, 3f, 2f, 7f, 0f, 0.3f, 14f, 120f, new Vector3(0.1f, -0.06f, 0.06f), 0.9f, White(0.9f));
            // Burning pieces: a dome of them, thrown out and slightly up, falling under gravity with drag.
            int n = Math.Min(20, MaxMovers - movers.Count);
            for (int i = 0; i < n; i++)
            {
                float a = (i + UnityEngine.Random.value * 0.6f) / n * Mathf.PI * 2f;
                var outDir = Mathf.Cos(a) * fwd + Mathf.Sin(a) * side;
                var v = outDir * UnityEngine.Random.Range(6f, 12f) + Vector3.up * UnityEngine.Random.Range(3f, 10f) + fwd * 2f;
                var p = NewMover("BO phosphorus", at, v, UnityEngine.Random.Range(0.5f, 0.9f));
                if (p == null) break;
                p.BurnUntil = Time.time + UnityEngine.Random.Range(2.5f, 4f);
                p.KillAt = p.BurnUntil + 22f;
                Configure(p.Trail, rate: 32f, life: 12f, size0: 0.35f, size1: 3.6f, alpha: 0.8f);
                Configure(p.Ember, rate: 60f, life: 0.12f, size0: 0.5f, size1: 0.2f, alpha: 1f, ember: true);
            }
            // The curtain: slow banks low down across the burst, sinking and spreading.
            float now = Time.time;
            var ground = at;
            if (Physics.Raycast(at, Vector3.down, out var hit, 40f)) ground = hit.point;
            for (int i = 0; i < 3; i++)
            {
                var pos = ground + Vector3.up * 1.5f + side * (i - 1) * 6f + fwd * 2f;
                HouseFx.Emit(pos, Vector3.up * 0.05f, 1.4f, 3f, 11f, 1.2f, 4f, 30f, 14f, new Vector3(0.18f, -0.02f, 0.1f), 0.7f, White(0.7f));
            }
            try { TreeConcealment.AddCloud(ground + fwd * 2f, 12f, Mathf.Max(at.y, ground.y + 6f) + 3f, now + 1.2f, 18f, 14f, blocksThermal: true); }   // follows the curtain: full while it is thick, thinning with it, gone with it (about 33 s)
            catch (Exception e) { Plugin.Logger.LogWarning("Smoke concealment: " + e.Message); }
        }

        private static Gradient Flash()
        {
            var c = new Color(1f, 0.95f, 0.85f) * 40f;
            var g = new Gradient { mode = GradientMode.Blend };
            g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c * 0.2f, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        internal static void Tick()
        {
            if (movers.Count == 0) return;
            float now = Time.time, dt = Mathf.Min(Time.deltaTime, 0.05f);
            for (int i = movers.Count - 1; i >= 0; i--)
            {
                var m = movers[i];
                if (m.Go == null) { movers.RemoveAt(i); continue; }
                if (now >= m.KillAt) { UnityEngine.Object.Destroy(m.Go); movers.RemoveAt(i); continue; }
                bool burning = now < m.BurnUntil;
                if (m.Grenade && !m.Burst && !burning)
                {
                    m.Burst = true;
                    try { Burst(m); } catch (Exception e) { Plugin.Logger.LogWarning("Smoke burst: " + e.Message); }
                    Stop(m);
                    continue;
                }
                if (!burning) { if (!m.Landed) Stop(m); m.Landed = true; continue; }
                if (m.Landed) continue;
                var vel = m.Vel + Vector3.down * Gravity * dt;
                vel *= 1f / (1f + m.Drag * dt);
                var next = m.Pos + vel * dt;
                if (now - m.Born > 0.08f && Physics.Linecast(m.Pos, next, out var hit))
                {
                    next = hit.point + hit.normal * 0.05f;
                    m.Landed = true;
                    if (m.Grenade && !m.Burst) { m.Pos = next; m.Burst = true; try { Burst(m); } catch { } Stop(m); continue; }
                    // A piece burns on the ground a little longer: its ember stays, the trail thins to a smoulder.
                    try { m.Trail.SetFloat("Spawn Rate", 3f); } catch { }
                }
                m.Vel = vel;
                m.Pos = next;
                m.Go.transform.position = next;
            }
        }

        private static void Stop(Mover m)
        {
            try { m.Trail.SetFloat("Spawn Rate", 0f); } catch { }
            try { m.Ember.SetFloat("Spawn Rate", 0f); } catch { }
        }
    }

    /// <summary>Public entry for other plugins (Module Overhaul's smoke launchers), reached by reflection.</summary>
    public static class SmokeApi
    {
        /// <summary>Fires a smoke grenade from muzzle along direction (world). False when the effect is unavailable.</summary>
        public static bool Fire(Vector3 muzzle, Vector3 direction, float speed, float fuse)
        {
            try { return SmokeFx.Fire(muzzle, direction, speed, fuse); }
            catch (Exception e) { Plugin.Logger.LogWarning("Smoke grenade: " + e.Message); return false; }
        }
    }
}
