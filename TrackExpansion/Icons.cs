using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.PartImporting;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PartImporting;
using UnityEngine;

namespace TrackExpansion
{
    /// <summary>
    /// Part icons: each part's own render (Assets\Textures\icon-[asset].png, made by Prerender trackicons) put on its
    /// part card and into the game's icon table, as Module Overhaul does. The game's own icon camera never drew our
    /// parts (their meshes are not in its asset database when it renders icons).
    /// </summary>
    internal static class Icons
    {
        private static readonly Dictionary<string, Sprite> loaded = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, Parts.Def> byName;

        internal static Sprite For(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            if (byName == null)
            {
                byName = new Dictionary<string, Parts.Def>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in Parts.Every) byName[d.Name] = d;
            }
            if (!byName.TryGetValue(partName, out var def)) return null;
            if (loaded.TryGetValue(partName, out var have) && (have == null || !have.WasCollected)) return have;
            return loaded[partName] = Load(def);
        }

        private static Sprite Load(Parts.Def d)
        {
            try
            {
                string file = Path.Combine(Assets.Root, "Textures", $"icon-{d.Asset}.png");
                if (!File.Exists(file)) { Plugin.Logger.LogWarning($"No icon file for {d.Name} ({file})."); return null; }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "TrackExpansion icon " + d.Asset };
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(File.ReadAllBytes(file)), false)) return null;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.hideFlags = HideFlags.HideAndDontSave;
                var s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                s.name = d.Name;
                s.hideFlags = HideFlags.HideAndDontSave;
                return s;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Icon for {d.Name} could not be loaded: {e.Message}");
                return null;
            }
        }

        internal static void Register()
        {
            try
            {
                var lookup = Sprocket.GameIcons.lookup;
                if (lookup == null || lookup.Count == 0) return;
                int n = 0;
                foreach (var d in Parts.Every)
                {
                    var s = For(d.Name);
                    if (s == null) continue;
                    lookup[d.Name] = new Sprocket.GameIcons.Icon { identifier = d.Name, sprite = s };
                    n++;
                }
                Plugin.Logger.LogInfo($"Part icons: {n} of {Parts.Every.Count} added to the game's icon table.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Part icons could not be added: {e.Message}"); }
        }
    }

    /// <summary>The part menu shows PartDisplayCard.Icon, set when the card is made: put the part's own icon on it.</summary>
    [HarmonyPatch(typeof(PartDefinitionCardFactory), nameof(PartDefinitionCardFactory.CreateCard))]
    internal static class PartCardIconPatch
    {
        private static void Postfix(PartDefinition definition, PartDisplayCard __result)
        {
            try
            {
                if (__result == null || definition == null) return;
                var sprite = Icons.For(definition.name);
                if (sprite != null) __result.Icon = sprite;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Part icon for card failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Sprocket.GameIcons), nameof(Sprocket.GameIcons.Initiate))]
    internal static class GameIconsInitiatePatch
    {
        private static void Postfix() => Icons.Register();
    }
}
