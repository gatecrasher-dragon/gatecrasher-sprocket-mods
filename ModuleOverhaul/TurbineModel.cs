using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Engines;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using Style = ModuleOverhaul.Models.TurbineEngineModel.Style;

namespace ModuleOverhaul
{
    /// <summary>
    /// Turbine engine models (research-turbine.md §2). The generator's own output meshes (LODs, shadow, collision) are
    /// overwritten in place after CombustionEngineModel.BuildMeshes with the baked turbine model, so the renderer,
    /// collider and damage hull all take the turbine shape; the engine's renderers get the model's baked material.
    /// The model is fixed and scales as a whole to the turbine's size (SizeOf), one stretch per axis.
    ///  - Coaxial: the AGT1500-style model, shaft along the hull (z), output flange on the axis at the +z end.
    ///  - Transaxial: the GTD-1000-style model turned a quarter so its shaft runs across the hull (x); the output
    ///    flange on its gearbox side faces +z.
    /// Both output flanges face +z, like the vanilla engines' output segment. The powertrain port (outputLocalPosition)
    /// is the flange face's centre, so the game's driveshaft starts on it.
    /// </summary>
    internal static class TurbineModel
    {
        private sealed class Gen
        {
            public CombustionEngineModel Keep;
            public CombustionEngine Engine;
            public TurbineSettings Settings;
            public Vector3 Size;
            public float BaseY;
            public bool Flipped;
            public bool Textured;   // meshes carry the baked atlas uv
        }

        /// <summary>A turbine style's model in metres, as placed in the engine (turned for transaxial), its size and output.</summary>
        private sealed class Shape
        {
            public Models.StereoModel.Mesh Model;
            public Vector3 Size;
            public Vector3 Output;
        }

        private const int AtlasSize = 2048;
        private static readonly Dictionary<IntPtr, Gen> gens = new();
        private static readonly Dictionary<Style, Shape> shapes = new();
        private static bool inBuild;
        private static TurbineSettings building;
        private static CombustionEngine buildingEngine;

        /// <summary>For the piston models: is this generator a turbine's, and the engine being built if any.</summary>
        internal static bool Owns(IntPtr gen) => gens.ContainsKey(gen);
        internal static CombustionEngine BuildingEngine => inBuild ? buildingEngine : null;

        // CombustionEngine: modelGenerator 0xE8. CombustionEngineModel: outputLocalPosition 0x28.
        private const int CeGenerator = 0xE8, GenOutput = 0x28;

        /// <summary>Box size (x width, y height, z length) of a turbine.</summary>
        internal static Vector3 SizeOf(TurbineSettings s)
        {
            // Fit to ground-vehicle turbines (research-turbine-data.md), P in hp: L = 0.172 P^0.30 (along the shaft),
            // W = 0.414 P^0.128, H = 0.469 P^0.089. Coaxial: shaft along the hull; transaxial: shaft across.
            float hp = Math.Max(Turbine.Hp(s), 50f);
            // Scaled so 1500 hp is the AGT1500 with its recuperator: 1.625 m long, 1.0 m wide, 0.8 m tall (user, 2026-12-28).
            float l = 0.1811f * MathF.Pow(hp, 0.30f), w = 0.3922f * MathF.Pow(hp, 0.128f), h = 0.4173f * MathF.Pow(hp, 0.089f);
            return new Vector3(w, h, l);
        }

        private static Style StyleOf(TurbineSettings s) => Style.Agt1500;
        private static string Key(Style s) => "turbine AGT1500 recuperated";

        /// <summary>Model space to engine space: transaxial turns the model a quarter about y (its shaft from z to x,
        /// its +x side to +z). A rotation, so winding is kept.</summary>
        private static Vector3 Turn(Style s, System.Numerics.Vector3 p) =>
            new Vector3(p.X, p.Y, p.Z);

