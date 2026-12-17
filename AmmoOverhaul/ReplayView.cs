using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.VehicleDesigner;
using Sprocket.VehicleDesigner.ArmourEditing;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AssetManagement;
using Sprocket.Vehicles.Overlays;

namespace AmmoOverhaul
{
    /// <summary>
    /// How the vehicle looks while a penetration replay plays: normal appearance while the shell
    /// flies in, the interior from the moment armour is penetrated.
    ///
    /// Done WITHOUT hooking the overlay's methods (they are tiny leaf functions; hooking them crashed
    /// the game). Instead the armour overlay's own settings are changed and restored afterwards.
    /// Its logic (read from GameAssembly):
    ///   GetMaterialOverride(part) = ShowModules and part in ModuleFilter ? ModuleMaterial : XRayMaterial
    ///   IsVisible(part)           = true when ShowModules and part in ModuleFilter, or HideFilter == None
    /// A null material means "no override": the part's normal look.
    /// </summary>
    internal static class ReplayView
    {
        internal enum Phase { Armour, Exterior, Interior }

        internal static InteriorOverlay Interior;
        internal static VehicleEditor Editor;
        /// <summary>The vehicle's overlay switch (the game's own view selection), set every frame by the replay.</summary>
        internal static IVehicleOverlayApplier Applier;

        private static Phase current = Phase.Armour;
        private static ArmourOverlay changed;   // overlay whose settings are currently replaced
        private static ArmourOverlay pending;   // reapply requested, not yet seen consumed
        private static int pendingFrames;

        // The overlay's own settings, restored when the replay ends.
        private static VehicleMaterial savedXRay, savedModule;
        private static VehiclePartType savedHide, savedModuleFilter;
        private static bool savedShowModules;

        private const VehiclePartType ArmourParts =
            VehiclePartType.PlateStructure | VehiclePartType.AppliqueArmour | VehiclePartType.PlateStructureInterior;

        internal static Phase Current => current;

        /// <summary>The replay has switched the vehicle to the game's interior view.</summary>
        internal static bool InteriorShown;

        /// <summary>When this mod last asked for the overlay to be re-applied (drawing pauses meanwhile).</summary>
        internal static float LastReapply = -10f;
        /// <summary>The overlay the editor applied last (IntPtr.Zero: not seen yet).</summary>
        internal static IntPtr LastApplied;

        /// <summary>Switch the look; reapplies the overlay to the vehicle when it changes and the view is open.</summary>
        internal static void Set(Phase phase, ArmourOverlay overlay, bool viewOpen)
        {
            if (!viewOpen || overlay == null) phase = Phase.Armour;
            if (phase == current && (changed == null || overlay == null || changed.Pointer == overlay.Pointer)) { CheckPending(); return; }

            try
            {
                bool wasInterior = InteriorShown;
                Restore(); // back to the overlay's own settings first
                current = Phase.Armour;
                InteriorShown = false;
                if (!viewOpen || overlay == null) { Plugin.Verb("Penetration replay: view -> Armour (view left)."); return; }

                // Interior: the game's real interior view, applied through the editor. (Inside the armour
                // view, hidden or x-rayed plates are still drawn with thickness colours.)
                if (phase == Phase.Interior && Applier != null && Interior != null)
                {
                    Applier.Apply(Interior);
                    InteriorShown = true;
                    current = Phase.Interior;
                    Plugin.Verb("Penetration replay: view -> Interior (the game's interior view).");
                    return;
                }

                if (phase != Phase.Armour)
                {
                    Save(overlay);
                    if (phase == Phase.Exterior)
                    {
                        overlay.XRayMaterial = null;   // no thickness colours
                        overlay.ModuleMaterial = null;
                        overlay.ShowModules = false;
                        overlay.HideFilter = VehiclePartType.None; // everything visible
                    }
                    else
                    {
                        // Interior: armour plates hidden (HideFilter = types to hide), everything inside
                        // (crew, ammo, engine, gun...) in its normal look. The interior view's x-ray material
                        // was tried for the plates, but in this overlay they keep their thickness colours.
                        overlay.HideFilter = ArmourParts;
                        overlay.ShowModules = true;
                        overlay.ModuleFilter = VehiclePartType.All & ~ArmourParts;
                        overlay.ModuleMaterial = null;
                        overlay.XRayMaterial = null;
                    }
                    current = phase;
                }
                if (wasInterior && Applier != null) Applier.Apply(overlay); // back from the interior view
                else Reapply(overlay);
                Plugin.Verb($"Penetration replay: view -> {current}{(phase == Phase.Interior ? " (fallback: armour hidden; interior view not available)" : "")}.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Penetration replay: could not change the view: {e.Message}");
                try { Restore(); } catch { }
                current = Phase.Armour;
            }
        }


        private static void Save(ArmourOverlay overlay)
        {
            changed = overlay;
            savedXRay = overlay.XRayMaterial;
            savedModule = overlay.ModuleMaterial;
            savedHide = overlay.HideFilter;
            savedModuleFilter = overlay.ModuleFilter;
            savedShowModules = overlay.ShowModules;
        }

