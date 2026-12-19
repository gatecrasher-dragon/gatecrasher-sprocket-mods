using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Prerender.Road
{
    // Offline generator for the roadside props of the generated maps (not compiled into a mod). Writes OBJ + MTL +
    // textures for BattleOverhaul's asset folder, named <Biome><Kind>_nn so the model loader picks them up:
    //   Pole          wooden telephone pole, crossarm, braces, four porcelain insulators (wires hang at WireY)
    //   Guardrail     one 4 m W-beam section on posts at z = 0 and 2 (road on the -X side)
    //   GuardrailEnd  the sloped end: the beam runs down into the ground over 4 m, post at z = 2
    //   GuardrailPost a single post (closes a run)
    //   GuardrailBent a hit section: beam folded back, posts knocked flat (the debris)
    //   Post          German roadside delineator: white, black band, reflectors
    // Coordinates are Unity's (left-handed, y up, metres); the writer pre-mirrors x for the loader's OBJ conversion.
    // Run: dotnet run -c Release -- <out folder> roadprops <AssetSource\RoadProps folder> [preview folder]
    internal static class RoadProps
    {
        public const float WireY = 7.86f, CrossY = 7.7f;
        public static readonly float[] WireX = { -0.75f, -0.3f, 0.3f, 0.75f };

        internal sealed class Geo
        {
            public readonly List<Vector3> P = new(), N = new();
            public readonly List<Vector2> UV = new();
            public readonly List<List<int>> Tris = new();
            public readonly List<string> Mats = new();
            int cur;

            public Geo Use(string mat)
            {
                cur = Mats.IndexOf(mat);
                if (cur < 0) { Mats.Add(mat); Tris.Add(new List<int>()); cur = Mats.Count - 1; }
                return this;
            }

            public int V(Vector3 p, Vector3 n, Vector2 uv) { P.Add(p); N.Add(Vector3.Normalize(n)); UV.Add(uv); return P.Count - 1; }

            /// <summary>Appends another model (its materials by name).</summary>
            public void Absorb(Geo o)
            {
                int b = P.Count; P.AddRange(o.P); N.AddRange(o.N); UV.AddRange(o.UV);
                for (int m = 0; m < o.Mats.Count; m++) { Use(o.Mats[m]); foreach (int i in o.Tris[m]) Tris[cur].Add(i + b); }
            }

            /// <summary>Quad a-b-c-d, front face toward n (any winding in; ordered here so the front faces n).</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, Vector3? normal = null)
            {
                var n = normal ?? Vector3.Normalize(Vector3.Cross(b - a, d - a));
                int i0 = V(a, n, ua), i1 = V(b, n, ub), i2 = V(c, n, uc), i3 = V(d, n, ud);
                Tri(i0, i1, i2, n); Tri(i0, i2, i3, n);
            }

            /// <summary>A triangle whose front faces n (Unity: clockwise seen from the front).</summary>
            public void Tri(int a, int b, int c, Vector3 n)
            {
                var face = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
                // Left-handed, clockwise front: the cross product of (b-a, c-a) points away from the viewer, so it must
                // oppose n... Unity's front faces are clockwise, which in a left-handed frame gives cross(b-a, c-a) = +n.
                if (Vector3.Dot(face, n) < 0) (b, c) = (c, b);
                Tris[cur].Add(a); Tris[cur].Add(b); Tris[cur].Add(c);
            }

            /// <summary>An axis-aligned box (then turned and moved), uv in metres / tex.</summary>
            public void Box(Vector3 centre, Vector3 size, float tex, Matrix4x4? m = null)
            {
                var h = size / 2f;
                var M = m ?? Matrix4x4.Identity;
                Vector3 T(float x, float y, float z) => Vector3.Transform(centre + new Vector3(x, y, z), M);
                Vector3 Nn(Vector3 n) => Vector3.Normalize(Vector3.TransformNormal(n, M));
                // +x, -x, +y, -y, +z, -z
                Face(T(h.X, -h.Y, -h.Z), T(h.X, -h.Y, h.Z), T(h.X, h.Y, h.Z), T(h.X, h.Y, -h.Z), Nn(Vector3.UnitX), size.Z, size.Y, tex);
                Face(T(-h.X, -h.Y, h.Z), T(-h.X, -h.Y, -h.Z), T(-h.X, h.Y, -h.Z), T(-h.X, h.Y, h.Z), Nn(-Vector3.UnitX), size.Z, size.Y, tex);
                Face(T(-h.X, h.Y, -h.Z), T(h.X, h.Y, -h.Z), T(h.X, h.Y, h.Z), T(-h.X, h.Y, h.Z), Nn(Vector3.UnitY), size.X, size.Z, tex);
                Face(T(-h.X, -h.Y, h.Z), T(h.X, -h.Y, h.Z), T(h.X, -h.Y, -h.Z), T(-h.X, -h.Y, -h.Z), Nn(-Vector3.UnitY), size.X, size.Z, tex);
                Face(T(h.X, -h.Y, h.Z), T(-h.X, -h.Y, h.Z), T(-h.X, h.Y, h.Z), T(h.X, h.Y, h.Z), Nn(Vector3.UnitZ), size.X, size.Y, tex);
                Face(T(-h.X, -h.Y, -h.Z), T(h.X, -h.Y, -h.Z), T(h.X, h.Y, -h.Z), T(-h.X, h.Y, -h.Z), Nn(-Vector3.UnitZ), size.X, size.Y, tex);
            }

            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, float w, float h, float tex)
                => Quad(a, b, c, d, new Vector2(0, 0), new Vector2(w / tex, 0), new Vector2(w / tex, h / tex), new Vector2(0, h / tex), n);

            /// <summary>Tapered cylinder along y from y0 to y1 at (x, z); u round the side, v up; capped.</summary>
            public void Cyl(Vector3 basePt, float height, float r0, float r1, int seg, float tex, bool caps = true, Matrix4x4? m = null)
            {
                var M = m ?? Matrix4x4.Identity;
                float circ = MathF.PI * (r0 + r1);
                int b0 = P.Count;
                for (int k = 0; k <= seg; k++)
                {
                    float a = k * MathF.Tau / seg, c = MathF.Cos(a), s = MathF.Sin(a);
                    var nrm = Vector3.Normalize(Vector3.TransformNormal(new Vector3(c, (r0 - r1) / height, s), M));
                    V(Vector3.Transform(basePt + new Vector3(c * r0, 0, s * r0), M), nrm, new Vector2(k * circ / seg / tex, 0));
                    V(Vector3.Transform(basePt + new Vector3(c * r1, height, s * r1), M), nrm, new Vector2(k * circ / seg / tex, height / tex));
                }
                for (int k = 0; k < seg; k++)
                {
                    int i = b0 + k * 2;
                    var n = N[i];
                    Tri(i, i + 1, i + 3, Vector3.Normalize(N[i] + N[i + 2])); Tri(i, i + 3, i + 2, Vector3.Normalize(N[i] + N[i + 2]));
                }
                if (!caps) return;
                foreach (var (y, r, up) in new[] { (0f, r0, -1f), (height, r1, 1f) })
                {
                    var n = Vector3.Normalize(Vector3.TransformNormal(new Vector3(0, up, 0), M));
                    int c0 = V(Vector3.Transform(basePt + new Vector3(0, y, 0), M), n, new Vector2(0.5f, 0.5f));
                    int first = P.Count;
                    for (int k = 0; k < seg; k++)
                    {
                        float a = k * MathF.Tau / seg;
                        V(Vector3.Transform(basePt + new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r), M), n, new Vector2(0.5f + MathF.Cos(a) * r / tex, 0.5f + MathF.Sin(a) * r / tex));
                    }
                    for (int k = 0; k < seg; k++) Tri(c0, first + k, first + (k + 1) % seg, n);
                }
            }

            /// <summary>A surface of revolution about the local y axis: profile (radius, height) from bottom to top.
            /// Smooth normals round and along; u round, v along the profile, in metres / tex.</summary>
            public void Lathe(Vector3 basePt, IList<Vector2> prof, int seg, float tex, Matrix4x4? m = null, Func<float, float, Vector2> wobble = null)
            {
                var M = m ?? Matrix4x4.Identity;
                var along = new float[prof.Count];
                for (int i = 1; i < prof.Count; i++) along[i] = along[i - 1] + Vector2.Distance(prof[i], prof[i - 1]);
                int b0 = P.Count;
                for (int i = 0; i < prof.Count; i++)
                {
                    // Profile tangent for the normal (r, y) → normal (dy, -dr).
                    var d = prof[Math.Min(prof.Count - 1, i + 1)] - prof[Math.Max(0, i - 1)];
                    var pn = Vector2.Normalize(new Vector2(d.Y, -d.X));
                    float circ = MathF.Tau * Math.Max(0.01f, prof[i].X);
                    for (int k = 0; k <= seg; k++)
                    {
                        float a = k * MathF.Tau / seg, c = MathF.Cos(a), s = MathF.Sin(a);
                        var off = wobble != null ? wobble(prof[i].Y, a) : Vector2.Zero;
                        var p = basePt + new Vector3(c * prof[i].X + off.X, prof[i].Y, s * prof[i].X + off.Y);
                        var n = new Vector3(c * pn.X, pn.Y, s * pn.X);
                        V(Vector3.Transform(p, M), Vector3.TransformNormal(n, M), new Vector2(k * circ / seg / tex, along[i] / tex));
                    }
                }
                int row = seg + 1;
                for (int i = 0; i + 1 < prof.Count; i++)
                    for (int k = 0; k < seg; k++)
                    {
                        int a = b0 + i * row + k, b = a + 1, c = a + row, d = c + 1;
                        var n = Vector3.Normalize(N[a] + N[b] + N[c] + N[d]);
                        if (n.LengthSquared() < 1e-6f || float.IsNaN(n.X)) n = Vector3.Normalize(N[a] + Vector3.UnitY * 1e-3f);
                        Tri(a, c, d, n); Tri(a, d, b, n);
                    }
            }

            /// <summary>A closed 2D outline (x, z) extruded along y from y0 to y1, then transformed. Corners sharper than
            /// 35° get split normals; flat caps by ear clipping (the outline may be concave).</summary>
            public void Extrude(IList<Vector2> outline, float y0, float y1, float tex, Matrix4x4? m = null, bool caps = true)
            {
                var M = m ?? Matrix4x4.Identity;
                int n = outline.Count;
                // Winding: make it counter-clockwise seen from +y (x right, z up in the plan).
                float area = 0f;
                for (int i = 0; i < n; i++) { var a = outline[i]; var b = outline[(i + 1) % n]; area += a.X * b.Y - b.X * a.Y; }
                var o = new List<Vector2>(outline);
                if (area < 0) o.Reverse();
                float run = 0f;
                for (int i = 0; i < n; i++)
                {
                    var a = o[i]; var b = o[(i + 1) % n];
                    var e = b - a; float len = e.Length();
                    var en = Vector2.Normalize(new Vector2(e.Y, -e.X)); // outward for a counter-clockwise outline
                    Vector2 NormalAt(int idx, Vector2 edgeN)
                    {
                        var prev = o[(idx - 1 + n) % n]; var cur = o[idx]; var next = o[(idx + 1) % n];
                        var e0 = cur - prev; var e1 = next - cur;
                        var n0 = Vector2.Normalize(new Vector2(e0.Y, -e0.X)); var n1 = Vector2.Normalize(new Vector2(e1.Y, -e1.X));
                        return Vector2.Dot(n0, n1) > 0.82f ? Vector2.Normalize(n0 + n1) : edgeN;
                    }
                    var na = NormalAt(i, en); var nb = NormalAt((i + 1) % n, en);
                    Vector3 T(Vector2 p, float y) => Vector3.Transform(new Vector3(p.X, y, p.Y), M);
                    Vector3 Tn(Vector2 q) => Vector3.Normalize(Vector3.TransformNormal(new Vector3(q.X, 0, q.Y), M));
                    int i0 = V(T(a, y0), Tn(na), new Vector2(run / tex, y0 / tex)), i1 = V(T(b, y0), Tn(nb), new Vector2((run + len) / tex, y0 / tex));
                    int i2 = V(T(b, y1), Tn(nb), new Vector2((run + len) / tex, y1 / tex)), i3 = V(T(a, y1), Tn(na), new Vector2(run / tex, y1 / tex));
                    var fn = Tn(en);
                    Tri(i0, i1, i2, fn); Tri(i0, i2, i3, fn);
                    run += len;
                }
                if (!caps) return;
                var tris = EarClip(o);
                foreach (var (y, up) in new[] { (y1, 1f), (y0, -1f) })
                {
                    var nn = Vector3.Normalize(Vector3.TransformNormal(new Vector3(0, up, 0), M));
                    int s = P.Count;
                    foreach (var p in o) V(Vector3.Transform(new Vector3(p.X, y, p.Y), M), nn, new Vector2(p.X / tex, p.Y / tex));
                    for (int t = 0; t < tris.Count; t += 3) Tri(s + tris[t], s + tris[t + 1], s + tris[t + 2], nn);
                }
            }

            static List<int> EarClip(List<Vector2> poly)
            {
                var idx = new List<int>(); for (int i = 0; i < poly.Count; i++) idx.Add(i);
                var res = new List<int>();
                int guard = 0;
                while (idx.Count > 3 && guard++ < 10000)
                {
                    bool cut = false;
                    for (int i = 0; i < idx.Count; i++)
                    {
                        int ia = idx[(i - 1 + idx.Count) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                        Vector2 a = poly[ia], b = poly[ib], c = poly[ic];
                        if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) <= 1e-9f) continue; // reflex
                        bool inside = false;
                        foreach (int j in idx)
                        {
                            if (j == ia || j == ib || j == ic) continue;
                            if (InTri(poly[j], a, b, c)) { inside = true; break; }
                        }
                        if (inside) continue;
                        res.Add(ia); res.Add(ib); res.Add(ic);
                        idx.RemoveAt(i); cut = true; break;
                    }
                    if (!cut) break;
                }
                if (idx.Count == 3) { res.Add(idx[0]); res.Add(idx[1]); res.Add(idx[2]); }
                return res;
            }

            static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
            {
                float d1 = (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
                float d2 = (p.X - c.X) * (b.Y - c.Y) - (b.X - c.X) * (p.Y - c.Y);
                float d3 = (p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y);
                bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
                return !(neg && pos);
            }

            /// <summary>A rounded rectangle outline (x, z), corner radius r, steps per corner.</summary>
            public static List<Vector2> RoundRect(float w, float d, float r, int steps = 4, float taper = 0f)
            {
                var l = new List<Vector2>();
                var cs = new[] { new Vector2(w / 2 - r, d / 2 - r), new Vector2(-w / 2 + r, d / 2 - r), new Vector2(-w / 2 + r, -d / 2 + r), new Vector2(w / 2 - r, -d / 2 + r) };
                for (int c = 0; c < 4; c++)
                    for (int k = 0; k <= steps; k++)
                    {
                        float a = (c * 90f + k * 90f / steps) * MathF.PI / 180f;
                        var p = cs[c] + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
                        if (taper != 0f) p.X *= 1f + taper * p.Y / d; // narrower toward -z
                        l.Add(p);
                    }
                return l;
            }

            /// <summary>A hex bolt head with washer, its axis along dir, sitting on the surface at p.</summary>
            public void Bolt(Vector3 p, Vector3 dir, float size)
            {
                var up = Vector3.Normalize(dir);
                var side = Math.Abs(up.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(up, Vector3.UnitY)) : Vector3.UnitX;
                var fwd = Vector3.Cross(side, up);
                var M = new Matrix4x4(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, fwd.X, fwd.Y, fwd.Z, 0, p.X, p.Y, p.Z, 1);
                Lathe(Vector3.Zero, new[] { new Vector2(size * 1.25f, 0f), new Vector2(size * 1.25f, size * 0.18f), new Vector2(size * 0.95f, size * 0.2f) }, 14, 0.2f, M);
                var hex = new List<Vector2>(); for (int k = 0; k < 6; k++) { float a = k * MathF.PI / 3f; hex.Add(new Vector2(MathF.Cos(a), MathF.Sin(a)) * size * 0.8f); }
                Extrude(hex, size * 0.2f, size * 0.75f, 0.2f, M);
                Lathe(Vector3.Zero, new[] { new Vector2(size * 0.42f, size * 0.75f), new Vector2(size * 0.42f, size * 1.25f), new Vector2(size * 0.3f, size * 1.35f), new Vector2(0.0001f, size * 1.36f) }, 10, 0.2f, M);
            }

            public (Vector3 min, Vector3 max) Bounds()
            {
                var a = new Vector3(float.MaxValue); var b = new Vector3(float.MinValue);
                foreach (var p in P) { a = Vector3.Min(a, p); b = Vector3.Max(b, p); }
                return (a, b);
            }

            /// <summary>OBJ in the loader's convention: x mirrored and winding reversed here, undone on load.</summary>
            public void WriteObj(string path, string mtlFile)
            {
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.AppendLine("# BattleOverhaul road prop, generated by Prerender roadprops (CC0 textures from ambientCG)");
                sb.AppendLine("mtllib " + mtlFile);
                foreach (var p in P) sb.AppendLine(string.Format(inv, "v {0:0.#####} {1:0.#####} {2:0.#####}", -p.X, p.Y, p.Z));
                foreach (var t in UV) sb.AppendLine(string.Format(inv, "vt {0:0.#####} {1:0.#####}", t.X, t.Y));
                foreach (var n in N) sb.AppendLine(string.Format(inv, "vn {0:0.####} {1:0.####} {2:0.####}", -n.X, n.Y, n.Z));
                for (int m = 0; m < Mats.Count; m++)
                {
                    if (Tris[m].Count == 0) continue;
                    sb.AppendLine("usemtl " + Mats[m]);
                    var t = Tris[m];
                    for (int i = 0; i < t.Count; i += 3)
                    {
                        int a = t[i] + 1, b = t[i + 2] + 1, c = t[i + 1] + 1; // reversed
                        sb.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
                    }
                }
                File.WriteAllText(path, sb.ToString());
            }

            public Lit.LitMesh ToLit(Dictionary<string, int> matIndex)
            {
                var lm = new Lit.LitMesh();
                for (int m = 0; m < Mats.Count; m++)
                    foreach (int i in Tris[m]) { lm.P.Add(P[i]); lm.N.Add(N[i]); lm.UV.Add(UV[i]); }
                for (int m = 0; m < Mats.Count; m++)
                    for (int i = 0; i < Tris[m].Count / 3; i++) lm.Material.Add(matIndex[Mats[m]]);
                return lm;
            }
        }

        // ------------------------------------------------------------------ models

        internal const float WoodTex = 1.2f, SteelTex = 1.0f;

        internal static Geo Pole()
        {
            var g = new Geo();
            g.Use("wood");
            // A real trunk: tapering, slightly oval and bowed, the top chamfered under a steel cap.
            var prof = new List<Vector2>();
            for (int i = 0; i <= 24; i++) { float y = -0.6f + 8.85f * i / 24f; float t = (y + 0.6f) / 9f; prof.Add(new Vector2(0.148f - 0.04f * t, y)); }
            prof.Add(new Vector2(0.09f, 8.3f)); prof.Add(new Vector2(0.0001f, 8.32f));
            g.Lathe(Vector3.Zero, prof, 28, WoodTex, null, (y, a) =>
            {
                float t = (y + 0.6f) / 9f;
                float bow = 0.05f * MathF.Sin(t * MathF.PI);                          // gentle bow along the pole
                float oval = 0.006f * MathF.Cos(2 * a) + 0.003f * MathF.Sin(3 * a + y * 1.7f); // out of round, a little uneven
                return new Vector2(bow + MathF.Cos(a) * oval, 0.02f * MathF.Sin(t * 2.3f) + MathF.Sin(a) * oval);
            });
            // Crossarm: chamfered timber, across the line (x).
            var arm = Geo.RoundRect(0.1f, 0.12f, 0.012f, 2);
            g.Extrude(arm, -0.875f, 0.875f, WoodTex, Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateTranslation(0, CrossY, 0.05f));
            g.Use("steel");
            // Pole cap.
            g.Lathe(new Vector3(0.05f, 0, 0.02f), new[] { new Vector2(0.115f, 8.2f), new Vector2(0.118f, 8.22f), new Vector2(0.12f, 8.33f), new Vector2(0.06f, 8.37f), new Vector2(0.0001f, 8.38f) }, 24, SteelTex);
            // Through-bolt and washers holding the arm, front and back.
            g.Bolt(new Vector3(0.05f, CrossY, 0.05f - 0.06f - 0.001f), -Vector3.UnitZ, 0.018f);
            g.Bolt(new Vector3(0.05f, CrossY, 0.05f + 0.148f), Vector3.UnitZ, 0.018f);
            // Flat braces from the pole to the arm, bolted at both ends.
            foreach (float sx in new[] { -1f, 1f })
            {
                var a = new Vector3(0.05f + 0.15f * sx, CrossY - 0.55f, -0.0f); var b = new Vector3(0.05f + 0.55f * sx, CrossY - 0.05f, -0.0f);
                var mid = (a + b) / 2; var d = b - a;
                var rot = Matrix4x4.CreateRotationZ(MathF.Atan2(d.Y, d.X));
                g.Box(Vector3.Zero, new Vector3(d.Length(), 0.04f, 0.007f), SteelTex, rot * Matrix4x4.CreateTranslation(mid - new Vector3(0, 0, 0.012f)));
                g.Bolt(b - new Vector3(0, 0, 0.016f), -Vector3.UnitZ, 0.011f);
                g.Bolt(a - new Vector3(0, 0, 0.016f), -Vector3.UnitZ, 0.011f);
            }
            // Insulators: threaded steel pin, turned porcelain with two skirts and a wire groove.
            foreach (float x in WireX)
            {
                var at = new Vector3(x + 0.05f, CrossY + 0.05f, 0.05f);
                g.Use("steel");
                g.Lathe(at, new[] { new Vector2(0.022f, 0f), new Vector2(0.022f, 0.012f), new Vector2(0.011f, 0.016f), new Vector2(0.011f, 0.075f), new Vector2(0.0001f, 0.08f) }, 12, SteelTex);
                g.Use("porcelain");
                g.Lathe(at, new[]
                {
                    new Vector2(0.012f, 0.03f), new Vector2(0.052f, 0.032f), new Vector2(0.056f, 0.04f), new Vector2(0.044f, 0.06f),
                    new Vector2(0.036f, 0.066f), new Vector2(0.045f, 0.072f), new Vector2(0.047f, 0.08f), new Vector2(0.034f, 0.094f),
                    new Vector2(0.03f, 0.1f), new Vector2(0.024f, 0.106f), new Vector2(0.024f, 0.118f), new Vector2(0.033f, 0.124f),
                    new Vector2(0.034f, 0.134f), new Vector2(0.026f, 0.146f), new Vector2(0.012f, 0.152f), new Vector2(0.0001f, 0.153f),
                }, 24, 0.3f);
            }
            return g;
        }

        /// <summary>The W-beam: rolled profile in x (toward the road is -x) and y, swept along z. dy, dx and twist
        /// deform it along z (end pieces, the bent wreck). Splice bolts at the joint end (z = z1) if asked.</summary>
        static void Beam(Geo g, float z0, float z1, int steps, Func<float, float> dy, Func<float, float> dx, Func<float, float> twist, bool bolts = true)
        {
            const float Hh = 0.155f, Depth = 0.042f, Th = 0.0035f, CentreY = 0.6f;
            var prof = new List<Vector2>();
            // Rolled lip at the top, the two ridges and the valley, rolled lip at the bottom.
            for (int k = 0; k <= 6; k++) { float a = MathF.PI * 0.5f + k * MathF.PI * 0.5f / 6f; prof.Add(new Vector2(0.012f + 0.012f * MathF.Cos(a), Hh - 0.012f + 0.012f * MathF.Sin(a))); }
            for (int i = 1; i <= 36; i++)
            {
                float y = Hh - 0.012f - i * (2 * (Hh - 0.012f)) / 36f;
                float t = (y + Hh - 0.012f) / (2 * (Hh - 0.012f));
                prof.Add(new Vector2(-Depth * (0.5f - 0.5f * MathF.Cos(t * 2 * MathF.Tau)), y));
            }
            for (int k = 1; k <= 6; k++) { float a = MathF.PI + k * MathF.PI * 0.5f / 6f; prof.Add(new Vector2(0.012f + 0.012f * MathF.Cos(a), -Hh + 0.012f + 0.012f * MathF.Sin(a))); }
            var arc = new float[prof.Count];
            for (int i = 1; i < prof.Count; i++) arc[i] = arc[i - 1] + Vector2.Distance(prof[i], prof[i - 1]);
            Vector3 At(Vector2 p, float z, float off)
            {
                float tw = twist(z), c = MathF.Cos(tw), s = MathF.Sin(tw);
                float px = p.X + off, py = p.Y;
                return new Vector3(px * c - py * s + dx(z), CentreY + px * s + py * c + dy(z), z);
            }
            g.Use("galv");
            foreach (float side in new[] { 0f, Th })
            {
                var faceDir = side == 0f ? -1f : 1f;
                for (int k = 0; k < steps; k++)
                {
                    float za = z0 + (z1 - z0) * k / steps, zb = z0 + (z1 - z0) * (k + 1) / steps;
                    for (int i = 0; i + 1 < prof.Count; i++)
                    {
                        Vector3 a = At(prof[i], za, side), b = At(prof[i + 1], za, side), c = At(prof[i + 1], zb, side), d = At(prof[i], zb, side);
                        var pn = prof[i + 1] - prof[i];
                        var n2 = Vector2.Normalize(new Vector2(-pn.Y, pn.X)) * faceDir * -1f;
                        var n = Vector3.Normalize(new Vector3(n2.X, n2.Y, 0));
                        g.Quad(a, b, c, d, new Vector2(arc[i] / SteelTex, za / SteelTex), new Vector2(arc[i + 1] / SteelTex, za / SteelTex),
                            new Vector2(arc[i + 1] / SteelTex, zb / SteelTex), new Vector2(arc[i] / SteelTex, zb / SteelTex), n);
                    }
                }
            }
            if (!bolts) return;
            // Splice: eight round-headed bolts in the valley and ridges near the joint, and the post bolt.
            foreach (float z in new[] { z1 - 0.16f, z1 - 0.06f })
                foreach (float y in new[] { -0.07f, -0.025f, 0.025f, 0.07f })
                {
                    float t = (y + Hh - 0.012f) / (2 * (Hh - 0.012f));
                    float x = -Depth * (0.5f - 0.5f * MathF.Cos(t * 2 * MathF.Tau));
                    g.Use("steel");
                    g.Lathe(new Vector3(x + dx(z), CentreY + y + dy(z), z), new[] { new Vector2(0.011f, 0f), new Vector2(0.011f, 0.002f), new Vector2(0.008f, 0.005f), new Vector2(0.0001f, 0.0065f) }, 10, 0.2f,
                        Matrix4x4.CreateTranslation(-new Vector3(x + dx(z), CentreY + y + dy(z), z)) * Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(new Vector3(x + dx(z), CentreY + y + dy(z), z)));
                }
        }

        /// <summary>Sigma-section steel post (open C with returned lips, 100 x 55 mm), spacer block and bolt; at z.</summary>
        static void SteelPost(Geo g, float z, Matrix4x4? m = null)
        {
            var M = m ?? Matrix4x4.Identity;
            g.Use("galv");
            const float W = 0.1f, D = 0.055f, T = 0.004f, Lip = 0.015f;
            // Outline of the C in plan (x across the rail, z along): web on the road side, flanges back, lips inward.
            var c = new List<Vector2>
            {
                new(-D / 2, -W / 2), new(D / 2, -W / 2), new(D / 2, -W / 2 + Lip), new(D / 2 - T, -W / 2 + Lip), new(D / 2 - T, -W / 2 + T),
                new(-D / 2 + T, -W / 2 + T), new(-D / 2 + T, W / 2 - T), new(D / 2 - T, W / 2 - T), new(D / 2 - T, W / 2 - Lip),
                new(D / 2, W / 2 - Lip), new(D / 2, W / 2), new(-D / 2, W / 2),
            };
            g.Extrude(c, -0.55f, 0.75f, SteelTex, Matrix4x4.CreateTranslation(0.115f, 0, z) * M);
            // Spacer: a short C between the post and the beam's back.
            var sp = new List<Vector2> { new(-0.04f, -0.035f), new(0.04f, -0.035f), new(0.04f, -0.031f), new(-0.036f, -0.031f), new(-0.036f, 0.031f), new(0.04f, 0.031f), new(0.04f, 0.035f), new(-0.04f, 0.035f) };
            g.Extrude(sp, 0.53f, 0.67f, SteelTex, Matrix4x4.CreateTranslation(0.047f, 0, z) * M);
            g.Use("steel");
            var bp = Vector3.Transform(new Vector3(0.115f + D / 2, 0.6f, z), M);
            g.Bolt(bp, Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, M)), 0.012f);
            var bp2 = Vector3.Transform(new Vector3(-0.044f, 0.6f, z), M);
            g.Use("steel");
            g.Lathe(bp2, new[] { new Vector2(0.013f, 0f), new Vector2(0.013f, 0.002f), new Vector2(0.009f, 0.006f), new Vector2(0.0001f, 0.0075f) }, 12, 0.2f,
                Matrix4x4.CreateTranslation(-bp2) * Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(bp2));
        }

        internal static Geo Guardrail()
        {
            var g = new Geo();
            Beam(g, 0f, 4f, 4, z => 0f, z => 0f, z => 0f);
            SteelPost(g, 0f); SteelPost(g, 2f);
            return g;
        }

        internal static Geo GuardrailEnd()
        {
            var g = new Geo();
            // Runs down from full height at z = 0 to the ground at z = 4, turning slightly away from the road.
            Beam(g, 0f, 4f, 16, z => -0.58f * Smooth(z / 4f), z => 0.25f * Smooth(z / 4f) * Smooth(z / 4f), z => 0f, false);
            SteelPost(g, 2f, Matrix4x4.CreateTranslation(0.25f * 0.25f, -0.58f * 0.5f + 0.0f, 0) * Matrix4x4.CreateTranslation(0, 0, 0));
            return g;
        }

        internal static Geo GuardrailPost() { var g = new Geo(); SteelPost(g, 0f); return g; }

        internal static Geo GuardrailBent()
        {
            var g = new Geo();
            // Folded back in the middle where the tank went through, twisted and pushed down.
            Beam(g, 0f, 4f, 20, z => -0.35f * MathF.Sin(MathF.PI * z / 4f), z => 0.9f * MathF.Sin(MathF.PI * z / 4f), z => 0.5f * MathF.Sin(MathF.PI * z / 4f), false);
            foreach (float z in new[] { 0f, 2f })
            {
                var lie = Matrix4x4.CreateTranslation(-0.115f, 0.1f - 0.65f, -z) * Matrix4x4.CreateRotationZ(-1.25f) * Matrix4x4.CreateTranslation(0.115f + 0.6f, 0.05f, z);
                SteelPost(g, z, lie);
            }
            return g;
        }

        internal static Geo Delineator()
        {
            var g = new Geo();
            // The German Leitpfosten: about 1 m above ground, a rounded trapezoid (narrower toward the back), the top
            // sloping down toward the road, black band with reflectors facing along the road (z).
            const float Band0 = 0.75f, Band1 = 0.96f;
            var sec = Geo.RoundRect(0.10f, 0.12f, 0.012f, 4, -0.35f);
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 2); // trapezoid's long axis across the road
            g.Use("white"); g.Extrude(sec, -0.3f, Band0, 0.5f, turn, false);
            g.Use("black"); g.Extrude(sec, Band0, Band1, 0.5f, turn, false);
            // Sloped top: the outline lifted toward the back (+x).
            g.Use("white");
            {
                int s0 = g.P.Count;
                var top = new List<Vector3>();
                foreach (var p in sec) { var q = Vector3.Transform(new Vector3(p.X, 0, p.Y), turn); top.Add(new Vector3(q.X, Band1 + 0.04f + 0.25f * q.X, q.Z)); }
                var bot = new List<Vector3>();
                foreach (var p in sec) { var q = Vector3.Transform(new Vector3(p.X, 0, p.Y), turn); bot.Add(new Vector3(q.X, Band1, q.Z)); }
                for (int i = 0; i < sec.Count; i++)
                {
                    int j = (i + 1) % sec.Count;
                    var e = bot[j] - bot[i]; var nrm = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, e));
                    if (Vector3.Dot(nrm, bot[i] - new Vector3(0, Band1, 0)) < 0) nrm = -nrm;
                    g.Quad(bot[i], bot[j], top[j], top[i], new Vector2(0, 0), new Vector2(0.1f, 0), new Vector2(0.1f, 0.1f), new Vector2(0, 0.1f), nrm);
                }
                var capN = Vector3.Normalize(new Vector3(-0.25f, 1f, 0f));
                int c0 = g.V(new Vector3(0, Band1 + 0.04f, 0), capN, new Vector2(0.5f, 0.5f));
                int f0 = g.P.Count;
                foreach (var t in top) g.V(t, capN, new Vector2(0.5f + t.X, 0.5f + t.Z));
                for (int i = 0; i < top.Count; i++) g.Tri(c0, f0 + i, f0 + (i + 1) % top.Count, capN);
            }
            // Reflectors: a long one in a raised frame facing -z, two small ones facing +z.
            foreach (var (zf, y, h, w) in new[] { (-1f, (Band0 + Band1) / 2f, 0.165f, 0.042f), (1f, Band0 + 0.065f, 0.036f, 0.036f), (1f, Band1 - 0.065f, 0.036f, 0.036f) })
            {
                float face = zf * (0.05f + 0.001f);
                g.Use("black");
                g.Extrude(Geo.RoundRect(w + 0.01f, h + 0.01f, 0.004f, 2), 0f, 0.004f, 0.2f, Matrix4x4.CreateRotationX(-MathF.PI / 2 * zf) * Matrix4x4.CreateTranslation(0, y, face));
                g.Use("reflector");
                g.Extrude(Geo.RoundRect(w, h, 0.003f, 2), 0f, 0.006f, 0.2f, Matrix4x4.CreateRotationX(-MathF.PI / 2 * zf) * Matrix4x4.CreateTranslation(0, y, face));
            }
            return g;
        }

        static float Smooth(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3 - 2 * t); }

        // ------------------------------------------------------------------ textures and materials

        internal sealed class MatDef { public string Name, Map, Src; public int Size = 1024; public float? Metal; public float SmoothGain = 1f; }

        // Every material a full ambientCG set: colour, normal, and the HDRP mask (metal, occlusion, smoothness).
        static readonly MatDef[] Defs =
        {
            new MatDef { Name = "wood", Map = "PoleWood", Src = "Wood075" },
            new MatDef { Name = "galv", Map = "GuardrailSteel", Src = "Metal037" },
            new MatDef { Name = "steel", Map = "GuardrailSteel", Src = "Metal037" },
            new MatDef { Name = "porcelain", Map = "Porcelain", Src = "Plastic013B", Size = 512, Metal = 0f, SmoothGain = 1.25f },
            new MatDef { Name = "white", Map = "PostWhite", Src = "Plastic013A", Size = 512, Metal = 0f },
            new MatDef { Name = "black", Map = "PostBlack", Src = "Plastic012A", Size = 512, Metal = 0f },
            new MatDef { Name = "reflector", Map = "Reflector", Src = "Plastic010", Size = 256, Metal = 0.5f, SmoothGain = 1.3f },
        };

        internal static Bitmap Scaled(string path, int size)
        {
            using var src = new Bitmap(path);
            var b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(b);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, size, size);
            return b;
        }

        internal static byte[] Bytes(Bitmap b)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buf = new byte[d.Stride * b.Height]; Marshal.Copy(d.Scan0, buf, 0, buf.Length); b.UnlockBits(d); return buf;
        }

        internal static void SaveBytes(byte[] buf, int size, string path)
        {
            using var b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            var d = b.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(buf, 0, d.Scan0, buf.Length); b.UnlockBits(d); b.Save(path, ImageFormat.Png);
        }

        /// <summary>Colour, normal and HDRP mask (R metal, G occlusion, B detail, A smoothness) from an ambientCG set.</summary>
        internal static void TextureSet(string srcDir, string id, string outDir, string name, int size, float? metalValue = null, float smoothGain = 1f)
        {
            string P(string map) => Path.Combine(srcDir, id, $"{id}_2K-PNG_{map}.png");
            using (var c = Scaled(P("Color"), size)) c.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
            using (var n = Scaled(P("NormalGL"), size)) n.Save(Path.Combine(outDir, name + "_n.png"), ImageFormat.Png);
            var rough = Bytes(Scaled(P("Roughness"), size));
            var metal = File.Exists(P("Metalness")) ? Bytes(Scaled(P("Metalness"), size)) : null;
            var ao = File.Exists(P("AmbientOcclusion")) ? Bytes(Scaled(P("AmbientOcclusion"), size)) : null;
            var m = new byte[rough.Length];
            for (int i = 0; i < m.Length; i += 4)
            {
                m[i + 2] = metalValue.HasValue ? (byte)(metalValue.Value * 255) : metal != null ? metal[i + 2] : (byte)0;        // R
                m[i + 1] = ao != null ? ao[i + 2] : (byte)255;            // G
                m[i] = 0;                                                 // B
                m[i + 3] = (byte)Math.Clamp((int)((255 - rough[i + 2]) * smoothGain), 0, 255);  // A
            }
            SaveBytes(m, size, Path.Combine(outDir, name + "_m.png"));
        }

        static void WriteMtl(string path, IEnumerable<string> used)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            foreach (var d in Defs)
            {
                bool any = false; foreach (var u in used) if (u == d.Name) any = true;
                if (!any) continue;
                sb.AppendLine("newmtl " + d.Name);
                sb.AppendLine("Kd 1 1 1");
                sb.AppendLine("map_Kd " + d.Map + ".png"); sb.AppendLine("map_Bump " + d.Map + "_n.png"); sb.AppendLine("map_Mask " + d.Map + "_m.png");
                sb.AppendLine();
            }
            File.WriteAllText(path, sb.ToString());
        }

        public static void Run(string outDir, string src, string preview)
        {
            Directory.CreateDirectory(outDir);
            var doneMaps = new HashSet<string>();
            foreach (var d in Defs) if (doneMaps.Add(d.Map)) TextureSet(src, d.Src, outDir, d.Map, d.Size, d.Metal, d.SmoothGain);
            var models = new (string file, Geo g)[]
            {
                ("MeadowPole_01", Pole()), ("MeadowGuardrail_01", Guardrail()), ("MeadowGuardrailEnd_01", GuardrailEnd()),
                ("MeadowGuardrailPost_01", GuardrailPost()), ("MeadowGuardrailBent_01", GuardrailBent()), ("MeadowPost_01", Delineator()),
            };
            foreach (var (file, g) in models)
            {
                g.WriteObj(Path.Combine(outDir, file + ".obj"), file + ".mtl");
                WriteMtl(Path.Combine(outDir, file + ".mtl"), g.Mats);
                var (mn, mx) = g.Bounds();
                Console.WriteLine($"{file}: {g.P.Count} verts, {g.Tris.ConvertAll(t => t.Count / 3).Sum()} tris, bounds {mn} .. {mx}");
            }
            File.WriteAllText(Path.Combine(outDir, "RoadProps.txt"),
                "Generated by Prerender roadprops. Textures: ambientCG Wood075 (PoleWood), Metal037 (GuardrailSteel), CC0 1.0.\r\n" +
                FormattableString.Invariant($"Pole wires at y {WireY}, x {string.Join(" ", WireX)}\r\n"));
            if (preview != null) Preview(models, outDir, preview);
        }

        static int Sum(this List<int> l) { int s = 0; foreach (var v in l) s += v; return s; }

        // ------------------------------------------------------------------ preview

        internal static Lit.LitMaterial LoadLit(string outDir, MatDef d)
        {
            const int S = 256;
            var col = Bytes(Scaled(Path.Combine(outDir, d.Map + ".png"), S));
            var nor = Bytes(Scaled(Path.Combine(outDir, d.Map + "_n.png"), S));
            var msk = Bytes(Scaled(Path.Combine(outDir, d.Map + "_m.png"), S));
            var m = new Lit.LitMaterial { Name = d.Name, W = S, H = S, Colour = new Vector4[S * S], Surface = new Vector4[S * S], Occlusion = new float[S * S] };
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int i = ((S - 1 - y) * S + x) * 4, o = y * S + x; // image rows run down, v runs up
                    m.Colour[o] = new Vector4(Lit.LitRenderer.Linear(col[i + 2] / 255f), Lit.LitRenderer.Linear(col[i + 1] / 255f), Lit.LitRenderer.Linear(col[i] / 255f), 1f);
                    m.Surface[o] = new Vector4(nor[i + 2] / 127.5f - 1f, nor[i + 1] / 127.5f - 1f, msk[i + 2] / 255f, msk[i + 3] / 255f);
                    m.Occlusion[o] = msk[i + 1] / 255f;
                }
            return m;
        }

        static void Preview((string file, Geo g)[] models, string outDir, string preview)
        {
            Directory.CreateDirectory(preview);
            var mats = new List<Lit.LitMaterial>(); var index = new Dictionary<string, int>();
            foreach (var d in Defs) { index[d.Name] = mats.Count; mats.Add(LoadLit(outDir, d)); }
            var cells = new List<(string, string, Image)>();
            V top = V.Hex("8fa3b5"), bottom = V.Hex("4b5560");
            foreach (var (file, g) in models)
            {
                var lm = g.ToLit(index);
                var (mn, mx) = g.Bounds();
                var size = mx - mn;
                cells.Add((file, $"{size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.8f, 0.45f, -0.6f)), 520, 520, top, bottom)));
                if (file.Contains("Pole")) cells.Add((file + " top", "crossarm, braces, insulators", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.6f, 0.35f, -0.8f), 5.5f, new Vector3(0, CrossY, 0)), 520, 520, top, bottom)));
                if (file == "MeadowPost_01") { cells.Add((file + " back", "reflectors", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(0.5f, 0.3f, 0.9f), 1f), 520, 520, top, bottom))); cells.Add((file + " top", "close", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.7f, 0.5f, -0.6f), 3.5f, new Vector3(0, 0.88f, 0)), 520, 520, top, bottom))); }
                if (file == "MeadowGuardrail_01") { cells.Add((file + " joint", "splice bolts, road side", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(-0.8f, 0.25f, 0.5f), 5f, new Vector3(0, 0.6f, 3.85f)), 520, 520, top, bottom))); cells.Add((file + " post", "sigma post, spacer, back", Lit.LitRenderer.Render(lm, mats, new Lit.LitView(new Vector3(0.8f, 0.35f, -0.5f), 5f, new Vector3(0.08f, 0.5f, 2f)), 520, 520, top, bottom))); }
            }
            Lit.LitRenderer.Sheet(Path.Combine(preview, "roadprops.png"), "Road props (generated, ambientCG CC0 textures)", cells, 4);
        }
    }
}
