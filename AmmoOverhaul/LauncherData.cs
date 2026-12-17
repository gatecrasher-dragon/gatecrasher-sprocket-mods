using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Blueprints;
using Sprocket.Vehicles.Cannons;

namespace AmmoOverhaul
{
    /// <summary>Guidance type a Launcher is built for (one size and type per Launcher).</summary>
    internal enum Guidance { Rocket = 0, Mclos = 1, Saclos = 2, BeamRiding = 3, Tv = 4 }

    internal static class GuidanceNames
    {
        internal static readonly string[] Labels = { "Rocket", "MCLOS", "SACLOS", "Beam-riding", "TV" };
        private static readonly string[] Keys = { "rocket", "mclos", "saclos", "beamRiding", "tv" };

        internal static string Label(Guidance g) => Labels[(int)g];
        internal static string Key(Guidance g) => Keys[(int)g];

        internal static Guidance Parse(string key)
        {
            for (int i = 0; i < Keys.Length; i++)
                if (string.Equals(Keys[i], key, StringComparison.OrdinalIgnoreCase)) return (Guidance)i;
            return Guidance.Rocket;
        }
    }

    /// <summary>A Launcher's builder settings, saved with its cannon blueprint.</summary>
    internal sealed class LauncherSettings
    {
        internal const int MaxSalvo = 40;
        internal const float MaxRippleDelay = 2f;
        internal const float MinPropellant = 0.5f, MaxPropellant = 1.5f;
        internal const int MinLaunchAngle = -10, MaxLaunchAngle = 45;

        public Guidance Guidance = Guidance.Rocket;
        /// <summary>Number of tubes (saved as "salvo" for older designs).</summary>
        public int Tubes = 1;
        /// <summary>Rows as the user set them; ignored (square layout) until RowsSet.</summary>
        public int Rows = 1;
        public bool RowsSet;
        /// <summary>On: every tube fires per trigger press (one reload for all). Off: one tube per press.</summary>
        public bool SalvoFire = true;
        public float RippleDelay = 0.2f;
        public bool Rails;
        public float PropellantLength = 1f;
        /// <summary>Whole degrees the tubes are tilted up from the gun line.</summary>
        public int LaunchAngle = 0;

        /// <summary>Rows built: the user's, or the squarest layout.</summary>
        public int LayoutRows => RowsSet ? Math.Clamp(Rows, 1, Math.Max(1, Tubes)) : Math.Max(1, (int)Math.Round(Math.Sqrt(Math.Max(1, Tubes))));

        /// <summary>Tubes per full row; the last row may be shorter.</summary>
        public int PerRow => Math.Max(1, (int)Math.Ceiling(Math.Max(1, Tubes) / (double)LayoutRows));

        /// <summary>Tubes actually built.</summary>
        public int EffectiveSalvo => Math.Max(1, Tubes);

        /// <summary>Rounds loaded and fired per trigger press.</summary>
        public int RoundsPerLoad => SalvoFire ? EffectiveSalvo : 1;

        public void Clamp()
        {
            Tubes = Math.Clamp(Tubes, 1, MaxSalvo);
            Rows = Math.Clamp(Rows, 1, Tubes);
            if (float.IsNaN(RippleDelay)) RippleDelay = 0.2f;
            RippleDelay = Math.Clamp(RippleDelay, 0f, MaxRippleDelay);
            if (float.IsNaN(PropellantLength)) PropellantLength = 1f;
            PropellantLength = Math.Clamp(PropellantLength, MinPropellant, MaxPropellant);
            LaunchAngle = Math.Clamp(LaunchAngle, MinLaunchAngle, MaxLaunchAngle);
            if (!Enum.IsDefined(typeof(Guidance), Guidance)) Guidance = Guidance.Rocket;
            if (Guidance == Guidance.Mclos || Guidance == Guidance.Tv) Rails = true; // MCLOS and TV rounds are rail-launched only
        }

