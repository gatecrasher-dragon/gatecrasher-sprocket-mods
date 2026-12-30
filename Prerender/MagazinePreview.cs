using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Prerender.Lit;

namespace Prerender.Breeches;

/// <summary>
/// Preview-only copy of the mod's straight box magazine and drum magazine bodies, so they can be drawn beside
/// the breeches (AmmoOverhaul\Magazines.cs: Compute, Gen.Box, Gen.Drum and BuildMesh; the mod's own code is the
/// one the game uses, and it is unchanged). Lengths in metres, as there. The bodies are empty: rounds are not
/// drawn here.
/// </summary>
static class MagazineModel
{
    const float ClayDia = 0.042f, BottomAngleDeg = 12f, ClayLen = 0.29f;
    const float EdgeWidth = 0.004f;          // MagazineArt.EdgeWidth
    public const float EdgeTile = 0.16f;     // MagazineArt.EdgeTile

    public sealed class Body
    {
        public readonly List<Vector3> V = new();
        public readonly List<int> T = new();
        public Vector3 Size;
        public float K;
        public string Note = "";

        int Add(Vector3 v) { V.Add(v); return V.Count - 1; }
        void Tri(int a, int b, int c) { T.Add(a); T.Add(b); T.Add(c); }
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int i = Add(a), j = Add(b), k = Add(c), m = Add(d); Tri(i, j, k); Tri(i, k, m); }

        public void Slab(float x0, float x1, float s0, float s1, float z0, float z1)
        {
            Vector3 P(float x, float s, float z) => new(x, -s, z);
            foreach (float x in new[] { x0, x1 }) Quad(P(x, s0, z0), P(x, s0, z1), P(x, s1, z1), P(x, s1, z0));
            foreach (float z in new[] { z0, z1 }) Quad(P(x0, s0, z), P(x1, s0, z), P(x1, s1, z), P(x0, s1, z));
            foreach (float s in new[] { s0, s1 }) Quad(P(x0, s, z0), P(x1, s, z0), P(x1, s, z1), P(x0, s, z1));
        }

        static readonly int[][] BoxFaces = { new[] { 0, 1, 3, 2 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 3, 7, 5 } };

        public void Prism(Func<int, Vector3> corner)
        {
            Vector3 C(int i) { var c = corner(i); return new Vector3(c.X, -c.Y, c.Z); }
            foreach (var fc in BoxFaces) Quad(C(fc[0]), C(fc[1]), C(fc[2]), C(fc[3]));
        }

        public void Box(Vector3 mn, Vector3 mx, Func<Vector3, Vector3> xf)
        {
            Vector3 C(int i) => xf(new Vector3((i & 1) == 0 ? mn.X : mx.X, (i & 2) == 0 ? mn.Y : mx.Y, (i & 4) == 0 ? mn.Z : mx.Z));
            foreach (var fc in BoxFaces) Quad(C(fc[0]), C(fc[1]), C(fc[2]), C(fc[3]));
        }

