using System;
using System.IO;
using BepInEx;

namespace AIOverhaul
{
    /// <summary>
    /// The behaviour log (BepInEx\AIOverhaul.log, everything) and the changes log
    /// (BepInEx\AIOverhaul-changes.log, only the moments an AI changes what it is doing).
    /// Both start fresh every game session.
    /// </summary>
    internal static class AiLog
    {
        private static StreamWriter writer, changes;
        private static bool failed, changesFailed;

        internal static bool On => Settings.BehaviourLog != null && Settings.BehaviourLog.Value;

        internal static string FilePath => Path.Combine(Paths.BepInExRootPath, "AIOverhaul.log");
        internal static string ChangesPath => Path.Combine(Paths.BepInExRootPath, "AIOverhaul-changes.log");

        internal static void Start()
        {
            string stamp = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}";
            try
            {
                writer = new StreamWriter(FilePath, false) { AutoFlush = true };
                writer.WriteLine($"# AI Overhaul behaviour log, {stamp}. Time is game time in seconds.");
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Behaviour log file unavailable ({e.Message}); using the BepInEx log.");
            }
            try
            {
                changes = new StreamWriter(ChangesPath, false) { AutoFlush = true };
                changes.WriteLine($"# AI Overhaul behaviour changes, {stamp}. Time is game time in seconds.");
            }
            catch { changesFailed = true; }
        }

        /// <summary>Writes a line when the behaviour log is on.</summary>
        internal static void Info(string message)
        {
            if (On) Write(message);
        }

        /// <summary>A change of behaviour: written to both logs when the behaviour log is on.</summary>
        internal static void Change(string message)
        {
            if (!On) return;
            Write(message);
            if (changesFailed || changes == null) return;
            try { changes.WriteLine(Stamp(message)); }
            catch { changesFailed = true; }
        }

        /// <summary>Always writes (startup and errors).</summary>
        internal static void Write(string message)
        {
            string line = Stamp(message);
            if (!failed && writer != null)
            {
                try { writer.WriteLine(line); }
                catch { failed = true; }
            }
            if (failed || (Settings.LogToConsole != null && Settings.LogToConsole.Value)) Plugin.Logger.LogInfo(line);
        }

        private static string Stamp(string message)
        {
            try { return $"[{UnityEngine.Time.time,8:0.00}] {message}"; }
            catch { return message; }
        }
    }
}
