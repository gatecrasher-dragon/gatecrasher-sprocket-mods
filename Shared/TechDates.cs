using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Sprocket.TechTrees;

namespace Gatecrasher.Shared
{
    /// <summary>
    /// Introduction dates of the mods' technology, shared by every plugin (each compiles this file in). The defaults are
    /// in code; BepInEx\plugins\tech-dates.txt (key | yyyy.mm.dd) overrides any of them. A piece of technology is
    /// available once the design's date has reached its date: the designer's era (its technology date) while designing.
    /// With no designer date (battle, menus) or the designer's "no limit" date, everything is available.
    /// </summary>
    internal static class TechDates
    {
        internal static string FilePath => Path.Combine(BepInEx.Paths.PluginPath, "tech-dates.txt");

        private static Dictionary<string, int> dates;
        private static DateTime loadedAt;

        /// <summary>yyyymmdd of a key: the file's value, else the default given, else 0 (always available).</summary>
        internal static int Of(string key, int fallback = 0)
        {
            Load();
            return dates.TryGetValue(key, out int d) ? d : fallback;
        }

        private static void Load()
        {
            try
            {
                var at = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
                if (dates != null && at == loadedAt) return;
                loadedAt = at;
                dates = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (at == DateTime.MinValue) return;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    string s = raw.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    var f = s.Split('|');
                    if (f.Length < 2) continue;
                    int d = Parse(f[1].Trim());
                    if (d > 0) dates[f[0].Trim()] = d;
                }
            }
            catch { dates ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); }
        }

        internal static int Parse(string s)
        {
            var p = s.Split('.', '-', '/');
            if (p.Length == 0 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)) return 0;
            int m = p.Length > 1 && int.TryParse(p[1], out int mm) ? mm : 1;
            int d = p.Length > 2 && int.TryParse(p[2], out int dd) ? dd : 1;
            return y * 10000 + m * 100 + d;
        }

        internal static int Key(TechDate d) => d.Year * 10000 + d.Month * 100 + d.Day;

        internal static string Show(int d) => $"{d / 10000}";

        // ---- the design's date ----------------------------------------------------------------------------------

        private static Sprocket.VehicleDesigner.VehicleDesignerCore core;
        private static int coreFrame = -1;

        /// <summary>The designer's technology date (yyyymmdd), or int.MaxValue outside the designer or with no limit.</summary>
        internal static int Now()
        {
            try
            {
                if (core == null || core.WasCollected)
                {
                    int f = UnityEngine.Time.frameCount;
                    if (f == coreFrame) return int.MaxValue;
                    coreFrame = f;
                    core = UnityEngine.Object.FindObjectOfType<Sprocket.VehicleDesigner.VehicleDesignerCore>();
                    if (core == null) return int.MaxValue;
                }
                if (!core.isActiveAndEnabled || !core.HasEditor) return int.MaxValue;
                var d = core.TechnologyDate;
                if (d.Year == 0 || d.Year >= 9999) return int.MaxValue;
                return Key(d);
            }
            catch { return int.MaxValue; }
        }

        /// <summary>The "Ignore era requirements" cheat (Options > Gameplay, Ammo Overhaul), shared by every plugin in the process.</summary>
        internal const string IgnoreKey = "gatecrasher.ignoreEraRequirements";
        internal static bool Ignored
        {
            get { try { return AppDomain.CurrentDomain.GetData(IgnoreKey) is bool b && b; } catch { return false; } }
            set { try { AppDomain.CurrentDomain.SetData(IgnoreKey, value); } catch { } }
        }

        /// <summary>Whether the technology of this key (default date given) is available at the design's date.</summary>
        internal static bool Available(string key, int fallback) => Ignored || Of(key, fallback) <= Now();

        /// <summary>As above; a key missing from tech-dates.txt is always available.</summary>
        internal static bool Available(string key) => Available(key, 0);
    }
}
