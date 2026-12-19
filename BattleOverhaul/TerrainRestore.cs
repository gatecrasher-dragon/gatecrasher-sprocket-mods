using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.GameControl;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Generated maps write into the template's own TerrainData (the BRG renderer caches it, so a copy is not drawn).
    /// That data may outlive the scene, so the original heights and size are kept and written back when the battle
    /// ends (GameController.Release), or at the latest before the next battle initiates.
    /// </summary>
    internal static unsafe class TerrainRestore
    {
        private sealed class Saved
        {
            public TerrainData Data;
            public Vector3 Size;
            public int Res;
            public float[] Heights;
            public Dressing.TreeInst[] Trees;
            public float[] Alpha;
            public int AlphaRes;
            public byte[][] Details;
            public int DetailRes;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TerrainLayer> Layers;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TreePrototype> TreeProtos;
            public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<DetailPrototype> DetailProtos;
        }

        private static readonly List<Saved> saved = new List<Saved>();
        private static bool armed;
        private static delegate* unmanaged<IntPtr, int, int, int, int, IntPtr> getHeights;

        public static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(GameController), nameof(GameController.Release)),
                prefix: new HarmonyMethod(typeof(TerrainRestore), nameof(ReleasePrefix)));
        }

        /// <summary>Copies a tile's heights before generation overwrites them.</summary>
        public static void Remember(TerrainData td)
        {
            foreach (var s in saved) if (s.Data.Pointer == td.Pointer) return;
            if (getHeights == null)
            {
                IntPtr p = IL2CPP.il2cpp_resolve_icall("UnityEngine.TerrainData::Internal_GetHeights_Injected");
                if (p == IntPtr.Zero) throw new InvalidOperationException("Internal_GetHeights_Injected icall not found");
                getHeights = (delegate* unmanaged<IntPtr, int, int, int, int, IntPtr>)p;
            }
            int res = td.heightmapResolution;
            IntPtr self = Marshal.ReadIntPtr(td.Pointer, 0x10);
            IntPtr arr = getHeights(self, 0, 0, res, res); // Il2Cpp float[res, res]: header 0x20, then row-major data
            if (arr == IntPtr.Zero) throw new InvalidOperationException("GetHeights returned null");
            var h = new float[res * res];
            Marshal.Copy(arr + 0x20, h, 0, h.Length);
            var sv = new Saved { Data = td, Size = td.size, Res = res, Heights = h, Layers = td.terrainLayers, TreeProtos = td.treePrototypes, DetailProtos = td.detailPrototypes };
            try { sv.Trees = Dressing.GetTrees(td); } catch (Exception e) { Plugin.Logger.LogWarning($"Terrain restore: trees of '{td.name}' not saved: {e.Message}"); }
            try { sv.Alpha = Dressing.GetAlphamaps(td, out sv.AlphaRes, out _); } catch (Exception e) { Plugin.Logger.LogWarning($"Terrain restore: ground paint of '{td.name}' not saved: {e.Message}"); }
            try { sv.Details = Dressing.GetDetails(td, out sv.DetailRes); } catch (Exception e) { Plugin.Logger.LogWarning($"Terrain restore: grass of '{td.name}' not saved: {e.Message}"); }
            saved.Add(sv);
        }

        public static float[] Original(TerrainData td) { foreach (var s in saved) if (s.Data.Pointer == td.Pointer) return (float[])s.Heights.Clone(); return null; }

        /// <summary>Whether the tile's trees and ground paint were saved (only then may generation change them).</summary>
        public static (bool trees, bool alpha, bool details) Has(TerrainData td) { foreach (var s in saved) if (s.Data.Pointer == td.Pointer) return (s.Trees != null, s.Alpha != null, s.Details != null); return (false, false, false); }

        public static byte[][] Details(TerrainData td) { foreach (var s in saved) if (s.Data.Pointer == td.Pointer) return s.Details; return null; }

        public static void Arm() => armed = true;

        /// <summary>Writes every remembered tile back. Safe to call any time; does nothing when nothing is pending.</summary>
        public static void RestoreAll(string why)
        {
            if (!armed && saved.Count == 0) return;
            int done = 0, gone = 0;
            foreach (var s in saved)
            {
                try
                {
                    if (s.Data == null || s.Data.WasCollected || Marshal.ReadIntPtr(s.Data.Pointer, 0x10) == IntPtr.Zero) { gone++; continue; }
                    if (s.Data.heightmapResolution != s.Res) s.Data.heightmapResolution = s.Res; // Terrain detail raised it
                    s.Data.size = s.Size;
                    GeneratedMap.ResolveSetHeights();
                    // Prototypes and layers first: the trees, paint and grass written next index into them.
                    if (s.Layers != null) s.Data.terrainLayers = s.Layers;
                    if (s.TreeProtos != null) s.Data.treePrototypes = s.TreeProtos;
                    if (s.DetailProtos != null) s.Data.detailPrototypes = s.DetailProtos;
                    s.Data.RefreshPrototypes();
                    GeneratedMap.SetHeights(s.Data, s.Heights, s.Res);
                    if (s.Trees != null) Dressing.SetTrees(s.Data, s.Trees);
                    if (s.Alpha != null && s.Data.alphamapResolution != s.AlphaRes) s.Data.alphamapResolution = s.AlphaRes; // raised with Terrain detail
                    if (s.Alpha != null) Dressing.SetAlphamaps(s.Data, s.Alpha, s.AlphaRes);
                    if (s.Details != null) Dressing.SetDetails(s.Data, s.Details, s.DetailRes);
                    done++;
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Terrain restore of '{s.Data?.name}' failed: {e.Message}"); }
            }
            Plugin.Logger.LogInfo($"Generated map: original terrain written back on {done} tiles ({gone} already unloaded), {why}.");
            saved.Clear();
            armed = false;
        }

        private static void ReleasePrefix()
        {
            try { RestoreAll("battle ended"); } catch (Exception e) { Plugin.Logger.LogWarning($"Terrain restore failed: {e.Message}"); }
            try { TileGrid.Release(); } catch { }
            Roads.Current = null; Ways.Current = null;
            Structures.Reset();
            GroundTextures.Restore();
            PerPixelNormals.Reset();
            RoadDecals.Reset();
            GrassDistance.Restore();
            Haze.Restore();
            MoveOrders.Clear();
            Regions.Current = null;
        }
    }
}
