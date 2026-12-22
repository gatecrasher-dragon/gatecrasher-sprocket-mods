using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.DamageModelling;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Destructible houses. A sectioned house (AssetFolder: Name_s0..s3 with rubble Name_r0..r3) is four sections, each
    /// with its own health, scaled by its size. Shells striking a section hurt it by their kinetic energy, HE by the
    /// game's own blast rule (power ÷ distance², power = filler grams × 50), and a heavy tank driving into one by its
    /// momentum. A section at no health sinks and tilts along its seam into its rubble pile (about 1.6 s), raising dust;
    /// the rubble's low collider takes over, so sight lines open. Part of an overkill passes to the neighbours.
    /// </summary>
    public class HouseDamage : MonoBehaviour
    {
        internal sealed class Section
        {
            public GameObject Go, Rubble; public Collider Col; public Collider[] Cols; public House House;
            /// <summary>Distance from p to the section as drawn (its convex parts), 0 inside.</summary>
            public float Distance(Vector3 p)
            {
                float best = float.MaxValue;
                foreach (var c in Cols) { if (c == null) continue; var q = c is MeshCollider mc && !mc.convex ? c.ClosestPointOnBounds(p) : c.ClosestPoint(p); best = Mathf.Min(best, Vector3.Distance(p, q)); }
                return best;
            }
            public float Hp, MaxHp, T = -1f; public bool Down;
            public Vector3 Pos0, Pivot, Axis; public Quaternion Rot0; public float Height, Tilt;
            public readonly Dictionary<int, float> RamAt = new();
        }

        internal sealed class House { public string Name; public readonly List<Section> Sections = new(); public Vector3 Centre; }

        private static readonly Dictionary<int, Section> byCollider = new();
        private static readonly HashSet<string> logged = new();
        private static readonly List<Section> all = new();
        private static readonly List<Section> falling = new();
        internal static int Hits, Probes, Collapsed;
        private const float FallTime = 1.6f;

        public static void Reset() { logged.Clear(); byCollider.Clear(); all.Clear(); falling.Clear(); Hits = Probes = Collapsed = 0; HouseDebris.Reset(); HouseFx.Reset(); SmokeFx.Reset(); }

        /// <summary>A placed house: its section children (section0..3) and rubble children (rubble0..3).</summary>
        public static void Register(GameObject house)
        {
            var h = new House { Name = house.name, Centre = house.transform.position };
            // Loose chunks stay hidden inside the walls until their section falls.
            for (int c = 0; c < house.transform.childCount; c++)
            {
                var ch = house.transform.GetChild(c);
                if (ch.name.StartsWith("debris", StringComparison.Ordinal)) ch.gameObject.SetActive(false);
            }
            for (int i = 0; i < 8; i++)
            {
                var s = house.transform.Find("section" + i);
                if (s == null) continue;
                var cols = s.GetComponents<Collider>();
                var col = cols.Length > 0 ? cols[0] : null;
                var r = s.GetComponent<Renderer>();
                if (col == null || r == null) continue;
                var b = r.bounds;
                // Health by size: about the wall area of the section, times the strength setting.
                float wall = (b.size.x + b.size.z) * 2f * b.size.y;
                var sec = new Section
                {
                    Go = s.gameObject, Col = col, Cols = cols, House = h, Height = b.size.y,
                    MaxHp = wall * 40f * Math.Max(0.05f, Plugin.HouseStrength.Value),
                };
                sec.Hp = sec.MaxHp;
                var rub = house.transform.Find("rubble" + i);
                if (rub != null) { sec.Rubble = rub.gameObject; sec.Rubble.SetActive(false); }
                h.Sections.Add(sec);
                foreach (var c in cols) byCollider[c.GetInstanceID()] = sec;
                all.Add(sec);
            }
            if (h.Sections.Count > 0)
            {
                var c = Vector3.zero; foreach (var s in h.Sections) c += s.Go.GetComponent<Renderer>().bounds.center;
                h.Centre = c / h.Sections.Count;
            }
            if (h.Sections.Count > 0 && logged.Add(h.Name))
            {
                float top = float.MinValue, bottom = float.MaxValue; int parts = 0;
                foreach (var s in h.Sections) foreach (var c in s.Cols) { parts++; top = Mathf.Max(top, c.bounds.max.y); bottom = Mathf.Min(bottom, c.bounds.min.y); }
                Plugin.Logger.LogInfo($"House {h.Name}: {h.Sections.Count} sections, {parts} collider parts, {top - bottom:0.0} m tall");
            }
        }

        public static int Count => all.Count;

        internal static House NearestHouse(Vector3 p)
        {
            House best = null; float bd = float.MaxValue;
            foreach (var s in all) { float d = (s.House.Centre - p).sqrMagnitude; if (d < bd) { bd = d; best = s.House; } }
            return best;
        }

        /// <summary>Debug: brings down the standing section of h nearest to 'from' (the which-th nearest standing one).</summary>
        internal static void TestCollapse(House h, Vector3 from, int which, float kick)
        {
            var list = h.Sections.FindAll(x => !x.Down);
            list.Sort((a, b) => (a.Go.GetComponent<Renderer>().bounds.center - from).sqrMagnitude.CompareTo((b.Go.GetComponent<Renderer>().bounds.center - from).sqrMagnitude));
            if (list.Count == 0) return;
            var s = list[0]; // the first test already took the nearest, so the next call gets the next one
            Damage(s, s.Hp + 1f, from, "test", kick);
        }

        internal static Section Of(Collider c) => c != null && byCollider.TryGetValue(c.GetInstanceID(), out var s) ? s : null;

        internal static void Damage(Section s, float amount, Vector3 from, string why, float kick = 0f)
        {
            if (s == null || s.Down || amount <= 0f) return;
            s.Hp -= amount;
            Hits++;
            if (Hits <= 40 || s.Hp <= 0f) Plugin.Logger.LogInfo($"House {s.House.Name} {s.Go.name}: {why} {amount:0} → {Math.Max(0f, s.Hp):0}/{s.MaxHp:0}");
            if (s.Hp > 0f) return;
            float over = -s.Hp;
            Collapse(s, from, kick);
            // Overkill shakes the neighbours.
            foreach (var n in s.House.Sections) if (n != s && !n.Down) Damage(n, over * 0.25f, from, "knock-on", kick * 0.5f);
        }

        private static void Collapse(Section s, Vector3 from, float kick)
        {
            s.Down = true; s.T = 0f; Collapsed++;
            var t = s.Go.transform;
            s.Pos0 = t.position; s.Rot0 = t.rotation;
            var b = s.Go.GetComponent<Renderer>().bounds;
            // It falls away from the house centre (outward), a little toward where the hit came from.
            var outward = b.center - s.House.Centre; outward.y = 0f;
            var away = b.center - from; away.y = 0f;
            var dir = (outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward) + (away.sqrMagnitude > 0.01f ? away.normalized * 0.4f : Vector3.zero);
            dir.y = 0f; dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
            s.Pivot = new Vector3(b.center.x, b.min.y, b.center.z) + dir * (Mathf.Max(b.extents.x, b.extents.z) * 0.6f);
            s.Axis = Vector3.Cross(Vector3.up, dir);
            s.Tilt = UnityEngine.Random.Range(14f, 26f);
            foreach (var c in s.Cols) if (c != null) c.enabled = false;
            if (s.Rubble != null) { s.Rubble.SetActive(true); s.Rubble.transform.localScale = new Vector3(1f, 0.15f, 1f); }
            falling.Add(s);
            try { HouseDebris.Throw(s.Go.transform.parent, s.Go.name.Replace("section", "debris"), from, dir, kick); } catch (Exception e) { Plugin.Logger.LogWarning("House debris: " + e.Message); }
            try { HouseFx.Dust(b, dir); } catch (Exception e) { Plugin.Logger.LogWarning("House dust: " + e.Message); }
            try { HouseFx.Sound(b.center, b.size.magnitude); } catch (Exception e) { Plugin.Logger.LogWarning("House sound: " + e.Message); }
            Plugin.Logger.LogInfo($"House {s.House.Name} {s.Go.name} collapses");
        }

        private float nextRam;
        private static bool poleWarned;


        private void Update()
        {
            HouseDebris.Tick();
            HouseFx.Tick();
            try { SmokeFx.Tick(); } catch (Exception e) { Plugin.Logger.LogWarning("Smoke: " + e.Message); }
            try { Ways.Tick(); } catch { }
            try { Surfaces.Tick(); } catch { }
            try { TraxProbe.Tick(); } catch (Exception e) { Plugin.Logger.LogWarning("Trax probe: " + e.Message); }
            try { PoleLines.Tick(); } catch (Exception e) { if (!poleWarned) { poleWarned = true; Plugin.Logger.LogWarning("Pole lines: " + e); } }
            Fall();
        }

        private static void Fall()
        {
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                var s = falling[i];
                if (s.Go == null) { falling.RemoveAt(i); continue; }
                s.T += Time.deltaTime;
                float k = Mathf.Clamp01(s.T / FallTime);
                // Gravity-like: slow to start, fast at the end; the tilt leads, the drop follows.
                float tilt = Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, k * 1.4f)) * s.Tilt;
                float drop = k * k * s.Height * 0.95f;
                var t = s.Go.transform;
                var q = Quaternion.AngleAxis(tilt, s.Axis);
                t.position = s.Pivot + q * (s.Pos0 - s.Pivot) + Vector3.down * drop;
                t.rotation = q * s.Rot0;
                if (s.Rubble != null) s.Rubble.transform.localScale = new Vector3(1f, Mathf.Lerp(0.15f, 1f, Mathf.SmoothStep(0f, 1f, k)), 1f);
                if (k >= 1f) { s.Go.SetActive(false); falling.RemoveAt(i); }
            }
        }

        private void FixedUpdate()
        {
            if (all.Count == 0 || Time.time < nextRam) return;
            nextRam = Time.time + 0.1f;
            // Ramming: a heavy, moving body touching a section damages it by its kinetic energy (once a second per body).
            foreach (var s in all)
            {
                if (s.Down || s.Col == null) continue;
                var b = s.Cols[0].bounds; foreach (var pc in s.Cols) if (pc != null) b.Encapsulate(pc.bounds);
                var hits = Physics.OverlapBox(b.center, b.extents + Vector3.one * 0.4f, Quaternion.identity);
                if (hits == null) continue;
                foreach (var c in hits)
                {
                    var rb = c != null ? c.attachedRigidbody : null;
                    if (rb == null || rb.isKinematic || rb.mass < 4000f) continue;
                    float v = rb.velocity.magnitude;
                    if (v < 1.5f) continue;
                    // Touching the drawn shape, not just the box round it: the body's nearest point to any part.
                    bool touch = false;
                    foreach (var pc in s.Cols) if (pc != null && s.Distance(c.ClosestPointOnBounds(pc.bounds.center)) < 0.35f) { touch = true; break; }
                    if (!touch) continue;
                    int id = rb.GetInstanceID();
                    if (s.RamAt.TryGetValue(id, out float last) && Time.time - last < 1f) continue;
                    s.RamAt[id] = Time.time;
                    Damage(s, 0.5f * rb.mass * v * v / 1000f * Plugin.HouseRamFactor.Value, rb.position, $"rammed at {v * 3.6f:0} km/h, {rb.mass / 1000f:0.#} t,");
                }
            }
        }

        // ---------------------------------------------------------------- shells

        internal static void Patch(Harmony h)
        {
            foreach (var t in new[] { typeof(ArmourPiercingProjectileFunction), typeof(ShrapnelProjectileFunction), typeof(ExplosiveProjectileFunction) })
            {
                var m = AccessTools.Method(t, "HitPhysicsObject");
                if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(HouseDamage), nameof(HitPostfix)));
            }
            var det = AccessTools.Method(typeof(ExplosiveProjectileFunction), "Detonate");
            if (det != null) h.Patch(det, postfix: new HarmonyMethod(typeof(HouseDamage), nameof(DetonatePostfix)));
        }

        private static void HitPostfix(object __instance, ref ProjectileInstance projectile, ref RaycastHit hit, PhysicsObjectHitResult __result)
        {
            try
            {
                var col = hit.collider;
                var s = Of(col);
                if (Probes < 30 && Plugin.HouseProbe.Value)
                {
                    Probes++;
                    Plugin.Logger.LogInfo($"Shell hit {(col != null ? col.name : "?")} layer {(col != null ? col.gameObject.layer : -1)} by {__instance?.GetType().Name}: {__result}{(s != null ? " (house section)" : "")}");
                }
                if (__instance is ExplosiveProjectileFunction) return; // HE: the blast (Detonate) does the damage
                if (s == null)
                {
                    var pd = projectile.def; float pm = pd != null ? pd.Mass : 5f, pv = projectile.velocity.magnitude;
                    PoleLines.Hit(col, 0.5f * pm * pv * pv / 1000f * Plugin.HouseShotFactor.Value, hit.point, projectile.velocity.normalized);
                    return;
                }
                var def = projectile.def;
                float m = def != null ? def.Mass : 5f, v = projectile.velocity.magnitude;
                Damage(s, 0.5f * m * v * v / 1000f * Plugin.HouseShotFactor.Value, hit.point - projectile.velocity.normalized, $"shot {m:0.#} kg at {v:0} m/s");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("House hit: " + e.Message); }
        }

        private static void DetonatePostfix(ExplosiveProjectileFunction __instance, Vector3 collisionPoint)
        {
            try
            {
                try { PoleLines.Blast(collisionPoint, __instance.explosivePower); } catch (Exception e) { Plugin.Logger.LogWarning("Pole blast: " + e.Message); }
                if (all.Count == 0) return;
                float power = __instance.explosivePower;
                if (Probes < 30 && Plugin.HouseProbe.Value) { Probes++; Plugin.Logger.LogInfo($"Detonation {power:0} at {collisionPoint}"); }
                float reach = Mathf.Sqrt(Mathf.Max(0f, power) / 10f);
                foreach (var s in all)
                {
                    if (s.Down || s.Col == null) continue;
                    float d = s.Distance(collisionPoint);
                    if (d > reach) continue;
                    Damage(s, Mathf.Min(power, power / Mathf.Max(0.01f, d * d)) * Plugin.HouseBlastFactor.Value, collisionPoint, $"blast {power:0} at {d:0.0} m", Mathf.Clamp(power / Mathf.Max(1f, d * d) / 4000f, 0f, 14f));
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning("House blast: " + e.Message); }
        }
    }
}
