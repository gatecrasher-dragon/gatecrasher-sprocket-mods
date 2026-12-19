using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using Prerender.Road;

namespace Prerender.Atlases
{
    // One texture set (colour, normal, HDRP mask) holding every material of a family of models, so a whole house, or every
    // prop, draws with a single material.
    //
    // Each material gets a square cell (power of two). A cell is the material's tile shrunk inside a border of its own
    // wrapped pixels, so filtering and the first mip levels read the right texels at the cell's edges.
    // Models are built as usual (a Geo with named materials, uv in tile repeats); Bake then cuts every triangle along the
    // tile lines (u or v whole numbers), so each piece lies inside one repeat, and moves its uv into that material's cell.
    // Materials that do not repeat (a scanned rock's own unwrap) are moved without cutting.
    internal sealed class Atlas
    {
        internal sealed class Entry
        {
            public string Name;
            public int Slot;              // cell size in pixels, border included (power of two)
            public bool Tiles = true;     // uv repeats: cut along whole numbers
            public byte[] Col, Nor, Msk;  // BGRA, Inner x Inner
            public int X, Y;              // cell corner, pixels from the image's top left
            public int Inner => Slot - 2 * Pad(Slot);
            public static int Pad(int slot) => Math.Max(2, slot / 32);
        }

        public readonly string Map;
        public readonly int Size;
        readonly List<Entry> entries = new();
        readonly Dictionary<string, Entry> byName = new();

        public Atlas(string map, int size) { Map = map; Size = size; }

        public IReadOnlyList<Entry> Entries => entries;

        // ------------------------------------------------------------------ inputs

        /// <summary>A material set in ambientCG naming (id\id_2K-PNG_Color.png, _NormalGL, _Roughness, optional _Metalness,
        /// _AmbientOcclusion). Tint multiplies the colour (sRGB, 1 = as is); Sat scales its saturation.</summary>
        public Entry AddSet(string name, string srcDir, string id, int slot, float? metal = 0f, float smoothGain = 1f, Vector3? tint = null, float sat = 1f, bool tiles = true)
        {
            var e = new Entry { Name = name, Slot = slot, Tiles = tiles };
            int s = e.Inner;
            string P(string map) => Path.Combine(srcDir, id, $"{id}_2K-PNG_{map}.png");
            e.Col = RoadProps.Bytes(RoadProps.Scaled(P("Color"), s));
            e.Nor = RoadProps.Bytes(RoadProps.Scaled(P("NormalGL"), s));
            var rough = RoadProps.Bytes(RoadProps.Scaled(P("Roughness"), s));
            var met = !metal.HasValue && File.Exists(P("Metalness")) ? RoadProps.Bytes(RoadProps.Scaled(P("Metalness"), s)) : null;
            var ao = File.Exists(P("AmbientOcclusion")) ? RoadProps.Bytes(RoadProps.Scaled(P("AmbientOcclusion"), s)) : null;
            e.Msk = new byte[rough.Length];
            for (int i = 0; i < rough.Length; i += 4)
            {
                e.Msk[i + 2] = metal.HasValue ? (byte)(metal.Value * 255) : met != null ? met[i + 2] : (byte)0;
                e.Msk[i + 1] = ao != null ? ao[i + 2] : (byte)255;
                e.Msk[i] = 0;
                e.Msk[i + 3] = (byte)Math.Clamp((int)((255 - rough[i + 2]) * smoothGain), 0, 255);
            }
            if (tint.HasValue || sat != 1f) Grade(e.Col, tint ?? Vector3.One, sat);
            return Add(e);
        }

