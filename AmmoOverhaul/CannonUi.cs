using System;
using System.Collections.Generic;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Properties;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons.Editor;
using UnityEngine;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace AmmoOverhaul
{
    /// <summary>
    /// AP penetration buff. Vanilla penetration (mm) = 100 * (sqrt(m) v / ((d/100)^0.75 C))^1.43, so
    /// multiplying penetration by k means dividing the penetrator constant C by k^(1/1.43).
    /// </summary>
    internal static class ApBuff
    {
        private const float PenetrationExponent = 1.43f;

        internal static float Multiplier => Math.Max(0.01f, ApheConfig.ApPenetrationMultiplier.Value);

        internal static ushort Scale(ushort constant)
        {
            float k = Multiplier;
            if (Math.Abs(k - 1f) < 1e-4f || constant == 0) return constant;
            double scaled = constant / Math.Pow(k, 1.0 / PenetrationExponent);
            return (ushort)Math.Clamp(Math.Round(scaled), 1, ushort.MaxValue);
        }

        /// <summary>
        /// Replaces the AP function of a plain AP projectile type with one using the buffed constant.
        /// Returns null when nothing changed. New definition objects are created so the cannon's
        /// blueprint (and saved vehicles) keep the vanilla constant.
        /// </summary>
        internal static Il2CppGeneric.IReadOnlyList<ProjectileFunctionDefinition> Apply(string name, List<ProjectileFunctionDefinition> defs) =>
            Apply(name, defs, Scale, $"x{Multiplier} penetration");

        /// <summary>As <see cref="Apply(string, List{ProjectileFunctionDefinition})"/> with any constant rule.</summary>
        internal static Il2CppGeneric.IReadOnlyList<ProjectileFunctionDefinition> Apply(string name, List<ProjectileFunctionDefinition> defs,
            Func<ushort, ushort> scale, string why)
        {
            var result = new Il2CppGeneric.List<ProjectileFunctionDefinition>();
            bool changed = false;
            foreach (var d in defs)
            {
                var ap = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                if (ap != null)
                {
                    ushort before = ap.PenetratorConstant, after = scale(before);
                    if (after != before)
                    {
                        result.Add(new ArmouredPiercingProjectileFunctionDefinition(after));
                        changed = true;
                        Plugin.Verb($"AP projectile '{name}': penetrator constant {before} -> {after} ({why}).");
                        continue;
                    }
                }
                result.Add(d);
            }
            return changed ? new Il2CppGeneric.IReadOnlyList<ProjectileFunctionDefinition>(result.Pointer) : null;
        }
    }

    /// <summary>
    /// Cannon editor: the "Load time" section becomes "Ammunition data" with an AP/APHE selector.
    /// APHE adds an "Explosive Filler" row under Projectile mass; the penetration readout follows the
    /// selected round (AP includes the AP penetration multiplier).
    ///
    /// CannonEditor.OnGUI draws through DynamicGUILayout, so the section is found by hooking the
    /// layout calls while a cannon editor is drawing.
    /// </summary>
    internal static class CannonUi
    {
        internal const string LoadTimeHeader = "Load time";
        internal const string NewHeader = "Ammunition data";

        internal static int Mode; // AmmoKinds: 0 = AP, 1 = APHE, 2 = HE (shared by all cannon editors)
        [ThreadStatic] internal static CannonEditor Current;
        internal static CannonEditor LastDrawn;   // editor whose panel holds the dropdown
        internal static bool RedrawPending;

        internal static UnityAction<int> OnSelect;
        internal static Il2CppGeneric.IReadOnlyList<string> Options;
        /// <summary>The types the Ammo type dropdown lists now (invented by the design's era, plus the one shown).</summary>
        internal static System.Collections.Generic.List<int> Offered = new();
        private static string offeredSig;

        /// <summary>Rebuilds the dropdown's list when the era (or the type shown) changes.</summary>
        internal static int OfferedIndex()
        {
            var list = AmmoKinds.Offered(Mode);
            string sig = string.Join(",", list);
            if (sig != offeredSig || Options == null)
            {
                offeredSig = sig;
                Offered = list;
                Options = GuiUtil.Options(list.ConvertAll(AmmoKinds.Label).ToArray());
            }
            return Math.Max(0, Offered.IndexOf(Mode));
        }

        internal static readonly Dictionary<IntPtr, float> BasePenetration = new Dictionary<IntPtr, float>();
        internal static readonly Dictionary<IntPtr, float> BaseVelocity = new Dictionary<IntPtr, float>();
        internal static readonly Dictionary<IntPtr, float> BasePropellant = new Dictionary<IntPtr, float>();
        internal static readonly Dictionary<IntPtr, float> BaseMass = new Dictionary<IntPtr, float>();

        /// <summary>Projectile mass to show for the selected round (rods: the launch mass, rod, sheath or fins, and sabot), given the gun's AP mass.</summary>
        internal static float Mass(float vanilla) => vanilla * AmmoKinds.MassMultiplier(Mode, Slot());

        /// <summary>The gun's AP shot mass (the Projectile mass row shows the selected round's instead).</summary>
        internal static float ApMass()
        {
            try
            {
                var p = (Current ?? LastDrawn)?.properties?.projectileMass;
                if (p == null) return 0f;
                return BaseMass.TryGetValue(p.Pointer, out float m) ? m : p.Value;
            }
            catch { return 0f; }
        }

        /// <summary>The read-outs that follow the selected round, set in place (no panel rebuild).</summary>
        internal static void Refresh(CannonEditor editor)
        {
            if (editor == null) return;
            var pen = editor.properties?.penetration;
            if (pen != null && BasePenetration.TryGetValue(pen.Pointer, out float vanilla))
            {
                float shown = Penetration(vanilla);
                if (Math.Abs(pen.Value - shown) > 0.01f) pen.Value = shown;
            }
            Adjust(editor.properties?.muzzleVelocity, BaseVelocity, Velocity, rebuilt: false);
            Adjust(editor.properties?.propellantMass, BasePropellant, PropellantMass, rebuilt: false);
            Adjust(editor.properties?.projectileMass, BaseMass, Mass, rebuilt: false);
        }

        /// <summary>Charge mass to show: a necked case holds more powder.</summary>
        internal static float PropellantMass(float vanilla) => vanilla * NeckedCase.MassFactor(Slot());

        /// <summary>Muzzle velocity to show for the selected round, given the vanilla value.</summary>
        internal static float Velocity(float vanilla) => vanilla * AmmoKinds.VelocityMultiplier(Mode, Slot()) * NeckedVelocity();

        /// <summary>Necked case on this cannon: muzzle velocity factor from the game's interior ballistics.</summary>
        internal static float NeckedVelocity()
        {
            try { return NeckedCase.VelocityFactorFor(Slot(), (Current ?? LastDrawn)?.Component?.Blueprint, Mode); } catch { return 1f; }
        }

        /// <summary>Necked case: kinetic penetration at the faster muzzle velocity (game formula).</summary>
        internal static float NeckedPenetration()
        {
            try { return NeckedCase.PenetrationFactor(Slot(), (Current ?? LastDrawn)?.Component?.Blueprint, AmmoKinds.VelocityMultiplier(Mode, Slot())); } catch { return 1f; }
        }

        /// <summary>Shell slot of the cannon being drawn.</summary>
        internal static ShellSlotBlueprint Slot()
        {
            try { return (Current ?? LastDrawn)?.Component?.ShellBlueprint; } catch { return null; }
        }

        /// <summary>
        /// Shows a readout as fn(vanilla). The vanilla value is taken again whenever the game has
        /// recomputed it (the readout no longer holds our last figure).
        /// </summary>
        internal static void Adjust(Properties.FloatProperty p, Dictionary<IntPtr, float> bases, Func<float, float> fn, bool rebuilt)
        {
            if (p == null) return;
            if (!bases.TryGetValue(p.Pointer, out float vanilla) ||
                (rebuilt && Math.Abs(p.Value - fn(vanilla)) >= 0.01f))
            {
                if (!rebuilt && bases.ContainsKey(p.Pointer)) return;
                vanilla = p.Value;
                bases[p.Pointer] = vanilla;
            }
            float shown = fn(vanilla);
            if (Math.Abs(p.Value - shown) > 0.01f) p.Value = shown;
        }
        private static StringProperty fillerProperty;
        private static Il2CppSystem.Object newHeader;
        private static readonly HashSet<string> loggedHeaders = new HashSet<string>();

        internal static Il2CppSystem.Object NewHeaderObject =>
            newHeader ??= new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp(NewHeader));

        internal static void LogHeaderOnce(string text)
        {
            if (loggedHeaders.Add(text ?? "<null>")) Plugin.Verb($"Cannon editor section: '{text}'.");
        }

        internal static void EnsureUi()
        {
            OnSelect ??= DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
            {
                if (i < 0 || i >= Offered.Count) return;
                int mode = Offered[i]; // the dropdown lists the offered types
                if (mode == Mode) return;
                Mode = mode;
                // Rebuild the cannon panel so the Explosive Filler row appears/disappears immediately.
                try
                {
                    var editor = LastDrawn;
                    if (editor != null)
                    {
                        RedrawPending = true;
                        editor.RequestRedraw();
                    }
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Cannon panel redraw request failed: {e.Message}"); }
            }));
        }

        internal static StringProperty FillerProperty(float projectileMassKg)
        {
            fillerProperty ??= new StringProperty("Filler", "", "");
            float ratio = ShellFiller.Shown(Mode);
            float grams;
            var editor = Current ?? LastDrawn;
            bool launcher = false;
            try { launcher = editor?.Component != null && Launchers.Is(editor.Component); } catch { }
            if (launcher && (Mode == AmmoKinds.HE || Mode == AmmoKinds.HEAT))
            {
                // Launcher: the missile warhead's filler for its guidance type.
                var g = LauncherData.For(editor.Component.Blueprint).Guidance;
                float kg = MissileWarheadConfig.HeatFillerKg(g, CalibreM(), ratio);
                if (Mode == AmmoKinds.HE) kg *= Math.Max(0f, MissileWarheadConfig.HeFillerMultiplier.Value);
                grams = kg * 1000f;
            }
            else
            {
                var warhead = AmmoKinds.WarheadOf(Mode) ?? Warhead.Aphe;
                float shellMass = projectileMassKg * AmmoKinds.MassMultiplier(Mode);
                grams = warhead.FillerKg(shellMass, CalibreM()) * ratio * ShellLength.Factor(Slot(), Mode) * 1000f;
            }
            fillerProperty.Value = grams >= 1000f ? $"{grams / 1000f:0.##} kg" : grams >= 100f ? $"{grams:0} g" : $"{grams:0.#} g";
            return fillerProperty;
        }

        private static StringProperty chemicalProperty;

        /// <summary>HEAT only: the jet's penetration at the plate (from the calibre).</summary>
        internal static StringProperty ChemicalPenetrationProperty()
        {
            chemicalProperty ??= new StringProperty("Chemical pen.", "", "");
            float ratio = ShellFiller.Shown(Mode);
            float mm;
            var editor = Current ?? LastDrawn;
            bool launcher = false;
            try { launcher = editor?.Component != null && Launchers.Is(editor.Component); } catch { }
            if (launcher)
            {
                // Launcher: the missile jet (tandem shows its precursor + main sum in the log).
                var g = LauncherData.For(editor.Component.Blueprint).Guidance;
                mm = MissileWarheadConfig.JetMm(MissileWarheadConfig.Ceiling.Value, g, CalibreM(), ratio);
            }
            else
            {
                mm = HeatSlot.PenetrationMm(Slot(), Mode, CalibreM(), ratio); // the jet: not the projectile's length
            }
            chemicalProperty.Value = $"{mm:0} mm";
            return chemicalProperty;
        }

        /// <summary>Calibre (m) of the cannon being drawn.</summary>
        internal static float CalibreM()
        {
            try
            {
                var slot = (Current ?? LastDrawn)?.Component?.ShellBlueprint;
                if (slot != null) return slot.Diameter / 1000f;
            }
            catch { }
            return 0f;
        }

        /// <summary>Penetration value to show for the selected round, given the vanilla value.</summary>
        internal static float Penetration(float vanilla)
        {
            float lengthPen = ShellLength.PenetrationFactor(Slot(), Mode);
            if (KineticRule.Applies(Mode) && Mode != AmmoKinds.HE)
            {
                // Vanilla AP at its mass and speed -> this round's mass and speed (usual length), its de Marre
                // constant (type K, filler share, APCR core), then the length and the necked case.
                var slot = Slot();
                float rule = KineticRule.PenetrationFactor(KineticRule.ScaleFor(Mode, slot, ShellFiller.Shown(Mode)));
                return vanilla * AmmoKinds.SlotKineticFactor(Mode, slot) * rule * NeckedPenetration() * lengthPen;
            }
            if (AmmoKinds.IsHeat(Mode)) return Math.Max(0f, HeatConfig.KineticPenetrationMm.Value);
            if (AmmoKinds.IsRod(Mode))
            {
                // Long-rod model at the muzzle: the gun's velocity x the rod's launch speed factor.
                try
                {
                    var editor = Current ?? LastDrawn;
                    var slot = Slot();
                    float v0 = editor?.properties?.muzzleVelocity?.Value ?? 0f;
                    if (BaseVelocity.TryGetValue(editor.properties.muzzleVelocity.Pointer, out float vb)) v0 = vb;
                    var spec = RodData.Spec(slot, Mode);
                    float ap = slot?.ProjectileMass ?? 0f;
                    return spec.PenetrationMm(v0 * spec.VelocityMultiplier(ap) * NeckedVelocity());
                }
                catch { return vanilla; }
            }
            if (Mode == AmmoKinds.HE)
            {
                // HE: de Marre with HE's low K (HeConfig), at the muzzle.
                try
                {
                    var editor = Current ?? LastDrawn;
                    float mass = ApMass();
                    float v0 = editor?.properties?.muzzleVelocity?.Value ?? 0f;
                    if (BaseVelocity.TryGetValue(editor.properties.muzzleVelocity.Pointer, out float vb)) v0 = vb;
                    var slot = Slot();
                    if (mass > 0f)
                        return HeConfig.PenetrationMm(mass * AmmoKinds.MassMultiplier(AmmoKinds.HE, slot), CalibreM(),
                            v0 * AmmoKinds.VelocityMultiplier(AmmoKinds.HE, slot) * NeckedVelocity());
                }
                catch { }
            }
            return vanilla;
        }
    }

    [HarmonyPatch(typeof(CannonEditor), nameof(CannonEditor.OnGUI))]
    internal static class CannonEditorGuiPatch
    {
        private static void Prefix(CannonEditor __instance)
        {
            CannonUi.Current = __instance;
            CannonUi.LastDrawn = __instance;
            if (CannonUi.RedrawPending)
            {
                CannonUi.RedrawPending = false;
                Plugin.Verb($"Cannon panel redrawn after ammo type change ({AmmoKinds.Label(CannonUi.Mode)}).");
            }
            try
            {
                // Keep the readouts in step with the selected round.
                CannonUi.Refresh(__instance);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon penetration readout failed: {e.Message}"); }
        }

        private static void Postfix() => CannonUi.Current = null;
    }

    [HarmonyPatch(typeof(CannonProperties), nameof(CannonProperties.OnRebuilt))]
    internal static class CannonPropertiesRebuiltPatch
    {
        private static void Postfix(CannonProperties __instance)
        {
            try { CannonUi.Adjust(__instance.muzzleVelocity, CannonUi.BaseVelocity, CannonUi.Velocity, rebuilt: true); }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon muzzle velocity update failed: {e.Message}"); }
            try { CannonUi.Adjust(__instance.propellantMass, CannonUi.BasePropellant, CannonUi.PropellantMass, rebuilt: true); }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon muzzle velocity update failed: {e.Message}"); }
            try { CannonUi.Adjust(__instance.projectileMass, CannonUi.BaseMass, CannonUi.Mass, rebuilt: true); }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon projectile mass update failed: {e.Message}"); }
            try
            {
                var pen = __instance.penetration;
                if (pen == null) return;
                // If vanilla didn't recompute the value, it still holds our adjusted figure: keep the old base.
                if (CannonUi.BasePenetration.TryGetValue(pen.Pointer, out float old) &&
                    Math.Abs(pen.Value - CannonUi.Penetration(old)) < 0.01f) return;
                CannonUi.BasePenetration[pen.Pointer] = pen.Value;
                pen.Value = CannonUi.Penetration(pen.Value);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon penetration update failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.BeginDropdown))]
    internal static class CannonSectionHeaderPatch
    {
        private static bool insideLauncher;
        private static bool breechRow;

        private static void Prefix(DynamicGUILayout __instance, ref Il2CppSystem.Object header, bool expanded, out bool __state)
        {
            __state = false;
            if (CannonUi.Current == null || header == null) return;
            try
            {
                string text = header.ToString();
                CannonUi.LogHeaderOnce(text);
                // Launcher: its own section goes in just before the gun dimensions (the game inlines its barrel
                // section into OnGUI, so there is no barrel method to replace).
                if (!insideLauncher && string.Equals(text?.Trim(), "Gun dimensions", StringComparison.OrdinalIgnoreCase)
                    && !LauncherBuilderPatch.DrawnThisPass && Launchers.Is(CannonUi.Current.Component))
                {
                    insideLauncher = true;
                    try { LauncherBuilderPatch.DrawFromHeader(CannonUi.Current, __instance); }
                    finally { insideLauncher = false; }
                }
                // Autocannon: its section goes in just before the gun dimensions too.
                if (!insideLauncher && string.Equals(text?.Trim(), "Gun dimensions", StringComparison.OrdinalIgnoreCase)
                    && !AutocannonUi.SectionDrawn && Autocannons.Is(CannonUi.Current.Component))
                {
                    insideLauncher = true;
                    try { AutocannonUi.DrawSection(CannonUi.Current, __instance); }
                    catch (Exception e) { Plugin.Logger.LogError($"Autocannon section failed: {e.Message}"); }
                    finally { insideLauncher = false; }
                }
                if (!string.Equals(text?.Trim(), CannonUi.LoadTimeHeader, StringComparison.OrdinalIgnoreCase)) return;
                if (LauncherPanel.IsLauncher(CannonUi.Current)) return; // no gun-shell ammunition data on a Launcher
                // Cannon: the breech design is a row of the ammunition data, under the ammo type.
                breechRow = BreechUi.Applies(CannonUi.Current);
                header = CannonUi.NewHeaderObject;
                __state = true;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon section header patch failed: {e.Message}"); }
        }

        private static void Postfix(DynamicGUILayout __instance, bool __state)
        {
            if (!__state) return;
            try
            {
                CannonUi.EnsureUi();
                int shownIndex = CannonUi.OfferedIndex();
                __instance.Dropdown("Ammo type", CannonUi.Options, shownIndex, CannonUi.OnSelect,
                    "Round whose data is shown here. APHE and HE add the explosive filler; HEAT adds its filler and the " +
                    "chemical penetration of its jet (Penetration is then the shell body's own kinetic penetration).");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Cannon ammo type dropdown failed: {e.Message}"); }
            try { Presets.Draw(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Ammunition presets button failed: {e.Message}"); }
            if (!breechRow) return;
            breechRow = false;
            try { BreechUi.Draw(CannonUi.Current, __instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Breech row failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// Extra rows: Explosive Filler right after Projectile mass, and the ammunition capacity rows
    /// right after Propellant mass, whichever overload drew those rows.
    /// </summary>
    internal static class FillerRow
    {
        /// <summary>Rows to add after this property (empty if none).</summary>
        internal static List<StringProperty> After(Property prop)
        {
            var rows = new List<StringProperty>();
            if (LauncherPanel.IsLauncher(CannonUi.Current)) return rows;
            if (IsProjectileMass(prop))
            {
                rows.Add(Make());
                if (AmmoKinds.IsHeat(CannonUi.Mode)) rows.Add(CannonUi.ChemicalPenetrationProperty());
            }
            if (IsPropellantMass(prop)) rows.AddRange(AmmoCapacity.Rows(CannonUi.Current));
            return rows;
        }

        internal static bool IsPropellantMass(Property prop)
        {
            var editor = CannonUi.Current;
            if (editor == null || prop == null) return false;
            var pm = editor.properties?.propellantMass;
            return pm != null && pm.Pointer == prop.Pointer;
        }

        /// <summary>The Projectile mass row, whatever the round.</summary>
        internal static bool IsProjectileMassRow(Property prop)
        {
            var editor = CannonUi.Current;
            if (editor == null || prop == null || LauncherPanel.IsLauncher(editor)) return false;
            var pm = editor.properties?.projectileMass;
            return pm != null && pm.Pointer == prop.Pointer;
        }

        internal static bool IsProjectileMass(Property prop)
        {
            var editor = CannonUi.Current;
            if (editor == null || prop == null || AmmoKinds.IsKinetic(CannonUi.Mode)) return false;
            var pm = editor.properties?.projectileMass;
            return pm != null && pm.Pointer == prop.Pointer;
        }

        internal static StringProperty Make() =>
            CannonUi.FillerProperty(CannonUi.ApMass());
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.Readonly), typeof(Property))]
    internal static class FillerRowPatch1
    {
        private static bool Prefix(Property prop) => !LauncherPanel.Hides(prop);
        private static void Postfix(DynamicGUILayout __instance, Property prop)
        {
            MaterialFactorRow.After(__instance, prop, "Readonly");
            try { foreach (var row in FillerRow.After(prop)) __instance.Readonly(row); if (FillerRow.IsProjectileMassRow(prop)) { RodUi.DrawLength(__instance); ShellFiller.Draw(__instance); RodUi.Draw(__instance); } }
            catch (Exception e) { Plugin.Logger.LogError($"Extra cannon row failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.Readonly), typeof(Property), typeof(Sprite))]
    internal static class FillerRowPatch2
    {
        private static bool Prefix(Property prop) => !LauncherPanel.Hides(prop);
        private static void Postfix(DynamicGUILayout __instance, Property prop, Sprite icon)
        {
            MaterialFactorRow.After(__instance, prop, "Readonly");
            try { foreach (var row in FillerRow.After(prop)) __instance.Readonly(row, icon); if (FillerRow.IsProjectileMassRow(prop)) { RodUi.DrawLength(__instance); ShellFiller.Draw(__instance); RodUi.Draw(__instance); } }
            catch (Exception e) { Plugin.Logger.LogError($"Extra cannon row failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.Readonly), typeof(Property), typeof(Color))]
    internal static class FillerRowPatch3
    {
        private static bool Prefix(Property prop) => !LauncherPanel.Hides(prop);
        private static void Postfix(DynamicGUILayout __instance, Property prop, Color color)
        {
            MaterialFactorRow.After(__instance, prop, "Readonly");
            try { foreach (var row in FillerRow.After(prop)) __instance.Readonly(row, color); if (FillerRow.IsProjectileMassRow(prop)) { RodUi.DrawLength(__instance); ShellFiller.Draw(__instance); RodUi.Draw(__instance); } }
            catch (Exception e) { Plugin.Logger.LogError($"Extra cannon row failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.Readonly), typeof(Property), typeof(Color), typeof(Sprite))]
    internal static class FillerRowPatch4
    {
        private static bool Prefix(Property prop) => !LauncherPanel.Hides(prop);
        private static void Postfix(DynamicGUILayout __instance, Property prop, Color color, Sprite icon)
        {
            MaterialFactorRow.After(__instance, prop, "Readonly");
            try { foreach (var row in FillerRow.After(prop)) __instance.Readonly(row, color, icon); if (FillerRow.IsProjectileMassRow(prop)) { RodUi.DrawLength(__instance); ShellFiller.Draw(__instance); RodUi.Draw(__instance); } }
            catch (Exception e) { Plugin.Logger.LogError($"Extra cannon row failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(DynamicGUILayout), nameof(DynamicGUILayout.Float), typeof(FloatProperty))]
    internal static class FillerRowPatch5
    {
        private static bool Prefix(FloatProperty prop) => !LauncherPanel.Hides(prop);
        private static void Postfix(DynamicGUILayout __instance, FloatProperty prop)
        {
            try { foreach (var row in FillerRow.After(prop)) __instance.Readonly(row); if (FillerRow.IsProjectileMassRow(prop)) { RodUi.DrawLength(__instance); ShellFiller.Draw(__instance); RodUi.Draw(__instance); } }
            catch (Exception e) { Plugin.Logger.LogError($"Extra cannon row failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// On a Launcher the gun-shell rows (penetration, velocity, dispersion, shell and charge mass, expansion,
    /// burn-off, velocity and recoil multipliers) describe an AP gun round, not the rocket or missile: they
    /// are not drawn, and the Launcher section shows the round's own figures instead.
    /// </summary>
    internal static class LauncherPanel
    {
        private static IntPtr editorPtr;
        private static bool isLauncher;
        private static int frame = -1;

        internal static bool IsLauncher(CannonEditor editor)
        {
            if (editor == null) return false;
            if (editor.Pointer != editorPtr || UnityEngine.Time.frameCount != frame)
            {
                editorPtr = editor.Pointer;
                frame = UnityEngine.Time.frameCount;
                try { isLauncher = Launchers.Is(editor.Component); } catch { isLauncher = false; }
            }
            return isLauncher;
        }

        internal static bool Hides(Property prop)
        {
            var editor = CannonUi.Current;
            if (prop == null || editor == null || !IsLauncher(editor)) return false;
            try
            {
                var p = editor.properties;
                if (p == null) return false;
                IntPtr x = prop.Pointer;
                return Is(p.penetration, x) || Is(p.muzzleVelocity, x) || Is(p.dispersion, x) || Is(p.projectileMass, x) ||
                       Is(p.propellantMass, x) || Is(p.expansionRatio, x) || Is(p.burnoffLength, x) ||
                       Is(p.muzzleVelocityMultiplier, x) || Is(p.recoilMultiplier, x) ||
                       Is(editor.shellSlotProperties?.propellantLength, x); // the Launcher's own propellant row sets the round
            }
            catch { return false; }
        }

        private static bool Is(Property p, IntPtr x) => p != null && p.Pointer == x;
    }

    /// <summary>
    /// Ammunition capacity rows. The cannon editor's availableRacks lists every ammo rack of this
    /// cannon's shell size (vanilla racks and Projectile/Charge racks alike, each as a path from the
    /// cannon). Vanilla racks hold complete rounds, so each counts as one projectile and one charge.
    /// </summary>
    internal static class AmmoCapacity
    {
        private static StringProperty ammoRow, projectileRow, chargeRow, loadingRow;
        private static string lastLog;

        internal static List<StringProperty> Rows(CannonEditor editor)
        {
            var rows = new List<StringProperty>();
            if (editor == null) return rows;
            Count(editor, out int projectiles, out int charges, out int rounds, out int vanillaRacks, out int customRacks);
            bool vanillaUsable = Plugin.VanillaRacksEnabled.Value;
            int vanillaRounds = vanillaUsable ? rounds : 0;

            string log;
            if (customRacks > 0)
            {
                projectileRow ??= new StringProperty("Projectiles", "", "");
                chargeRow ??= new StringProperty("Charges", "", "");
                projectileRow.Value = (projectiles + vanillaRounds).ToString();
                chargeRow.Value = (charges + vanillaRounds).ToString();
                rows.Add(projectileRow);
                rows.Add(chargeRow);
                log = $"projectiles {projectiles}+{vanillaRounds}, charges {charges}+{vanillaRounds}";
            }
            else
            {
                ammoRow ??= new StringProperty("Rounds", "", "");
                ammoRow.Value = vanillaRounds.ToString();
                rows.Add(ammoRow);
                log = $"rounds {vanillaRounds}";
            }
            if (!vanillaUsable && vanillaRacks > 0) log += $" (vanilla racks disabled in config: {rounds} rounds not counted)";
            int listed = 0;
            try { listed = editor.availableRacks?.Length ?? 0; } catch { }
            log = $"Cannon ammunition ({AmmoKinds.Label(CannonUi.Mode)}): {vanillaRacks} vanilla rack(s), {customRacks} two-piece rack(s) (editor lists {listed}); {log}.";
            if (log != lastLog) { lastLog = log; Plugin.Verb(log); }
            string arc = null;
            try { arc = LoadingZone.RowFor(editor.Component); } catch { }
            if (arc != null)
            {
                loadingRow ??= new StringProperty("Loading arc", "", "");
                loadingRow.Value = arc;
                rows.Add(loadingRow);
            }
            return rows;
        }

        private static void Count(CannonEditor editor, out int projectiles, out int charges, out int rounds,
            out int vanillaRacks, out int customRacks)
        {
            projectiles = charges = rounds = vanillaRacks = customRacks = 0;
            ShellSlotBlueprint slot = null;
            try { slot = editor.Component?.ShellBlueprint; } catch { }
            int wanted = CannonUi.Mode;
            foreach (var rack in Racks(editor))
            {
                int capacity;
                try { capacity = Math.Max(0, rack.Capacity); } catch { continue; }
                var kind = RackKinds.Of(rack);
                if (kind == RackKind.Charge) { charges += capacity; customRacks++; continue; } // charges fit every projectile type
                if (kind == RackKind.Projectile) customRacks++; else vanillaRacks++;
                if (AmmoTypeOf(rack, slot) != wanted) continue; // other ammo type: not counted for this one
                if (kind == RackKind.Projectile) projectiles += capacity; else rounds += capacity;
            }
        }

        /// <summary>
        /// Ammo type a rack holds, as the cannon panel dropdown index (0 = AP, 1 = APHE). The rack
        /// stores the GUID of one of the shell slot's generated projectile entries; the entry's
        /// function definitions say which type it is. An unmatched GUID is the slot's default (AP).
        /// </summary>
        internal static int AmmoTypeOf(AmmoRack rack, ShellSlotBlueprint slot)
        {
            try { return AmmoTypeOf(rack.Blueprint, slot); } catch { return 0; }
        }

        /// <summary>
        /// A rack blueprint's ammo type. Its type guid may name the generated projectile (a rod round before
        /// its projectile is registered, say): then the shell slot's entry with that guid tells the kind.
        /// </summary>
        internal static int AmmoTypeOf(AmmoRackBlueprint bp, ShellSlotBlueprint slot)
        {
            try
            {
                if (bp == null) return 0;
                var guid = bp.ShellTypeGuid;
                int byGuid = AmmoKinds.OfGuid(guid);
                if (byGuid != AmmoKinds.AP) return byGuid;
                var list = slot?.generatedProjectileBlueprint;
                if (list != null)
                {
                    string g = guid.ToString();
                    foreach (var entry in list)
                        if (entry != null && string.Equals(entry.ProjectileTypeGuid.ToString(), g, StringComparison.OrdinalIgnoreCase))
                            return AmmoKinds.OfEntry(entry);
                }
            }
            catch { }
            return 0;
        }

        /// <summary>
        /// Racks of this cannon's shell size on the vehicle, read live so adding, deleting or resizing
        /// racks shows at once. Falls back to the editor's own list (built when the cannon was selected).
        /// </summary>
        private static List<AmmoRack> Racks(CannonEditor editor)
        {
            var result = new List<AmmoRack>();
            var seen = new HashSet<IntPtr>();
            try
            {
                var cannon = editor.Component;
                var root = cannon?.VehicleRoot;
                if (cannon != null && root != null)
                {
                    int size = cannon.ShellSizeBlueprintID;
                    foreach (var rack in root.GetComponentsInChildren<AmmoRack>(true))
                    {
                        if (rack == null || !seen.Add(rack.Pointer)) continue;
                        if (!rack.isActiveAndEnabled && !rack.gameObject.activeInHierarchy) continue;
                        if (rack.ShellSizeBlueprintID != size) continue;
                        result.Add(rack);
                    }
                    if (result.Count > 0) return result;
                }
            }
            catch (Exception e) { Plugin.Verb($"Cannon ammunition: live rack search failed ({e.Message}), using the editor's list."); }

            var paths = editor.availableRacks;
            if (paths == null) return result;
            for (int i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                if (path == null) continue;
                AmmoRack rack = null;
                try { rack = path.B?.TryCast<AmmoRack>() ?? path.A?.TryCast<AmmoRack>(); } catch { }
                if (rack != null && seen.Add(rack.Pointer)) result.Add(rack);
            }
            return result;
        }
    }
}