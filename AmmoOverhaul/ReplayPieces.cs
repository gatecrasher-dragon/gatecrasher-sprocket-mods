using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Textured pieces in the penetration replay: the shell in flight, the APHE slug, the bent rod and the
    /// fragments. Built from the shared art code (MissileArt keys) and drawn by a pool of plain renderers
    /// that is filled again every frame: Begin, Place for each piece in view, End hides the rest.
    /// </summary>
    internal static class ReplayPieces
    {
        private sealed class Slot
        {
            public GameObject Go;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public string Key;
        }

        private const int MaxPieces = 400;
        private static readonly List<Slot> pool = new();
        private static GameObject root;
        private static int used, placedFrame = -10;
        private static bool failed;

        /// <summary>The art model for an ammo type in flight (null: none).</summary>
        /// <summary>The simulator's rod as length over diameter, to 0.5 (one flight model per step).</summary>
        private static string RodLd()
        {
            float ld = 20f;
            try { ld = PenSim.RodSpec(AmmoKinds.APFSDS).LengthOverDiameter; } catch { }
            ld = Mathf.Clamp(Mathf.Round(ld * 2f) / 2f, 5f, 60f);
            return ld.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The bent rod at the simulator's rod proportions.</summary>
        internal static string BentKey() => "shell-apfsds-bent:" + RodLd();

        internal static string ShellKey(int kind) => kind switch
        {
            AmmoKinds.AP => "shell-ap",
            AmmoKinds.APHE => "shell-aphe",
            AmmoKinds.HE => "shell-he",
            AmmoKinds.HEAT => "shell-heat",
            AmmoKinds.APC => "shell-apc",
            AmmoKinds.APCHE => "shell-apche",
            AmmoKinds.APCBC => "shell-apcbc",
            AmmoKinds.APCBCHE => "shell-apcbche",
            AmmoKinds.APCR => "shell-apcr",
            AmmoKinds.APDS => "shell-apds",
            AmmoKinds.APFSDS => "shell-apfsds:" + RodLd(),
            AmmoKinds.HEATFS => "shell-heatfs",
            _ => null,
        };

        /// <summary>Metres per model unit for a shell drawn at this calibre (rods: the replay calibre is the rod's own diameter).</summary>
        internal static float UnitScale(int kind, float calibreM) => kind switch
        {
            AmmoKinds.APFSDS => calibreM / (2f * (float)Prerender.ShellShapes.RodR),
            AmmoKinds.APDS => calibreM / (2f * (float)Prerender.ShellShapes.CoreR),
            _ => calibreM,
        };

        /// <summary>Spin-stabilised (rifled) rounds; fin-stabilised ones fly without spin.</summary>
        internal static bool Spins(int kind) => kind != AmmoKinds.APFSDS && kind != AmmoKinds.HEATFS;

        internal static MissileArt.Art Art(string key)
        {
            if (failed || key == null) return null;
            try { return MissileArt.Get(key); }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Penetration replay: piece models unavailable ({e.Message}).");
                return null;
            }
        }

        internal static void Begin() => used = 0;

        /// <summary>Puts a model in view: rotation as given, scaled by metres per model unit, with the model point
        /// <paramref name="anchor"/> (model units, Unity axes) at <paramref name="at"/>.</summary>
        internal static bool Place(MissileArt.Art art, Vector3 at, Quaternion rotation, float scale, Vector3 anchor)
        {
            if (art == null || failed || used >= MaxPieces) return false;
            try
            {
                var s = Take(art);
                if (s == null) return false;
                var tr = s.Go.transform;
                tr.SetPositionAndRotation(at - rotation * (anchor * scale), rotation);
                tr.localScale = Vector3.one * scale;
                if (!s.Go.activeSelf) s.Go.SetActive(true);
                placedFrame = Time.frameCount;
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Penetration replay: piece models failed ({e.Message}); drawing paths only.");
                HideAll();
                return false;
            }
        }

        private static Slot Take(MissileArt.Art art)
        {
            if (root == null)
            {
                pool.Clear();
                root = new GameObject("AmmoOverhaul_ReplayPieces") { hideFlags = HideFlags.DontSave };
            }
            Slot s;
            if (used < pool.Count) s = pool[used];
            else
            {
                RackAssets.TryFind();
                var go = new GameObject("Piece") { hideFlags = HideFlags.DontSave };
                go.transform.SetParent(root.transform, false);
                go.layer = RackAssets.Layer;
                s = new Slot { Go = go, Filter = go.AddComponent<MeshFilter>(), Renderer = go.AddComponent<MeshRenderer>() };
                s.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                try { s.Renderer.renderingLayerMask = RackAssets.RenderingLayerMask; } catch { }
                pool.Add(s);
            }
            used++;
            if (s.Key != art.Key)
            {
                s.Filter.sharedMesh = art.Mesh;
                s.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(art.Materials);
                s.Key = art.Key;
            }
            return s;
        }

        /// <summary>Hides the pool slots not placed since Begin.</summary>
        internal static void End()
        {
            if (root == null) return;
            for (int i = used; i < pool.Count; i++)
                if (pool[i].Go != null && pool[i].Go.activeSelf) pool[i].Go.SetActive(false);
        }

        internal static void HideAll()
        {
            try { if (root != null) UnityEngine.Object.Destroy(root); } catch { }
            root = null;
            pool.Clear();
            used = 0;
        }

        /// <summary>Every frame: remove the pieces if the replay did not place any in the last frame (view closed, replay over).</summary>
        internal static void HideIfStale()
        {
            if (root != null && Time.frameCount - placedFrame > 1) HideAll();
        }
    }
}
