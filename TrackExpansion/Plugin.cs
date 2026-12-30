using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace TrackExpansion
{
    /// <summary>
    /// Track Expansion: new road wheels, idlers, sprockets, return rollers, track links and suspension units.
    /// Standalone: depends on no other mod. Asset rules: design\style-guide.md.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.trackexpansion";
        public const string Name = "Track Expansion";
        public const string Version = "0.1.2";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<float> SlackStrength;

        public override void Load()
        {
            Logger = Log;
            SlackStrength = Config.Bind("Tracks", "Slack strength", 1.5f, "Multiplier on how far dynamic slack tightens the pulled span and how readily it reacts (1 = the base effect).");
            Injection.Init();
            AddComponent<LaunchRunner>();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo($"{Name} {Version} loaded.");
        }
    }
}
