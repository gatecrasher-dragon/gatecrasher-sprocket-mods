using System;
using System.Collections.Generic;
using Sprocket.ArtificialIntelligence;

namespace BattleOverhaul
{
    /// <summary>
    /// Per-mood road preference for path costs. AIOverhaul publishes each tank's mood as AppDomain data
    /// "Sprocket.AIMood.&lt;vehicle root instance id&gt;" (no assembly reference either way). A preference p above 1 makes
    /// every off-road area p times dearer than road; below 1 makes road 1/p times dearer (Sneaky keeps off roads).
    /// </summary>
    internal static class RoadPreference
    {
        private static string parsedFrom;
        private static readonly Dictionary<string, float> byMood = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<(float[] src, float p), float[]> cache = new();
        public static readonly Dictionary<string, int> Uses = new(StringComparer.OrdinalIgnoreCase);

        public static void Reset() { cache.Clear(); Uses.Clear(); }

        /// <summary>The costs this tank routes with: its slope costs, reweighted for roads by its mood.</summary>
        public static float[] Costs(DriverAI d, float[] slopeCosts)
        {
            if (Roads.Current == null || !GeneratedMap.Active) return slopeCosts;
            string mood = MoodOf(d) ?? "Other";
            float p = Pref(mood);
            Uses[mood] = Uses.TryGetValue(mood, out int n) ? n + 1 : 1;
            if (Math.Abs(p - 1f) < 0.01f) return slopeCosts;
            if (cache.TryGetValue((slopeCosts, p), out var c)) return c;
            c = (float[])slopeCosts.Clone();
            if (p > 1f) { for (int i = 0; i < c.Length; i++) if (i != Roads.NavArea && i != 1) c[i] *= p; }
            else c[Roads.NavArea] = c[Roads.NavArea] / p;
            cache[(slopeCosts, p)] = c;
            return c;
        }

        private static string MoodOf(DriverAI d)
        {
            try
            {
                var body = d.body;
                if (body == null) return null;
                return AppDomain.CurrentDomain.GetData("Sprocket.AIMood." + body.transform.root.gameObject.GetInstanceID()) as string;
            }
            catch { return null; }
        }

        private static float Pref(string mood)
        {
            string cfg = Plugin.RoadPreference.Value ?? "";
            if (cfg != parsedFrom)
            {
                parsedFrom = cfg;
                byMood.Clear();
                cache.Clear();
                foreach (var part in cfg.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (kv.Length == 2 && float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) && v > 0.05f)
                        byMood[kv[0]] = Math.Clamp(v, 0.1f, 10f);
                }
            }
            return byMood.TryGetValue(mood, out float p) || byMood.TryGetValue("Other", out p) ? p : 1f;
        }
    }
}
