using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Sprocket.Blueprints;
using Sprocket.Vehicles.Cannons;

namespace AmmoOverhaul
{
    /// <summary>
    /// Public entry points for the Module Overhaul's autoloader carousels: the linked gun's round, its ammo types and the
    /// carousel's loadout (per-type counts, saved on the cannon's blueprint). Safe with null or dead objects.
    /// </summary>
    public static class AutoloaderApi
    {
        /// <summary>Bumped when a method is added or changes meaning.</summary>
        public const int ApiVersion = 2;

        /// <summary>Ammo type labels, in index order (the index is the type everywhere in this API).</summary>
        public static string[] Labels() => (string[])AmmoKinds.Labels.Clone();

        /// <summary>Whether this ammo type is invented by the design's era (tech-dates.txt).</summary>
        public static bool Invented(int type) => type >= 0 && type < AmmoKinds.Count && AmmoKinds.Invented(type);

        /// <summary>The gun's round: calibre and case length (m), and the case shape (necked: body width, shoulder and
        /// neck lengths, all in calibres). False when the cannon has no shell slot yet.</summary>
        public static bool RoundOf(Cannon cannon, out float calibreM, out float caseM, out bool necked,
                                   out float bodyCalibres, out float shoulderCalibres, out float neckCalibres)
        {
            calibreM = caseM = 0f; necked = false; bodyCalibres = 1f; shoulderCalibres = neckCalibres = 0f;
            try
            {
                var slot = cannon?.ShellBlueprint;
                if (slot == null) return false;
                calibreM = slot.Diameter / 1000f;
                caseM = slot.PropellantLength / 1000f;
                necked = NeckedCase.IsNecked(slot);
                bodyCalibres = necked ? NeckedCase.Width : 1f;
                shoulderCalibres = Math.Max(0f, NeckedCase.ShoulderCalibres?.Value ?? 0.35f);
                neckCalibres = Math.Max(0f, NeckedCase.NeckCalibres?.Value ?? 0.5f);
                return calibreM > 0f;
            }
            catch { return false; }
        }

        /// <summary>Whether the gun fires bag charges (Ammo Overhaul's per-slot setting).</summary>
        public static bool BagCharge(Cannon cannon)
        {
            try { return RodData.Bag(cannon?.ShellBlueprint); } catch { return false; }
        }

        /// <summary>Length (m) of one type's projectile carried apart from its charge (as in a projectile rack).</summary>
        /// <summary>How deep this type's projectile sits in its case in a fixed (one-piece) round, metres.</summary>
        public static float InsetLength(Cannon cannon, int type)
        {
            try
            {
                var slot = cannon?.ShellBlueprint;
                if (slot == null) return 0f;
                return RackArt.InsetCal(Math.Clamp(type, 0, AmmoKinds.Count - 1), slot) * slot.Diameter / 1000f;
            }
            catch { return 0f; }
        }

        public static float ProjectileLength(Cannon cannon, int type)
        {
            try
            {
                var slot = cannon?.ShellBlueprint;
                if (slot == null) return 0f;
                return RackArt.ProjectileLengthM(Math.Clamp(type, 0, AmmoKinds.Count - 1), slot, RackKind.Projectile);
            }
            catch { return 0f; }
        }

        /// <summary>Mass (kg) of one complete round of a type (projectile and charge).</summary>
        public static float RoundMass(Cannon cannon, int type)
        {
            try
            {
                var slot = cannon?.ShellBlueprint;
                return slot == null ? 0f : RackMassPatch.PerPiece(RackKind.Vanilla, slot, Math.Clamp(type, 0, AmmoKinds.Count - 1));
            }
            catch { return 0f; }
        }

        /// <summary>The carousel loadout saved on the cannon: wanted rounds per type (index = type). Never null.</summary>
        public static int[] GetLoadout(Cannon cannon)
        {
            var counts = new int[AmmoKinds.Count];
            try
            {
                var bp = cannon?.Blueprint;
                if (bp != null && AutoloaderLoadout.Saved.TryGetValue(bp.Pointer, out var saved))
                    Array.Copy(saved, counts, Math.Min(saved.Length, counts.Length));
            }
            catch { }
            return counts;
        }

