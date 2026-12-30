using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AssetManagement;
using Sprocket.Vehicles.Transmissions;
using UnityEngine;
using UnityEngine.Rendering;
using Bake = ModuleOverhaul.Models.Bake;
using ModelMesh = ModuleOverhaul.Models.StereoModel.Mesh;

namespace ModuleOverhaul
{
    /// <summary>
    /// Our transmission cases in the game. Vanilla builds a transmission from an input piece, one gear shroud per gear
    /// and the output piece(s), each its own model on its own scaled segment. Our case is laid on that arrangement: each
    /// gear section fills the slab its vanilla shroud fills, the end pieces keep their proportions at the vanilla
    /// cross-section scale, and every piece is written into its own segment's model (so the shrouds still hide in the
    /// gear editor, and the game's own handling of the models goes on).
    /// </summary>
    internal static class TransmissionLook
    {
        private enum Kind { VanillaLon, VanillaTra, DoubleDiffTra, Cvt, DoubleDiffInline }
        private const float L = 0.085f;
        private const int AtlasSize = 2048;
        private const string MeshName = "MO gearbox";

        private sealed class Entry
        {
            public TransmissionBlock Block;
            public TransmissionBlockModel Tbm;
            public Shared Uses;       // the built model this transmission shows
            public readonly Dictionary<IntPtr, Bounds> Vanilla = new();
            public int Sig;
            public float[] SigVals;   // the measured sizes and placements, compared with a tolerance (float noise away from the origin)
            public bool Dirty = true, Failed;
            public int Tries;
            public Transform Pivot;   // inline case: the gear editor's gears hang under it
            public readonly List<(int Which, Vector3 Pos, Vector3 Facing)> Ports = new();   // 0 input, 1 left, 2 right
        }

        /// <summary>One built model, a mesh per piece (the sorted shrouds, the input, the sorted outputs), shared by every
        /// transmission of the same design: only the first one of a design pays for the build.</summary>
        private sealed class Shared
        {
            public int Key;
            public float[] Vals;
            public Mesh[] Meshes;
            public readonly List<(int Which, Vector3 Pos, Vector3 Facing)> Ports = new();
            public int Users, Written;
        }

        private static readonly List<Shared> shared = new();

        private static void Show(Seg s, Mesh um, VehicleMaterial material)
        {
            s.Model.SetMesh(new Il2CppReferenceArray<Mesh>(new[] { um }));
            s.Model.SetShadowProxy(um);
            s.Model.SetInteractionMesh(um);
            if (material != null) s.Model.SetMaterial(material);
        }

        private static Shared FindShared(int key, List<float> vals, int pieces)
        {
            foreach (var s in shared) if (s.Key == key && s.Meshes.Length == pieces && Near(vals, s.Vals)) return s;
            return null;
        }

        /// <summary>Drops a transmission's hold on its model; the last one out destroys the meshes.</summary>
        private static void Release(Entry en)
        {
            var s = en.Uses;
            en.Uses = null;
            if (s == null || --s.Users > 0) return;
            foreach (var m in s.Meshes) if (m != null) UnityEngine.Object.Destroy(m);
            shared.Remove(s);
        }

        private static readonly Dictionary<IntPtr, Entry> entries = new();
        private static readonly Dictionary<(Kind, int), ModelMesh> assembled = new();
        private static readonly Dictionary<Kind, ModelMesh> kits = new();
        private static readonly Dictionary<Kind, VehicleMaterial> materials = new();
        private static float nextSweep;
        private static string why = "";
        private static bool portsLogged, portsFailed;
        private static readonly Dictionary<(Kind, int), FlangeSet> flanges = new();
        private static bool logged, layoutRead, layoutOk;
        private static int offInput, offShrouds, offOutputs, segT, segM, segSize;

        private static string Key(Kind k) => k switch
        {
            Kind.VanillaLon => "gearbox longitudinal",
            Kind.VanillaTra => "gearbox transverse",
            Kind.DoubleDiffTra => "gearbox double differential transverse",
            Kind.DoubleDiffInline => "gearbox double differential inline",
            _ => "gearbox cvt",
        };

        private static ModelMesh Build(Kind k, int gears) => k switch
        {
            Kind.VanillaLon => Models.GearboxVanillaModel.AssembleLongitudinal(gears),
            Kind.VanillaTra => Models.GearboxVanillaModel.AssembleTransverse(gears),
            Kind.DoubleDiffTra => Models.GearboxTransverseModel.Assemble(gears),
            Kind.DoubleDiffInline => Models.GearboxInlineModel.Assemble(gears),
            _ => Models.GearboxCvtModel.Assemble(gears),
        };

