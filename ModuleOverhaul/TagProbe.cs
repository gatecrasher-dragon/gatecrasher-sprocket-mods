using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.PartImporting;

namespace ModuleOverhaul
{
    /// <summary>
    /// Logs each distinct set of tags the designer asks the part database for (its spawn lists filter parts by
    /// tag), once, with how many parts matched, so our parts can carry the tags of the list they belong in.
    /// </summary>
    internal static class TagProbe
    {
        private static readonly HashSet<string> seen = new();

        private static void Log(string where, Il2CppStringArray tags, int count)
        {
            try
            {
                if (tags == null) return;
                var list = new List<string>();
                for (int i = 0; i < tags.Length; i++) list.Add(tags[i]);
                string key = where + ":" + string.Join(",", list);
                if (seen.Add(key)) Plugin.Logger.LogInfo($"Part tag query ({where}): [{string.Join(", ", list)}] -> {count} part(s).");
            }
            catch { }
        }

        [HarmonyPatch(typeof(PartDefinitionCardFactory), nameof(PartDefinitionCardFactory.GetAllWithTags), new[] { typeof(Il2CppStringArray) })]
        internal static class CardsPatch
        {
            private static void Postfix(Il2CppStringArray tags, Il2CppReferenceArray<Sprocket.AssetManagement.IAssetInfo> __result) =>
                Log("cards", tags, __result?.Length ?? 0);
        }

        [HarmonyPatch(typeof(PartDefinitionDatabase), nameof(PartDefinitionDatabase.GetAll), new[] { typeof(Il2CppStringArray) })]
        internal static class DatabasePatch
        {
            private static void Postfix(Il2CppStringArray tags, Il2CppReferenceArray<PartDefinition> __result) =>
                Log("database", tags, __result?.Length ?? 0);
        }
    }
}
