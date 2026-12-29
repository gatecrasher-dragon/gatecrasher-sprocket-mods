using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.AssetManagement;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AssetManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace TrackExpansion
{
    /// <summary>
    /// Our meshes and materials as game assets (design\research-asset-injection.md). Every asset reference the game makes
    /// goes through SoftReferenceFactory.Create(guid); for one of our GUIDs the postfix hands back a reference already in
    /// the Loaded state, holding a completed operation whose result is our own VehicleMesh (LODs, shadow proxy,
    /// interaction hull) or VehicleMaterialConfiguration (our four maps). Everything after that is vanilla: wheel
    /// merging, LODs, colliders, the left-side mirror, the instanced belt, spare wheels and links, paint and grime.
    /// </summary>
    internal static class Injection
    {
        private sealed class Entry
        {
            internal Parts.Def Def;
            internal bool Material;
            internal bool Built;
            internal AsyncOperationHandle Handle;
        }

        private static readonly Dictionary<string, Entry> byGuid = new(StringComparer.OrdinalIgnoreCase);
        private static int mainThread = -1;
        private static readonly HashSet<string> warned = new();

        /// <summary>Our asset GUID for a part's mesh or material: 32 hex digits, fixed for the part.</summary>
        internal static string AssetGuid(Parts.Def d, string what)
        {
            using var md5 = MD5.Create();
            var h = md5.ComputeHash(Encoding.UTF8.GetBytes("TrackExpansion/" + d.Asset + "/" + what));
            var sb = new StringBuilder(32);
            foreach (var b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>The alternating mesh's own part record (its asset, the part's kind and stand-ins).</summary>
        private static Parts.Def Alt(Parts.Def d) => new() { Guid = d.Guid, Name = d.Name + " alternating", Title = d.Title, Asset = d.AltAsset, Kind = d.Kind, StandInMesh = d.StandInMesh, StandInMaterial = d.StandInMaterial };
        internal static string AltGuid(Parts.Def d) => AssetGuid(Alt(d), "mesh");

        internal static void Init()
        {
            mainThread = Environment.CurrentManagedThreadId;
            foreach (var d in Parts.Every)
            {
                byGuid[AssetGuid(d, "mesh")] = new Entry { Def = d };
                byGuid[AssetGuid(d, "material")] = new Entry { Def = d, Material = true };
                if (d.AltAsset != null) byGuid[AltGuid(d)] = new Entry { Def = Alt(d) };
            }
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in byGuid.Values) keys.Add(e.Def.Asset);
            Assets.ReadAhead(keys);

        }
        internal static bool IsOurs(string guid) => guid != null && guid.Length == 32 && byGuid.ContainsKey(guid);

        private static List<Entry> queue;
        private static int queueAt, firstFrame = -1;
        private static System.Diagnostics.Stopwatch buildClock;

        /// <summary>Starts building every asset, a few per frame (LaunchRunner), so the game keeps drawing and the launch
        /// bar can say what is being built. Anything asked for before its turn is built at once, as before.</summary>
        internal static void BuildAll()
        {
            if (queue != null) return;
            queue = new List<Entry>(byGuid.Values);
            queueAt = 0;
            buildClock = System.Diagnostics.Stopwatch.StartNew();
            Announce();
        }

        private static string TitleOf(Parts.Def d) => string.IsNullOrEmpty(d.Title) ? d.Asset : d.Title;

        private static void Announce()
        {
            while (queueAt < queue.Count && queue[queueAt].Built) queueAt++;
            if (queueAt >= queue.Count) return;
            string what = Assets.CompressedNow > 0 || !Assets.CacheSeen ? "Caching textures (first launch)" : "Loading";
            LaunchProgress.Report("Track Expansion", $"{what}: {TitleOf(queue[queueAt].Def)}", queueAt, queue.Count);
            if (firstFrame < 0) { firstFrame = UnityEngine.Time.frameCount; Plugin.Logger.LogInfo($"Launch: building starts at frame {firstFrame}, {UnityEngine.Time.realtimeSinceStartup:0.0} s after start."); }
        }

        /// <summary>Each frame: builds assets until the time budget is spent (always at least one).</summary>
        internal static void BuildSome(int budgetMs)
        {
            if (queue == null || queueAt >= queue.Count) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do { Build(queue[queueAt++]); }
            while (queueAt < queue.Count && clock.ElapsedMilliseconds < budgetMs);
            Announce();
            if (queueAt < queue.Count) return;
            foreach (var e in queue) if (!e.Built) Build(e);   // one more try for any that failed in its turn
            LaunchProgress.Done("Track Expansion");
            Plugin.Logger.LogInfo($"Launch: all assets built in {buildClock.ElapsedMilliseconds} ms, spread over {UnityEngine.Time.frameCount - firstFrame} frames ({Assets.FromCache} textures from the ready cache, {Assets.CompressedNow} compressed now).");
        }

        private static bool Build(Entry e)
        {
            if (e.Built) return true;
            if (Environment.CurrentManagedThreadId != mainThread)
            {
                if (warned.Add(e.Def.Name)) Plugin.Logger.LogWarning($"{e.Def.Name}: first asked for off the main thread; not built yet.");
                return false;
            }
            try
            {
                var part = Assets.Get(e.Def);
                if (part == null) return false;
                if (e.Material)
                {
                    var cfg = ScriptableObject.CreateInstance(Il2CppType.Of<VehicleMaterialConfiguration>()).Cast<VehicleMaterialConfiguration>();
                    cfg.name = "TE " + e.Def.Asset + " material";
                    // Kept from the start: reading the stand-in waits on the game's loader, and an unused-asset sweep during
                    // that wait (the game is still loading its first scene) would otherwise destroy this object.
                    cfg.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(cfg);
                    StandIn(e.Def, cfg, part);
                    cfg.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(cfg);
                    var h = Addressables.ResourceManager.CreateCompletedOperation<IVehicleMaterialFactory>(new IVehicleMaterialFactory(cfg.Pointer), null);
                    e.Handle = h;
                }
                else
                {
                    var vm = ScriptableObject.CreateInstance(Il2CppType.Of<VehicleMesh>()).Cast<VehicleMesh>();
                    vm.name = "TE " + e.Def.Asset + " mesh";
                    vm.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(vm);
                    int lods = e.Def.Kind == Parts.Kind.Link ? 2 : 3;
                    var arr = new Mesh[lods];
                    for (int i = 0; i < lods; i++) arr[i] = part.Lods[Math.Min(i, part.Lods.Length - 1)];
                    vm.levelsOfDetail = new Il2CppReferenceArray<Mesh>(arr);
                    vm.shadowProxy = part.Lods[^1];   // shadows from the lightest LOD, as vanilla's proxies are
                    vm.interactionMesh = part.Hull;
                    vm.damageModelMesh = part.Hull;
                    vm.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(vm);
                    var h = Addressables.ResourceManager.CreateCompletedOperation<IVehicleMesh>(new IVehicleMesh(vm.Pointer), null);
                    e.Handle = h;
                }
                e.Built = true;
                Plugin.Logger.LogInfo($"Asset ready: {e.Def.Name} {(e.Material ? "material" : "mesh")}.");
                return true;
            }
            catch (Exception ex)
            {
                if (warned.Add(e.Def.Name + e.Material)) Plugin.Logger.LogError($"{e.Def.Name}: asset build failed: {ex}");
                return false;
            }
        }

        /// <summary>Copies the stand-in part's paint slot and flags; if the stand-in builds its material from a source
        /// material, ours is a copy of it with our maps set.</summary>
        private static void StandIn(Parts.Def d, VehicleMaterialConfiguration cfg, Assets.Part part)
        {
            VehicleMaterialConfiguration v = null;
            try
            {
                var op = Addressables.LoadAssetAsync<VehicleMaterialConfiguration>((Il2CppSystem.String)d.StandInMaterial);
                v = op.WaitForCompletion();
            }
            catch (Exception ex) { Plugin.Logger.LogWarning($"{d.Name}: stand-in material not read ({ex.Message}); using defaults."); }

            cfg.slot = v != null ? v.slot : VehicleMaterialSlot.Exterior;
            cfg.flags = v != null ? v.flags : (d.Kind == Parts.Kind.Link ? VehicleMaterialFlags.Unpainted : VehicleMaterialFlags.None);
            cfg.flags &= ~VehicleMaterialFlags.UniformGrime;   // our DPM maps carry authored grime (user, 2026-12-23)
            cfg.baseColourMap = part.Base; cfg.armMap = part.Arm; cfg.normalMap = part.Normal; cfg.dpmMap = part.Dpm;
            if (v != null && v.materialSource != null)
            {
                var copy = new Material(v.materialSource) { name = "TE " + d.Asset, hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (copy.HasProperty("_BaseColour")) copy.SetTexture("_BaseColour", part.Base);
                if (copy.HasProperty("_ARM")) copy.SetTexture("_ARM", part.Arm);
                if (copy.HasProperty("_NormalMap")) copy.SetTexture("_NormalMap", part.Normal);
                if (copy.HasProperty("_DPM")) copy.SetTexture("_DPM", part.Dpm);
                UnityEngine.Object.DontDestroyOnLoad(copy);
                cfg.materialSource = copy;
            }
            Plugin.Logger.LogInfo($"{d.Name}: stand-in {(v != null ? v.name : "none")}, slot {cfg.slot}, flags {cfg.flags}, source {(v?.materialSource != null ? v.materialSource.name : "none")}" +
                                  (v?.normalMap != null ? $", stand-in normal {v.normalMap.format}" : "") +
                                  (v?.baseColourMap != null ? $"; stand-in base {v.baseColourMap.graphicsFormat} sRGB {v.baseColourMap.isDataSRGB}" : "") +
                                  $"; ours base {part.Base.graphicsFormat} sRGB {part.Base.isDataSRGB}");
        }

        /// <summary>Makes a fresh reference to one of our assets read as already loaded.</summary>
        internal static void Prime(string guid, SoftReference r)
        {
            if (r == null || !byGuid.TryGetValue(guid, out var e)) return;
            if (!Build(e)) return;
            if (r.state == SoftReference.LoadState.Loaded) return;
            r.reference.m_Operation = e.Handle.Acquire();
            r.state = SoftReference.LoadState.Loaded;
        }
    }

    [HarmonyPatch(typeof(SoftReferenceFactory), nameof(SoftReferenceFactory.Create))]
    internal static class SoftReferencePatch
    {
        private static void Postfix(string guid, SoftReference __result)
        {
            if (!Injection.IsOurs(guid)) return;
            try { Injection.Prime(guid, __result); }
            catch (Exception e) { Plugin.Logger.LogError($"Asset {guid}: {e}"); }
        }
    }
}
