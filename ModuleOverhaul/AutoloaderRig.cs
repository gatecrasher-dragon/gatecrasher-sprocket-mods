using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using AL = ModuleOverhaul.Models.AutoloaderModel;
using N = System.Numerics;

namespace ModuleOverhaul
{
    /// <summary>
    /// The carousel drawn as moving parts: one baked model split by its part marks into a frame, the turning carousel,
    /// the active cassette (and, MZ, its charge holder), the arm stages, the rammer chain and the lift carriage. The
    /// active cassette's triangles move from the carousel's mesh to the tray's each cycle. Poses follow the approved
    /// preview (Prerender AutoloaderAnim), with the carousel's turn as long as the cycle's.
    /// </summary>
    internal sealed class AutoloaderRig
    {
        private static readonly string[] Fixed = { "static", "arm", "mid", "slide", "chain", "carriage" };

        public GameObject Root;
        public readonly List<MeshRenderer> Renderers = new();
        private readonly Dictionary<string, Transform> parts = new();
        private Mesh carouselMesh, trayMesh, holderMesh;

        // Source geometry
        private N.Vector3[] P, Nn; private N.Vector2[] Uv; private int[] T;
        private readonly Dictionary<string, List<int>> tris = new();   // part -> triangle indices
        private int[] carouselTris;          // carousel group triangles (incl. every cassette and holder)
        private Dictionary<int, int> carouselMap;
        private int active = -1;

        public AL.Variant V; public AL.Round R; public float Radius;
        public AL.RigInfo Info;
        public List<AL.Seat> Seats;
        public float SwingStart, SwingTime;   // MZ: charge swing, from the lift's start
        public float Gap;   // how much further than the model's own breech line the real breech is: the ram carries the round on

        internal static AutoloaderRig Build(AL.Variant v, AL.Round r, float radius, float lift, N.Vector2[] atlas, Material mat, Transform parent, int layer, uint renderingLayers)
        {
            var rig = new AutoloaderRig { V = v, R = r, Radius = radius };
            var m = AL.BuildRig(v, r, radius, lift, AL.Split, out var info);
            rig.Info = info;
            rig.Seats = AL.Seats(v, r, radius);
            rig.P = m.P.ToArray(); rig.Nn = m.N.ToArray(); rig.T = m.T.ToArray(); rig.Uv = atlas;
            int count = rig.T.Length / 3;
            var marks = new List<(string Part, int Tri)>(info.Marks);
            marks.Sort((a, b) => a.Tri.CompareTo(b.Tri));
            for (int i = 0, k = -1; i < count; i++)
            {
                while (k + 1 < marks.Count && marks[k + 1].Tri <= i) k++;
                string p = k < 0 ? "static" : marks[k].Part;
                if (!rig.tris.TryGetValue(p, out var l)) rig.tris[p] = l = new List<int>();
                l.Add(i);
            }
            rig.Root = new GameObject("autoloader");
            rig.Root.layer = layer;
            // Not under the part: a battle vehicle re-parents everything under its parts to the turret. The look follows the
            // part each frame (PlaceLook) and is destroyed with it.
            rig.Root.transform.position = parent != null ? parent.position : Vector3.zero;
            foreach (var name in Fixed)
                if (rig.tris.TryGetValue(name, out var l)) rig.Part(name, rig.Compact(l, out _), mat, layer, renderingLayers);
            // The carousel: its own marks plus every cassette and charge holder.
            var all = new List<int>();
            foreach (var kv in rig.tris) if (kv.Key == "carousel" || kv.Key.StartsWith("cas") || kv.Key.StartsWith("hol")) all.AddRange(kv.Value);
            rig.carouselTris = all.ToArray();
            rig.carouselMesh = rig.Compact(all, out rig.carouselMap);
            rig.Part("carousel", rig.carouselMesh, mat, layer, renderingLayers);
            rig.trayMesh = new Mesh { name = "autoloader tray", indexFormat = IndexFormat.UInt32 };
            rig.holderMesh = new Mesh { name = "autoloader holder", indexFormat = IndexFormat.UInt32 };
            rig.Part("tray", rig.trayMesh, mat, layer, renderingLayers);
            rig.Part("holder", rig.holderMesh, mat, layer, renderingLayers);
            return rig;
        }

