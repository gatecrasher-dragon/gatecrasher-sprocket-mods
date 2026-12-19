using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Sprocket;
using Sprocket.Spawning;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Team spawns for generated maps. Each Deathmatch team's SpawnLocator keeps its points (child transforms); they are
    /// laid out as a formation of rows facing the enemy, around a team centre on a circle about the battle area's centre.
    /// The centre is nudged to the flattest ground nearby. "Map" keeps the template's own points (scaled by BattleArea).
    /// </summary>
    internal static class CustomSpawns
    {
        public static readonly string[] Layouts = { "Map", "Opposite", "Diagonal", "Random" };
        private const float Margin = 130f, Lateral = 20f, Depth = 25f, PerRow = 6;

        /// <summary>The points that are used (for plateaus and road nodes), or null to keep the map's own layout.</summary>
        public static List<(float x, float z)> Place(MapGen gen, (float x0, float z0, float x1, float z1) a, int seed, out string report)
        {
            report = "map layout";
            string layout = (Plugin.GenSpawns.Value ?? "Map").Trim();
            var teams = TeamLocators();
            if (teams.Count < 2) { report = $"{teams.Count} team spawn locators found: map layout kept"; return Used(teams); }
            if (layout.Equals("Map", StringComparison.OrdinalIgnoreCase)) { report = $"map layout, {teams.Count} teams"; return Used(teams); }

            var rng = new System.Random(seed * 131 + 7);
            float cx = (a.x0 + a.x1) * 0.5f, cz = (a.z0 + a.z1) * 0.5f;
            float half = Math.Min(a.x1 - a.x0, a.z1 - a.z0) * 0.5f - Margin;
            bool diagonal = layout.Equals("Diagonal", StringComparison.OrdinalIgnoreCase);
            float angle = layout.ToLowerInvariant() switch
            {
                "diagonal" => 45f + 90f * rng.Next(4),
                "random" => (float)rng.NextDouble() * 360f,
                _ => 90f * rng.Next(4),
            };
            float maxR = diagonal ? half * 1.4142f : half;
            float want = Plugin.GenSpawnDistance.Value;
            float r = Math.Clamp(want > 0f ? want * 0.5f : maxR * 0.85f, 100f, Math.Max(100f, maxR));

            var centres = new List<Vector2>();
            for (int i = 0; i < teams.Count; i++)
            {
                float t = (angle + i * 360f / teams.Count) * Mathf.Deg2Rad;
                var c = new Vector2(cx + (float)Math.Cos(t) * r, cz + (float)Math.Sin(t) * r);
                c = new Vector2(Math.Clamp(c.x, cx - half, cx + half), Math.Clamp(c.y, cz - half, cz + half));
                centres.Add(Flattest(gen, c, cx, cz, half));
            }

            var used = new List<(float x, float z)>();
            int points = 0;
            for (int i = 0; i < teams.Count; i++)
            {
                var c = centres[i];
                // Face the other teams' mean (two teams: each other).
                var enemy = Vector2.zero;
                for (int j = 0; j < centres.Count; j++) if (j != i) enemy += centres[j];
                enemy /= centres.Count - 1;
                var f = (enemy - c).normalized;
                var right = new Vector2(f.y, -f.x);
                var rot = Quaternion.LookRotation(new Vector3(f.x, 0f, f.y));
                var tr = teams[i].transform;
                tr.position = new Vector3(c.x, tr.position.y, c.y);
                tr.rotation = rot;
                int n = tr.childCount;
                for (int k = 0; k < n; k++)
                {
                    int row = k / (int)PerRow, col = k % (int)PerRow;
                    int inRow = Math.Min((int)PerRow, n - row * (int)PerRow);
                    float lat = (col - (inRow - 1) * 0.5f) * Lateral;
                    var p = c + right * lat - f * (row * Depth);
                    p = new Vector2(Math.Clamp(p.x, cx - half - Margin + 40f, cx + half + Margin - 40f), Math.Clamp(p.y, cz - half - Margin + 40f, cz + half + Margin - 40f));
                    var ch = tr.GetChild(k);
                    ch.position = new Vector3(p.x, ch.position.y, p.y);
                    ch.rotation = rot;
                    used.Add((p.x, p.y));
                    points++;
                }
            }
            float sep = centres.Count == 2 ? (centres[0] - centres[1]).magnitude : 2f * r;
            report = $"{layout}: {teams.Count} teams, {points} points in rows of {PerRow}, {sep:0} m apart (asked {(want > 0f ? want.ToString("0") : "auto")}), facing {angle:0} deg";
            return used;
        }

        /// <summary>Within 120 m of the wanted centre, the spot with the gentlest ground (slight pull towards the wanted spot).</summary>
        private static Vector2 Flattest(MapGen gen, Vector2 c, float cx, float cz, float half)
        {
            Vector2 best = c; float bestScore = float.MaxValue;
            for (float dz = -120f; dz <= 120f; dz += 30f)
                for (float dx = -120f; dx <= 120f; dx += 30f)
                {
                    var p = new Vector2(Math.Clamp(c.x + dx, cx - half, cx + half), Math.Clamp(c.y + dz, cz - half, cz + half));
                    float s = 0f;
                    for (float o = -40f; o <= 40f; o += 40f)
                    {
                        s += Math.Abs(gen.BaseHeight(p.x + 30f, p.y + o) - gen.BaseHeight(p.x - 30f, p.y + o));
                        s += Math.Abs(gen.BaseHeight(p.x + o, p.y + 30f) - gen.BaseHeight(p.x + o, p.y - 30f));
                    }
                    float score = s + (p - c).magnitude * 0.01f;
                    if (score < bestScore) { bestScore = score; best = p; }
                }
            return best;
        }

        private static List<(float x, float z)> Used(List<SpawnLocator> teams)
        {
            if (teams.Count == 0) return null;
            var l = new List<(float x, float z)>();
            foreach (var t in teams)
                for (int i = 0; i < t.transform.childCount; i++) { var p = t.transform.GetChild(i).position; l.Add((p.x, p.z)); }
            return l;
        }

        /// <summary>The spawn locator of each Deathmatch team (inactive objects included), in team order, no repeats.</summary>
        public static List<SpawnLocator> TeamLocators()
        {
            var list = new List<SpawnLocator>();
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<DeathmatchGameMode>()))
            {
                var dm = o.TryCast<DeathmatchGameMode>();
                if (dm == null || !dm.gameObject.scene.IsValid() || dm.teams == null) continue;
                foreach (var t in dm.teams)
                {
                    var l = t?.spawnPoints;
                    if (l == null) continue;
                    bool dup = false;
                    foreach (var x in list) if (x.Pointer == l.Pointer) dup = true;
                    if (!dup) list.Add(l);
                }
                if (list.Count > 0) break;
            }
            return list;
        }
    }
}
