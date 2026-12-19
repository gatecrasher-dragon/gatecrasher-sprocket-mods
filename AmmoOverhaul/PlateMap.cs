using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.PlateMesh;
using Sprocket.Vehicles.PlateStructures;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /// <summary>
    /// The penetration simulator's plate picture. Every plate structure (and its mirror) is cached as
    /// world-space triangles carrying their face's thickness, so rays can be traced through the whole
    /// vehicle in managed code.
    /// Normal mode: the hovered plate in one colour from its nominal thickness.
    /// Effective mode: a heat map. Each small patch of the plate is coloured by all the armour a round
    /// coming from the camera meets from that point inward: this plate, then any spaced, applique or
    /// composite layers behind it (each at its own angle and material), up to the point where the ray
    /// enters an enclosed space (the vehicle's interior).
    /// </summary>
    internal static class PlateMap
    {
        /// <summary>
        /// Open air wider than this between two layers means the armour has been breached (composites
        /// rarely hold more air than this): counting stops there, as it does at the first module.
        /// </summary>
        internal const float BreachGapM = 0.15f; // 150 mm

        private struct ModuleBox { public Vector3 Centre, Half; public Quaternion Inverse; }
        private static readonly List<ModuleBox> modules = new();
        private const float CellM = 0.06f;
        /// <summary>Most cells in one effective map: larger plates get larger cells (each cell is a ray through the vehicle).</summary>
        private const int MaxCells = 900;
        /// <summary>Effective map: rebuilt at most this often, and only once the camera has held still this long.</summary>
        private const float MapInterval = 1.5f, MapSettle = 0.25f;
        /// <summary>Effective map: milliseconds of ray tracing per frame (the map is built over several frames).</summary>
        private const double MapBudgetMs = 3.0;
        /// <summary>Plate readout (one ray through the vehicle): at most this often.</summary>
        private const float ReadoutInterval = 0.1f;
        private static float nextReadout, camStill;
        private static Vector3 readoutMouse;

        private struct Tri
        {
            public Vector3 A, B, C, N;
            /// <summary>Outward normal of the face's solid (zero: no solid known, never culled).</summary>
            public Vector3 Out;
            public int Face;
            public float Mm;
            /// <summary>A side of the plate (between its outer and inner surfaces).</summary>
            public bool Side;
            // Ray test data in plain managed maths (Unity's vector calls are slow from a plugin).
            public System.Numerics.Vector3 a, e1, e2;
        }

        /// <summary>A run of nearby triangles with their box: rays skip boxes they miss.</summary>
        private struct Chunk { public System.Numerics.Vector3 Min, Max; public int Start, End; }

        private sealed class Plate
        {
            public PlateStructure Structure;
            public bool Mirror;
            public IArmourMaterial Material;
            public readonly List<Tri> Tris = new();
            public readonly List<Chunk> Chunks = new();
            /// <summary>The rest of each face's solid, for hover and drawing only: inner surface and open edges (sides).</summary>
            public readonly List<Tri> Pick = new();
            public readonly List<Chunk> PickChunks = new();
            /// <summary>A face's first armour triangle.</summary>
            public readonly Dictionary<int, int> FaceTri = new();
            public Bounds Bounds;
            public System.Numerics.Vector3 Min, Max;
            public int Id;
        }

        private const int ChunkTris = 24;

        private struct Hit
        {
            public float T, Cos;
            public Plate Plate;
            public int Tri;
        }

        private static readonly List<Plate> plates = new();
        private static float nextRebuild;
        private static int cachedFaces;

        // Hover state
        private static Plate hovered;
        private static int hoveredFace = -1;
        private static HashSet<int> plateFaces = new();
        private static bool dirty = true;
        private static float nextRefresh;
        private static Vector3 lastCamPos;
        private static Quaternion lastCamRot;
        private static bool lastEffective, mapStale;
        /// <summary>The highlight: one mesh, each vertex's armour over penetration in its texture coordinate (a colour ramp).</summary>
        private static Mesh shown;
        private static int shownTris;
        private static readonly List<Vector3> outVerts = new();
        private static readonly List<float> outRatio = new();
        private static readonly List<float> outShade = new();
        private static readonly List<int> outTris = new();

        internal static void Dirty() => dirty = true;

        internal static void Reset()
        {
            hovered = null;
            hoveredFace = -1;
            shownTris = 0;
            plates.Clear();
            nextRebuild = 0f;
            HighlightCanvas.Blank();
        }

        // ---- cache ------------------------------------------------------------------------------

        private static readonly Il2CppStructArray<Vector3> buffer = new(128);

        private static void Rebuild()
        {
            plates.Clear();
            cachedFaces = 0;
            PlateStructure[] all;
            try { all = UnityEngine.Object.FindObjectsOfType<PlateStructure>() ?? Array.Empty<PlateStructure>(); }
            catch { return; }
            int id = 0;
            foreach (var ps in all)
            {
                if (ps == null || ps.WasCollected) continue;
                if (ModuleOverhaulLink.IsEraDecoration(ps)) continue; // decoration only: not armour
                PlateStructureMesh mesh;
                EditMesh em;
                try { if (!ps.HasMesh) continue; mesh = ps.Mesh; em = mesh?.EditMesh; } catch { continue; }
                if (mesh == null || em == null) continue;
                bool mirrored = false;
                try { mirrored = ps.Mirrored; } catch { }
                var dm = DamageThickness.For(mesh);
                for (int m = 0; m < (mirrored ? 2 : 1); m++)
                {
                    var p = new Plate { Structure = ps, Mirror = m == 1, Material = ArmourMaterials.Of(ps), Id = id++ };
                    Matrix4x4 mirror = Matrix4x4.identity;
                    if (p.Mirror) try { ps.GetMirrorMatrix(out mirror); } catch { continue; }
                    int faces;
                    try { faces = em.FaceCount; } catch { continue; }
                    bool first = true;
                    for (int f = 0; f < faces; f++)
                    {
                        Face face;
                        int count;
                        try { face = em.GetFace(f); count = mesh.GetFaceVertexPositions(f, buffer); } catch { continue; }
                        if (face == null || count < 3) continue;
                        float mm = Thickness(face);
                        var v = new Vector3[count];
                        var loc = new Vector3[count];
                        for (int i = 0; i < count; i++)
                        {
                            Vector3 local = buffer[i];
                            loc[i] = local;
                            if (p.Mirror) local = mirror.MultiplyPoint3x4(local);
                            v[i] = ps.StructureToWorldSpace(local);
                            if (first) { p.Bounds = new Bounds(v[i], Vector3.zero); first = false; }
                            else p.Bounds.Encapsulate(v[i]);
                        }
                        // The face as a solid: its corners' thickened (inner) positions, from the game's own loops.
                        var inner = InnerCorners(face, loc, count, out bool[] open, p.Mirror ? mirror : (Matrix4x4?)null, ps);
                        Vector3 outward = Vector3.zero;
                        if (inner != null)
                        {
                            Vector3 co = Vector3.zero, ci = Vector3.zero;
                            for (int i = 0; i < count; i++) { co += v[i]; ci += inner[i]; p.Bounds.Encapsulate(inner[i]); }
                            outward = (co - ci) / count;
                            outward = outward.sqrMagnitude > 1e-10f ? outward.normalized : Vector3.zero;
                        }
                        // The edit mesh's own value is a placeholder on many parts: the damage model holds the armour.
                        System.Numerics.Vector3 ln = default;
                        for (int i = 1; i < count - 1; i++) ln += System.Numerics.Vector3.Cross(N(loc[i]) - N(loc[0]), N(loc[i + 1]) - N(loc[0]));
                        float faceMm = mm;
                        for (int i = 1; i < count - 1; i++)
                        {
                            Vector3 n = Vector3.Cross(v[i] - v[0], v[i + 1] - v[0]);
                            if (n.sqrMagnitude < 1e-14f) continue;
                            float triMm = mm;
                            if (dm != null)
                            {
                                var c = (N(loc[0]) + N(loc[i]) + N(loc[i + 1])) / 3f;
                                float found = dm.At(c, ln);
                                if (found > 0f) triMm = found;
                            }
                            faceMm = triMm;
                            if (!p.FaceTri.ContainsKey(f)) p.FaceTri[f] = p.Tris.Count;
                            p.Tris.Add(MakeTri(v[0], v[i], v[i + 1], f, triMm, outward));
                        }
                        if (inner != null && outward != Vector3.zero)
                        {
                            for (int i = 1; i < count - 1; i++) AddPick(p, inner[0], inner[i + 1], inner[i], f, faceMm, -outward);
                            Vector3 mid = Vector3.zero;
                            for (int i = 0; i < count; i++) mid += v[i] + inner[i];
                            mid /= 2 * count;
                            for (int i = 0; i < count; i++)
                            {
                                if (!open[i]) continue; // a neighbour face continues the plate here: no wall
                                int j = (i + 1) % count;
                                Vector3 sideOut = Vector3.Cross(v[j] - v[i], inner[i] - v[i]);
                                if (sideOut.sqrMagnitude < 1e-14f) continue;
                                sideOut = sideOut.normalized;
                                if (Vector3.Dot(sideOut, (v[i] + v[j]) * 0.5f - mid) < 0f) sideOut = -sideOut;
                                AddPick(p, v[i], v[j], inner[j], f, faceMm, sideOut, side: true);
                                AddPick(p, v[i], inner[j], inner[i], f, faceMm, sideOut, side: true);
                            }
                        }
                        cachedFaces++;
                    }
                    p.Bounds.Expand(0.01f);
                    p.Min = N(p.Bounds.min); p.Max = N(p.Bounds.max);
                    MakeChunks(p.Tris, p.Chunks);
                    MakeChunks(p.Pick, p.PickChunks);
                    if (p.Tris.Count > 0) plates.Add(p);
                    if (dm != null && p.Tris.Count > 0 && loggedDm < 8)
                    {
                        loggedDm++;
                        float lo = float.MaxValue, hi = 0f;
                        foreach (var t in p.Tris) { lo = Math.Min(lo, t.Mm); hi = Math.Max(hi, t.Mm); }
                        Plugin.Verb($"Penetration simulator: {ps.name}{(p.Mirror ? " (mirror)" : "")}: {dm.Summary}, {dm.Matched}/{dm.Asked} matched, {lo:0}-{hi:0} mm.");
                    }
                }
            }
            AddEraTiles(ref id);
            RebuildModules();
            Plugin.Verb($"Penetration simulator: cached {plates.Count} plate structure(s), {cachedFaces} faces, {modules.Count} module(s).");
        }

        /// <summary>
        /// Module Overhaul ERA tiles as armour boxes: six faces, each carrying half the box's depth along its normal,
        /// so a ray through the tile (entry face + exit face) counts its full line-of-sight depth, rated with the
        /// tile's own material (its kinetic and HEAT factors). Plate.Structure stays null for these.
        /// </summary>
        private static void AddEraTiles(ref int id)
        {
            if (!ModuleOverhaulLink.Present) return;
            try
            {
                var vehicle = PenReplay.LastOperator?.structure?.TryCast<Sprocket.Vehicles.Vehicle>();
                if (vehicle == null) return;
                int added = 0;
                foreach (var c in vehicle.GetComponentsInChildren<Sprocket.Vehicles.VehicleComponent>(true))
                {
                    if (c == null || !ModuleOverhaulLink.EraBox(c, out var centre, out var rot, out var size, out float rha, out float density)) continue;
                    var p = new Plate { Structure = null, Material = (IArmourMaterial)ArmourCatalog.Match(rha, density) ?? ArmourMaterials.Steel, Id = id++ };
                    Vector3 h = size * 0.5f;
                    Vector3 P(float x, float y, float z) => centre + rot * new Vector3(x * h.x, y * h.y, z * h.z);
                    // (outward axis, the two in-face axes, half depth along the normal in mm)
                    for (int axis = 0; axis < 3; axis++)
                        for (int sgn = -1; sgn <= 1; sgn += 2)
                        {
                            Vector3 n = Vector3.zero; n[axis] = sgn;
                            int u = (axis + 1) % 3, v = (axis + 2) % 3;
                            Vector3 Corner(float a, float b) { var l = n; l[u] = a; l[v] = b; return P(l.x, l.y, l.z); }
                            Vector3 a0 = Corner(-1, -1), a1 = Corner(1, -1), a2 = Corner(1, 1), a3 = Corner(-1, 1);
                            Vector3 outward = (rot * n).normalized;
                            float mm = size[axis] * 1000f * 0.5f;
                            int face = axis * 2 + (sgn > 0 ? 1 : 0);
                            p.FaceTri[face] = p.Tris.Count;
                            p.Tris.Add(MakeTri(a0, a1, a2, face, mm, outward));
                            p.Tris.Add(MakeTri(a0, a2, a3, face, mm, outward));
                        }
                    p.Bounds = new Bounds(centre, Vector3.zero);
                    foreach (var t in p.Tris) { p.Bounds.Encapsulate(t.A); p.Bounds.Encapsulate(t.B); p.Bounds.Encapsulate(t.C); }
                    p.Bounds.Expand(0.01f);
                    p.Min = N(p.Bounds.min); p.Max = N(p.Bounds.max);
                    MakeChunks(p.Tris, p.Chunks);
                    plates.Add(p);
                    added++;
                }
                if (added > 0) Plugin.Verb($"Penetration simulator: {added} ERA tile(s) as armour.");
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: ERA tiles failed: {e.Message}"); }
        }

        /// <summary>Module and crew boxes (the same set the click replay shows), for the stop-at-module rule.</summary>
        private static void RebuildModules()
        {
            modules.Clear();
            try
            {
                var vehicle = PenReplay.LastOperator?.structure?.TryCast<Sprocket.Vehicles.Vehicle>();
                if (vehicle == null) return;
                foreach (var c in vehicle.GetComponentsInChildren<Sprocket.Vehicles.VehicleComponent>(true))
                {
                    if (c == null) continue;
                    if (!ModuleHealth.IsModuleType(c.GetIl2CppType().Name)) continue;
                    if (ModuleOverhaulLink.IsEraTile(c)) continue; // armour, not a module
                    var vt = c.VehicleTransform;
                    if (vt == null) continue;
                    var tr = vt.transform;
                    var bounds = c.LocalBounds;
                    modules.Add(new ModuleBox
                    {
                        Centre = tr.TransformPoint(bounds.center),
                        Half = Vector3.Scale(bounds.size, tr.lossyScale) * 0.5f,
                        Inverse = Quaternion.Inverse(tr.rotation),
                    });
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: module list failed: {e.Message}"); }
        }

        /// <summary>Distance along the ray to the first module box at or after 'from' (infinity if none).</summary>
        private static float FirstModule(Ray ray, float from)
        {
            float best = float.PositiveInfinity;
            foreach (var m in modules)
            {
                Vector3 o = m.Inverse * (ray.origin - m.Centre), d = m.Inverse * ray.direction;
                float tmin = float.NegativeInfinity, tmax = float.PositiveInfinity;
                bool miss = false;
                for (int a = 0; a < 3 && !miss; a++)
                {
                    float oa = o[a], da = d[a], h = m.Half[a];
                    if (Mathf.Abs(da) < 1e-8f) { if (oa < -h || oa > h) miss = true; continue; }
                    float t1 = (-h - oa) / da, t2 = (h - oa) / da;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    tmin = Mathf.Max(tmin, t1);
                    tmax = Mathf.Min(tmax, t2);
                    if (tmin > tmax) miss = true;
                }
                if (miss || tmax < from) continue;
                best = Mathf.Min(best, Mathf.Max(tmin, from));
            }
            return best;
        }

        private static int loggedThickness, loggedDm, loggedCorners;

        private static Tri MakeTri(Vector3 a, Vector3 b, Vector3 c, int face, float mm, Vector3 outward)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            Vector3 o = outward == Vector3.zero ? Vector3.zero : Vector3.Dot(n, outward) >= 0f ? n : -n;
            return new Tri { A = a, B = b, C = c, N = n, Out = o, Face = face, Mm = mm, a = N(a), e1 = N(b) - N(a), e2 = N(c) - N(a) };
        }

        private static void AddPick(Plate p, Vector3 a, Vector3 b, Vector3 c, int face, float mm, Vector3 outward, bool side = false)
        {
            if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-14f) return;
            var t = MakeTri(a, b, c, face, mm, outward);
            t.Side = side;
            p.Pick.Add(t);
        }

        private static void MakeChunks(List<Tri> tris, List<Chunk> chunks)
        {
            for (int s = 0; s < tris.Count; s += ChunkTris)
            {
                var ch = new Chunk { Start = s, End = Math.Min(tris.Count, s + ChunkTris) };
                ch.Min = new System.Numerics.Vector3(float.MaxValue); ch.Max = new System.Numerics.Vector3(float.MinValue);
                for (int i = ch.Start; i < ch.End; i++)
                {
                    var t = tris[i];
                    foreach (var q in new[] { t.a, t.a + t.e1, t.a + t.e2 }) { ch.Min = System.Numerics.Vector3.Min(ch.Min, q); ch.Max = System.Numerics.Vector3.Max(ch.Max, q); }
                }
                ch.Min -= new System.Numerics.Vector3(0.002f); ch.Max += new System.Numerics.Vector3(0.002f);
                chunks.Add(ch);
            }
        }

        /// <summary>
        /// The face's inner corners in world space, in the order of the outer ones (loc, structure space): each
        /// corner's loop gives its thickened position. open[i]: the edge from corner i to i+1 has no other face.
        /// Null when the loops do not match the corners.
        /// </summary>
        private static Vector3[] InnerCorners(Face face, Vector3[] loc, int count, out bool[] open, Matrix4x4? mirror, PlateStructure ps)
        {
            open = new bool[count];
            try
            {
                var loops = new List<Loop>();
                var first = face.firstLoop;
                for (var l = first; l != null && loops.Count < 64; )
                {
                    loops.Add(l);
                    l = l.next;
                    if (l == null || l.Pointer == first.Pointer) break;
                }
                if (loops.Count != count) return null;
                // Each corner's loop: the one whose vertex sits on it.
                var at = new int[count];
                var loopAt = new Dictionary<IntPtr, int>();
                float worst = 0f;
                for (int i = 0; i < count; i++)
                {
                    int best = -1; float bd = float.MaxValue;
                    for (int k = 0; k < loops.Count; k++)
                    {
                        float d = (loops[k].vertex.position - loc[i]).sqrMagnitude;
                        if (d < bd) { bd = d; best = k; }
                    }
                    at[i] = best;
                    loopAt[loops[best].Pointer] = i;
                    worst = Math.Max(worst, bd);
                }
                if (worst > 1e-6f) return null; // not the same corners
                var inner = new Vector3[count];
                float minDepth = float.MaxValue, maxDepth = 0f;
                for (int i = 0; i < count; i++)
                {
                    var l = loops[at[i]];
                    Vector3 local = l.thickenedPosition;
                    float depth = (local - loc[i]).magnitude;
                    minDepth = Math.Min(minDepth, depth); maxDepth = Math.Max(maxDepth, depth);
                    if (mirror.HasValue) local = mirror.Value.MultiplyPoint3x4(local);
                    inner[i] = ps.StructureToWorldSpace(local);
                    // The edge from this corner to the loop's next corner: open when no other face shares it.
                    bool edgeOpen = l.radialNext == null || l.radialNext.Pointer == l.Pointer;
                    if (l.next != null && loopAt.TryGetValue(l.next.Pointer, out int nextCorner))
                    {
                        if (nextCorner == (i + 1) % count) open[i] = edgeOpen;
                        else if ((nextCorner + 1) % count == i) open[nextCorner] = edgeOpen; // loops run the other way round
                    }
                }
                if (loggedCorners < 6)
                {
                    loggedCorners++;
                    Plugin.Verb($"Penetration simulator: face corners {count}, depth {minDepth * 1000f:0.#}-{maxDepth * 1000f:0.#} mm (loop thickness {loops[0].thickness}), open edges {Array.FindAll(open, o => o).Length}.");
                }
                if (maxDepth < 1e-4f) return null; // no thickness to show
                return inner;
            }
            catch (Exception e)
            {
                if (loggedCorners < 6) { loggedCorners++; Plugin.Verb($"Penetration simulator: face corners unreadable ({e.Message})."); }
                return null;
            }
        }

        private static System.Numerics.Vector3 N(Vector3 v) => new(v.x, v.y, v.z);

        /// <summary>
        /// Armour thickness from the part's damage-model mesh (the triangles hits are scored on), found
        /// for a point by the triangle under it facing the same way. Structure space.
        /// </summary>
        private sealed class DamageThickness
        {
            private const float Cell = 0.1f;
            private System.Numerics.Vector3[] v;
            private float[] mm;
            private int[] tri;
            private System.Numerics.Vector3[] triN;
            private readonly Dictionary<long, List<int>> grid = new();
            private readonly List<int> big = new();
            internal string Summary = "";
            internal int Asked, Matched;

            private static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
            private static int C(float f) => (int)MathF.Floor(f / Cell);

            internal static DamageThickness For(PlateStructureMesh mesh)
            {
                try
                {
                    var dm = mesh.DamageModelMesh;
                    var verts = dm.vertices; var th = dm.thickness; var tris = dm.triangles;
                    if (verts == null || th == null || tris == null || verts.Length == 0 || th.Length < verts.Length || tris.Length < 3) return null;
                    var r = new DamageThickness { v = new System.Numerics.Vector3[verts.Length], mm = new float[verts.Length], tri = new int[tris.Length / 3 * 3] };
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        var p = verts[i]; r.v[i] = new System.Numerics.Vector3(p.x, p.y, p.z);
                        r.mm[i] = th[i]; lo = Math.Min(lo, r.mm[i]); hi = Math.Max(hi, r.mm[i]);
                    }
                    for (int i = 0; i < r.tri.Length; i++) r.tri[i] = tris[i];
                    int nt = r.tri.Length / 3;
                    r.triN = new System.Numerics.Vector3[nt];
                    for (int t = 0; t < nt; t++)
                    {
                        var a = r.v[r.tri[t * 3]]; var b = r.v[r.tri[t * 3 + 1]]; var c = r.v[r.tri[t * 3 + 2]];
                        var n = System.Numerics.Vector3.Cross(b - a, c - a);
                        float len = n.Length();
                        if (len < 1e-12f) continue;
                        r.triN[t] = n / len;
                        var mn = System.Numerics.Vector3.Min(a, System.Numerics.Vector3.Min(b, c));
                        var mx = System.Numerics.Vector3.Max(a, System.Numerics.Vector3.Max(b, c));
                        int x0 = C(mn.X), y0 = C(mn.Y), z0 = C(mn.Z), x1 = C(mx.X), y1 = C(mx.Y), z1 = C(mx.Z);
                        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 512) { r.big.Add(t); continue; }
                        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                        {
                            long k = Key(x, y, z);
                            if (!r.grid.TryGetValue(k, out var list)) r.grid[k] = list = new List<int>();
                            list.Add(t);
                        }
                    }
                    r.Summary = $"damage mesh {verts.Length} verts, {nt} tris, raw {lo:0}-{hi:0}";
                    return r;
                }
                catch (Exception e) { Plugin.Verb($"Penetration simulator: damage-model thickness unavailable: {e.Message}"); return null; }
            }

            /// <summary>Thickness (mm) at this point of a face with this normal; -1 if no damage triangle lies under it.</summary>
            internal float At(System.Numerics.Vector3 p, System.Numerics.Vector3 faceNormal)
            {
                Asked++;
                float nl = faceNormal.Length();
                if (nl > 0f) faceNormal /= nl;
                float best = float.MaxValue, found = -1f;
                void Test(int t)
                {
                    var n = triN[t];
                    if (n == default) return;
                    if (nl > 0f && MathF.Abs(System.Numerics.Vector3.Dot(n, faceNormal)) < 0.9f) return;
                    var a = v[tri[t * 3]]; var b = v[tri[t * 3 + 1]]; var c = v[tri[t * 3 + 2]];
                    float dist = MathF.Abs(System.Numerics.Vector3.Dot(p - a, n));
                    if (dist > 0.03f || dist >= best) return;
                    var q = p - n * System.Numerics.Vector3.Dot(p - a, n);
                    // Barycentric weights of q in the triangle.
                    var v0 = b - a; var v1 = c - a; var v2 = q - a;
                    float d00 = System.Numerics.Vector3.Dot(v0, v0), d01 = System.Numerics.Vector3.Dot(v0, v1), d11 = System.Numerics.Vector3.Dot(v1, v1);
                    float d20 = System.Numerics.Vector3.Dot(v2, v0), d21 = System.Numerics.Vector3.Dot(v2, v1);
                    float den = d00 * d11 - d01 * d01;
                    if (MathF.Abs(den) < 1e-14f) return;
                    float wb = (d11 * d20 - d01 * d21) / den, wc = (d00 * d21 - d01 * d20) / den, wa = 1f - wb - wc;
                    const float eps = -0.02f;
                    if (wa < eps || wb < eps || wc < eps) return;
                    best = dist;
                    found = wa * mm[tri[t * 3]] + wb * mm[tri[t * 3 + 1]] + wc * mm[tri[t * 3 + 2]];
                }
                if (grid.TryGetValue(Key(C(p.X), C(p.Y), C(p.Z)), out var list)) foreach (int t in list) Test(t);
                foreach (int t in big) Test(t);
                if (found > 0f) Matched++;
                return found;
            }
        }

        private static float Thickness(Face face)
        {
            float sum = 0f;
            int n = 0;
            var first = face.firstLoop;
            var l = first;
            for (int guard = 0; l != null && guard < 64; guard++)
            {
                sum += l.thickness;
                n++;
                l = l.next;
                if (l == null || l.Pointer == first.Pointer) break;
            }
            float loops = n > 0 ? sum / n : 0f;
            // The game's own face thickness (what the editor shows); the loop average only if that fails.
            float game = -1f;
            try { game = MeshThicknessOperations.GetAverageFaceThickness(face); } catch { }
            float mm = game > 0f ? game : loops;
            if (loggedThickness < 5) { loggedThickness++; Plugin.Verb($"Penetration simulator: face thickness {game:0.##} mm (loops {loops:0.##})."); }
            return mm;
        }

        // ---- ray tracing ------------------------------------------------------------------------

        private static bool RayTri(System.Numerics.Vector3 o, System.Numerics.Vector3 d, in Tri t, out float dist)
        {
            dist = 0f;
            var p = System.Numerics.Vector3.Cross(d, t.e2);
            float det = System.Numerics.Vector3.Dot(t.e1, p);
            if (det > -1e-9f && det < 1e-9f) return false;
            float inv = 1f / det;
            var s = o - t.a;
            float u = System.Numerics.Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = System.Numerics.Vector3.Cross(s, t.e1);
            float v = System.Numerics.Vector3.Dot(d, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            dist = System.Numerics.Vector3.Dot(t.e2, q) * inv;
            return dist > 0f;
        }

        /// <summary>Slab test: does the ray (with 1/direction) meet the box ahead of its origin?</summary>
        private static bool RayBox(System.Numerics.Vector3 o, System.Numerics.Vector3 inv, System.Numerics.Vector3 min, System.Numerics.Vector3 max)
        {
            var t1 = (min - o) * inv; var t2 = (max - o) * inv;
            var lo = System.Numerics.Vector3.Min(t1, t2); var hi = System.Numerics.Vector3.Max(t1, t2);
            float enter = MathF.Max(lo.X, MathF.Max(lo.Y, lo.Z)), exit = MathF.Min(hi.X, MathF.Min(hi.Y, hi.Z));
            return exit >= MathF.Max(enter, 0f);
        }

        private static readonly List<Hit> hits = new();

        /// <summary>Every face crossing along the ray, nearest first (duplicates on shared edges removed).</summary>
        private static List<Hit> Trace(Ray ray)
        {
            hits.Clear();
            var o = N(ray.origin); var dir = N(ray.direction);
            var inv = new System.Numerics.Vector3(1f / (dir.X == 0f ? 1e-12f : dir.X), 1f / (dir.Y == 0f ? 1e-12f : dir.Y), 1f / (dir.Z == 0f ? 1e-12f : dir.Z));
            foreach (var p in plates)
            {
                if (!RayBox(o, inv, p.Min, p.Max)) continue;
                foreach (var ch in p.Chunks)
                {
                    if (!RayBox(o, inv, ch.Min, ch.Max)) continue;
                    for (int i = ch.Start; i < ch.End; i++)
                    {
                        var t = p.Tris[i];
                        if (!RayTri(o, dir, t, out float d)) continue;
                        var n = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(t.e1, t.e2));
                        hits.Add(new Hit { T = d, Plate = p, Tri = i, Cos = MathF.Abs(System.Numerics.Vector3.Dot(n, dir)) });
                    }
                }
            }
            hits.Sort((a, b) => a.T.CompareTo(b.T));
            for (int i = hits.Count - 1; i > 0; i--)
                if (hits[i].Plate == hits[i - 1].Plate && hits[i].T - hits[i - 1].T < 1e-4f) hits.RemoveAt(i);
            return hits;
        }

        /// <summary>
        /// Effective armour (steel-equivalent mm against the threat) from the first crossing at or after
        /// 'from' metres along the ray, through every layer behind it, until the armour is breached:
        /// the ray reaches a module, or meets more than 150 mm of open air after a layer.
        /// </summary>
        internal static float Effective(Ray ray, float from, Threat threat, out int layers)
        {
            layers = 0;
            var list = Trace(ray);
            float module = FirstModule(ray, from);
            float total = 0f;
            float exit = float.NaN; // where the last counted layer's material ends along the ray
            for (int i = 0; i < list.Count; i++)
            {
                var h = list[i];
                if (h.T < from - 0.002f) continue;
                if (h.T >= module) break;                                  // reached a module: breached
                if (!float.IsNaN(exit) && h.T - exit > BreachGapM) break;   // open air: breached
                var tri = h.Plate.Tris[h.Tri];
                total += ArmourRating.Rate(tri.Mm, Mathf.Acos(Mathf.Clamp01(h.Cos)) * Mathf.Rad2Deg, true, threat, h.Plate.Material).RatingMm;
                layers++;
                float losM = tri.Mm / 1000f / Math.Max(0.02f, h.Cos);
                exit = float.IsNaN(exit) ? h.T + losM : Math.Max(exit, h.T + losM);
            }
            return total;
        }

        // ---- hover and drawing ------------------------------------------------------------------

        // Effective map in progress: grid points still to trace (shared by neighbouring cells), and the cells.
        private static readonly List<Vector3> jobPts = new();
        private static readonly List<int> jobCellIdx = new();
        private static readonly Dictionary<long, int> jobPtKey = new();
        private static float[] jobVals = Array.Empty<float>(); // per cell, traced at its centre
        private static int jobNext = -1;
        private static Vector3 jobCam;
        private static Vector2 lastMouse = new(-1f, -1f);
        private static bool haveHit;
        private static Hit lastHit;
        private static Ray lastRay;

        internal static void Hover()
        {
            // The vehicle cannot be edited while the armour view is open: cache it when the view opens (Reset), not on a timer.
            if (Time.unscaledTime >= nextRebuild) { nextRebuild = float.PositiveInfinity; Rebuild(); dirty = true; haveHit = false; }
            var cam = Camera.main;
            var mouse = Mouse.current;
            if (PenReplay.Playing) { State("hidden while a shot plays"); CancelJob(); Clear(); haveHit = false; return; }
            if (cam == null || mouse == null || PenReplay.PointerOverGui)
            {
                State(cam == null ? "no camera" : mouse == null ? "no mouse" : "pointer over the interface");
                CancelJob(); Clear(); haveHit = false; return;
            }
            float now = Time.unscaledTime;
            bool moving = (cam.transform.position - lastCamPos).sqrMagnitude > 1e-6f || Quaternion.Angle(cam.transform.rotation, lastCamRot) > 0.05f;
            if (moving) { camStill = now; lastCamPos = cam.transform.position; lastCamRot = cam.transform.rotation; mapStale = true; }
            Vector2 mouseNow = mouse.position.ReadValue();
            // The mouse ray through the vehicle: only when the mouse or the camera moved.
            if (!haveHit || moving || (mouseNow - lastMouse).sqrMagnitude > 0.25f)
            {
                lastMouse = mouseNow;
                lastRay = cam.ScreenPointToRay(mouseNow);
                var found = Trace(lastRay);
                haveHit = found.Count > 0;
                if (haveHit) lastHit = found[0];
                // The face's inner surface or open edge (its side) may be nearer: it picks that face.
                if (PickNearest(lastRay, out var picked) && (!haveHit || picked.T < lastHit.T - 1e-4f)) { lastHit = picked; haveHit = true; }
                if (!haveHit) { State($"nothing under the mouse ({plates.Count} plates cached, camera '{cam.name}')"); CancelJob(); Clear(); return; }
            }
            if (!haveHit) return;
            Ray ray = lastRay;
            var first = lastHit;
            var tri = first.Plate.Tris[first.Tri];

            bool effective = PenSim.EffectiveMode();
            bool newPlate = first.Plate != hovered || !plateFaces.Contains(tri.Face);
            if (newPlate)
            {
                hovered = first.Plate;
                hoveredFace = tri.Face;
                plateFaces = PlateOf(first.Plate, tri.Face);
                dirty = true;
            }
            if (effective != lastEffective) { lastEffective = effective; dirty = true; }
            // Normal mode: only the faces turned to the camera are drawn, so follow the camera.
            if (!effective && moving && now >= nextCull) { nextCull = now + 0.05f; dirty = true; }
            // Effective map: the view changed, so it is out of date; redraw once the camera settles, not while it moves.
            if (effective && mapStale && now - camStill >= MapSettle && now >= nextRefresh) dirty = true;

            Vector3 mousePos = mouseNow;
            if (newPlate || (now >= nextReadout && (mousePos - readoutMouse).sqrMagnitude > 0.25f) || mapStale && now - camStill >= MapSettle && now >= nextReadout)
            {
                nextReadout = now + ReadoutInterval;
                readoutMouse = mousePos;
                Readout(ray, first, tri);
            }
            if (dirty)
            {
                dirty = false;
                mapStale = false;
                nextRefresh = now + (effective ? MapInterval : 0f);
                if (!effective) { CancelJob(); BuildParts(cam.transform.position, false); }
                else
                {
                    // A new plate shows its own thickness at once; the effective map replaces it when traced.
                    if (newPlate || shownTris == 0) BuildParts(cam.transform.position, false);
                    StartJob(cam.transform.position);
                }
            }
            RunJob();
        }

        private static float nextCull;
        private static string lastState;

        /// <summary>Logs why the highlight shows or not, when that changes.</summary>
        internal static void State(string s)
        {
            if (s == lastState) return;
            lastState = s;
            Plugin.Verb($"Penetration simulator: highlight {s}.");
        }

        /// <summary>The nearest inner surface or side of any face along the ray, as a hit on that face.</summary>
        private static bool PickNearest(Ray ray, out Hit hit)
        {
            hit = default;
            var o = N(ray.origin); var dir = N(ray.direction);
            var inv = new System.Numerics.Vector3(1f / (dir.X == 0f ? 1e-12f : dir.X), 1f / (dir.Y == 0f ? 1e-12f : dir.Y), 1f / (dir.Z == 0f ? 1e-12f : dir.Z));
            float best = float.PositiveInfinity;
            foreach (var p in plates)
            {
                if (p.Pick.Count == 0 || !RayBox(o, inv, p.Min, p.Max)) continue;
                foreach (var ch in p.PickChunks)
                {
                    if (!RayBox(o, inv, ch.Min, ch.Max)) continue;
                    for (int i = ch.Start; i < ch.End; i++)
                    {
                        var t = p.Pick[i];
                        if (!RayTri(o, dir, t, out float d) || d >= best) continue;
                        if (!p.FaceTri.TryGetValue(t.Face, out int ti)) continue;
                        best = d;
                        var face = p.Tris[ti];
                        hit = new Hit { T = d, Plate = p, Tri = ti, Cos = Mathf.Abs(Vector3.Dot(face.N, ray.direction)) };
                    }
                }
            }
            return !float.IsPositiveInfinity(best);
        }

        /// <summary>Turned towards the camera (a face of the solid seen from outside).</summary>
        private static bool Front(in Tri t, Vector3 cam) => t.Out == Vector3.zero || Vector3.Dot(t.Out, (t.A + t.B + t.C) / 3f - cam) < 0f;

        /// <summary>
        /// Unused: the highlight hides its own far side per pixel (a depth pass drawn far to near, see
        /// HighlightCanvas.DrawRamp); dropping whole triangles left holes and kept half-hidden ones.
        /// </summary>
        private static List<Tri> Visible(List<Tri> tris, Vector3 cam)
        {
            if (tris.Count < 2 || tris.Count > 700) return tris;
            var o = N(cam);
            var keep = new List<Tri>(tris.Count);
            for (int i = 0; i < tris.Count; i++)
            {
                var c = N((tris[i].A + tris[i].B + tris[i].C) / 3f);
                var d = c - o;
                float dist = d.Length();
                if (dist < 1e-5f) { keep.Add(tris[i]); continue; }
                d /= dist;
                bool hidden = false;
                for (int j = 0; j < tris.Count && !hidden; j++)
                    if (j != i && RayTri(o, d, tris[j], out float t) && t < dist - 0.003f) hidden = true;
                if (!hidden) keep.Add(tris[i]);
            }
            return keep;
        }

        /// <summary>The hovered plate's solid as the camera sees it: outer surfaces (optional), inner surfaces and sides.</summary>
        private static List<Tri> SolidFaces(Vector3 cam, bool outer)
        {
            var list = new List<Tri>();
            if (hovered == null) return list;
            if (outer) foreach (var t in hovered.Tris) if (plateFaces.Contains(t.Face) && Front(t, cam)) list.Add(t);
            foreach (var t in hovered.Pick) if (plateFaces.Contains(t.Face) && Front(t, cam)) list.Add(t);
            return list;
        }

        private static void CancelJob() { jobNext = -1; jobPts.Clear(); jobCellIdx.Clear(); jobPtKey.Clear(); }

        /// <summary>A point's key to 1 mm, so cells sharing a corner trace it once.</summary>
        private static long PointKey(Vector3 p) => Key(Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f), Mathf.RoundToInt(p.z * 1000f));
        private static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        private static int JobPoint(Vector3 p)
        {
            long k = PointKey(p);
            if (jobPtKey.TryGetValue(k, out int i)) return i;
            jobPts.Add(p);
            jobPtKey[k] = jobPts.Count - 1;
            return jobPts.Count - 1;
        }

        /// <summary>
        /// Lists the effective map: the faces turned to the camera split into cells of 6 cm (or larger, so the plate
        /// takes at most MaxCells), traced at the cells' corners so the colour blends across them.
        /// </summary>
        private static void StartJob(Vector3 camPos)
        {
            CancelJob();
            if (hovered == null) return;
            float area = 0f;
            foreach (var tri in hovered.Tris)
                if (plateFaces.Contains(tri.Face)) area += Vector3.Cross(tri.B - tri.A, tri.C - tri.A).magnitude * 0.5f;
            float cellM = Mathf.Max(CellM, Mathf.Sqrt(2f * area / MaxCells));
            foreach (var tri in hovered.Tris)
            {
                if (!plateFaces.Contains(tri.Face) || !Front(tri, camPos)) continue;
                float edge = Mathf.Max((tri.B - tri.A).magnitude, Mathf.Max((tri.C - tri.B).magnitude, (tri.A - tri.C).magnitude));
                int n = Mathf.Clamp(Mathf.CeilToInt(edge / cellM), 1, 16);
                Vector3 a0 = tri.A, ab = tri.B - tri.A, ac = tri.C - tri.A;
                int P(int a, int b) => JobPoint(a0 + ab * (a / (float)n) + ac * (b / (float)n));
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n - i; j++)
                    {
                        jobCellIdx.Add(P(i, j)); jobCellIdx.Add(P(i + 1, j)); jobCellIdx.Add(P(i, j + 1));
                        if (j < n - i - 1) { jobCellIdx.Add(P(i + 1, j)); jobCellIdx.Add(P(i + 1, j + 1)); jobCellIdx.Add(P(i, j + 1)); }
                    }
            }
            jobVals = new float[jobCellIdx.Count / 3];
            jobCam = camPos;
            jobNext = 0;
        }

        /// <summary>Traces points for a few milliseconds; when all are done the map replaces the plate's colours.</summary>
        private static void RunJob()
        {
            if (jobNext < 0) return;
            var t = PenSim.T;
            float pen = t.OutOfRange ? 0f : t.PenetrationMm;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // Traced at the cells' centres, always inside a face: a ray at a corner can slip through the seam between
            // triangles and find nothing.
            int cells = jobVals.Length;
            while (jobNext < cells && sw.Elapsed.TotalMilliseconds < MapBudgetMs)
            {
                Vector3 p = (jobPts[jobCellIdx[3 * jobNext]] + jobPts[jobCellIdx[3 * jobNext + 1]] + jobPts[jobCellIdx[3 * jobNext + 2]]) / 3f;
                Vector3 dir = p - jobCam;
                float dist = dir.magnitude;
                jobVals[jobNext++] = dist < 1e-4f ? 0f : Effective(new Ray(jobCam, dir / dist), dist, t, out _);
            }
            if (jobNext < cells) return;
            jobNext = -1;
            // Each corner: the average of the cells around it that found armour.
            var sum = new float[jobPts.Count];
            var count = new int[jobPts.Count];
            for (int c = 0; c < cells; c++)
            {
                if (jobVals[c] <= 0f) continue;
                for (int k = 0; k < 3; k++) { int v = jobCellIdx[3 * c + k]; sum[v] += jobVals[c]; count[v]++; }
            }
            BeginOut();
            int baseIdx = outVerts.Count;
            for (int i = 0; i < jobPts.Count; i++) { outVerts.Add(jobPts[i]); outShade.Add(1f); outRatio.Add(Ratio(count[i] > 0 ? sum[i] / count[i] : 0f, pen)); }
            for (int i = 0; i + 2 < jobCellIdx.Count; i += 3) Tri2(baseIdx + jobCellIdx[i], baseIdx + jobCellIdx[i + 1], baseIdx + jobCellIdx[i + 2]);
            // The plate's sides and inner surface in their own thickness colours around the map.
            AddSolid(SolidFaces(jobCam, outer: false), pen);
            FlushOut();
            jobPts.Clear(); jobCellIdx.Clear(); jobPtKey.Clear();
        }
        private static HashSet<int> PlateOf(Plate p, int face)
        {
            var set = new HashSet<int> { face };
            try
            {
                var em = p.Structure.Mesh.EditMesh;
                var list = new Il2CppSystem.Collections.Generic.List<Face>();
                PlateSelection.GetPlate(em.GetFace(face), em.Faces, list);
                for (int i = 0; i < list.Count; i++) if (list[i] != null) set.Add(list[i].index);
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: plate select failed: {e.Message}"); }
            return set;
        }

        private static string lastText = "";

        private static void Readout(Ray ray, Hit first, Tri tri)
        {
            var t = PenSim.T;
            float angle = Mathf.Acos(Mathf.Clamp01(first.Cos)) * Mathf.Rad2Deg;
            float los = tri.Mm / Math.Max(0.02f, first.Cos);
            float eff = Effective(ray, first.T, t, out int layers);
            string verdict = t.OutOfRange ? "out of range" : t.PenetrationMm <= 0f ? "stops it"
                : eff <= t.PenetrationMm ? "penetrates" : "stops it";
            string text = $"{tri.Mm:0} mm at {angle:0} deg|{los:0} mm|{eff:0} mm" + (layers > 1 ? $" ({layers} layers)" : "") + "|" + verdict;
            if (text == lastText) return;
            lastText = text;
            PenSim.PlateText = text; // rows: plate, LOS, effective, result (split by |)
            Panel.Redraw();
        }

        /// <summary>Armour over penetration as a ramp position: 0 green (trivially penetrated) to 1 red (stops it).</summary>
        private static float Ratio(float rating, float pen) => pen <= 0f ? 1f : Mathf.Clamp01(rating / pen);

        private static void BeginOut() { outVerts.Clear(); outRatio.Clear(); outShade.Clear(); outTris.Clear(); }

        private static void Tri2(int a, int b, int c)
        {
            outTris.Add(a); outTris.Add(b); outTris.Add(c);
            outTris.Add(a); outTris.Add(c); outTris.Add(b); // both sides
        }

        /// <summary>
        /// Solid faces coloured by thickness, blended: each corner takes the average thickness of the plate's faces
        /// that meet there (so a cast part's thickness changes shade smoothly), the face's own where none match.
        /// </summary>
        private static void AddSolid(List<Tri> tris, float pen)
        {
            if (tris.Count == 0 || hovered == null) return;
            var corner = new Dictionary<long, (float sum, int n)>();
            void Note(Vector3 p, float mm)
            {
                long k = PointKey(p);
                corner[k] = corner.TryGetValue(k, out var s) ? (s.sum + mm, s.n + 1) : (mm, 1);
            }
            foreach (var t in hovered.Tris) if (plateFaces.Contains(t.Face)) { Note(t.A, t.Mm); Note(t.B, t.Mm); Note(t.C, t.Mm); }
            foreach (var t in hovered.Pick) if (plateFaces.Contains(t.Face)) { Note(t.A, t.Mm); Note(t.B, t.Mm); Note(t.C, t.Mm); }
            float At(Vector3 p, float own) => corner.TryGetValue(PointKey(p), out var s) && s.n > 0 ? s.sum / s.n : own;
            foreach (var t in tris)
            {
                int s = outVerts.Count;
                outVerts.Add(t.A); outVerts.Add(t.B); outVerts.Add(t.C);
                outRatio.Add(Ratio(At(t.A, t.Mm), pen)); outRatio.Add(Ratio(At(t.B, t.Mm), pen)); outRatio.Add(Ratio(At(t.C, t.Mm), pen));
                float sh = t.Side ? SideShade : 1f;
                outShade.Add(sh); outShade.Add(sh); outShade.Add(sh);
                Tri2(s, s + 1, s + 2);
            }
        }

        private static void BuildParts(Vector3 camPos, bool effective)
        {
            shownTris = 0;
            if (hovered == null) return;
            var t = PenSim.T;
            float pen = t.OutOfRange ? 0f : t.PenetrationMm;
            // The plate's own thickness, drawn as a solid seen from the camera (the effective map replaces it when traced).
            BeginOut();
            AddSolid(SolidFaces(camPos, outer: true), pen);
            FlushOut();
        }

        /// <summary>The collected triangles into the highlight mesh, the ramp position in the first texture coordinate.</summary>
        private static void FlushOut()
        {
            shown ??= new Mesh { name = "AmmoOverhaul plate highlight", hideFlags = HideFlags.HideAndDontSave };
            shown.Clear();
            shownTris = outTris.Count / 3;
            if (shownTris == 0) return;
            shown.indexFormat = outVerts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            var va = new Il2CppStructArray<Vector3>(outVerts.Count);
            var ua = new Il2CppStructArray<Vector2>(outVerts.Count);
            var ca = new Il2CppStructArray<Color>(outVerts.Count);
            for (int i = 0; i < va.Length; i++)
            {
                float sh = i < outShade.Count ? outShade[i] : 1f;
                va[i] = outVerts[i];
                ua[i] = new Vector2(outRatio[i], sh); // the ramp texture's second coordinate is brightness
                var c = HighlightCanvas.Ramp(outRatio[i]);
                ca[i] = new Color(c.r * sh, c.g * sh, c.b * sh, c.a);
            }
            var ta = new Il2CppStructArray<int>(outTris.Count);
            for (int i = 0; i < ta.Length; i++) ta[i] = outTris[i];
            shown.vertices = va;
            shown.uv = ua;
            shown.colors = ca;
            shown.triangles = ta;
            shown.RecalculateNormals();
            shown.RecalculateBounds();
            // Triangle centres, for drawing them far to near.
            int n = outTris.Count / 3;
            triCentre = new Vector3[n];
            for (int i = 0; i < n; i++) triCentre[i] = (outVerts[outTris[3 * i]] + outVerts[outTris[3 * i + 1]] + outVerts[outTris[3 * i + 2]]) / 3f;
            triBase = outTris.ToArray();
            sortedFrom = new Vector3(float.NaN, 0f, 0f);
        }

        /// <summary>Brightness of a plate's sides in the highlight (its outer and inner surfaces are full), so a complex shape's edges show.</summary>
        private const float SideShade = 0.7f;

        private static void Clear()
        {
            if (hovered == null && shownTris == 0) return;
            hovered = null;
            hoveredFace = -1;
            plateFaces.Clear();
            shownTris = 0;
            if (PenSim.PlateText != "") { PenSim.PlateText = ""; lastText = ""; Panel.Redraw(); }
        }

        internal static void Render()
        {
            if (PenReplay.Playing) { State("hidden while a shot plays"); HighlightCanvas.Blank(); return; }
            if (shownTris == 0 || shown == null) { HighlightCanvas.Blank(); return; }
            State("drawing");
            var cam = Camera.main;
            if (cam != null) SortFarToNear(cam.transform.position);
            HighlightCanvas.DrawRamp(shown);
        }

        private static Vector3[] triCentre = Array.Empty<Vector3>();
        private static int[] triBase = Array.Empty<int>();
        private static Vector3 sortedFrom;
        private static float[] sortKeys = Array.Empty<float>();
        private static int[] sortOrder = Array.Empty<int>();

        /// <summary>
        /// Orders the highlight's triangles farthest first, so its depth pass leaves each pixel holding the nearest
        /// surface (it ignores the vehicle's depth, so drawing order decides); redone when the camera moves.
        /// </summary>
        private static void SortFarToNear(Vector3 cam)
        {
            if ((cam - sortedFrom).sqrMagnitude < 1e-6f) return;
            sortedFrom = cam;
            int n = triCentre.Length;
            if (n == 0 || triBase.Length != 3 * n) return;
            if (sortKeys.Length != n) { sortKeys = new float[n]; sortOrder = new int[n]; }
            for (int i = 0; i < n; i++) { sortKeys[i] = -(triCentre[i] - cam).sqrMagnitude; sortOrder[i] = i; }
            Array.Sort(sortKeys, sortOrder);
            var ta = new Il2CppStructArray<int>(3 * n);
            for (int i = 0; i < n; i++)
            {
                int k = sortOrder[i];
                ta[3 * i] = triBase[3 * k]; ta[3 * i + 1] = triBase[3 * k + 1]; ta[3 * i + 2] = triBase[3 * k + 2];
            }
            try { shown.triangles = ta; } catch { }
        }
    }
}
