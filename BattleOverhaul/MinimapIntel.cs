using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.ArtificialIntelligence;
using Sprocket.Vehicles;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// What our side knows about the enemy, for the map: enemies in sight of the player or of any allied AI (red arrows
    /// that follow them), where each was last sighted once out of sight (faded red, left in place), and a cross for
    /// 10 s where a tank dies (allies always, enemies only if they were marked) before its marker is erased.
    /// </summary>
    public partial class Minimap
    {
        private sealed class Enemy { public Transform T; public float SeenAt = -1f, X, Z, Yaw; }
        private struct Cross { public float X, Z, Until; public Color Col; }

        private const float SeenHold = 1.5f, CrossTime = 10f, PlayerSightRange = 1500f;
        private static readonly Dictionary<IntPtr, Enemy> enemies = new();
        private static readonly HashSet<IntPtr> deadEnemies = new();
        private static readonly List<Cross> crosses = new();
        private static readonly Dictionary<IntPtr, (float x, float z, byte kind)> alliesAlive = new();
        private static Texture2D crossTex;
        private static readonly Color EnemyCol = new(0.92f, 0.22f, 0.16f), AllyCol = new(0.28f, 0.58f, 1f), PlayerCol = new(1f, 0.84f, 0.18f);

        private static void ResetIntel() { ResetKills(); enemies.Clear(); deadEnemies.Clear(); crosses.Clear(); alliesAlive.Clear(); shotSeen = shotCross = false; intelLogAt = 0f; }

        public static void PatchSight(Harmony h)
        {
            // Last, so the forest-concealment postfix has already dropped what the trees hide.
            h.Patch(AccessTools.Method(typeof(DetectionBuffer), nameof(DetectionBuffer.Update)),
                postfix: new HarmonyMethod(typeof(Minimap), nameof(AfterDetection)) { priority = Priority.Last });
        }

        private static bool Seen(Enemy e, float now) => e.SeenAt >= 0f && now - e.SeenAt < SeenHold;

        /// <summary>From Scan (every 0.5 s): enemy list, deaths, and the player's own line of sight (terrain, then the same
        /// foliage, smoke and house test the AI gets).</summary>
        private static void Intel(VehicleBehaviour[] all, int team)
        {
            float now = Time.time;
            var present = new HashSet<IntPtr>();
            foreach (var v in all)
            {
                if (v == null) continue;
                var root = v.transform.root;
                if (((Id(v) >> 24) & 0xFF) == team) continue;
                if (!present.Add(root.Pointer)) continue;
                if (deadEnemies.Contains(root.Pointer)) continue;
                var body = v.Rigidbody; var tr = body != null ? body.transform : v.transform;
                if (v.ControlType == Sprocket.Vehicles.Control.ControlType.None || ModBridge.KnockedOut(root.gameObject)) { EnemyDied(root.Pointer, tr, now); continue; }
                if (!enemies.ContainsKey(root.Pointer)) enemies[root.Pointer] = new Enemy { T = tr };
            }
            foreach (var k in new List<IntPtr>(enemies.Keys)) if (!present.Contains(k)) EnemyDied(k, null, now);

            // Allies and the player: alive last scan, knocked out or gone now -> a cross where they were.
            var now0 = new Dictionary<IntPtr, (float, float, byte)>();
            foreach (var m in marks) if (m.Kind != 2) now0[m.Root] = (m.X, m.Z, m.Kind);
            foreach (var kv in alliesAlive)
                if (!now0.ContainsKey(kv.Key))
                    crosses.Add(new Cross { X = kv.Value.x, Z = kv.Value.z, Until = now + CrossTime, Col = kv.Value.kind == 1 ? PlayerCol : AllyCol });
            alliesAlive.Clear();
            foreach (var kv in now0) alliesAlive[kv.Key] = kv.Value;

            IntelDebug(now);

            // The player's own sight: a clear line over the terrain from the turret height.
            Mark? player = null;
            foreach (var m in marks) if (m.Kind == 1) { player = m; break; }
            if (player == null || player.Value.T == null || Terrain.activeTerrain == null) return;
            int terrainMask = 1 << Terrain.activeTerrain.gameObject.layer;
            var eye = player.Value.T.position + Vector3.up * 2.5f;
            foreach (var e in enemies.Values)
            {
                if (e.T == null || e.T.WasCollected) continue;
                var p = e.T.position + Vector3.up * 1.5f;
                if ((p - eye).sqrMagnitude > PlayerSightRange * PlayerSightRange) continue;
                if (Physics.Linecast(eye, p, terrainMask, QueryTriggerInteraction.Ignore)) continue;
                bool hidden = false;
                try { hidden = TreeConcealment.Hidden(eye, p); } catch { }
                if (!hidden) See(e, now); // forests, smoke, dust and houses hide them from the player as from the AI
            }
        }

        // Debug ("Minimap screenshots"): a count every 30 s, and a screenshot once an enemy is marked and once a cross shows.
#pragma warning disable CS0414 // screenshot flags: playtest builds only
        private static float intelLogAt; private static bool shotSeen, shotCross;
#pragma warning restore CS0414
        private static void IntelDebug(float now)
        {
            int seen = 0, last = 0; foreach (var e in enemies.Values) { if (Seen(e, now)) seen++; else if (e.SeenAt >= 0f) last++; }
            if (now >= intelLogAt) { intelLogAt = now + 30f; Plugin.Logger.LogInfo($"Map intel: {enemies.Count} enemies alive, {seen} in sight, {last} last sighted, {crosses.Count} crosses, {deadEnemies.Count} enemies dead"); }
#if PLAYTEST
            if (!Plugin.MinimapShots.Value) return;
            string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "BattleOverhaul-minimap");
            if (!shotSeen && seen + last > 0 && now - Math.Max(0f, FirstSeen()) > 4f) { shotSeen = true; AutoStart.Capture(dir + "-enemy.png"); Plugin.Logger.LogInfo($"Map intel screenshot: {seen} in sight, {last} last sighted"); }
            if (!shotCross && crosses.Count > 0) { shotCross = true; AutoStart.Capture(dir + "-cross.png"); Plugin.Logger.LogInfo($"Map intel screenshot: {crosses.Count} crosses"); }
#endif
        }
        private static float FirstSeen() { float t = float.MaxValue; foreach (var e in enemies.Values) if (e.SeenAt >= 0f) t = Math.Min(t, e.SeenAt); return t == float.MaxValue ? 0f : t; }

        private static void See(Enemy e, float now)
        {
            e.SeenAt = now;
            var p = e.T.position; var f = e.T.forward;
            e.X = p.x; e.Z = p.z; e.Yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        private static void EnemyDied(IntPtr root, Transform tr, float now)
        {
            deadEnemies.Add(root);
            if (!enemies.TryGetValue(root, out var e)) return;
            enemies.Remove(root);
            if (e.SeenAt < 0f) return; // never marked: its death stays unknown too
            float x = e.X, z = e.Z;
            if (Seen(e, now) && tr != null) { x = tr.position.x; z = tr.position.z; }
            crosses.Add(new Cross { X = x, Z = z, Until = now + CrossTime, Col = EnemyCol });
        }

        /// <summary>Allied AI sight: each target left in its visible list after concealment is matched to an enemy tank.</summary>
        private static unsafe void AfterDetection(DetectionBuffer __instance, Vector3 observerPosition)
        {
            try
            {
                if (enemies.Count == 0 || marks.Count == 0) return;
                bool ours = false;
                foreach (var m in marks)
                {
                    if (m.Kind == 2) continue;
                    float dx = m.X - observerPosition.x, dz = m.Z - observerPosition.z;
                    if (dx * dx + dz * dz < 144f) { ours = true; break; }
                }
                if (!ours) return;
                IntPtr self = __instance.Pointer;
                IntPtr arr = *(IntPtr*)(self + 0x30);   // visible: ShortTargetInfo[]
                int n = *(int*)(self + 0x38);           // visibleCount
                if (arr == IntPtr.Zero || n <= 0) return;
                n = Math.Min(n, *(int*)(arr + 0x18));
                byte* items = (byte*)arr + 0x20;        // 32 bytes each; VisibleCentroid at 16
                float now = Time.time;
                for (int i = 0; i < n; i++)
                {
                    var c = *(Vector3*)(items + i * 32 + 16);
                    Enemy best = null; float bd = 100f; // within 10 m of the tank's centre
                    foreach (var e in enemies.Values)
                    {
                        if (e.T == null || e.T.WasCollected) continue;
                        var p = e.T.position; float dx = p.x - c.x, dz = p.z - c.z, d = dx * dx + dz * dz;
                        if (d < bd) { bd = d; best = e; }
                    }
                    if (best != null) See(best, now);
                }
            }
            catch { }
        }

        /// <summary>Enemy arrows (in sight: bright and following; last sighted: faded, in place) and the death crosses.</summary>
        private static int DrawIntel(int p, float mark)
        {
            float now = Time.time;
            foreach (var e in enemies.Values)
            {
                if (e.SeenAt < 0f) continue;
                bool seen = Seen(e, now) && e.T != null && !e.T.WasCollected;
                float x = e.X, z = e.Z, yaw = e.Yaw;
                if (seen) { var tp = e.T.position; var f = e.T.forward; x = tp.x; z = tp.z; yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
                if (!PlaceMarker(p, x, z, seen ? mark : mark * 0.85f, yaw, arrowTex, seen ? EnemyCol : new Color(EnemyCol.r, EnemyCol.g, EnemyCol.b, 0.45f))) continue;
                p++;
            }
            crosses.RemoveAll(c => c.Until <= now);
            if (crossTex == null) crossTex = MakeCross();
            foreach (var c in crosses)
            {
                var col = c.Col; col.a = Mathf.Clamp01((c.Until - now) / 1.5f); // fades out over its last 1.5 s
                if (PlaceMarker(p, c.X, c.Z, mark * 1.1f, 0f, crossTex, col)) p++;
            }
            return p;
        }

        private static bool PlaceMarker(int p, float x, float z, float s, float yaw, Texture tex, Color col)
        {
            float u = (x - x0) / size, v = (z - z0) / size;
            if (u < 0f || u > 1f || v < 0f || v > 1f) return false;
            var img = Pin(p);
            img.texture = tex;
            img.color = col;
            var rt = img.rectTransform;
            rt.sizeDelta = new Vector2(s, s);
            rt.anchoredPosition = new Vector2(mapRect.x + u * mapRect.width, mapRect.y + v * mapRect.height);
            rt.localEulerAngles = new Vector3(0f, 0f, -yaw);
            return true;
        }

        private static Texture2D MakeCross()
        {
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float a = 0f, o = 0f;
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            float qx = (x + (sx + 0.5f) / 3f) / S * 2f - 1f, qy = (y + (sy + 0.5f) / 3f) / S * 2f - 1f;
                            float d = Math.Min(Math.Abs(qx - qy), Math.Abs(qx + qy)) * 0.7071f;
                            bool inside = Math.Abs(qx) < 0.8f && Math.Abs(qy) < 0.8f;
                            if (inside && d < 0.13f) a += 1f / 9f;
                            else if (Math.Abs(qx) < 0.92f && Math.Abs(qy) < 0.92f && d < 0.25f) o += 1f / 9f;
                        }
                    byte v = (byte)(255 * a), al = (byte)(255 * Mathf.Clamp01(a + o));
                    px[y * S + x] = new Color32(v, v, v, al); // white stroke (tinted), black outline
                }
            tex.SetPixels32(px); tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex); tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }
    }
}