        public LauncherSettings Copy() => (LauncherSettings)MemberwiseClone();

        public JsonObject ToJson() => new JsonObject
        {
            ["guidance"] = GuidanceNames.Key(Guidance),
            ["salvo"] = Tubes,
            ["rows"] = Rows,
            ["rowsSet"] = RowsSet,
            ["salvoFire"] = SalvoFire,
            ["rippleDelay"] = Math.Round(RippleDelay, 3),
            ["style"] = Rails ? "rail" : "tube",
            ["propellantLength"] = Math.Round(PropellantLength, 3),
            ["launchAngle"] = LaunchAngle,
        };

        public static LauncherSettings FromJson(JsonObject o)
        {
            var s = new LauncherSettings();
            if (o == null) return s;
            try { if (o["guidance"] is JsonValue g) s.Guidance = GuidanceNames.Parse(g.GetValue<string>()); } catch { }
            try { if (o["salvo"] is JsonValue v) s.Tubes = v.GetValue<int>(); } catch { }
            try { if (o["rows"] is JsonValue v) s.Rows = v.GetValue<int>(); } catch { }
            // Older designs had no rowsSet: a row count other than 1 was the user's.
            try { s.RowsSet = o["rowsSet"] is JsonValue v ? v.GetValue<bool>() : s.Rows > 1; } catch { }
            try { if (o["salvoFire"] is JsonValue v) s.SalvoFire = v.GetValue<bool>(); } catch { }
            try { if (o["rippleDelay"] is JsonValue v) s.RippleDelay = (float)v.GetValue<double>(); } catch { }
            try { if (o["style"] is JsonValue v) s.Rails = string.Equals(v.GetValue<string>(), "rail", StringComparison.OrdinalIgnoreCase); } catch { }
            try { if (o["propellantLength"] is JsonValue v) s.PropellantLength = (float)v.GetValue<double>(); } catch { }
            try { if (o["launchAngle"] is JsonValue v) s.LaunchAngle = (int)Math.Round(v.GetValue<double>()); } catch { }
            s.Clamp();
            return s;
        }

        public override string ToString() =>
            $"{GuidanceNames.Label(Guidance)}, {Tubes} tube(s) in {LayoutRows} row(s){(RowsSet ? "" : " (square)")}, " +
            $"{(SalvoFire ? $"salvo, ripple {RippleDelay:0.###} s" : "single shots")}, {(Rails ? "rail" : "tube")}, " +
            $"propellant x{PropellantLength:0.##}, launch angle {LaunchAngle} deg";
    }

    /// <summary>
    /// Launcher data stored on its cannon blueprint. In the vehicle file it is one extra key,
    /// "ammoOverhaul", on the cannon blueprint: a versioned JSON string with a "launcher" section
    /// (and later "missiles"). Copies of the blueprint carry it, because the game copies
    /// blueprints by saving and loading them.
    /// </summary>
    internal static class LauncherData
    {
        internal const string SaveKey = "ammoOverhaul";
        internal const int FormatVersion = 2; // 2: launch angle default 0 (was 10)

        private sealed class Entry
        {
            public CannonBlueprint KeepAlive; // holds the blueprint so its pointer is not reused
            public LauncherSettings Settings; // null on an ordinary cannon
            public AutocannonSettings Autocannon; // null unless the cannon is an autocannon
            public string Breech;             // breech design name; null = the default design
            public Dictionary<string, float> Fillers = new(StringComparer.OrdinalIgnoreCase); // round label -> filler ratio
            public JsonObject Extra;          // sections this version does not use, kept as loaded
        }

        internal const float MinFiller = 0.25f, MaxFiller = 3f;          // cannon shells
        internal const float MinMissileFiller = 0.9f, MaxMissileFiller = 1.1f; // launcher warheads
        internal static float MissileFiller(float ratio) => Math.Clamp(ratio, MinMissileFiller, MaxMissileFiller);