        /// <summary>One plain colour (sRGB 0-1): paint, glass.</summary>
        public Entry AddFlat(string name, Vector3 colour, float metal, float smooth, int slot = 64)
        {
            var e = new Entry { Name = name, Slot = slot, Tiles = false };
            int n = e.Inner * e.Inner * 4;
            e.Col = new byte[n]; e.Nor = new byte[n]; e.Msk = new byte[n];
            for (int i = 0; i < n; i += 4)
            {
                e.Col[i] = (byte)(colour.Z * 255); e.Col[i + 1] = (byte)(colour.Y * 255); e.Col[i + 2] = (byte)(colour.X * 255); e.Col[i + 3] = 255;
                e.Nor[i] = 255; e.Nor[i + 1] = 128; e.Nor[i + 2] = 128; e.Nor[i + 3] = 255;
                e.Msk[i + 2] = (byte)(metal * 255); e.Msk[i + 1] = 255; e.Msk[i] = 0; e.Msk[i + 3] = (byte)(smooth * 255);
            }
            return Add(e);
        }

        /// <summary>Maps already made (BGRA, size x size each), such as a scanned model's own textures.</summary>
        public Entry AddMaps(string name, int slot, Bitmap col, Bitmap nor, Bitmap msk, bool tiles)
        {
            var e = new Entry { Name = name, Slot = slot, Tiles = tiles };
            int s = e.Inner;
            e.Col = Fit(col, s); e.Nor = Fit(nor, s); e.Msk = Fit(msk, s);
            return Add(e);
        }

        static byte[] Fit(Bitmap b, int s)
        {
            using var r = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(r)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(b, 0, 0, s, s); }
            return RoadProps.Bytes(r);
        }

        Entry Add(Entry e) { entries.Add(e); byName[e.Name] = e; return e; }

        /// <summary>Another name for a cell (a model material that shares another's texture).</summary>
        public void Alias(string name, string of) => byName[name] = byName[of];

        static void Grade(byte[] c, Vector3 tint, float sat)
        {
            for (int i = 0; i < c.Length; i += 4)
            {
                float b = c[i] / 255f, g = c[i + 1] / 255f, r = c[i + 2] / 255f;
                float l = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                r = (l + (r - l) * sat) * tint.X; g = (l + (g - l) * sat) * tint.Y; b = (l + (b - l) * sat) * tint.Z;
                c[i] = (byte)Math.Clamp(b * 255f, 0, 255); c[i + 1] = (byte)Math.Clamp(g * 255f, 0, 255); c[i + 2] = (byte)Math.Clamp(r * 255f, 0, 255);
            }
        }

        // ------------------------------------------------------------------ packing and output

        /// <summary>Places the cells (largest first, each in the smallest free square that holds it).</summary>
        public void Pack()
        {
            var free = new List<(int x, int y, int s)> { (0, 0, Size) };
            var order = new List<Entry>(entries);
            order.Sort((a, b) => b.Slot.CompareTo(a.Slot));
            foreach (var e in order)
            {
                int best = -1;
                for (int i = 0; i < free.Count; i++)
                    if (free[i].s >= e.Slot && (best < 0 || free[i].s < free[best].s)) best = i;
                if (best < 0) throw new InvalidOperationException($"atlas {Map} ({Size}) is full at {e.Name}");
                var f = free[best]; free.RemoveAt(best);
                while (f.s > e.Slot)
                {
                    int h = f.s / 2;
                    free.Add((f.x + h, f.y, h)); free.Add((f.x, f.y + h, h)); free.Add((f.x + h, f.y + h, h));
                    f = (f.x, f.y, h);
                }
                e.X = f.x; e.Y = f.y;
            }
        }

