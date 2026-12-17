using System;
using System.Collections.Generic;
using System.Numerics;

namespace Prerender.Breeches;

// Breech models with everything a lit material needs: outward-wound faces, smooth normals on round parts,
// UVs in calibres, a look per face, and corner-wear strips along chosen sharp edges (the magazines' scheme:
// a narrow strip lying just above the face, u from the edge inward, v along the edge).

enum Group { Base, Breech, Block, Context }
enum Look { Paint, Steel, Chrome, PaintEdgeLight, PaintEdge, PaintEdgeHeavy, SteelEdge, Scraped, Black, BlackEdgeLight, BlackEdge, BlackEdgeHeavy }

/// <summary>What a part is made of: its animation group, its surface look, and how worn its edges are (0 none, 1 light, 2 normal, 3 heavy).</summary>
sealed class Skin
{
    public Group Group; public Look Look; public int Wear;
    public Skin(Group g, Look l, int wear = 0) { Group = g; Look = l; Wear = wear; }
}

/// <summary>Triangle soup: triangle k is vertices 3k, 3k + 1, 3k + 2, wound anticlockwise seen from outside.</summary>
sealed class PMesh
{
    public List<Vector3> P = new(), N = new();
    public List<Vector2> UV = new();
    public List<(Group group, Look look, bool strip, Vector3 n)> T = new();
    readonly List<(Vector3 p0, Vector3 p1, Vector3 i0, Vector3 i1, Vector3 n, float f0, float f1, float v0, float v1, Group g, Look look, int tier)> strips = new();

    public const float Lift = 0.002f;   // calibres; the strip's height above its face

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 outward, Skin s, Look? look = null)
        => Add(a, b, c, ua, ub, uc, outward, s.Group, look ?? s.Look, false);

    void Add(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, Vector3 outward, Group g, Look look, bool strip)
    {
        var n = Vector3.Cross(b - a, c - a);
        if (n.LengthSquared() < 1e-14f) return;
        if (Vector3.Dot(n, outward) < 0) { (b, c) = (c, b); (ub, uc) = (uc, ub); n = -n; }
        P.Add(a); P.Add(b); P.Add(c); UV.Add(ua); UV.Add(ub); UV.Add(uc);
        T.Add((g, look, strip, Vector3.Normalize(n)));
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3 outward, Skin s, Look? look = null)
    {
        Tri(a, b, c, ua, ub, uc, outward, s, look);
        Tri(a, c, d, ua, uc, ud, outward, s, look);
    }

    /// <summary>A wear strip on a face with normal n: along the edge p0-p1, reaching in to i0-i1. f = reach as a fraction of the nominal width.</summary>
    public void Strip(Vector3 p0, Vector3 p1, Vector3 i0, Vector3 i1, Vector3 n, float f0, float f1, float v0, float v1, Group g, Look look, int tier = 1)
        => strips.Add((p0, p1, i0, i1, Vector3.Normalize(n), f0, f1, v0, v1, g, look, tier));

    static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));

    /// <summary>Works out the normals (smooth where faces meet at under 25 degrees) and lays the wear strips.</summary>
    public void Finish()
    {
        var at = new Dictionary<(int, int, int), List<(Vector3 n, float w)>>();
        for (int t = 0; t < T.Count; t++)
        {
            float area = Vector3.Cross(P[3 * t + 1] - P[3 * t], P[3 * t + 2] - P[3 * t]).Length();
            for (int k = 0; k < 3; k++)
            {
                var key = Key(P[3 * t + k]);
                if (!at.TryGetValue(key, out var list)) at[key] = list = new();
                list.Add((T[t].n, area));
            }
        }
        const float cos = 0.9063f;
        Vector3 Smooth(Vector3 p, Vector3 n)
        {
            if (!at.TryGetValue(Key(p), out var list)) return n;
            var sum = Vector3.Zero;
            foreach (var (fn, w) in list) if (Vector3.Dot(fn, n) > cos) sum += fn * w;
            return sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : n;
        }
        N.Clear();
        for (int t = 0; t < T.Count; t++) for (int k = 0; k < 3; k++) N.Add(Smooth(P[3 * t + k], T[t].n));

        foreach (var s in strips)
        {
            Vector3 n0 = Smooth(s.p0, s.n), n1 = Smooth(s.p1, s.n);
            float lift = Lift * s.tier;
            Vector3 a = s.p0 + n0 * lift, b = s.p1 + n1 * lift, c = s.i1 + n1 * lift, d = s.i0 + n0 * lift;
            Vector2 ua = new(0.02f, s.v0), ub = new(0.02f, s.v1), uc = new(0.02f + 0.96f * s.f1, s.v1), ud = new(0.02f + 0.96f * s.f0, s.v0);
            foreach (var (x, y, z, ux, uy, uz, nx, ny, nz) in new[] { (a, b, c, ua, ub, uc, n0, n1, n1), (a, c, d, ua, uc, ud, n0, n1, n0) })
            {
                int before = T.Count;
                Vector3 q1 = y, q2 = z, m1 = ny, m2 = nz;
                if (Vector3.Dot(Vector3.Cross(y - x, z - x), s.n) < 0) { q1 = z; q2 = y; m1 = nz; m2 = ny; }
                Add(x, y, z, ux, uy, uz, s.n, s.g, s.look, true);
                if (T.Count > before) { N.Add(nx); N.Add(m1); N.Add(m2); }
            }
        }
        strips.Clear();
    }

    /// <summary>The same mesh mirrored in x (the game is left-handed, the preview right-handed).</summary>
    public PMesh MirrorX()
    {
        var o = new PMesh();
        for (int t = 0; t < T.Count; t++)
        {
            foreach (int k in new[] { 0, 2, 1 })
            {
                var p = P[3 * t + k]; var n = N[3 * t + k];
                o.P.Add(new(-p.X, p.Y, p.Z)); o.N.Add(new(-n.X, n.Y, n.Z)); o.UV.Add(UV[3 * t + k]);
            }
            o.T.Add((T[t].group, T[t].look, T[t].strip, new Vector3(-T[t].n.X, T[t].n.Y, T[t].n.Z)));
        }
        return o;
    }

    public int Count(Group g, bool strip)
    {
        int n = 0;
        foreach (var t in T) if (t.group == g && t.strip == strip) n++;
        return n;
    }
}

