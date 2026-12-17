using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Icons for the ammo selection boxes: 100x100 transparent PNGs embedded in the DLL as
    /// Resources/ammoIcon{LABEL}.png. A type without an icon shows its name instead.
    /// </summary>
    internal static class AmmoIcons
    {
        internal const float Size = 100f;

        private static readonly Dictionary<string, Sprite> loaded = new(StringComparer.Ordinal);

        internal static Sprite For(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            if (loaded.TryGetValue(label, out var s))
            {
                if (s == null || !s.WasCollected) return s;
                loaded.Remove(label);
            }
            s = Load(label);
            loaded[label] = s; // null is cached too: no icon for this type
            return s;
        }

        private static Sprite Load(string label)
        {
            string file = $"ammoIcon{label}.png";
            try
            {
                var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AmmoOverhaul.Resources." + file);
                if (stream == null) return null;
                byte[] bytes;
                using (stream)
                using (var ms = new MemoryStream()) { stream.CopyTo(ms); bytes = ms.ToArray(); }

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.name = "AmmoOverhaul " + file;
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes), false))
                {
                    Plugin.Logger.LogWarning($"Ammo icon {file} could not be decoded.");
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.hideFlags = HideFlags.HideAndDontSave;
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = "ammoIcon" + label;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                Plugin.Verb($"Ammo icon for {label} loaded ({tex.width}x{tex.height}).");
                return sprite;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Ammo icon {file} could not be loaded: {e.Message}");
                return null;
            }
        }
    }
}