        /// <summary>Saves the carousel loadout on the cannon's blueprint (marked modified, so it is saved with the vehicle).</summary>
        /// <summary>
        /// One piece of a round as Ammo Overhaul draws it in racks: the projectile of an ammo type, or the charge (case). The
        /// returned object runs along its local +z from its base (0) to its nose or mouth (length, metres); null if there is
        /// no model.
        /// </summary>
        public static UnityEngine.GameObject SpawnPiece(Cannon cannon, int type, bool charge, UnityEngine.Transform parent, int layer, out float length)
        {
            length = 0f;
            try
            {
                var slot = cannon?.ShellBlueprint;
                if (slot == null) return null;
                float dia = slot.Diameter / 1000f;
                string key;
                if (charge)
                {
                    key = Prerender.RackKeys.Casing(Prerender.RackKeys.Rack.Charge, NeckedCase.IsNecked(slot), RodData.Bag(slot),
                        Prerender.RackKeys.CaseCalibres(slot.PropellantLength, slot.Diameter));
                    length = slot.PropellantLength / 1000f;
                }
                else
                {
                    key = RackArt.ProjectileKey(type, RackKind.Projectile, slot);
                    length = RackArt.ProjectileLengthM(type, slot, RackKind.Projectile);
                }
                var art = MissileArt.Get(key);
                if (art == null || length <= 0f) return null;
                var holder = new UnityEngine.GameObject(charge ? "charge" : "projectile");
                LoaderDamage.Register(holder, length, charge ? dia * 1.04f : dia);
                holder.layer = layer;
                if (parent != null) holder.transform.SetParent(parent, false);
                var go = MissileArt.Spawn(art, holder.transform, "art", layer);
                float axial = length / Math.Max(0.1f, art.MaxZ - art.MinZ);
                go.transform.localScale = new UnityEngine.Vector3(dia, dia, axial);
                go.transform.localPosition = new UnityEngine.Vector3(0f, 0f, -art.MinZ * axial);
                return holder;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autoloader round art failed: {e.Message}"); return null; }
        }

        /// <summary>Battle: makes a mechanical loader this gun's feed (null removes it).</summary>
        public static void Attach(Cannon cannon, AutoloaderFeed feed) => AutoloaderFeeds.Set(cannon, feed);

        /// <summary>A Launcher (rockets, missiles): autoloader devices never link to one.</summary>
        public static bool IsLauncher(Cannon cannon) { try { return cannon != null && Launchers.Is(cannon); } catch { return false; } }

        /// <summary>Whether an autoloader device may link to this gun: a cannon, not a Launcher and not an autocannon (it has its magazine).</summary>
        public static bool TakesAutoloader(Cannon cannon)
        {
            try { return cannon != null && !Launchers.Is(cannon) && !Autocannons.Is(cannon); } catch { return false; }
        }

        /// <summary>The gun's name and calibre, for a device's cannon list.</summary>
        public static string Describe(Cannon cannon)
        {
            try { var bp = cannon.Blueprint; return $"{LauncherData.SafeName(bp)} ({bp.Caliber:0} mm)"; } catch { return "Cannon"; }
        }

        /// <summary>The design connects its autoloader to this gun by hand (saved with the cannon).</summary>
        public static bool Connected(Cannon cannon)
        {
            try { var bp = cannon?.Blueprint; return bp != null && AutoloaderLoadout.Pinned.Contains(bp.Pointer); } catch { return false; }
        }

        public static void SetConnected(Cannon cannon, bool on)
        {
            try
            {
                var bp = cannon?.Blueprint;
                if (bp == null || on == AutoloaderLoadout.Pinned.Contains(bp.Pointer)) return;
                if (on) AutoloaderLoadout.Pinned.Add(bp.Pointer); else AutoloaderLoadout.Pinned.Remove(bp.Pointer);
                try { bp.MarkModified(); } catch { }
            }
            catch { }
        }

        public static void SetLoadout(Cannon cannon, int[] counts)
        {
            try
            {
                var bp = cannon?.Blueprint;
                if (bp == null || counts == null) return;
                var c = new int[AmmoKinds.Count];
                for (int i = 0; i < c.Length && i < counts.Length; i++) c[i] = Math.Max(0, counts[i]);
                AutoloaderLoadout.Saved[bp.Pointer] = c;
                try { bp.MarkModified(); } catch { }
            }
            catch { }
        }
    }

    /// <summary>Carousel loadouts per cannon blueprint, saved as "AP=12;HE=8" under its own key.</summary>
    internal static class AutoloaderLoadout
    {
        internal const string SaveKey = "ammoOverhaulCarousel";
        internal static readonly Dictionary<IntPtr, int[]> Saved = new();
        internal const string PinKey = "ammoOverhaulAutoloaderConnected";
        /// <summary>Cannon blueprints an autoloader is connected to by hand.</summary>
        internal static readonly HashSet<IntPtr> Pinned = new();

        internal static string Serialize(int[] c)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < c.Length && i < AmmoKinds.Count; i++)
                if (c[i] > 0) { if (sb.Length > 0) sb.Append(';'); sb.Append(AmmoKinds.Labels[i]).Append('=').Append(c[i]); }
            return sb.ToString();
        }

        internal static int[] Parse(string text)
        {
            var c = new int[AmmoKinds.Count];
            if (string.IsNullOrEmpty(text)) return c;
            foreach (var part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                int k = Array.IndexOf(AmmoKinds.Labels, part.Substring(0, eq).Trim());
                if (k >= 0 && int.TryParse(part.Substring(eq + 1), out int n)) c[k] = Math.Max(0, n);
            }
            return c;
        }
    }

    [HarmonyPatch(typeof(CannonBlueprint), nameof(CannonBlueprint.Save))]
    internal static class CarouselLoadoutSavePatch
    {
        private static void Postfix(CannonBlueprint __instance, IBlueprintSerializer info)
        {
            try
            {
                if (AutoloaderLoadout.Pinned.Contains(__instance.Pointer)) info.AddValue(AutoloaderLoadout.PinKey, "1");
                if (!AutoloaderLoadout.Saved.TryGetValue(__instance.Pointer, out var c)) return;
                string text = AutoloaderLoadout.Serialize(c);
                if (text.Length > 0) info.AddValue(AutoloaderLoadout.SaveKey, text);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Saving carousel loadout failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(CannonBlueprint), nameof(CannonBlueprint.Load))]
    internal static class CarouselLoadoutLoadPatch
    {
        private static void Postfix(CannonBlueprint __instance, IBlueprintDeserializer info)
        {
            try
            {
                if (LauncherData.ReadOptionalString(info, AutoloaderLoadout.PinKey) == "1") AutoloaderLoadout.Pinned.Add(__instance.Pointer); else AutoloaderLoadout.Pinned.Remove(__instance.Pointer);
                string text = LauncherData.ReadOptionalString(info, AutoloaderLoadout.SaveKey);
                if (text != null) AutoloaderLoadout.Saved[__instance.Pointer] = AutoloaderLoadout.Parse(text);
                else AutoloaderLoadout.Saved.Remove(__instance.Pointer);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Loading carousel loadout failed: {e.Message}"); }
        }
    }
}
