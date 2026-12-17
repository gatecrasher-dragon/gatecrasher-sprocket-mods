using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PlateFixes
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.platefixes";
        public const string Name = "Plate Fixes";
        public const string Version = "1.0.0";

        internal static ManualLogSource Logger;

        public override void Load()
        {
            Logger = Log;
            PlateFixes.Bind(Config);
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo($"{Name} {Version} loaded.");
        }
    }
}