        private static readonly Dictionary<IntPtr, Entry> entries = new();
        /// <summary>Blueprints that came from a saved design carrying this mod's data (not freshly placed parts).</summary>
        private static readonly HashSet<IntPtr> saved = new();
        internal static bool FromSave(CannonBlueprint blueprint) => blueprint != null && saved.Contains(blueprint.Pointer);

        private static Entry EntryOf(CannonBlueprint blueprint)
        {
            if (!entries.TryGetValue(blueprint.Pointer, out var e))
            {
                e = new Entry { KeepAlive = blueprint };
                entries[blueprint.Pointer] = e;
            }
            return e;
        }

        /// <summary>The Launcher settings of a blueprint, created with defaults if it has none.</summary>
        internal static LauncherSettings For(CannonBlueprint blueprint)
        {
            if (blueprint == null) return null;
            var e = EntryOf(blueprint);
            if (e.Settings == null)
            {
                e.Settings = new LauncherSettings();
                LauncherLog.Verb($"New Launcher design '{SafeName(blueprint)}': defaults ({e.Settings}).");
            }
            return e.Settings;
        }

        /// <summary>The settings if this blueprint has any, else null (no defaults created).</summary>
        internal static LauncherSettings Find(CannonBlueprint blueprint) =>
            blueprint != null && entries.TryGetValue(blueprint.Pointer, out var e) ? e.Settings : null;

        /// <summary>The autocannon settings of a blueprint, created with defaults if it has none.</summary>
        internal static AutocannonSettings AutocannonFor(CannonBlueprint blueprint)
        {
            if (blueprint == null) return null;
            var e = EntryOf(blueprint);
            if (e.Autocannon == null)
            {
                e.Autocannon = new AutocannonSettings();
                Plugin.Verb($"New autocannon design '{SafeName(blueprint)}': defaults ({e.Autocannon}).");
            }
            return e.Autocannon;
        }

        /// <summary>The saved breech design name of a blueprint, or null for the default.</summary>
        internal static string Breech(CannonBlueprint blueprint) =>
            blueprint != null && entries.TryGetValue(blueprint.Pointer, out var e) ? e.Breech : null;

        internal static void SetBreech(CannonBlueprint blueprint, string name)
        {
            if (blueprint != null) EntryOf(blueprint).Breech = name;
        }

        /// <summary>The autocannon settings if this blueprint has any, else null.</summary>
        internal static AutocannonSettings AutocannonFind(CannonBlueprint blueprint) =>
            blueprint != null && entries.TryGetValue(blueprint.Pointer, out var e) ? e.Autocannon : null;

        /// <summary>Saved explosive filler ratio of a round on this cannon (1 = the default equation).</summary>
        internal static float Filler(CannonBlueprint blueprint, string round)
        {
            if (blueprint == null || round == null || !entries.TryGetValue(blueprint.Pointer, out var e)) return 1f;
            return e.Fillers.TryGetValue(round, out float f) ? Math.Clamp(f, MinFiller, MaxFiller) : 1f;
        }

        internal static void SetFiller(CannonBlueprint blueprint, string round, float ratio)
        {
            if (blueprint == null || round == null) return;
            ratio = Math.Clamp(ratio, MinFiller, MaxFiller);
            var e = EntryOf(blueprint);
            if (Math.Abs(ratio - 1f) < 1e-4f) e.Fillers.Remove(round);
            else e.Fillers[round] = (float)Math.Round(ratio, 4);
        }