        private void Part(string name, Mesh mesh, Material mat, int layer, uint renderingLayers)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(Root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.renderingLayerMask = renderingLayers;
            if (mat != null) mr.sharedMaterial = mat;
            Renderers.Add(mr);
            parts[name] = go.transform;
        }

        /// <summary>A mesh of just these triangles, with its own vertices.</summary>
        private Mesh Compact(List<int> triangles, out Dictionary<int, int> map)
        {
            var mesh = new Mesh { name = "autoloader part", indexFormat = IndexFormat.UInt32 };
            Fill(mesh, triangles, out map);
            return mesh;
        }

        private void Fill(Mesh mesh, IList<int> triangles, out Dictionary<int, int> map)
        {
            map = new Dictionary<int, int>();
            var v = new List<Vector3>(); var n = new List<Vector3>(); var u = new List<Vector2>(); var idx = new int[triangles.Count * 3];
            for (int i = 0; i < triangles.Count; i++)
                for (int c = 0; c < 3; c++)
                {
                    int s = T[triangles[i] * 3 + c];
                    if (!map.TryGetValue(s, out int d))
                    {
                        d = v.Count; map[s] = d;
                        v.Add(new Vector3(P[s].X, P[s].Y, P[s].Z));
                        n.Add(new Vector3(Nn[s].X, Nn[s].Y, Nn[s].Z));
                        u.Add(s < Uv.Length ? new Vector2(Uv[s].X, Uv[s].Y) : Vector2.zero);
                    }
                    idx[i * 3 + c] = d;
                }
            mesh.Clear();
            mesh.vertices = new Il2CppStructArray<Vector3>(v.ToArray());
            mesh.normals = new Il2CppStructArray<Vector3>(n.ToArray());
            mesh.uv = new Il2CppStructArray<Vector2>(u.ToArray());
            mesh.SetTriangles(new Il2CppStructArray<int>(idx), 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }

        /// <summary>Makes this seat's cassette (and holder) the moving one; -1 puts them all back in the carousel.</summary>
        internal void SetActive(int seat)
        {
            if (seat == active) return;
            active = seat;
            var skip = new HashSet<int>();
            if (seat >= 0)
            {
                if (tris.TryGetValue("cas" + seat, out var c)) foreach (var t in c) skip.Add(t);
                if (tris.TryGetValue("hol" + seat, out var h)) foreach (var t in h) skip.Add(t);
            }
            var idx = new List<int>(carouselTris.Length * 3);
            foreach (var t in carouselTris)
            {
                if (skip.Contains(t)) continue;
                for (int c = 0; c < 3; c++) idx.Add(carouselMap[T[t * 3 + c]]);
            }
            carouselMesh.SetTriangles(new Il2CppStructArray<int>(idx.ToArray()), 0);
            if (seat >= 0 && tris.TryGetValue("cas" + seat, out var cas)) Fill(trayMesh, cas, out _); else trayMesh.Clear();
            if (seat >= 0 && tris.TryGetValue("hol" + seat, out var hol)) Fill(holderMesh, hol, out _); else holderMesh.Clear();
        }

        internal Transform PartT(string name) => parts.TryGetValue(name, out var t) ? t : null;

        internal void Destroy() { if (Root != null) UnityEngine.Object.Destroy(Root); }

        // ------------------------------------------------------------------ poses

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        private static float Seg(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));
        private static N.Matrix4x4 Tr(float x, float y, float z) => N.Matrix4x4.CreateTranslation(x, y, z);
        private static N.Matrix4x4 Tr(N.Vector3 v) => N.Matrix4x4.CreateTranslation(v);
        private static N.Matrix4x4 About(N.Vector3 p, N.Matrix4x4 m) => Tr(-p) * m * Tr(p);

        /// <summary>The carousel's turn that brings a seat to the loading station (+z).</summary>
        internal float StationAngle(int seat)
        {
            if (seat < 0 || seat >= Seats.Count) return 0f;
            var nose = Seats[seat].Nose;
            return -MathF.Atan2(nose.X, nose.Z);
        }

