using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.MeshEditing;
using Sprocket.PlateMesh;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Access;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.PlateStructures.Design;
using UnityEngine;
using UnityEngine.Events;

namespace PlateFixes
{
    /// <summary>
    /// Optional plate-structure fixes:
    ///  - Camo fix: every new part gets AutoFlip, and a plate structure whose origin is left of centre becomes Flipped.
    ///    The painter then mirrors the camo projection, but plate structures never flip their geometry, so the camo is
    ///    reflected about the plate's own origin (and the generated mirror half samples an unrelated area). Plate
    ///    structures get AutoFlip and Flipped cleared; geometry is unaffected and saves stay vanilla.
    ///  - Split mirror: a designer button that turns one Mirrored add-on structure into two plain structures, the copy
    ///    holding the reflected mesh, as one undoable step.
    /// </summary>
    internal static class PlateFixes
    {
        internal const int Mirrored = 0x20, Flipped = 0x800, AutoFlip = 0x1000;
        private const int FlagsOffset = 0x6C;

        internal static ConfigEntry<bool> CamoFix, SplitButton;

        internal static void Bind(ConfigFile cfg)
        {
            CamoFix = cfg.Bind("Fixes", "Plate structure camo fix", true, "Plate structures are never auto-flipped, so camouflage wraps correctly.");
            SplitButton = cfg.Bind("Fixes", "Split mirror button", true, "Shows Split mirror on mirrored add-on plate structures.");
        }

        internal static unsafe int Flags(VehicleObject o) => o == null ? 0 : *(int*)((byte*)o.Pointer + FlagsOffset);
        internal static unsafe void SetFlags(VehicleObject o, int value) { if (o != null) *(int*)((byte*)o.Pointer + FlagsOffset) = value; }

