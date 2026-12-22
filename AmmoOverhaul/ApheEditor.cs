using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.AmmunitionStorage.Editor;
using Sprocket.VehicleDesigner.ArmourEditing;
using Sprocket.VehicleDesigner.UI;
using UnityEngine;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace AmmoOverhaul
{
    internal static class GuiUtil
    {
        internal static Il2CppGeneric.IReadOnlyList<string> Options(params string[] items)
        {
            var list = new Il2CppGeneric.List<string>();
            foreach (var s in items) list.Add(s);
            return new Il2CppGeneric.IReadOnlyList<string>(list.Pointer);
        }

        internal static string Or(string value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;
    }

    // ---------------------------------------------------------------------------------------
    // Rack editor: AP / APHE selector (vanilla ammo racks and projectile racks).
    // ---------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(AmmoRackProperties), nameof(AmmoRackProperties.OnRebuild))]
    internal static class RackPropertiesKindPatch
    {
        internal static readonly Dictionary<IntPtr, RackKind> Kinds = new();

        /// <summary>
        /// Vanilla fills the editor's Mass field with capacity x complete-round mass, computed on its
        /// own from calibre and propellant length (it ignores the component's real mass). Replace it
        /// with what the rack actually stores.
        /// </summary>
        private static void Postfix(AmmoRackProperties __instance, VehicleComponent component, int capacity)
        {
            try
            {
                var kind = RackKinds.Of(component);
                Kinds[__instance.Pointer] = kind;
                RackMixPanel.Capacity[__instance.Pointer] = capacity;

                var rack = __instance.Target;
                // Magazines and spare-magazine racks: SpareRackPanelRebuildPatch sets the mass.
                var rackComponent = component?.TryCast<AmmoRack>();
                if (rackComponent != null && MagazineSpares.Of(rackComponent) != null) RackMixPanel.Spare.Add(__instance.Pointer); else RackMixPanel.Spare.Remove(__instance.Pointer);
                if (kind == RackKind.Magazine || (rackComponent != null && MagazineSpares.Of(rackComponent) != null)) return;

                ShellSlotBlueprint slot = null;
                if (rack == null || !__instance.blueprintSource.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;
                int ammoKind = kind != RackKind.Charge ? AmmoCapacity.AmmoTypeOf(rack, slot) : AmmoKinds.AP;
                if (kind == RackKind.Vanilla && ammoKind == AmmoKinds.AP && NeckedCase.IsStandard(slot) && RackMix.MixOf(rack) == null) return; // vanilla rack, vanilla round: vanilla mass
                if (__instance.Mass != null)
                    __instance.Mass.Value = Math.Max(0, capacity) * RackMix.MeanPiece(kind, slot, rack, capacity, ammoKind);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Rack editor mass update failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(AmmoRackProperties), nameof(AmmoRackProperties.OnGUI))]
    internal static class RackAmmoTypeGuiPatch
    {
        private static readonly Dictionary<IntPtr, UnityAction<int>> actions = new();
        private static readonly Dictionary<IntPtr, UnityAction<int>> launcherActions = new();

        private static void Postfix(AmmoRackProperties __instance, IGUILayout layout)
        {
            try
            {
                if (RackPropertiesKindPatch.Kinds.TryGetValue(__instance.Pointer, out var kind) && kind == RackKind.Charge)
                    return; // charges have no projectile type

                var rack = __instance.Target;
                var source = __instance.blueprintSource;
                if (rack == null || source == null) return;
                ShellSlotBlueprint slot = null;
                if (!source.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;

                var apheEntry = ApheShells.EnsureAphe(slot);
                if (apheEntry == null) return;

                var text = __instance.text;
                if (Launchers.Slots.Contains(slot.Pointer))
                {
                    // Launcher crates: the Launcher's own warheads only (tandem for guided missiles).
                    bool guided = Launchers.SlotIsGuided(slot.Pointer);
                    bool tandem = LauncherWarheads.IsTandemGuid(rack.ShellTypeGuid);
                    int current = tandem ? 2 : AmmoKinds.OfGuid(rack.ShellTypeGuid) == AmmoKinds.HE ? 0 :
                                  AmmoKinds.OfGuid(rack.ShellTypeGuid) == AmmoKinds.HEAT ? 1 : -1;
                    if (current < 0 || (current == 2 && !guided))
                    {
                        SelectLauncher(__instance, 1);
                        current = 1;
                    }
                    if (!launcherActions.TryGetValue(__instance.Pointer, out var onLauncher))
                    {
                        var p = __instance;
                        onLauncher = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                        {
                            var offered = LauncherOffered(p);
                            if (i >= 0 && i < offered.Count) SelectLauncher(p, offered[i]);
                        }));
                        launcherActions[__instance.Pointer] = onLauncher;
                    }
                    var offeredW = LauncherOffered(__instance);
                    var options = GuiUtil.Options(offeredW.ConvertAll(w => WarheadNames[w]).ToArray());
                    new IGUIElementDrawer(layout.Pointer).Dropdown(GuiUtil.Or(text?.Type, "Ammo type"), options, Math.Max(0, offeredW.IndexOf(current)), onLauncher, null);
                    return;
                }
                string apName = GuiUtil.Or(text?.AP, "AP");
                string apheName = GuiUtil.Or(text?.APHE, "APHE");
                int selected = AmmoKinds.OfGuid(rack.ShellTypeGuid);

                if (!actions.TryGetValue(__instance.Pointer, out var onSelect))
                {
                    var props = __instance;
                    onSelect = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                    {
                        // The dropdown lists the offered types: map its position back to the type.
                        int cur = -1; try { cur = AmmoKinds.OfGuid(props.Target.ShellTypeGuid); } catch { }
                        var offered = AmmoKinds.Offered(cur);
                        if (i >= 0 && i < offered.Count) Select(props, offered[i]);
                    }));
                    actions[__instance.Pointer] = onSelect;
                }

                // The ammo types invented by the design's era (and the rack's own), in AmmoKinds order; AP and APHE keep the game's names.
                var offeredKinds = AmmoKinds.Offered(selected);
                var labels = offeredKinds.ConvertAll(k => k == AmmoKinds.AP ? apName : k == AmmoKinds.APHE ? apheName : AmmoKinds.Label(k)).ToArray();
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Dropdown(GuiUtil.Or(text?.Type, "Ammo type"), GuiUtil.Options(labels), Math.Max(0, offeredKinds.IndexOf(selected)), onSelect, null);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Ammo type selector failed: {e}");
            }
        }

        private static readonly string[] WarheadNames = { "HE", "HEAT", "Tandem" };
        private static readonly string[] WarheadKeys = { "warhead.he", "warhead.heat", "warhead.tandem" };

        /// <summary>The crate's warheads to offer: those invented by the design's era (tandem for guided launchers), plus its own.</summary>
        private static System.Collections.Generic.List<int> LauncherOffered(AmmoRackProperties props)
        {
            int current = -1;
            bool guided = false;
            try
            {
                var rack = props.Target;
                ShellSlotBlueprint slot = null;
                if (rack != null && props.blueprintSource.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) && slot != null) guided = Launchers.SlotIsGuided(slot.Pointer);
                if (rack != null) current = LauncherWarheads.IsTandemGuid(rack.ShellTypeGuid) ? 2 : AmmoKinds.OfGuid(rack.ShellTypeGuid) == AmmoKinds.HE ? 0 : 1;
            }
            catch { }
            var list = new System.Collections.Generic.List<int>();
            for (int w = 0; w < (guided ? 3 : 2); w++) if (w == current || Gatecrasher.Shared.TechDates.Available(WarheadKeys[w])) list.Add(w);
            if (list.Count == 0) list.Add(Math.Max(0, current));
            return list;
        }

        /// <summary>Launcher crate choice: 0 = HE, 1 = HEAT, 2 = tandem.</summary>
        private static void SelectLauncher(AmmoRackProperties props, int index)
        {
            if (index != 2) { Select(props, index == 0 ? AmmoKinds.HE : AmmoKinds.HEAT); return; }
            try
            {
                var rack = props.Target;
                ShellSlotBlueprint slot = null;
                if (rack == null || !props.blueprintSource.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;
                var entry = LauncherWarheads.TandemEntry(slot);
                if (entry == null) return;
                rack.ShellTypeGuid = entry.ProjectileTypeGuid;
                rack.MarkModified();
                LauncherLog.Verb($"Launcher crate ammo type set to tandem ({entry.ProjectileTypeGuid}).");
            }
            catch (Exception e) { LauncherLog.Error($"Setting tandem failed: {e.Message}"); }
        }

        private static void Select(AmmoRackProperties props, int index)
        {
            try
            {
                var rack = props.Target;
                ShellSlotBlueprint slot = null;
                if (rack == null || !props.blueprintSource.TryGetBlueprint(rack.ShellSlotBlueprintID, out slot) || slot == null) return;
                var entry = AmmoKinds.Entry(slot, Math.Clamp(index, 0, AmmoKinds.Labels.Length - 1));
                if (entry == null) return;
                rack.ShellTypeGuid = entry.ProjectileTypeGuid;
                rack.MarkModified();
                Plugin.Verb($"Rack ammo type set to {AmmoKinds.Label(index)} ({entry.ProjectileTypeGuid}).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Setting ammo type failed: {e}");
            }
        }
    }

    // ---------------------------------------------------------------------------------------
    // Armour overlay: AP / APHE test mode.
    // ---------------------------------------------------------------------------------------

    internal static class ApheOverlay
    {
        internal static int Mode; // AmmoKinds: 0 = AP, 1 = APHE, 2 = HE
        /// <summary>The overlay's test penetrator from its last simulation (HE needs it to set its penetration).</summary>
        internal static float LastMass, LastDiameter, LastSpeed;
        internal static readonly List<IPenetrationSimulation> FragmentSims = new();
        /// <summary>The game's own (centre line) test shot when an edge contact replaced it; drawn faintly.</summary>
        internal static IPenetrationSimulation GhostSim;
        internal static IntPtr ComputedFor;
        internal static int ComputedMode = -1;
        internal static string Result = "";
        internal static ArmourOverlayConfig LastConfig;
        internal static UnityAction<int> OnModeSelected;

        internal static void Clear()
        {
            FragmentSims.Clear();
            ComputedFor = IntPtr.Zero;
            ComputedMode = -1;
        }

        internal static void SetResult(string text)
        {
            if (Result == text) return;
            Result = text;
            try { if (LastConfig != null) LastConfig.GUIRedrawRequired = true; } catch { }
            Panel.Redraw();
        }
    }

    [HarmonyPatch(typeof(ArmourOverlayConfig), nameof(ArmourOverlayConfig.Draw))]
    internal static class ArmourOverlayConfigPatch
    {
        internal static Il2CppSystem.Action<int> onMode;
        internal static Il2CppStringArray modeNames;

        /// <summary>
        /// Penetration simulator: the thickness range sliders and the vanilla test shell are replaced by the
        /// threat panel (colours follow the threat); only the Normal / Effective switch is kept here.
        /// </summary>
        private static bool Prefix(ArmourOverlayConfig __instance, IGUILayout drawer)
        {
            try
            {
                ApheOverlay.LastConfig = __instance;
                var gui = new IGUIElementDrawer(drawer.Pointer);
                if (onMode == null)
                {
                    modeNames = new Il2CppStringArray(new[] { "Normal", "Effective" });
                    onMode = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<int>>(new Action<int>(i =>
                    {
                        try
                        {
                            var cfg = ApheOverlay.LastConfig;
                            if (cfg == null) return;
                            cfg.SetThicknessMode(i == 1 ? (int)ArmourOverlayConfig.ThicknessMode.Effective : (int)ArmourOverlayConfig.ThicknessMode.Absolute);
                            cfg.GUIRedrawRequired = true;
                            PenSim.Changed();
                        }
                        catch (Exception e) { Plugin.Verb($"Thickness mode change failed: {e.Message}"); }
                    }));
                }
                var layout = new DynamicGUI.DynamicGUILayout(drawer.Pointer);
                if (Panel.NeedsFallback) Panel.Draw(layout); // the Normal / Effective switch and the shot log are part of the panel
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Penetration simulator settings failed, showing the game's: {e.Message}");
                return true;
            }
        }

        private static void PostfixUnused(ArmourOverlayConfig __instance, IGUILayout drawer)
        {
            try
            {
                ApheOverlay.LastConfig = __instance;
                if (ApheOverlay.OnModeSelected == null)
                {
                    ApheOverlay.OnModeSelected = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                    {
                        ApheOverlay.Mode = i;
                        ApheOverlay.Clear();
                        ApheOverlay.SetResult("");
                        try
                        {
                            var cfg = ApheOverlay.LastConfig;
                            if (cfg != null)
                            {
                                cfg.overlay.RedrawRequired = true;
                                cfg.GUIRedrawRequired = true;
                            }
                        }
                        catch { }
                    }));
                }

                var gui = new IGUIElementDrawer(drawer.Pointer);
                gui.Dropdown("Shell type", GuiUtil.Options(AmmoKinds.Labels), ApheOverlay.Mode, ApheOverlay.OnModeSelected,
                    "Test shell for the penetration preview. APHE adds the fuze delay, detonation and fragments " +
                    "(values from the [APHE] config section). HE has a fixed kinetic penetration, bursts on contact " +
                    "or just behind a plate it punches through (values from the [HE] section). HEAT bursts outside the first " +
                    "armour it meets and its jet fragments do the damage, or it ricochets at steep angles ([HEAT] section).");
                if (!string.IsNullOrEmpty(ApheOverlay.Result))
                {
                    int lines = 1;
                    foreach (var line in ApheOverlay.Result.Split('\n')) lines += 1 + line.Length / 70;
                    gui.InfoField(ApheOverlay.Result, Math.Clamp(lines, 2, 10));
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Armour overlay shell selector failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(ArmourOverlayPointerOperator), nameof(ArmourOverlayPointerOperator.Update))]
    internal static class ArmourOverlayUpdatePatch
    {
        /// <summary>
        /// AP mode tests the buffed AP round; APHE uses the unmodified constant; HE uses the constant
        /// that gives its fixed kinetic penetration for the overlay's test penetrator.
        /// </summary>
        private static void Prefix(ArmourOverlayPointerOperator __instance, out ushort __state)
        {
            __state = __instance.penetratorConstant;
            SimRules.Begin(ApheOverlay.Mode); // HEAT angles, cap normalisation, special armour in the preview too
            if (KineticRule.Applies(ApheOverlay.Mode) && ApheOverlay.Mode != AmmoKinds.HE)
            {
                // The overlay's test round, as this type: its de Marre constant (type K, default filler share, APCR core).
                int mode = ApheOverlay.Mode;
                float m = ApheOverlay.LastMass > 0f ? ApheOverlay.LastMass : 1f, d = ApheOverlay.LastDiameter > 0f ? ApheOverlay.LastDiameter : 0.05f;
                __instance.penetratorConstant = KineticRule.Constant(__state,
                    KineticRule.Scale(mode, d * 1000f, m, KineticRule.FillerFraction(mode, m, d, 1f)));
            }
            else if ((ApheOverlay.Mode == AmmoKinds.HE || AmmoKinds.IsHeat(ApheOverlay.Mode)) && ApheOverlay.LastMass > 0f)
            {
                try
                {
                    float target = AmmoKinds.IsHeat(ApheOverlay.Mode)
                        ? Math.Max(0.01f, HeatConfig.KineticPenetrationMm.Value)
                        : HeConfig.PenetrationMm(ApheOverlay.LastMass, ApheOverlay.LastDiameter, ApheOverlay.LastSpeed);
                    ushort he = HeConfig.ConstantForTarget(ApheOverlay.LastDiameter, ApheOverlay.LastMass,
                        ApheOverlay.LastSpeed, __state, target);
                    __instance.penetratorConstant = he;
                    if (he != lastLogged)
                    {
                        lastLogged = he;
                        float check = HeConfig.Penetration(ApheOverlay.LastDiameter, ApheOverlay.LastMass, ApheOverlay.LastSpeed, he);
                        Plugin.Verb($"{AmmoKinds.Label(ApheOverlay.Mode)} overlay: test penetrator {ApheOverlay.LastMass:0.##} kg, {ApheOverlay.LastDiameter * 1000f:0} mm, " +
                                    $"{ApheOverlay.LastSpeed:0} m/s; constant {__state} -> {he} for {target:0.#} mm (game formula {check:0.#} mm).");
                    }
                }
                catch { }
            }
            SpallDetour.Active = !AmmoKinds.IsKinetic(ApheOverlay.Mode); // explosive shells: halved spall from the kinetic hit
        }

        private static ushort lastLogged;

        private static void Postfix(ArmourOverlayPointerOperator __instance, Sprocket.PointerOperators.IPointerOperatorContext context, ushort __state)
        {
            try { PostfixInner(__instance, context, __state); }
            finally { SimRules.End(); }
        }

        private static void PostfixInner(ArmourOverlayPointerOperator __instance, Sprocket.PointerOperators.IPointerOperatorContext context, ushort __state)
        {
            __instance.penetratorConstant = __state;
            SpallDetour.Active = false;
            try
            {
                // Slow-motion replay: a click fires a test shot; while one is shown the hover preview is idle.
                var hover = __instance.visualizedSim;
                if (hover != null && hover.Pointer == ReplacedSim) hover = ApheOverlay.GhostSim;
                try { PenReplay.Update(__instance, context, hover, __state); }
                catch (Exception e) { Plugin.Logger.LogError($"Penetration replay update failed: {e}"); }
                // The penetration simulator (and its replay) replaces the game's ray preview: none of its extra work either.
                if (PenReplay.Active || PenSim.Active)
                {
                    if (ApheOverlay.FragmentSims.Count > 0) ApheOverlay.FragmentSims.Clear();
                    ApheOverlay.GhostSim = null;
                    return;
                }
            }
            catch { }
            try
            {
                try
                {
                    var current = __instance.visualizedSim;
                    if (current != null && current.Pointer != ReplacedSim) // the game's own test shot only
                    {
                        var pen = new PenetrationSimulation(current.Pointer).Penetrator;
                        ApheOverlay.LastMass = pen.Mass;
                        ApheOverlay.LastDiameter = pen.Diameter;
                        ApheOverlay.LastSpeed = pen.Velocity.magnitude;
                    }
                }
                catch { }

                var sim = __instance.visualizedSim;
                IntPtr key = sim?.Pointer ?? IntPtr.Zero;
                if (key == ApheOverlay.ComputedFor && ApheOverlay.ComputedMode == ApheOverlay.Mode) return;
                ApheOverlay.Clear();
                ApheOverlay.GhostSim = null;
                ApheOverlay.ComputedFor = key;
                ApheOverlay.ComputedMode = ApheOverlay.Mode;
                if (sim == null) { ApheOverlay.SetResult(""); return; }

                // Volumetric shells: an edge contact replaces the drawn test shot, as in battle.
                string edgeText = "";
                Vector3? heatAxis = null;
                try
                {
                    var replaced = OverlayEdge(__instance, sim, out edgeText, out heatAxis);
                    if (replaced != null)
                    {
                        ApheOverlay.GhostSim = sim; // the game's own shot, drawn faintly
                        sim = replaced;
                        __instance.visualizedSim = replaced;
                        ApheOverlay.ComputedFor = replaced.Pointer;
                        ReplacedSim = replaced.Pointer;
                    }
                }
                catch (Exception e) { Plugin.Verb($"Overlay edge contact failed: {e.Message}"); }

                if (AmmoKinds.IsKinetic(ApheOverlay.Mode))
                {
                    ApheOverlay.SetResult(edgeText);
                    MarkRedraw(__instance);
                    return;
                }

                if (AmmoKinds.IsHeat(ApheOverlay.Mode))
                {
                    HeatOverlay(__instance, sim, heatAxis, edgeText);
                    return;
                }

                var w = AmmoKinds.WarheadOf(ApheOverlay.Mode) ?? Warhead.Aphe;
                Plugin.Verb($"{w.Label} overlay: analysing penetration path.");
                var penetrator = new PenetrationSimulation(sim.Pointer).Penetrator;
                float shellMass = penetrator.Mass * AmmoKinds.MassMultiplier(ApheOverlay.Mode);
                string kinetic = ApheOverlay.Mode == AmmoKinds.HE ? $", kinetic penetration {HeConfig.PenetrationMm(penetrator.Mass, penetrator.Diameter, penetrator.Velocity.magnitude):0.#} mm" : "";
                var plan = ApheDetonation.Analyse(sim, penetrator.Velocity, penetrator.Velocity.magnitude, w);
                string edgeLine = string.IsNullOrEmpty(edgeText) ? "" : edgeText + "\n";
                if (!plan.Armed)
                {
                    ApheOverlay.SetResult($"{edgeLine}{w.Label}{kinetic}: {plan.Note}.");
                    MarkRedraw(__instance);
                    return;
                }

                // Draw the shell path only up to the detonation point.
                if (plan.CutSegment >= 0)
                {
                    try { SimInterop.TrimForDisplay(sim, plan.PathFragments, plan.CutSegment, plan.CutFraction); }
                    catch (Exception e) { Plugin.Verb($"{w.Label} overlay: path trim failed: {e.Message}"); }
                }

                var fragments = ApheDetonation.Fragments(plan, shellMass, new System.Random(1234), out float fillerKg, out float burst, w, penetrator.Diameter);
                Plugin.Verb($"{w.Label} overlay: {plan.Note}; simulating {fragments.Count} fragments.");
                var structure = __instance.structure?.DamageModel;
                int hits = 0;
                if (structure != null)
                {
                    foreach (var info in fragments)
                    {
                        var fragSim = ApheDetonation.TraceFragment(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), info, w, out _);
                        if (fragSim == null) continue;
                        ApheOverlay.FragmentSims.Add(fragSim);
                        if (fragSim.Hit) hits++;
                    }
                }

                float power = w.Power(fillerKg);
                ApheOverlay.SetResult(
                    $"{edgeLine}{w.Label} {shellMass:0.##} kg, filler {fillerKg * 1000f:0.##} g, power {power:0}, overpressure {w.OverpressureMm(fillerKg):0.0} mm{kinetic}\n" +
                    $"{plan.Note}\n" +
                    $"Armour on path {plan.ArmourMm:0.#} mm, shell {plan.Speed:0} m/s at burst\n" +
                    $"{fragments.Count} fragments at +{burst:0} m/s, {hits} struck something");
                MarkRedraw(__instance);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Explosive shell overlay simulation failed: {e}");
                ApheOverlay.Mode = 0;
                ApheOverlay.Clear();
            }
        }

        /// <summary>
        /// HEAT preview: the shell bursts just outside the first armour surface on its path (the drawn
        /// shell path ends there) unless the impact angle makes it ricochet for certain; the jet
        /// fragments are simulated and drawn like APHE fragments. Angles in between show the chance.
        /// </summary>
        private static string lastHeatDebug;

        /// <summary>The test shot the overlay put in place of the game's (so it is not re-processed).</summary>
        internal static IntPtr ReplacedSim;

        /// <summary>
        /// The volumetric shell check for the overlay's test shot, mirroring battle: the same rim rays
        /// (as straight probes through the design), the same edge-contact model (deterministic: the more
        /// likely outcome is shown) and the same effects. Returns the replacement simulation, or null
        /// when the test shot's centre line already makes the first contact.
        /// </summary>
        private static IPenetrationSimulation OverlayEdge(ArmourOverlayPointerOperator op, IPenetrationSimulation sim,
            out string text, out Vector3? heatAxisFace)
        {
            text = "";
            heatAxisFace = null;
            if (!ShellVolume.Enabled.Value) return null;
            var structure = op.structure?.DamageModel;
            if (structure == null) return null;
            PenetratorInfo pen = new PenetrationSimulation(sim.Pointer).Penetrator;
            float calibre = pen.Diameter;
            if (calibre * 1000f < ShellVolume.MinCalibreMm.Value || pen.Velocity.sqrMagnitude < 1e-6f) return null;
            float radius = calibre * 0.5f * Math.Max(0f, ShellVolume.WidthMultiplier.Value);
            if (radius <= 0f) return null;
            Vector3 dir = pen.Velocity.normalized;
            Vector3 start = pen.Position;
            Func<PenetratorInfo, IPenetrationSimulation> penetrate = pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default);
            Func<Vector3, float> probe = lateral =>
            {
                var s = HeatContact.Probe(penetrate, start + lateral, dir);
                return s.Found ? Vector3.Dot(s.Point - start, dir) : float.PositiveInfinity;
            };

            // Rim rays, exactly as in battle.
            float centre = probe(Vector3.zero);
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(dir, u).normalized;
            int rays = Math.Clamp(ShellVolume.EdgeRays.Value, 4, 16);
            float best = float.PositiveInfinity;
            Vector3 bestOffset = Vector3.zero;
            for (int i = 0; i < rays; i++)
            {
                float a = i * (2f * Mathf.PI / rays);
                Vector3 offset = (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * radius;
                float d = probe(offset);
                if (d < best) { best = d; bestOffset = offset; }
            }
            float tolerance = Math.Max(0f, ShellVolume.DepthToleranceCalibres.Value) * calibre;
            if (!(best < float.PositiveInfinity && best + tolerance < centre)) return null;

            var edge = EdgeContact.Evaluate(probe, dir, radius, best, calibre, ApheOverlay.Mode, null);
            text = edge.Outcome == EdgeContact.Kind.None ? "Edge contact: caught on the rim." : edge.Describe();
            if (edge.Outcome != EdgeContact.Kind.Glance && edge.Outcome != EdgeContact.Kind.None && !AmmoKinds.IsHeat(ApheOverlay.Mode))
                text += $" Shown on the contact line, {edge.Offset.magnitude * 1000f:0} mm off the centre line.";
            if (edge.Outcome == EdgeContact.Kind.Glance && edge.CatchChance > 0f)
                text += $" (Caught instead {edge.CatchChance * 100f:0}% of the time.)";

            Vector3 position = pen.Position, velocity = pen.Velocity;
            ushort constant = pen.PenetratorConstant;
            if (edge.Outcome == EdgeContact.Kind.Glance)
            {
                float speed0 = pen.Velocity.magnitude;
                float penMm = AmmoKinds.IsRod(ApheOverlay.Mode) ? PenSim.RodSpec(ApheOverlay.Mode).PenetrationMm(speed0)
                    : GamePen.Mm(pen.Diameter, pen.Mass, speed0, pen.PenetratorConstant);
                var clip = EdgeContact.MeasureClip(SimRules.As(SimRole.Probe, penetrate), start, dir, edge, radius, penMm);
                edge.GlanceSpeedFactor = clip.SpeedFactor;
                edge.ClipVolumeCm3 = clip.VolumeM3 * 1e6f;
                edge.ClipFragments = EdgeContact.ClipFragments(clip, dir, speed0 * clip.SpeedFactor, new System.Random(1)).Count;
                text = edge.Describe() + (edge.CatchChance > 0f ? $" (Caught instead {edge.CatchChance * 100f:0}% of the time.)" : "");
                position = start + dir * best + edge.GlanceShift;
                velocity = edge.GlanceDirection * (pen.Velocity.magnitude * edge.GlanceSpeedFactor);
                constant = EdgeContact.ScaleConstant(constant, edge.TumbleMultiplier);
            }
            else
            {
                Vector3 line = edge.Outcome == EdgeContact.Kind.None ? bestOffset : edge.Offset;
                position = start + line;
                if (!AmmoKinds.IsHeat(ApheOverlay.Mode))
                    constant = EdgeContact.ScaleConstant(constant, edge.PenetrationMultiplier);
                else
                    heatAxisFace = start + dir * best; // the burst point on the shell's axis
            }
            var shot = new PenetratorInfo(pen.Mass, pen.Diameter, pen.Density, pen.MaxNormalizationAngle, constant, position, velocity);
            try { UnityEngine.Random.InitState(ArmourOverlayPointerOperator.seed); } catch { } // stable spall, as the game's own preview
            var replacement = penetrate(shot);
            if (replacement == null) return null;
            Plugin.Verb($"Overlay edge contact ({AmmoKinds.Label(ApheOverlay.Mode)}): {text}");
            return replacement;
        }

        private static void HeatOverlay(ArmourOverlayPointerOperator op, IPenetrationSimulation sim, Vector3? edgeAxisFace = null, string edgeText = "")
        {
            var penetrator = new PenetrationSimulation(sim.Pointer).Penetrator;
            float calibre = penetrator.Diameter;
            Vector3 dir = penetrator.Velocity.sqrMagnitude > 1e-6f ? penetrator.Velocity.normalized : Vector3.forward;
            var surface = HeatContact.Find(sim);
            float filler = HeatConfig.FillerKg(calibre);
            bool fs = ApheOverlay.Mode == AmmoKinds.HEATFS;
            float jetMm = fs ? RodConfig.HeatFsPenetrationMm(calibre) : HeatConfig.ChemicalPenetrationMm(calibre);
            string head = (string.IsNullOrEmpty(edgeText) ? "" : edgeText + "\n") +
                          $"{(fs ? "HEAT-FS" : "HEAT")} {calibre * 1000f:0} mm: filler {filler * 1000f:0} g, chemical penetration {jetMm:0} mm " +
                          $"({jetMm * HeatConfig.Falloff(1f):0} mm after 1 m)";

            bool knownAngle;
            float angle;
            Vector3 face;
            if (edgeAxisFace.HasValue)
            {
                // Edge contact: the fuze fires on the edge; the jet forms on the shell's axis (no ricochet roll).
                knownAngle = false;
                angle = 0f;
                face = edgeAxisFace.Value;
            }
            else
            {
                var structureForProbe = op.structure?.DamageModel;
                Vector3 probeStart = surface.Found ? surface.Point - dir * 0.5f : penetrator.Position;
                var probe = structureForProbe == null ? new HeatContact.Surface { Segment = -1, Debug = "no structure" }
                    : HeatContact.Measure(pi => structureForProbe.Penetrate(ref pi, PenetrationSimulationOptions.Default), probeStart, dir);
                if (!surface.Found && !probe.Found)
                {
                    ApheOverlay.SetResult($"{head}\nThe shell does not reach any armour.");
                    MarkRedraw(op);
                    return;
                }

                // Angle from measuring the plate itself (world space), as in battle.
                knownAngle = probe.HasAngle;
                angle = probe.HasAngle ? probe.AngleDeg : 0f;
                face = probe.Found ? probe.Point : surface.Point;
                string debug = probe.Debug;
                if (debug != lastHeatDebug) { lastHeatDebug = debug; Plugin.Verb($"HEAT overlay impact angle: {debug}."); }
            }
            float chance = edgeAxisFace.HasValue ? 0f : fs ? RodConfig.HeatFsRicochetChance(angle) : HeatConfig.RicochetChance(angle);
            string angleText = edgeAxisFace.HasValue ? "an edge (jet on the shell's axis)" : knownAngle ? $"{angle:0.#} deg" : "unknown angle";
            if (chance >= 1f)
            {
                ApheOverlay.SetResult($"{head}\nRicochets at {angleText} (100%): no burst.");
                MarkRedraw(op);
                return;
            }

            if (surface.Found && surface.Segment >= 0)
            {
                var path = HeatContact.Path(sim);
                try { SimInterop.TrimForDisplay(sim, path, surface.Segment, 0f); }
                catch (Exception e) { Plugin.Verb($"HEAT overlay: path trim failed: {e.Message}"); }
            }

            var jet = HeatJet.Make(face - dir * 0.003f, dir, calibre, new System.Random(1234), 1f, fs);
            var structure = op.structure?.DamageModel;
            int hits = 0;
            float reach = 0f;
            if (structure != null)
            {
                foreach (var info in jet.Fragments)
                {
                    var fragSim = HeatJet.Trace(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), info, out float r);
                    if (fragSim == null) continue;
                    ApheOverlay.FragmentSims.Add(fragSim);
                    if (fragSim.Hit) { hits++; reach = Math.Max(reach, r); }
                }
            }
            string ricochet = chance > 0f ? $"{chance * 100f:0}% ricochet chance" : "no ricochet";
            ApheOverlay.SetResult(
                $"{head}\n" +
                $"Bursts outside the armour at {angleText} ({ricochet}), overpressure {HeatConfig.OverpressureMm(filler):0.0} mm\n" +
                $"{jet.Fragments.Count} jet fragments in a {HeatConfig.JetConeDeg.Value:0.#} deg cone, {hits} struck something, " +
                $"deepest reach {reach:0.00} m");
            Plugin.Verb($"HEAT overlay: burst at {angleText}, {hits}/{jet.Fragments.Count} jet fragments hit, reach {reach:0.00} m.");
            MarkRedraw(op);
        }

        private static void MarkRedraw(ArmourOverlayPointerOperator op)
        {
            try { ApheOverlay.LastConfig.overlay.RedrawRequired = true; } catch { }
        }
    }

    [HarmonyPatch(typeof(ArmourOverlayPointerOperator), nameof(ArmourOverlayPointerOperator.Clear))]
    internal static class ArmourOverlayClearPatch
    {
        private static void Postfix() => ApheOverlay.Clear();
    }

    /// <summary>
    /// After the replay changes the vehicle's look (overlay re-applied), the editor stops routing
    /// redraws to the simulator's pointer operator until the mouse moves, though it keeps redrawing.
    /// So the replay also draws from the editor's own gizmo pass when the operator did not draw it,
    /// but only while the armour overlay is the applied view. (Hook target checked: normal prologue.)
    /// </summary>
    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.VehicleEditor), nameof(Sprocket.VehicleDesigner.VehicleEditor.DrawGizmos))]
    internal static class EditorReplayDrawPatch
    {
        private static bool logged;

        private static void Postfix(Sprocket.GizmoRendering.IGizmoDrawer drawer)
        {
            if (!PenReplay.Active || ReplayCanvas.Ok || PenReplay.DrawnFrame == Time.frameCount || !PenReplay.ArmourViewApplied()) return;
            PenReplay.NoteDraw();
            PenReplay.DrawnFrame = Time.frameCount;
            if (!logged) { logged = true; Plugin.Verb("Penetration replay: drawing from the editor's gizmo pass."); }
            try { PenReplay.Draw(drawer); }
            catch (Exception e) { Plugin.Logger.LogError($"Penetration replay drawing failed: {e}"); }
        }
    }

    [HarmonyPatch(typeof(ArmourOverlayPointerOperator), nameof(ArmourOverlayPointerOperator.DrawGizmos))]
    internal static class ArmourOverlayDrawPatch
    {
        /// <summary>While a replay is shown it replaces the game's own preview drawing.</summary>
        private static bool Prefix(Sprocket.GizmoRendering.IGizmoDrawer gizmos)
        {
            PenReplay.NoteDraw(gizmos);
            if (!PenReplay.Active) return !PenSim.Active; // the simulator open: the game's ray preview is never drawn
            if (ReplayCanvas.Ok) return false; // drawn by the replay's own renderer; keep the game's gizmos empty
            PenReplay.DrawnFrame = Time.frameCount;
            try { PenReplay.Draw(gizmos); }
            catch (Exception e) { Plugin.Logger.LogError($"Penetration replay drawing failed: {e}"); }
            return false;
        }

        private static void Postfix(ArmourOverlayPointerOperator __instance, Sprocket.GizmoRendering.IGizmoDrawer gizmos)
        {
            if (PenReplay.Active || PenSim.Active) return;
            var ghost = ApheOverlay.GhostSim;
            if (ApheOverlay.FragmentSims.Count == 0 && ghost == null) return;
            try
            {
                var drawer = __instance.visualizationDrawer;
                if (drawer == null) return;
                var saved = drawer.SimToWorldSpace;
                var savedDrawer = drawer.Drawer;
                drawer.Drawer = gizmos;
                var visualizer = new IPenetrationSimVisualizer(drawer.Pointer);
                foreach (var sim in ApheOverlay.FragmentSims)
                {
                    sim.GetSimToWorldSpaceMatrix(out Matrix4x4 m);
                    drawer.SimToWorldSpace = m;
                    sim.Visualize(visualizer);
                }
                if (ghost != null)
                {
                    // The centre line the shot was aimed along, faint: an edge contact moved the drawn shot off it.
                    Color a = PenetrationSimGizmoDrawer.InMaterialColour, b = PenetrationSimGizmoDrawer.SpallColour,
                          c = PenetrationSimGizmoDrawer.OriginalPenetratorColour;
                    PenetrationSimGizmoDrawer.InMaterialColour = Faint(a); PenetrationSimGizmoDrawer.SpallColour = Faint(b);
                    PenetrationSimGizmoDrawer.OriginalPenetratorColour = Faint(c);
                    try
                    {
                        ghost.GetSimToWorldSpaceMatrix(out Matrix4x4 m);
                        drawer.SimToWorldSpace = m;
                        ghost.Visualize(visualizer);
                    }
                    finally
                    {
                        PenetrationSimGizmoDrawer.InMaterialColour = a; PenetrationSimGizmoDrawer.SpallColour = b;
                        PenetrationSimGizmoDrawer.OriginalPenetratorColour = c;
                    }
                }
                drawer.SimToWorldSpace = saved;
                drawer.Drawer = savedDrawer;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"APHE fragment drawing failed: {e}");
                ApheOverlay.Clear();
                ApheOverlay.GhostSim = null;
            }
        }

        private static Color Faint(Color c) => new Color(c.r * 0.6f + 0.25f, c.g * 0.6f + 0.25f, c.b * 0.6f + 0.25f, c.a * 0.3f);
    }
}