        static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }

        public void Bead(float side, float xFace, float zc, float halfW, float height, float s0, float s1, float ramp)
        {
            if (s1 - s0 < 2f * ramp + 1e-4f) return;
            const int across = 6, rampSteps = 4;
            var ss = new List<float>();
            for (int i = 0; i < rampSteps; i++) ss.Add(s0 + ramp * i / rampSteps);
            ss.Add(s0 + ramp); ss.Add(s1 - ramp);
            for (int i = 1; i <= rampSteps; i++) ss.Add(s1 - ramp + ramp * i / rampSteps);
            int[] prev = null;
            foreach (float s in ss)
            {
                float e = MathF.Min(Smooth((s - s0) / ramp), Smooth((s1 - s) / ramp));
                var ring = new int[across + 1];
                for (int j = 0; j <= across; j++)
                {
                    float a = MathF.PI * j / across;
                    ring[j] = Add(new Vector3(side * (xFace + height * e * MathF.Sin(a)), -s, zc - halfW * MathF.Cos(a)));
                }
                if (prev != null)
                    for (int j = 0; j < across; j++) { Tri(prev[j], prev[j + 1], ring[j + 1]); Tri(prev[j], ring[j + 1], ring[j]); }
                prev = ring;
            }
        }

        public void Lathe((float z, float r)[] prof, int sides, Func<Vector3, Vector3> xf)
        {
            var rings = new int[prof.Length][];
            for (int i = 0; i < prof.Length; i++)
            {
                rings[i] = new int[sides];
                for (int k = 0; k < sides; k++)
                {
                    float th = k * MathF.Tau / sides;
                    rings[i][k] = Add(xf(new Vector3(MathF.Cos(th) * prof[i].r, MathF.Sin(th) * prof[i].r, prof[i].z)));
                }
            }
            for (int i = 0; i + 1 < prof.Length; i++)
                for (int k = 0; k < sides; k++)
                {
                    int n = (k + 1) % sides;
                    Tri(rings[i][k], rings[i][n], rings[i + 1][n]);
                    Tri(rings[i][k], rings[i + 1][n], rings[i + 1][k]);
                }
        }

        public void Tube(List<Vector3> path, float r, int sides)
        {
            var rings = new List<int[]>();
            for (int i = 0; i < path.Count; i++)
            {
                var t = Vector3.Normalize(path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)]);
                var u = Vector3.Normalize(Vector3.Cross(t, MathF.Abs(t.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
                var v = Vector3.Cross(t, u);
                var ring = new int[sides];
                for (int k = 0; k < sides; k++) { float a = k * MathF.Tau / sides; ring[k] = Add(path[i] + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r); }
                rings.Add(ring);
            }
            for (int i = 0; i + 1 < rings.Count; i++)
                for (int k = 0; k < sides; k++)
                {
                    int n = (k + 1) % sides;
                    Tri(rings[i][k], rings[i][n], rings[i + 1][n]); Tri(rings[i][k], rings[i + 1][n], rings[i + 1][k]);
                }
        }
    }

    static float TopAbove(float k, float T) => T + 0.002f * k;
    static float BottomDepthFront(float k, float zLen) => 0.020f * k + MathF.Tan(BottomAngleDeg * MathF.PI / 180f) * zLen;

    /// <summary>The straight box magazine, in the model frame: x across, y up from the bottom, z along the round, centred.</summary>
    public static Body Box(float rd, float roundLen, int columns, int rows)
    {
        var g = new Body();
        float k = rd / ClayDia, kl = roundLen / ClayLen;
        float T = 0.003f * Math.Clamp(k, 0.5f, 1.5f), clear = 0.002f * k;
        float colOff = columns == 2 ? rd * MathF.Sqrt(3f) / 4f : 0f;
        float hw = rd / 2f + colOff + clear;
        float zLen = roundLen + 2f * (0.004f * k + T);
        float fixedH = TopAbove(k, T) + 0.004f * k + (columns - 1) * rd / 2f + BottomDepthFront(k, zLen) + 0.008f * k;
        g.Size = new Vector3(2f * (hw + T), fixedH + rows * rd, zLen);
        g.K = k;
        float sA = rd + 0.006f * k, sB = rows * rd + (columns - 1) * rd / 2f + 0.004f * k;
        float z0 = -0.004f * k, z1 = roundLen + 0.004f * k, zr = z0 - T, zf = z1 + T;
        float top = -0.002f * k;
        float tan = MathF.Tan(BottomAngleDeg * MathF.PI / 180f);
        float Hb(float z) => 0.020f * k + tan * (z - zr);
        float bodyEnd = 0.130f * kl;

        foreach (float sg in new[] { -1f, 1f })
        {
            float xi = sg * hw, xo = sg * (hw + T);
            g.Slab(MathF.Min(xi, xo), MathF.Max(xi, xo), top, sA, zr, zf);
            float li = columns == 2 ? sg * rd * 0.33f : sg * (hw - rd * 0.22f);
            g.Slab(MathF.Min(li, xi), MathF.Max(li, xi), top - T, top, z0 + 0.02f * kl, bodyEnd + 0.01f * kl);
        }
        g.Slab(-hw - T, hw + T, top, sA, zr, z0);
        g.Slab(-hw - T, hw + T, rd * 0.55f, sA, z1, zf);
        g.Slab(-0.010f * k, 0.010f * k, 0.004f * k, 0.022f * k, zr - 0.008f * k, zr);
        g.Slab(-0.008f * k, 0.008f * k, rd * 0.6f, rd * 0.6f + 0.014f * k, zf, zf + 0.008f * k);

        foreach (float sg in new[] { -1f, 1f })
        {
            float xi = sg * hw, xo = sg * (hw + T);
            g.Slab(MathF.Min(xi, xo), MathF.Max(xi, xo), sA, sB, zr, zf);
            foreach (float zc in new[] { 0.075f * kl, 0.135f * kl, 0.195f * kl })
                g.Bead(sg, hw + T, zc, 0.008f * k, 0.003f * k, sA + 0.012f * k, sB - 0.012f * k, 0.03f * k);
        }
        g.Slab(-hw - T, hw + T, sA, sB, zr, z0);
        g.Slab(-hw - T, hw + T, sA, sB, z1, zf);

        foreach (float sg in new[] { -1f, 1f })
        {
            float xi = sg * hw, xo = sg * (hw + T);
            g.Prism(i => new Vector3((i & 1) == 0 ? xi : xo, (i & 2) == 0 ? sB : sB + Hb((i & 4) == 0 ? zr : zf), (i & 4) == 0 ? zr : zf));
        }
        g.Prism(i => { float z = (i & 4) == 0 ? zr : z0; return new Vector3((i & 1) == 0 ? -hw - T : hw + T, (i & 2) == 0 ? sB : sB + Hb(z), z); });
        g.Prism(i => { float z = (i & 4) == 0 ? z1 : zf; return new Vector3((i & 1) == 0 ? -hw - T : hw + T, (i & 2) == 0 ? sB : sB + Hb(z), z); });
        float pw = hw + T + 0.004f * k, pr = zr - 0.007f * k, pf = zf + 0.007f * k;
        g.Prism(i => { float z = (i & 4) == 0 ? pr : pf; float s = sB + Hb(z); return new Vector3((i & 1) == 0 ? -pw : pw, (i & 2) == 0 ? s : s + 0.008f * k, z); });

        // Magazine frame to model frame (Magazines.ToModel, nose forward).
        float yTop = g.Size.Y - TopAbove(k, T);
        for (int i = 0; i < g.V.Count; i++) g.V[i] = new Vector3(g.V[i].X, yTop + g.V[i].Y, g.V[i].Z - roundLen / 2f);
        g.Note = $"box, {columns} x {rows} rounds";
        return g;
    }

    /// <summary>The drum magazine at its smallest diameter for the round, in the model frame (y up from the bottom of the drum).</summary>
    public static Body Drum(float rd, float roundLen)
    {
        var g = new Body();
        float k = rd / ClayDia;
        float t = 0.006f * Math.Clamp(k, 0.5f, 1.5f);
        float zLen = roundLen + 2f * (0.008f * k + t);
        float d = 2f * (1.19f * rd + rd + 0.004f * k + 0.010f * k + 0.001f);
        float R = d / 2f - 0.010f * k, Rf = R + 0.010f * k;
        g.Size = new Vector3(d, d, zLen);
        g.K = k;
        int rounds = 0;
        for (float r = 1.19f * rd + rd / 2f; r + rd / 2f <= R - 0.004f * k; r += rd * 0.95f) rounds += Math.Max(1, (int)MathF.Floor(MathF.Tau * r / rd));
        float z0 = -0.008f * k, z1 = roundLen + 0.008f * k, zf = z1 + t;
        Func<Vector3, Vector3> id = p => p;
        static Vector3 Rz(Vector3 p, float a) => new(p.X * MathF.Cos(a) - p.Y * MathF.Sin(a), p.X * MathF.Sin(a) + p.Y * MathF.Cos(a), p.Z);
        g.Lathe(new[] { (z0 - t, 0f), (z0 - t, Rf), (z0, Rf), (z0, R), (z1, R), (z1, Rf), (zf, Rf), (zf, 0f) }, 48, id);
        g.Lathe(new[] { (zf, 0.60f * R), (zf + 0.005f * k, 0.60f * R), (zf + 0.005f * k, 0.65f * R), (zf, 0.65f * R) }, 48, id);
        g.Lathe(new[] { (zf, 0.16f * R), (zf + 0.012f * k, 0.16f * R), (zf + 0.012f * k, 0.13f * R), (zf + 0.03f * k, 0.13f * R), (zf + 0.03f * k, 0f) }, 24, id);
        g.Lathe(new[] { (zf + 0.03f * k, 0.07f * R), (zf + 0.075f * k, 0.07f * R), (zf + 0.075f * k, 0f) }, 12, id);
        for (int i = 0; i < 8; i++)
        {
            float a = MathF.PI / 8f + i * MathF.Tau / 8f;
            if (MathF.Sin(a) < -0.8f) continue;
            g.Box(new Vector3(R - 0.001f * k, -0.006f * k, z0), new Vector3(R + 0.008f * k, 0.006f * k, z1), p => Rz(p, a));
        }
        for (int i = 0; i < 14; i++)
        {
            var c = Rz(new Vector3(R - 0.008f * k, 0, 0), i * MathF.Tau / 14f);
            g.Lathe(new[] { (0f, 0.006f * k), (0.006f * k, 0.006f * k), (0.006f * k, 0f) }, 6, p => p + c + new Vector3(0, 0, zf));
        }
        for (int i = 0; i < 8; i++)
        {
            var c = Rz(new Vector3(0.40f * R, 0, 0), i * MathF.Tau / 8f);
            g.Lathe(new[] { (0f, 0.005f * k), (0.005f * k, 0.005f * k), (0.005f * k, 0f) }, 6, p => p + c + new Vector3(0, 0, zf));
        }
        var path = new List<Vector3>();
        for (int i = 0; i <= 20; i++)
        {
            float u = i / 20f, a = (115f - 85f * u) * MathF.PI / 180f;
            float h = 0.05f * k * MathF.Min(1f, 5f * u * (1f - u) * 1.3f);
            path.Add(Rz(new Vector3(0.84f * R, 0, 0), a) + new Vector3(0, 0, zf + 0.004f * k + h));
        }
        g.Tube(path, 0.008f * k, 8);
        float yc = -R - 0.35f * rd, inner = rd / 2f + 0.002f * k, outer = inner + 0.014f * k;
        void SideBox(float sg, float a, float c, float y0, float y1, float zA, float zB)
        {
            float xa = sg * a, xc = sg * c;
            g.Box(new Vector3(MathF.Min(xa, xc), y0, zA), new Vector3(MathF.Max(xa, xc), y1, zB), id);
        }
        foreach (float sg in new[] { -1f, 1f })
        {
            SideBox(sg, inner, outer, yc - 0.45f * rd, -0.80f * R, z0 - t, z1 + t + 0.03f * k);
            SideBox(sg, 0.30f * rd, outer, yc - 0.45f * rd - 0.004f * k, yc - 0.45f * rd, z0 - t, z1 + t + 0.03f * k);
        }
        g.Box(new Vector3(-outer, yc - 0.45f * rd - 0.004f * k, z1 + t + 0.03f * k), new Vector3(outer, -0.80f * R, z1 + t + 0.036f * k), id);

        // Built around its centre: to the model frame (Magazines.BodyMesh, nose forward).
        for (int i = 0; i < g.V.Count; i++) g.V[i] = new Vector3(g.V[i].X, g.V[i].Y + d / 2f, g.V[i].Z - roundLen / 2f);
        g.Note = $"drum, {rounds} rounds";
        return g;
    }

    /// <summary>
    /// Magazines.BuildMesh: flat-shaded faces drawn from both sides, box-projected surface UVs, and a corner
    /// wear strip on each face along every sharp edge and open sheet edge. The body's points are first put
    /// through place (into the scene, in its units); unitsPerMetre is the scene's scale. Surface UVs are the
    /// scene position; strip v is the length along the edge times edgeVPerUnit. Returns the strip count.
    /// </summary>
    public static int Append(LitMesh o, Body g, Func<Vector3, Vector3> place, float unitsPerMetre, int surfaceMaterial, int edgeMaterial, float edgeVPerUnit, float smoothDeg = 0f)
    {
        float u = unitsPerMetre, k = Math.Clamp(g.K, 0.5f, 1.6f);
        var v = new List<Vector3>(g.V.Count);
        foreach (var p in g.V) v.Add(place(p));
        var tris = g.T;
        int first = o.P.Count;

        Vector2 Uv(Vector3 p, Vector3 n)
        {
            float ax = Math.Abs(n.X), ay = Math.Abs(n.Y), az = Math.Abs(n.Z);
            return ax >= ay && ax >= az ? new Vector2(p.Z, p.Y) : ay >= az ? new Vector2(p.X, p.Z) : new Vector2(p.X, p.Y);
        }
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 want, int material)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), want) < 0f) { (b, c) = (c, b); (ub, uc) = (uc, ub); }
            o.P.Add(a); o.P.Add(b); o.P.Add(c);
            o.N.Add(want); o.N.Add(want); o.N.Add(want);
            o.UV.Add(ua); o.UV.Add(ub); o.UV.Add(uc);
            o.Material.Add(material);
        }

        var ids = new Dictionary<(int, int, int), int>();
        int Id(Vector3 p)
        {
            float s = 20000f / u;
            var q = ((int)MathF.Round(p.X * s), (int)MathF.Round(p.Y * s), (int)MathF.Round(p.Z * s));
            if (!ids.TryGetValue(q, out int id)) ids[q] = id = ids.Count;
            return id;
        }
        var faces = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 lo, Vector3 hi)>(tris.Count / 3);
        var edges = new Dictionary<(int, int), List<(Vector3 p, Vector3 q, Vector3 o, int face)>>();
        for (int i = 0; i + 2 < tris.Count; i += 3)
        {
            Vector3 a = v[tris[i]], b = v[tris[i + 1]], c = v[tris[i + 2]];
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-16f * u * u * u * u) continue;
            n = Vector3.Normalize(n);
            Face(a, b, c, Uv(a, n), Uv(b, n), Uv(c, n), n, surfaceMaterial);
            Face(a, b, c, Uv(a, n), Uv(b, n), Uv(c, n), -n, surfaceMaterial);
            int f = faces.Count;
            faces.Add((a, b, c, n, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c))));
            int ia = Id(a), ib = Id(b), ic = Id(c);
            void Edge(int i0, int i1, Vector3 p, Vector3 q, Vector3 opp)
            {
                if (i0 == i1) return;
                var key = i0 < i1 ? (i0, i1) : (i1, i0);
                if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<(Vector3, Vector3, Vector3, int)>(2);
                list.Add(i0 < i1 ? (p, q, opp, f) : (q, p, opp, f));
            }
            Edge(ia, ib, a, b, c); Edge(ib, ic, b, c, a); Edge(ic, ia, c, a, b);
        }

        // Magazines.BuildMesh's smooth shading: a corner takes the average of the faces round its point within the angle.
        if (smoothDeg > 0f)
        {
            float cos = MathF.Cos(smoothDeg * MathF.PI / 180f);
            var at = new Dictionary<int, List<Vector3>>();
            foreach (var fc in faces)
                foreach (var p in new[] { fc.a, fc.b, fc.c })
                {
                    int id = Id(p);
                    if (!at.TryGetValue(id, out var ns)) at[id] = ns = new List<Vector3>(6);
                    ns.Add(fc.n);
                }
            for (int j = 0; j < faces.Count * 6; j++)
            {
                Vector3 n = faces[j / 6].n, sum = Vector3.Zero;
                foreach (var m in at[Id(o.P[first + j])]) if (Vector3.Dot(m, n) >= cos) sum += m;
                if (sum.LengthSquared() > 1e-10f) o.N[first + j] = Vector3.Normalize(sum) * (j % 6 < 3 ? 1f : -1f);
            }
        }

        static bool Inside(Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
            => Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0f && Vector3.Dot(Vector3.Cross(c - b, p - b), n) >= 0f && Vector3.Dot(Vector3.Cross(a - c, p - c), n) >= 0f;
        static float Hash01(int a, int b)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
        }

        int stripCount = 0;
        float width = EdgeWidth * k * u, lift = 0.00015f * k * u;
        const float SharpCos = -0.82f;
        foreach (var kv in edges)
        {
            var list = kv.Value;
            Vector3 p0 = list[0].p, p1 = list[0].q;
            float len = Vector3.Distance(p0, p1);
            if (len < 0.0005f * u) continue;
            Vector3 e = (p1 - p0) / len;
            var into = new List<(Vector3 d, float h, int face)>(list.Count);
            foreach (var (p, q, opp, face) in list)
            {
                Vector3 w = opp - p0;
                Vector3 d = w - e * Vector3.Dot(w, e);
                float h = d.Length();
                if (h < 1e-5f * u) continue;
                into.Add((d / h, h, face));
            }
            if (into.Count == 0) continue;
            bool sharp = false;
            if (into.Count == 1)
            {
                Vector3 probe = (p0 + p1) * 0.5f - into[0].d * 0.0003f * u;
                Vector3 fn = faces[into[0].face].n;
                sharp = true;
                for (int f = 0; f < faces.Count && sharp; f++)
                {
                    if (f == into[0].face) continue;
                    var t = faces[f];
                    float tol = 1e-4f * u;
                    if (probe.X < t.lo.X - tol || probe.X > t.hi.X + tol || probe.Y < t.lo.Y - tol || probe.Y > t.hi.Y + tol || probe.Z < t.lo.Z - tol || probe.Z > t.hi.Z + tol) continue;
                    if (Math.Abs(Vector3.Dot(t.n, fn)) < 0.99f || Math.Abs(Vector3.Dot(probe - t.a, t.n)) > 0.00005f * u) continue;
                    if (Inside(probe, t.a, t.b, t.c, t.n)) sharp = false;
                }
            }
            else
            {
                for (int i = 0; i < into.Count && !sharp; i++)
                    for (int j = i + 1; j < into.Count && !sharp; j++)
                    {
                        float dot = Vector3.Dot(into[i].d, into[j].d);
                        if (dot > SharpCos && dot < 0.999f) sharp = true;
                    }
            }
            if (!sharp) continue;

            float v0 = Hash01(kv.Key.Item1, kv.Key.Item2) * 8f, v1 = v0 + len * edgeVPerUnit;
            foreach (var (d, h, face) in into)
            {
                float w = Math.Min(width, 0.45f * h);
                if (w < 0.0003f * u) continue;
                float u0 = 0.02f, u1 = 0.02f + 0.96f * (w / width);
                Vector3 n = Vector3.Normalize(Vector3.Cross(e, d));
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 want = n * side, off = want * lift;
                    Vector3 a = p0 + off, b = p1 + off, c = p1 + d * w + off, dd = p0 + d * w + off;
                    Face(a, b, c, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), want, edgeMaterial);
                    Face(a, c, dd, new Vector2(u0, v0), new Vector2(u1, v1), new Vector2(u1, v0), want, edgeMaterial);
                }
                stripCount++;
            }
        }
        return stripCount;
    }
}