        /// <summary>One of each piece (a one-gear case): what is baked. Any gear count takes its texture from it.</summary>
        private static ModelMesh Kit(Kind k)
        {
            lock (kits)
            {
                if (kits.TryGetValue(k, out var m)) return m;
                m = Build(k, 1);
                if (k == Kind.VanillaLon) m.JointZ = new[] { 0f, L };
                if (k == Kind.DoubleDiffInline) m.JointZ = new[] { Models.GearboxInlineModel.InputLength, Models.GearboxInlineModel.InputLength + L };
                return kits[k] = m;
            }
        }

        private static BakedLook.Baked Look(Kind k) => BakedLook.Get(Key(k), () => Kit(k), Bake.Transmission, AtlasSize);

        /// <summary>Game load: starts the four bakes.</summary>
        internal static void Prewarm()
        {
            foreach (Kind k in Enum.GetValues(typeof(Kind)))
                try { Look(k); } catch (Exception e) { Plugin.Logger.LogError($"Transmission bake could not start ({k}): {e.Message}"); }
        }

        private static int Offset(Type t, string field)
        {
            var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return f == null ? -1 : (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
        }

        /// <summary>Where the block model keeps its segments. A segment is a struct (transform, model) held in place,
        /// and the segment arrays hold them in place too, so they are read from memory rather than through the wrappers.</summary>
        private static bool Layout()
        {
            if (layoutRead) return layoutOk;
            layoutRead = true;
            try
            {
                offInput = Offset(typeof(TransmissionBlockModel), "input");
                offShrouds = Offset(typeof(TransmissionBlockModel), "gearShrouds");
                offOutputs = Offset(typeof(TransmissionBlockModel), "outputs");
                segT = Offset(typeof(TransmissionBlockModel.Segment), "Transform") - 0x10;
                segM = Offset(typeof(TransmissionBlockModel.Segment), "Model") - 0x10;
                uint align = 0;
                segSize = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<TransmissionBlockModel.Segment>.NativeClassPtr, ref align);
                layoutOk = offInput > 0 && offShrouds > 0 && offOutputs > 0 && segT >= 0 && segM >= 0 && segSize >= 16;
                Plugin.Logger.LogInfo($"Transmission models: segment layout input {offInput}, shrouds {offShrouds}, outputs {offOutputs}, segment {segSize} bytes (transform {segT}, model {segM}){(layoutOk ? "" : " - NOT usable, vanilla models stay")}.");
            }
            catch (Exception e) { layoutOk = false; Plugin.Logger.LogError($"Transmission models: layout lookup failed: {e.Message}"); }
            return layoutOk;
        }

        private sealed class Seg
        {
            public IVehicleModel Model;
            public IntPtr Id;
            public Aff W, Inv;       // model space to block space, and back
            public Vector3 Lo, Hi;   // the vanilla piece's bounds in block space
            public bool Flip;
            public readonly List<Vector3> V = new(), N = new();
            public readonly List<Vector2> UV = new();
            public readonly List<int> T = new();
        }

        /// <summary>A 3 x 4 affine map as plain floats (per-vertex work stays out of the engine's calls).</summary>
        private struct Aff
        {
            public float a, b, c, d, e, f, g, h, i, x, y, z;
            public static Aff From(Matrix4x4 m) => new Aff { a = m.m00, b = m.m01, c = m.m02, x = m.m03, d = m.m10, e = m.m11, f = m.m12, y = m.m13, g = m.m20, h = m.m21, i = m.m22, z = m.m23 };
            public Vector3 Pt(Vector3 p) => new Vector3(a * p.x + b * p.y + c * p.z + x, d * p.x + e * p.y + f * p.z + y, g * p.x + h * p.y + i * p.z + z);
            /// <summary>By the transpose of the linear part: how a normal goes back through this map.</summary>
            public Vector3 Back(Vector3 n) => new Vector3(a * n.x + d * n.y + g * n.z, b * n.x + e * n.y + h * n.z, c * n.x + f * n.y + i * n.z);
            public float Det => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        }

