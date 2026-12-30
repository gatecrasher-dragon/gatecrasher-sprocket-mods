using System;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Properties;
using Sprocket.UI;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Cannons.Editor;

namespace AmmoOverhaul
{
    /// <summary>
    /// Autocannon editor: the cannon editor with the autocannon calibre range (20-57 mm), an Autocannon
    /// section before the gun dimensions, and a Fixed toggle in the selected barrel group's rows.
    /// </summary>
    [HarmonyPatch(typeof(CannonEditor), nameof(CannonEditor.OnGUI))]
    internal static class AutocannonCalibrePatch
    {
        private static bool logged;

        private static void Prefix(CannonEditor __instance)
        {
            try
            {
                AutocannonUi.NewPass();
                if (!Autocannons.Is(__instance.Component)) return;
                var calibre = __instance.shellSlotProperties?.caliber;
                if (calibre == null) return;
                calibre.getMin = null;
                calibre.getMax = null;
                calibre.getSoftMin = null;
                calibre.getSoftMax = null;
                if (calibre.min != Autocannons.MinCalibreMm || calibre.max != Autocannons.MaxCalibreMm)
                {
                    calibre.SetLimits(Autocannons.MinCalibreMm, Autocannons.MaxCalibreMm);
                    calibre.softMin = Autocannons.MinCalibreMm;
                    calibre.softMax = Autocannons.MaxCalibreMm;
                    if (!logged)
                    {
                        logged = true;
                        Plugin.Verb($"Autocannon editor: calibre range set to {Autocannons.MinCalibreMm:0}-{Autocannons.MaxCalibreMm:0} mm.");
                    }
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon calibre range failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// Barrel group rows: on an autocannon the first segment of the selected group is preceded by its
    /// Fixed toggle. The game's own segment rows still follow.
    /// </summary>
    [HarmonyPatch(typeof(CannonEditor), nameof(CannonEditor.DrawBarrelSegmentProperties))]
    internal static class AutocannonBarrelGroupPatch
    {
        private static void Prefix(CannonEditor __instance, IGUILayout layout)
        {
            try
            {
                if (AutocannonUi.FixedDrawn || !Autocannons.Is(__instance.Component)) return;
                var gui = layout?.TryCast<DynamicGUILayout>();
                if (gui == null) return;
                AutocannonUi.DrawFixed(__instance, gui);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon barrel group row failed: {e.Message}"); }
        }
    }

    /// <summary>A newly placed autocannon starts at the default calibre: set before its shell is made from the design.</summary>
    [HarmonyPatch(typeof(Sprocket.Vehicles.Cannons.Cannon), nameof(Sprocket.Vehicles.Cannons.Cannon.CreateNewShellBlueprint))]
    internal static class AutocannonDefaultCalibrePatch
    {
        private static void Prefix(Sprocket.Vehicles.Cannons.Cannon __instance, Sprocket.Vehicles.Cannons.CannonBlueprint blueprint)
        {
            try
            {
                if (blueprint == null || LauncherData.FromSave(blueprint) || !Autocannons.Is(__instance)) return;
                if (blueprint.Caliber == Autocannons.DefaultCalibreMm && blueprint.PropellantLength == Autocannons.DefaultPropellantMm) return;
                Plugin.Logger.LogInfo($"New autocannon: {blueprint.Caliber} x {blueprint.PropellantLength} mm -> {Autocannons.DefaultCalibreMm} x {Autocannons.DefaultPropellantMm} mm.");
                blueprint.Caliber = Autocannons.DefaultCalibreMm;
                blueprint.PropellantLength = Autocannons.DefaultPropellantMm;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon default calibre failed: {e.Message}"); }
        }
    }

    internal static class AutocannonUi
    {
        internal static bool SectionDrawn, FixedDrawn;
        private static bool expanded = true;
        private static AutocannonSettings active;
        private static CannonBlueprint activeBlueprint;
        private static Sprocket.Vehicles.AmmunitionStorage.ShellSlotBlueprint activeSlot;
        private static CannonEditor activeEditor;
        private static int activeGroup = -1;

        private static FloatProperty rpm, recoil;
        private static BoolProperty fluted, fixedGroup;
        private static StringProperty mechanismRow, maxRow, firesRow, groupsRow, impulseRow, capacityRow, sustainedRow, gapRow, beltRow;
        private static Il2CppSystem.Collections.Generic.List<string> styleOptions;
        private static EraChoice styleChoice;
        private static UnityEngine.Events.UnityAction<int> onStyle;
        private static Il2CppSystem.Action<bool> onExpand;
        private static Il2CppSystem.Object header;

        internal static void NewPass() { SectionDrawn = false; FixedDrawn = false; }

        private static void Bind(CannonEditor editor)
        {
            activeEditor = editor;
            activeBlueprint = editor.Component?.Blueprint;
            activeSlot = null;
            try { activeSlot = editor.Component?.ShellBlueprint; } catch { }
            active = LauncherData.AutocannonFor(activeBlueprint);
            Ensure();
        }

        /// <summary>The Autocannon section, drawn just before the gun dimensions.</summary>
        internal static void DrawSection(CannonEditor editor, DynamicGUILayout gui)
        {
            SectionDrawn = true;
            if (editor.Component?.Blueprint == null) return;
            Bind(editor);
            int groups = Autocannons.GroupCount(activeBlueprint);
            bool recoiling = active.Recoiling(groups);
            int max = AutocannonRules.MaxRpm(activeBlueprint, activeSlot, active);

            gui.BeginDropdown(header, expanded, onExpand);
            try
            {
                if (!expanded) return;
                mechanismRow.Value = recoiling ? "Recoiling" : "Fixed";
                gui.Readonly(mechanismRow);
                int nFixed = 0;
                for (int i = 0; i < groups; i++) if (active.IsFixed(i)) nFixed++;
                groupsRow.Value = $"{nFixed} fixed, {groups - nFixed} recoiling";
                gui.Readonly(groupsRow);
                rpm.SetLimits(AutocannonRules.MinRpm, Math.Max(AutocannonRules.MinRpm, max));
                gui.Float(rpm);
                if (recoiling) gui.Float(recoil);
                impulseRow.Value = $"{AutocannonRules.RecoilImpulse(activeBlueprint, activeSlot):0.#} N s";
                gui.Readonly(impulseRow);
                maxRow.Value = $"{max} rpm";
                gui.Readonly(maxRow);
                firesRow.Value = $"{AutocannonRules.EffectiveRpm(activeBlueprint, activeSlot, active)} rpm";
                gui.Readonly(firesRow);
                sustainedRow.Value = $"{AutocannonRules.SustainedRpm(activeBlueprint, activeSlot, active)} rpm";
                gui.Readonly(sustainedRow);
                gui.Bool(fluted);
                try
                {
                    int style = (int)Magazines.StyleOf(activeSlot);
                    gui.Dropdown("Magazine", styleChoice.Options(style), styleChoice.Position(style), onStyle, "");
                }
                catch (Exception e) { Plugin.Verb($"Magazine style list failed: {e.Message}"); }
                capacityRow.Value = MagazineSummary(editor);
                gui.Readonly(capacityRow);
                if (Magazines.StyleOf(activeSlot) == MagazineStyle.Belt) { beltRow.Value = BeltState(editor); gui.Readonly(beltRow); }
                else
                {
                    gapRow.Value = MagazineGap(editor);
                    gui.Readonly(gapRow);
                }
            }
            finally { gui.EndDropdown(); }
        }

        /// <summary>The selected barrel group's Fixed toggle.</summary>
        internal static void DrawFixed(CannonEditor editor, DynamicGUILayout gui)
        {
            FixedDrawn = true;
            int group = -1;
            try { group = editor.targetSegment != null ? editor.targetSegment.BarrelIndex : -1; } catch { }
            if (group < 0 || editor.Component?.Blueprint == null) return;
            Bind(editor);
            activeGroup = group;
            gui.Bool(fixedGroup);
        }

        private static void Ensure()
        {
            if (rpm != null) return;
            rpm = Number("Rate of fire", () => active.Rpm, v => active.Rpm = AutocannonSettings.RoundRpm(v),
                AutocannonRules.MinRpm, 2000f, AutocannonSettings.RpmStep, "0 'rpm'", redraw: true);
            recoil = Number("Recoil length", () => active.RecoilMm, v => active.RecoilMm = v,
                AutocannonSettings.MinRecoilMm, AutocannonSettings.MaxRecoilMm, 1f, "0 'mm'", redraw: true);
            fluted = Toggle("Fluted barrel", () => active.Fluted, v => { active.Fluted = v; try { if (activeBlueprint != null) activeBlueprint.physicalPropertiesDirty = true; } catch { } });
            fixedGroup = Toggle("Fixed", () => active.IsFixed(activeGroup), v => active.SetFixed(activeGroup, v));
            mechanismRow = new StringProperty("Mechanism", "", "");
            groupsRow = new StringProperty("Barrel groups", "", "");
            maxRow = new StringProperty("Max rate of fire", "", "");
            firesRow = new StringProperty("Fires at", "", "");
            sustainedRow = new StringProperty("Sustained fire rate", "", "");
            impulseRow = new StringProperty("Recoil impulse", "", "");
            capacityRow = new StringProperty("Magazine capacity", "", "");
            gapRow = new StringProperty("Magazine gap", "", "");
            beltRow = new StringProperty("Belt", "", "");
            styleChoice = new EraChoice(Magazines.StyleLabels, new[] { "mag.box", "mag.tray", "mag.drum", "mag.belt" });
            styleOptions = new Il2CppSystem.Collections.Generic.List<string>();
            foreach (var label in Magazines.StyleLabels) styleOptions.Add(label);
            onStyle = DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>(new Action<int>(i => { int v = styleChoice.Value(i); if (v >= 0) SetStyle(v); }));
            header = new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp("Autocannon"));
            onExpand = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => expanded = v));
        }

        private static void SetStyle(int style)
        {
            var slot = activeSlot;
            if (slot == null || style == (int)Magazines.StyleOf(slot)) return;
            RodData.SetMagazine(slot, style);
            try { slot.MarkModified(); } catch { }
            try { activeBlueprint?.MarkModified(); } catch { }
            Plugin.Verb($"Autocannon editor: magazine set to {Magazines.StyleLabels[Math.Clamp(style, 0, 3)]}.");
            RodUi.RebuildRacks("Magazine style change");
            RedrawWhenReleased();
        }

        /// <summary>Each ammo box's belt: fits with its round count, or why not.</summary>
        private static string BeltState(CannonEditor editor)
        {
            try
            {
                var cannon = editor.Component;
                var root = cannon?.VehicleRoot;
                if (root == null) return "-";
                var parts = new System.Collections.Generic.List<string>();
                foreach (var rack in root.GetComponentsInChildren<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>(true))
                {
                    if (rack == null || rack.ShellSizeBlueprintID != cannon.ShellSizeBlueprintID || !Magazines.IsMagazine(rack)) continue;
                    var belt = AmmoBelts.Of(rack);
                    parts.Add(belt == null ? "-" : belt.State);
                }
                return parts.Count == 0 ? "No ammo box" : string.Join("; ", parts);
            }
            catch { return "-"; }
        }

        /// <summary>Distance between the magazine and the breech, against the limit.</summary>
        private static string MagazineGap(CannonEditor editor)
        {
            try
            {
                var cannon = editor.Component;
                var root = cannon?.VehicleRoot;
                if (root == null) return "-";
                float best = float.NaN;
                foreach (var rack in root.GetComponentsInChildren<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>(true))
                {
                    if (rack == null || rack.ShellSizeBlueprintID != cannon.ShellSizeBlueprintID || !Magazines.IsMagazine(rack)) continue;
                    float gap = AutocannonFeed.GapMetres(cannon, rack);
                    if (!float.IsNaN(gap) && (float.IsNaN(best) || gap < best)) best = gap;
                }
                if (float.IsNaN(best)) return "-";
                float limit = AutocannonFeed.GapLimitMetres;
                return best <= limit ? $"{best * 100f:0.#} cm" : $"{best * 100f:0.#} cm (limit {limit * 100f:0.#} cm)";
            }
            catch { return "-"; }
        }

        /// <summary>"N rounds" of the gun's magazine, or why there is none.</summary>
        private static string MagazineSummary(CannonEditor editor)
        {
            try
            {
                var cannon = editor.Component;
                var root = cannon?.VehicleRoot;
                if (root == null) return "-";
                int found = 0;
                Magazines.Layout first = null;
                foreach (var rack in root.GetComponentsInChildren<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>(true))
                {
                    if (rack == null || rack.ShellSizeBlueprintID != cannon.ShellSizeBlueprintID || !Magazines.IsMagazine(rack)) continue;
                    found++;
                    first ??= Magazines.LayoutOf(rack);
                }
                if (found == 0) return "No magazine";
                if (first == null) return "-";
                return $"{first.Capacity} rounds" + (found > 1 ? $" ({found} magazines)" : "");
            }
            catch { return "-"; }
        }

        private static FloatProperty Number(string name, Func<float> get, Action<float> set, float min, float max, float step, string format, bool redraw)
        {
            var getter = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => active == null ? min : get()));
            var setter = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Change(() => set(v), redraw)));
            return new FloatProperty(name, getter, setter, min, max, step, format, null, "");
        }

