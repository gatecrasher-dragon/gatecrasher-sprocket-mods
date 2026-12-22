using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles.PlateStructures;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// A plate structure's bare metal follows its armour material: its colour, and its roughness and metallic (every material
    /// but RHA has a look). The plate shader (Shader Graphs/VehicleLit) draws paint over a metal layer: the _BaseColour texture,
    /// with _ARM packing its occlusion, roughness and metallic (the game has one set, RHAMetal,
    /// for every material; the edge faces use MetalPlateEdge). A structure can also keep the vehicle's paint off (its DPM map
    /// without the paint mask, see StructurePaint). Cast armour and the anti-radiation lining also get their own normal map
    /// (Relief, from SurfaceRelief), which shows through paint, and the lining rougher paint. Each plate gets its copies through a property block per submesh, so the vehicle's shared materials and every other plate stay as they are. The game
    /// swaps in painted material instances and clears property blocks after a vehicle spawns, so the copy goes back
    /// when the game applies its materials (VehicleMaterial.ApplyToRenderer), with a check every 2 s for 10 s after
    /// each change as a fallback; after that a plate is left alone.
    /// </summary>
    internal static class MaterialLook
    {
        /// <summary>
        /// How a material changes the bare metal. Colour: lerp towards its own grey by Desaturate, then x Scale x Hue + Lift
        /// (sRGB). Shine: roughness x Rough, metallic set to Metal (-1 keeps the game's).
        /// </summary>
        private struct Look
        {
            public float Desaturate, Scale, Lift, Rough, Metal;
            public Color Hue;
            /// <summary>Surface relief that shows through paint (its own normal map), or null for the game's.</summary>
            public SurfaceRelief.Kind? Relief;
            /// <summary>The paint's roughness on this material (-1 keeps the game's).</summary>
            public float PaintRough;
            public bool Shine => Rough != 1f || Metal >= 0f;
        }

        private static Look L(float desaturate, float scale, float lift, Color hue, float rough = 1f, float metal = -1f,
                              SurfaceRelief.Kind? relief = null, float paintRough = -1f) =>
            new Look { Desaturate = desaturate, Scale = scale, Lift = lift, Hue = hue, Rough = rough, Metal = metal, Relief = relief, PaintRough = paintRough };

        /// <summary>Every material but RHA, which keeps the game's own metal as the reference.</summary>
        private static readonly Dictionary<string, Look> looks = new(StringComparer.OrdinalIgnoreCase)
        {
            // Steels: shades of the game's metal.
            [ArmourCatalog.StructuralId] = L(0.3f, 0.95f, 0.03f, new Color(0.97f, 1f, 1.05f), rough: 1.1f),            // mill scale, cool grey
            ["ammoOverhaul.castSteel"] = L(0f, 1f, 0f, Color.white,
                                                   relief: SurfaceRelief.Kind.Cast),   // RHA's own grey and finish: only the cast skin (relief) differs
            ["ammoOverhaul.hha"] = L(0.4f, 0.8f, 0f, new Color(0.95f, 0.99f, 1.06f), rough: 0.9f),                    // dark blue-grey, hard finish
            // Light metals.
            ["ammoOverhaul.aluminium"] = L(0.7f, 1.25f, 0.22f, new Color(1f, 1f, 1.02f), rough: 0.7f, metal: 1f),
            ["ammoOverhaul.aluminium7039"] = L(0.7f, 1.2f, 0.19f, new Color(1f, 1f, 1.03f), rough: 0.75f, metal: 1f),
            ["ammoOverhaul.titanium"] = L(0.5f, 1.1f, 0.06f, new Color(1.03f, 1.01f, 0.97f), rough: 0.85f, metal: 1f),
            ["ammoOverhaul.du"] = L(0.4f, 0.7f, 0f, new Color(1f, 1f, 0.95f), rough: 1.15f),                        // dark, dull oxide
            // Non-metals: the metal's grain kept as surface variation, recoloured, metallic off.
            ["ammoOverhaul.textolite"] = L(1f, 0.55f, 0.05f, new Color(1.35f, 0.88f, 0.55f), rough: 0.8f, metal: 0f), // brown phenolic laminate
            ["ammoOverhaul.ultraPorcelain"] = L(1f, 0.45f, 0.55f, new Color(1f, 1f, 0.97f), rough: 0.6f, metal: 0f),  // off-white ceramic
            ["ammoOverhaul.quartz"] = L(1f, 0.4f, 0.5f, new Color(0.97f, 1f, 1.04f), rough: 0.45f, metal: 0f),        // milky pale grey, glassy
            ["ammoOverhaul.rubber"] = L(1f, 0.25f, 0.02f, new Color(1f, 1f, 1f), rough: 1.6f, metal: 0f),             // near black, matte
            ["ammoOverhaul.aramid"] = L(1f, 0.55f, 0.28f, new Color(1.45f, 1.2f, 0.45f), rough: 1.25f, metal: 0f),      // golden yellow woven aramid
            ["ammoOverhaul.leadPlastic"] = L(1f, 0.2f, 0f, new Color(0.95f, 1f, 0.97f), rough: 0.9f, metal: 0f,
                                                     relief: SurfaceRelief.Kind.Grit),   // darker than RHA: lead-filled polymer; lumpy under paint, the paint's own sheen kept (rough paint reads lighter)
        };


        private static readonly List<(PlateStructure Plate, float Due)> queue = new();
        /// <summary>Plates with copies, watched for a while after each change (the game resets them once after spawning).</summary>
        private static readonly List<(PlateStructure Plate, float Until)> watched = new();
        /// <summary>Renderer instance id -> its plate, so the game's material apply can put the copies straight back.</summary>
        private static readonly Dictionary<int, PlateStructure> byRenderer = new();
        private static readonly Dictionary<(int, string), Texture2D> copies = new();   // (source texture, material or "bare")
        private const float WatchSeconds = 10f;
        private static float nextCheck;
        private static bool dumped, loggedReset;

        /// <summary>The metal layer's colour; its packed occlusion / roughness / metallic (R, G, B); and the DPM map
        /// (G wear order, B paint mask), whose blue decides where the vehicle's paint shows.</summary>
        private static readonly string[] Props = { "_BaseColour", "_ARM", "_DPM", "_NormalMap" };

        // Plates are built when a vehicle spawns (in battle too): each is looked at once, a moment later.
        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.Build))]
        internal static class BuildPatch
        {
            private static void Postfix(PlateStructure __instance)
            {
                if (__instance != null) queue.Add((__instance, Time.unscaledTime + 0.5f));
            }
        }

        /// <summary>Look at this plate again now (its paint setting changed).</summary>
        internal static void Refresh(PlateStructure plate)
        {
            if (plate != null) queue.Add((plate, 0f));
        }

        // The game puts its (painted) materials on a renderer here: a plate with copies gets them back at once.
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
                    if (!byRenderer.TryGetValue(renderer.GetInstanceID(), out var plate)) return;
                    if (plate == null) { byRenderer.Remove(renderer.GetInstanceID()); return; }
                    if (Apply(plate, false) > 0) Watch(plate);
                }
                catch (Exception ex) { Plugin.Verb($"Material look on apply failed: {ex.Message}"); }
            }
        }

        private static void Watch(PlateStructure plate)
        {
            float until = Time.unscaledTime + WatchSeconds;
            for (int i = 0; i < watched.Count; i++)
                if (watched[i].Plate == plate) { watched[i] = (plate, until); return; }
            watched.Add((plate, until));
        }

        internal static void Tick()
        {
            float now = Time.unscaledTime;
            if (Relief.Tick())
                foreach (var p in new List<PlateStructure>(byRenderer.Values)) if (p != null) queue.Add((p, 0f));
            if (watched.Count > 0 && now >= nextCheck)
            {
                nextCheck = now + 2f;
                for (int i = watched.Count - 1; i >= 0; i--)
                {
                    var (plate, until) = watched[i];
                    if (plate == null || now > until) { watched.RemoveAt(i); continue; }
                    try { if (Apply(plate, false) > 0) watched[i] = (plate, now + WatchSeconds); }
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
                    bool wanted = Wants(plate, out _, out _);
                    foreach (var vr in new[] { plate.highDetailRenderer, plate.lowDetailRenderer })
                    {
                        var r = vr?.Renderer;
                        if (r == null) continue;
                        if (wanted) byRenderer[r.GetInstanceID()] = plate; else byRenderer.Remove(r.GetInstanceID());
                    }
                    Apply(plate, true);
                    if (wanted) Watch(plate);
                    else for (int w = watched.Count - 1; w >= 0; w--) if (watched[w].Plate == plate) watched.RemoveAt(w);
                }
                catch (Exception e) { Plugin.Verb($"Material look failed: {e.Message}"); }
            }
        }

        /// <summary>What the plate needs: its material's look (if it has one) and whether the vehicle's paint is kept off it.
        /// False when it needs neither (the game's own textures).</summary>
        private static bool Wants(PlateStructure plate, out string id, out bool bare)
        {
            var def = ArmourCatalog.Shown(ArmourMaterials.Of(plate) as ArmourDef);
            id = def != null && looks.ContainsKey(def.Id) ? def.Id : null;
            bare = StructurePaint.IsBare(plate);
            return id != null || bare;
        }

        /// <summary>
        /// Sets every layer's textures to what the plate needs: the material's copies of the colour and ARM, a paint-free copy
        /// of the DPM map, or the material's own texture where it needs none (a property block cannot drop one property; the
        /// material's own texture draws the same as having none). Returns how many layers it had to change.
        /// </summary>
        private static int Apply(PlateStructure plate, bool first)
        {
            Wants(plate, out var id, out bool bare);
            Look look = default;
            bool hasLook = id != null && looks.TryGetValue(id, out look);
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
                    bool changed = false;
                    foreach (var prop in Props)
                    {
                        if (!mat.HasProperty(prop)) continue;
                        var own = mat.GetTexture(prop);
                        var current = block.HasTexture(prop) ? block.GetTexture(prop) : null;
                        Texture want;
                        if (prop == "_DPM") want = bare ? Copy(own?.TryCast<Texture2D>(), "bare", prop, default) ?? Unpainted() : own;
                        else if (prop == "_NormalMap") want = hasLook && look.Relief != null ? Relief.Get(look.Relief.Value, r) ?? own : own;
                        else if (hasLook && (prop == "_BaseColour" || look.Shine)) want = Copy(own?.TryCast<Texture2D>(), id, prop, look) ?? own;
                        else want = own;
                        if (want == null) continue;
                        if (current != null ? current.name == want.name : want == own) continue;   // already right
                        if (current == null && want == own) continue;
                        block.SetTexture(prop, want);
                        changed = true;
                    }
                    if (mat.HasProperty("_PaintRoughness"))
                    {
                        float game = mat.GetFloat("_PaintRoughness"), want = hasLook && look.PaintRough >= 0f ? look.PaintRough : game;
                        float now = block.HasFloat("_PaintRoughness") ? block.GetFloat("_PaintRoughness") : game;
                        if (Mathf.Abs(now - want) > 1e-4f) { block.SetFloat("_PaintRoughness", want); changed = true; }
                    }
                    if (changed) { r.SetPropertyBlock(block, m); set++; }
                }
                total += set;
                if (set > 0 && (first || !loggedReset))
                {
                    if (!first) loggedReset = true;
                    Plugin.Verb($"Material look: '{plate.name}' {r.name}: {(id ?? "game metal")}{(bare ? ", no vehicle paint" : "")} ({set} of {mats.Length} layers){(first ? "" : ", put back after the game reset it (logged once)")}.");
                }
                if (set > 0 && !dumped && (id != null || bare)) { dumped = true; Dump(r); }
            }
            return total;
        }

        private static Texture2D unpainted;

        /// <summary>A DPM for a layer that has none: no paint anywhere.</summary>
        private static Texture2D Unpainted()
        {
            if (unpainted != null) return unpainted;
            unpainted = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = "AO_bare_DPM_none", hideFlags = HideFlags.DontSave };
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = new Color32(0, 0, 0, 255);
            unpainted.SetPixels32(px);
            unpainted.Apply(false, true);
            return unpainted;
        }

        /// <summary>
        /// A copy of one of the plate's textures, made once per texture and use (GPU copy, read back, changed). The colour is
        /// recoloured in sRGB; ARM and DPM are data, copied linear: ARM gets roughness (G) scaled and metallic (B) set, DPM
        /// ("bare") loses its paint mask (B).
        /// </summary>
        private static Texture2D Copy(Texture2D source, string id, string prop, Look look)
        {
            if (source == null) return null;
            var key = (source.GetInstanceID(), id);
            if (copies.TryGetValue(key, out var have)) return have;
            copies[key] = null; // one try per texture
            bool data = prop != "_BaseColour";
            RenderTexture rt = null, was = RenderTexture.active;
            try
            {
                int w = source.width, h = source.height;
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, data ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, data) { name = $"AO_{id}_{prop}_{source.name}", wrapMode = source.wrapMode, filterMode = source.filterMode, anisoLevel = source.anisoLevel };
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var px = tex.GetPixels32();
                int n = px.Length;
                double sr = 0, sg = 0, sb = 0;
                for (int i = 0; i < n; i++)
                {
                    var c = px[i];
                    float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f;
                    sr += r; sg += g; sb += b;
                    if (prop == "_DPM") b = 0f;
                    else if (data)
                    {
                        g *= look.Rough;
                        if (look.Metal >= 0f) b = look.Metal;
                    }
                    else
                    {
                        float grey = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                        r = (r + (grey - r) * look.Desaturate) * look.Scale * look.Hue.r + look.Lift;
                        g = (g + (grey - g) * look.Desaturate) * look.Scale * look.Hue.g + look.Lift;
                        b = (b + (grey - b) * look.Desaturate) * look.Scale * look.Hue.b + look.Lift;
                    }
                    px[i] = new Color32((byte)(Mathf.Clamp01(r) * 255f + 0.5f), (byte)(Mathf.Clamp01(g) * 255f + 0.5f), (byte)(Mathf.Clamp01(b) * 255f + 0.5f), c.a);
                }
                tex.SetPixels32(px);
                tex.Apply(true, true);
                tex.hideFlags = HideFlags.DontSave;
                copies[key] = tex;
                Plugin.Verb($"Material look: {id} copy of {prop} '{source.name}' ({w}x{h}); the game's averages R {sr / n:0.00} G {sg / n:0.00} B {sb / n:0.00}.");
                return tex;
            }
            catch (Exception e) { Plugin.Verb($"Material look: copying {prop} '{source.name}' failed: {e.Message}"); return null; }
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