        private static unsafe Seg Read(Entry en, IntPtr at, Matrix4x4 toBlock)
        {
            IntPtr mp = *(IntPtr*)((byte*)at + segM);
            if (mp == IntPtr.Zero) { why = "a piece has no model yet"; return null; }
            if (IL2CPP.il2cpp_object_get_class(mp) != Il2CppClassPointerStore<VehicleTransmissionModel>.NativeClassPtr) { why = "a piece's model is of an unknown type"; return null; }
            var model = new VehicleTransmissionModel(mp).model;
            if (model == null) return null;
            var tr = model.transform;
            if (tr == null) return null;
            // The vanilla piece's size: read while the model still carries the vanilla mesh, kept after that.
            if (!en.Vanilla.TryGetValue(mp, out var vb))
            {
                var vm = model.InteractionMesh;
                if (vm == null) { var mf = tr.GetComponentInChildren<MeshFilter>(true); vm = mf != null ? mf.sharedMesh : null; }
                if (vm == null || vm.vertexCount == 0 || (vm.name ?? "").StartsWith(MeshName)) { why = "a piece has no vanilla mesh to measure"; return null; }
                en.Vanilla[mp] = vb = vm.bounds;
            }
            var w = toBlock * tr.localToWorldMatrix;
            var s = new Seg { Model = model, Id = mp, W = Aff.From(w), Inv = Aff.From(w.inverse) };
            s.Flip = s.W.Det < 0f;
            Vector3 lo = new(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int k = 0; k < 8; k++)
            {
                var p = s.W.Pt(new Vector3((k & 1) == 0 ? vb.min.x : vb.max.x, (k & 2) == 0 ? vb.min.y : vb.max.y, (k & 4) == 0 ? vb.min.z : vb.max.z));
                lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
            }
            s.Lo = lo; s.Hi = hi;
            return s;
        }

        private static unsafe List<Seg> ReadArray(Entry en, IntPtr array, Matrix4x4 toBlock, out bool complete)
        {
            var list = new List<Seg>();
            complete = true;
            if (array == IntPtr.Zero) return list;
            long n = *(long*)((byte*)array + 0x18);
            if (n < 0 || n > 64) { complete = false; return list; }
            for (int k = 0; k < n; k++)
            {
                var s = Read(en, (IntPtr)((byte*)array + 0x20 + k * segSize), toBlock);
                if (s == null) complete = false; else list.Add(s);
            }
            return list;
        }


        /// <summary>A map from our model to block space that only scales and shifts each axis.</summary>
        private struct Diag
        {
            public float ox, sx, oy, sy, oz, sz;
            public Vector3 Pt(float x, float y, float z) => new Vector3(ox + sx * x, oy + sy * y, oz + sz * z);
        }

        private struct FlangeSet { public System.Numerics.Vector3 In, Low, High; }

        /// <summary>The middle of the outermost face of the pieces of one kind, along an axis: a flange's face centre.</summary>
        private static System.Numerics.Vector3 Face(ModelMesh m, int pieceKind, int axis, float sign)
        {
            float best = float.MinValue;
            for (int pass = 0; pass < 2; pass++)
            {
                System.Numerics.Vector3 sum = default; int count = 0;
                for (int p = 0; p < m.Marks.Count; p++)
                {
                    if (m.Marks[p].Kind != pieceKind) continue;
                    int vEnd = p + 1 < m.Marks.Count ? m.Marks[p + 1].V : m.P.Count;
                    for (int v = m.Marks[p].V; v < vEnd; v++)
                    {
                        var q = m.P[v];
                        float t = sign * (axis == 0 ? q.X : axis == 1 ? q.Y : q.Z);
                        if (pass == 0) { if (t > best) best = t; }
                        else if (t > best - 0.0005f) { sum += q; count++; }
                    }
                }
                if (pass == 1 && count > 0) return sum / count;
            }
            return default;
        }

        private static FlangeSet Flanges(Kind k, ModelMesh m) => k switch
        {
            Kind.VanillaLon => new FlangeSet { In = Face(m, 0, 2, -1f), High = Face(m, 2, 2, 1f) },
            Kind.DoubleDiffInline => new FlangeSet { In = Face(m, 0, 2, -1f), Low = Face(m, 2, 0, -1f), High = Face(m, 2, 0, 1f) },
            _ => new FlangeSet { In = Face(m, 0, 2, -1f), Low = Face(m, 2, 0, -1f), High = Face(m, 3, 0, 1f) },
        };

