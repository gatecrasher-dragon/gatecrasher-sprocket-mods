using System;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Properties;
using Sprocket.UI;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Cannons.Editor;
using UnityEngine.Events;

namespace AmmoOverhaul
{
    /// <summary>
    /// Launcher editor panel. The Launcher reuses the cannon editor; this sets the Launcher's own
    /// calibre range (50-350 mm) on the shell slot's calibre slider whenever the panel is drawn.
    /// </summary>
    [HarmonyPatch(typeof(CannonEditor), nameof(CannonEditor.OnGUI))]
    internal static class LauncherCalibrePatch
    {
        internal const float MinCalibreMm = 50f, MaxCalibreMm = 350f;
        private static bool logged;

        private static void Prefix(CannonEditor __instance)
        {
            try
            {
                LauncherBuilderPatch.DrawnThisPass = false;
                Launchers.Describe(__instance.Component);
                if (!Launchers.Is(__instance.Component)) return;
                Launchers.NoteSlot(__instance.Component);
                var calibre = __instance.shellSlotProperties?.caliber;
                if (calibre == null) return;
                // Tech-tree limits come from delegates; the Launcher has fixed limits instead.
                calibre.getMin = null;
                calibre.getMax = null;
                calibre.getSoftMin = null;
                calibre.getSoftMax = null;
                if (calibre.min != MinCalibreMm || calibre.max != MaxCalibreMm)
                {
                    calibre.SetLimits(MinCalibreMm, MaxCalibreMm);
                    calibre.softMin = MinCalibreMm;
                    calibre.softMax = MaxCalibreMm;
                    if (!logged)
                    {
                        logged = true;
                        LauncherLog.Verb($"Editor: calibre range set to {MinCalibreMm:0}-{MaxCalibreMm:0} mm (was shown as {calibre.Min:0}-{calibre.Max:0}).");
                    }
                }
            }
            catch (Exception e)
            {
                LauncherLog.Error($"Calibre range failed: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Launcher builder: on a Launcher, the cannon editor's barrel section is replaced by the
    /// Launcher's own settings (guidance type, salvo, rows, ripple delay, tube or rail, propellant
    /// length, fire key). Number rows are the game's own float fields, so they take typed values.
    /// </summary>
    internal static class LauncherBuilderUi
    {
        private static bool expanded = true;
        private static LauncherSettings active;
        private static CannonBlueprint activeBlueprint;
        private static CannonEditor activeEditor;

        private static FloatProperty tubes, rows, ripple, propellant, angle;
        private static BoolProperty salvo;
        private static StringProperty layout, massRow, speedRow, rangeRow, penRow, steerRow, spreadRow;
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<string> guidanceOptions;
        private static UnityAction<int> onGuidance;
        private static EraChoice guidanceChoice;
        private static Il2CppSystem.Action<int> onStyle;
        private static Il2CppSystem.Action<bool> onExpand;
        private static Il2CppStringArray styleNames;
        private static Il2CppSystem.Object header;

        internal static void Draw(CannonEditor editor, DynamicGUILayout gui)
        {
            var blueprint = editor.Component?.Blueprint;
            if (blueprint == null) return;
            activeEditor = editor;
            activeBlueprint = blueprint;
            active = LauncherData.For(blueprint);
            Ensure();

            gui.BeginDropdown(header, expanded, onExpand);
            try
            {
                if (!expanded) return;
                gui.Dropdown("Guidance", guidanceChoice.Options((int)active.Guidance), guidanceChoice.Position((int)active.Guidance), onGuidance, null);
                gui.Float(tubes);
                rows.SetLimits(1f, Math.Max(1, active.Tubes));
                gui.Float(rows);
                int cols = active.PerRow, used = (active.EffectiveSalvo + cols - 1) / cols;
                layout.Value = active.EffectiveSalvo % cols == 0 ? $"{used} x {cols}" : $"{used} x {cols} (last row {active.EffectiveSalvo - (used - 1) * cols})";
                gui.Readonly(layout);
                gui.Bool(salvo);
                if (active.SalvoFire) gui.Float(ripple);
                if (active.Guidance != Guidance.Mclos && active.Guidance != Guidance.Tv) gui.TabGroup(onStyle, active.Rails ? 1 : 0, styleNames);
                propellant.SetLimits((float)Math.Ceiling(PropellantMm(LauncherSettings.MinPropellant)), (float)Math.Floor(PropellantMm(LauncherSettings.MaxPropellant)));
                gui.Float(propellant);
                gui.Float(angle);
                DrawFigures(gui, blueprint);
            }
            finally
            {
                gui.EndDropdown();
            }
        }

        /// <summary>The round's own figures (the cannon rows above describe a gun shell).</summary>
        private static void DrawFigures(DynamicGUILayout gui, CannonBlueprint blueprint)
        {
            float calibre = blueprint.Caliber / 1000f;
            if (calibre <= 0f) return;
            var spec = MissileSpec.For(active, calibre);
            var warhead = new MissileWarhead { Guidance = active.Guidance, Calibre = calibre, FillerSlider = 1f };
            massRow.Value = $"{spec.Mass:0.0} kg";
            gui.Readonly(massRow);
            speedRow.Value = $"{spec.MaxSpeed:0} m/s";
            gui.Readonly(speedRow);
            penRow.Value = $"{warhead.JetMm:0} mm";
            gui.Readonly(penRow);
            if (active.Guidance == Guidance.Rocket)
            {
                spreadRow.Value = $"{spec.Dispersion:0.00} deg";
                gui.Readonly(spreadRow);
            }
            else
            {
                rangeRow.Value = $"{spec.StatedRange:0} m";
                gui.Readonly(rangeRow);
                steerRow.Value = $"{spec.AccelCap:0.0} m/s2";
                gui.Readonly(steerRow);
            }
        }

        private static void Ensure()
        {
            if (tubes != null) return;
            tubes = Number("Tubes", () => active.Tubes, v => active.Tubes = (int)Math.Round(v), 1f, LauncherSettings.MaxSalvo, 1f, "0", redraw: true);
            rows = Number("Rows", () => active.LayoutRows, v =>
            {
                int r = (int)Math.Round(v);
                if (r == active.LayoutRows) return;
                active.Rows = r;
                active.RowsSet = true;
            }, 1f, LauncherSettings.MaxSalvo, 1f, "0", redraw: true);
            ripple = Number("Ripple delay", () => active.RippleDelay, v => active.RippleDelay = v, 0f, LauncherSettings.MaxRippleDelay, 0.05f, "0.00 s");
            // Millimetres, as the game's own shell row: the shell is 3 calibres plus this long.
            propellant = Number("Propellant length", () => PropellantMm(active.PropellantLength), v => active.PropellantLength = FromMm(v),
                1f, 10000f, 1f, "0 mm", redraw: true);
            angle = Number("Launch angle", () => active.LaunchAngle, v => active.LaunchAngle = (int)Math.Round(v),
                LauncherSettings.MinLaunchAngle, LauncherSettings.MaxLaunchAngle, 1f, "0'°'");
            salvo = new BoolProperty("Salvo",
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<bool>>(new Func<bool>(() => active != null && active.SalvoFire)),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => Change(s => s.SalvoFire = v, redraw: true))), "");
            layout = new StringProperty("Layout", "", "");
            massRow = new StringProperty("Round mass", "", "");
            speedRow = new StringProperty("Top speed", "", "");
            rangeRow = new StringProperty("Range", "", "");
            penRow = new StringProperty("Penetration", "", "");
            steerRow = new StringProperty("Steering", "", "");
            spreadRow = new StringProperty("Dispersion", "", "");
            header = new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp("Launcher"));
            guidanceOptions = GuiUtil.Options(GuidanceNames.Labels);
            guidanceChoice = new EraChoice(GuidanceNames.Labels, new[] { "guid.rocket", "guid.mclos", "guid.saclos", "guid.beam", "guid.tv" });
            styleNames = new Il2CppStringArray(new[] { "Tube", "Rail" });
            onGuidance = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                { int g = guidanceChoice.Value(i); if (g >= 0) Change(s => s.Guidance = (Guidance)g, redraw: true); }));
            onStyle = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<int>>(new Action<int>(i =>
                Change(s => s.Rails = i == 1, redraw: true)));
            onExpand = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => expanded = v));
        }
        private static float CalibreMm => activeBlueprint != null ? Math.Max(1f, (float)activeBlueprint.Caliber) : 100f;

        /// <summary>Shell propellant length in mm for a grain factor: round length - 3 calibres.</summary>
        private static float PropellantMm(float k)
        {
            if (active == null) return 0f;
            float cal = CalibreMm;
            return cal * (LauncherGeometry.BodyCalibres(active.Guidance) + LauncherGeometry.GrainCalibres(active.Guidance) * k) - 3f * cal;
        }

        private static float FromMm(float mm)
        {
            float cal = CalibreMm;
            float grain = Math.Max(0.01f, LauncherGeometry.GrainCalibres(active.Guidance));
            return (mm / cal + 3f - LauncherGeometry.BodyCalibres(active.Guidance)) / grain;
        }

        private static FloatProperty Number(string name, Func<float> get, Action<float> set, float min, float max, float step, string format, bool redraw = false)
        {
            var getter = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => active == null ? min : get()));
            var setter = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Change(_ => set(v), redraw)));
            return new FloatProperty(name, getter, setter, min, max, step, format, null, "");
        }

        private static bool redrawPending;

        /// <summary>
        /// Redrawing rebuilds the panel's fields; doing it while a slider is still held leaves the slider's end
        /// of drag with no edit to finish (the game logs an exception). A drag redraws once it is let go.
        /// </summary>
        private static void RedrawWhenReleased()
        {
            bool held = false;
            try { held = UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false; } catch { }
            if (!held) { redrawPending = false; activeEditor?.RequestRedraw(); }
            else redrawPending = true;
        }

        /// <summary>Every frame (from the Launcher ticker): a redraw held back for a drag.</summary>
        internal static void Tick()
        {
            if (!redrawPending) return;
            bool held = false;
            try { held = UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed ?? false; } catch { }
            if (held) return;
            redrawPending = false;
            try { if (activeEditor != null && !activeEditor.WasCollected) activeEditor.RequestRedraw(); } catch { }
        }

        private static void Change(Action<LauncherSettings> apply, bool redraw)
        {
            if (active == null) return;
            try
            {
                string before = active.ToString();
                apply(active);
                active.Clamp();
                string after = active.ToString();
                if (before == after) return;
                activeBlueprint?.MarkModified();
                LauncherLog.Verb($"Editor: '{LauncherData.SafeName(activeBlueprint)}' set to {after}.");
                if (redraw) RedrawWhenReleased();
            }
            catch (Exception e) { LauncherLog.Error($"Launcher setting change failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// CannonEditor.DrawBarrelProperties is inlined into OnGUI, which then calls DrawBarrelSegmentProperties
    /// once per barrel segment. On a Launcher the first segment call draws the Launcher section instead and
    /// every segment's own rows are skipped.
    /// </summary>
    [HarmonyPatch(typeof(CannonEditor), nameof(CannonEditor.DrawBarrelSegmentProperties))]
    internal static class LauncherBuilderPatch
    {
        internal static bool DrawnThisPass;
        private static bool logged;

        internal static void DrawFromHeader(CannonEditor editor, DynamicGUILayout gui)
        {
            try
            {
                DrawnThisPass = true;
                LauncherBuilderUi.Draw(editor, gui);
                if (!logged) { logged = true; LauncherLog.Info("Editor: Launcher section drawn before Gun dimensions."); }
            }
            catch (Exception e) { LauncherLog.Error($"Launcher section failed: {e.Message}"); }
        }

        private static bool Prefix(CannonEditor __instance, IGUILayout layout)
        {
            try
            {
                if (!Launchers.Is(__instance.Component)) return true;
                if (DrawnThisPass) return false;
                var gui = layout?.TryCast<DynamicGUILayout>();
                if (gui == null) return true;
                DrawnThisPass = true;
                LauncherBuilderUi.Draw(__instance, gui);
                if (!logged) { logged = true; LauncherLog.Info("Editor: Launcher section drawn in place of the barrel segment rows."); }
                return false;
            }
            catch (Exception e)
            {
                LauncherLog.Error($"Launcher builder section failed: {e.Message}");
                return true;
            }
        }
    }
}
