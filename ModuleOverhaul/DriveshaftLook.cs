using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AssetManagement;
using Sprocket.Vehicles.Powertrains.Layouts;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;

namespace ModuleOverhaul
{
    /// <summary>
    /// Our driveshaft models in the game: the powertrain's driveshaft builder holds four meshes (tube, the flange on a
    /// part, the collar on a joint, the joint) and one material, loaded by guid. Once they are loaded they are replaced
    /// by ours (DriveshaftModel, built in the vanilla meshes' own frames and sizes), so everything the game does with
    /// them (stretching the tube, colliders, the battle merge) goes on as before.
    /// </summary>
    internal static class DriveshaftLook
    {
        private const string Key = "driveshaft";
        private const int AtlasSize = 1024;
        private static readonly int[] vAt = new int[5], tAt = new int[5];
        private static Models.StereoModel.Mesh kit;
        private static IVehicleMesh[] ours;       // tube, part flange, joint collar, joint
        private static Il2CppReferenceArray<Mesh>[] lods;
        private static Mesh[] unity;
        private static VehicleMaterial material;
        private static bool failed, logged;

        /// <summary>One of each piece, each in its vanilla frame, for one bake.</summary>
        private static Models.StereoModel.Mesh Kit()
        {
            if (kit != null) return kit;
            var m = new Models.StereoModel.Mesh();
            var z = System.Numerics.Vector3.Zero; var d = System.Numerics.Vector3.UnitZ;
            void Mark(int i) { vAt[i] = m.P.Count; tAt[i] = m.T.Count; }
            Mark(0); Models.DriveshaftModel.Tube(m, z, d);
            // Vanilla's end pieces lie from z -0.05 (the tube's end) to z 0 (against the part or the joint): ours are
            // built facing that way, the flange face and the collar's buried end at z 0.
            var back = new System.Numerics.Vector3(0f, 0f, -Models.DriveshaftModel.CapLength);
            Mark(1); Models.DriveshaftModel.EndCap(m, back, -d);
            Mark(2); Models.DriveshaftModel.JointCap(m, back, -d);
            Mark(3); Models.DriveshaftModel.Joint(m, z);
            Mark(4);
            return kit = m;
        }

        private static BakedLook.Baked Look() => BakedLook.Get(Key, Kit, Bake.Driveshaft, AtlasSize);

        /// <summary>Game load: starts the bake.</summary>
        internal static void Prewarm() { try { Look(); } catch (Exception e) { Plugin.Logger.LogError($"Driveshaft bake could not start: {e.Message}"); } }