        /// <summary>Preview time of the ram stroke's end (rammed), from the mechanism's start at 1.2 s.</summary>
        /// <summary>Preview time the ram stroke starts (the T-72 projectile push; the MZ telescoping ram).</summary>
        internal float RamStart => V == AL.Variant.T72 ? 2.5f : MzRamAt;
        /// <summary>Preview times where one stage of the cycle ends and the mechanism pauses before the next.</summary>
        private float[] Stops => V == AL.Variant.T72 ? new[] { 2.4f, 3.0f, 3.4f, 3.8f } : (MzRamAt > 2.7f + 0.01f ? new[] { 1.9f, 2.7f, MzRamAt } : new[] { 1.9f, MzRamAt });

        /// <summary>Preview time t real seconds after the mechanism starts (preview 1.2), holding 'pause' s at each stop.</summary>
        internal float Preview(float t, float pause)
        {
            float prev = 1.2f;
            foreach (var b in Stops)
            {
                float seg = b - prev;
                if (t <= seg) return prev + t;
                t -= seg;
                if (t <= pause) return b;
                t -= pause;
                prev = b;
            }
            return prev + t;
        }

        /// <summary>Real seconds from the mechanism's start to preview time tp (pauses at the stops before it included).</summary>
        internal float Real(float tp, float pause)
        {
            float t = tp - 1.2f;
            foreach (var b in Stops) if (b < tp - 1e-4f) t += pause;
            return t;
        }

        internal float RamEnd => V == AL.Variant.T72 ? 4.4f : MzRamAt + 0.35f;
        /// <summary>Preview time the mechanism is back at rest.</summary>
        internal float RestAt => V == AL.Variant.T72 ? 5.9f : MzRamAt + 0.75f + (MzRamAt - 1.3f);
        private float MzRamAt => Mathf.Max(2.7f, 1.9f + SwingStart + SwingTime);

        /// <summary>
        /// Poses every part for preview time tp (1.2 = the carousel has turned and the mechanism starts; values below
        /// that are rest) with the carousel at angle phi; rammed hides nothing here (rounds are drawn apart).
        /// </summary>
        internal void Pose(float tp, float phi)
        {
            var ry = N.Matrix4x4.CreateRotationY(phi);
            var I = N.Matrix4x4.Identity;
            var mx = new Dictionary<string, N.Matrix4x4> { ["carousel"] = ry };
            float s = AL.Slot(R), floor = AL.FloorHeight, r1 = AL.Inner(Radius) - 0.03f;
            float ext;
            var info = Info;
            if (V == AL.Variant.T72)
            {
                float d1 = info.RamY - (floor + s * 0.5f), d2 = d1 - s;
                float dy = d1 * Ease(Seg(tp, 1.4f, 2.4f)) - s * Ease(Seg(tp, 3.5f, 3.8f)) - d2 * Ease(Seg(tp, 4.9f, 5.9f));
                float shP = Ease(Seg(tp, 2.5f, 3.0f)) * (r1 - info.BreechZ + 0.02f + Gap);
                float shC = Ease(Seg(tp, 3.9f, 4.4f)) * (r1 - info.BreechZ + 0.02f + Gap);
                mx["tray"] = ry * Tr(0, dy, 0);
                ProjBody = ChargeBody = mx["tray"];
                ProjIn = tp < 3.0f; ChargeIn = tp < 4.4f;
                mx["carriage"] = Tr(0, dy, 0);
                float back = Ease(Seg(tp, 3.0f, 3.4f)) + Ease(Seg(tp, 4.4f, 4.8f));
                ext = (info.HousingZ - r1) + Math.Max(shP * (1f - Math.Min(back, 1f)), shC * (1f - Math.Max(back - 1f, 0f)));
                ProjShift = shP; ChargeShift = shC; Lift = dy;
            }
            else
            {
                var P0 = info.Pivot; var H = info.Hinge; float q = info.HingeOffset;
                var B0 = new N.Vector3(0f, floor + s * 0.5f, r1);
                float top = info.RamY - (H.Y - q), ramAt = MzRamAt, tb = ramAt + 0.75f;
                // Ascent state at preview time t (the return replays it backwards, empty).
                float ta = tp <= ramAt ? tp : tp < tb ? ramAt : ramAt - (tp - tb);
                float a = Ease(Seg(ta, 1.3f, 1.9f));
                float ly = top * Ease(Seg(ta, 1.9f, 2.7f));
                float u = Ease(Seg(ta, 1.9f + SwingStart, 1.9f + SwingStart + SwingTime));
                var L = new N.Vector3(0f, ly, 0f);
                var bp = new N.Vector3(0f, B0.Y + (H.Y - q - B0.Y) * Ease(Seg(a, 0f, 0.6f)) + L.Y, B0.Z + (H.Z - 0.006f - B0.Z) * Ease(Seg(a, 0f, 0.6f)));
                float aim = MathF.Atan2(info.RamY - bp.Y, bp.Z - (info.BreechZ + 0.03f));
                var projBody = ry * Tr(-B0) * N.Matrix4x4.CreateRotationX(Math.Max(aim, 0f) * Ease(Seg(a, 0.4f, 1f))) * Tr(bp);
                var chBody = ry * Tr(-H) * N.Matrix4x4.CreateRotationX(MathF.PI * 0.5f * u) * Tr(H + L);
                float stroke = H.Z + 0.006f + R.Charge - info.BreechZ + 0.02f + Gap;
                float sh = tp < ramAt ? 0f : Ease(Seg(tp, ramAt, ramAt + 0.35f)) * stroke;
                bool rammed = tp >= ramAt + 0.35f;
                var C = H + L;
                float b = MathF.Atan2(C.Z - P0.Z, C.Y - P0.Y) - MathF.Atan2(H.Z - P0.Z, H.Y - P0.Y);
                var arm = About(P0, N.Matrix4x4.CreateRotationX(b));
                var dirC = N.Vector3.Normalize(C - P0);
                float reach = N.Vector3.Distance(C, P0) - N.Vector3.Distance(H, P0);
                mx["arm"] = arm;
                mx["slide"] = arm * Tr(dirC * reach);
                mx["mid"] = arm * Tr(dirC * (reach * 0.5f));
                mx["tray"] = projBody;
                mx["holder"] = chBody;
                ext = (info.HousingZ - (H.Z + 0.006f + R.Charge)) + (rammed ? sh * (1f - Ease(Seg(tp, ramAt + 0.35f, ramAt + 0.75f))) : sh);
                ProjBody = projBody; ChargeBody = chBody; ProjShift = ChargeShift = sh;
                ProjIn = ChargeIn = !rammed;
            }
            mx["chain"] = Tr(0, 0, -info.HousingZ) * N.Matrix4x4.CreateScale(1f, 1f, Math.Max(ext, 0.02f)) * Tr(0, 0, info.HousingZ);
            foreach (var kv in parts)
                Apply(kv.Value, mx.TryGetValue(kv.Key, out var m) ? m : I);
            Carousel = ry;
        }