        internal static string Serialize(CannonBlueprint blueprint)
        {
            if (blueprint == null || !entries.TryGetValue(blueprint.Pointer, out var e)) return null;
            if (e.Settings == null && e.Autocannon == null && e.Breech == null && e.Fillers.Count == 0 && e.Extra == null) return null;
            var root = e.Extra != null ? (JsonObject)JsonNode.Parse(e.Extra.ToJsonString()) : new JsonObject();
            root["v"] = FormatVersion;
            if (e.Settings != null) root["launcher"] = e.Settings.ToJson();
            if (e.Autocannon != null) root["autocannon"] = e.Autocannon.ToJson();
            if (e.Breech != null) root["breech"] = e.Breech;
            if (e.Fillers.Count > 0)
            {
                var shells = new JsonObject();
                foreach (var kv in e.Fillers) shells[kv.Key] = new JsonObject { ["filler"] = Math.Round(kv.Value, 4) };
                root["shells"] = shells;
            }
            return root.ToJsonString();
        }

        /// <summary>Sets (or, with null text, clears) the data of a blueprint from its saved text.</summary>
        internal static void Deserialize(CannonBlueprint blueprint, string text)
        {
            if (blueprint == null) return;
            if (string.IsNullOrEmpty(text))
            {
                entries.Remove(blueprint.Pointer); // a reused pointer must not inherit old data
                saved.Remove(blueprint.Pointer);
                return;
            }
            saved.Add(blueprint.Pointer);
            JsonObject root;
            try { root = JsonNode.Parse(text) as JsonObject; }
            catch (JsonException ex)
            {
                LauncherLog.Warn($"Design '{SafeName(blueprint)}': saved Launcher data unreadable ({ex.Message}); defaults used.");
                root = null;
            }
            var launcher = root?["launcher"] as JsonObject;
            var settings = launcher != null ? LauncherSettings.FromJson(launcher) : null;
            int version = 0;
            try { if (root?["v"] is JsonValue vv) version = vv.GetValue<int>(); } catch { }
            if (settings != null && version < 2 && settings.LaunchAngle == 10)
            {
                // Saved before wing lift, with the old default angle: the new default replaces it.
                settings.LaunchAngle = 0;
                LauncherLog.Info($"Design '{SafeName(blueprint)}': launch angle 10 deg (the old default) set to 0.");
            }
            var auto = root?["autocannon"] as JsonObject;
            var entry = new Entry { KeepAlive = blueprint, Settings = settings, Autocannon = auto != null ? AutocannonSettings.FromJson(auto) : null };
            try { if (root?["breech"] is JsonValue bv) entry.Breech = bv.GetValue<string>(); } catch { }
            if (root?["shells"] is JsonObject shells)
            {
                foreach (var kv in shells)
                {
                    try
                    {
                        if (kv.Value?["filler"] is JsonValue f)
                            entry.Fillers[kv.Key] = Math.Clamp((float)f.GetValue<double>(), MinFiller, MaxFiller);
                    }
                    catch { }
                }
            }
            if (root != null)
            {
                root.Remove("launcher");
                root.Remove("autocannon");
                root.Remove("breech");
                root.Remove("shells");
                root.Remove("v");
            }
            entry.Extra = root != null && root.Count > 0 ? root : null;
            entries[blueprint.Pointer] = entry;
        }

        internal static string SafeName(CannonBlueprint blueprint)
        {
            try { return blueprint.Name ?? "?"; } catch { return "?"; }
        }

        /// <summary>The saved string for a key, or null if the save has none (never throws).</summary>
        internal static string ReadOptionalString(IBlueprintDeserializer info, string key)
        {
            if (info == null) return null;
            try
            {
                var copier = info.TryCast<BlueprintCopier>();
                if (copier != null)
                {
                    Il2CppSystem.Object value = null;
                    return copier.TryGetValue(key, out value) && value != null ? value.ToString() : null;
                }
                var wrapper = info.TryCast<SerializationBlueprintWrapper>();
                if (wrapper?.info != null)
                {
                    var it = wrapper.info.GetEnumerator();
                    bool found = false;
                    while (it.MoveNext())
                        if (it.Name == key) { found = true; break; }
                    if (!found) return null;
                }
                return info.GetString(key);
            }
            catch
            {
                return null;
            }
        }
    }

