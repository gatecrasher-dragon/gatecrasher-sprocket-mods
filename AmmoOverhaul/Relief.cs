using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// The in-game normal maps for SurfaceRelief. The tile size is measured once on the first plate (world area over uv
    /// area), so features keep their size in metres. Each map is generated off the main thread; until it is ready plates
    /// keep the game's normal map, then every plate waiting for it is looked at again. Packed like the game's own
    /// (DXT5nm: x in alpha, y in green, red 1), which reads the same whether the shader unpacks AG or RG-or-AG.
    /// </summary>
    internal static class Relief
    {
        private static readonly Dictionary<SurfaceRelief.Kind, Texture2D> ready = new();
        private static readonly Dictionary<SurfaceRelief.Kind, Task<Color32[]>> making = new();
        private static float tile = -1f;

        /// <summary>The map, or null while it is being made (the caller keeps the game's meanwhile).</summary>
        internal static Texture2D Get(SurfaceRelief.Kind kind, Renderer r)
        {
            if (ready.TryGetValue(kind, out var t)) return t;
            if (!making.ContainsKey(kind))
            {
                if (tile < 0f) tile = Measure(r);
                int n = SurfaceRelief.Size(kind);
                float tm = tile;
                making[kind] = Task.Run(() => Pack(kind, n, tm));
                Plugin.Verb($"Material relief: making the {kind} map ({n}x{n}, tile {tm:0.00} m).");
            }
            return null;
        }

        /// <summary>Called each frame: turns finished maps into textures and has every plate with a look checked again.</summary>
        internal static bool Tick()
        {
            if (making.Count == 0) return false;
            bool any = false;
            foreach (var kind in new List<SurfaceRelief.Kind>(making.Keys))
            {
                var task = making[kind];
                if (!task.IsCompleted) continue;
                making.Remove(kind);
                if (task.IsFaulted) { Plugin.Verb($"Material relief: the {kind} map failed: {task.Exception?.InnerException?.Message}"); continue; }
                int n = SurfaceRelief.Size(kind);
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true)
                {
                    name = $"AO_relief_{kind}", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.DontSave,
                };
                tex.SetPixels32(task.Result);
                tex.Apply(true, true);
                ready[kind] = tex;
                any = true;
                Plugin.Verb($"Material relief: the {kind} map is ready.");
            }
            return any;
        }

        private static Color32[] Pack(SurfaceRelief.Kind kind, int n, float tileMetres)
        {
            var h = SurfaceRelief.Height(kind, n, tileMetres);
            float[] nx = new float[n * n], ny = new float[n * n];
            SurfaceRelief.Normals(h, n, tileMetres, 1f, nx, ny);
            var px = new Color32[n * n];
            for (int i = 0; i < px.Length; i++)
            {
                byte x = (byte)Math.Clamp((int)(nx[i] * 127.5f + 128f), 0, 255), y = (byte)Math.Clamp((int)(ny[i] * 127.5f + 128f), 0, 255);
                px[i] = new Color32(255, y, y, x);
            }
            return px;
        }

        /// <summary>Metres per uv unit on this renderer's mesh (1 if it cannot tell).</summary>
        private static float Measure(Renderer r)
        {
            try
            {
                var mf = r?.GetComponent<MeshFilter>();
                var mesh = mf?.sharedMesh;
                if (mesh == null || !mesh.isReadable) { Plugin.Verb("Material relief: plate mesh not readable, tile 1 m."); return 1f; }
                var v = mesh.vertices; var uv = mesh.uv; var tri = mesh.triangles;
                if (uv == null || uv.Length != v.Length) return 1f;
                var tr = r.transform;
                double world = 0, tex = 0;
                int step = Math.Max(1, tri.Length / 3 / 400) * 3;
                for (int i = 0; i + 2 < tri.Length; i += step)
                {
                    Vector3 a = tr.TransformPoint(v[tri[i]]), b = tr.TransformPoint(v[tri[i + 1]]), c = tr.TransformPoint(v[tri[i + 2]]);
                    world += Vector3.Cross(b - a, c - a).magnitude;
                    Vector2 p = uv[tri[i]], q = uv[tri[i + 1]], s = uv[tri[i + 2]];
                    tex += Math.Abs((q.x - p.x) * (s.y - p.y) - (s.x - p.x) * (q.y - p.y));
                }
                float m = tex > 1e-9 && world > 1e-9 ? (float)Math.Sqrt(world / tex) : 1f;
                if (!(m > 0.05f && m < 20f)) m = 1f;
                Plugin.Logger.LogInfo($"Material relief: plates map {m:0.000} m per texture tile.");
                return m;
            }
            catch (Exception e) { Plugin.Verb($"Material relief: measuring the plate uv failed: {e.Message}"); return 1f; }
        }
    }
}