        private static bool Ready()
        {
            if (failed) return false;
            if (ours != null) return true;
            var baked = Look();
            if (baked == null) return false;
            try
            {
                var mat = BakedLook.Unpainted(Key, baked);
                if (mat == null) return false;
                var k = Kit(); var uv = baked.Maps.UV;
                var made = new IVehicleMesh[4]; var l = new Il2CppReferenceArray<Mesh>[4]; var u = new Mesh[4];
                for (int p = 0; p < 4; p++)
                {
                    int v0 = vAt[p], n = vAt[p + 1] - v0;
                    var pos = new Vector3[n]; var nrm = new Vector3[n]; var tex = new Vector2[n];
                    for (int i = 0; i < n; i++)
                    {
                        var a = k.P[v0 + i]; var b = k.N[v0 + i];
                        pos[i] = new Vector3(a.X, a.Y, a.Z); nrm[i] = new Vector3(b.X, b.Y, b.Z);
                        tex[i] = uv != null && v0 + i < uv.Length ? new Vector2(uv[v0 + i].X, uv[v0 + i].Y) : new Vector2(0.5f, 0.5f);
                    }
                    var tri = new int[tAt[p + 1] - tAt[p]];
                    for (int i = 0; i < tri.Length; i++) tri[i] = k.T[tAt[p] + i] - v0;
                    var mesh = new Mesh { name = "MO driveshaft " + p, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
                    mesh.vertices = new Il2CppStructArray<Vector3>(pos);
                    mesh.normals = new Il2CppStructArray<Vector3>(nrm);
                    mesh.uv = new Il2CppStructArray<Vector2>(tex);
                    mesh.SetTriangles(new Il2CppStructArray<int>(tri), 0);
                    mesh.RecalculateBounds();
                    try { mesh.RecalculateTangents(); } catch { }
                    UnityEngine.Object.DontDestroyOnLoad(mesh);
                    var vm = ScriptableObject.CreateInstance(Il2CppType.Of<VehicleMesh>()).Cast<VehicleMesh>();
                    vm.name = "MO driveshaft mesh " + p;
                    vm.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(vm);
                    l[p] = new Il2CppReferenceArray<Mesh>(new[] { mesh });
                    vm.levelsOfDetail = l[p];
                    vm.shadowProxy = mesh;
                    vm.interactionMesh = mesh;
                    vm.damageModelMesh = mesh;
                    made[p] = new IVehicleMesh(vm.Pointer);
                    u[p] = mesh;
                }
                material = new VehicleMaterial(mat);
                lods = l; unity = u; ours = made;
                Plugin.Logger.LogInfo($"Driveshaft models ready: tube {u[0].vertexCount}, flange {u[1].vertexCount}, collar {u[2].vertexCount}, joint {u[3].vertexCount} vertices.");
                return true;
            }
            catch (Exception e) { failed = true; Plugin.Logger.LogError($"Driveshaft models failed: {e}"); return false; }
        }

        private static void Set(IVehicleModel model, int piece)
        {
            if (model == null) return;
            model.SetMesh(lods[piece]);
            model.SetShadowProxy(unity[piece]);
            model.SetInteractionMesh(unity[piece]);
            model.SetMaterial(material);
        }

        /// <summary>Puts our meshes and material in the builder's place of the vanilla ones, and on shafts already built.</summary>
        internal static void Swap(DriveshaftBuilder b)
        {
            try
            {
                if (b == null || !b.assetsLoaded || !Ready()) return;
                var tube = b.driveShaftMesh;
                if (tube != null && tube.Pointer == ours[0].Pointer) return;   // already ours
                IntPtr part = b.driveShaftConnectionMesh?.InteractionMesh?.Pointer ?? IntPtr.Zero;
                IntPtr joint = b.driveShaftJunctionConnectionMesh?.InteractionMesh?.Pointer ?? IntPtr.Zero;
                b.driveShaftMesh = ours[0];
                b.driveShaftConnectionMesh = ours[1];
                b.driveShaftJunctionConnectionMesh = ours[2];
                b.driveShaftJunctionMesh = ours[3];
                b.driveShaftMaterial = material;
                int shafts = 0, joints = 0;
                var ds = b.driveShafts;
                if (ds != null) foreach (var s in ds)
                {
                    if (s == null) continue;
                    Set(s.model, 0); shafts++;
                    foreach (var end in new[] { s.inputModel, s.outputModel })
                    {
                        if (end == null) continue;
                        IntPtr im = end.InteractionMesh?.Pointer ?? IntPtr.Zero;
                        if (im != IntPtr.Zero && im == joint) Set(end, 2); else if (im != IntPtr.Zero && im == part) Set(end, 1);
                    }
                }
                var js = b.driveShaftJunctions;
                if (js != null) foreach (var j in js) { if (j == null) continue; Set(j.model, 3); joints++; }
                if (!logged) { logged = true; Plugin.Logger.LogInfo($"Driveshafts: our models put in place ({shafts} shaft(s), {joints} joint(s) already built were changed over)."); }
            }
            catch (Exception e) { if (!failed) { failed = true; Plugin.Logger.LogError($"Driveshaft swap failed: {e}"); } }
        }

        [HarmonyPatch(typeof(DriveshaftBuilder), nameof(DriveshaftBuilder.UpdateDriveShaftModels))]
        internal static class ModelsPatch { private static void Prefix(DriveshaftBuilder __instance) => Swap(__instance); }

        [HarmonyPatch(typeof(DriveshaftBuilder), nameof(DriveshaftBuilder.DriveshaftUpdate))]
        internal static class ShaftPatch { private static void Prefix(DriveshaftBuilder __instance) => Swap(__instance); }

        [HarmonyPatch(typeof(DriveshaftBuilder), nameof(DriveshaftBuilder.DriveShaftJunctionUpdate))]
        internal static class JointPatch { private static void Prefix(DriveshaftBuilder __instance) => Swap(__instance); }
    }
}
