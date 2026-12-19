using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Engines;
using Sprocket.Vehicles.Engines;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Placeholder turbine models (research-turbine.md §2). The generator's own output meshes (LODs, shadow,
    /// collision) are overwritten in place after CombustionEngineModel.BuildMeshes, so the renderer, collider and
    /// damage hull all take the turbine shape. Boxy shapes, coloured with texels picked from the vanilla mesh.
    /// Coaxial: shaft along the hull with the reduction gearbox and output at the front end.
    /// Transaxial: shaft across the hull with the gearbox and output at one side.
    /// </summary>
    internal static class TurbineModel
    {
        private sealed class Gen
        {
            public CombustionEngineModel Keep;
            public TurbineSettings Settings;
            public Vector3 Size;
            public float BaseY;
        }

        private static readonly Dictionary<IntPtr, Gen> gens = new();
        private static bool inBuild;
        private static TurbineSettings building;

        // CombustionEngine: modelGenerator 0xE8. CombustionEngineModel: outputLocalPosition 0x28.
        private const int CeGenerator = 0xE8, GenOutput = 0x28;

        /// <summary>Box size (x width, y height, z length) of a turbine.</summary>
        internal static Vector3 SizeOf(TurbineSettings s)
        {
            // Fit to ground-vehicle turbines (research-turbine-data.md), P in hp: L = 0.172 P^0.30 (along the shaft),
            // W = 0.414 P^0.128, H = 0.469 P^0.089. Coaxial: shaft along the hull; transaxial: shaft across.
            float hp = Math.Max(Turbine.Hp(s), 50f);
            float l = 0.172f * MathF.Pow(hp, 0.30f), w = 0.414f * MathF.Pow(hp, 0.128f), h = 0.469f * MathF.Pow(hp, 0.089f);
            return s.Arrangement == TurbineArrangement.Coaxial ? new Vector3(w, h, l) : new Vector3(l, h, w);
        }

        [HarmonyPatch(typeof(CombustionEngine), nameof(CombustionEngine.BuildEngineBlueprint))]
        internal static class BuildPatch
        {
            private static void Prefix(IEngineBlueprint blueprint)
            {
                inBuild = true;
                building = blueprint == null ? null : Turbine.Get(blueprint.Pointer)?.Copy();
            }
            private static Exception Finalizer(Exception __exception) { inBuild = false; building = null; return __exception; }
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
                    Overwrite(__instance, g);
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
                    Vector3 sz = g.Size;
                    Vector3 output = g.Settings.Arrangement == TurbineArrangement.Coaxial
                        ? new Vector3(0f, g.BaseY + 0.3f * sz.y, 0.5f * sz.z)
                        : new Vector3(0.5f * sz.x, g.BaseY + 0.3f * sz.y, 0f);
                    if (b.Flipped) output.x = -output.x;
                    unsafe { *(Vector3*)((byte*)__instance.Pointer + GenOutput) = output; }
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
                if (gen != IntPtr.Zero && gens.TryGetValue(gen, out var g)) __result = new Vector3(0f, g.BaseY + 0.42f * g.Size.y, 0f);
            }
        }

        private static void Track(CombustionEngineModel model)
        {
            if (building == null) { gens.Remove(model.Pointer); return; }
            if (gens.TryGetValue(model.Pointer, out var g) && g.Settings.ToString() == building.ToString()) return;
            float baseY = g?.BaseY ?? 0f;
            gens[model.Pointer] = new Gen { Keep = model, Settings = building, Size = SizeOf(building), BaseY = baseY };
        }

        // ---- geometry ---------------------------------------------------------------------------------

        private sealed class Builder
        {
            public readonly List<Vector3> V = new();
            public readonly List<Vector3> N = new();
            public readonly List<Vector2> U = new();
            public readonly List<int> T = new();

            /// <summary>Convex polygon (points in order around it), facing along n.</summary>
            public void Poly(Vector3[] p, Vector3 n, Vector2 uv)
            {
                int b = V.Count;
                foreach (var q in p) { V.Add(q); N.Add(n); U.Add(uv); }
                bool flip = Vector3.Dot(Vector3.Cross(p[1] - p[0], p[2] - p[0]), n) < 0f;
                for (int i = 1; i + 1 < p.Length; i++)
                {
                    if (flip) { T.Add(b); T.Add(b + i + 1); T.Add(b + i); }
                    else { T.Add(b); T.Add(b + i); T.Add(b + i + 1); }
                }
            }

            public void Box(Vector3 c, Vector3 size, Vector2 uv)
            {
                Vector3 h = size * 0.5f;
                for (int axis = 0; axis < 3; axis++)
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        Vector3 n = Vector3.zero; n[axis] = sign;
                        Vector3 u = Vector3.zero; u[(axis + 1) % 3] = h[(axis + 1) % 3];
                        Vector3 v = Vector3.zero; v[(axis + 2) % 3] = h[(axis + 2) % 3];
                        Vector3 f = c + n * h[axis];
                        Poly(new[] { f - u - v, f - u + v, f + u + v, f + u - v }, n, uv);
                    }
            }

            /// <summary>Octagonal prism from a to b (a, b on the axis), radius r.</summary>
            public void Prism(Vector3 a, Vector3 b, float r, Vector2 uv)
            {
                Vector3 axis = (b - a).normalized;
                Vector3 p = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 q = Vector3.Cross(axis, p);
                var ra = new Vector3[8];
                var rb = new Vector3[8];
                for (int i = 0; i < 8; i++)
                {
                    float ang = (i + 0.5f) * Mathf.PI / 4f;
                    Vector3 d = (p * Mathf.Cos(ang) + q * Mathf.Sin(ang)) * r;
                    ra[i] = a + d; rb[i] = b + d;
                }
                for (int i = 0; i < 8; i++)
                {
                    int j = (i + 1) % 8;
                    Vector3 mid = ((ra[i] + ra[j]) * 0.5f - a).normalized;
                    Poly(new[] { ra[i], ra[j], rb[j], rb[i] }, mid, uv);
                }
                Poly(ra, -axis, uv);
                Poly(rb, axis, uv);
            }
        }

        private static Builder Build(TurbineSettings s, Vector3 sz, float baseY, Vector2 body, Vector2 accent)
        {
            var g = new Builder();
            float y0 = baseY;
            float r = 0.3f * Math.Min(sz.x, sz.z);
            float coreY = y0 + 0.08f * sz.y + r;
            // base frame
            g.Box(new Vector3(0f, y0 + 0.04f * sz.y, 0f), new Vector3(sz.x * 0.9f, 0.08f * sz.y, sz.z * 0.9f), accent);
            if (s.Arrangement == TurbineArrangement.Coaxial)
            {
                // exhaust collector at the rear, core along z, gearbox at the front, intake on top
                g.Box(new Vector3(0f, y0 + 0.08f * sz.y + 0.3f * sz.y, -0.41f * sz.z), new Vector3(0.75f * sz.x, 0.6f * sz.y, 0.18f * sz.z), accent);
                g.Prism(new Vector3(0f, coreY, -0.32f * sz.z), new Vector3(0f, coreY, 0.28f * sz.z), r, body);
                g.Box(new Vector3(0f, y0 + 0.08f * sz.y + 0.32f * sz.y, 0.39f * sz.z), new Vector3(0.7f * sz.x, 0.64f * sz.y, 0.22f * sz.z), accent);
                g.Box(new Vector3(0f, coreY + r + 0.06f * sz.y, -0.05f * sz.z), new Vector3(0.45f * sz.x, 0.12f * sz.y, 0.35f * sz.z), accent);
            }
            else
            {
                // exhaust collector at -x, core across x, gearbox at +x, intake on top
                g.Box(new Vector3(-0.42f * sz.x, y0 + 0.08f * sz.y + 0.3f * sz.y, 0f), new Vector3(0.16f * sz.x, 0.6f * sz.y, 0.75f * sz.z), accent);
                g.Prism(new Vector3(-0.34f * sz.x, coreY, 0f), new Vector3(0.28f * sz.x, coreY, 0f), r, body);
                g.Box(new Vector3(0.39f * sz.x, y0 + 0.08f * sz.y + 0.33f * sz.y, 0f), new Vector3(0.22f * sz.x, 0.66f * sz.y, 0.9f * sz.z), accent);
                g.Box(new Vector3(-0.05f * sz.x, coreY + r + 0.06f * sz.y, 0f), new Vector3(0.3f * sz.x, 0.12f * sz.y, 0.45f * sz.z), accent);
            }
            return g;
        }

        private static void Overwrite(CombustionEngineModel model, Gen g)
        {
            var lods = model.outputLODs;
            Mesh first = lods != null && lods.Length > 0 ? lods[0] : null;
            Vector2 body = new(0.5f, 0.5f), accent = new(0.5f, 0.5f);
            if (first != null)
            {
                // Vanilla geometry is still in the mesh on a fresh build; take its base height and two texels.
                var uv = first.uv;
                int n = first.vertexCount;
                if (uv != null && uv.Length > 0 && n > 0)
                {
                    body = uv[0];
                    accent = uv[Math.Min(uv.Length - 1, uv.Length / 2)];
                    g.BaseY = first.bounds.min.y;
                }
            }
            var built = Build(g.Settings, g.Size, g.BaseY, body, accent);
            if (lods != null) for (int i = 0; i < lods.Length; i++) Write(lods[i], built);
            Write(model.outputShadow, built);
            Write(model.outputCollisionMesh, built);
        }

        private static void Write(Mesh m, Builder b)
        {
            if (m == null) return;
            m.Clear();
            m.subMeshCount = 1;
            m.vertices = b.V.ToArray();
            m.normals = b.N.ToArray();
            m.uv = b.U.ToArray();
            m.triangles = b.T.ToArray();
            m.RecalculateBounds();
            try { m.RecalculateTangents(); } catch { }
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(gens.Keys))
                if (gens[k].Keep == null || gens[k].Keep.WasCollected) gens.Remove(k);
        }
    }
}
