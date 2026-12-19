using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Battle areas larger than the template's terrain: the grid of full-resolution tiles grows by cloning one of them
    /// (GameObject with its Terrain, TerrainCollider and BRG registerer, plus a copy of its TerrainData). Lower-resolution
    /// tiles under the grown grid are switched off. Clones and their data are destroyed when the battle ends.
    /// </summary>
    internal static class TileGrid
    {
        private static readonly List<UnityEngine.Object> made = new();

        /// <summary>Makes sure full-resolution tiles cover the square of half-size <paramref name="half"/> around (cx, cz).
        /// Returns the number of tiles added; <paramref name="terrains"/> is updated.</summary>
        public static int Cover(List<Terrain> terrains, float cx, float cz, float half)
        {
            int best = 0;
            foreach (var t in terrains) best = Math.Max(best, t.terrainData.heightmapResolution);
            var main = terrains.FindAll(t => t.terrainData.heightmapResolution == best);
            if (main.Count == 0) return 0;
            var src = main[0];
            var size = src.terrainData.size;
            var o = src.transform.position;
            int i0 = (int)Math.Floor((cx - half - o.x) / size.x), i1 = (int)Math.Floor((cx + half - o.x) / size.x);
            int j0 = (int)Math.Floor((cz - half - o.z) / size.z), j1 = (int)Math.Floor((cz + half - o.z) / size.z);
            var have = new HashSet<(int, int)>();
            foreach (var t in main)
            {
                var p = t.transform.position;
                have.Add(((int)Math.Round((p.x - o.x) / size.x), (int)Math.Round((p.z - o.z) / size.z)));
            }
            int added = 0, hidden = 0, stripped = 0;
            var strippedNames = new List<string>();
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    if (have.Contains((i, j))) continue;
                    var pos = new Vector3(o.x + i * size.x, o.y, o.z + j * size.z);
                    var go = UnityEngine.Object.Instantiate(src.gameObject, pos, src.transform.rotation, src.transform.parent);
                    go.name = $"Generated tile ({i}, {j})";
                    // A clone is the terrain alone: the source's children (Dunes' Main Terrain holds its outer ring
                    // tiles) would be copied with it and drawn at the clone's offset.
                    for (int c = go.transform.childCount - 1; c >= 0; c--)
                    {
                        var ch = go.transform.GetChild(c).gameObject;
                        if (strippedNames.Count < 6 && !strippedNames.Contains(ch.name)) strippedNames.Add(ch.name);
                        stripped++;
                        ch.SetActive(false);
                        UnityEngine.Object.Destroy(ch);
                    }
                    var td = UnityEngine.Object.Instantiate(src.terrainData);
                    td.name = go.name;
                    var t = go.GetComponent<Terrain>();
                    t.terrainData = td;
                    var tc = go.GetComponent<TerrainCollider>();
                    if (tc != null) { tc.terrainData = td; tc.enabled = true; }
                    made.Add(td);
                    made.Add(go);
                    terrains.Add(t);
                    added++;
                }
            // Lower-resolution terrains under the grid fight it: Dunes' MapMagic "Draft Terrain" LODs (one per tile, the
            // central one included) hold the map's own dunes and are switched back on after we hide them, so they are
            // destroyed (the scene is loaded fresh for every battle). Done whether or not the grid grew.
            float gx0 = o.x + i0 * size.x, gx1 = o.x + (i1 + 1) * size.x, gz0 = o.z + j0 * size.z, gz1 = o.z + (j1 + 1) * size.z;
            foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Terrain>()))
            {
                var t = obj.TryCast<Terrain>();
                if (t == null || t.terrainData == null || !t.gameObject.scene.IsValid()) continue;
                if (t.terrainData.heightmapResolution >= best || TileGrid.IsClone(t.terrainData)) continue;
                var p = t.transform.position; var s = t.terrainData.size;
                if (p.x + s.x <= gx0 || p.x >= gx1 || p.z + s.z <= gz0 || p.z >= gz1) continue;
                terrains.RemoveAll(x => x.Pointer == t.Pointer);
                t.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(t.gameObject);
                hidden++;
            }
            string backdrops = HideBackdrops(gx0, gz0, gx1, gz1);
            Plugin.Logger.LogInfo($"Tile grid: {added} tiles cloned from '{src.name}' ({size.x:0} m, heightmap {best}); grid now x {gx0:0}..{gx1:0}, z {gz0:0}..{gz1:0}; {hidden} low-resolution terrains removed; {stripped} child objects stripped from clones ({string.Join(", ", strippedNames)}); backdrop meshes hidden: {backdrops}.");
            return added;
        }

        /// <summary>
        /// The template's horizon backdrop (large meshes beyond its play area, e.g. Dunes' distant dunes) would cut through
        /// the grown grid: every large mesh over the grid is switched off, with its collider.
        /// </summary>
        private static string HideBackdrops(float gx0, float gz0, float gx1, float gz1)
        {
            var names = new List<string>();
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<MeshRenderer>()))
            {
                var r = o.TryCast<MeshRenderer>();
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var b = r.bounds;
                if (Math.Max(b.size.x, b.size.z) < 150f) continue;
                if (b.max.x <= gx0 || b.min.x >= gx1 || b.max.z <= gz0 || b.min.z >= gz1) continue;
                r.enabled = false;
                foreach (var c in r.GetComponents<Collider>()) c.enabled = false;
                if (names.Count < 12) names.Add($"{r.name} ({b.size.x:0}x{b.size.z:0} m)");
                else if (names.Count == 12) names.Add("...");
            }
            return names.Count == 0 ? "none" : string.Join(", ", names);
        }

        public static bool IsClone(TerrainData td) { foreach (var o in made) if (o.Pointer == td.Pointer) return true; return false; }

        public static void Release()
        {
            int n = 0;
            foreach (var o in made) if (o != null && !o.WasCollected) { UnityEngine.Object.Destroy(o); n++; }
            made.Clear();
            if (n > 0) Plugin.Logger.LogInfo($"Tile grid: {n} cloned objects destroyed.");
        }
    }
}