        /// <summary>Writes Map.png, Map_n.png and Map_m.png: every cell with its wrapped border.</summary>
        public void Write(string outDir)
        {
            int n = Size * Size * 4;
            var col = new byte[n]; var nor = new byte[n]; var msk = new byte[n];
            for (int i = 0; i < n; i += 4) { col[i + 3] = 255; nor[i] = 255; nor[i + 1] = 128; nor[i + 2] = 128; nor[i + 3] = 255; msk[i + 1] = 255; msk[i + 3] = 80; }
            foreach (var e in entries)
            {
                int pad = Entry.Pad(e.Slot), s = e.Inner;
                for (int y = 0; y < e.Slot; y++)
                    for (int x = 0; x < e.Slot; x++)
                    {
                        int sx = ((x - pad) % s + s) % s, sy = ((y - pad) % s + s) % s;
                        if (!e.Tiles) { sx = Math.Clamp(x - pad, 0, s - 1); sy = Math.Clamp(y - pad, 0, s - 1); }
                        int si = (sy * s + sx) * 4, di = ((e.Y + y) * Size + e.X + x) * 4;
                        for (int k = 0; k < 4; k++) { col[di + k] = e.Col[si + k]; nor[di + k] = e.Nor[si + k]; msk[di + k] = e.Msk[si + k]; }
                    }
            }
            RoadProps.SaveBytes(col, Size, Path.Combine(outDir, Map + ".png"));
            RoadProps.SaveBytes(nor, Size, Path.Combine(outDir, Map + "_n.png"));
            RoadProps.SaveBytes(msk, Size, Path.Combine(outDir, Map + "_m.png"));
        }

        /// <summary>The one-material MTL every model of this atlas points at.</summary>
        public void WriteMtl(string path)
        {
            File.WriteAllText(path, $"newmtl atlas\r\nKd 1 1 1\r\nmap_Kd {Map}.png\r\nmap_Bump {Map}_n.png\r\nmap_Mask {Map}_m.png\r\n");
        }