/// <summary>Outlines in a plane, and solids made from them.</summary>
static class Geo
{
    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>A rectangle with cut or rounded corners, anticlockwise from the +,+ corner; 4 x (seg + 1) points.</summary>
    public static List<Vector2> RoundRect(float hx, float hy, float rc, int seg, float cx = 0f, float cy = 0f)
    {
        var o = new List<Vector2>();
        (float sx, float sy)[] c = { (1, 1), (-1, 1), (-1, -1), (1, -1) };
        for (int q = 0; q < 4; q++)
            for (int i = 0; i <= seg; i++)
            {
                float a = (q + i / (float)seg) * MathF.PI / 2;
                o.Add(new(cx + c[q].sx * (hx - rc) + MathF.Cos(a) * rc, cy + c[q].sy * (hy - rc) + MathF.Sin(a) * rc));
            }
        return o;
    }

    /// <summary>A rectangle (x within +-hx, y from yBottom to yTop) with a U cut into its top edge: straight sides at x = +-a, round bottom about the origin.</summary>
    public static List<Vector2> Notched(float hx, float yTop, float yBottom, float rc, int seg, float a, int arc)
    {
        var o = RoundRect(hx, (yTop - yBottom) / 2, rc, seg, 0f, (yTop + yBottom) / 2);
        var u = new List<Vector2> { new(a, yTop) };
        for (int i = 0; i <= arc; i++) { float t = -MathF.PI * i / arc; u.Add(new(a * MathF.Cos(t), a * MathF.Sin(t))); }
        u[1] = new(a, 0f); u[^1] = new(-a, 0f);
        u.Add(new(-a, yTop));
        o.InsertRange(seg + 1, u);
        return o;
    }

    /// <summary>The x >= 0 half of a rectangle with half a round hole (radius r, about the origin) cut from its straight edge.</summary>
    public static List<Vector2> HalfWithHole(float hx, float hy, float rc, int seg, float r, int arc)
    {
        var full = RoundRect(hx, hy, rc, seg);
        var o = new List<Vector2> { new(0f, -hy) };
        for (int i = 3 * (seg + 1); i < 4 * (seg + 1); i++) o.Add(full[i]);
        for (int i = 0; i <= seg; i++) o.Add(full[i]);
        o.Add(new(0f, hy));
        for (int i = 0; i <= arc; i++)
        {
            float t = MathF.PI / 2 - MathF.PI * i / arc;
            o.Add(i == 0 ? new(0f, r) : i == arc ? new(0f, -r) : new(r * MathF.Cos(t), r * MathF.Sin(t)));
        }
        return o;
    }

    public static List<Vector2> MirrorX(List<Vector2> p)
    {
        var o = new List<Vector2>();
        for (int i = p.Count - 1; i >= 0; i--) o.Add(new(-p[i].X, p[i].Y));
        return o;
    }

    /// <summary>The part of a convex outline with x at least (or at most) x0.</summary>
    public static List<Vector2> ClipX(List<Vector2> p, float x0, bool greater)
    {
        var o = new List<Vector2>();
        for (int i = 0; i < p.Count; i++)
        {
            Vector2 a = p[i], b = p[(i + 1) % p.Count];
            bool ia = greater ? a.X >= x0 : a.X <= x0, ib = greater ? b.X >= x0 : b.X <= x0;
            if (ia) o.Add(a);
            if (ia != ib) { float t = (x0 - a.X) / (b.X - a.X); o.Add(new(x0, a.Y + t * (b.Y - a.Y))); }
        }
        return o;
    }

    public static List<Vector2> Circle(Vector2 c, float r, int n)
    {
        var o = new List<Vector2>();
        for (int i = 0; i < n; i++) { float a = MathF.Tau * i / n; o.Add(c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r); }
        return o;
    }

    /// <summary>A tongue: half a circle about c on the side away from foot, then straight sides back to a flat end at foot (its last edge).</summary>
    public static List<Vector2> Tongue(Vector2 c, Vector2 foot, float r, int seg)
    {
        var d = Vector2.Normalize(c - foot);
        float a0 = MathF.Atan2(d.Y, d.X);
        var n = new Vector2(-d.Y, d.X);
        var o = new List<Vector2>();
        for (int i = 0; i <= seg; i++) { float a = a0 - MathF.PI / 2 + MathF.PI * i / seg; o.Add(c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r); }
        o.Add(foot + n * r); o.Add(foot - n * r);
        return o;
    }

    /// <summary>Ear clipping for a simple outline (either winding).</summary>
    public static List<(int, int, int)> Triangulate(List<Vector2> p)
    {
        int n = p.Count;
        float area = 0f;
        for (int i = 0; i < n; i++) area += Cross(p[i], p[(i + 1) % n]);
        var idx = new List<int>();
        if (area >= 0) for (int i = 0; i < n; i++) idx.Add(i); else for (int i = n - 1; i >= 0; i--) idx.Add(i);
        var tris = new List<(int, int, int)>();
        int guard = 0;
        while (idx.Count > 3 && guard++ < 100000)
        {
            bool clipped = false;
            for (int i = 0; i < idx.Count && !clipped; i++)
            {
                int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                Vector2 a = p[ia], b = p[ib], c = p[ic];
                float cr = Cross(b - a, c - b);
                if (cr < -1e-7f) continue;
                if (cr <= 1e-7f) { idx.RemoveAt(i); clipped = true; break; }
                bool empty = true;
                foreach (int k in idx)
                {
                    if (k == ia || k == ib || k == ic) continue;
                    var q = p[k];
                    if (Cross(b - a, q - a) > 1e-7f && Cross(c - b, q - b) > 1e-7f && Cross(a - c, q - c) > 1e-7f) { empty = false; break; }
                }
                if (!empty) continue;
                tris.Add((ia, ib, ic)); idx.RemoveAt(i); clipped = true;
            }
            if (!clipped) { tris.Add((idx[0], idx[1], idx[2])); idx.RemoveAt(1); Failures++; }
        }
        if (idx.Count == 3) tris.Add((idx[0], idx[1], idx[2]));
        return tris;
    }
    public static int Failures;

    // ------------------------------------------------------------------ wear

    public static float Width(int cls) => cls >= 3 ? 0.10f : cls == 2 ? 0.07f : 0.05f;
    public static Look? StripLook(Look l, int cls) => l switch
    {
        Look.Paint => cls >= 3 ? Look.PaintEdgeHeavy : cls == 2 ? Look.PaintEdge : Look.PaintEdgeLight,
        Look.Black => cls >= 3 ? Look.BlackEdgeHeavy : cls == 2 ? Look.BlackEdge : Look.BlackEdgeLight,
        // Bare and polished steel take no edge wear: there is no paint on them to wear through.
        _ => null,
    };
    static uint chain;
    static float Offset() { chain++; return (chain * 2654435761u % 1000u) / 125f; }

