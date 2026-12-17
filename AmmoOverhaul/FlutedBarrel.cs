using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.ProceduralMeshGeneration;
using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Fluted barrel (approved clay model): on an autocannon with Fluted barrel on, the last barrel group
    /// (the muzzle end) is rebuilt with flutes. The vanilla segment build is read for the group's own axis,
    /// length and outer profile (start and end thickness as set in the designer), then replaced in the same
    /// MeshBuilder, so its LODs and collision mesh follow. Plain collars stay at both ends so the group
    /// meets its neighbours at full diameter. Every other group keeps the vanilla mesh.
    /// </summary>
    internal static class FlutedBarrel
    {
        internal const int Flutes = 8;
        internal const float Depth = 0.45f;       // share of the wall thickness
        internal const float GrooveShare = 0.6f;  // share of each flute period that is groove
        internal const float CollarCal = 0.5f;    // plain collar at each end, in outer diameters
        internal const float RampCal = 0.75f;     // flute run-out, in outer diameters

        internal static Cannon BuildingCannon;
        internal static CannonBlueprint BuildingBlueprint;
        private static readonly HashSet<string> logged = new();

        /// <summary>True if this barrel segment is the last group of an autocannon with a fluted barrel.</summary>
        internal static bool Wants(CannonBarrelSegment segment, out CannonBlueprint blueprint)
        {
            blueprint = null;
            var cannon = BuildingCannon;
            blueprint = BuildingBlueprint;
            if (cannon == null)
            {
                try
                {
                    var up = segment.GetComponentsInParent<Cannon>(true);
                    if (up != null && up.Length > 0) { cannon = up[0]; blueprint = cannon.Blueprint; }
                }
                catch { }
            }
            if (cannon == null || blueprint == null || !Autocannons.Is(cannon)) return false;
            var s = LauncherData.AutocannonFind(blueprint);
            if (s == null || !s.Fluted) return false;
            int index;
            try { index = segment.BarrelIndex; } catch { return false; }
            return index == Autocannons.GroupCount(blueprint) - 1;
        }

        private static float Groove(float theta)
        {
            float u = theta / (Mathf.PI * 2f) * Flutes; u -= Mathf.Floor(u);
            float a = (1f - GrooveShare) / 2f;
            if (u <= a || u >= 1f - a) return 0f;
            return Mathf.Sin(Mathf.PI * (u - a) / GrooveShare);
        }

        private static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>Replaces the vanilla segment mesh in the builder with the fluted barrel.</summary>
        internal static void Rebuild(CannonBarrelSegment segment, MeshBuilder builder, float boreRadius, int resolution)
        {
            var verts = builder.vertexBuffer;
            if (verts == null || verts.Count < 3) return;
            Vector3 dir = CannonBarrelSegment.MeshDirection;
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
            dir.Normalize();

            // Axis point and outer profile (largest radius at each ring of the vanilla mesh).
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < verts.Count; i++) sum += verts[i];
            Vector3 centre = sum / verts.Count;
            centre -= dir * Vector3.Dot(centre, dir);
            var rings = new SortedDictionary<int, float>();
            const float bucket = 1e-4f;
            for (int i = 0; i < verts.Count; i++)
            {
                var v = verts[i] - centre;
                float t = Vector3.Dot(v, dir);
                float r = (v - dir * t).magnitude;
                int key = Mathf.RoundToInt(t / bucket);
                if (!rings.TryGetValue(key, out float old) || r > old) rings[key] = r;
            }
            if (rings.Count < 2) return;
            var ts = new List<float>(); var rs = new List<float>();
            foreach (var kv in rings) { ts.Add(kv.Key * bucket); rs.Add(kv.Value); }
            float lo = ts[0], hi = ts[^1], len = hi - lo;
            if (len <= 1e-4f) return;
            float Outer(float t)
            {
                if (t <= ts[0]) return rs[0];
                for (int i = 1; i < ts.Count; i++)
                    if (t <= ts[i]) { float f = (t - ts[i - 1]) / Math.Max(1e-6f, ts[i] - ts[i - 1]); return Mathf.Lerp(rs[i - 1], rs[i], f); }
                return rs[^1];
            }
            float maxR = 0f; foreach (float r in rs) maxR = Mathf.Max(maxR, r);
            float bore = Mathf.Clamp(boreRadius, 0f, maxR * 0.95f);

            // Collars and run-outs, shrunk to fit a short group.
            float dia = 2f * maxR, collar = CollarCal * dia, ramp = RampCal * dia;
            float need = 2f * (collar + ramp);
            if (need > len * 0.9f) { float k = len * 0.9f / need; collar *= k; ramp *= k; }
            float Engage(float t) => Smooth((t - lo - collar) / Math.Max(1e-5f, ramp)) * Smooth((hi - collar - t) / Math.Max(1e-5f, ramp));

            var stations = new List<float> { lo, lo + collar };
            for (int i = 1; i <= 6; i++) stations.Add(lo + collar + ramp * i / 6f);
            for (int i = 0; i <= 6; i++) stations.Add(hi - collar - ramp + ramp * i / 6f);
            stations.Add(hi);
            foreach (float t in ts) stations.Add(t); // keep the designer's segment joints
            stations.Sort();
            for (int i = stations.Count - 1; i > 0; i--) if (stations[i] - stations[i - 1] < 1e-5f) stations.RemoveAt(i);

            int perFlute = Mathf.Clamp(resolution * 3 / Flutes, 3, 12);
            int around = Flutes * perFlute;
            Vector3 upRef = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.9f ? Vector3.up : Vector3.forward;
            Vector3 up = (upRef - dir * Vector3.Dot(upRef, dir)).normalized;
            Vector3 right = Vector3.Cross(up, dir).normalized;
            Vector3 Radial(float th) => right * Mathf.Cos(th) + up * Mathf.Sin(th);

            builder.Clear();
            // Outer fluted surface.
            var prev = new Vector3[around];
            var cur = new Vector3[around];
            for (int si = 0; si < stations.Count; si++)
            {
                float t = stations[si], outer = Outer(t), wall = Mathf.Max(0f, outer - bore), e = Engage(t);
                for (int k = 0; k < around; k++)
                {
                    float th = k * Mathf.PI * 2f / around;
                    float r = outer - wall * Depth * Groove(th) * e;
                    cur[k] = centre + dir * t + Radial(th) * r;
                }
                if (si > 0)
                    for (int k = 0; k < around; k++)
                    {
                        int n = (k + 1) % around;
                        Face(builder, prev[k], prev[n], cur[n], cur[k], Radial((k + 0.5f) * Mathf.PI * 2f / around));
                    }
                var swap = prev; prev = cur; cur = swap;
            }
            // Bore and both end rings.
            int boreSides = Mathf.Max(8, resolution);
            for (int k = 0; k < boreSides; k++)
            {
                float a0 = k * Mathf.PI * 2f / boreSides, a1 = (k + 1) * Mathf.PI * 2f / boreSides;
                Vector3 r0 = Radial(a0), r1 = Radial(a1), mid = Radial((a0 + a1) * 0.5f);
                Vector3 A = centre + dir * lo, B = centre + dir * hi;
                Face(builder, A + r0 * bore, B + r0 * bore, B + r1 * bore, A + r1 * bore, -mid);
                float oA = Outer(lo), oB = Outer(hi);
                Face(builder, B + r0 * bore, B + r0 * oB, B + r1 * oB, B + r1 * bore, dir);
                Face(builder, A + r0 * bore, A + r1 * bore, A + r1 * oA, A + r0 * oA, -dir);
            }

            SmoothNormals(builder, SmoothDeg);

            string key2 = $"{segment.Pointer}:{resolution}:{len:0.000}";
            if (logged.Add(key2) && logged.Count < 200)
                Plugin.Verb($"Fluted barrel: group {segment.BarrelIndex} (res {resolution}) rebuilt, {Flutes} flutes x {perFlute}, " +
                            $"length {len:0.000} m, outer {Outer(lo) * 2000f:0}-{Outer(hi) * 2000f:0} mm, bore {bore * 2000f:0} mm, {builder.indicesBuffer.Count / 3} triangles.");
        }

        /// <summary>Faces meeting at less than this angle shade as one curved surface (flute walls, the round of the barrel).</summary>
        private const float SmoothDeg = 60f;

        /// <summary>Each vertex takes the average normal of the faces round its point that lie within the angle.</summary>
        private static void SmoothNormals(MeshBuilder b, float degrees)
        {
            var vs = b.vertexBuffer; var ns = b.normalBuffer;
            if (vs == null || ns == null || ns.Count != vs.Count) return;
            int count = vs.Count;
            float cos = Mathf.Cos(degrees * Mathf.Deg2Rad);
            var p = new Vector3[count]; var n = new Vector3[count];
            var at = new System.Collections.Generic.Dictionary<(int, int, int), System.Collections.Generic.List<int>>();
            for (int i = 0; i < count; i++)
            {
                p[i] = vs[i]; n[i] = ns[i];
                var key = (Mathf.RoundToInt(p[i].x * 20000f), Mathf.RoundToInt(p[i].y * 20000f), Mathf.RoundToInt(p[i].z * 20000f));
                if (!at.TryGetValue(key, out var list)) at[key] = list = new System.Collections.Generic.List<int>(4);
                list.Add(i);
            }
            foreach (var list in at.Values)
            {
                if (list.Count < 2) continue;
                foreach (int i in list)
                {
                    Vector3 sum = Vector3.zero;
                    foreach (int j in list) if (Vector3.Dot(n[i], n[j]) >= cos) sum += n[j];
                    if (sum.sqrMagnitude > 1e-10f) ns[i] = sum.normalized;
                }
            }
        }

        /// <summary>A quad facing 'outward' (Unity front face = clockwise).</summary>
        private static void Face(MeshBuilder b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outward) < 0f) b.AddQuad(p3, p2, p1, p0);
            else b.AddQuad(p0, p1, p2, p3);
        }
    }

    [HarmonyPatch(typeof(CannonBarrelModel), nameof(CannonBarrelModel.Build))]
    internal static class FlutedBarrelModelPatch
    {
        private static void Prefix(CannonBarrelModel __instance, CannonBlueprint blueprint)
        {
            FlutedBarrel.BuildingCannon = null;
            FlutedBarrel.BuildingBlueprint = null;
            try
            {
                var cannon = __instance.cannon;
                if (cannon == null || blueprint == null || !Autocannons.Is(cannon)) return;
                FlutedBarrel.BuildingCannon = cannon;
                FlutedBarrel.BuildingBlueprint = blueprint;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Fluted barrel set-up failed: {e.Message}"); }
        }

        private static void Postfix()
        {
            FlutedBarrel.BuildingCannon = null;
            FlutedBarrel.BuildingBlueprint = null;
        }
    }

    [HarmonyPatch(typeof(CannonBarrelSegment), nameof(CannonBarrelSegment.Build),
        typeof(MeshBuilder), typeof(float), typeof(BarrelBlueprint), typeof(int))]
    internal static class FlutedBarrelSegmentPatch
    {
        private static void Postfix(CannonBarrelSegment __instance, MeshBuilder builder, float boreRadius, int resolution)
        {
            try
            {
                if (!FlutedBarrel.Wants(__instance, out _)) return;
                FlutedBarrel.Rebuild(__instance, builder, boreRadius, resolution);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Fluted barrel mesh failed: {e.Message}"); }
        }
    }
}
