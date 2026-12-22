using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>Killfeed above the minimap: killer, shell, victim, ally names blue and enemy names red, 10 s each.</summary>
    public partial class Minimap
    {
        private const float KillTime = 10f;
        private const int KillLines = 5;
        private struct Kill { public string Text, Plain; public float Until; }
        private static readonly List<Kill> kills = new();
        private static readonly HashSet<IntPtr> killReported = new();
        private static readonly Dictionary<IntPtr, int> teamOf = new();
        private static int ownTeam = -1;
        private static GUIStyle killStyle, killShadow;

        // Enemy callsigns: their own words, so they never read as one of ours.
        private static readonly string[] EnemyWords = { "Anvil", "Bastion", "Cinder", "Dagger", "Ember", "Falcon", "Granite", "Hammer" };
        private static readonly Dictionary<IntPtr, string> enemyCallsign = new();
        private static int enemyNext;
        private static int killScene = int.MinValue;

        private static void ResetKills() { kills.Clear(); killReported.Clear(); teamOf.Clear(); enemyCallsign.Clear(); enemyNext = 0; ownTeam = -1; }

        private static string NameOf(IntPtr root)
        {
            if (teamOf.TryGetValue(root, out int t) && t == ownTeam) return Callsign(root, false);
            if (enemyCallsign.TryGetValue(root, out var s)) return s;
            int n = enemyNext++;
            int start = ((GeneratedMap.LastSeed >> 3) & 0x7FFF) % EnemyWords.Length;
            s = $"{EnemyWords[(start + n / 4) % EnemyWords.Length]}-{n % 4 + 1}";
            enemyCallsign[root] = s;
            return s;
        }

        private static string Coloured(IntPtr root, string name) =>
            $"<color=#{(teamOf.TryGetValue(root, out int t) && t == ownTeam ? "4794FF" : "EB3829")}>{name}</color>";

        /// <summary>A vehicle was knocked out or left the battle: one killfeed line, once.</summary>
        private static void Died(IntPtr root, GameObject go)
        {
            if (root == IntPtr.Zero || !killReported.Add(root)) return;
            string victim = NameOf(root);
            GameObject by = ModBridge.LastHitBy(go);
            string shell = ModBridge.LastHitShell(go);
            string text, plain;
            if (by != null && by.Pointer != root)
            {
                IntPtr k = by.transform.root.gameObject.Pointer;
                string killer = NameOf(k);
                text = $"{Coloured(k, killer)}  {shell}  {Coloured(root, victim)}";
                plain = $"{killer}  {shell}  {victim}";
            }
            else if (shell != null) { text = $"{shell}  {Coloured(root, victim)}"; plain = $"{shell}  {victim}"; }
            else { text = $"{Coloured(root, victim)} knocked out"; plain = $"{victim} knocked out"; }
            kills.Add(new Kill { Text = text, Plain = plain, Until = Time.unscaledTime + KillTime });
            if (kills.Count > KillLines) kills.RemoveAt(0);
            Plugin.Logger.LogInfo($"Killfeed: {plain}");
        }

        /// <summary>From Scan: every vehicle's team, and deaths (knocked out, or gone since the last scan).</summary>
        private static void KillScan(Sprocket.Vehicles.VehicleBehaviour[] all, int team)
        {
            if (team < 0) return;
            // A new battle (scene) starts clean, whether or not the map is on: nothing from the last one is reported.
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (scene != killScene) { ResetKills(); killScene = scene; }
            if (ownTeam != team) { if (ownTeam >= 0) ResetKills(); ownTeam = team; }
            var present = new HashSet<IntPtr>();
            foreach (var v in all)
            {
                if (v == null) continue;
                var root = v.transform.root;
                if (!present.Add(root.Pointer)) continue;
                teamOf[root.Pointer] = (Id(v) >> 24) & 0xFF;
                if (v.ControlType == Sprocket.Vehicles.Control.ControlType.None || ModBridge.KnockedOut(root.gameObject)) Died(root.Pointer, root.gameObject);
            }
            foreach (var k in new List<IntPtr>(teamOf.Keys)) if (!present.Contains(k)) { Died(k, null); teamOf.Remove(k); }
        }

        private static void DrawKills()
        {
            if (!Plugin.KillfeedOn.Value || !playerIn || PhotoMode) return;
            float now = Time.unscaledTime;
            kills.RemoveAll(k => now >= k.Until);
            if (kills.Count == 0) return;
            killStyle ??= new GUIStyle { fontSize = 13, fontStyle = FontStyle.Bold, richText = true, alignment = TextAnchor.LowerRight };
            killStyle.normal.textColor = new Color(0.92f, 0.92f, 0.88f);
            killShadow ??= new GUIStyle(killStyle) { richText = false };
            killShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            float sw = Screen.width, sh = Screen.height, m = 14f;
            float side = Mathf.Round(sh * 0.26f * Plugin.MinimapScale.Value / 100f);
            float right = sw - m, bottom = sh - Mathf.Round(sh * 0.125f) - side - 6f; // the minimap's top edge, screen space
            const float row = 18f;
            for (int i = 0; i < kills.Count; i++)
            {
                var k = kills[kills.Count - 1 - i]; // newest nearest the map
                var r = new Rect(right - 600f, bottom - (i + 1) * row, 600f, row);
                GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), k.Plain, killShadow);
                GUI.Label(r, k.Text, killStyle);
            }
        }
    }
}
