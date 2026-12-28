using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PlateFixes
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(QolCutHook.QolGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "sprocket.platefixes";
        public const string Name = "Plate Fixes";
        public const string Version = "1.1.0";

        internal static ManualLogSource Logger;

        public override void Load()
        {
            Logger = Log;
            PlateFixes.Bind(Config);
            QolCutHook.Bind(Config);
            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin).Assembly);
            QolCutHook.Patch(harmony);
            Logger.LogInfo($"{Name} {Version} loaded.");
        }
    }
}
