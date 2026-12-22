using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using BM = ModuleOverhaul.Models.BustleModel;
using N = System.Numerics;

namespace ModuleOverhaul
{
    /// <summary>
    /// The bustle autoloader drawn as moving parts: one baked model split by its part marks into the frame, each holder,
    /// each chain link, the two sprockets, the loading tray, the ram head and the rammer chain's two stretches. Each moving
    /// part's mesh is kept in its own frame (its rest pose undone), so a pose is just that part's transform. The model's
    /// own frame (front plate at z = 0, rounds toward +z) is turned to the part's (front at +L/2, facing the gun) by a
    /// child transform. Poses follow the approved preview (Prerender BustleAnim).
    /// </summary>
    internal sealed class BustleRig
    {
        public GameObject Root;
        public Transform Frame;
        public readonly List<MeshRenderer> Renderers = new();
        private readonly Dictionary<string, Transform> parts = new();
        public BM.Info Info;
        public AL.Round R;
        private N.Vector3[] P, Nn; private N.Vector2[] Uv; private int[] T;

        internal Transform PartT(string name) => parts.TryGetValue(name, out var t) ? t : null;

        /// <summary>The pose a part's mesh was built in (undone when its mesh is made).</summary>
        private N.Matrix4x4 Rest(string part)
        {
            var i = Info;
            if (part.StartsWith("h") && int.TryParse(part.Substring(1), out int k)) return BM.Place(i, i.Seat(k));
            if (part.StartsWith("k") && int.TryParse(part.Substring(1), out int j)) return BM.Place(i, LinkAt(j));
            return part switch
            {
                "sprL" => N.Matrix4x4.CreateTranslation(-i.Cx, i.Yc, 0f),
                "sprR" => N.Matrix4x4.CreateTranslation(i.Cx, i.Yc, 0f),
                "tray" => N.Matrix4x4.CreateTranslation(i.TrayPivot),
                "tray1" or "tray2" or "tray3" => N.Matrix4x4.CreateTranslation(i.TrayPivot),
                "head" => N.Matrix4x4.CreateTranslation(0f, i.RamY, i.ZBase),
                _ => N.Matrix4x4.Identity,
            };
        }

        private float LinkAt(int j) => Info.Station + j * Info.Perimeter / (Info.Count * 2);

        internal static BustleRig Build(AL.Round r, N.Vector3 size, float tray, N.Vector2[] atlas, Material mat, Transform parent, int layer, uint renderingLayers)
        {
            var rig = new BustleRig { R = r };
            var m = BM.BuildRig(r, size, tray, out var info);
            rig.Info = info;
            rig.P = m.P.ToArray(); rig.Nn = m.N.ToArray(); rig.T = m.T.ToArray(); rig.Uv = atlas;
            int count = rig.T.Length / 3;
            var marks = new List<(string Part, int Tri)>(info.Marks);
            marks.Sort((a, b) => a.Tri.CompareTo(b.Tri));
            var tris = new Dictionary<string, List<int>>();
            for (int i = 0, k = -1; i < count; i++)
            {
                while (k + 1 < marks.Count && marks[k + 1].Tri <= i) k++;
                string p = k < 0 ? "static" : marks[k].Part;
                if (!tris.TryGetValue(p, out var l)) tris[p] = l = new List<int>();
                l.Add(i);
            }
            rig.Root = new GameObject("bustle autoloader") { layer = layer };
            // Not under the part: a battle vehicle re-parents everything under its parts to the turret. The look follows the
            // part each frame (PlaceLook) and is destroyed with it.
            rig.Root.transform.position = parent != null ? parent.position : Vector3.zero;
            var frame = new GameObject("frame") { layer = layer };
            frame.transform.SetParent(rig.Root.transform, false);
            frame.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            frame.transform.localPosition = new Vector3(0f, 0f, info.L * 0.5f);
            rig.Frame = frame.transform;
            foreach (var kv in tris)
            {
                N.Matrix4x4.Invert(rig.Rest(kv.Key), out var undo);
                rig.Part(kv.Key, rig.Mesh(kv.Value, undo), mat, layer, renderingLayers);
            }
            rig.Pose(0f, MathF.PI * 0.5f, 0f, 0f);
            return rig;
        }

        private void Part(string name, Mesh mesh, Material mat, int layer, uint renderingLayers)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(Frame, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.renderingLayerMask = renderingLayers;
            if (mat != null) mr.sharedMaterial = mat;
            Renderers.Add(mr);
            parts[name] = go.transform;
        }