        /// <summary>Puts the driveshaft ports on our flanges (the game sets its own each time it builds the block).</summary>
        private static void ApplyPorts(Entry en)
        {
            if (en.Ports.Count == 0) return;
            try
            {
                var node = en.Block.powertrainNode;
                if (node == null) return;
                foreach (var (which, pos, facing) in en.Ports)
                {
                    int id = which == 0 ? en.Block.InputPortID : which == 1 ? en.Block.LeftOutputPortID : en.Block.RightOutputPortID;
                    if (id != -1) node.SetPortTransform(id, pos, facing);
                }
                if (!portsLogged)
                {
                    portsLogged = true;
                    Plugin.Logger.LogInfo($"Transmission ports on our flanges: {string.Join(", ", en.Ports.ConvertAll(p => (p.Which == 0 ? "input " : p.Which == 1 ? "left " : "right ") + p.Pos.ToString("0.###")))}.");
                }
            }
            catch (Exception e) { if (!portsFailed) { portsFailed = true; Plugin.Logger.LogError($"Transmission ports failed: {e.Message}"); } }
        }

        private static bool gearLayoutRead, gearLayoutOk, gearsLogged;
        private static int offPairs, pairSize, offGear1, offGear2, gearT;

        private static bool GearLayout()
        {
            if (gearLayoutRead) return gearLayoutOk;
            gearLayoutRead = true;
            try
            {
                offPairs = Offset(typeof(TransmissionGearVisualizer), "pairs");
                offGear1 = Offset(typeof(TransmissionGearVisualizer.GearPair), "gear1") - 0x10;
                offGear2 = Offset(typeof(TransmissionGearVisualizer.GearPair), "gear2") - 0x10;
                gearT = Offset(typeof(TransmissionGearVisualizer.GearModel), "Transform") - 0x10;
                uint align = 0;
                pairSize = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<TransmissionGearVisualizer.GearPair>.NativeClassPtr, ref align);
                gearLayoutOk = offPairs > 0 && offGear1 >= 0 && offGear2 > offGear1 && gearT >= 0 && pairSize >= 32;
                Plugin.Logger.LogInfo($"Transmission gears: pairs at {offPairs}, pair {pairSize} bytes (gears at {offGear1}, {offGear2}; transform {gearT}){(gearLayoutOk ? "" : " - NOT usable, gears stay as vanilla draws them")}.");
            }
            catch (Exception e) { gearLayoutOk = false; Plugin.Logger.LogError($"Transmission gears: layout lookup failed: {e.Message}"); }
            return gearLayoutOk;
        }

        /// <summary>
        /// The gear editor's gears for the inline case. The game lays them out for a stack across the hull; here they hang
        /// under a pivot of ours that turns that stack a quarter about the upright axis, from `from` to `to` (block
        /// space), with its pitch scaled by `pitch`. Any other case: the gears go back under the game's own parent.
        /// </summary>
        private static unsafe void Gears(Entry en, bool inline, Matrix4x4 toBlock, Vector3 from, Vector3 to, float pitch)
        {
            try
            {
                var vis = en.Block.gearVisualizerModel?.TryCast<TransmissionGearVisualizer>();
                if (vis == null) return;
                var parent = vis.parent;
                if (parent == null) return;
                if (!inline)
                {
                    if (en.Pivot == null || !en.Pivot) return;
                    while (en.Pivot.childCount > 0) en.Pivot.GetChild(0).SetParent(parent, false);
                    UnityEngine.Object.Destroy(en.Pivot.gameObject);
                    en.Pivot = null;
                    return;
                }
                if (!GearLayout()) return;
                if (en.Pivot == null || !en.Pivot)
                {
                    var go = new GameObject("MO gear pivot") { layer = parent.gameObject.layer };
                    en.Pivot = go.transform;
                    en.Pivot.SetParent(parent, false);
                }
                // In the parent's own space: a point p of the vanilla layout goes to turn(scale(p - from)) + to.
                var back = Aff.From((toBlock * parent.localToWorldMatrix).inverse);
                Vector3 f = back.Pt(from), t = back.Pt(to);
                en.Pivot.localRotation = Quaternion.Euler(0f, 90f, 0f);          // (x, y, z) -> (z, y, -x)
                en.Pivot.localScale = new Vector3(pitch, 1f, 1f);
                en.Pivot.localPosition = new Vector3(t.x - f.z, t.y - f.y, t.z + pitch * f.x);
                IntPtr array = Raw.P(vis.Pointer, offPairs);
                if (array == IntPtr.Zero) return;
                long count = *(long*)((byte*)array + 0x18);
                if (count < 0 || count > 64) return;
                int moved = 0;
                for (int k = 0; k < count; k++)
                    foreach (int off in new[] { offGear1, offGear2 })
                    {
                        IntPtr tp = *(IntPtr*)((byte*)array + 0x20 + k * pairSize + off + gearT);
                        if (tp == IntPtr.Zero) continue;
                        var tr = new Transform(tp);
                        var p = tr.parent;
                        if (p != null && p.Pointer == en.Pivot.Pointer) continue;
                        tr.SetParent(en.Pivot, false);
                        moved++;
                    }
                if (moved > 0 && !gearsLogged) { gearsLogged = true; Plugin.Logger.LogInfo($"Transmission gears: {moved} gear(s) turned to run along the inline case (pitch x{pitch:0.###})."); }
            }
            catch (Exception e) { if (!gearsLogged) { gearsLogged = true; Plugin.Logger.LogError($"Transmission gears failed: {e.Message}"); } }
        }
        private static int Hash(int h, float v) => unchecked(h * 31 + (int)Mathf.Round(v * 20000f));
        private static void Add(List<float> l, Aff m) { l.Add(m.a); l.Add(m.b); l.Add(m.c); l.Add(m.d); l.Add(m.e); l.Add(m.f); l.Add(m.g); l.Add(m.h); l.Add(m.i); l.Add(m.x); l.Add(m.y); l.Add(m.z); }

