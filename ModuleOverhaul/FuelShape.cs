using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Blueprints;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.FuelTanks;
using Sprocket.Vehicles.FuelTanks.Editor;
using UnityEngine;
using UnityEngine.Events;
using VehicleDesigner.FuelTanks;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// Wedge fuel tanks: a box tank whose blueprint is tagged Wedge is the box cut along the diagonal of its side (full
    /// bottom and back, a slope from the top of the back to the front of the bottom). Half the capacity, mass and
    /// cost; its damage-model solid and its selection / clipping collider are the wedge, not the box.
    /// Vanilla (disassembly): FuelTank.BuildDamageModelColliders adds one box, in the tank transform's space, centred
    /// (0, h/2 + 0.001, 0), sized by the blueprint (Width x, Height y, Length z; mm), with {RHA 0.1, density 0.832,
    /// spall 0, priority 0xC0}; Build sets capacity, then mass and cost (MassType.Fuel) from it.
    /// </summary>
    internal static class FuelShape
    {
        internal const string SaveKey = "moduleOverhaul.fuelShape";
        private const float HeightOffset = 0.001f;

        private sealed class Tag { public FuelTankBlueprint Keep; }
        private static readonly Dictionary<IntPtr, Tag> wedges = new();

        internal static bool Get(IntPtr bp) => bp != IntPtr.Zero && wedges.ContainsKey(bp);

        internal static void Set(FuelTankBlueprint bp, bool wedge)
        {
            if (bp == null) return;
            if (wedge) wedges[bp.Pointer] = new Tag { Keep = bp }; else wedges.Remove(bp.Pointer);
        }

        private static FuelTankBlueprint BlueprintOf(FuelTank tank)
        {
            try { return tank?.blueprintSlot?.Blueprint; } catch { return null; }
        }

        // The wedge is its own part card: the vanilla box tank's definition under another guid and name.
        internal const string PartGuid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1ce0", PartName = "moWedgeFuelTank";
        internal const string PartTitle = "Wedge Fuel Tank", PartDescription = "Wedge-shaped fuel tank: half the capacity of a box its size.";
        private const string BoxGuid = "5e8ab5c7-e9f1-4c64-a04a-29efc78b1918", BoxName = "boxFuelTank";

        /// <summary>The wedge part's definition (null when the vanilla box tank's file is not as expected).</summary>
        internal static string PartJson()
        {
            try
            {
                string path = System.IO.Path.Combine(Application.streamingAssetsPath, "Parts", "boxFuelTankPart.json");
                string t = System.IO.File.ReadAllText(path);
                if (!t.Contains(BoxGuid) || !t.Contains("\"" + BoxName + "\"")) return null;
                return t.Replace(BoxGuid, PartGuid).Replace("\"" + BoxName + "\"", "\"" + PartName + "\"");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Wedge fuel tank part could not be read: {e.Message}"); return null; }
        }

        private static readonly Dictionary<IntPtr, (IntPtr obj, bool wedge)> fromPart = new();   // by tank

        private static bool FromPart(FuelTank tank)
        {
            var o = tank.VehicleObject;
            if (o == null) return false;
            if (fromPart.TryGetValue(tank.Pointer, out var k) && k.obj == o.Pointer) return k.wedge;
            if (fromPart.Count > 1024) fromPart.Clear();
            bool w = string.Equals(o.GUID, PartGuid, StringComparison.OrdinalIgnoreCase);
            fromPart[tank.Pointer] = (o.Pointer, w);
            return w;
        }

        /// <summary>A tank placed from the wedge part (or a box tank tagged Wedge by an earlier build).</summary>
        internal static bool IsWedge(FuelTank tank)
        {
            try { return tank != null && (int)tank.Shape == 0 && (FromPart(tank) || Get(BlueprintOf(tank)?.Pointer ?? IntPtr.Zero)); }
            catch { return false; }
        }

        [HarmonyPatch(typeof(FuelTankBlueprint), nameof(FuelTankBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(FuelTankBlueprint __instance, IBlueprintSerializer info)
            {
                try { if (info != null && Get(__instance.Pointer)) info.AddValue(SaveKey, "1"); }
                catch (Exception e) { Plugin.Logger.LogError($"Saving fuel tank shape failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(FuelTankBlueprint), nameof(FuelTankBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(FuelTankBlueprint __instance, IBlueprintDeserializer info)
            {
                try { Set(__instance, Drivetrain.ReadOptionalString(info, SaveKey) == "1"); }
                catch (Exception e) { Plugin.Logger.LogError($"Loading fuel tank shape failed: {e.Message}"); }
            }
        }

        // ---- the solid -------------------------------------------------------------------------------------

        private static readonly int[] Tris = { 0, 1, 2, 0, 2, 3, 0, 4, 5, 0, 5, 1, 3, 2, 5, 3, 5, 4, 0, 3, 4, 1, 5, 2 };

        /// <summary>The wedge in the tank's own space: bottom at the box's bottom, back at -z, the slope down to +z.</summary>
        private static Vector3[] Verts(Vector3 size)
        {
            float w = size.x * 0.5f, l = size.z * 0.5f, y0 = HeightOffset, y1 = size.y + HeightOffset;
            return new[]
            {
                new Vector3(-w, y0, -l), new Vector3(w, y0, -l), new Vector3(w, y0, l), new Vector3(-w, y0, l),
                new Vector3(-w, y1, -l), new Vector3(w, y1, -l),
            };
        }

        private static Vector3 SizeOf(FuelTank tank)
        {
            var bp = BlueprintOf(tank);
            return bp != null ? new Vector3(bp.Width, bp.Height, bp.Length) * 0.001f : tank.Dimensions;
        }

        [HarmonyPatch(typeof(FuelTank), nameof(FuelTank.BuildDamageModelColliders))]
        internal static class DamagePatch
        {
            private static bool Prefix(FuelTank __instance, IVehicleComponentDamageModelBuilder builder)
            {
                try
                {
                    if (builder == null || !IsWedge(__instance)) return true;
                    var matrix = __instance.transform.localToWorldMatrix;
                    var tris = (int[])Tris.Clone();
                    if (matrix.determinant < 0f)   // a mirrored tank: keep the faces outward
                        for (int i = 0; i < tris.Length; i += 3) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
                    var p = new DamageModelParameters(0.1f, 0.832f, 0f, 0xC0);
                    
                    builder.AddMesh(new VUID(Raw.I(__instance.Pointer, 0x20)), ref matrix, __instance.EntityID,
                                    new Il2CppStructArray<Vector3>(Verts(SizeOf(__instance))), new Il2CppStructArray<int>(tris), ref p);
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Wedge fuel tank damage model failed: {e.Message}");
                    return true;
                }
            }
        }

        // ---- capacity, mass, cost and the designer collider ------------------------------------------------

        private sealed class Col { public IVehicleMeshCollider Mesh; public ColliderType Type; }
        private static readonly Dictionary<IntPtr, Col> colliders = new();   // by tank

        [HarmonyPatch(typeof(FuelTank), nameof(FuelTank.Build))]
        internal static class BuildPatch
        {
            private static void Postfix(FuelTank __instance)
            {
                try { Apply(__instance); }
                catch (Exception e) { Plugin.Logger.LogError($"Wedge fuel tank build failed: {e.Message}"); }
            }
        }

        private static void Apply(FuelTank tank)
        {
            bool wedge = IsWedge(tank);
            if (wedge)
            {
                // Vanilla has just set these for the full box.
                tank.capacity *= 0.5f;
                tank.SetMass(tank.GetMass(MassType.Fuel) * 0.5f, MassType.Fuel);
                tank.SetCost(tank.GetCost(MassType.Fuel, (CostType)1) * 0.5f, MassType.Fuel, (CostType)1);
            }
            if (!wedge && !colliders.ContainsKey(tank.Pointer)) return;
            var box = tank.boxCollider;
            if (box == null) return;
            var boxCol = new IVehicleCollider(box.Pointer);
            if (!colliders.TryGetValue(tank.Pointer, out var c))
            {
                if (colliders.Count > 512) colliders.Clear();
                var type = boxCol.Type;
                var mesh = VehicleColliders.NewMeshCollider(tank, boxCol.Layer, ColliderType.None, boxCol.Options);
                if (mesh == null) return;
                colliders[tank.Pointer] = c = new Col { Mesh = mesh, Type = type };
            }
            var meshCol = new IVehicleCollider(c.Mesh.Pointer);
            if (wedge)
            {
                c.Mesh.SetMesh(new Il2CppStructArray<Vector3>(Verts(SizeOf(tank))), new Il2CppStructArray<int>((int[])Tris.Clone()));
                meshCol.Type = c.Type;
                boxCol.Type = ColliderType.None;
            }
            else
            {
                meshCol.Type = ColliderType.None;
                boxCol.Type = c.Type;
            }
            tank.MarkCollidersDirty();
        }

        // ---- tank panel ------------------------------------------------------------------------------------

        private static Il2CppGeneric.IReadOnlyList<string> options;
        private static bool drawLogged;
        private static readonly Dictionary<IntPtr, (FuelTankProperties keep, UnityAction<int> pick)> actions = new();

        /// <summary>The Shape dropdown, drawn in the tank panel's Fuel section (box tanks only).</summary>
        internal static void Draw(FuelTankProperties owner, IGUIElementDrawer drawer, FuelTankEditor ed)
        {
            var bp = owner?.Target;
            var tank = ed?.Component;
            // No editor known yet: still offer the shape (the rebuild then waits for the next edit).
            int shape = 0;
            try { if (tank != null) shape = (int)tank.Shape; } catch { }
            if (!drawLogged) { drawLogged = true; Plugin.Logger.LogInfo($"Fuel tank shape dropdown: blueprint {(bp != null)}, tank {(tank != null)}, vanilla shape {shape}."); }
            if (bp == null || shape != 0) return;
            if (options == null)
            {
                var list = new Il2CppGeneric.List<string>();
                list.Add("Box"); list.Add("Wedge");
                options = new Il2CppGeneric.IReadOnlyList<string>(list.Pointer);
            }
            if (!actions.TryGetValue(owner.Pointer, out var a))
            {
                a.keep = owner;
                a.pick = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(pos =>
                {
                    var target = owner.Target;
                    var fed = FuelTypes.EditorOf(owner);
                    if (target == null || pos < 0 || pos > 1 || Get(target.Pointer) == (pos == 1)) return;
                    Il2CppSystem.IDisposable frame = null;
                    try
                    {
                        if (fed != null)
                            frame = fed.NewBlueprintEditFrame("Fuel tank shape", target, null, fed.GetNewOperationGroupID(),
                                Sprocket.VehicleDesigner.Access.VehicleOpExecutionMode.Synchronous);
                    }
                    catch (Exception e) { Plugin.Logger.LogError($"Undo frame failed: {e.Message}"); }
                    try
                    {
                        Set(target, pos == 1);
                        target.MarkModified();
                    }
                    finally { try { frame?.Dispose(); } catch { } }
                    try { fed?.Component?.Build(); } catch (Exception e) { Plugin.Logger.LogError($"Fuel tank rebuild failed: {e.Message}"); }
                    Plugin.Verb($"Fuel tank shape: {(pos == 1 ? "wedge" : "box")}.");
                }));
                actions[owner.Pointer] = a;
            }
            drawer.Dropdown("Shape", options, Get(bp.Pointer) ? 1 : 0, a.pick, null);
        }
    }
}