    /// <summary>Everything the solids need to know about an outline.</summary>
    sealed class Ring
    {
        public readonly List<Vector2> P; public readonly int N;
        public readonly float[] Along, Len; public readonly Vector2[] Dir, Out;
        public Ring(List<Vector2> p)
        {
            P = p; N = p.Count; Along = new float[N + 1]; Len = new float[N]; Dir = new Vector2[N]; Out = new Vector2[N];
            for (int i = 0; i < N; i++)
            {
                var d = p[(i + 1) % N] - p[i];
                Len[i] = d.Length();
                Dir[i] = Len[i] > 1e-7f ? d / Len[i] : Vector2.Zero;
                Out[i] = new(Dir[i].Y, -Dir[i].X);
                Along[i + 1] = Along[i] + Len[i];
            }
        }
        public bool Sharp(int v) => Cross(Dir[(v - 1 + N) % N], Dir[v]) > 0.5f;   // a convex corner of 30 degrees or more
    }

    // ------------------------------------------------------------------ solids

    /// <summary>
    /// A prism along z from an anticlockwise outline. skip leaves out the side faces of chosen edges; lookAt
    /// gives chosen edges another look. rim0 / rim1 wear the rim of that cap (on the cap and on the sides);
    /// corners wears the sharp convex edges that run along z. wearAt gives the wear class per outline edge.
    /// </summary>
    public static void Extrude(PMesh m, List<Vector2> p, float z0, float z1, Func<Vector3, Vector3> xf, Skin s,
                               bool cap0 = true, bool cap1 = true, Func<Vector2, Vector2, bool> skip = null,
                               Func<Vector2, Vector2, Look?> lookAt = null, Look? capLook0 = null, Look? capLook1 = null,
                               bool rim0 = false, bool rim1 = false, bool corners = false, Func<Vector2, Vector2, int> wearAt = null, bool turnCaps = false)
    {
        var r = new Ring(p); int n = r.N;
        var origin = xf(Vector3.Zero);
        Vector3 At(Vector2 q, float z) => xf(new Vector3(q.X, q.Y, z));
        Vector3 Dir(Vector2 d, float z = 0f) => xf(new Vector3(d.X, d.Y, z)) - origin;
        bool Skip(int i) => r.Len[i] < 1e-6f || (skip != null && skip(p[i], p[(i + 1) % n]));
        Look LookOf(int i) => lookAt?.Invoke(p[i], p[(i + 1) % n]) ?? s.Look;
        int Wear(int i) => Skip(i) ? 0 : wearAt != null ? wearAt(p[i], p[(i + 1) % n]) : s.Wear;
        Vector2 CapUv(Vector2 q) => turnCaps ? new Vector2(q.Y, q.X) : q;   // turned: the grain runs along y

        for (int i = 0; i < n; i++)
        {
            if (Skip(i)) continue;
            int j = (i + 1) % n;
            m.Quad(At(p[i], z0), At(p[j], z0), At(p[j], z1), At(p[i], z1),
                   new(r.Along[i], z0), new(r.Along[i + 1], z0), new(r.Along[i + 1], z1), new(r.Along[i], z1), Dir(r.Out[i]), s, LookOf(i));
        }
        float sign = z0 > z1 ? 1f : -1f;   // cap0 faces +z when z0 is the higher end
        if (cap0 || cap1)
            foreach (var (a, b, c) in Triangulate(p))
            {
                if (cap0) m.Tri(At(p[a], z0), At(p[b], z0), At(p[c], z0), CapUv(p[a]), CapUv(p[b]), CapUv(p[c]), Dir(Vector2.Zero, sign), s, capLook0);
                if (cap1) m.Tri(At(p[a], z1), At(p[b], z1), At(p[c], z1), CapUv(p[a]), CapUv(p[b]), CapUv(p[c]), Dir(Vector2.Zero, -sign), s, capLook1);
            }

        Vector2 Inset(int v, int e, float w)
        {
            int other = e == v ? (v - 1 + n) % n : v;
            if (Wear(other) == 0) return p[v] - r.Out[e] * w;
            float k = 1f + Vector2.Dot(r.Out[e], r.Out[other]);
            return k < 0.35f ? p[v] - r.Out[e] * w : p[v] - (r.Out[e] + r.Out[other]) * (w / k);
        }
        void Rim(float z, float other, float zOut, Look capLook)
        {
            float v0 = Offset();
            for (int i = 0; i < n; i++)
            {
                int cls = Wear(i); if (cls == 0) continue;
                int j = (i + 1) % n; float w = Width(cls);
                if (StripLook(capLook, cls) is Look onCap)
                    m.Strip(At(p[i], z), At(p[j], z), At(Inset(i, i, w), z), At(Inset(j, i, w), z), Dir(Vector2.Zero, zOut), 1f, 1f,
                            v0 + r.Along[i], v0 + r.Along[i + 1], s.Group, onCap);
                if (StripLook(LookOf(i), cls) is Look onSide)
                {
                    float ws = MathF.Min(w, 0.45f * MathF.Abs(other - z)), zi = z + MathF.Sign(other - z) * ws;
                    m.Strip(At(p[i], z), At(p[j], z), At(p[i], zi), At(p[j], zi), Dir(r.Out[i]), ws / w, ws / w,
                            v0 + r.Along[i], v0 + r.Along[i + 1], s.Group, onSide);
                }
            }
        }
        if (rim0 && cap0) Rim(z0, z1, sign, capLook0 ?? s.Look);
        if (rim1 && cap1) Rim(z1, z0, -sign, capLook1 ?? s.Look);

        if (corners)
            for (int v = 0; v < n; v++)
            {
                int e0 = (v - 1 + n) % n, e1 = v;
                if (Wear(e0) == 0 || Wear(e1) == 0 || !r.Sharp(v)) continue;
                int cls = Math.Max(Wear(e0), Wear(e1)); float w = Width(cls), v0 = Offset();
                if (StripLook(LookOf(e0), cls) is Look l0)
                {
                    float w0 = MathF.Min(w, 0.45f * r.Len[e0]); var q = p[v] - r.Dir[e0] * w0;
                    m.Strip(At(p[v], z0), At(p[v], z1), At(q, z0), At(q, z1), Dir(r.Out[e0]), w0 / w, w0 / w, v0 + z0, v0 + z1, s.Group, l0, 2);
                }
                if (StripLook(LookOf(e1), cls) is Look l1)
                {
                    float w1 = MathF.Min(w, 0.45f * r.Len[e1]); var q = p[v] + r.Dir[e1] * w1;
                    m.Strip(At(p[v], z0), At(p[v], z1), At(q, z0), At(q, z1), Dir(r.Out[e1]), w1 / w, w1 / w, v0 + z0, v0 + z1, s.Group, l1, 2);
                }
            }
    }

