using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles.PlateStructures;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// A plate structure's bare metal follows its armour material (aluminium a light grey, ...). The plate shader
    /// (Shader Graphs/VehicleLit) draws paint over a metal layer, the _BaseColour texture (the game has one set, RHAMetal,
    /// for every material; the edge faces use MetalPlateEdge). Each plate gets a recoloured copy of that texture through
    /// a property block per submesh, so the vehicle's shared materials and every other plate stay as they are. The game
    /// swaps in painted material instances and clears property blocks after a vehicle spawns, so the copy goes back
    /// when the game applies its materials (VehicleMaterial.ApplyToRenderer), with a check every 2 s for 10 s after
    /// each change as a fallback; after that a plate is left alone.
    /// </summary>
    internal static class MaterialLook
    {
        /// <summary>How a material recolours the metal: lerp towards its own grey by Desaturate, then x Scale + Lift (sRGB).</summary>
        private struct Look { public float Desaturate, Scale, Lift; public Color Hue; }

        private static readonly Dictionary<string, Look> looks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ammoOverhaul.aluminium"] = new Look { Desaturate = 0.7f, Scale = 1.25f, Lift = 0.22f, Hue = new Color(1f, 1f, 1.02f) },
            ["ammoOverhaul.aluminium7039"] = new Look { Desaturate = 0.7f, Scale = 1.2f, Lift = 0.19f, Hue = new Color(1f, 1f, 1.03f) },
            ["ammoOverhaul.titanium"] = new Look { Desaturate = 0.5f, Scale = 1.1f, Lift = 0.06f, Hue = new Color(1.03f, 1.01f, 0.97f) },
            ["ammoOverhaul.du"] = new Look { Desaturate = 0.4f, Scale = 0.7f, Lift = 0f, Hue = new Color(1f, 1f, 0.95f) },
        };

        private static readonly List<(PlateStructure Plate, float Due)> queue = new();
        /// <summary>Plates with a look, watched for a while after each change (the game resets them once after spawning).</summary>
        private static readonly List<(PlateStructure Plate, string Id, float Until)> watched = new();
        /// <summary>Renderer instance id -> its plate and look, so the game's material apply can put the copy straight back.</summary>
        private static readonly Dictionary<int, (PlateStructure Plate, string Id)> byRenderer = new();
        private static readonly Dictionary<(int, string), Texture2D> copies = new();
        private const float WatchSeconds = 10f;
        private static float nextCheck;
        private static bool dumped, loggedReset;

        // Plates are built when a vehicle spawns (in battle too): each is looked at once, a moment later.
        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.Build))]
        internal static class BuildPatch
        {
            private static void Postfix(PlateStructure __instance)
            {
                if (__instance != null) queue.Add((__instance, Time.unscaledTime + 0.5f));
            }
        }

        // The game puts its (painted) materials on a renderer here: a plate with a look gets its copy back at once.
        [HarmonyPatch]
        internal static class ApplyPatch
        {
            private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                foreach (var m in typeof(Sprocket.Vehicles.AssetManagement.VehicleMaterial).GetMethods())
                    if (m.Name == nameof(Sprocket.Vehicles.AssetManagement.VehicleMaterial.ApplyToRenderer)) yield return m;
            }

            private static void Postfix(Renderer renderer)
            {
                if (renderer == null || byRenderer.Count == 0) return;
                try
                {
                    if (!byRenderer.TryGetValue(renderer.GetInstanceID(), out var e)) return;
                    if (e.Plate == null) { byRenderer.Remove(renderer.GetInstanceID()); return; }
                    if (Apply(e.Plate, e.Id, false) > 0) Watch(e.Plate, e.Id);
                }
                catch (Exception ex) { Plugin.Verb($"Material look on apply failed: {ex.Message}"); }
            }
        }

        private static void Watch(PlateStructure plate, string id)
        {
            float until = Time.unscaledTime + WatchSeconds;
            for (int i = 0; i < watched.Count; i++)
                if (watched[i].Plate == plate) { watched[i] = (plate, id, until); return; }
            watched.Add((plate, id, until));
        }

        internal static void Tick()
        {
            float now = Time.unscaledTime;
            if (watched.Count > 0 && now >= nextCheck)
            {
                nextCheck = now + 2f;
                for (int i = watched.Count - 1; i >= 0; i--)
                {
                    var (plate, id, until) = watched[i];
                    if (plate == null || now > until) { watched.RemoveAt(i); continue; }
                    try { if (Apply(plate, id, false) > 0) watched[i] = (plate, id, now + WatchSeconds); }
                    catch (Exception e) { Plugin.Verb($"Material look check failed: {e.Message}"); watched.RemoveAt(i); }
                }
            }
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                var (plate, due) = queue[i];
                if (now < due) continue;
                queue.RemoveAt(i);
                if (plate == null) continue;
                try
                {
                    var def = ArmourCatalog.Shown(ArmourMaterials.Of(plate) as ArmourDef);
                    if (def == null || !looks.ContainsKey(def.Id)) continue;
                    foreach (var vr in new[] { plate.highDetailRenderer, plate.lowDetailRenderer })
                    {
                        var r = vr?.Renderer;
                        if (r != null) byRenderer[r.GetInstanceID()] = (plate, def.Id);
                    }
                    Apply(plate, def.Id, true);
                    Watch(plate, def.Id);
                }
                catch (Exception e) { Plugin.Verb($"Material look failed: {e.Message}"); }
            }
        }

        /// <summary>Puts the plate's metal copies on every layer that lacks them; returns how many it had to set.</summary>
        private static int Apply(PlateStructure plate, string id, bool first)
        {
            int total = 0;
            foreach (var vr in new[] { plate.highDetailRenderer, plate.lowDetailRenderer })
            {
                var r = vr?.Renderer;
                if (r == null) continue;
                var mats = r.sharedMaterials;
                int set = 0;
                for (int m = 0; m < mats.Length; m++)
                {
                    var mat = mats[m];
                    if (mat == null || !mat.HasProperty("_BaseColour")) continue;
                    var block = new MaterialPropertyBlock();
                    r.GetPropertyBlock(block, m);
                    var current = block.HasTexture("_BaseColour") ? block.GetTexture("_BaseColour") : null;
                    if (current != null && current.name.StartsWith("AO_", StringComparison.Ordinal)) continue; // still ours
                    var source = mat.GetTexture("_BaseColour")?.TryCast<Texture2D>(); // an Il2Cpp object: a C# cast gives null
                    var copy = Copy(source, id);
                    if (copy == null)
                    {
                        if (first) Plugin.Verb($"Material look: no copy for layer {m} '{mat.name}' of '{plate.name}' (texture {(source != null ? source.name : "none")}).");
                        continue;
                    }
                    block.SetTexture("_BaseColour", copy);
                    r.SetPropertyBlock(block, m);
                    set++;
                }
                total += set;
                if (set > 0 && (first || !loggedReset))
                {
                    if (!first) loggedReset = true;
                    Plugin.Verb($"Material look: {id} metal on '{plate.name}' {r.name} ({set} of {mats.Length} layers){(first ? "" : ", put back after the game reset it (logged once)")}.");
                }
                if (set > 0 && !dumped) { dumped = true; Dump(r); }
            }
            return total;
        }

        /// <summary>The material's recoloured copy of a metal texture, made once per texture (GPU copy, read back, recoloured).</summary>
        private static Texture2D Copy(Texture2D source, string id)
        {
            if (source == null || !looks.TryGetValue(id, out var look)) return null;
            var key = (source.GetInstanceID(), id);
            if (copies.TryGetValue(key, out var have)) return have;
            copies[key] = null; // one try per texture
            RenderTexture rt = null, was = RenderTexture.active;
            try
            {
                int w = source.width, h = source.height;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = $"AO_{id}_{source.name}", wrapMode = source.wrapMode, filterMode = source.filterMode, anisoLevel = source.anisoLevel };
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var px = tex.GetPixels32();
                int n = px.Length;
                for (int i = 0; i < n; i++)
                {
                    var c = px[i];
                    float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f;
                    float grey = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                    r = (r + (grey - r) * look.Desaturate) * look.Scale * look.Hue.r + look.Lift;
                    g = (g + (grey - g) * look.Desaturate) * look.Scale * look.Hue.g + look.Lift;
                    b = (b + (grey - b) * look.Desaturate) * look.Scale * look.Hue.b + look.Lift;
                    px[i] = new Color32((byte)(Mathf.Clamp01(r) * 255f + 0.5f), (byte)(Mathf.Clamp01(g) * 255f + 0.5f), (byte)(Mathf.Clamp01(b) * 255f + 0.5f), c.a);
                }
                tex.SetPixels32(px);
                tex.Apply(true, true);
                tex.hideFlags = HideFlags.DontSave;
                copies[key] = tex;
                Plugin.Verb($"Material look: {id} copy of '{source.name}' ({w}x{h}).");
                return tex;
            }
            catch (Exception e) { Plugin.Verb($"Material look: copying '{source.name}' failed: {e.Message}"); return null; }
            finally
            {
                RenderTexture.active = was;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void Dump(Renderer r)
        {
            var sb = new System.Text.StringBuilder($"Material look layers on '{r.name}':");
            var mats = r.sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                if (mats[m] == null) continue;
                var block = new MaterialPropertyBlock();
                r.GetPropertyBlock(block, m);
                var bt = block.HasTexture("_BaseColour") ? block.GetTexture("_BaseColour") : null;
                sb.Append($" [{m}: '{mats[m].name}' metal '{mats[m].GetTexture("_BaseColour")?.name}' -> '{bt?.name}']");
            }
            Plugin.Logger.LogInfo(sb.ToString());
        }
    }
}