        /// <summary>The atlas as a preview material, at res pixels.</summary>
        public Lit.LitMaterial Lit(string outDir, int res = 2048)
        {
            var col = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, Map + ".png"), res));
            var nor = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, Map + "_n.png"), res));
            var msk = RoadProps.Bytes(RoadProps.Scaled(Path.Combine(outDir, Map + "_m.png"), res));
            var m = new Lit.LitMaterial { Name = Map, W = res, H = res, Colour = new Vector4[res * res], Surface = new Vector4[res * res], Occlusion = new float[res * res] };
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    int i = ((res - 1 - y) * res + x) * 4, o = y * res + x;
                    m.Colour[o] = new Vector4(Prerender.Lit.LitRenderer.Linear(col[i + 2] / 255f), Prerender.Lit.LitRenderer.Linear(col[i + 1] / 255f), Prerender.Lit.LitRenderer.Linear(col[i] / 255f), 1f);
                    m.Surface[o] = new Vector4(nor[i + 2] / 127.5f - 1f, nor[i + 1] / 127.5f - 1f, msk[i + 2] / 255f, msk[i + 3] / 255f);
                    m.Occlusion[o] = msk[i + 1] / 255f;
                }
            return m;
        }

        // ------------------------------------------------------------------ baking models onto the atlas

        struct Vx { public Vector3 P, N; public Vector2 UV; }

        static Vx Lerp(Vx a, Vx b, float t) => new Vx { P = Vector3.Lerp(a.P, b.P, t), N = Vector3.Normalize(Vector3.Lerp(a.N, b.N, t)), UV = Vector2.Lerp(a.UV, b.UV, t) };

        /// <summary>Splits a polygon along the line uv[axis] = k into the part below and the part above.</summary>
        static void Split(List<Vx> poly, int axis, float k, List<Vx> lo, List<Vx> hi)
        {
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float da = (axis == 0 ? a.UV.X : a.UV.Y) - k, db = (axis == 0 ? b.UV.X : b.UV.Y) - k;
                if (da <= 0) lo.Add(a);
                if (da >= 0) hi.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    var c = Lerp(a, b, da / (da - db));
                    if (axis == 0) c.UV.X = k; else c.UV.Y = k;
                    lo.Add(c); hi.Add(c);
                }
            }
        }

        static float Area(List<Vx> p)
        {
            float a = 0;
            for (int i = 1; i + 1 < p.Count; i++) a += Vector3.Cross(p[i].P - p[0].P, p[i + 1].P - p[0].P).Length();
            return a;
        }

        /// <summary>The same model with one material, "atlas": triangles cut along the tile lines and moved into their cells.
        /// Every material of the model must be a cell (or an alias) of this atlas.</summary>
        public RoadProps.Geo Bake(RoadProps.Geo g, IReadOnlyDictionary<string, string> remap = null)
        {
            var o = new RoadProps.Geo();
            o.Use("atlas");
            var tris = o.Tris[0];
            var weld = new Dictionary<(int, int, int, int, int, int, int, int), int>();
            int Vert(Vx v)
            {
                var key = ((int)MathF.Round(v.P.X * 2000), (int)MathF.Round(v.P.Y * 2000), (int)MathF.Round(v.P.Z * 2000),
                           (int)MathF.Round(v.N.X * 500), (int)MathF.Round(v.N.Y * 500), (int)MathF.Round(v.N.Z * 500),
                           (int)MathF.Round(v.UV.X * 65536), (int)MathF.Round(v.UV.Y * 65536));
                if (weld.TryGetValue(key, out int i)) return i;
                i = o.V(v.P, v.N, v.UV); weld[key] = i; return i;
            }
            for (int m = 0; m < g.Mats.Count; m++)
            {
                string mat = remap != null && remap.TryGetValue(g.Mats[m], out var to) ? to : g.Mats[m];
                if (!byName.TryGetValue(mat, out var e)) throw new InvalidOperationException($"atlas {Map} has no cell for material {mat}");
                int pad = Entry.Pad(e.Slot);
                // The cell's inner square in uv (v up).
                float u0 = (e.X + pad) / (float)Size, du = e.Inner / (float)Size;
                float v0 = 1f - (e.Y + pad + e.Inner) / (float)Size, dv = du;
                var t = g.Tris[m];
                for (int i = 0; i < t.Count; i += 3)
                {
                    var poly = new List<Vx>(3);
                    for (int k = 0; k < 3; k++) poly.Add(new Vx { P = g.P[t[i + k]], N = g.N[t[i + k]], UV = g.UV[t[i + k]] });
                    var pieces = new List<List<Vx>> { poly };
                    if (e.Tiles)
                        for (int axis = 0; axis < 2; axis++)
                        {
                            var next = new List<List<Vx>>();
                            foreach (var p in pieces)
                            {
                                float lo = float.MaxValue, hi = float.MinValue;
                                foreach (var v in p) { float c = axis == 0 ? v.UV.X : v.UV.Y; lo = Math.Min(lo, c); hi = Math.Max(hi, c); }
                                var rest = p;
                                for (float k = MathF.Floor(lo) + 1; k < hi - 1e-5f; k++)
                                {
                                    if (k <= lo + 1e-5f) continue;
                                    var a = new List<Vx>(); var b = new List<Vx>();
                                    Split(rest, axis, k, a, b);
                                    if (a.Count >= 3) next.Add(a);
                                    rest = b;
                                }
                                if (rest.Count >= 3) next.Add(rest);
                            }
                            pieces = next;
                        }
                    foreach (var p in pieces)
                    {
                        if (p.Count < 3 || Area(p) < 1e-9f) continue;
                        // The repeat this piece lies in, from its middle.
                        var mid = Vector2.Zero; foreach (var v in p) mid += v.UV; mid /= p.Count;
                        float cu = e.Tiles ? MathF.Floor(mid.X) : 0f, cv = e.Tiles ? MathF.Floor(mid.Y) : 0f;
                        var idx = new List<int>(p.Count);
                        foreach (var v in p)
                        {
                            var w = v;
                            float lu = Math.Clamp(v.UV.X - cu, 0f, 1f), lv = Math.Clamp(v.UV.Y - cv, 0f, 1f);
                            w.UV = new Vector2(u0 + lu * du, v0 + lv * dv);
                            idx.Add(Vert(w));
                        }
                        for (int k = 1; k + 1 < idx.Count; k++)
                        {
                            if (idx[0] == idx[k] || idx[k] == idx[k + 1] || idx[0] == idx[k + 1]) continue;
                            tris.Add(idx[0]); tris.Add(idx[k]); tris.Add(idx[k + 1]);
                        }
                    }
                }
            }
            return o;
        }
    }
}