    /// <summary>
    /// The side faces between two outlines with the same number of points. ridge0 / ridge1 wear the faces along
    /// that end's outline (class per edge; null for none); corners wears the sharp convex edges that run between
    /// the two outlines.
    /// </summary>
    public static void Loft(PMesh m, List<Vector2> p, float z0, List<Vector2> q, float z1, Func<Vector3, Vector3> xf, Skin s,
                            Func<Vector2, Vector2, Look?> lookAt = null, bool corners = false, Func<Vector2, Vector2, int> wearAt = null,
                            Func<Vector2, Vector2, int> ridge0 = null, Func<Vector2, Vector2, int> ridge1 = null)
    {
        var rp = new Ring(p); var rq = new Ring(q); int n = rp.N;
        var origin = xf(Vector3.Zero);
        Vector3 Dir(Vector3 d) => xf(d) - origin;
        Vector3 A(int i) => new(p[i].X, p[i].Y, z0);
        Vector3 B(int i) => new(q[i].X, q[i].Y, z1);
        bool Skip(int i) => rp.Len[i] < 1e-6f && rq.Len[i] < 1e-6f;
        Look LookOf(int i) => lookAt?.Invoke(p[i], p[(i + 1) % n]) ?? s.Look;
        int Wear(int i) => Skip(i) ? 0 : wearAt != null ? wearAt(p[i], p[(i + 1) % n]) : s.Wear;
        var face = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            if (Skip(i)) continue;
            int j = (i + 1) % n;
            var o2 = rp.Len[i] > 1e-6f ? rp.Out[i] : rq.Out[i];
            var fn = Vector3.Cross(A(j) - A(i), B(i) - A(i));
            if (fn.LengthSquared() < 1e-12f) fn = Vector3.Cross(B(j) - A(i), B(i) - A(i));
            fn = Vector3.Normalize(fn);
            if (Vector3.Dot(fn, new Vector3(o2.X, o2.Y, 0f)) < 0) fn = -fn;
            face[i] = fn;
            m.Quad(xf(A(i)), xf(A(j)), xf(B(j)), xf(B(i)),
                   new(rp.Along[i], z0), new(rp.Along[i + 1], z0), new(rp.Along[i + 1], z1), new(rp.Along[i], z1), Dir(fn), s, LookOf(i));
        }

        void Ridge(Func<int, Vector3> near, Func<int, Vector3> far, Ring ring, Func<Vector2, Vector2, int> at)
        {
            if (at == null) return;
            float v0 = Offset();
            for (int i = 0; i < n; i++)
            {
                if (Skip(i)) continue;
                int j = (i + 1) % n, cls = at(ring.P[i], ring.P[j]);
                if (cls <= 0 || StripLook(LookOf(i), cls) is not Look look) continue;
                float w = Width(cls);
                Vector3 d0 = far(i) - near(i), d1 = far(j) - near(j);
                float l0 = d0.Length(), l1 = d1.Length();
                if (l0 < 1e-5f || l1 < 1e-5f) continue;
                float w0 = MathF.Min(w, 0.45f * l0), w1 = MathF.Min(w, 0.45f * l1);
                m.Strip(xf(near(i)), xf(near(j)), xf(near(i) + d0 / l0 * w0), xf(near(j) + d1 / l1 * w1), Dir(face[i]), w0 / w, w1 / w,
                        v0 + ring.Along[i], v0 + ring.Along[i + 1], s.Group, look);
            }
        }
        Ridge(A, B, rp, ridge0);
        Ridge(B, A, rq, ridge1);