        // The last pose, for drawing rounds: the carousel's turn, the MZ tray and holder bodies, ram shifts (toward -z), T-72 lift.
        internal N.Matrix4x4 Carousel = N.Matrix4x4.Identity, ProjBody = N.Matrix4x4.Identity, ChargeBody = N.Matrix4x4.Identity;
        internal float ProjShift, ChargeShift, Lift;
        internal bool ProjIn = true, ChargeIn = true;   // the cycle's pieces are not yet in the gun

        /// <summary>Places a piece that rides a moving body: seated at p along dir in the rest model, then the body, then rammed toward -z.</summary>
        internal void PlaceRiding(Transform piece, N.Vector3 p, N.Vector3 dir, N.Matrix4x4 body, float shift)
        {
            if (!N.Matrix4x4.Decompose(body, out _, out var q, out _)) return;
            var at = N.Vector3.Transform(p, body) + new N.Vector3(0f, 0f, -shift);
            piece.localPosition = new Vector3(at.X, at.Y, at.Z);
            piece.localRotation = new Quaternion(q.X, q.Y, q.Z, q.W) * SeatRotation(dir);
        }

        internal static Quaternion SeatRotation(N.Vector3 dir)
        {
            var d = new Vector3(dir.X, dir.Y, dir.Z).normalized;
            var up = Mathf.Abs(d.y) > 0.9f ? Vector3.forward : Vector3.up;
            return Quaternion.LookRotation(d, up);
        }

        internal static void Apply(Transform t, N.Matrix4x4 m)
        {
            if (!N.Matrix4x4.Decompose(m, out var sc, out var rot, out var pos)) return;
            t.localPosition = new Vector3(pos.X, pos.Y, pos.Z);
            t.localRotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W);
            t.localScale = new Vector3(sc.X, sc.Y, sc.Z);
        }
    }
}