        private static Shape ShapeOf(Style s)
        {
            if (shapes.TryGetValue(s, out var sh)) return sh;
            var m = Models.TurbineEngineModel.Build(s);
            Vector3 lo = new(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            foreach (var p in m.P) { var q = Turn(s, p); lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
            var (o, _) = Models.TurbineEngineModel.Output(s);
            sh = new Shape { Model = m, Size = hi - lo, Output = Turn(s, o) };
            shapes[s] = sh;
            return sh;
        }

        /// <summary>Game load: starts both styles' bakes.</summary>
        internal static void Prewarm()
        {
            foreach (var s in new[] { Style.Agt1500 })
            {
                var st = s;
                BakedLook.Get(Key(st), () => Models.TurbineEngineModel.Build(st), Bake.Turbine, AtlasSize);
            }
        }

        /// <summary>Per-axis stretch from the model to the turbine's size.</summary>
        private static Vector3 Stretch(Gen g, Shape sh) =>
            new(g.Size.x / Mathf.Max(1e-4f, sh.Size.x), g.Size.y / Mathf.Max(1e-4f, sh.Size.y), g.Size.z / Mathf.Max(1e-4f, sh.Size.z));

        /// <summary>The driveshaft port: the output flange's face centre, in the model's (unflipped) engine space.</summary>
        private static Vector3 OutputOf(Gen g)
        {
            var sh = ShapeOf(StyleOf(g.Settings));
            var k = Stretch(g, sh);
            return new Vector3(sh.Output.x * k.x, g.BaseY + sh.Output.y * k.y, sh.Output.z * k.z);
        }

        private static Vector3 WritePort(CombustionEngineModel model, Gen g)
        {
            Vector3 output = OutputOf(g);
            if (g.Flipped) output.x = -output.x;
            unsafe { *(Vector3*)((byte*)model.Pointer + GenOutput) = output; }
            return output;
        }

        [HarmonyPatch(typeof(CombustionEngine), nameof(CombustionEngine.BuildEngineBlueprint))]
        internal static class BuildPatch
        {
            private static void Prefix(CombustionEngine __instance, IEngineBlueprint blueprint)
            {
                inBuild = true;
                buildingEngine = __instance;
                building = blueprint == null ? null : Turbine.Get(blueprint.Pointer)?.Copy();
            }
            private static Exception Finalizer(Exception __exception) { inBuild = false; building = null; buildingEngine = null; return __exception; }
        }

        [HarmonyPatch(typeof(CombustionEngineModel), nameof(CombustionEngineModel.BuildMeshes))]
        internal static class MeshPatch
        {
            private static void Postfix(CombustionEngineModel __instance)
            {
                try
                {
                    if (inBuild) Track(__instance);
                    if (!gens.TryGetValue(__instance.Pointer, out var g)) return;
                    Overwrite(__instance, g, fresh: true);
                    // The model's base height is only known now (from the meshes just built), after Generate set the port
                    // with the old one: set the port again, or it sits above the flange by the difference.
                    WritePort(__instance, g);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine model failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(CombustionEngineModel), nameof(CombustionEngineModel.Generate))]
        internal static class GeneratePatch
        {
            private static void Postfix(CombustionEngineModel __instance, ref EngineModelBlueprint b)
            {
                try
                {
                    if (inBuild) Track(__instance);
                    if (!gens.TryGetValue(__instance.Pointer, out var g)) return;
                    // The port is in the engine's own space, outside the model's (-1,1,1) flip: the game negates its
                    // side offset when flipped, so the mirrored flange's port is negated here the same way.
                    g.Flipped = b.Flipped;
                    Vector3 output = WritePort(__instance, g);
                    Plugin.Verb($"Turbine: size {g.Size}, base {g.BaseY:0.###}, driveshaft port {output}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine output position failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(CombustionEngine), nameof(CombustionEngine.CalculateCenterOfMass_LocalSpace))]
        internal static class CentreOfMassPatch
        {
            private static void Postfix(CombustionEngine __instance, ref Vector3 __result)
            {
                IntPtr gen = Raw.P(__instance.Pointer, CeGenerator);
                if (gen != IntPtr.Zero && gens.TryGetValue(gen, out var g)) __result = new Vector3(0f, g.BaseY + 0.45f * g.Size.y, 0f);
            }
        }

        private static void Track(CombustionEngineModel model)
        {
            if (building == null) { gens.Remove(model.Pointer); return; }
            if (gens.TryGetValue(model.Pointer, out var g) && g.Settings.ToString() == building.ToString())
            {
                if (buildingEngine != null) g.Engine = buildingEngine;
                return;
            }
            float baseY = g?.BaseY ?? 0f;
            gens[model.Pointer] = new Gen { Keep = model, Engine = buildingEngine ?? g?.Engine, Settings = building, Size = SizeOf(building), BaseY = baseY, Flipped = g?.Flipped ?? false };
        }

        // ---- geometry ---------------------------------------------------------------------------------

        /// <summary>Writes the turbine into the generator's meshes. fresh: they hold the vanilla geometry just combined
        /// (its base height is taken first).</summary>
        private static void Overwrite(CombustionEngineModel model, Gen g, bool fresh)
        {
            var lods = model.outputLODs;
            Mesh first = lods != null && lods.Length > 0 ? lods[0] : null;
            if (fresh && first != null && first.vertexCount > 0) g.BaseY = first.bounds.min.y;
            var style = StyleOf(g.Settings);
            var sh = ShapeOf(style);
            var baked = BakedLook.Get(Key(style), () => Models.TurbineEngineModel.Build(style), Bake.Turbine, AtlasSize);
            var k = Stretch(g, sh);
            var m = sh.Model;
            int n = m.P.Count;
            var verts = new Vector3[n];
            var normals = new Vector3[n];
            var uvs = new Vector2[n];
            var atlas = baked?.Maps.UV;
            for (int i = 0; i < n; i++)
            {
                var p = Turn(style, m.P[i]);
                verts[i] = new Vector3(p.x * k.x, g.BaseY + p.y * k.y, p.z * k.z);
                var q = Turn(style, m.N[i]);
                normals[i] = new Vector3(q.x / k.x, q.y / k.y, q.z / k.z).normalized;
                uvs[i] = atlas != null && i < atlas.Length ? new Vector2(atlas[i].X, atlas[i].Y) : new Vector2(0.5f, 0.5f);
            }
            var tris = m.T.ToArray();
            if (lods != null) for (int i = 0; i < lods.Length; i++) Write(lods[i], verts, normals, uvs, tris);
            Write(model.outputShadow, verts, normals, uvs, tris);
            Write(model.outputCollisionMesh, verts, normals, uvs, tris);
            g.Textured = atlas != null;
        }

        private static void Write(Mesh m, Vector3[] v, Vector3[] nrm, Vector2[] uv, int[] t)
        {
            if (m == null) return;
            m.Clear();
            m.indexFormat = IndexFormat.UInt32;
            m.subMeshCount = 1;
            m.vertices = new Il2CppStructArray<Vector3>(v);
            m.normals = new Il2CppStructArray<Vector3>(nrm);
            m.uv = new Il2CppStructArray<Vector2>(uv);
            m.SetTriangles(new Il2CppStructArray<int>(t), 0);
            m.RecalculateBounds();
            try { m.RecalculateTangents(); } catch { }
        }

        // ---- material ---------------------------------------------------------------------------------

        /// <summary>Each frame: a turbine built before its bake finished gets the atlas uv, and every turbine's renderers
        /// carry the baked material (the engine's own material load would otherwise put the vanilla one back).</summary>
        internal static void Tick()
        {
            if (gens.Count == 0) return;
            foreach (var g in gens.Values)
            {
                if (g.Keep == null || g.Keep.WasCollected || g.Engine == null || g.Engine.WasCollected || !g.Engine) continue;
                var style = StyleOf(g.Settings);
                var baked = BakedLook.Get(Key(style), () => Models.TurbineEngineModel.Build(style), Bake.Turbine, AtlasSize);
                if (baked == null) continue;
                if (!g.Textured) Overwrite(g.Keep, g, fresh: false);
                var mat = BakedLook.Unpainted(Key(style), baked);
                if (mat == null) continue;
                var lods = g.Keep.outputLODs;
                if (lods == null) continue;
                var renderers = g.Engine.GetComponentsInChildren<MeshRenderer>(true);
                if (renderers == null) continue;
                foreach (var r in renderers)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null || !Ours(mesh, lods)) continue;
                    if (r.sharedMaterial != mat) r.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { mat });
                }
            }
        }

        private static bool Ours(Mesh mesh, Il2CppReferenceArray<Mesh> lods)
        {
            foreach (var l in lods) if (l != null && l.Pointer == mesh.Pointer) return true;
            return false;
        }

        /// <summary>Battle: keep turbine engines out of the static merge, so their material stays the baked one.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var engines = vehicle.GetComponentsInChildren<CombustionEngine>(true);
            if (engines == null) return;
            foreach (var ce in engines)
            {
                IntPtr gen = Raw.P(ce.Pointer, CeGenerator);
                if (gen == IntPtr.Zero || !gens.ContainsKey(gen)) continue;
                PistonModel.KeepDynamic(ce);
            }
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(gens.Keys))
                if (gens[k].Keep == null || gens[k].Keep.WasCollected) gens.Remove(k);
        }
    }
}