        if (corners)
            for (int v = 0; v < n; v++)
            {
                int e0 = (v - 1 + n) % n, e1 = v;
                if (Wear(e0) == 0 || Wear(e1) == 0 || !(rp.Sharp(v) || rq.Sharp(v))) continue;
                int cls = Math.Max(Wear(e0), Wear(e1)); float w = Width(cls), v0 = Offset();
                float length = (B(v) - A(v)).Length();
                if (StripLook(LookOf(e0), cls) is Look l0)
                {
                    float w0 = MathF.Min(w, 0.45f * MathF.Min(rp.Len[e0], rq.Len[e0]));
                    var ia = A(v) - new Vector3(rp.Dir[e0].X, rp.Dir[e0].Y, 0) * w0; var ib = B(v) - new Vector3(rq.Dir[e0].X, rq.Dir[e0].Y, 0) * w0;
                    if (w0 > 1e-4f) m.Strip(xf(A(v)), xf(B(v)), xf(ia), xf(ib), Dir(face[e0]), w0 / w, w0 / w, v0, v0 + length, s.Group, l0, 2);
                }
                if (StripLook(LookOf(e1), cls) is Look l1)
                {
                    float w1 = MathF.Min(w, 0.45f * MathF.Min(rp.Len[e1], rq.Len[e1]));
                    var ia = A(v) + new Vector3(rp.Dir[e1].X, rp.Dir[e1].Y, 0) * w1; var ib = B(v) + new Vector3(rq.Dir[e1].X, rq.Dir[e1].Y, 0) * w1;
                    if (w1 > 1e-4f) m.Strip(xf(A(v)), xf(B(v)), xf(ia), xf(ib), Dir(face[e1]), w1 / w, w1 / w, v0, v0 + length, s.Group, l1, 2);
                }
            }
    }

    /// <summary>A flat face from an outline, facing +z (zOut = 1) or -z (zOut = -1). rim wears its edge (class per edge).</summary>
    public static void Cap(PMesh m, List<Vector2> p, float z, float zOut, Func<Vector3, Vector3> xf, Skin s, Look? look = null,
                           Func<Vector2, Vector2, int> rim = null, bool turn = false)
    {
        var origin = xf(Vector3.Zero);
        Vector3 At(Vector2 q) => xf(new Vector3(q.X, q.Y, z));
        var up = xf(new Vector3(0, 0, zOut)) - origin;
        Vector2 Uv(Vector2 q) => turn ? new Vector2(q.Y, q.X) : q;
        foreach (var (a, b, c) in Triangulate(p)) m.Tri(At(p[a]), At(p[b]), At(p[c]), Uv(p[a]), Uv(p[b]), Uv(p[c]), up, s, look);
        if (rim == null) return;
        var r = new Ring(p); int n = r.N; float v0 = Offset();
        int Wear(int i) => r.Len[i] < 1e-6f ? 0 : rim(p[i], p[(i + 1) % n]);
        Vector2 Inset(int v, int e, float w)
        {
            int other = e == v ? (v - 1 + n) % n : v;
            if (Wear(other) == 0) return p[v] - r.Out[e] * w;
            float k = 1f + Vector2.Dot(r.Out[e], r.Out[other]);
            return k < 0.35f ? p[v] - r.Out[e] * w : p[v] - (r.Out[e] + r.Out[other]) * (w / k);
        }
        for (int i = 0; i < n; i++)
        {
            int cls = Wear(i); if (cls == 0 || StripLook(look ?? s.Look, cls) is not Look l) continue;
            int j = (i + 1) % n; float w = Width(cls);
            m.Strip(At(p[i]), At(p[j]), At(Inset(i, i, w)), At(Inset(j, i, w)), up, 1f, 1f, v0 + r.Along[i], v0 + r.Along[i + 1], s.Group, l);
        }
    }

    /// <summary>
    /// A turned part along z: a profile of (z, radius) swept about (cx, cy), running along the outside of the
    /// part. rings wears the circle at a profile point, on the face before it and / or the face after it.
    /// </summary>
    public static void Turned(PMesh m, float cx, float cy, (float z, float r)[] prof, int sides, Func<Vector3, Vector3> xf, Skin s,
                              bool cap0 = true, bool cap1 = true, float phase = 0.5f, (int at, bool before, bool after, int cls)[] rings = null)
    {
        var origin = xf(Vector3.Zero);
        Vector3 Dir(Vector3 d) => xf(d) - origin;
        float sign = prof[^1].z >= prof[0].z ? 1f : -1f;
        float Ang(int i) => (i + phase) * MathF.Tau / sides;
        Vector3 Pt(int k, float a) => new(cx + MathF.Cos(a) * prof[k].r, cy + MathF.Sin(a) * prof[k].r, prof[k].z);
        var run = new float[prof.Length];
        for (int k = 1; k < prof.Length; k++) run[k] = run[k - 1] + MathF.Sqrt(MathF.Pow(prof[k].z - prof[k - 1].z, 2) + MathF.Pow(prof[k].r - prof[k - 1].r, 2));
        Vector3 Normal(int k, float a)
        {
            float dz = prof[k + 1].z - prof[k].z, dr = prof[k + 1].r - prof[k].r, l = MathF.Sqrt(dz * dz + dr * dr);
            float nr = sign * dz / l, nz = -sign * dr / l;
            return new(MathF.Cos(a) * nr, MathF.Sin(a) * nr, nz);
        }
        for (int k = 0; k + 1 < prof.Length; k++)
        {
            if (run[k + 1] - run[k] < 1e-6f) continue;
            for (int i = 0; i < sides; i++)
            {
                float a = Ang(i), b = Ang(i + 1);
                m.Quad(xf(Pt(k, a)), xf(Pt(k, b)), xf(Pt(k + 1, b)), xf(Pt(k + 1, a)),
                       new(a * prof[k].r, run[k]), new(b * prof[k].r, run[k]), new(b * prof[k + 1].r, run[k + 1]), new(a * prof[k + 1].r, run[k + 1]),
                       Dir(Normal(k, (a + b) / 2)), s);
            }
        }
        for (int i = 1; i + 1 < sides; i++)
        {
            Vector2 U(Vector3 q) => new(q.X, q.Y);
            if (cap0) { Vector3 a = Pt(0, Ang(0)), b = Pt(0, Ang(i)), c = Pt(0, Ang(i + 1)); m.Tri(xf(a), xf(b), xf(c), U(a), U(b), U(c), Dir(new(0, 0, -sign)), s); }
            if (cap1) { int e = prof.Length - 1; Vector3 a = Pt(e, Ang(0)), b = Pt(e, Ang(i)), c = Pt(e, Ang(i + 1)); m.Tri(xf(a), xf(b), xf(c), U(a), U(b), U(c), Dir(new(0, 0, sign)), s); }
        }
        if (rings == null) return;
        foreach (var (at, before, after, cls) in rings)
        {
            if (StripLook(s.Look, cls) is not Look look) continue;
            float w = Width(cls), v0 = Offset();
            foreach (int other in new[] { at - 1, at + 1 })
            {
                if (other < 0 || other >= prof.Length || (other < at ? !before : !after)) continue;
                int seg = Math.Min(at, other);
                for (int i = 0; i < sides; i++)
                {
                    float a = Ang(i), b = Ang(i + 1);
                    Vector3 p0 = Pt(at, a), p1 = Pt(at, b), d0 = Pt(other, a) - p0, d1 = Pt(other, b) - p1;
                    float l = d0.Length(); if (l < 1e-5f) continue;
                    float ws = MathF.Min(w, 0.45f * l);
                    m.Strip(xf(p0), xf(p1), xf(p0 + d0 / l * ws), xf(p1 + d1 / l * ws), Dir(Normal(seg, (a + b) / 2)), ws / w, ws / w,
                            v0 + a * prof[at].r, v0 + b * prof[at].r, s.Group, look);
                }
            }
        }
    }
}

sealed class Layout
{
    public string Name = "", Title = "";
    public (float x, float y)[] Cyl = Array.Empty<(float, float)>();
    public float Rc = 0.4f;           // recoil cylinder radius
    public float[] Radii;             // one radius per cylinder, where they differ
    public float R(int i) => Radii != null ? Radii[i] : Rc;
    public float W = 2.2f, H = 2.0f;  // breech ring, across and up
    public bool Horizontal;           // the block slides sideways (else down)
    public bool Concentric;           // one recoil sleeve around the barrel, no separate cylinders
}

/// <summary>
/// The six breech designs. Units are calibres; frame as the game's breech (front face at z = 0, breech back
/// along -z, x across, y up, bore on the z axis). Three groups: Base (static, stretches with propellant),
/// Breech (recoils along -z), Block (rides with the breech and slides across it).
/// Looks: glossy white paint on the base and the breech ring; bare steel on the block, the slot it runs in,
/// the chamber mouth and the fasteners; polished steel on the sliding tubes.
/// </summary>
static class Breech
{
    public const float DefaultWidth = 4f, DefaultHeight = 2f, DefaultBlockDepth = 3f;
    public const float RingLength = 2.6f, FrontWall = 0.9f, RearWall = 0.6f, BlockWidth = 1.5f, Flange = 0.18f;
    public const float RecoilTravel = 1.6f, LugMargin = 0.07f, Sleeve = 0.8f, EndCollar = 0.03f;
    public const float BoltRadius = 0.16f, Washer = 0.2f, BoltHeight = 0.13f, BoltInset = 0.26f;
    public const int CylSides = 24;
    public const float ChamferLength = 1.0f, ChamferSlope = 0.7f;
    public const float Corner = 0.1f, Chamber = 0.52f, Trough = 0.62f, TroughLip = 0.74f, GrooveDrop = 0.35f;

