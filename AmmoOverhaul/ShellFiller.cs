using System;
using System.Collections.Generic;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Properties;
using Sprocket.DamageModelling;
using Sprocket.UI;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;
using UnityEngine.Events;

namespace AmmoOverhaul
{
    /// <summary>
    /// Customisable explosive filler: per cannon design and per round type, the filler can be scaled
    /// 90-110% of the default equation. The editor slider is a draft; "Save shell data" writes it to the
    /// cannon data (the "shells" section of the cannon blueprint's "ammoOverhaul" key). In battle each
    /// fired projectile carries its cannon's saved ratio to the hit.
    /// </summary>
    internal static class ShellFiller
    {
        /// <summary>Round types that carry filler (the slider only shows for these).</summary>
        internal static bool HasFiller(int kind) =>
            kind == AmmoKinds.APHE || kind == AmmoKinds.HE || AmmoKinds.IsHeat(kind) || kind == AmmoKinds.APCHE || kind == AmmoKinds.APCBCHE;

        /// <summary>Key of a round type in the saved data (tandem missiles use the HEAT ratio).</summary>
        internal static string Key(int kind) => AmmoKinds.Label(kind);

        internal static float Saved(CannonBlueprint bp, int kind) =>
            HasFiller(kind) ? LauncherData.Filler(bp, Key(kind)) : 1f;

        // ---- battle: projectile -> ratio --------------------------------------------------------
        private static readonly Dictionary<int, float> byProjectile = new();
        private static float nextPurge;

        internal static void Note(int projectileId, float ratio)
        {
            if (Math.Abs(ratio - 1f) < 1e-4f) { byProjectile.Remove(projectileId); return; }
            byProjectile[projectileId] = ratio;
            if (Time.time < nextPurge) return;
            nextPurge = Time.time + 10f;
            var gone = new List<int>();
            foreach (var id in byProjectile.Keys) if (id != projectileId && !ProjectileKill.TryReadMotion(id, out _, out _)) gone.Add(id);
            foreach (var id in gone) byProjectile.Remove(id);
        }

        /// <summary>The filler ratio a projectile was fired with (1 if none saved).</summary>
        internal static float Of(int projectileId) => byProjectile.TryGetValue(projectileId, out float r) ? r : 1f;

        [HarmonyPatch(typeof(CannonBehaviour), nameof(CannonBehaviour.FireInternal))]
        internal static class FirePatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Postfix(CannonBehaviour __instance, ProjectileTypeID projectileID, WeaponFireInfo __result)
            {
                try
                {
                    var cannon = LauncherRuntime.CannonOf(__instance);
                    if (cannon == null) return;
                    int kind = LauncherWarheads.IsTandemTypeId(projectileID.Value) ? AmmoKinds.HEAT : AmmoKinds.OfTypeId(projectileID.Value);
                    float r = Saved(cannon.Blueprint, kind) * ShellLength.FillerOfType(projectileID.Value);
                    Note(__result.ProjectileID, r);
                    if (Math.Abs(r - 1f) >= 1e-4f)
                        Plugin.Verb($"Fired {AmmoKinds.Label(kind)} with filler at {r * 100f:0}% ('{LauncherData.SafeName(cannon.Blueprint)}').");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Filler ratio note failed: {e.Message}"); }
            }
        }

        // ---- editor: draft slider + save button ---------------------------------------------------
        private static readonly Dictionary<IntPtr, float> drafts = new(); // blueprint+kind hash -> draft
        private static FloatProperty slider;
        private static UnityAction onSave;
        private static UITooltip noTip;

        private static CannonBlueprint Blueprint()
        {
            try { return (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint; } catch { return null; }
        }

        private static IntPtr DraftKey(CannonBlueprint bp, int kind) => bp == null ? IntPtr.Zero : bp.Pointer + kind;

        /// <summary>The ratio the editor shows for the selected round: the unsaved draft, else the saved value.</summary>
        internal static float Shown(int kind)
        {
            var bp = Blueprint();
            if (bp == null || !HasFiller(kind)) return 1f;
            return drafts.TryGetValue(DraftKey(bp, kind), out float d) ? d : Saved(bp, kind);
        }

        internal static bool Unsaved(int kind)
        {
            var bp = Blueprint();
            return bp != null && drafts.TryGetValue(DraftKey(bp, kind), out float d) && Math.Abs(d - Saved(bp, kind)) >= 1e-4f;
        }

        /// <summary>A preset set the saved filler: drop any unsaved draft so the slider shows it.</summary>
        internal static void Apply(CannonBlueprint bp, int kind, float ratio)
        {
            if (bp == null || !HasFiller(kind)) return;
            LauncherData.SetFiller(bp, Key(kind), ratio);
            drafts.Remove(DraftKey(bp, kind));
        }

        private static FloatProperty missileSlider;

        private static FloatProperty MakeSlider(float min, float max)
        {
            var getter = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => Math.Clamp(Shown(CannonUi.Mode), min, max) * 100f));
            var setter = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v =>
            {
                var bp = Blueprint();
                if (bp == null) return;
                drafts[DraftKey(bp, CannonUi.Mode)] = Math.Clamp((float)Math.Round(v) / 100f, min, max);
                RodUi.Redraw("Filler change", racks: false);   // mid-drag: read-outs in place, the panel once released
            }));
            return new FloatProperty("Filler (%)", getter, setter, min * 100f, max * 100f, 1f, "0", null, "");
        }

        /// <summary>Draws the slider and Save button under the Explosive Filler row.</summary>
        internal static void Draw(DynamicGUILayout gui)
        {
            int kind = CannonUi.Mode;
            if (!HasFiller(kind) || Blueprint() == null) return;
            bool launcher = false;
            try { var c = (CannonUi.Current ?? CannonUi.LastDrawn)?.Component; launcher = c != null && Launchers.Is(c); } catch { }
            if (slider == null)
            {
                slider = MakeSlider(LauncherData.MinFiller, LauncherData.MaxFiller);
                missileSlider = MakeSlider(LauncherData.MinMissileFiller, LauncherData.MaxMissileFiller);
                onSave = DelegateSupport.ConvertDelegate<UnityAction>(new Action(Save));
                noTip = new UITooltip("", "");
            }
            gui.Float(launcher ? missileSlider : slider);
            gui.Button(Unsaved(kind) ? "Save *" : "Save", onSave, ref noTip);
        }

        private static void Save()
        {
            try
            {
                var bp = Blueprint();
                int kind = CannonUi.Mode;
                if (bp == null || !HasFiller(kind)) return;
                float r = Shown(kind);
                LauncherData.SetFiller(bp, Key(kind), r);
                drafts.Remove(DraftKey(bp, kind));
                bp.MarkModified();
                Plugin.Logger.LogInfo($"Saved shell data for '{LauncherData.SafeName(bp)}': {Key(kind)} filler {r * 100f:0}%.");
                try { (CannonUi.Current ?? CannonUi.LastDrawn)?.RequestRedraw(); } catch { }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Saving shell data failed: {e.Message}"); }
        }
    }
}
