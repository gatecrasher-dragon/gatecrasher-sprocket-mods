using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace Prerender.Lit
{
    // A small lit preview renderer for any model: perspective view, smooth normals, normal maps, metallic /
    // smoothness shading (the game's HDRP Lit inputs) under a soft studio light, with reflections. It is a
    // preview tool only and is not compiled into the mod.
    //
    // To preview a model: fill a LitMesh (triangle soup, wound anticlockwise seen from outside, with normals,
    // UVs and a material number per triangle), give one LitMaterial per number, and call LitRenderer.Render for
    // each view. LitRenderer.Sheet lays the pictures out with labels; LitRenderer.Maps shows a material's maps.

    /// <summary>The maps of one material, as the game's shader reads them.</summary>
    public sealed class LitMaterial
    {
        public string Name = "";
        public int W = 1, H = 1;
        public Vector4[] Colour;        // linear red, green, blue; alpha
        public Vector4[] Surface;       // normal x, normal y (tangent space), metallic, smoothness
        public float[] Occlusion;       // optional
        public float UScale = 1f, VScale = 1f;   // mesh uv to texture uv
        /// <summary>A strip laid over a surface: u does not repeat, and it shows only where alpha is 0.5 or more.</summary>
        public bool Overlay;
        public bool Opaque;             // an overlay drawn in full, without the alpha clip
        /// <summary>Alpha-clipped at 0.5 with the texture repeating (leaves); DoubleSided draws back faces with the normal turned to the viewer;
        /// Translucency lets light through from behind (leaves).</summary>
        public bool Cutout, DoubleSided, KeepNormals; public float Translucency;

        /// <summary>One plain value all over (colour in sRGB).</summary>
        public static LitMaterial Flat(string name, float r, float g, float b, float metallic, float smoothness) => new LitMaterial
        {
            Name = name,
            Colour = new[] { new Vector4(LitRenderer.Linear(r), LitRenderer.Linear(g), LitRenderer.Linear(b), 1f) },
            Surface = new[] { new Vector4(0f, 0f, metallic, smoothness) },
        };

        static int Mod(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

        internal void Sample(float u, float v, out Vector4 colour, out Vector4 surface, out float occlusion)
        {
            float fx = u * W - 0.5f, fy = v * H - 0.5f;
            int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int xa = Overlay ? Math.Clamp(x0, 0, W - 1) : Mod(x0, W), xb = Overlay ? Math.Clamp(x0 + 1, 0, W - 1) : Mod(x0 + 1, W);
            int ya = Mod(y0, H) * W, yb = Mod(y0 + 1, H) * W;
            float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
            colour = Colour[ya + xa] * w00 + Colour[ya + xb] * w10 + Colour[yb + xa] * w01 + Colour[yb + xb] * w11;
            surface = Surface[ya + xa] * w00 + Surface[ya + xb] * w10 + Surface[yb + xa] * w01 + Surface[yb + xb] * w11;
            occlusion = Occlusion == null ? 1f : Occlusion[ya + xa] * w00 + Occlusion[ya + xb] * w10 + Occlusion[yb + xa] * w01 + Occlusion[yb + xb] * w11;
        }

        internal float Alpha(float u, float v)
        {
            Sample(u, v, out var c, out _, out _);
            return c.W;
        }
    }

    /// <summary>Triangle k is vertices 3k, 3k + 1, 3k + 2, anticlockwise seen from outside. Material[k] indexes the material list.</summary>
    public sealed class LitMesh
    {
        public List<Vector3> P = new List<Vector3>(), N = new List<Vector3>();
        public List<Vector2> UV = new List<Vector2>();
        public List<int> Material = new List<int>();
    }

    /// <summary>Dir points from the model to the camera. Focus defaults to the middle of the model.</summary>
    public sealed class LitView
    {
        public Vector3 Dir; public float Zoom = 1f; public Vector3? Focus; public bool Ortho; // Ortho: the image spans the framed radius exactly, no perspective
        public LitView(Vector3 dir, float zoom = 1f, Vector3? focus = null) { Dir = dir; Zoom = zoom; Focus = focus; }
    }

    public static class LitRenderer
    {
        const int SS = 3;                 // samples per pixel, each way
        public static float Exposure = 0.7f;   // a preview may raise it for dark subjects, and must put it back

        /// <summary>radius: half the size the view is framed for (0 = this mesh's own), so several models can share a scale.</summary>
        public static Image Render(LitMesh mesh, IReadOnlyList<LitMaterial> materials, LitView view, int W, int H, V bgTop, V bgBottom, float radius = 0f)
        {
            int w = W * SS, h = H * SS, tris = mesh.Material.Count;
            Vector3 mn = new Vector3(float.MaxValue), mx = new Vector3(float.MinValue);
            foreach (var p in mesh.P) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
            Vector3 centre = view.Focus ?? (mn + mx) / 2;
            float r = (radius > 0f ? radius : (mx - mn).Length() / 2) / view.Zoom * 1.25f;
            Vector3 dir = Vector3.Normalize(view.Dir), eye = centre + dir * r * 2.8f;
            Vector3 up = MathF.Abs(dir.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
            var look = Matrix4x4.CreateLookAt(eye, centre, up);
            var vp = view.Ortho ? look * Matrix4x4.CreateOrthographic(2f * r / 1.25f * W / H, 2f * r / 1.25f, r * 0.05f, r * 20f) : look *
                     Matrix4x4.CreatePerspectiveFieldOfView(2f * MathF.Atan(0.6f / 2.8f) * 1.3f, (float)W / H, r * 0.05f, r * 20f);

            // Screen position and 1 / depth of every vertex.
            var sp = new Vector3[mesh.P.Count];
            for (int i = 0; i < sp.Length; i++)
            {
                var c = Vector4.Transform(new Vector4(mesh.P[i], 1f), vp);
                float vz = view.Ortho ? -Vector3.Transform(mesh.P[i], look).Z : c.W;
                sp[i] = new Vector3((c.X / c.W * 0.5f + 0.5f) * w, (1f - (c.Y / c.W * 0.5f + 0.5f)) * h, 1f / vz);
            }

            // Tangent frame of every triangle, from its UVs.
            var tan = new Vector3[tris]; var bit = new Vector3[tris];
            for (int t = 0; t < tris; t++)
            {
                var m = materials[mesh.Material[t]];
                Vector3 e1 = mesh.P[3 * t + 1] - mesh.P[3 * t], e2 = mesh.P[3 * t + 2] - mesh.P[3 * t];
                Vector2 d1 = mesh.UV[3 * t + 1] - mesh.UV[3 * t], d2 = mesh.UV[3 * t + 2] - mesh.UV[3 * t];
                d1 = new Vector2(d1.X * m.UScale, d1.Y * m.VScale); d2 = new Vector2(d2.X * m.UScale, d2.Y * m.VScale);
                float det = d1.X * d2.Y - d2.X * d1.Y;
                if (MathF.Abs(det) < 1e-12f) { tan[t] = Vector3.Normalize(e1); bit[t] = Vector3.Normalize(Vector3.Cross(Vector3.Cross(e1, e2), e1)); continue; }
                tan[t] = (e1 * d2.Y - e2 * d1.Y) / det; bit[t] = (e2 * d1.X - e1 * d2.X) / det;
            }

            // Nearest triangle at every sample (back faces culled; overlays only where they show).
            var near = new float[w * h]; var hit = new int[w * h]; var b1 = new float[w * h]; var b2 = new float[w * h];
            Array.Fill(hit, -1);
            for (int t = 0; t < tris; t++)
            {
                Vector3 p0 = mesh.P[3 * t], p1 = mesh.P[3 * t + 1], p2 = mesh.P[3 * t + 2];
                var matT = materials[mesh.Material[t]];
                if (!matT.DoubleSided && Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), eye - p0) <= 0f) continue;
                Vector3 a = sp[3 * t], b = sp[3 * t + 1], c = sp[3 * t + 2];
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (MathF.Abs(area) < 1e-7f) continue;
                var mat = materials[mesh.Material[t]];
                int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / area;
                        float w1 = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / area;
                        float w2 = 1f - w0 - w1;
                        if (w0 < -2e-5f || w1 < -2e-5f || w2 < -2e-5f) continue; // a hair of overlap: no cracks between neighbours
                        float iw = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                        int i = y * w + x;
                        if (iw <= near[i]) continue;
                        float q1 = w1 * b.Z / iw, q2 = w2 * c.Z / iw;       // perspective-correct weights
                        if (mat.Overlay || mat.Cutout)
                        {
                            Vector2 uv = mesh.UV[3 * t] * (1f - q1 - q2) + mesh.UV[3 * t + 1] * q1 + mesh.UV[3 * t + 2] * q2;
                            if (!mat.Opaque && mat.Alpha(uv.X * mat.UScale, uv.Y * mat.VScale) < 0.5f) continue;
                        }
                        near[i] = iw; hit[i] = t; b1[i] = q1; b2[i] = q2;
                    }
            }

            // How much deeper each sample lies than its surroundings: recesses are darkened a little, which
            // stands in for shadows.
            // Measured against the surface's own plane carried out to the neighbours' centre, so a flat face seen at
            // a slant, or cut off by its silhouette, does not read as a recess.
            var gx = new float[tris]; var gy = new float[tris];
            for (int t = 0; t < tris; t++)
            {
                Vector3 a = sp[3 * t], b = sp[3 * t + 1], c = sp[3 * t + 2];
                float ar = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (MathF.Abs(ar) < 1e-7f) continue;
                gx[t] = ((b.Z - a.Z) * (c.Y - a.Y) - (c.Z - a.Z) * (b.Y - a.Y)) / ar;
                gy[t] = ((c.Z - a.Z) * (b.X - a.X) - (b.Z - a.Z) * (c.X - a.X)) / ar;
            }
            var inv = new float[w * h]; var cover = new float[w * h]; var cxs = new float[w * h]; var cys = new float[w * h];
            for (int i = 0; i < inv.Length; i++) if (hit[i] >= 0) { inv[i] = near[i]; cover[i] = 1f; cxs[i] = i % w + 0.5f; cys[i] = i / w + 0.5f; }
            int reach = Math.Max(2, Math.Min(w, h) / 45);
            var around = Blur(Blur(inv, w, h, reach), w, h, reach); var weight = Blur(Blur(cover, w, h, reach), w, h, reach);
            var aroundX = Blur(Blur(cxs, w, h, reach), w, h, reach); var aroundY = Blur(Blur(cys, w, h, reach), w, h, reach);

            // The light is fixed to the camera's heading, so every view is lit alike.
            Vector3 fwd = Vector3.Normalize(new Vector3(dir.X, 0f, dir.Z) is var f && f.LengthSquared() > 1e-6f ? f : Vector3.UnitZ);
            Vector3 right = Vector3.Cross(Vector3.UnitY, fwd);
            var lit = new Vector3[w * h];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, t = hit[i];
                    if (t < 0) continue;
                    float q1 = b1[i], q2 = b2[i], q0 = 1f - q1 - q2;
                    var mat = materials[mesh.Material[t]];
                    Vector3 p = mesh.P[3 * t] * q0 + mesh.P[3 * t + 1] * q1 + mesh.P[3 * t + 2] * q2;
                    Vector3 n = Vector3.Normalize(mesh.N[3 * t] * q0 + mesh.N[3 * t + 1] * q1 + mesh.N[3 * t + 2] * q2);
                    bool backSide = false;
                    if (mat.DoubleSided && !mat.KeepNormals && Vector3.Dot(Vector3.Cross(mesh.P[3 * t + 1] - mesh.P[3 * t], mesh.P[3 * t + 2] - mesh.P[3 * t]), eye - p) < 0f) { n = -n; backSide = true; }
                    Vector2 uv = mesh.UV[3 * t] * q0 + mesh.UV[3 * t + 1] * q1 + mesh.UV[3 * t + 2] * q2;
                    mat.Sample(uv.X * mat.UScale, uv.Y * mat.VScale, out var colour, out var surface, out float ao);

                    Vector3 tg = tan[t] - n * Vector3.Dot(n, tan[t]), bt = bit[t] - n * Vector3.Dot(n, bit[t]);
                    if (tg.LengthSquared() > 1e-12f && bt.LengthSquared() > 1e-12f)
                    {
                        float nz = MathF.Sqrt(MathF.Max(0f, 1f - surface.X * surface.X - surface.Y * surface.Y));
                        n = Vector3.Normalize(Vector3.Normalize(tg) * surface.X + Vector3.Normalize(bt) * surface.Y + n * nz);
                    }
                    Vector3 v = Vector3.Normalize(eye - p);
                    float nv = Vector3.Dot(n, v);
                    if (nv < 0.03f) { n = Vector3.Normalize(n + v * (0.03f - nv)); nv = 0.03f; }

                    float metal = Math.Clamp(surface.Z, 0f, 1f), rough = 1f - Math.Clamp(surface.W, 0f, 1f);
                    var albedo = new Vector3(colour.X, colour.Y, colour.Z);
                    Vector3 f0 = Vector3.Lerp(new Vector3(0.04f), albedo, metal);
                    float deeper = 0f;
                    if (weight[i] > 1e-4f)
                    {
                        float expect = near[i] + gx[t] * (aroundX[i] / weight[i] - (x + 0.5f)) + gy[t] * (aroundY[i] / weight[i] - (y + 0.5f));
                        deeper = (expect - around[i] / weight[i]) / (near[i] * near[i]) / r;
                    }
                    float shade = (1f + Math.Clamp(deeper * 5f, -0.4f, 0f)) * ao;

                    Vector3 rd = Vector3.Reflect(-v, n);
                    Vector3 diffuse = albedo * (1f - metal) * Irradiance(ToLight(n, right, fwd)) * shade;
                    Vector3 specular = Env(ToLight(rd, right, fwd), rough) * EnvBrdf(f0, rough, nv) * (0.4f + 0.6f * shade);
                    if (mat.Translucency > 0f) diffuse += albedo * mat.Translucency * Irradiance(ToLight(-n, right, fwd)) * shade;
                    lit[i] = diffuse + specular;
                }
            });

            var img = new Image(W, H);
            for (int y = 0; y < H; y++)
            {
                V bg = bgTop * (1 - (double)y / H) + bgBottom * ((double)y / H);
                for (int x = 0; x < W; x++)
                {
                    V sum = new V(0, 0, 0);
                    for (int dy = 0; dy < SS; dy++)
                        for (int dx = 0; dx < SS; dx++)
                        {
                            int i = (y * SS + dy) * w + x * SS + dx;
                            if (hit[i] < 0) { sum += bg; continue; }
                            var c = lit[i] * Exposure;
                            sum += new V(Srgb(Tone(c.X)), Srgb(Tone(c.Y)), Srgb(Tone(c.Z)));
                        }
                    img.Px[y * W + x] = sum * (1.0 / (SS * SS));
                }
            }
            return img;
        }

        // ------------------------------------------------------------------ light

        static Vector3 ToLight(Vector3 d, Vector3 right, Vector3 fwd) => new Vector3(Vector3.Dot(d, right), d.Y, Vector3.Dot(d, fwd));

        static readonly Vector3 KeyDir = Vector3.Normalize(new Vector3(-0.50f, 0.62f, 0.60f));
        static readonly Vector3 RimDir = Vector3.Normalize(new Vector3(0.92f, 0.22f, -0.32f));
        static readonly Vector3 TopDir = Vector3.Normalize(new Vector3(0f, 1f, 0.18f));
        static readonly Vector3 FillDir = Vector3.Normalize(new Vector3(0.55f, 0.05f, 0.83f));

        /// <summary>
        /// The studio seen in direction d (x right of the camera, y up, z toward the camera), blurred for a
        /// surface of the given roughness: a pale ceiling, a dark floor, a large soft light above and to the
        /// left, a narrow one behind to the right, a long strip overhead, and a dim one beside the camera.
        /// </summary>
        static Vector3 Env(Vector3 d, float rough)
        {
            float blur = 0.03f + 0.95f * rough;
            float above = Smooth(-blur, blur, d.Y);
            Vector3 sky = Vector3.Lerp(new Vector3(0.50f, 0.52f, 0.55f), new Vector3(0.92f, 0.94f, 0.98f), Math.Clamp(d.Y, 0f, 1f));
            Vector3 c = Vector3.Lerp(new Vector3(0.17f, 0.165f, 0.16f), sky, above);
            c += new Vector3(1.00f, 0.98f, 0.94f) * (26.0f * Box(d, KeyDir, 0.40f, 0.26f, blur));
            c += new Vector3(0.90f, 0.95f, 1.00f) * (16.0f * Box(d, RimDir, 0.12f, 0.60f, blur));
            c += new Vector3(1.00f, 1.00f, 1.00f) * (14.0f * Box(d, TopDir, 0.90f, 0.10f, blur));
            c += new Vector3(1.00f, 1.00f, 1.00f) * (2.0f * Box(d, FillDir, 0.30f, 0.45f, blur));
            return c;
        }

        /// <summary>The same studio's light falling on a matt surface facing n.</summary>
        static Vector3 Irradiance(Vector3 n)
        {
            Vector3 c = Vector3.Lerp(new Vector3(0.08f, 0.078f, 0.075f), new Vector3(0.26f, 0.27f, 0.29f), n.Y * 0.5f + 0.5f);
            c += new Vector3(1.00f, 0.98f, 0.94f) * (0.74f * MathF.Max(0f, Vector3.Dot(n, KeyDir)));
            c += new Vector3(0.90f, 0.95f, 1.00f) * (0.22f * MathF.Max(0f, Vector3.Dot(n, RimDir)));
            c += new Vector3(0.12f * MathF.Max(0f, Vector3.Dot(n, FillDir)));
            return c;
        }

        /// <summary>A rectangular light about an axis (half sizes as tangents), its edge softened by blur.</summary>
        static float Box(Vector3 d, Vector3 axis, float hw, float hh, float blur)
        {
            float z = Vector3.Dot(d, axis);
            Vector3 side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, axis)), up = Vector3.Cross(axis, side);
            float e = blur * 0.9f;
            if (z <= -e) return 0f;
            float zz = MathF.Max(z, 0.05f), x = MathF.Abs(Vector3.Dot(d, side)) / zz, y = MathF.Abs(Vector3.Dot(d, up)) / zz;
            float inside = (1f - Smooth(hw - e, hw + e, x)) * (1f - Smooth(hh - e, hh + e, y)) * Smooth(-e, e, z);
            return inside * (hw * hh) / ((hw + 0.5f * e) * (hh + 0.5f * e));      // a wider blur spreads the same light thinner
        }

        /// <summary>How much of the reflected light a surface returns (the usual fitted curve).</summary>
        static Vector3 EnvBrdf(Vector3 f0, float rough, float nv)
        {
            Vector4 r = rough * new Vector4(-1f, -0.0275f, -0.572f, 0.022f) + new Vector4(1f, 0.0425f, 1.04f, -0.04f);
            float a = MathF.Min(r.X * r.X, MathF.Pow(2f, -9.28f * nv)) * r.X + r.Y;
            return f0 * (-1.04f * a + r.Z) + new Vector3(1.04f * a + r.W);
        }

        static float[] Blur(float[] src, int w, int h, int r)
        {
            var tmp = new float[w * h]; var dst = new float[w * h];
            Parallel.For(0, h, y =>
            {
                float sum = 0f; int o = y * w;
                for (int x = -r; x <= r; x++) sum += src[o + Math.Clamp(x, 0, w - 1)];
                for (int x = 0; x < w; x++)
                {
                    tmp[o + x] = sum / (2 * r + 1);
                    sum += src[o + Math.Min(w - 1, x + r + 1)] - src[o + Math.Max(0, x - r)];
                }
            });
            Parallel.For(0, w, x =>
            {
                float sum = 0f;
                for (int y = -r; y <= r; y++) sum += tmp[Math.Clamp(y, 0, h - 1) * w + x];
                for (int y = 0; y < h; y++)
                {
                    dst[y * w + x] = sum / (2 * r + 1);
                    sum += tmp[Math.Min(h - 1, y + r + 1) * w + x] - tmp[Math.Max(0, y - r) * w + x];
                }
            });
            return dst;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / MathF.Max(1e-6f, b - a), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        static float Tone(float x) => Math.Clamp(x * (2.51f * x + 0.03f) / (x * (2.43f * x + 0.59f) + 0.14f), 0f, 1f);
        public static float Linear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
        public static float Srgb(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f;

        // ------------------------------------------------------------------ sheets

        /// <summary>
        /// A material's maps side by side: base colour, normal, and mask (metallic red, occlusion green,
        /// smoothness blue). An overlay strip is turned on its side (edge at the top) and its unworn part,
        /// which the game does not draw, is shown dark.
        /// </summary>
        public static Image Maps(LitMaterial m, int tile)
        {
            bool turn = m.Overlay;
            int tw = turn ? tile * 3 + 16 : tile, th = turn ? Math.Max(24, tile / 5) : tile, gap = 8;
            var img = new Image(turn ? tw : tile * 3 + gap * 2, turn ? th * 3 + gap * 2 : tile);
            img.Fill(new V(0.106, 0.110, 0.118), new V(0.106, 0.110, 0.118));
            for (int k = 0; k < 3; k++)
                for (int y = 0; y < th; y++)
                    for (int x = 0; x < tw; x++)
                    {
                        float u = turn ? (y + 0.5f) / th : (x + 0.5f) / tw, v = turn ? (x + 0.5f) / tw : (y + 0.5f) / th;
                        m.Sample(u, v, out var c, out var s, out float ao);
                        V px;
                        if (k == 0) { float a = m.Overlay && c.W < 0.5f ? 0.25f : 1f; px = new V(Srgb(c.X) * a, Srgb(c.Y) * a, Srgb(c.Z) * a); }
                        else if (k == 1) px = new V(s.X * 0.5 + 0.5, s.Y * 0.5 + 0.5, MathF.Sqrt(MathF.Max(0f, 1f - s.X * s.X - s.Y * s.Y)) * 0.5 + 0.5);
                        else px = new V(s.Z, ao, s.W);
                        int ox = turn ? 0 : k * (tile + gap), oy = turn ? k * (th + gap) : 0;
                        img.Px[(oy + y) * img.W + ox + x] = px;
                    }
            return img;
        }

        /// <summary>Lays pictures out in rows of cols, each with a name and a note above it, under a title.</summary>
        public static void Sheet(string path, string title, IList<(string Name, string Note, Image Image)> cells, int cols)
        {
            const int label = 56, top = 70, pad = 8;
            V back = V.Hex("1b1c1e"), text = V.Hex("e8e8e8"), sub = V.Hex("a8adb2");
            int rows = (cells.Count + cols - 1) / cols, cw = 0;
            var rh = new int[rows];
            for (int i = 0; i < cells.Count; i++) { cw = Math.Max(cw, cells[i].Image.W + 2 * pad); rh[i / cols] = Math.Max(rh[i / cols], cells[i].Image.H + label + pad); }
            int total = top;
            foreach (int v in rh) total += v;
            var sheet = new Image(cols * cw, total);
            sheet.Fill(back, back);
            Font.Draw(sheet, title, 24, 20, 4, text);
            int cy = top;
            for (int i = 0; i < cells.Count; i++)
            {
                if (i > 0 && i % cols == 0) cy += rh[i / cols - 1];
                int cx = (i % cols) * cw;
                Font.Draw(sheet, cells[i].Name, cx + 12, cy + 6, 3, text);
                Font.Draw(sheet, cells[i].Note, cx + 12, cy + 34, 2, sub);
                sheet.Blit(cells[i].Image, cx + pad, cy + label);
            }
            sheet.Save(path);
        }
    }
}