        private static BoolProperty Toggle(string name, Func<bool> get, Action<bool> set) =>
            new BoolProperty(name,
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<bool>>(new Func<bool>(() => active != null && get())),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => Change(() => set(v), redraw: true))), "");

        private static void Change(Action apply, bool redraw)
        {
            if (active == null) return;
            try
            {
                string before = active.ToString();
                apply();
                active.Clamp();
                string after = active.ToString();
                if (before == after) return;
                activeBlueprint?.MarkModified();
                Plugin.Verb($"Autocannon editor: '{LauncherData.SafeName(activeBlueprint)}' set to {after}.");
                if (redraw) RedrawWhenReleased();
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon setting change failed: {e.Message}"); }
        }

        private static bool redrawPending;

        /// <summary>Redraw now, or once a held slider is let go (redrawing mid-drag breaks the drag).</summary>
        private static void RedrawWhenReleased()
        {
            bool held = false;
            try { held = UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false; } catch { }
            if (!held) { redrawPending = false; try { activeEditor?.RequestRedraw(); } catch { } }
            else redrawPending = true;
        }

        /// <summary>Every frame: a redraw held back for a drag.</summary>
        internal static void Tick()
        {
            if (!redrawPending) return;
            bool held = false;
            try { held = UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false; } catch { }
            if (held) return;
            redrawPending = false;
            try { if (activeEditor != null && !activeEditor.WasCollected) activeEditor.RequestRedraw(); } catch { }
        }
    }
}
