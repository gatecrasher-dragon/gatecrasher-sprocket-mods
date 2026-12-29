using BepInEx;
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
        public const string Version = "0.1.1";

        internal static ManualLogSource Logger;

        public override void Load()
        {
            Logger = Log;
            Injection.Init();
            AddComponent<LaunchRunner>();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo($"{Name} {Version} loaded.");
        }
    }
}