        /// <summary>A mesh of these triangles, moved by `undo` into the part's own frame.</summary>
        private Mesh Mesh(List<int> triangles, N.Matrix4x4 undo)
        {
            var map = new Dictionary<int, int>();
            var v = new List<Vector3>(); var n = new List<Vector3>(); var u = new List<Vector2>(); var idx = new int[triangles.Count * 3];
            for (int i = 0; i < triangles.Count; i++)
                for (int c = 0; c < 3; c++)
                {
                    int s = T[triangles[i] * 3 + c];
                    if (!map.TryGetValue(s, out int d))
                    {
                        d = v.Count; map[s] = d;
                        var p = N.Vector3.Transform(P[s], undo);
                        var q = N.Vector3.TransformNormal(Nn[s], undo);
                        v.Add(new Vector3(p.X, p.Y, p.Z));
                        n.Add(new Vector3(q.X, q.Y, q.Z));
                        u.Add(s < Uv.Length ? new Vector2(Uv[s].X, Uv[s].Y) : Vector2.zero);
                    }
                    idx[i * 3 + c] = d;
                }
            var mesh = new Mesh { name = "bustle part", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = v.ToArray(); mesh.normals = n.ToArray(); mesh.uv = u.ToArray();
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>
        /// Poses the mechanism: the belt moved by `belt` (metres along the loop), the tray at `tray` radians (0 level,
        /// positive toward the gun's muzzle-up, pi/2 stowed upright), the tray run out by `ext` (0 stowed, 1 full length), the ram
        /// head `u` metres along its stroke.
        /// </summary>
        internal void Pose(float belt, float tray, float u, float ext)
        {
            var i = Info;
            for (int k = 0; k < i.Count; k++) Set("h" + k, BM.Place(i, i.Seat(k) + belt));
            for (int j = 0; j < i.Count * 2; j++) Set("k" + j, BM.Place(i, LinkAt(j) + belt));
            float turn = belt / Math.Max(0.01f, i.R);
            Set("sprL", N.Matrix4x4.CreateRotationZ(turn) * N.Matrix4x4.CreateTranslation(-i.Cx, i.Yc, 0f));
            Set("sprR", N.Matrix4x4.CreateRotationZ(turn) * N.Matrix4x4.CreateTranslation(i.Cx, i.Yc, 0f));
            Set("tray", N.Matrix4x4.CreateRotationX(tray) * N.Matrix4x4.CreateTranslation(i.TrayPivot));
            for (int k = 1; k < i.Stages; k++)
                Set("tray" + k, N.Matrix4x4.CreateTranslation(0f, 0f, i.StageShift(k) * (1f - ext)) * N.Matrix4x4.CreateRotationX(tray) * N.Matrix4x4.CreateTranslation(i.TrayPivot));
            float te = Math.Min(tray, MathF.PI * 0.25f);   // the ram runs only with the tray down
            RamPath(u, te, out var bas, out var dir);
            float strokeH = i.ZBase - i.Hinge.Z;
            float phi = u > strokeH ? te : 0f;
            Set("head", N.Matrix4x4.CreateRotationX(phi) * N.Matrix4x4.CreateTranslation(bas));
            float hz0 = Math.Max(bas.Z, i.Hinge.Z), hz1 = i.L;
            Set("chainH", N.Matrix4x4.CreateScale(1f, 1f, Math.Max(hz1 - hz0, 0.001f) / BM.ChainUnit) * N.Matrix4x4.CreateTranslation(0f, 0f, hz0));
            float tl = Math.Max(u - strokeH, 0.001f);
            Set("chainT", N.Matrix4x4.CreateScale(1f, 1f, tl / BM.ChainUnit) * N.Matrix4x4.CreateTranslation(0f, -i.RamY, -tl)
                          * N.Matrix4x4.CreateRotationX(te) * N.Matrix4x4.CreateTranslation(i.Hinge));
            var ct = PartT("chainT"); if (ct != null) ct.gameObject.SetActive(u > strokeH);
        }

        /// <summary>The round's base and direction (base to nose) when the ram head is u along its stroke: level to the
        /// hinge, then along the tray at te.</summary>
        internal void RamPath(float u, float te, out N.Vector3 bas, out N.Vector3 dir)
        {
            BM.RamPath(Info, u, te, out bas, out dir);
        }

        private void Set(string part, N.Matrix4x4 m)
        {
            var t = PartT(part);
            if (t != null) AutoloaderRig.Apply(t, m);
        }

        internal void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root);
            Root = null;
        }
    }
}
