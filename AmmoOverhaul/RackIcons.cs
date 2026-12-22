using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Part icons for the racks, the magazine, the autocannon and the Launcher. The game looks part icons up by part name in GameIcons.lookup,
    /// so the embedded 128x128 PNGs are added there under 'projectileRack' and 'chargeRack'.
    /// </summary>
    internal static class RackIcons
    {
        private static readonly (string Key, string File)[] Icons =
        {
            ("projectileRack", "projectileRackIcon.png"),
            ("chargeRack", "chargeRackIcon.png"),
            (Launchers.PartName, "launcherIcon.png"),
            (Autocannons.PartName, "autocannonIcon.png"),
            (RackKinds.MagazineName, "magazineIcon.png"),
        };

        private static Sprite[] sprites;
        private static bool failed;

        /// <summary>Adds any missing rack icons; true once the game's icon table exists.</summary>
        internal static bool Register()
        {
            if (failed) return true;
            try
            {
                var lookup = Sprocket.GameIcons.lookup;
                if (lookup == null || lookup.Count == 0) return false;
                sprites ??= Load();
                int added = 0;
                for (int i = 0; i < Icons.Length; i++)
                {
                    if (sprites[i] == null || lookup.ContainsKey(Icons[i].Key)) continue;
                    var icon = new Sprocket.GameIcons.Icon { identifier = Icons[i].Key, sprite = sprites[i] };
                    lookup[Icons[i].Key] = icon;
                    added++;
                }
                // Launcher: the vanilla cannon's icon if its own could not be loaded.
                if (!lookup.ContainsKey(Launchers.PartName) && lookup.ContainsKey("cannon"))
                {
                    var cannonIcon = lookup["cannon"];
                    if (cannonIcon != null)
                    {
                        lookup[Launchers.PartName] = new Sprocket.GameIcons.Icon { identifier = Launchers.PartName, sprite = cannonIcon.sprite };
                        added++;
                    }
                }
                if (added > 0) Plugin.Verb($"Rack icons: added {added} to the game's icon table.");
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Rack icons could not be added: {e.Message}");
                return true;
            }
        }

        /// <summary>The icon for a rack part name, or null for any other part.</summary>
        internal static Sprite For(string partName)
        {
            if (failed || string.IsNullOrEmpty(partName)) return null;
            for (int i = 0; i < Icons.Length; i++)
            {
                if (!string.Equals(Icons[i].Key, partName, StringComparison.OrdinalIgnoreCase)) continue;
                try { sprites ??= Load(); }
                catch (Exception e) { failed = true; Plugin.Logger.LogWarning($"Rack icons could not be loaded: {e.Message}"); return null; }
                var s = sprites[i];
                return s != null && !s.WasCollected ? s : null;
            }
            return null;
        }

        private static Sprite[] Load()
        {
            var result = new Sprite[Icons.Length];
            for (int i = 0; i < Icons.Length; i++)
            {
                var bytes = ReadBytes(Icons[i].File);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.name = "AmmoOverhaul " + Icons[i].Key;
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes), false))
                {
                    Plugin.Logger.LogWarning($"Rack icon {Icons[i].File} could not be decoded.");
                    continue;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.hideFlags = HideFlags.HideAndDontSave;
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = Icons[i].Key;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                result[i] = sprite;
            }
            return result;
        }

        private static byte[] ReadBytes(string fileName)
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("AmmoOverhaul.Resources." + fileName)
                ?? throw new FileNotFoundException("Embedded resource missing: " + fileName);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
    }

    /// <summary>The part menu shows PartDisplayCard.Icon, set when the card is made: put the rack icon on it.</summary>
    [HarmonyPatch(typeof(Sprocket.PartImporting.PartDefinitionCardFactory), nameof(Sprocket.PartImporting.PartDefinitionCardFactory.CreateCard))]
    internal static class PartCardIconPatch
    {
        private static void Postfix(Sprocket.PartImporting.PartDefinition definition, Sprocket.PartImporting.PartDisplayCard __result)
        {
            try
            {
                if (__result == null || definition == null) return;
                var sprite = RackIcons.For(definition.name);
                if (sprite == null) return;
                __result.Icon = sprite;
                Plugin.Verb($"Rack icons: icon set on the '{definition.name}' part card.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Rack icon for part card failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Sprocket.GameIcons), nameof(Sprocket.GameIcons.Initiate))]
    internal static class GameIconsInitiatePatch
    {
        private static void Postfix() => RackIcons.Register();
    }

    /// <summary>Backup for an icon table built before the patch was in place: checks every 2 s until it exists.</summary>
    public class RackIconRegistrar : MonoBehaviour
    {
        public RackIconRegistrar(IntPtr ptr) : base(ptr) { }

        private float next;

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 2f;
            if (RackIcons.Register()) enabled = false;
        }
    }
}