    public static readonly Layout[] All =
    {
        new() { Name = "side",     Title = "One each side",   W = 2.1f, H = 2.0f, Cyl = new[] { (-1.53f, 0f), (1.53f, 0f) } },
        new() { Name = "under",    Title = "Two underneath",  W = 2.6f, H = 2.0f, Cyl = new[] { (-0.6f, -1.52f), (0.6f, -1.52f) }, Horizontal = true },
        new() { Name = "over",     Title = "Two above",       W = 2.6f, H = 2.0f, Cyl = new[] { (-0.6f, 1.52f), (0.6f, 1.52f) } },
        new() { Name = "big_under", Title = "Large under, small over",  W = 2.4f, H = 2.0f, Cyl = new[] { (0f, -1.25f), (0f, 1.12f) }, Radii = new[] { 0.46f, 0.33f }, Horizontal = true },
        new() { Name = "quad",     Title = "Four small",    W = 2.4f, H = 2.4f, Rc = 0.283f,
                Cyl = new[] { (-0.97f, 0.97f), (0.97f, 0.97f), (-0.97f, -0.97f), (0.97f, -0.97f) }, Horizontal = true },
        new() { Name = "sleeve",   Title = "Concentric sleeve", W = 2.83f, H = 2.83f, Concentric = true, Horizontal = true },
    };

    public static (float x0, float x1, float y0, float y1) Envelope(Layout l)
    {
        float x0 = -l.W / 2, x1 = l.W / 2, y0 = -l.H / 2, y1 = l.H / 2;
        for (int i = 0; i < l.Cyl.Length; i++)
        {
            var (cx, cy) = l.Cyl[i];
            float half = l.R(i) + LugMargin;
            x0 = MathF.Min(x0, cx - half); x1 = MathF.Max(x1, cx + half);
            y0 = MathF.Min(y0, cy - half); y1 = MathF.Max(y1, cy + half);
        }
        return (x0, x1, y0, y1);
    }

    /// <summary>How far the block slides to open: until its loading groove sits about the bore.</summary>
    public static float OpenTravel(Layout l) => (l.Horizontal ? l.W : l.H) / 2 - 0.3f + GrooveDrop;

