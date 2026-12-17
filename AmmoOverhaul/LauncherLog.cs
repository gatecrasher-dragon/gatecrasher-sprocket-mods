using System;
using System.IO;
using BepInEx;

namespace AmmoOverhaul
{
    /// <summary>
    /// Separate log for everything Launcher, rocket and missile related:
    /// BepInEx\AmmoOverhaul-Launcher.log, started fresh each session. Warnings and errors are also
    /// written to the main BepInEx log so they are not missed.
    /// </summary>
    internal static class LauncherLog
    {
        private static StreamWriter writer;
        private static bool failed;
        private static readonly object gate = new();

        internal static string FilePath => Path.Combine(Paths.BepInExRootPath, "AmmoOverhaul-Launcher.log");

        /// <summary>Always written.</summary>
        internal static void Info(string message) => Write("Info", message);

        /// <summary>Written only with verbose logging on (same switch as the main log).</summary>
        internal static void Verb(string message)
        {
            if (Plugin.Verbose != null && Plugin.Verbose.Value) Write("Verbose", message);
        }

        internal static void Warn(string message)
        {
            Write("Warning", message);
            Plugin.Logger.LogWarning("[Launcher] " + message);
        }

        internal static void Error(string message)
        {
            Write("Error", message);
            Plugin.Logger.LogError("[Launcher] " + message);
        }

        private static void Write(string level, string message)
        {
            if (failed) return;
            try
            {
                lock (gate)
                {
                    if (writer == null)
                    {
                        writer = new StreamWriter(FilePath, append: false) { AutoFlush = true };
                        writer.WriteLine($"Ammunition Overhaul {Plugin.Version}: Launcher, rocket and missile log, started {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    }
                    writer.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] [{level,-7}] {message}");
                }
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Launcher log could not be written ({e.Message}); Launcher messages go to the main log.");
                Plugin.Logger.LogInfo("[Launcher] " + message);
            }
        }
    }
}
