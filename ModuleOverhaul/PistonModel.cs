using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Powertrains.Engines;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Engines;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using Layout = ModuleOverhaul.Models.PistonEngineModel.Layout;
using Piece = ModuleOverhaul.Models.PistonEngineModel.Piece;

namespace ModuleOverhaul
{
    /// <summary>
    /// Gasoline piston engine models (inline, V, radial). The game still lays the engine out: CombustionEngineModel
    /// keeps one placement matrix per piece (start, each cylinder segment, output; radial: base and each cylinder
    /// turned round the crank), and BuildMeshes combines the vanilla pieces with transformMatrix × that matrix. After it,
    /// the generator's meshes (LODs, shadow, collision) are rewritten with our pieces on the same matrices, so the size,
    /// the collider and the driveshaft port (which Generate works out from the definition) are the game's own.
    /// One bake per layout from its kit; every copy of a piece takes that piece's atlas uvs.
    /// </summary>
    internal static class PistonModel
    {
        private sealed class Gen
        {
            public CombustionEngineModel Keep;
            public CombustionEngine Engine;
            public Layout Layout;
            public List<(Piece Piece, Matrix4x4 At)> Pieces = new();
            public bool Textured;
        }

        private const int AtlasSize = 2048;
        private static readonly Dictionary<IntPtr, Gen> gens = new();
        private static readonly Dictionary<(Layout, Piece), Models.StereoModel.Mesh> pieces = new();

        private static string Key(Layout l) => "piston gasoline " + l;

        private static BakedLook.Baked Look(Layout l) => BakedLook.Get(Key(l), () => Models.PistonEngineModel.Kit(l), l == Layout.Radial ? Bake.PistonRadial : Bake.Piston, AtlasSize);

        /// <summary>Game load: starts the three layouts' bakes.</summary>
        internal static void Prewarm()
        {
            foreach (var l in new[] { Layout.Inline, Layout.V, Layout.Radial, Layout.Flat }) Look(l);
        }

        private static Models.StereoModel.Mesh PieceMesh(Layout l, Piece p)
        {
            if (!pieces.TryGetValue((l, p), out var m)) pieces[(l, p)] = m = Models.PistonEngineModel.Build(l, p);
            return m;
        }

        /// <summary>Where a piece's run starts in the kit's vertices (the kit is start, one cylinder, output).</summary>
        private static int KitStart(Layout l, Piece p) => p switch
        {
            Piece.Start => 0,
            Piece.Cylinder => PieceMesh(l, Piece.Start).P.Count,
            _ => PieceMesh(l, Piece.Start).P.Count + PieceMesh(l, Piece.Cylinder).P.Count,
        };

        /// <summary>A V engine whose design has the Flat box ticked: drawn with our flat model on the V's placements
        /// (same piece length, crank height and port).</summary>
        private static bool IsFlat(CombustionEngine ce)
        {
            try
            {
                if (ce == null || ce.WasCollected) return false;
                var bp = FuelTypes.EngineBp(ce);
                return bp != null && EngineOptions.Get(bp.Pointer)?.Flat == true;
            }
            catch { return false; }
        }

        private static Layout? LayoutOf(EngineLayout e) => e switch
        {
            EngineLayout.Inline => Layout.Inline,
            EngineLayout.V => Layout.V,
            EngineLayout.Radial => Layout.Radial,
            _ => null,
        };

        [HarmonyPatch(typeof(CombustionEngineModel), nameof(CombustionEngineModel.BuildMeshes))]
        internal static class MeshPatch
        {
            [HarmonyPriority(Priority.Low)]   // after the turbine patch has claimed its own generators
            private static void Postfix(CombustionEngineModel __instance, Il2CppReferenceArray<CombustionEngineModel.EngineMeshInstance> meshInstances)
            {
                try
                {
                    IntPtr key = __instance.Pointer;
                    if (TurbineModel.Owns(key)) { gens.Remove(key); return; }
                    var def = __instance.definition;
                    var layout = def == null ? null : LayoutOf(def.Layout);
                    if (layout == null || meshInstances == null) { gens.Remove(key); return; }
                    if (!gens.TryGetValue(key, out var g)) gens[key] = g = new Gen { Keep = __instance };
                    g.Layout = layout.Value;
                    var engine = TurbineModel.BuildingEngine;
                    if (engine != null) g.Engine = engine;
                    if (g.Layout == Layout.V && IsFlat(g.Engine)) g.Layout = Layout.Flat;
                    // Each instance's piece, by the load request it shares with the generator's three.
                    IntPtr start = __instance.startMeshRequest?.Pointer ?? IntPtr.Zero;
                    IntPtr cyl = __instance.cylinderSegmentMeshRequest?.Pointer ?? IntPtr.Zero;
                    IntPtr output = __instance.outputMeshRequest?.Pointer ?? IntPtr.Zero;
                    var world = __instance.transformMatrix;
                    g.Pieces.Clear();
                    foreach (var inst in meshInstances)
                    {
                        IntPtr r = inst.mesh?.Pointer ?? IntPtr.Zero;
                        Piece? p = r == IntPtr.Zero ? null : r == start ? Piece.Start : r == cyl ? Piece.Cylinder : r == output ? Piece.Output : null;
                        if (p == null) continue;
                        if (p == Piece.Output && g.Layout == Layout.Radial) continue;
                        g.Pieces.Add((p.Value, world * inst.transform));
                    }
                    if (g.Pieces.Count == 0) { gens.Remove(key); return; }
                    Overwrite(g);
                    Plugin.Verb($"Piston engine ({g.Layout}): {g.Pieces.Count} pieces, port {__instance.outputLocalPosition}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Piston engine model failed: {e.Message}"); }
            }
        }