        /// <summary>The same measurements within 1 mm (0.001 on the rotation terms): a moving vehicle far from the origin
        /// reads its pieces a little differently every time, and that must not rebuild the model.</summary>
        private static bool Near(List<float> a, float[] b)
        {
            if (b == null || a.Count != b.Length) return false;
            for (int k = 0; k < b.Length; k++) if (MathF.Abs(a[k] - b[k]) > 1e-3f) return false;
            return true;
        }

        private static float Ax(Vector3 v, int axis) => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

        /// <summary>Lays our case on the vanilla segments. False: not possible yet (models or meshes still loading).</summary>
        private static unsafe bool Refresh(Entry en)
        {
            if (!Layout()) return true;
            var tbm = en.Tbm;
            var toBlock = en.Block.transform.worldToLocalMatrix;   // the block's own space: the ports are given in it
            var input = Read(en, (IntPtr)((byte*)tbm.Pointer + offInput), toBlock);
            if (input == null) return false;
            var shrouds = ReadArray(en, Raw.P(tbm.Pointer, offShrouds), toBlock, out bool allShrouds);
            var outputs = ReadArray(en, Raw.P(tbm.Pointer, offOutputs), toBlock, out bool allOutputs);
            int n = shrouds.Count;
            if (!allShrouds || !allOutputs || n == 0) { if (n == 0 && allShrouds) why = "no gear sections"; return false; }

            // The stacking axis: by the shrouds' own spacing, or by the part's layout when there is only one.
            int axis;
            if (n >= 2)
            {
                var dc = (shrouds[1].Lo + shrouds[1].Hi) * 0.5f - (shrouds[0].Lo + shrouds[0].Hi) * 0.5f;
                axis = Mathf.Abs(dc.x) > Mathf.Abs(dc.z) ? (Mathf.Abs(dc.x) > Mathf.Abs(dc.y) ? 0 : 1) : (Mathf.Abs(dc.z) > Mathf.Abs(dc.y) ? 2 : 1);
            }
            else axis = en.Block.layout == TransmissionLayout.Transverse ? 0 : en.Block.layout == TransmissionLayout.Longitudinal ? 2 : 1;
            if (axis == 1) return true;   // no model of ours stacks upward
            bool lon = axis == 2;
            int lat = lon ? 0 : 2;

            Kind kind = Kind.VanillaLon;
            if (!lon)
            {
                var type = Drivetrain.Get(en.Block.Blueprint)?.Type ?? TransmissionType.ClutchBrake;
                kind = type == TransmissionType.DoubleDifferentialTransverse ? Kind.DoubleDiffTra : type == TransmissionType.DoubleDifferential ? Kind.DoubleDiffInline : type == TransmissionType.Cvt ? Kind.Cvt : Kind.VanillaTra;
            }

            // The vanilla arrangement in block space.
            shrouds.Sort((p, q) => Ax(p.Lo + p.Hi, axis).CompareTo(Ax(q.Lo + q.Hi, axis)));
            var slabLo = new float[n]; var slabHi = new float[n];
            if (n >= 2)
            {
                float c0 = Ax(shrouds[0].Lo + shrouds[0].Hi, axis) * 0.5f, c1 = Ax(shrouds[n - 1].Lo + shrouds[n - 1].Hi, axis) * 0.5f;
                float pitch = (c1 - c0) / (n - 1);
                for (int k = 0; k < n; k++) { slabLo[k] = c0 + pitch * (k - 0.5f); slabHi[k] = c0 + pitch * (k + 0.5f); }
            }
            else { slabLo[0] = Ax(shrouds[0].Lo, axis); slabHi[0] = Ax(shrouds[0].Hi, axis); }
            float v0 = slabLo[0], vn = slabHi[n - 1], vmid = (v0 + vn) * 0.5f;
            // The cross-section: the vanilla pieces are modelled in the part's own frame (the same one its port
            // offsets are given in), and so are ours, so a shroud's own placement gives the floor, the centre line and
            // the scale. (Its bounds would not: the longitudinal drum does not reach down to the floor.)
            var frame = shrouds[0].W;
            var origin = frame.Pt(Vector3.zero);
            float floor = origin.y, cLat = Ax(origin, lat);
            float kc = Mathf.Sqrt(frame.b * frame.b + frame.e * frame.e + frame.h * frame.h);
            if (kc < 1e-4f || vn - v0 < 1e-5f) return false;
            // Which way round: our input is at the low end (longitudinal) or on the -z side (transverse). The other way
            // is a half turn about the upright axis, so nothing is mirrored.
            int inAxis = lon ? axis : lat;
            float dir = Ax(input.Lo + input.Hi, inAxis) * 0.5f <= (lon ? vmid : cLat) ? 1f : -1f;

            var baked = Look(kind);
            var atlas = baked?.Maps.UV;
            int sig = Hash(Hash(Hash(Hash(Hash(17, n), (int)kind), atlas != null ? 1 : 0), dir), outputs.Count);
            int key = sig;   // the design, without this transmission's own pieces
            var vals = new List<float> { floor, kc, cLat };
            for (int k = 0; k < n; k++) { vals.Add(slabLo[k]); vals.Add(slabHi[k]); Add(vals, shrouds[k].W); sig = unchecked(sig * 31 + shrouds[k].Id.GetHashCode()); }
            Add(vals, input.W); sig = unchecked(sig * 31 + input.Id.GetHashCode());
            foreach (var o in outputs) { Add(vals, o.W); sig = unchecked(sig * 31 + o.Id.GetHashCode()); }
            if (!assembled.TryGetValue((kind, n), out var mesh)) assembled[(kind, n)] = mesh = Build(kind, n);
            // Where our flanges are, in our model: the driveshaft ports are put on them.
            if (!flanges.TryGetValue((kind, n), out var fl)) flanges[(kind, n)] = fl = Flanges(kind, mesh);
            bool inline = kind == Kind.DoubleDiffInline;
            // The inline double differential runs along the hull on a part that stacks across it: it goes in whole at
            // the cross-section scale, standing on the floor, its drums on the vanilla output line (0.094 behind centre).
            var rigid = new Diag { ox = vmid, sx = dir * kc, oy = floor, sy = kc, oz = cLat + dir * kc * (0.094f - fl.Low.Z), sz = dir * kc };
            // Its gears: the game stacks them across the hull about (vmid, floor, cLat); they are turned to run along
            // the hull through our gear sections, at our sections' pitch, lifted to our shaft height. Done on every
            // visit, since the game makes new gears under its own parent.
            float sectionsMid = Models.GearboxInlineModel.InputLength + n * L * 0.5f;
            Gears(en, inline, toBlock, new Vector3(vmid, floor, cLat), new Vector3(vmid, floor + 0.05f * kc, rigid.oz + rigid.sz * sectionsMid),
                  L * kc / Mathf.Max(1e-5f, (vn - v0) / n));
            if (sig == en.Sig && Near(vals, en.SigVals)) return true;

            outputs.Sort((p, q) => Ax(p.Lo + p.Hi, axis).CompareTo(Ax(q.Lo + q.Hi, axis)));
            var all = new List<Seg>(shrouds) { input };
            all.AddRange(outputs);

            VehicleMaterial material = null;
            if (baked != null && !materials.TryGetValue(kind, out material))
            {
                var mat = BakedLook.Unpainted(Key(kind), baked);
                if (mat != null) materials[kind] = material = new VehicleMaterial(mat);
            }

            // Another transmission of this design already built it: show the same meshes.
            var hit = FindShared(key, vals, all.Count);
            if (hit != null)
            {
                if (hit != en.Uses) { hit.Users++; Release(en); en.Uses = hit; }
                for (int k = 0; k < all.Count; k++) Show(all[k], hit.Meshes[k], material);
                en.Ports.Clear();
                en.Ports.AddRange(hit.Ports);
                ApplyPorts(en);
                en.Sig = sig;
                en.SigVals = vals.ToArray();
                return true;
            }

            var kit = Kit(kind);
            var kitStart = new Dictionary<int, int>();
            foreach (var mk in kit.Marks) kitStart[mk.Kind] = mk.V;


            float j0 = lon ? 0f : -n * L * 0.5f, jn = j0 + n * L;
            int section = 0;
            var used = new HashSet<Seg>();
            var maps = new Dictionary<int, Diag>();
            for (int p = 0; p < mesh.Marks.Count; p++)
            {
                var mk = mesh.Marks[p];
                int vEnd = p + 1 < mesh.Marks.Count ? mesh.Marks[p + 1].V : mesh.P.Count;
                int tEnd = p + 1 < mesh.Marks.Count ? mesh.Marks[p + 1].T : mesh.T.Count;
                Diag map; Seg target;
                if (inline)
                {
                    map = rigid;
                    target = mk.Kind == 1 ? shrouds[Math.Min(section++, n - 1)] : mk.Kind == 2 && outputs.Count > 0 ? outputs[0] : input;
                }
                else
                {
                    // Along the stack: block = a + b * ours.
                    float a, b;
                    if (mk.Kind == 1)
                    {
                        int si = dir > 0f ? section : n - 1 - section;
                        float s = (slabHi[si] - slabLo[si]) / L, start = j0 + section * L;
                        if (dir > 0f) { b = s; a = slabLo[si] - start * s; } else { b = -s; a = slabHi[si] + start * s; }
                        target = shrouds[si];
                        section++;
                    }
                    else
                    {
                        b = dir * kc;
                        if (mk.Kind == 0 && !lon) { a = vmid; target = input; }
                        else
                        {
                            bool oursHigh = mk.Kind == 3 || (mk.Kind == 2 && lon);   // past the last section, in our model
                            bool high = oursHigh == (dir > 0f);                       // at the block's high end
                            a = (high ? vn : v0) - b * (oursHigh ? jn : j0);
                            target = input;
                            if (mk.Kind != 0 && outputs.Count > 0)
                            {
                                var o = high ? outputs[outputs.Count - 1] : outputs[0];
                                if (used.Add(o)) target = o;
                            }
                        }
                    }
                    map = lon ? new Diag { ox = cLat, sx = dir * kc, oy = floor, sy = kc, oz = a, sz = b }
                              : new Diag { ox = a, sx = b, oy = floor, sy = kc, oz = cLat, sz = dir * kc };
                }
                if (mk.Kind != 1) maps[mk.Kind] = map;
                int k0 = kitStart.TryGetValue(mk.Kind, out int ks) ? ks : -1;
                int baseIndex = target.V.Count;
                for (int v = mk.V; v < vEnd; v++)
                {
                    var q = mesh.P[v]; var nq = mesh.N[v];
                    target.V.Add(target.Inv.Pt(map.Pt(q.X, q.Y, q.Z)));
                    target.N.Add(target.W.Back(new Vector3(nq.X / map.sx, nq.Y / map.sy, nq.Z / map.sz)).normalized);
                    int u = k0 < 0 ? -1 : k0 + (v - mk.V);
                    target.UV.Add(atlas != null && u >= 0 && u < atlas.Length ? new Vector2(atlas[u].X, atlas[u].Y) : new Vector2(0.5f, 0.5f));
                }
                for (int t = mk.T; t + 2 < tEnd; t += 3)
                {
                    int i0 = mesh.T[t] - mk.V + baseIndex, i1 = mesh.T[t + 1] - mk.V + baseIndex, i2 = mesh.T[t + 2] - mk.V + baseIndex;
                    target.T.Add(i0);
                    if (target.Flip) { target.T.Add(i2); target.T.Add(i1); } else { target.T.Add(i1); target.T.Add(i2); }
                }
            }

            // The ports, on our flanges: the input, then the outputs (longitudinal: the one at the far end, which the
            // game keeps under the left output's id).
            en.Ports.Clear();
            if (maps.TryGetValue(0, out var mIn)) en.Ports.Add((0, mIn.Pt(fl.In.X, fl.In.Y, fl.In.Z), new Vector3(0f, 0f, -dir)));
            if (lon)
            {
                if (maps.TryGetValue(2, out var mo)) en.Ports.Add((1, mo.Pt(fl.High.X, fl.High.Y, fl.High.Z), new Vector3(0f, 0f, dir)));
            }
            else
            {
                Vector3? lowEnd = maps.TryGetValue(2, out var m2) ? m2.Pt(fl.Low.X, fl.Low.Y, fl.Low.Z) : null;
                Vector3? highEnd = maps.TryGetValue(inline ? 2 : 3, out var m3) ? m3.Pt(fl.High.X, fl.High.Y, fl.High.Z) : null;
                foreach (var e in new[] { lowEnd, highEnd })
                {
                    if (e == null) continue;
                    bool left = e.Value.x < vmid;
                    en.Ports.Add((left ? 1 : 2, e.Value, left ? Vector3.left : Vector3.right));
                }
            }
            ApplyPorts(en);

            // A new model of this design, kept for every later transmission like it. Never written over in place:
            // others may be showing the old one.
            var made = new Shared { Key = key, Vals = vals.ToArray(), Meshes = new Mesh[all.Count], Users = 1 };
            made.Ports.AddRange(en.Ports);
            int written = 0;
            for (int k = 0; k < all.Count; k++)
            {
                var s = all[k];
                var um = new Mesh { name = MeshName, hideFlags = HideFlags.DontUnloadUnusedAsset };
                um.indexFormat = IndexFormat.UInt32;
                um.vertices = new Il2CppStructArray<Vector3>(s.V.ToArray());
                um.normals = new Il2CppStructArray<Vector3>(s.N.ToArray());
                um.uv = new Il2CppStructArray<Vector2>(s.UV.ToArray());
                um.SetTriangles(new Il2CppStructArray<int>(s.T.ToArray()), 0);
                um.RecalculateBounds();
                if (s.V.Count > 0) try { um.RecalculateTangents(); } catch { }
                made.Meshes[k] = um;
                Show(s, um, material);
                written += s.V.Count;
            }
            made.Written = written;
            Release(en);
            en.Uses = made;
            shared.Add(made);
            en.Sig = sig;
            en.SigVals = vals.ToArray();
            if (!logged)
            {
                logged = true;
                Plugin.Logger.LogInfo($"Transmission model in place: {Key(kind)}, {n} gear section(s), {outputs.Count} output piece(s), {written} vertices, scale {kc:0.###}, {(atlas != null ? "textured" : "texture still baking")}.");
            }
            return true;
        }