        private static void Restore()
        {
            if (changed == null) return;
            var o = changed;
            changed = null;
            o.XRayMaterial = savedXRay;
            o.ModuleMaterial = savedModule;
            o.HideFilter = savedHide;
            o.ModuleFilter = savedModuleFilter;
            o.ShowModules = savedShowModules;
        }

        private static void Reapply(ArmourOverlay overlay)
        {
            try
            {
                overlay.ReapplyReqested = true;
                LastReapply = UnityEngine.Time.unscaledTime;
                pending = overlay;
                pendingFrames = 0;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Penetration replay: could not request a view refresh: {e.Message}"); }
        }

        /// <summary>If the game did not pick up the reapply request, apply the overlay through the editor.</summary>
        private static void CheckPending()
        {
            if (pending == null) return;
            try
            {
                if (!pending.ReapplyReqested) { pending = null; return; }
                if (++pendingFrames < 2) return;
                if (Editor != null)
                {
                    Editor.ApplyOverlay(pending);
                    Plugin.Verb("Penetration replay: view refreshed through the editor.");
                }
                pending.ReapplyReqested = false;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Penetration replay: view refresh failed: {e.Message}"); }
            pending = null;
        }

        // ---- capture the game's interior overlay and the editor ----
        // Hook targets checked in the disassembly: normal prologues, no shared stub, no branch into
        // the first bytes. Do NOT hook the overlays' GetMaterialOverride/IsVisible/ShadowsVisible.

        [HarmonyPatch(typeof(InteriorOverlayDefinition), nameof(InteriorOverlayDefinition.CreateOverlay))]
        internal static class CaptureInterior
        {
            private static void Postfix(VehicleOverlay __result)
            {
                try { var o = __result?.TryCast<InteriorOverlay>(); if (o != null) Interior = o; } catch { }
            }
        }

        [HarmonyPatch(typeof(VehicleEditor), nameof(VehicleEditor.ApplyOverlay))]
        internal static class CaptureEditor
        {
            private static void Postfix(VehicleEditor __instance, VehicleOverlay overlay)
            {
                Editor = __instance;
                LastApplied = overlay != null ? overlay.Pointer : IntPtr.Zero;
                try
                {
                    var i = overlay?.TryCast<InteriorOverlay>();
                    if (i != null) Interior = i;
                }
                catch { }
            }
        }
    }
    /// <summary>
    /// While a replay is shown, no centre-of-mass markers in any view: the vehicle's (each overlay the replay
    /// uses has it switched off, restored when the replay ends), the parts' local ones and the cannon's.
    /// </summary>
    internal static class ComHide
    {
        internal static bool Hidden => PenReplay.Active && PenReplay.ViewIsOpen;

        private static readonly Dictionary<IntPtr, (VehicleOverlay overlay, bool shown)> saved = new();
        private static bool savedLocal, localHeld;

        internal static void Update()
        {
            if (!Hidden) { Restore(); return; }
            Hide(PenReplay.ArmourOverlay());
            Hide(ReplayView.Interior);
            if (!localHeld)
            {
                localHeld = true;
                savedLocal = VehicleComponentGizmoDrawing.DrawLocalCentreOfMassGizmos;
                if (savedLocal) VehicleComponentGizmoDrawing.ToggleLocalComGizmoDraw(false);
                Plugin.Verb("Penetration replay: centre of mass markers hidden.");
            }
        }

        private static void Hide(VehicleOverlay o)
        {
            if (o == null) return;
            if (!saved.ContainsKey(o.Pointer)) saved[o.Pointer] = (o, o.DrawCentreOfMass);
            if (o.DrawCentreOfMass)
            {
                o.SetCentreOfMassShown(false);
                o.ReapplyReqested = true;
            }
        }

        internal static void Restore()
        {
            if (saved.Count == 0 && !localHeld) return;
            foreach (var (o, shown) in saved.Values)
            {
                try
                {
                    if (o == null || o.WasCollected || o.DrawCentreOfMass == shown) continue;
                    o.SetCentreOfMassShown(shown);
                    o.ReapplyReqested = true;
                }
                catch { }
            }
            saved.Clear();
            if (localHeld)
            {
                localHeld = false;
                try { if (savedLocal) VehicleComponentGizmoDrawing.ToggleLocalComGizmoDraw(true); } catch { }
            }
            Plugin.Verb("Penetration replay: centre of mass markers restored.");
        }
    }

    [HarmonyPatch(typeof(VehicleComponentGizmoDrawing), nameof(VehicleComponentGizmoDrawing.DrawLocalCenterOfMass))]
    internal static class LocalComBlock
    {
        private static bool Prefix() => !ComHide.Hidden;
    }

    [HarmonyPatch(typeof(Sprocket.Vehicles.Cannons.Cannon), nameof(Sprocket.Vehicles.Cannons.Cannon.DrawCentreOfMassGizmos))]
    internal static class CannonComBlock
    {
        private static bool Prefix() => !ComHide.Hidden;
    }
}