        /// <summary>Writes our pieces on the game's placements into the generator's meshes.</summary>
        private static void Overwrite(Gen g)
        {
            var baked = Look(g.Layout);
            var atlas = baked?.Maps.UV;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            foreach (var (piece, at) in g.Pieces)
            {
                var m = PieceMesh(g.Layout, piece);
                int b = verts.Count, k0 = KitStart(g.Layout, piece);
                for (int i = 0; i < m.P.Count; i++)
                {
                    verts.Add(at.MultiplyPoint3x4(new Vector3(m.P[i].X, m.P[i].Y, m.P[i].Z)));
                    normals.Add(at.MultiplyVector(new Vector3(m.N[i].X, m.N[i].Y, m.N[i].Z)).normalized);
                    int k = k0 + i;
                    uvs.Add(atlas != null && k < atlas.Length ? new Vector2(atlas[k].X, atlas[k].Y) : new Vector2(0.5f, 0.5f));
                }
                foreach (int t in m.T) tris.Add(b + t);
            }
            var v = verts.ToArray(); var n = normals.ToArray(); var u = uvs.ToArray(); var t3 = tris.ToArray();
            var lods = g.Keep.outputLODs;
            if (lods != null) for (int i = 0; i < lods.Length; i++) Write(lods[i], v, n, u, t3);
            Write(g.Keep.outputShadow, v, n, u, t3);
            Write(g.Keep.outputCollisionMesh, v, n, u, t3);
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

        /// <summary>Each frame: an engine built before its bake finished gets the atlas uvs, and every piston engine's
        /// renderers carry the baked material (the engine's own material load would put the vanilla one back).</summary>
        internal static void Tick()
        {
            if (gens.Count == 0) return;
            FindEngines();
            foreach (var g in gens.Values)
            {
                if (g.Keep == null || g.Keep.WasCollected || g.Engine == null || g.Engine.WasCollected || !g.Engine) continue;
                // The Flat box may change without the game rebuilding the model: follow it here.
                bool flat = IsFlat(g.Engine);
                if (g.Layout == Layout.V && flat) { g.Layout = Layout.Flat; Overwrite(g); }
                else if (g.Layout == Layout.Flat && !flat) { g.Layout = Layout.V; Overwrite(g); }
                var baked = Look(g.Layout);
                if (baked == null) continue;
                if (!g.Textured) Overwrite(g);
                var mat = BakedLook.Unpainted(Key(g.Layout), baked);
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

        private static float nextFind;

        /// <summary>An engine loaded with a design builds its model after the build call returns, so its generator was
        /// not matched to the engine then: find the engine by its generator (twice a second while any is missing).</summary>
        private static void FindEngines()
        {
            bool missing = false;
            foreach (var g in gens.Values) if (g.Engine == null || g.Engine.WasCollected || !g.Engine) { missing = true; break; }
            if (!missing || Time.unscaledTime < nextFind) return;
            nextFind = Time.unscaledTime + 0.5f;
            var all = UnityEngine.Object.FindObjectsByType<CombustionEngine>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (all == null) return;
            foreach (var ce in all)
            {
                IntPtr gen = Raw.P(ce.Pointer, 0xE8);
                if (gen != IntPtr.Zero && gens.TryGetValue(gen, out var g) && (g.Engine == null || g.Engine.WasCollected || !g.Engine))
                {
                    g.Engine = ce;
                    if (g.Layout == Layout.V && IsFlat(ce)) { g.Layout = Layout.Flat; Overwrite(g); }
                    Plugin.Verb($"Piston engine ({g.Layout}): matched to its engine after loading.");
                }
            }
        }

        private static bool Ours(Mesh mesh, Il2CppReferenceArray<Mesh> lods)
        {
            foreach (var l in lods) if (l != null && l.Pointer == mesh.Pointer) return true;
            return false;
        }

        private static bool dynamicLogged;

        /// <summary>
        /// Battle: takes an engine's model out of the static merge. The engine has no VehicleObjectModel (its model is
        /// generated), so the Static flag is cleared on the model itself and on its renderer groups; merged, it was drawn
        /// with the vanilla engine material.
        /// </summary>
        internal static void KeepDynamic(CombustionEngine ce)
        {
            int cleared = 0;
            try
            {
                var m = ce.model;
                if (m != null && (m.Flags & VehicleRendererFlags.Static) != 0) { m.Flags = m.Flags & ~VehicleRendererFlags.Static; cleared++; }
            }
            catch { }
            try
            {
                foreach (var g in ce.GetComponentsInChildren<VehicleRendererGroup>(true))
                    if (g != null && (g.Flags & VehicleRendererFlags.Static) != 0) { g.Flags = g.Flags & ~VehicleRendererFlags.Static; cleared++; }
            }
            catch { }
            try { ce.GetComponentInChildren<VehicleObjectModel>(true)?.MarkDynamic(); } catch { }
            if (!dynamicLogged) { dynamicLogged = true; Plugin.Logger.LogInfo($"Engine look: static flag cleared on {cleared} model object(s) of '{ce.name}' for battle."); }
        }

        /// <summary>Battle: keep piston engines out of the static merge, so their material stays the baked one.</summary>
        internal static void Setup(Vehicle vehicle)
        {
            var engines = vehicle.GetComponentsInChildren<CombustionEngine>(true);
            if (engines == null) return;
            foreach (var ce in engines)
            {
                IntPtr gen = Raw.P(ce.Pointer, 0xE8);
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