        private static void Register(TransmissionBlock block)
        {
            try
            {
                if (block == null) return;
                var tbm = block.model?.TryCast<TransmissionBlockModel>();
                if (tbm == null) return;
                if (!entries.TryGetValue(tbm.Pointer, out var en)) entries[tbm.Pointer] = en = new Entry { Tbm = tbm };
                en.Block = block;
                en.Dirty = true;
                ApplyPorts(en);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Transmission model registration failed: {e.Message}"); }
        }

        /// <summary>Each frame: transmissions just built, and twice a second all of them (a model still loading, a bake
        /// just finished, a type changed in the dropdown, a size changed).</summary>
        internal static void Tick()
        {
            if (entries.Count == 0) return;
            bool sweep = Time.unscaledTime >= nextSweep;
            if (sweep) nextSweep = Time.unscaledTime + 0.5f;
            List<IntPtr> dead = null;
            foreach (var kv in entries)
            {
                var en = kv.Value;
                if (en.Block == null || en.Block.WasCollected || !en.Block || en.Tbm == null || en.Tbm.WasCollected || !en.Tbm)
                {
                    (dead ??= new List<IntPtr>()).Add(kv.Key);
                    continue;
                }
                if (en.Failed || !(en.Dirty || sweep)) continue;
                try
                {
                    if (Refresh(en)) en.Dirty = false;
                    else if (++en.Tries == 12) Plugin.Logger.LogWarning($"Transmission model: still vanilla after {en.Tries} tries ({why}).");
                }
                catch (Exception e) { en.Failed = true; Plugin.Logger.LogError($"Transmission model failed: {e}"); }
            }
            if (dead == null) return;
            foreach (var k in dead)
            {
                Release(entries[k]);
                entries.Remove(k);
            }
        }

        [HarmonyPatch(typeof(TransmissionBlock), nameof(TransmissionBlock.Build))]
        internal static class BuildPatch { private static void Postfix(TransmissionBlock __instance) => Register(__instance); }

        [HarmonyPatch(typeof(TransmissionBlock), nameof(TransmissionBlock.OnModelAssetLoaded))]
        internal static class LoadedPatch { private static void Postfix(TransmissionBlock __instance) => Register(__instance); }
    }
}
