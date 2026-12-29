using System;
using System.IO;

namespace AmmoOverhaul
{
    /// <summary>
    /// The mod's asset folder beside the DLL: BepInEx\plugins\AmmoOverhaul\Assets, sorted by kind
    /// (Data\*.json, Textures\*.png, Sounds\*.wav and *.ulw, Bundles\*.bundle).
    /// </summary>
    internal static class ModFiles
    {
        internal static readonly string Root = Path.Combine(BepInEx.Paths.PluginPath, "AmmoOverhaul", "Assets");
        private static bool warned;

        internal static string Folder(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".png" => "Textures",
            ".json" => "Data",
            ".wav" or ".ulw" => "Sounds",
            ".bundle" => "Bundles",
            _ => "",
        };

        internal static string PathOf(string fileName) => Path.Combine(Root, Folder(fileName), fileName);

        /// <summary>The file's stream, or null when it is not there (said once in the log if the whole folder is missing).</summary>
        internal static Stream Open(string fileName)
        {
            string p = PathOf(fileName);
            if (File.Exists(p)) return File.OpenRead(p);
            if (!warned && !Directory.Exists(Root))
            {
                warned = true;
                Plugin.Logger.LogError($"Asset folder missing: {Root}. Install the AmmoOverhaul folder beside AmmoOverhaul.dll.");
            }
            return null;
        }
    }
}
