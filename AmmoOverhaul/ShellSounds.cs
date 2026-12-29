using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.SettingConfiguration;
using Sprocket.UI;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Banks of impact and explosion sounds in sizes, embedded in the DLL as 8-bit mu-law mono files named
    /// Resources\sfx_&lt;bank&gt;_&lt;n&gt;.ulw (header "ULW1", rate, sample count, samples). Each play picks one at
    /// random. Penetrations, ricochets and terrain impacts are sized by the gun's bore; explosions by the
    /// filler; ammo racks always go up with the largest. Module hits are for the penetration replay only. In battle a filled bank replaces the game's own
    /// sound for its event; the penetration replay plays them quietly and slightly slowed.
    /// </summary>
    internal static class ShellSounds
    {
        internal enum Bank
        {
            PenSmall, PenMedium, PenLarge,
            RicochetSmall, RicochetMedium, RicochetLarge,
            NonPenetration, ModuleHit,
            ImpactTiny, ImpactSmall, ImpactMedium, ImpactLarge,
            ExplosionSmall, ExplosionMediumSmall, ExplosionMedium, ExplosionMediumLarge, ExplosionLarge, ExplosionExtraLarge,
        }

        private static readonly string[] Prefix =
        {
            "pen-s", "pen-m", "pen-l",
            "ricochet-s", "ricochet-m", "ricochet-l",
            "nonpen", "module",
            "impact-t", "impact-s", "impact-m", "impact-l",
            "explosion-s", "explosion-ms", "explosion-m", "explosion-ml", "explosion-l", "explosion-xl",
        };

        /// <summary>Distance (m) out to which each bank plays at full volume: bigger sounds carry further.</summary>
        private static readonly float[] Reach =
        {
            15f, 20f, 25f,
            15f, 20f, 25f,
            15f, 8f,
            10f, 15f, 20f, 25f,
            15f, 20f, 25f, 35f, 50f, 80f,
        };

        /// <summary>Banks of one kind in size order (an empty size falls back to the nearest filled one).</summary>
        private static readonly Bank[][] Groups =
        {
            new[] { Bank.PenSmall, Bank.PenMedium, Bank.PenLarge },
            new[] { Bank.RicochetSmall, Bank.RicochetMedium, Bank.RicochetLarge },
            new[] { Bank.NonPenetration },
            new[] { Bank.ModuleHit },
            new[] { Bank.ImpactTiny, Bank.ImpactSmall, Bank.ImpactMedium, Bank.ImpactLarge },
            new[] { Bank.ExplosionSmall, Bank.ExplosionMediumSmall, Bank.ExplosionMedium, Bank.ExplosionMediumLarge, Bank.ExplosionLarge, Bank.ExplosionExtraLarge },
        };

        /// <summary>Battle events whose game sound a group replaces.</summary>
        private static readonly (int Group, ShellEvent[] Events)[] Replaces =
        {
            (0, new[] { ShellEvent.Penetration }),
            (1, new[] { ShellEvent.Ricochet, ShellEvent.EdgeGlance }),
            (2, new[] { ShellEvent.NonPenetration }),
            (4, new[] { ShellEvent.EnvironmentImpact }),
            (5, new[] { ShellEvent.Explosion }),
        };

        private static List<string>[] files;
        private static List<AudioClip>[] clips;
        private static readonly System.Random rng = new System.Random();

        internal const float ReplayVolume = 0.3f, ReplayPitch = 0.85f;

        /// <summary>Options > Audio "Use new sounds": these banks in battle and the replay (off: the game's own sounds). Missile sounds are not affected.</summary>
        internal static ConfigEntry<bool> UseNew;

        internal static bool On => UseNew == null || UseNew.Value;

        internal static void Install(ConfigFile config)
        {
            UseNew = config.Bind("Audio", "Use new sounds", true,
                "Impact, ricochet and explosion sounds from this mod instead of the game's (missile sounds are always the mod's). Also in Options > Audio.");
            Find();
            ApplySuppression();
            ShellEffects.EventRaised += OnEvent;
            var counts = new List<string>();
            for (int b = 0; b < Prefix.Length; b++) counts.Add($"{Prefix[b]} {files[b].Count}");
            Plugin.Verb($"Sound banks: {string.Join(", ", counts)}.");
        }

        /// <summary>The game's own sound is muted for each event whose group has sounds, while the new sounds are on.</summary>
        internal static void ApplySuppression()
        {
            Find();
            foreach (var (group, events) in Replaces)
            {
                bool any = false;
                foreach (var b in Groups[group]) any |= files[(int)b].Count > 0;
                if (!any) continue;
                foreach (var evt in events) ShellEffects.SuppressVanilla(null, evt, On ? VanillaEffectParts.Sound : VanillaEffectParts.None);
            }
        }

        // ------------------------------------------------------------------ sizes

        private static int Of3(float boreMm) => boreMm < 60f ? 0 : boreMm < 95f ? 1 : 2;

        internal static Bank Penetration(float boreMm) => Bank.PenSmall + Of3(boreMm);

        /// <summary>Plates thinner than this share of the bore (line of sight) take a penetration sound one size smaller.</summary>
        internal const float ThinPlateShare = 0.5f;

        /// <summary>A penetration of a plate plateMm thick (line of sight) by a gun of this bore (APDS / APFSDS: the gun's calibre, not the rod's).</summary>
        internal static Bank Penetration(float boreMm, float plateMm)
        {
            var bank = Penetration(boreMm);
            return plateMm > 0f && plateMm < boreMm * ThinPlateShare && bank > Bank.PenSmall ? bank - 1 : bank;
        }
        internal static Bank Ricochet(float boreMm) => Bank.RicochetSmall + Of3(boreMm);
        internal static Bank Impact(float boreMm) => boreMm < 30f ? Bank.ImpactTiny : Bank.ImpactSmall + Of3(boreMm);

        internal static Bank Explosion(float fillerKg) =>
            fillerKg < 0.1f ? Bank.ExplosionSmall
            : fillerKg < 0.35f ? Bank.ExplosionMediumSmall
            : fillerKg < 1f ? Bank.ExplosionMedium
            : fillerKg < 2.5f ? Bank.ExplosionMediumLarge
            : fillerKg < 6f ? Bank.ExplosionLarge
            : Bank.ExplosionExtraLarge;

        /// <summary>Filler (kg) of an explosive shell: the warhead's own rule for its mass and calibre (mass estimated from the calibre if unknown).</summary>
        internal static float FillerKg(int kind, float massKg, float diameterMm, Warhead warhead = null)
        {
            float d = Math.Max(0.005f, diameterMm / 1000f);
            if (!(massKg > 0f)) massKg = 13000f * d * d * d; // a typical shell of this calibre
            warhead ??= kind >= 0 ? AmmoKinds.WarheadOf(kind) : null;
            try { if (warhead?.FillerKg != null) return Math.Max(0f, warhead.FillerKg(massKg, d)); } catch { }
            return massKg * 0.1f; // unknown: an HE-like share
        }

        /// <summary>This bank, or the nearest filled size of its kind.</summary>
        private static Bank? Filled(Bank bank)
        {
            Find();
            if (files[(int)bank].Count > 0) return bank;
            foreach (var g in Groups)
            {
                int i = Array.IndexOf(g, bank);
                if (i < 0) continue;
                for (int step = 1; step < g.Length; step++)
                {
                    if (i - step >= 0 && files[(int)g[i - step]].Count > 0) return g[i - step];
                    if (i + step < g.Length && files[(int)g[i + step]].Count > 0) return g[i + step];
                }
            }
            return null;
        }

        // ------------------------------------------------------------------ files and clips

        /// <summary>The sound files of each bank (resource names; no clips made yet).</summary>
        private static void Find()
        {
            if (files != null) return;
            files = new List<string>[Prefix.Length];
            for (int b = 0; b < Prefix.Length; b++) files[b] = new List<string>();
            const string root = "";
            string sounds = System.IO.Path.Combine(ModFiles.Root, "Sounds");
            var names = System.IO.Directory.Exists(sounds) ? Array.ConvertAll(System.IO.Directory.GetFiles(sounds, "sfx_*.ulw"), System.IO.Path.GetFileName) : Array.Empty<string>();
            Array.Sort(names, StringComparer.Ordinal);
            foreach (var full in names)
            {
                if (!full.StartsWith(root + "sfx_", StringComparison.Ordinal) || !full.EndsWith(".ulw", StringComparison.OrdinalIgnoreCase)) continue;
                string name = full.Substring(root.Length);
                for (int b = 0; b < Prefix.Length; b++)
                {
                    if (!name.StartsWith("sfx_" + Prefix[b] + "_", StringComparison.OrdinalIgnoreCase)) continue;
                    files[b].Add(name);
                    break;
                }
            }
        }

        private static readonly float[] MuTable = BuildMuTable();

        private static float[] BuildMuTable()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++)
            {
                int u = ~i & 0xFF;
                int sign = u & 0x80, exponent = (u >> 4) & 7, mantissa = u & 0x0F;
                int s = (((mantissa << 3) + 0x84) << exponent) - 0x84;
                t[i] = (sign != 0 ? -s : s) / 32768f;
            }
            return t;
        }

        internal static AudioClip Clip(string name)
        {
            using var s = ModFiles.Open(name)
                          ?? throw new FileNotFoundException(name);
            using var r = new BinaryReader(s);
            if (new string(r.ReadChars(4)) != "ULW1") throw new InvalidDataException(name + ": not a mu-law sound");
            int rate = r.ReadInt32(), count = r.ReadInt32();
            var bytes = r.ReadBytes(count);
            var data = new float[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) data[i] = MuTable[bytes[i]];
            return LauncherAudio.MakeClip(name, data, 1, rate);
        }

        /// <summary>A bank's clips, made on its first use (audio is ready by then).</summary>
        private static AudioClip Pick(Bank bank)
        {
            Find();
            clips ??= new List<AudioClip>[Prefix.Length];
            int b = (int)bank;
            if (clips[b] == null)
            {
                clips[b] = new List<AudioClip>();
                foreach (var name in files[b])
                {
                    try { clips[b].Add(Clip(name)); }
                    catch (Exception e) { Plugin.Logger.LogWarning($"Sound {name} could not be loaded: {e.Message}"); }
                }
            }
            var list = clips[b];
            list.RemoveAll(c => c == null || c.WasCollected);
            return list.Count == 0 ? null : list[rng.Next(list.Count)];
        }

        internal static bool Has(Bank bank) => Filled(bank) != null;

        // ------------------------------------------------------------------ battle

        private static void OnEvent(ShellEventInfo info)
        {
            if (!On) return;
            var rec = ShellFeed.Current;
            int kind = rec?.Kind ?? ShellEffects.CurrentKind;
            float diameterMm = rec != null && rec.DiameterMm > 0f ? rec.DiameterMm : info.CalibreMm;
            float bore = diameterMm; // the shell type's calibre: the gun's bore, rods included
            Bank bank;
            switch (info.Event)
            {
                case ShellEvent.Penetration: bank = Penetration(bore); break;
                case ShellEvent.NonPenetration: bank = Bank.NonPenetration; break;
                case ShellEvent.Ricochet:
                case ShellEvent.EdgeGlance: bank = Ricochet(bore); break;
                case ShellEvent.EnvironmentImpact: bank = Impact(bore); break;
                case ShellEvent.Explosion:
                    // In a shell's hit the warhead in use is known (with the cannon's filler setting); otherwise by type.
                    var w = rec != null ? ApheSimCapturePatch.Warhead : null;
                    bank = Explosion(FillerKg(kind, rec?.Mass ?? 0f, diameterMm, w));
                    break;
                default: return;
            }
            PlayBattle(bank, info.Position);
        }

        /// <summary>An ammo rack cooked off.</summary>
        internal static void AmmoExplosion(Vector3 at) => PlayBattle(Bank.ExplosionExtraLarge, at);

        /// <summary>In the world, at full volume.</summary>
        internal static void PlayBattle(Bank bank, Vector3 at) => Play(bank, at, 1f, 1f, true);

        /// <summary>For the penetration replay: quiet, slightly slowed, not placed in the world.</summary>
        internal static void PlayReplay(Bank bank, Vector3 at) => Play(bank, at, ReplayVolume, ReplayPitch, false);

        private static void Play(Bank wanted, Vector3 at, float volume, float pitch, bool spatial)
        {
            if (!On) return;
            var filled = Filled(wanted);
            if (filled == null) return;
            var bank = filled.Value;
            var clip = Pick(bank);
            if (clip == null) return;
            try
            {
                var go = new GameObject("AmmoOverhaul_ShellSound") { hideFlags = HideFlags.DontSave };
                go.transform.position = at;
                var src = LauncherAudio.Source(go, clip, volume, false, Reach[(int)bank]);
                src.spatialBlend = spatial ? 1f : 0f;
                src.dopplerLevel = 0f;
                src.pitch = pitch * (1f + (float)(rng.NextDouble() - 0.5) * 0.06f);
                src.Play();
                LauncherAudio.Forget(src);
                UnityEngine.Object.Destroy(go, clip.length / Math.Max(0.3f, src.pitch) + 0.2f);
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Sound ({bank}) failed: {e.Message}"); }
        }
    }

    /// <summary>Options > Audio: "Ammo Overhaul" section with the "Use new sounds" toggle.</summary>
    [HarmonyPatch(typeof(AudioSettingsMenu), nameof(AudioSettingsMenu.DisplayGUI))]
    internal static class AudioSettingsPatch
    {
        private static Il2CppSystem.Action<bool> onToggle;
        private static AudioSettingsMenu lastMenu;

        private static void Postfix(AudioSettingsMenu __instance, IGUILayout layout)
        {
            try
            {
                if (layout == null || ShellSounds.UseNew == null) return;
                lastMenu = __instance;
                onToggle ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                {
                    ShellSounds.UseNew.Value = v;
                    ShellSounds.ApplySuppression();
                    try { if (lastMenu != null) lastMenu.GUIRepaint = true; } catch { }
                }));
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Header("Ammo Overhaul");
                drawer.ToggleField("Use new sounds", ShellSounds.UseNew.Value, onToggle, "");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Ammo Overhaul audio options row failed: {e.Message}");
            }
        }
    }
}