/// <summary>Each autocannon breech with a box magazine and a drum magazine beside it. Run: dotnet run -c Release -- [out folder] feed</summary>
internal static class FeedPreview
{
    static readonly V Top = V.Hex("d4d7db"), Bottom = V.Hex("9da1a7");

    static LitView Look(float x, float y, float z, float zoom, Vector3 focus) => new LitView(new Vector3(-x, y, z), zoom, new Vector3(-focus.X, focus.Y, focus.Z));

    public static void Run(string outDir)
    {
        string o = Path.Combine(outDir, "autocannons");
        Directory.CreateDirectory(o);
        BreechPreview.BuildMaterials();
        // The magazines use the mod's calls: PaintSurface and PaintEdge (normal wear) in the magazine's colour, which
        // are the autocannons' black paint and black edge maps. The mod draws its strips in full, so here too.
        var mats = new List<LitMaterial>(BreechPreview.materials);
        var edge = mats[(int)Breeches.Look.BlackEdge];
        mats.Add(new LitMaterial { Name = "magazine edge", W = edge.W, H = edge.H, Colour = edge.Colour, Surface = edge.Surface, Occlusion = edge.Occlusion, UScale = edge.UScale, VScale = edge.VScale, Overlay = true, Opaque = true });
        int surfaceMat = (int)Breeches.Look.Black, edgeMat = mats.Count - 1;

        const float propellant = 4f, metresPerCalibre = BreechArt.RefCalibre, units = 1f / metresPerCalibre;
        const float roundDia = 1.3f * metresPerCalibre, roundLen = 7f * metresPerCalibre;
        float edgeV = metresPerCalibre / MagazineModel.EdgeTile / edge.VScale;
        float depth = Breech.DefaultBlockDepth + propellant;

        // Black gloss paint mostly mirrors its surroundings: light this sheet brighter so the parts read.
        float exposure = LitRenderer.Exposure;
        LitRenderer.Exposure = 2.2f;
        var cells = new List<(string, string, Image)>();
        foreach (bool large in new[] { true, false })
        {
            var e = large ? Autocannon.LargeEnvelope : Autocannon.SmallEnvelope;
            var mesh = BreechPreview.ForRender(large ? Autocannon.BuildLarge(propellant) : Autocannon.BuildSmall(propellant));
            var box = MagazineModel.Box(roundDia, roundLen, large ? 2 : 1, 3);
            var drum = MagazineModel.Drum(roundDia, roundLen);
            // Scene, in calibres, before the renderer's mirror: breech on the bore, box magazine to one side, drum to
            // the other, each well clear of it so nothing overlaps in either view. The magazines are drawn at half
            // size (user, for the preview): their texture keeps the scene's scale.
            const float half = 0.5f, gap = 2.2f;
            float s = units * half;
            float boxX = e.x0 - gap - box.Size.X * s / 2f, drumX = e.x1 + gap + drum.Size.X * s / 2f;
            float drumLow = (0.80f * roundDia + 0.004f * drum.K) * s + 0.05f;   // the feed throat hangs below the drum
            Func<Vector3, Vector3> At(float x, float y) => p => { var q = p * s + new Vector3(x, y, -depth / 2f); return new Vector3(-q.X, q.Y, q.Z); };
            int boxStrips = MagazineModel.Append(mesh, box, At(boxX, e.y0), s, surfaceMat, edgeMat, edgeV);
            int drumStrips = MagazineModel.Append(mesh, drum, At(drumX, e.y0 + drumLow), s, surfaceMat, edgeMat, edgeV);
            Console.WriteLine($"{(large ? "Large" : "Small")}: {box.Note}, {box.T.Count / 3} faces, {boxStrips} strips; {drum.Note}, {drum.T.Count / 3} faces, {drumStrips} strips");

            float x0 = boxX - box.Size.X * s / 2f, x1 = drumX + drum.Size.X * s / 2f;
            float yTop = e.y0 + MathF.Max(MathF.Max(box.Size.Y, drum.Size.Y) * s + drumLow, e.y1 - e.y0);
            var focus = new Vector3((x0 + x1) / 2f, (e.y0 + yTop) / 2f, -depth / 2f);
            float radius = new Vector3(x1 - x0, yTop - e.y0, depth).Length() / 2f;
            string title = large ? "Large autocannon" : "Small autocannon";
            string note = $"{box.Note}, breech, {drum.Note}; magazines at half size";
            cells.Add((title, "from behind - " + note, LitRenderer.Render(mesh, mats, Look(-0.12f, 0.55f, -1f, 1.45f, focus), 1300, 700, Top, Bottom, radius)));
            cells.Add((title, "from the front", LitRenderer.Render(mesh, mats, Look(0.12f, 0.55f, 1f, 1.45f, focus), 1300, 700, Top, Bottom, radius)));
            Console.WriteLine("rendered " + title);
        }
        LitRenderer.Exposure = exposure;
        LitRenderer.Sheet(Path.Combine(o, "autocannons_with_magazines.png"), "Autocannon breeches with box and drum magazines - one black paint", cells, 1);
        Console.WriteLine("written to " + Path.Combine(o, "autocannons_with_magazines.png"));
    }
}
