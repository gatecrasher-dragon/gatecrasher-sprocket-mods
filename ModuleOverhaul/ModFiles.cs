using System.IO;

namespace ModuleOverhaul
{
    /// <summary>
    /// The mod's asset folder beside the DLL: BepInEx\plugins\ModuleOverhaul\Assets, sorted by kind
    /// (Textures\*.png for the part icons, Sounds\&lt;set&gt;\*.wav for the engine loops).
    /// </summary>
    internal static class ModFiles
    {
        internal static readonly string Root = Path.Combine(BepInEx.Paths.PluginPath, "ModuleOverhaul", "Assets");
        private static bool warned;

        /// <summary>The file's stream, or null when it is not there (said once in the log if the whole folder is missing).</summary>
        internal static Stream Open(string folder, string fileName)
        {
            string p = Path.Combine(Root, folder, fileName);
            if (File.Exists(p)) return File.OpenRead(p);
            if (!warned && !Directory.Exists(Root))
            {
                warned = true;
                Plugin.Logger.LogError($"Asset folder missing: {Root}. Install the ModuleOverhaul folder beside ModuleOverhaul.dll.");
            }
            return null;
        }
    }
}