    public static PMesh Build(Layout l, float propellant = 4f, float recoil = 0f, float open = 0f, bool context = true)
    {
        var m = new PMesh();
        Skin paintBase = new(Group.Base, Look.Paint, 1), plainBase = new(Group.Base, Look.Paint, 0), steelBase = new(Group.Base, Look.Steel, 0);
        Skin paintRing = new(Group.Breech, Look.Paint, 2), steelRing = new(Group.Breech, Look.Steel, 0), chrome = new(Group.Breech, Look.Chrome, 0);
        Skin steelBlock = new(Group.Block, Look.Steel, 3), plainBlock = new(Group.Block, Look.Steel, 0);

        float depth = DefaultBlockDepth + propellant;
        float bl = depth - RingLength - Flange;                 // length of the base behind its flange
        float inner = MathF.Max(0.3f, MathF.Min(2.2f, bl - 0.25f));   // how far the breech's tubes may reach into the base
        float shown = MathF.Min(inner, RecoilTravel + 0.2f);    // the length of a tube that ever leaves its sleeve
        var home = new Vector3(0, 0, -(bl + Flange));
        var back = home + new Vector3(0, 0, -recoil * RecoilTravel);

        // Slide frame (v across the slide, u along it; the block opens toward -u) to model axes.
        Func<Vector3, Vector3> slide = l.Horizontal ? p => new Vector3(-p.Y, p.X, p.Z) : p => p;
        float hv = (l.Horizontal ? l.H : l.W) / 2, hu = (l.Horizontal ? l.W : l.H) / 2;
        float travel = OpenTravel(l);
        Func<Vector3, Vector3> still = p => p + home;
        Func<Vector3, Vector3> breech = p => p + back;
        Func<Vector3, Vector3> ring = p => slide(p) + back;
        Func<Vector3, Vector3> block = p => slide(p + new Vector3(0, -open * travel, 0)) + back;

        float zF = -FrontWall, zR = -(RingLength - RearWall), half = BlockWidth / 2;
        const int cs = 1;   // one flat bevel per corner: hard edges, no rounding

        // ---- Breech ring, front wall: the outline with the chamber mouth through it, in two halves. Its rear
        // face is the front of the block's slot: bare steel, its grain along the slide, as on every flat face
        // inside the breech. The chamber mouth is bare too.
        var right = Geo.HalfWithHole(hv, hu, Corner, cs, Chamber, 12);
        Func<Vector2, Vector2, bool> seam = (a, b) => MathF.Abs(a.X) < 1e-5f && MathF.Abs(b.X) < 1e-5f;
        bool Mouth(Vector2 a) => a.Length() < Chamber + 1e-3f;
        Func<Vector2, Vector2, Look?> mouthLook = (a, b) => Mouth(a) && Mouth(b) ? Look.Steel : null;
        Func<Vector2, Vector2, int> outside = (a, b) => (Mouth(a) && Mouth(b)) || seam(a, b) ? 0 : 2;
        foreach (var part in new[] { right, Geo.MirrorX(right) })
            Geo.Extrude(m, part, zF, 0f, ring, paintRing, skip: seam, lookAt: mouthLook, capLook0: Look.Steel, rim1: true, corners: true, wearAt: outside, turnCaps: true);

        // ---- Breech ring, cheeks either side of the slot (their inner faces are bare steel). The rear edge on
        // the side the block does not leave by is cut away in one flat slope.
        float zC = -RingLength + ChamferLength;
        float Top(float z) => hu - ChamferSlope * MathF.Max(0f, zC - z);
        var full = Geo.RoundRect(hv, hu, Corner, cs);
        var low = Geo.RoundRect(hv, (Top(zR) + hu) / 2, Corner, cs, 0f, (Top(zR) - hu) / 2);
        bool Slot(Vector2 a) => MathF.Abs(MathF.Abs(a.X) - half) < 1e-4f;
        Func<Vector2, Vector2, Look?> slotLook = (a, b) => Slot(a) && Slot(b) ? Look.Steel : null;
        Func<Vector2, Vector2, int> topEdge = (a, b) => a.Y > hu - 1e-3f && b.Y > hu - 1e-3f ? 2 : 0;
        foreach (bool side in new[] { true, false })
        {
            float at = side ? half : -half;
            Geo.Extrude(m, Geo.ClipX(full, at, side), zC, zF, ring, paintRing, false, false, lookAt: slotLook, corners: true);
            Geo.Loft(m, Geo.ClipX(full, at, side), zC, Geo.ClipX(low, at, side), zR, ring, paintRing, lookAt: slotLook, corners: true, ridge0: topEdge);
        }

        // ---- Breech ring, rear wall: a U-shaped loading opening (open on the side the block does not leave
        // by) with a flat bevelled lip, and a narrow bevel round the rear face. The opening is where rounds
        // go in, so its edges are the most worn.
        (float z, float a, float d)[] steps =
        {
            (zR, Trough, 0f), (-RingLength + 0.22f, Trough, 0f),
            (-RingLength + 0.08f, Trough + (TroughLip - Trough) * 0.14f / 0.22f, 0f), (-RingLength, TroughLip, 0.08f),
        };
        var sec = new List<Vector2>[steps.Length];
        for (int s = 0; s < steps.Length; s++)
            sec[s] = Geo.Notched(hv - steps[s].d, Top(steps[s].z) - steps[s].d, -(hu - steps[s].d), Corner - steps[s].d, cs, steps[s].a, 14);
        Func<Vector2, Vector2, int> Wear(float a, int outer, int notch)
        {
            bool On(Vector2 q) => MathF.Abs(q.X) <= a + 1e-4f && q.Y >= -a - 1e-4f;
            return (p, q) => On(p) && On(q) ? notch : outer;
        }
        // The inside of the opening is scraped almost bare by rounds going in (it takes no wear strips: there
        // is next to no paint left on it to wear).
        Func<Vector2, Vector2, Look?> Scrape(float a)
        {
            bool On(Vector2 q) => MathF.Abs(q.X) <= a + 1e-4f && q.Y >= -a - 1e-4f;
            return (p, q) => On(p) && On(q) ? Look.Steel : null; // plain bare steel: no islands of left-over paint
        }
        Geo.Cap(m, sec[0], steps[0].z, 1f, ring, paintRing, Look.Steel, turn: true);
        Geo.Loft(m, sec[0], steps[0].z, sec[1], steps[1].z, ring, paintRing, lookAt: Scrape(steps[0].a), corners: true, wearAt: Wear(steps[0].a, 2, 3), ridge1: Wear(steps[1].a, 0, 3));
        Geo.Loft(m, sec[1], steps[1].z, sec[2], steps[2].z, ring, paintRing, lookAt: Scrape(steps[1].a), corners: true, wearAt: Wear(steps[1].a, 2, 3), ridge0: Wear(steps[1].a, 0, 3), ridge1: Wear(steps[2].a, 2, 0));
        Geo.Loft(m, sec[2], steps[2].z, sec[3], steps[3].z, ring, paintRing, lookAt: Scrape(steps[2].a), corners: true, wearAt: Wear(steps[2].a, 2, 3), ridge0: Wear(steps[2].a, 2, 0), ridge1: Wear(steps[3].a, 2, 3));
        Geo.Cap(m, sec[3], steps[3].z, -1f, ring, paintRing, rim: Wear(steps[3].a, 2, 3));

        // ---- Block: bare steel. A curved loading groove runs across the end that passes the bore; a square
        // slot in the far end takes the crank; a round retainer sits on its rear face. Its front face
        // shows once the block is open, so it stays.
        float bh = half - 0.03f, bottom = -hu, top = hu - 0.3f, ch = 0.06f;
        var bp = new List<Vector2>
        {
            new(-bh + ch, bottom), new(-0.16f, bottom), new(-0.16f, bottom + 0.32f), new(0.16f, bottom + 0.32f), new(0.16f, bottom),
            new(bh - ch, bottom), new(bh, bottom + ch), new(bh, top),
        };
        float g0 = -MathF.Asin(GrooveDrop / Trough);
        for (int i = 0; i <= 12; i++)
        {
            float t = g0 + (-MathF.PI - 2 * g0) * i / 12;
            bp.Add(new(Trough * MathF.Cos(t), top + GrooveDrop + Trough * MathF.Sin(t)));
        }
        bp.Add(new(-bh, top)); bp.Add(new(-bh, bottom + ch));
        float zBlockRear = zR + 0.1f;
        Geo.Extrude(m, bp, zBlockRear, zF - 0.03f, block, steelBlock, rim0: true, rim1: true, corners: true, turnCaps: true);
        Geo.Turned(m, 0f, 0f, new[] { (zBlockRear, 0.27f), (zBlockRear - 0.055f, 0.27f), (zBlockRear - 0.075f, 0.24f), (zBlockRear - 0.075f, 0.1f), (zBlockRear - 0.09f, 0.1f) },
                   20, block, plainBlock, cap0: false);

        // ---- Around the bore: the base's sleeve, and the breech's tube that slides inside it. Only the
        // length of tube that ever leaves the sleeve is modelled, and its hidden end is open.
        float around;
        if (l.Concentric)
        {
            around = MathF.Min(l.W, l.H) / 2 - 0.2f;
            var prof = new List<(float, float)> { (0.95f, around) };
            if (bl > 2.4f)
            {
                float zb = 1.0f + (bl - 1.0f) * 0.5f;
                prof.Add((zb - 0.12f, around)); prof.Add((zb - 0.1f, around + 0.05f)); prof.Add((zb + 0.1f, around + 0.05f)); prof.Add((zb + 0.12f, around));
            }
            prof.Add((bl - 0.2f, around)); prof.Add((bl - 0.15f, around + EndCollar)); prof.Add((bl, around + EndCollar));
            Geo.Turned(m, 0f, 0f, prof.ToArray(), 40, still, plainBase, false, false);
            Geo.Extrude(m, Geo.RoundRect(around + 0.12f, around + 0.12f, 0.4f, cs), 0.14f, 1.0f, still, paintBase, rim0: true, rim1: true, corners: true);
            Geo.Turned(m, 0f, 0f, new[] { (0.06f, around - 0.1f), (0.14f, around - 0.1f) }, 40, still, plainBase, true, false);
            Geo.Turned(m, 0f, 0f, new[] { (-0.05f, around - 0.2f), (shown, around - 0.2f) }, 40, breech, chrome, true, false);
        }
        else
        {
            around = Sleeve;
            Geo.Turned(m, 0f, 0f, new[]
            {
                (0.12f, Sleeve + 0.04f), (0.15f, Sleeve + 0.07f), (0.38f, Sleeve + 0.07f), (0.43f, Sleeve),
                (bl - 0.2f, Sleeve), (bl - 0.15f, Sleeve + EndCollar), (bl, Sleeve + EndCollar),
            }, 32, still, paintBase, true, false, rings: new[] { (1, false, true, 1) });
            Geo.Turned(m, 0f, 0f, new[] { (-0.05f, Sleeve - 0.14f), (shown, Sleeve - 0.14f) }, 32, breech, chrome, true, false);
        }

        // ---- Base: the mounting flange at the very front, with bolts wherever there is room.
        var (ex0, ex1, ey0, ey1) = Envelope(l);
        float mx = (ex0 + ex1) / 2, my = (ey0 + ey1) / 2;
        Geo.Extrude(m, Geo.RoundRect((ex1 - ex0) / 2, (ey1 - ey0) / 2, 0.2f, cs, mx, my), bl, bl + Flange, still, paintBase, rim0: true, rim1: true, corners: true);
        foreach (var (bx, by) in new[]
                 {
                     (ex0 + BoltInset, ey0 + BoltInset), (ex1 - BoltInset, ey0 + BoltInset), (ex0 + BoltInset, ey1 - BoltInset), (ex1 - BoltInset, ey1 - BoltInset),
                     (mx, ey0 + BoltInset), (mx, ey1 - BoltInset), (ex0 + BoltInset, my), (ex1 - BoltInset, my),
                 })
        {
            bool free = MathF.Sqrt(bx * bx + by * by) > around + EndCollar + Washer + 0.02f;
            for (int i = 0; i < l.Cyl.Length; i++)
            {
                var (cx, cy) = l.Cyl[i];
                if (MathF.Sqrt((bx - cx) * (bx - cx) + (by - cy) * (by - cy)) < l.R(i) + 0.06f + Washer + 0.02f) free = false;
            }
            if (!free) continue;
            Geo.Turned(m, bx, by, new[] { (bl, Washer), (bl - 0.03f, Washer) }, 16, still, steelBase, false, true);
            float hex = BoltRadius / MathF.Cos(MathF.PI / 6);
            Geo.Turned(m, bx, by, new[] { (bl - 0.03f, hex), (bl - BoltHeight + 0.02f, hex), (bl - BoltHeight, hex * 0.86f) }, 6, still, steelBase, false, true);
        }

        // ---- Recoil cylinders: body on the base, piston tube with its lug and nut on the breech.
        float hx = l.W / 2, hy = l.H / 2;
        for (int ci = 0; ci < l.Cyl.Length; ci++)
        {
            var (cx, cy) = l.Cyl[ci];
            float rc = l.R(ci), lug = rc + LugMargin, k = rc / 0.4f;

            // Base half: a gland where the piston enters, the body with a band, a stepped cap against the
            // flange, and a web to the sleeve (its two buried faces left out).
            var body = new List<(float, float)> { (0.1f, rc + 0.03f), (0.13f, rc + 0.06f), (0.3f, rc + 0.06f), (0.34f, rc) };
            if (bl > 1.6f) { body.Add((bl - 0.62f, rc)); body.Add((bl - 0.6f, rc + 0.035f)); body.Add((bl - 0.48f, rc + 0.035f)); body.Add((bl - 0.46f, rc)); }
            body.Add((bl - 0.2f, rc)); body.Add((bl - 0.15f, rc - 0.05f)); body.Add((bl - 0.15f, rc * 0.6f)); body.Add((bl, rc * 0.6f));
            Geo.Turned(m, cx, cy, body.ToArray(), CylSides, still, paintBase, true, false, 0f, new[] { (1, false, true, 1) });
            float d = MathF.Sqrt(cx * cx + cy * cy), ang = MathF.Atan2(cy, cx);
            Func<Vector3, Vector3> radial = p => new Vector3(p.X * MathF.Cos(ang) - p.Y * MathF.Sin(ang), p.X * MathF.Sin(ang) + p.Y * MathF.Cos(ang), p.Z) + home;
            if (d - rc * 0.8f > Sleeve - 0.05f && bl > 1.6f)
                Geo.Extrude(m, new List<Vector2> { new(Sleeve - 0.05f, -0.12f * k), new(d - rc * 0.8f, -0.12f * k), new(d - rc * 0.8f, 0.12f * k), new(Sleeve - 0.05f, 0.12f * k) },
                            0.6f, bl - 0.75f, radial, plainBase, skip: (a, b) => MathF.Abs(a.X - b.X) < 1e-5f);

            // Breech half: the piston tube (open at both hidden ends), the lug that ties it to the ring (its
            // buried end left out), and a washer, nut and thread end behind the lug.
            Geo.Turned(m, cx, cy, new[] { (-0.05f, 0.29f * k), (shown, 0.29f * k) }, CylSides, breech, chrome, false, false, 0f);
            var c = new Vector2(cx, cy);
            var foot = new Vector2(Math.Clamp(cx, -(hx - 0.1f), hx - 0.1f), Math.Clamp(cy, -(hy - 0.1f), hy - 0.1f));
            bool proud = (c - foot).Length() > 0.02f;
            var lugOutline = proud ? Geo.Tongue(c, foot, lug, CylSides / 2) : Geo.Circle(c, lug, CylSides);
            Vector2 f0 = lugOutline[^2], f1 = lugOutline[^1];
            Geo.Extrude(m, lugOutline, -0.75f, -0.05f, breech, paintRing, rim0: true,
                        skip: proud ? (a, b) => a == f0 && b == f1 : null);
            if (proud)
            {
                float hex = 0.3f * k / MathF.Cos(MathF.PI / 6);
                Geo.Turned(m, cx, cy, new[] { (-0.75f, 0.37f * k), (-0.79f, 0.37f * k) }, CylSides, breech, steelRing, false, true, 0f);
                Geo.Turned(m, cx, cy, new[] { (-0.79f, hex), (-0.9f, hex), (-0.92f, hex * 0.86f) }, 6, breech, steelRing, false, true);
                Geo.Turned(m, cx, cy, new[] { (-0.92f, 0.17f * k), (-0.97f, 0.17f * k), (-0.985f, 0.14f * k) }, 16, breech, steelRing, false, true);
            }
        }

        // ---- Context only: the barrel, which is the game's own part.
        if (context) Geo.Turned(m, 0f, 0f, new[] { (0f, 0.62f), (1.6f, 0.62f) }, 24, p => p, new Skin(Group.Context, Look.Steel));
        m.Finish();
        return m;
    }
}
