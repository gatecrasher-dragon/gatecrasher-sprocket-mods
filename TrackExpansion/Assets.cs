using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace TrackExpansion
{
    /// <summary>
    /// The baked parts carried inside the DLL (Prerender trackbake writes them to TrackExpansion\Assets): each part's mesh
    /// with its atlas uv, and its four VehicleLit maps (base colour sRGB; ARM, normal, DPM linear). Loaded once, on the
    /// main thread, on first use, and kept for the session.
    /// </summary>
    internal static class Assets
    {
        internal sealed class Part
        {
            internal string Key;
            internal Mesh[] Lods;          // LOD 0 first; every LOD on the same atlas
            internal Mesh Mesh => Lods[0];
            internal Mesh Hull;            // the low-poly convex interaction mesh (wheel colliders)
            internal Texture2D Base, Arm, Normal, Dpm;
        }

        private static readonly Dictionary<string, Part> loaded = new(StringComparer.OrdinalIgnoreCase);

        private static Stream Resource(string name) =>
            typeof(Assets).Assembly.GetManifestResourceStream("TrackExpansion.Assets." + name)
            ?? throw new FileNotFoundException("Embedded asset missing: " + name);

        private static byte[] Bytes(string name)
        {
            using var s = Resource(name);
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }

        /// <summary>The part's mesh and maps (null, logged, if it cannot be read).</summary>
        internal static Part Get(Parts.Def d)
        {
            string key = d.Asset;
            if (loaded.TryGetValue(key, out var p)) return p;
            try
            {
                var lods = ReadMeshes(key, d);
                p = new Part
                {
                    Key = key,
                    Lods = lods,
                    Hull = Hull(d, lods[0].bounds),
                    Base = ReadMap(key, "base", linear: false),
                    Arm = ReadMap(key, "arm", linear: true),
                    Normal = ReadMap(key, "normal", linear: true),
                    Dpm = ReadMap(key, "dpm", linear: true),
                };
                Plugin.Logger.LogInfo($"Loaded {key}: {p.Lods.Length} LODs ({string.Join(" / ", Array.ConvertAll(p.Lods, l => l.vertexCount.ToString("N0")))} vertices), maps {p.Base.width}px.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not load {key}: {e}");
                p = null;
            }
            loaded[key] = p;
            return p;
        }

        /// <summary>
        /// Our wheels are built round the X axis, centred, outer face +X. Vanilla wheel meshes (ChiHe, Comet, read from the
        /// game's bundles) turn about Z and span z = 0 (inner) to z = width (outer: the hub cap side). A proper rotation, so
        /// the winding holds: (x, y, z) to (-z, y, x), then moved out by half the width.
        /// </summary>
        private static Vector3 ToWheelFrame(Vector3 v, float width) => new(-v.z, v.y, v.x + width * 0.5f);

        /// <summary>The wheel's interaction hull as vanilla's (66 vertices): a 32-sided prism over the full diameter and
        /// width, in the wheel frame. Links do not use it; theirs is a box over the link's own mesh.</summary>
        private static Mesh Hull(Parts.Def d, Bounds box)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            if (d.Kind == Parts.Kind.Link)
            {
                for (int i = 0; i < 8; i++) v.Add(new Vector3((i & 1) == 0 ? box.min.x : box.max.x, (i & 2) == 0 ? box.min.y : box.max.y, (i & 4) == 0 ? box.min.z : box.max.z));
                int[] q = { 0,2,3,1, 4,5,7,6, 0,1,5,4, 2,6,7,3, 0,4,6,2, 1,3,7,5 };
                for (int f = 0; f < 6; f++) { int a = q[4 * f], b = q[4 * f + 1], c = q[4 * f + 2], e = q[4 * f + 3]; t.AddRange(new[] { a, b, c, a, c, e }); }
            }
            else
            {
                const int N = 32;
                float r = d.Diameter * 0.5f;
                for (int i = 0; i < N; i++) { float a = 2f * Mathf.PI * i / N; v.Add(new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), 0f)); }
                for (int i = 0; i < N; i++) { float a = 2f * Mathf.PI * i / N; v.Add(new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), d.Width)); }
                v.Add(new Vector3(0f, 0f, 0f)); v.Add(new Vector3(0f, 0f, d.Width));
                for (int i = 0; i < N; i++)
                {
                    int j = (i + 1) % N;
                    t.AddRange(new[] { i, j, N + j, i, N + j, N + i });       // side
                    t.AddRange(new[] { 2 * N, j, i });                         // inner cap
                    t.AddRange(new[] { 2 * N + 1, N + i, N + j });             // outer cap
                }
            }
            var m = new Mesh { name = "TE " + d.Asset + " hull", hideFlags = HideFlags.DontUnloadUnusedAsset };
            m.vertices = new Il2CppStructArray<Vector3>(v.ToArray());
            m.SetTriangles(new Il2CppStructArray<int>(t.ToArray()), 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            UnityEngine.Object.DontDestroyOnLoad(m);
            return m;
        }

        /// <summary>Every LOD in the part's .temesh ("TEM2": LOD count, then each LOD's mesh).</summary>
        private static Mesh[] ReadMeshes(string key, Parts.Def d)
        {
            using var r = new BinaryReader(new MemoryStream(Bytes(key + ".temesh")));
            if (r.ReadInt32() != 0x324D4554) throw new InvalidDataException(key + ".temesh: not a TEM2 mesh");
            var lods = new Mesh[r.ReadInt32()];
            if (d.Width <= 0f || d.Diameter <= 0f) SizeFromMesh(r, d);
            for (int i = 0; i < lods.Length; i++) lods[i] = ReadMesh(r, $"{key} LOD {i}", d);
            return lods;
        }

        /// <summary>A vanilla replacement's width (x) and diameter (y) from LOD 0's own extent: it is built to the vanilla
        /// mesh's size. Reads ahead and rewinds.</summary>
        private static void SizeFromMesh(BinaryReader r, Parts.Def d)
        {
            long at = r.BaseStream.Position;
            int nv = r.ReadInt32(); r.ReadInt32();
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int i = 0; i < nv; i++) { float x = r.ReadSingle(), y = r.ReadSingle(); r.ReadSingle(); x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            d.Width = x1 - x0; d.Diameter = y1 - y0;
            r.BaseStream.Position = at;
        }

        private static Mesh ReadMesh(BinaryReader r, string key, Parts.Def d)
        {
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var tri = new int[ni];
            for (int i = 0; i < nv; i++) pos[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < nv; i++) nrm[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < nv; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            for (int i = 0; i < ni; i++) tri[i] = r.ReadInt32();
            if (d.Kind != Parts.Kind.Link)
                for (int i = 0; i < nv; i++) { pos[i] = ToWheelFrame(pos[i], d.Width); nrm[i] = ToWheelFrame(nrm[i], 0f); }
            var mesh = new Mesh { name = "TE " + key, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.vertices = new Il2CppStructArray<Vector3>(pos);
            mesh.normals = new Il2CppStructArray<Vector3>(nrm);
            mesh.uv = new Il2CppStructArray<Vector2>(uv);
            mesh.SetTriangles(new Il2CppStructArray<int>(tri), 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            UnityEngine.Object.DontDestroyOnLoad(mesh);
            return mesh;
        }

        private static Texture2D ReadMap(string key, string map, bool linear)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = $"TE {key} {map}" };
            if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(Bytes($"{key}-{map}.png")), false))
                throw new InvalidDataException($"{key}-{map}.png could not be decoded");
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            tex.Compress(true);
            tex.Apply(false, true);
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            UnityEngine.Object.DontDestroyOnLoad(tex);
            return tex;
        }
    }
}
