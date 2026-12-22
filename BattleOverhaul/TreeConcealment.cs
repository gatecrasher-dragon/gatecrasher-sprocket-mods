using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.ArtificialIntelligence;
using Sprocket.GameControl;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Trees and forests hide tanks from the AI on generated maps.
    ///
    /// Vanilla AI sight (DetectionBuffer.Update -> DetectionRegister.TryGetLOSTargetPoint) is a Physics.Linecast from the
    /// observer to each detection point of the target: the target is seen when any point is clear, and VisibilityFraction is
    /// the clear share. Terrain trees only collide by their thin trunk capsules, so forests barely block it.
    /// (Sprocket.ArtificialIntelligence.Concealment, with its Occluder spheres and Linecast, is never called by the game.)
    ///
    /// Here the planted trees become a grid of foliage density (8 m cells, five height slices above the ground). A postfix on
    /// DetectionBuffer.Update marches each visible target's sight line through the grid: transmission = exp(-sum of density x
    /// path), and a target with too little left is dropped from the buffer; the rest keep VisibilityFraction scaled by it.
    /// Placed houses: their colliders block the line when their layer is not already in the AI's occlusion mask.
    /// </summary>
    internal static unsafe class TreeConcealment
    {
        private static ConfigEntry<bool> enabled;
        private static ConfigEntry<float> density, hideBelow;

        private const float Cell = 8f, Step = 2f;
        private static readonly float[] SliceTop = { 1.5f, 3.5f, 7f, 14f, 40f };
        private const int Slices = 5;

        // The grid: per cell the ground height under its trees, the tallest top, and per-slice extinction (1/m).
        private static float x0, z0;
        private static int nx, nz;
        private static float[] ground, top, k;
        private static int houseMask, cellsUsed, treesUsed;
        private static bool built, maskLogged;

        // Stats, logged once a minute while a battle runs.
        private static long updates, checks, hiddenTrees, hiddenDust, hiddenHouses, marchTicks;
        private static float nextLog;

        public static void Patch(Harmony h, ConfigFile cfg)
        {
            enabled = cfg.Bind("Generated map", "Forest concealment", true, "AI tanks cannot see through forests.");
            density = cfg.Bind("Generated map", "Forest concealment density", 1f, new ConfigDescription("Times the default.", new AcceptableValueRange<float>(0.1f, 4f)));
            hideBelow = cfg.Bind("Generated map", "Forest concealment hide below", 0.3f, new ConfigDescription("Sight transmission.", new AcceptableValueRange<float>(0.01f, 0.9f)));
            h.Patch(AccessTools.Method(typeof(GameController), nameof(GameController.Initiate)),
                prefix: new HarmonyMethod(typeof(TreeConcealment), nameof(InitiatePrefix)),
                postfix: new HarmonyMethod(typeof(TreeConcealment), nameof(InitiatePostfix)));
            h.Patch(AccessTools.Method(typeof(DetectionBuffer), nameof(DetectionBuffer.Update)),
                postfix: new HarmonyMethod(typeof(TreeConcealment), nameof(UpdatePostfix)));
        }

        private static void InitiatePrefix() { if (updates > 0) LogStats("last battle"); Clear(); }

        private static void LogStats(string when = "so far")
        {
            double us = checks > 0 ? marchTicks * 1e6 / Stopwatch.Frequency / checks : 0;
            Plugin.Logger.LogInfo($"Forest concealment ({when}): {updates} buffer updates, {checks} sight checks, hidden by trees {hiddenTrees}, by dust {hiddenDust}, by structures {hiddenHouses}, {us:0.0} us each.");
        }

        private static void InitiatePostfix()
        {
            if (!enabled.Value || !GeneratedMap.Active) return;
            try { Build(); }
            catch (Exception e) { Clear(); Plugin.Logger.LogWarning("Forest concealment: " + e); }
        }

        private static void Clear()
        {
            built = false; maskLogged = false; ground = top = k = null; houseMask = 0;
            updates = checks = hiddenTrees = hiddenDust = hiddenHouses = marchTicks = 0; nextLog = 0f; clouds.Clear();
        }

        // ---------------------------------------------------------------- build

        private struct Kind { public bool Skip; public float H, Base, LowSigma, CrownSigma; }

        /// <summary>Sight-blocking profile of one prototype at scale 1: crown from Base to H (fractions of H) with an
        /// effective blocking width per tree (metres) below and inside the crown.</summary>
        private static Kind KindOf(GameObject pf)
        {
            if (pf == null) return new Kind { Skip = true };
            string name = pf.name ?? "";
            if (name.IndexOf("Rock", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Stone", StringComparison.OrdinalIgnoreCase) >= 0)
                return new Kind { Skip = true };
            if (!TreeAssets.SizeOf(pf, out float hgt, out float w, out float tr))
                return new Kind { H = 12f, Base = 0.3f, LowSigma = 0.5f, CrownSigma = 2f }; // a template tree
            string sp = TreeAssets.SpeciesOf(pf), layer = TreeAssets.LayerOf(pf);
            float trunk = 2f * tr;
            if (layer == "bush") return new Kind { H = hgt, Base = 0f, LowSigma = 0f, CrownSigma = 0.5f * w };
            if (sp == "Spruce") return new Kind { H = hgt, Base = 0.03f, LowSigma = trunk, CrownSigma = 0.3f * w }; // branches to the ground
            if (sp == "Pine") return layer == "big"
                ? new Kind { H = hgt, Base = 0.5f, LowSigma = trunk + 0.3f, CrownSigma = 0.3f * w }
                : new Kind { H = hgt, Base = 0.15f, LowSigma = trunk + 0.2f, CrownSigma = 0.3f * w };
            return layer == "big" // broadleaves: a raised crown over trunks and some undergrowth
                ? new Kind { H = hgt, Base = 0.3f, LowSigma = trunk + 0.5f, CrownSigma = 0.35f * w }
                : new Kind { H = hgt, Base = 0.2f, LowSigma = trunk + 0.3f, CrownSigma = 0.4f * w };
        }

        private static void Build()
        {
            var sw = Stopwatch.StartNew();
            var terrains = new List<Terrain>();
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Terrain>()))
            {
                var t = o.TryCast<Terrain>();
                if (t != null && t.isActiveAndEnabled && t.terrainData != null) terrains.Add(t);
            }

            // Tree positions and kinds, per tile.
            var all = new List<(float x, float y, float z, float hs, float ws, Kind kind)>();
            var seenData = new Dictionary<IntPtr, (Kind[] kinds, Dressing.TreeInst[] trees)>();
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var t in terrains)
            {
                var td = t.terrainData;
                if (!seenData.TryGetValue(td.Pointer, out var d))
                {
                    var protos = td.treePrototypes;
                    var kinds = new Kind[protos?.Length ?? 0];
                    for (int i = 0; i < kinds.Length; i++) kinds[i] = KindOf(protos[i]?.prefab);
                    d = (kinds, Dressing.GetTrees(td));
                    seenData[td.Pointer] = d;
                }
                var tp = t.transform.position; var size = td.size;
                foreach (var tr in d.trees)
                {
                    if (tr.PrototypeIndex < 0 || tr.PrototypeIndex >= d.kinds.Length) continue;
                    var kd = d.kinds[tr.PrototypeIndex];
                    if (kd.Skip) continue;
                    float x = tp.x + tr.Position.x * size.x, z = tp.z + tr.Position.z * size.z, y = tp.y + tr.Position.y * size.y;
                    all.Add((x, y, z, tr.HeightScale, tr.WidthScale, kd));
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
                }
            }
            if (all.Count == 0) { Plugin.Logger.LogInfo("Forest concealment: no trees."); return; }

            x0 = minX - Cell; z0 = minZ - Cell;
            nx = (int)((maxX - x0) / Cell) + 2; nz = (int)((maxZ - z0) / Cell) + 2;
            int n = nx * nz;
            ground = new float[n]; top = new float[n]; k = new float[n * Slices];
            var count = new int[n];
            foreach (var t in all)
            {
                int c = (int)((t.z - z0) / Cell) * nx + (int)((t.x - x0) / Cell);
                float h = t.kind.H * t.hs, b = t.kind.Base * h;
                ground[c] += t.y; count[c]++;
                top[c] = Math.Max(top[c], h);
                float lo = t.kind.LowSigma * t.ws, cr = t.kind.CrownSigma * t.ws;
                float a = 0f;
                for (int s = 0; s < Slices; s++)
                {
                    float e = SliceTop[s];
                    // Mean blocking width over the slice: trunk band [0, b), crown band [b, h).
                    float sum = Overlap(a, e, 0f, b) * lo + Overlap(a, e, b, h) * cr;
                    k[c * Slices + s] += sum / (e - a);
                    a = e;
                }
            }
            const float Area = Cell * Cell;
            cellsUsed = 0;
            for (int c = 0; c < n; c++)
            {
                if (count[c] == 0) continue;
                cellsUsed++;
                ground[c] /= count[c];
                for (int s = 0; s < Slices; s++) k[c * Slices + s] /= Area;
            }
            treesUsed = all.Count;

            // Placed structures: the layers of their colliders.
            houseMask = 0;
            var root = GameObject.Find("BattleOverhaul structures");
            int cols = 0;
            if (root != null)
                foreach (var col in root.GetComponentsInChildren<Collider>(true)) { houseMask |= 1 << col.gameObject.layer; cols++; }

            built = true;
            Plugin.Logger.LogInfo($"Forest concealment: {treesUsed} trees on {terrains.Count} tiles in {cellsUsed} cells of {Cell} m " +
                                  $"(grid {nx}x{nz}), structures {cols} colliders mask 0x{houseMask:X}, built in {sw.ElapsedMilliseconds} ms.");
        }

        private static float Overlap(float a0, float a1, float b0, float b1) => Math.Max(0f, Math.Min(a1, b1) - Math.Max(a0, b0));

        // ---------------------------------------------------------------- sight

        /// <summary>Share of light that gets through the foliage from a to b (1 = clear).</summary>
        internal static float Transmission(Vector3 a, Vector3 b, float stopTau) => (float)Math.Exp(-(DustTau(a, b) + TreeTau(a, b, stopTau)));

        /// <summary>The same test the AI's sight gets: foliage and dust thinner than the hide threshold, and no placed house
        /// in the way. For the player's own sighting on the map.</summary>
        internal static bool Hidden(Vector3 a, Vector3 b)
        {
            if (!built && clouds.Count == 0 && houseMask == 0) return false;
            float hide = hideBelow.Value, stopTau = -(float)Math.Log(hide) + 0.01f;
            if (Transmission(a, b, stopTau) < hide) return true;
            return houseMask != 0 && Physics.Linecast(a, b, houseMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Optical depth of the foliage grid along a to b.</summary>
        private static float TreeTau(Vector3 a, Vector3 b, float stopTau)
        {
            if (!built) return 0f;
            var d = b - a;
            float len = d.magnitude;
            if (len < 1f) return 0f;
            d /= len;
            float tau = 0f, dens = density.Value;
            for (float t = Step * 0.5f; t < len; t += Step)
            {
                float px = a.x + d.x * t, pz = a.z + d.z * t;
                int cx = (int)((px - x0) / Cell), cz = (int)((pz - z0) / Cell);
                if (cx < 0 || cz < 0 || cx >= nx || cz >= nz) continue;
                int c = cz * nx + cx;
                float tp = top[c];
                if (tp <= 0f) continue;
                float hh = a.y + d.y * t - ground[c];
                if (hh >= tp) continue;
                int s = 0;
                while (s < Slices - 1 && hh >= SliceTop[s]) s++;
                tau += k[c * Slices + s] * Step * dens;
                if (tau > stopTau) break;
            }
            return tau;
        }

        // ---------------------------------------------------------------- dust clouds

        private struct Cloud { public float X, Z, R, Y0, Y1, Added, Start, Hold, Fade; public bool Thermal; }
        private static readonly List<Cloud> clouds = new();
        /// <summary>Extinction of full dust (1/m): about 15 m of it hides a tank, like dense spruce.</summary>
        private const float DustK = 0.085f;

        /// <summary>A temporary concealing volume: a vertical cylinder of radius from centre.y up to top (world y). Thickens
        /// from now to full at Time.time start, stays full for hold seconds, then thins linearly to nothing over fade seconds.</summary>
        internal static void AddCloud(Vector3 centre, float radius, float top, float start, float hold, float fade, bool blocksThermal = false)
        {
            if (radius <= 0f || top <= centre.y) return;
            float now = Time.time;
            clouds.RemoveAll(c => now >= c.Start + c.Hold + c.Fade);
            if (clouds.Count >= 64) clouds.RemoveAt(0);
            clouds.Add(new Cloud { X = centre.x, Z = centre.z, R = radius, Y0 = centre.y, Y1 = top, Added = now, Start = start,
                                   Hold = Math.Max(0f, hold), Fade = Math.Max(0.01f, fade), Thermal = blocksThermal });
        }

        /// <summary>Optical depth of the dust clouds along a to b (exact segment-cylinder overlap).</summary>
        /// <summary>Transmission through the clouds a thermal sight cannot see through (white phosphorus smoke; dust is no bar to
        /// thermal). For a thermal sight, when one exists; normal sight uses Transmission.</summary>
        internal static float ThermalTransmission(Vector3 a, Vector3 b) => (float)Math.Exp(-DustTau(a, b, true));

        private static float DustTau(Vector3 a, Vector3 b, bool thermalOnly = false)
        {
            if (clouds.Count == 0) return 0f;
            float now = Time.time, tau = 0f;
            var d = b - a;
            float len = d.magnitude;
            if (len < 0.01f) return 0f;
            for (int i = clouds.Count - 1; i >= 0; i--)
            {
                var c = clouds[i];
                if (now >= c.Start + c.Hold + c.Fade) { clouds.RemoveAt(i); continue; }
                if (thermalOnly && !c.Thermal) continue;
                float f;
                if (now < c.Start) f = c.Start > c.Added ? (now - c.Added) / (c.Start - c.Added) : 1f;
                else if (now <= c.Start + c.Hold) f = 1f;
                else f = 1f - (now - c.Start - c.Hold) / c.Fade;
                if (f <= 0f) continue;
                // Segment a + d*u, u in [0,1]: inside the circle in xz...
                float ox = a.x - c.X, oz = a.z - c.Z;
                float qa = d.x * d.x + d.z * d.z, qb = 2f * (ox * d.x + oz * d.z), qc = ox * ox + oz * oz - c.R * c.R;
                float u0, u1;
                if (qa < 1e-6f) { if (qc > 0f) continue; u0 = 0f; u1 = 1f; }
                else
                {
                    float disc = qb * qb - 4f * qa * qc;
                    if (disc <= 0f) continue;
                    float sq = (float)Math.Sqrt(disc);
                    u0 = (-qb - sq) / (2f * qa); u1 = (-qb + sq) / (2f * qa);
                }
                // ...and between the ground and the top.
                if (Math.Abs(d.y) < 1e-6f) { if (a.y < c.Y0 || a.y > c.Y1) continue; }
                else
                {
                    float v0 = (c.Y0 - a.y) / d.y, v1 = (c.Y1 - a.y) / d.y;
                    if (v0 > v1) (v0, v1) = (v1, v0);
                    u0 = Math.Max(u0, v0); u1 = Math.Min(u1, v1);
                }
                u0 = Math.Max(u0, 0f); u1 = Math.Min(u1, 1f);
                if (u1 > u0) tau += (u1 - u0) * len * DustK * f;
            }
            return tau;
        }

        private static void UpdatePostfix(DetectionBuffer __instance, Vector3 observerPosition)
        {
            if (!built && clouds.Count == 0) return;
            try
            {
                updates++;
                float now = Time.time;
                if (nextLog == 0f) nextLog = now + 60f;
                else if (now >= nextLog) { nextLog = now + 60f; LogStats(); }

                IntPtr self = __instance.Pointer;
                IntPtr arr = *(IntPtr*)(self + 0x30);           // visible: ShortTargetInfo[]
                int n = *(int*)(self + 0x38);                   // visibleCount
                if (arr == IntPtr.Zero || n <= 0) return;
                n = Math.Min(n, *(int*)(arr + 0x18));
                int occl = *(int*)(self + 0x1C);                // OcclusionLayerMask
                int extra = houseMask & ~occl;
                if (!maskLogged)
                {
                    maskLogged = true;
                    Plugin.Logger.LogInfo($"Forest concealment: AI occlusion mask 0x{occl:X}; structure layers 0x{houseMask:X} {(extra == 0 ? "already in it" : "checked here")}.");
                }
                float hide = hideBelow.Value, stopTau = -(float)Math.Log(hide) + 0.01f;
                byte* items = (byte*)arr + 0x20;                // 32 bytes each; VisibleCentroid at 16, VisibilityFraction at 28
                int w = 0;
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < n; i++)
                {
                    byte* e = items + i * 32;
                    var c = *(Vector3*)(e + 16);
                    checks++;
                    float dust = DustTau(observerPosition, c);
                    float tr = (float)Math.Exp(-(dust + TreeTau(observerPosition, c, stopTau)));
                    if (tr < hide) { if (dust > stopTau) hiddenDust++; else hiddenTrees++; continue; }
                    if (extra != 0 && Physics.Linecast(observerPosition, c, extra, QueryTriggerInteraction.Ignore)) { hiddenHouses++; continue; }
                    *(float*)(e + 28) *= tr;
                    if (w != i) Buffer.MemoryCopy(e, items + w * 32, 32, 32); // same array, same references: no write barrier needed
                    w++;
                }
                marchTicks += Stopwatch.GetTimestamp() - t0;
                if (w != n) *(int*)(self + 0x38) = w;
            }
            catch (Exception ex) { built = false; Plugin.Logger.LogWarning("Forest concealment off: " + ex.Message); }
        }
    }
}