    [HarmonyPatch(typeof(CannonBlueprint), nameof(CannonBlueprint.Save))]
    internal static class LauncherBlueprintSavePatch
    {
        private static void Postfix(CannonBlueprint __instance, IBlueprintSerializer info)
        {
            try
            {
                string text = LauncherData.Serialize(__instance);
                if (text == null) return;
                info.AddValue(LauncherData.SaveKey, text);
                LauncherLog.Verb($"Saved Launcher data of '{LauncherData.SafeName(__instance)}': {text}");
            }
            catch (Exception e) { LauncherLog.Error($"Saving Launcher data failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CannonBlueprint), nameof(CannonBlueprint.Load))]
    internal static class LauncherBlueprintLoadPatch
    {
        private static void Postfix(CannonBlueprint __instance, IBlueprintDeserializer info)
        {
            try
            {
                string text = LauncherData.ReadOptionalString(info, LauncherData.SaveKey);
                LauncherData.Deserialize(__instance, text);
                if (text != null)
                    LauncherLog.Verb($"Loaded Launcher data of '{LauncherData.SafeName(__instance)}': {LauncherData.Find(__instance)}");
            }
            catch (Exception e) { LauncherLog.Error($"Loading Launcher data failed: {e.Message}"); }
        }
    }

    /// <summary>[Launcher] config section.</summary>
    internal static class LauncherConfig
    {
        internal static ConfigEntry<UnityEngine.InputSystem.Key> FireMissileKey;
        internal static ConfigEntry<float> CrewDistanceMultiplier;
        internal static ConfigEntry<float> RocketDispersion, TvCruiseHeight;
        internal static ConfigEntry<float> ArmingDistance, TvArmingDistance;
        private static ConfigEntry<float>[] steering;

        /// <summary>Steering force (N) of a guidance type at 125 mm; it scales with calibre squared.</summary>
        internal static float SteeringForce(Guidance g) => steering == null || (int)g >= steering.Length ? 200f : Math.Max(1f, steering[(int)g].Value);

        internal static void Bind(ConfigFile config)
        {
            steering = new ConfigEntry<float>[5];
            steering[0] = null;
            steering[1] = config.Bind("Launcher", "MCLOS steering force", 153f, "Steering force (N) of a 125 mm MCLOS missile; sideways acceleration = force / mass. Scales with calibre squared.");
            steering[2] = config.Bind("Launcher", "SACLOS steering force", 300f, "Steering force (N) of a 125 mm SACLOS missile.");
            steering[3] = config.Bind("Launcher", "Beam-riding steering force", 400f, "Steering force (N) of a 125 mm beam-riding missile.");
            steering[4] = config.Bind("Launcher", "TV steering force", 720f, "Steering force (N) of a 125 mm TV missile.");
            RocketDispersion = config.Bind("Launcher", "Rocket dispersion at 70 mm", 1.0f,
                "Launch direction scatter (degrees) of a 70 mm rocket; none at the 150 mm rocket mass, rising again above it.");
            TvCruiseHeight = config.Bind("Launcher", "TV cruise height", 60f, "Height (m) a TV missile cruises above the higher of its launch point and lock point.");
            ArmingDistance = config.Bind("Launcher", "Arming distance", 100f, "Distance (m) rockets and guided missiles travel before their warhead arms.");
            TvArmingDistance = config.Bind("Launcher", "TV arming distance", 300f, "Distance (m) a TV missile travels before its warhead arms.");
            FireMissileKey = config.Bind("Launcher", "Fire missile key", UnityEngine.InputSystem.Key.Digit6,
                "Key that fires Launchers on a vehicle that also has a cannon (with no cannon, Launchers use the normal fire input).");
            CrewDistanceMultiplier = config.Bind("Launcher", "Launcher crew distance multiplier", 2f,
                "Multiplier on how far the loader and gunner can be from a Launcher, over the vanilla cannon distances.");
        }
    }
}