        /// <summary>Clears AutoFlip/Flipped on a plate structure; a rebuild repaints it if it was flipped.</summary>
        internal static void ClearFlip(PlateStructure ps)
        {
            try
            {
                if (CamoFix == null || !CamoFix.Value || ps == null) return;
                var o = ps.VehicleObject;
                int old = Flags(o);
                int now = old & ~(Flipped | AutoFlip);
                if (now == old) return;
                SetFlags(o, now);
                if ((old & Flipped) != 0) try { ps.RequestRebuild(); } catch { }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Plate camo fix failed: {e.Message}"); }
        }

        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.Initiate))]
        internal static class InitiatePatch { private static void Postfix(PlateStructure __instance) => ClearFlip(__instance); }

        [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.Build))]
        internal static class BuildPatch { private static void Postfix(PlateStructure __instance) => ClearFlip(__instance); }

        internal static PlateStructure PlateOf(VehicleObject o)
        {
            var comps = o?.behaviours;
            if (comps == null) return null;
            foreach (var c in comps)
            {
                var ps = c?.TryCast<PlateStructure>();
                if (ps != null) return ps;
            }
            return null;
        }
    }

    [HarmonyPatch(typeof(PlateStructureEditor), nameof(PlateStructureEditor.OnGUI))]
    internal static class MirrorSplitButtonPatch
    {
        private static readonly Dictionary<IntPtr, UnityAction> actions = new();
        private static UITooltip noTip;   // a wrapped game object here: a default one is null

        private static void Postfix(PlateStructureEditor __instance, IGUILayout layout)
        {
            try
            {
                if (PlateFixes.SplitButton == null || !PlateFixes.SplitButton.Value || layout == null) return;
                var ps = __instance.Component;
                if (!MirrorSplit.CanSplit(ps)) return;
                if (!actions.TryGetValue(__instance.Pointer, out var onClick))
                {
                    var editor = __instance;
                    onClick = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => MirrorSplit.Split(editor)));
                    actions[__instance.Pointer] = onClick;
                }
                noTip ??= new UITooltip("", "");
                new IGUIElementDrawer(layout.Pointer).Button("Split mirror", onClick, ref noTip);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Split mirror button failed: {e.Message}"); }
        }
    }

    internal static class MirrorSplit
    {
        // Undo | Redo | Register | LockCamera | LockZoom: what the designer's own edit frames use.
        private const VehicleOperationFlags OpFlags = (VehicleOperationFlags)0x37;

        /// <summary>A Mirrored freeform add-on structure with nothing attached (children would be copied unmirrored).</summary>
        internal static bool CanSplit(PlateStructure ps)
        {
            try
            {
                if (ps == null || !ps.Applique || !ps.HasMesh) return false;
                var o = ps.VehicleObject;
                if ((PlateFixes.Flags(o) & PlateFixes.Mirrored) == 0) return false;
                if (ps.Mesh.IsGenerated) return false;
                var children = o.VehicleTransform?.Children;
                int n = children == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleTransform>(children.Pointer).Count;
                return n == 0;
            }
            catch { return false; }
        }

        internal static void Split(PlateStructureEditor editor)
        {
            try
            {
                var ps = editor?.Component;
                if (!CanSplit(ps)) return;
                var ops = editor.Gateway?.Editor?.VehicleOperations;
                if (ops == null) { Plugin.Logger.LogWarning("Split mirror: no operation creator."); return; }
                var source = ps.VehicleObject;
                ps.GetMirrorMatrix(out Matrix4x4 mirror); // structure space -> its mirror half, before the flag goes
                int group = ops.GetNewGroupID();

                var sources = new Il2CppReferenceArray<ISoftVehicleObject>(1);
                sources[0] = source.GetReference();
                var dup = ops.Duplicate(sources, DuplicateOptions.Copy, group);
                if (dup == null) { Plugin.Logger.LogWarning("Split mirror: duplicate failed."); return; }

                // The copy follows the parent's own mirror twin (an ERA decoration hangs under the mirrored tile).
                var parent = source.VehicleTransform?.Parent;
                var parentMirror = parent?.Mirror;
                var firstCopy = dup.GetDupe(source);
                if (firstCopy != null && parentMirror != null && parentMirror.Pointer != parent.Pointer)
                {
                    var targets = new Il2CppReferenceArray<ISoftVehicleObject>(1);
                    targets[0] = firstCopy.GetReference();
                    ops.SetParent(parentMirror.VehicleObject.GetReference(), targets, group);
                }

                int sourceFlags = PlateFixes.Flags(source);
                var callbacks = new VehicleOperationCallbacks
                {
                    Execute = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<IVehicleOperatorContext, VehicleOPExecutionResult>>(
                        new Func<IVehicleOperatorContext, VehicleOPExecutionResult>(_ => Apply(ps, dup, source, mirror))),
                    Revert = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(
                        new Action<IVehicleOperatorContext>(_ => Restore(ps, source, sourceFlags))),
                    Cancel = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(new Action<IVehicleOperatorContext>(_ => { })),
                    Release = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<IVehicleOperatorContext>>(new Action<IVehicleOperatorContext>(_ => { })),
                };
                ops.CreateOp("Split mirror", ref callbacks, OpFlags, group, VehicleOpExecutionMode.Synchronous);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Split mirror failed: {e}"); }
        }

        /// <summary>Reflects the copy's mesh onto the mirror half and clears Mirrored on both (runs on execute and redo).</summary>
        private static VehicleOPExecutionResult Apply(PlateStructure ps, Sprocket.Vehicles.Operations.Duplicate dup, VehicleObject source, Matrix4x4 mirror)
        {
            try
            {
                var copyObject = dup.GetDupe(source);
                var copy = PlateFixes.PlateOf(copyObject);
                if (copy == null || !copy.HasMesh) { Plugin.Logger.LogWarning("Split mirror: the copy has no plate structure."); return VehicleOPExecutionResult.Cancelled; }
                var mesh = copy.Mesh;
                if (mesh.Pointer == ps.Mesh.Pointer) { Plugin.Logger.LogWarning("Split mirror: the copy shares its mesh; not split."); return VehicleOPExecutionResult.Cancelled; }

                // Copy space -> source space -> mirror -> back to copy space (the copy may sit under another parent).
                Matrix4x4 toSource = ps.transform.worldToLocalMatrix * copy.transform.localToWorldMatrix;
                Matrix4x4 m = toSource.inverse * mirror * toSource;
                var em = mesh.EditMesh;
                int verts = mesh.VertexCount;
                for (int i = 0; i < verts; i++)
                    mesh.Sprocket_MeshEditing_IMeshWriter_SetPosition(i, m.MultiplyPoint3x4(mesh.Sprocket_MeshEditing_IReadOnlyMesh_GetVertexPosition(i)));
                int faces = em.FaceCount;
                for (int f = 0; f < faces; f++) TopoOperations.InvertWindingOrder(em, em.GetFace(f)); // a reflection turns faces inside out
                mesh.RaiseRebuildFlags(GenerationFlags.FullBuild);

                foreach (var o in new[] { source, copyObject })
                    PlateFixes.SetFlags(o, PlateFixes.Flags(o) & ~(PlateFixes.Mirrored | PlateFixes.Flipped | PlateFixes.AutoFlip));
                copy.RequestMeshRefresh();
                copy.RequestRebuild();
                ps.RequestRebuild();
                Plugin.Logger.LogInfo($"Split mirror: {ps.name} is now two structures ({verts} vertices, {faces} faces reflected).");
                return VehicleOPExecutionResult.Executed;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Split mirror apply failed: {e}");
                return VehicleOPExecutionResult.Cancelled;
            }
        }

        /// <summary>Undo: the source is Mirrored again (the duplicate's own undo removes the copy).</summary>
        private static void Restore(PlateStructure ps, VehicleObject source, int sourceFlags)
        {
            try
            {
                PlateFixes.SetFlags(source, (PlateFixes.Flags(source) & ~PlateFixes.Mirrored) | (sourceFlags & PlateFixes.Mirrored));
                ps.RequestRebuild();
            }
            catch (Exception e) { Plugin.Logger.LogError($"Split mirror undo failed: {e.Message}"); }
        }
    }
}
