using System;
using System.Collections.Generic;

namespace Prerender
{
    /// <summary>Plain 3-vector (also used for colours, 0-1).</summary>
    public struct V
    {
        public double X, Y, Z;
        public V(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V operator +(V a, V b) => new V(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new V(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator -(V a) => new V(-a.X, -a.Y, -a.Z);
        public static V operator *(V a, double s) => new V(a.X * s, a.Y * s, a.Z * s);
        public static V operator *(double s, V a) => a * s;
        public static V Mul(V a, V b) => new V(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public V Cross(V b) => new V(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Len => Math.Sqrt(Dot(this));
        public V N { get { double l = Len; return l < 1e-12 ? new V(0, 0, 0) : this * (1.0 / l); } }
        public static V Lerp(V a, V b, double t) => a + (b - a) * t;
        public static V Hex(string h)
        {
            int v = Convert.ToInt32(h.TrimStart('#'), 16);
            return new V(((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0);
        }
    }

    public struct Vert
    {
        public V P, N;   // position, normal (zero = use the face normal)
        public double U, W; // atlas coordinates, 0-1
        public Vert(V p, V n, double u, double w) { P = p; N = n; U = u; W = w; }
    }

    /// <summary>
    /// Named base colours. A Skin paints with a slot name; changing a slot's colour and calling
    /// Mesh.Recompose() recolours every part painted with it. Plain colours get an automatic slot of their own.
    /// </summary>
    public static class Palette
    {
        public static readonly Dictionary<string, V> Colours = new();
        public static V Get(string slot) => slot != null && Colours.TryGetValue(slot, out var v) ? v : new V(1, 0, 1);
        public static void Set(string slot, V c) => Colours[slot] = c;

        internal static string Literal(V c)
        {
            string k = $"#{c.X:R},{c.Y:R},{c.Z:R}";
            Colours[k] = c;
            return k;
        }
    }

    /// <summary>How a part's skin is painted (all lengths in calibres along the part).</summary>
    public sealed class Skin
    {
        /// <summary>Palette slot of the base colour.</summary>
        public string Slot;
        public V Base { get => Palette.Get(Slot); set => Slot = Palette.Literal(value); }
        public double Grime = 0.22, Wear = 0.5, Noise = 0.06, Spec = 0.25;
        public readonly List<(double X0, double X1, string Slot)> Bands = new();
        public readonly List<double> Seams = new();
        public readonly List<(double X, int Count)> Rivets = new();
        public readonly List<(double X, double AngleDeg, string[] Lines, double H, V Col)> Stencils = new();
        /// <summary>Labels: lines of text running round the body (level when it stands nose up), stacked down from x.</summary>
        public readonly List<(double X, double AngleDeg, string[] Lines, double H, V Col)> Labels = new();
        public bool FinRivets = true, EdgeWear = true;
        /// <summary>Take the surface from the shared ammunition sheet (AmmoAtlas) instead of painting a region of the model's own.</summary>
        public bool Shared;

        public Skin(V col) { Base = col; }
        public Skin(string slot) { Slot = slot; }
        public Skin Band(double x0, double x1, V col) { Bands.Add((x0, x1, Palette.Literal(col))); return this; }
        public Skin Band(double x0, double x1, string slot) { Bands.Add((x0, x1, slot)); return this; }
        public Skin Seam(params double[] xs) { Seams.AddRange(xs); return this; }
        public Skin Rivet(double x, int count) { Rivets.Add((x, count)); return this; }

        /// <summary>Stencilled lines of text along the axis from x, centred at angleDeg; H = letter height in calibres.</summary>
        public Skin Stencil(double x, double angleDeg, double h, V col, params string[] lines) { Stencils.Add((x, angleDeg, lines, h, col)); return this; }
        public Skin Label(double x, double angleDeg, double h, V col, params string[] lines) { Labels.Add((x, angleDeg, lines, h, col)); return this; }
        public Skin Glossy(double s) { Spec = s; Grime = 0.05; Wear = 0; return this; }
        public Skin Plain() { FinRivets = false; EdgeWear = false; return this; }
        public Skin Clean() { Grime = 0.08; Wear = 0.2; return this; }

        public string SlotAt(double x)
        {
            string s = Slot;
            foreach (var b in Bands) if (x >= b.X0 && x < b.X1) s = b.Slot;
            return s;
        }

        public V ColourAt(double x) => Palette.Get(SlotAt(x));
    }

    /// <summary>
    /// Triangles with normals and texture coordinates into one atlas per mesh. Model space: x is the round's
    /// axis (nose towards +x), y up, z to the side; lengths in calibres (body diameter 1). Each part gets its
    /// own atlas region, painted from its Skin.
    /// </summary>
    public sealed class Mesh
    {
        public readonly List<(Vert A, Vert B, Vert C, double Spec)> Tris = new();
        public readonly Image Atlas;
        public V Origin;
        public string Name = "model";
        private int ax, ay, rowH;
        private readonly double Ppc; // atlas pixels per calibre

        /// <summary>Profile corners flatter than this are shaded smooth (degrees).</summary>
        public static double SmoothAngle = 50;

        /// <summary>Shape review: every part is painted plain clay (no colours, stencils, rivets or wear).</summary>
        public static bool Clay;
        private static readonly V ClayCol = V.Hex("a9a59c");
        private int seed = 1;

        public Mesh(int width = 2048, int height = 2048, double pixelsPerCalibre = 64)
        {
            Atlas = new Image(width, height);
            Ppc = pixelsPerCalibre;
            Atlas.Fill(new V(1, 0, 1), new V(1, 0, 1));
        }

        /// <summary>Rows of the atlas in use.</summary>
        public int UsedHeight => Math.Min(Atlas.H, ay + rowH + 2);

        private bool padded;

        /// <summary>
        /// Fills the atlas around its painted parts (left magenta) with their own edge colours, and the relief,
        /// metal and smoothness maps likewise, so the smaller mipmaps drawn from a distance blend nothing foreign
        /// in (push-pull: averages of the painted texels down a pyramid, holes filled back up from it).
        /// </summary>
        public void PadAtlas()
        {
            if (padded) return;
            padded = true;
            int w = Atlas.W, h = Math.Max(1, UsedHeight);
            bool maps = HeightMap != null;
            int ch = maps ? 6 : 3;
            var cs = new List<float[]>(); var ws = new List<bool[]>(); var dims = new List<(int W, int H)>();
            var c0 = new float[w * h * ch]; var w0 = new bool[w * h];
            for (int i = 0; i < w * h; i++)
            {
                var p = Atlas.Px[i];
                if (p.X == 1 && p.Y == 0 && p.Z == 1) continue; // not painted
                w0[i] = true;
                c0[i * ch] = (float)p.X; c0[i * ch + 1] = (float)p.Y; c0[i * ch + 2] = (float)p.Z;
                if (maps) { c0[i * ch + 3] = HeightMap[i]; c0[i * ch + 4] = MetalMap[i]; c0[i * ch + 5] = SmoothMap[i]; }
            }
            cs.Add(c0); ws.Add((bool[])w0.Clone()); dims.Add((w, h)); // w0 itself keeps which texels were painted
            while (dims[^1].W > 1 || dims[^1].H > 1)
            {
                var (pw, ph) = dims[^1];
                int nw = Math.Max(1, (pw + 1) / 2), nh = Math.Max(1, (ph + 1) / 2);
                var pc = cs[^1]; var pwt = ws[^1];
                var nc = new float[nw * nh * ch]; var nwt = new bool[nw * nh];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        int n = 0; int o = (y * nw + x) * ch;
                        for (int dy = 0; dy < 2; dy++)
                            for (int dx = 0; dx < 2; dx++)
                            {
                                int sx = 2 * x + dx, sy = 2 * y + dy;
                                if (sx >= pw || sy >= ph) continue;
                                int s = sy * pw + sx;
                                if (!pwt[s]) continue;
                                for (int k = 0; k < ch; k++) nc[o + k] += pc[s * ch + k];
                                n++;
                            }
                        if (n == 0) continue;
                        for (int k = 0; k < ch; k++) nc[o + k] /= n;
                        nwt[y * nw + x] = true;
                    }
                cs.Add(nc); ws.Add(nwt); dims.Add((nw, nh));
            }
            for (int l = dims.Count - 2; l >= 0; l--)
            {
                var (lw, lh) = dims[l]; int uw = dims[l + 1].W;
                var c = cs[l]; var wt = ws[l]; var uc = cs[l + 1]; var uwt = ws[l + 1];
                for (int y = 0; y < lh; y++)
                    for (int x = 0; x < lw; x++)
                    {
                        int i = y * lw + x;
                        if (wt[i]) continue;
                        int u = (y / 2) * uw + x / 2;
                        if (!uwt[u]) continue;
                        for (int k = 0; k < ch; k++) c[i * ch + k] = uc[u * ch + k];
                        wt[i] = true;
                    }
            }
            for (int i = 0; i < w * h; i++)
            {
                if (w0[i] || !ws[0][i]) continue;
                Atlas.Px[i] = new V(c0[i * ch], c0[i * ch + 1], c0[i * ch + 2]);
                if (maps) { HeightMap[i] = c0[i * ch + 3]; MetalMap[i] = c0[i * ch + 4]; SmoothMap[i] = c0[i * ch + 5]; }
            }
        }

        // ------------------------------------------------------------------ atlas

        private (int X, int Y, int W, int H) Alloc(double wCal, double hCal)
        {
            int w = Math.Clamp((int)Math.Ceiling(wCal * Ppc), 8, Atlas.W - 4), h = Math.Clamp((int)Math.Ceiling(hCal * Ppc), 8, Atlas.H / 2);
            sharing = false; regSize = Atlas.W;
            if (ax + w + 2 > Atlas.W) { ax = 0; ay += rowH + 2; rowH = 0; }
            if (ay + h > Atlas.H) throw new InvalidOperationException($"Atlas full in {Name}");
            var r = (ax, ay, w, h);
            ax += w + 2; rowH = Math.Max(rowH, h);
            return r;
        }

        private static double U(in (int X, int Y, int W, int H) r, double t, int size) => (r.X + 0.5 + t * (r.W - 1)) / size;
        private static double W(in (int X, int Y, int W, int H) r, double t, int size) => (r.Y + 0.5 + t * (r.H - 1)) / size;

        private void T(Vert a, Vert b, Vert c, double spec)
        {
            a.P += Origin; b.P += Origin; c.P += Origin;
            Tris.Add((a, b, c, spec)); SharedTri.Add(sharing);
        }

        // ------------------------------------------------------------------ parts

        private static V Radial(double a) => new V(0, Math.Cos(a), Math.Sin(a));

        /// <summary>
        /// The next Lathe leaves out the flat face closing its first / last ring: for an end that sits against
        /// another part and can never be seen. Cleared by that Lathe.
        /// </summary>
        public bool OpenStart, OpenEnd;

        /// <summary>
        /// The next Lathe gets this many V-shaped split lines cut along its length, evenly spaced round it (as
        /// if the part came apart in that many pieces), on profile points SplitFrom to SplitTo. Only the
        /// groove is modelled: nothing inside. Cleared by that Lathe.
        /// </summary>
        public int Splits, SplitFrom, SplitTo = int.MaxValue;
        public double SplitDepth = 0.035, SplitHalfDeg = 4;

        /// <summary>Body of revolution about the x axis from (x, r) points, smooth-shaded, with end caps.</summary>
        public void Lathe(Skin skin, int seg, params double[] xr)
        {
            bool shared = Sh(skin);
            if (shared && skin.Bands.Count > 0) xr = SplitAtBands(xr, skin); // a band is a strip of its own: a ring at each edge
            int n = xr.Length / 2;
            double x0 = xr[0], x1 = xr[2 * n - 2], rMax = 0;
            for (int i = 0; i < n; i++) rMax = Math.Max(rMax, xr[2 * i + 1]);
            double len = Math.Max(1e-3, x1 - x0);
            var whole = Region(skin, len, Math.PI * 2 * Math.Max(0.05, rMax));
            var reg = whole;
            (int X, int Y, int W, int H) RegAt(double x) => shared ? (whole.X, AmmoAtlas.Row(AmmoAtlas.Has(skin.SlotAt(x)) ? skin.SlotAt(x) : skin.Slot), whole.W, whole.H) : whole;
            int S = regSize;
            // Profile normals (x, r) per segment; at each ring, neighbours closer than SmoothAngle share
            // their average so the body shades round along its length as well as around it.
            var sn = new (double X, double R)[Math.Max(1, n - 1)];
            for (int i = 0; i + 1 < n; i++)
            {
                double dx = xr[2 * i + 2] - xr[2 * i], dr = xr[2 * i + 3] - xr[2 * i + 1], l = Math.Sqrt(dx * dx + dr * dr);
                sn[i] = l < 1e-9 ? (0, 1) : (-dr / l, dx / l);
            }
            (double X, double R) RingNormal(int seg_, int ring)
            {
                // ring = seg_ (its start) or seg_ + 1 (its end)
                int other = ring == seg_ ? seg_ - 1 : seg_ + 1;
                if (other < 0 || other >= n - 1) return sn[seg_];
                var a = sn[seg_]; var b = sn[other];
                double cos = a.X * b.X + a.R * b.R;
                if (cos < Math.Cos(SmoothAngle * Math.PI / 180)) return a;
                double sx = a.X + b.X, sr = a.R + b.R, sl = Math.Sqrt(sx * sx + sr * sr);
                return sl < 1e-9 ? a : (sx / sl, sr / sl);
            }
            // The angles round the part: evenly spaced, and for each split line three more (edge, bottom, edge).
            var ring = new List<(double A, double F, int Side, double C)>();
            int splits = Splits, sFrom = SplitFrom, sTo = SplitTo;
            double grooveDepth = SplitDepth, half = SplitHalfDeg * Math.PI / 180;
            bool Cut(int point) => splits > 0 && point >= sFrom && point <= sTo;
            for (int k = 0; k < seg; k++)
            {
                double a = 2 * Math.PI * k / seg; bool clear = true;
                for (int j = 0; j < splits; j++)
                {
                    double c = 2 * Math.PI * (j + 0.75) / splits, d = Math.Abs(a - c);
                    if (d < half * 1.6) clear = false;
                }
                if (clear) ring.Add((a, 0, 0, 0));
            }
            for (int j = 0; j < splits; j++)
            {
                double c = 2 * Math.PI * (j + 0.75) / splits;
                ring.Add((c - half, 0, -1, c)); ring.Add((c, 1, 0, c)); ring.Add((c + half, 0, 1, c));
            }
            ring.Sort((p, q) => p.A.CompareTo(q.A));
            // Each profile point's own normal (the mean of its two segments): a split line is cut in along it, so
            // the line carries on over end faces, cones and the inside of a cup, and stays closed at every corner.
            var pn = new (double X, double R)[n];
            for (int i = 0; i < n; i++)
            {
                var a = sn[Math.Max(0, Math.Min(n - 2, i - 1))]; var b = sn[Math.Max(0, Math.Min(n - 2, i))];
                if (i == 0) a = b; if (i == n - 1) b = a;
                double sx = a.X + b.X, sr = a.R + b.R, sl = Math.Sqrt(sx * sx + sr * sr);
                pn[i] = sl < 1e-9 ? a : (sx / sl, sr / sl);
            }
            double halfWidth = 0.5 * Math.Sin(half);
            V Pos(int point, double x, double r, (double A, double F, int Side, double C) e)
            {
                if (!Cut(point) || (e.F == 0 && e.Side == 0)) return new V(x, 0, 0) + Radial(e.A) * r;
                if (e.F == 0) return new V(x, 0, 0) + Radial(e.C + e.Side * Math.Min(Math.Max(half, halfWidth / Math.Max(r, 1e-6) * 0.6), 1.5 * half)) * r; // a little wider towards the axis, so it does not pinch out
                double dx = -grooveDepth * pn[point].X, dr = -grooveDepth * pn[point].R;
                if (r + dr < 0.5 * r) dr = -0.5 * r;
                return new V(x + dx, 0, 0) + Radial(e.C) * (r + dr);
            }
            for (int i = 0; i + 1 < n; i++)
            {
                double xa = xr[2 * i], ra = xr[2 * i + 1], xb = xr[2 * i + 2], rb = xr[2 * i + 3];
                var na = RingNormal(i, i); var nb = RingNormal(i, i + 1);
                reg = RegAt(0.5 * (xa + xb));
                bool ga = Cut(i), gb = Cut(i + 1);
                for (int k = 0; k < ring.Count; k++)
                {
                    double a0 = ring[k].A, f0 = ring[k].F, a1 = k + 1 < ring.Count ? ring[k + 1].A : ring[0].A + 2 * Math.PI, f1 = ring[(k + 1) % ring.Count].F;
                    V n0 = new V(na.X, 0, 0) + Radial(a0) * na.R, n1 = new V(na.X, 0, 0) + Radial(a1) * na.R;
                    V m0 = new V(nb.X, 0, 0) + Radial(a0) * nb.R, m1 = new V(nb.X, 0, 0) + Radial(a1) * nb.R;
                    double ua = U(reg, (xa - x0) / len, S), ub = U(reg, (xb - x0) / len, S);
                    double w0 = W(reg, a0 / (2 * Math.PI), S), w1 = W(reg, a1 / (2 * Math.PI), S);
                    if (Math.Abs(xb - xa) < 1e-9) w0 = w1 = W(reg, 0.6, S); // flat face (base, step): one texel, no fan streaks
                    var e0 = ring[k]; var e1 = ring[(k + 1) % ring.Count];
                    var A = new Vert(Pos(i, xa, ra, e0), n0, ua, w0);
                    var B = new Vert(Pos(i + 1, xb, rb, e0), m0, ub, w0);
                    var C = new Vert(Pos(i + 1, xb, rb, e1), m1, ub, w1);
                    var D = new Vert(Pos(i, xa, ra, e1), n1, ua, w1);
                    if ((ga || gb) && (f0 > 0 || f1 > 0))
                    {
                        // A side of a split line: flat, hard-edged.
                        // Its two triangles are shaded apart: the quad twists where the part tapers.
                        V Flat(V p, V q, V s) { V fn = (q - p).Cross(s - p).N; return fn.Dot(n0 + m1) < 0 ? -fn : fn; }
                        V f1n = Flat(A.P, B.P, C.P), f2n = Flat(A.P, C.P, D.P);
                        Vert With(Vert v, V nn) { if (nn.Len > 1e-9) v.N = nn; return v; }
                        T(With(A, f1n), With(B, f1n), With(C, f1n), skin.Spec); T(With(A, f2n), With(C, f2n), With(D, f2n), skin.Spec);
                        continue;
                    }
                    T(A, B, C, skin.Spec); T(A, C, D, skin.Spec);
                }
            }
            if (!OpenStart) Cap(x0, xr[1], seg, RegAt(x0), 0, -1, skin.Spec);
            if (!OpenEnd) Cap(x1, xr[2 * n - 1], seg, RegAt(x1 - 1e-6), 1, 1, skin.Spec);
            OpenStart = OpenEnd = false; Splits = 0;
            PaintLathe(whole, skin, x0, len, rMax);
        }

        // ------------------------------------------------------------------ the shared ammunition sheet

        /// <summary>Per triangle of Tris: its coordinates are in the shared sheet (AmmoAtlas), not this mesh's atlas.</summary>
        public readonly List<bool> SharedTri = new();
        private bool sharing; private int regSize, shareSeed = 1;

        private static bool Sh(Skin s) => s.Shared && !Clay && AmmoAtlas.Has(s.Slot);

        /// <summary>
        /// A part's texture region: its slot's strip of the shared sheet (starting anywhere along it, running
        /// as far as the part is long), or a region of this mesh's own atlas to paint.
        /// </summary>
        private (int X, int Y, int W, int H) Region(Skin skin, double wCal, double hCal)
        {
            if (!Sh(skin)) return Alloc(wCal, hCal);
            sharing = true; regSize = AmmoAtlas.Size;
            int off = (int)(Tex.Hash(shareSeed++, 7, 3) * AmmoAtlas.Size);
            return (off, AmmoAtlas.Row(skin.Slot), Math.Max(2, (int)Math.Ceiling(wCal * AmmoAtlas.Ppc)), AmmoAtlas.StripH);
        }

        /// <summary>The profile with a point added wherever a band's edge falls inside a segment.</summary>
        private static double[] SplitAtBands(double[] xr, Skin skin)
        {
            var edges = new List<double>();
            foreach (var b in skin.Bands) { edges.Add(b.X0); edges.Add(b.X1); }
            edges.Sort();
            var o = new List<double>();
            int n = xr.Length / 2;
            for (int i = 0; i < n; i++)
            {
                o.Add(xr[2 * i]); o.Add(xr[2 * i + 1]);
                if (i + 1 >= n) break;
                double xa = xr[2 * i], ra = xr[2 * i + 1], xb = xr[2 * i + 2], rb = xr[2 * i + 3];
                foreach (double e in edges)
                    if (e > xa + 1e-6 && e < xb - 1e-6) { o.Add(e); o.Add(ra + (rb - ra) * (e - xa) / (xb - xa)); }
            }
            return o.ToArray();
        }

        private void Cap(double x, double r, int seg, (int X, int Y, int W, int H) reg, double t, int dir, double spec)
        {
            if (r < 1e-6) return;
            int S = regSize;
            // One texel of the end column for the whole face (spreading the column round the fan streaks it).
            double u = U(reg, t, S), w = W(reg, 0.6, S);
            V n = new V(dir, 0, 0);
            for (int k = 0; k < seg; k++)
            {
                double a0 = 2 * Math.PI * k / seg, a1 = 2 * Math.PI * (k + 1) / seg;
                T(new Vert(new V(x, 0, 0), n, u, w),
                  new Vert(new V(x, 0, 0) + Radial(a0) * r, n, u, w),
                  new Vert(new V(x, 0, 0) + Radial(a1) * r, n, u, w), spec);
            }
        }

        /// <summary>
        /// Irregular chunk (a fragment): an octahedron split once and its corners pushed in and out at random,
        /// scaled to half-sizes h; flat-shaded faces, wound outward. One painted panel covers it.
        /// </summary>
        public void Chunk(Skin skin, V h, int seed)
        {
            var reg = Region(skin, 1.0, 1.0);
            int S = regSize;
            var pts = new List<V> { new V(1, 0, 0), new V(-1, 0, 0), new V(0, 1, 0), new V(0, -1, 0), new V(0, 0, 1), new V(0, 0, -1) };
            var faces = new List<(int, int, int)> { (0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5) };
            var mid = new Dictionary<(int, int), int>();
            int Mid(int a, int b)
            {
                var k = a < b ? (a, b) : (b, a);
                if (mid.TryGetValue(k, out int i)) return i;
                pts.Add((pts[a] + pts[b]).N);
                return mid[k] = pts.Count - 1;
            }
            var split = new List<(int, int, int)>();
            foreach (var (a, b, c) in faces)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                split.Add((a, ab, ca)); split.Add((ab, b, bc)); split.Add((ca, bc, c)); split.Add((ab, bc, ca));
            }
            var p = new V[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                double j = 0.62 + 0.55 * Tex.Hash(i, seed, 913); // jagged: corners in and out
                p[i] = new V(pts[i].X * h.X * j, pts[i].Y * h.Y * j, pts[i].Z * h.Z * j);
            }
            double big = Math.Max(h.X, Math.Max(h.Y, h.Z));
            Vert Vx(V q) => new Vert(q, default, U(reg, 0.5 + 0.3 * q.X / big, S), W(reg, 0.5 + 0.22 * (q.Y + q.Z * 0.5) / big, S));
            foreach (var (a, b, c) in split)
            {
                V pa = p[a], pb = p[b], pc = p[c];
                V n = (pb - pa).Cross(pc - pa);
                if (n.Dot(pa + pb + pc) < 0) (pb, pc) = (pc, pb); // outward
                T(Vx(pa), Vx(pb), Vx(pc), skin.Spec);
            }
            PaintPanel(reg, skin);
        }

        /// <summary>
        /// Torn end of a body of revolution broken across at x (radius r): the body wall carries on rearward
        /// (towards -x) to a jagged rim, closed by a rough broken face; every point lies behind x, so the
        /// body's own end face at x stays hidden inside. seg must match the body's lathe so the rings meet.
        /// Flat-shaded; the wall takes the body's skin, the broken face its own.
        /// </summary>
        public void TornEnd(Skin wall, Skin face, int seg, double x, double r, double depth, int seed, bool forward = false)
        {
            double sd = forward ? 1 : -1; // the side the torn end grows towards
            wall.Plain(); face.Plain();   // no rivets or panel edges on torn metal
            int S = regSize;
            var regW = Region(wall, Math.Max(0.1, depth), Math.PI * 2 * r);
            var regF = Region(face, 2 * r, 2 * r); S = regSize;
            const int teeth = 9, rings = 4;
            // Rim: a few broad teeth (interpolated) with fine roughness on top.
            double Tooth(int i) => Tex.Hash(i % teeth, seed, 71);
            var rim = new double[seg];
            for (int k = 0; k < seg; k++)
            {
                double p = (double)k * teeth / seg;
                int i = (int)Math.Floor(p);
                double f = p - i, sm = f * f * (3 - 2 * f);
                double tooth = Tooth(i) * (1 - sm) + Tooth(i + 1) * sm;
                rim[k] = depth * (0.12 + 0.68 * tooth + 0.2 * Tex.Hash(k, seed, 72));
            }
            V At(int ring, int k)
            {
                double a = 2 * Math.PI * k / seg;
                if (ring == 0) return new V(x, 0, 0) + Radial(a) * r;
                if (ring == 1) return new V(x + sd * rim[k % seg], 0, 0) + Radial(a) * r;
                int j = ring - 1; // face rings inward: 1 = rim .. rings = centre
                if (j >= rings) return new V(x + sd * depth * (0.3 + 0.4 * Tex.Hash(0, seed, 73)), 0, 0);
                double rr = r * (1 - (double)j / rings) * (0.9 + 0.2 * Tex.Hash(j * 997 + k, seed, 74));
                double aj = a + (Tex.Hash(j * 991 + k, seed, 75) - 0.5) * (Math.PI / seg);
                double d = depth * (0.08 + 0.85 * Tex.Hash(j * 983 + k, seed, 76));
                return new V(x + sd * d, 0, 0) + Radial(aj) * rr;
            }
            V inside = new V(x - sd * 0.3 * r, 0, 0);
            void Tri(V a, V b, V c, (int X, int Y, int W, int H) reg, bool onWall, Skin s)
            {
                V n = (b - a).Cross(c - a);
                if (n.Dot((a + b + c) * (1.0 / 3) - inside) < 0) (b, c) = (c, b); // outward
                Vert Vx(V q) => onWall
                    ? new Vert(q, default, U(reg, 0.15 + 0.7 * Math.Clamp(Math.Abs(q.X - x) / depth, 0, 1), S), W(reg, 0.1 + 0.8 * ((Math.Atan2(q.Z, q.Y) / (2 * Math.PI) + 1) % 1), S))
                    : new Vert(q, default, U(reg, 0.5 + 0.38 * q.Y / r, S), W(reg, 0.5 + 0.38 * q.Z / r, S));
                T(Vx(a), Vx(b), Vx(c), s.Spec);
            }
            for (int k = 0; k < seg; k++)
            {
                int k1 = (k + 1) % seg;
                // Wall: body ring to the jagged rim.
                Tri(At(0, k), At(1, k), At(1, k1), regW, true, wall);
                Tri(At(0, k), At(1, k1), At(0, k1), regW, true, wall);
                // Broken face: rim inward to the centre.
                for (int ring = 1; ring < rings; ring++)
                {
                    V a = At(ring, k), b = At(ring + 1, k), c = At(ring + 1, k1), d = At(ring, k1);
                    Tri(a, b, c, regF, false, face); Tri(a, c, d, regF, false, face);
                }
                Tri(At(rings, k), At(rings + 1, 0), At(rings, k1), regF, false, face);
            }
            PaintPanel(regW, wall);
            PaintPanel(regF, face);
        }

        /// <summary>
        /// Bends every triangle added from index fromTri on into an even arc whose two ends stay on the axis:
        /// y += curve * ((x - mid)^2 - half^2) over the part's own length, normals turned with the slope.
        /// The ends are level and centred, so the part needs no offset where it is placed.
        /// </summary>
        public void Bend(int fromTri, double curve)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = fromTri; i < Tris.Count; i++)
                foreach (var v in new[] { Tris[i].A, Tris[i].B, Tris[i].C }) { lo = Math.Min(lo, v.P.X); hi = Math.Max(hi, v.P.X); }
            if (hi <= lo) return;
            double xMid = 0.5 * (lo + hi), half2 = 0.25 * (hi - lo) * (hi - lo);
            Vert B(Vert v)
            {
                double dx = v.P.X - xMid, a = Math.Atan(2 * curve * dx), c = Math.Cos(a), s = Math.Sin(a);
                v.P = new V(v.P.X, v.P.Y + curve * (dx * dx - half2), v.P.Z);
                if (v.N.Dot(v.N) > 1e-12) v.N = new V(v.N.X * c - v.N.Y * s, v.N.X * s + v.N.Y * c, v.N.Z);
                return v;
            }
            for (int i = fromTri; i < Tris.Count; i++)
            {
                var t = Tris[i];
                Tris[i] = (B(t.A), B(t.B), B(t.C), t.Spec);
            }
        }

        /// <summary>Enclosed volume of the triangles (closed, outward-wound surfaces only), in cubic calibres.</summary>
        public double Volume()
        {
            double v = 0;
            foreach (var t in Tris) v += t.A.P.Dot(t.B.P.Cross(t.C.P)) / 6.0;
            return Math.Abs(v);
        }
        /// <summary>Flat fin (thin prism): root along the axis at rootR, swept tip; rivets along the root.</summary>
        public void Fin(Skin skin, double angleDeg, double x0, double rootChord, double tipChord, double span, double sweep, double rootR, double th)
        {
            double a = angleDeg * Math.PI / 180;
            V u = Radial(a), nrm = new V(0, -Math.Sin(a), Math.Cos(a));
            double tipLe = x0 + rootChord - sweep, tipTe = tipLe - tipChord;
            double minX = Math.Min(x0, tipTe), maxX = Math.Max(x0 + rootChord, tipLe), w = maxX - minX;
            var reg = Region(skin, w, span);
            (double, double)[] q2 = { (x0, 0), (x0 + rootChord, 0), (tipLe, span), (tipTe, span) };
            var verts = new Vert[4];
            int S = regSize;
            for (int i = 0; i < 4; i++)
            {
                var (x, s) = q2[i];
                verts[i] = new Vert(new V(x, 0, 0) + u * (rootR + s), default, U(reg, (x - minX) / w, S), W(reg, s / span, S));
            }
            Prism(verts, nrm * (th * 0.5), skin.Spec);
            PaintFlat(reg, skin, q2, minX, w, span, rootRivets: true);
        }

        /// <summary>Fin curled round the body (wrap-around fin): a smooth-shaded curved plate, both faces.</summary>
        public void CurvedFin(Skin skin, double angleDeg, double x0, double chord, double span, double curlDeg, double rootR, int steps = 14, double th = 0.03)
        {
            var reg = Region(skin, chord, span);
            int S = regSize;
            V Point(double t) => Radial((angleDeg + curlDeg * t * t) * Math.PI / 180) * (rootR + span * t);
            V Normal(double t)
            {
                double h = 1e-3;
                V tan = Point(Math.Min(1, t + h)) - Point(Math.Max(0, t - h));
                return new V(1, 0, 0).Cross(tan).N; // across the plate, perpendicular to the axis and the curl
            }
            for (int k = 0; k < steps; k++)
            {
                double t0 = (double)k / steps, t1 = (double)(k + 1) / steps;
                V p0 = Point(t0), p1 = Point(t1), n0 = Normal(t0), n1 = Normal(t1);
                for (int side = 0; side < 2; side++)
                {
                    double sgn = side == 0 ? 1 : -1;
                    V o0 = n0 * (sgn * th * 0.5), o1 = n1 * (sgn * th * 0.5), m0 = n0 * sgn, m1 = n1 * sgn;
                    var A = new Vert(new V(x0, 0, 0) + p0 + o0, m0, U(reg, 0, S), W(reg, t0, S));
                    var B = new Vert(new V(x0 + chord, 0, 0) + p0 + o0, m0, U(reg, 1, S), W(reg, t0, S));
                    var C = new Vert(new V(x0 + chord, 0, 0) + p1 + o1, m1, U(reg, 1, S), W(reg, t1, S));
                    var D = new Vert(new V(x0, 0, 0) + p1 + o1, m1, U(reg, 0, S), W(reg, t1, S));
                    T(A, B, C, skin.Spec); T(A, C, D, skin.Spec);
                }
            }
            PaintFlat(reg, skin, new[] { (0.0, 0.0), (chord, 0.0), (chord, span), (0.0, span) }, 0, chord, span, rootRivets: true);
        }

        /// <summary>A fin folded flat against the body for tube stowage: a thin plate wrapped over the surface.</summary>
        public void FoldedFin(Skin skin, double angleDeg, double x0, double chord, double span, double rootR)
        {
            double curl = Math.Min(80, span / Math.Max(0.05, rootR) * 180 / Math.PI);
            CurvedFin(skin, angleDeg, x0, chord, 0.012, curl, rootR + 0.012, 10, 0.02);
        }
        /// <summary>Thin flat blade from p0 to p1, 'width' across along 'side'.</summary>
        public void Blade(Skin skin, V p0, V p1, V side, double width, double th)
        {
            double len = (p1 - p0).Len;
            var reg = Region(skin, len, width);
            V along = (p1 - p0).N, s = side.N * (width * 0.5);
            V nrm = along.Cross(s).N * (th * 0.5);
            int S = regSize;
            var q = new[]
            {
                new Vert(p0 - s, default, U(reg, 0, S), W(reg, 0, S)), new Vert(p0 + s, default, U(reg, 0, S), W(reg, 1, S)),
                new Vert(p1 + s, default, U(reg, 1, S), W(reg, 1, S)), new Vert(p1 - s, default, U(reg, 1, S), W(reg, 0, S)),
            };
            Prism(q, nrm, skin.Spec);
            PaintFlat(reg, skin, new[] { (0.0, 0.0), (len, 0.0), (len, width), (0.0, width) }, 0, len, width, rootRivets: false);
        }

        private void Prism(Vert[] q, V nrm, double spec)
        {
            Vert Off(Vert v, V d) { v.P += d; return v; }
            var t = new Vert[4]; var b = new Vert[4];
            for (int i = 0; i < 4; i++) { t[i] = Off(q[i], nrm); b[i] = Off(q[i], -nrm); }
            T(t[0], t[1], t[2], spec); T(t[0], t[2], t[3], spec);
            T(b[2], b[1], b[0], spec); T(b[3], b[2], b[0], spec);
            for (int i = 0; i < 4; i++) { int j = (i + 1) % 4; T(t[i], b[i], b[j], spec); T(t[i], b[j], t[j], spec); }
        }

        /// <summary>Cylinder or cone between two points, smooth-shaded.</summary>
        public void Cyl(Skin skin, V p0, V p1, double r, int seg = 16) => Cone(skin, p0, p1, r, r, seg);

        public void Cone(Skin skin, V p0, V p1, double r0, double r1, int seg = 16)
        {
            V ax = (p1 - p0).N;
            double len = (p1 - p0).Len;
            V e1 = (Math.Abs(ax.Y) < 0.9 ? new V(0, 1, 0) : new V(1, 0, 0)).Cross(ax).N, e2 = ax.Cross(e1).N;
            var reg = Region(skin, Math.Max(0.1, len), Math.PI * 2 * Math.Max(0.05, Math.Max(r0, r1)));
            int S = regSize;
            V R(double a) => e1 * Math.Cos(a) + e2 * Math.Sin(a);
            double slope = (r0 - r1) / Math.Max(1e-6, len);
            for (int k = 0; k < seg; k++)
            {
                double a0 = 2 * Math.PI * k / seg, a1 = 2 * Math.PI * (k + 1) / seg;
                V n0 = (R(a0) + ax * slope).N, n1 = (R(a1) + ax * slope).N;
                var A = new Vert(p0 + R(a0) * r0, n0, U(reg, 0, S), W(reg, (double)k / seg, S));
                var B = new Vert(p1 + R(a0) * r1, n0, U(reg, 1, S), W(reg, (double)k / seg, S));
                var C = new Vert(p1 + R(a1) * r1, n1, U(reg, 1, S), W(reg, (double)(k + 1) / seg, S));
                var D = new Vert(p0 + R(a1) * r0, n1, U(reg, 0, S), W(reg, (double)(k + 1) / seg, S));
                T(A, B, C, skin.Spec); T(A, C, D, skin.Spec);
                if (r0 > 1e-6) T(new Vert(p0, -ax, A.U, W(reg, 0.5, S)), D, A, skin.Spec);
                if (r1 > 1e-6) T(new Vert(p1, ax, B.U, W(reg, 0.5, S)), B, C, skin.Spec);
            }
            PaintLathe(reg, skin, 0, Math.Max(0.1, len), Math.Max(r0, r1));
        }

        /// <summary>Hollow tube along x (outer skin painted, bore dark).</summary>
        public void Tube(Skin skin, double x0, double x1, double rIn, double rOut, int seg = 32, double yOff = 0, double zOff = 0)
        {
            V c = new V(0, yOff, zOff);
            double len = x1 - x0;
            var reg = Alloc(len, Math.PI * 2 * rOut);
            var bore = Alloc(0.5, 0.5);
            int S = regSize;
            for (int k = 0; k < seg; k++)
            {
                double a0 = 2 * Math.PI * k / seg, a1 = 2 * Math.PI * (k + 1) / seg;
                V o0 = Radial(a0), o1 = Radial(a1);
                V c0 = c + new V(x0, 0, 0), c1 = c + new V(x1, 0, 0);
                double w0 = W(reg, (double)k / seg, S), w1 = W(reg, (double)(k + 1) / seg, S);
                double u0 = U(reg, 0, S), u1 = U(reg, 1, S);
                T(new Vert(c0 + o0 * rOut, o0, u0, w0), new Vert(c1 + o0 * rOut, o0, u1, w0), new Vert(c1 + o1 * rOut, o1, u1, w1), skin.Spec);
                T(new Vert(c0 + o0 * rOut, o0, u0, w0), new Vert(c1 + o1 * rOut, o1, u1, w1), new Vert(c0 + o1 * rOut, o1, u0, w1), skin.Spec);
                double bu = U(bore, 0.5, S), bw = W(bore, 0.5, S);
                T(new Vert(c0 + o0 * rIn, -o0, bu, bw), new Vert(c0 + o1 * rIn, -o1, bu, bw), new Vert(c1 + o1 * rIn, -o1, bu, bw), 0);
                T(new Vert(c0 + o0 * rIn, -o0, bu, bw), new Vert(c1 + o1 * rIn, -o1, bu, bw), new Vert(c1 + o0 * rIn, -o0, bu, bw), 0);
                V fx = new V(1, 0, 0);
                T(new Vert(c1 + o0 * rIn, fx, u1, w0), new Vert(c1 + o1 * rIn, fx, u1, w1), new Vert(c1 + o1 * rOut, fx, u1, w1), skin.Spec);
                T(new Vert(c1 + o0 * rIn, fx, u1, w0), new Vert(c1 + o1 * rOut, fx, u1, w1), new Vert(c1 + o0 * rOut, fx, u1, w0), skin.Spec);
                T(new Vert(c0 + o0 * rIn, -fx, u0, w0), new Vert(c0 + o0 * rOut, -fx, u0, w0), new Vert(c0 + o1 * rOut, -fx, u0, w1), skin.Spec);
                T(new Vert(c0 + o0 * rIn, -fx, u0, w0), new Vert(c0 + o1 * rOut, -fx, u0, w1), new Vert(c0 + o1 * rIn, -fx, u0, w1), skin.Spec);
            }
            PaintLathe(reg, skin, x0, len, rOut);
            PaintSolid(bore, V.Hex("141516"));
        }

        /// <summary>Axis-aligned box from centre and half sizes; every face uses the same panel texture.</summary>
        public void Box(Skin skin, V c, V h)
        {
            double big = Math.Max(h.X, Math.Max(h.Y, h.Z)) * 2;
            var reg = Region(skin, big, big);
            int S = regSize;
            void Face(V o, V du, V dv)
            {
                V n = du.Cross(dv).N;
                double lu = du.Len * 2 / big, lv = dv.Len * 2 / big;
                Vert P(int su, int sv) => new Vert(c + o + du * su + dv * sv, n, U(reg, 0.5 + 0.5 * su * lu, S), W(reg, 0.5 + 0.5 * sv * lv, S));
                T(P(-1, -1), P(1, -1), P(1, 1), skin.Spec); T(P(-1, -1), P(1, 1), P(-1, 1), skin.Spec);
            }
            V X = new V(h.X, 0, 0), Y = new V(0, h.Y, 0), Z = new V(0, 0, h.Z);
            Face(Z, X, Y); Face(-Z, Y, X); Face(Y, Z, X); Face(-Y, X, Z); Face(X, Y, Z); Face(-X, Z, Y);
            PaintPanel(reg, skin);
        }

        // ------------------------------------------------------------------ painting
        //
        // Every texel is base colour x shade + bare metal x wear, then a stencil laid over it. The base colour
        // comes from a named palette slot, so with Layered on the layers are kept and Recompose() repaints
        // the atlas for new slot colours without painting again.

        /// <summary>Keep the paint layers (base slot, shade, wear, stencil) so colours can be swapped by Recompose().</summary>
        public static bool Layered;
        private static readonly V Bare = new V(0.62, 0.62, 0.6);
        private readonly List<string> slots = new();
        private short[] lId; private float[] lShade, lWear, lStA; private V[] lStCol;

        private short SlotIndex(string slot)
        {
            int i = slots.IndexOf(slot);
            if (i < 0) { slots.Add(slot); i = slots.Count - 1; }
            return (short)i;
        }

        private void EnsureLayers()
        {
            if (lId != null) return;
            int n = Atlas.W * Atlas.H;
            lId = new short[n]; lShade = new float[n]; lWear = new float[n]; lStA = new float[n]; lStCol = new V[n];
            for (int i = 0; i < n; i++) lId[i] = -1;
        }

        // ------------------------------------------------------------------ surface maps
        //
        // Painted with the colour: per texel a height (relief: seams, rivets, band edges, stencil paint, cloth
        // weave, paint grain; in texel units) and the surface's metalness and smoothness. The mod turns these
        // into a normal map and a mask map (metal in red, smoothness in alpha).

        /// <summary>Relief per texel (texel units; 0 = flat), metalness 0-1 and smoothness 0-1; null until painted.</summary>
        public float[] HeightMap, MetalMap, SmoothMap;
        private Skin cur;

        private void EnsureMaps()
        {
            if (HeightMap != null) return;
            int n = Atlas.W * Atlas.H;
            HeightMap = new float[n]; MetalMap = new float[n]; SmoothMap = new float[n];
            for (int i = 0; i < n; i++) SmoothMap[i] = 0.3f;
        }

        /// <summary>The bare surface of a palette slot: metalness and smoothness (paint is not metal).</summary>
        public static (double Metal, double Smooth) Surface(string slot) => slot switch
        {
            "rod" => (1.0, 0.5),     // machined steel
            "brass" => (1.0, 0.55),
            "band" => (1.0, 0.42),   // gilding metal driving band
            "fuze" => (0.9, 0.42),   // aluminium
            "plug" => (0.85, 0.35),
            "armour" => (0.85, 0.38), // machined steel (AP bodies, rod sabots)
            "cap" => (0.3, 0.46),    // thin enamel over steel
            "gold" => (0.55, 0.42),
            "cloth" => (0.0, 0.08),
            "board" => (0.0, 0.24),  // combustible case: felted board
            "igniter" => (0.0, 0.12),
            "tracer" => (0.0, 0.25),
            "black" => (0.0, 0.48),  // rubber, enamel
            _ => (0.0, 0.5),         // semi-gloss enamel paint
        };

        private void Put(int x, int y, string slot, double shade, double wear, double height = 0)
        {
            int i = y * Atlas.W + x;
            Atlas.Px[i] = Palette.Get(slot) * shade + Bare * wear;
            EnsureMaps();
            var (metal, smooth) = Surface(slot);
            if (cur != null && cur.Spec > 0.26 && cur.Spec < 0.8) smooth = Math.Max(smooth, cur.Spec); // Glossy(): a polished part
            if (wear > 0) { double t = Math.Clamp(wear * 2.5, 0, 1); metal += (1 - metal) * t; smooth += (0.42 - smooth) * t; height -= 0.35 * t; } // chipped to bare steel
            smooth *= Math.Clamp(0.6 + 0.4 * shade, 0.7, 1.0); // grime dulls a little (mostly it darkens)
            if (slot == "cloth" || slot == "igniter")
            {
                // Woven cloth: a fine basket weave.
                double wx = Math.Sin(x * Math.PI / 1.5), wy = Math.Sin(y * Math.PI / 1.5);
                height += 0.35 * (((x / 3 + y / 3) & 1) == 0 ? wx * wx : wy * wy);
            }
            else if (metal > 0.5)
            {
                // Machined metal: fine turning lines around the part (atlas y runs around it), and a little grain.
                height += 0.18 * Math.Sin(x * 2.1 + Tex.Noise(x * 0.05, 0, 517) * 6.0) + (Tex.Noise(x * 0.7, y * 0.7, 913) - 0.5) * 0.12;
            }
            else height += (Tex.Noise(x * 0.9, y * 0.9, 913) - 0.5) * 0.1 + (Tex.Noise(x * 2.2, y * 2.2, 77) - 0.5) * 0.06; // enamel orange-peel, faint
            HeightMap[i] = (float)height; MetalMap[i] = (float)metal; SmoothMap[i] = (float)smooth;
            if (!Layered) return;
            EnsureLayers();
            lId[i] = SlotIndex(slot); lShade[i] = (float)shade; lWear[i] = (float)wear; lStA[i] = 0;
        }

        private void PutStencil(int i, V col, double a)
        {
            Atlas.Px[i] = V.Lerp(Atlas.Px[i], col, a);
            if (HeightMap != null) { HeightMap[i] += 0.15f; MetalMap[i] = 0f; SmoothMap[i] = 0.22f; } // a raised coat of flat stencil paint
            if (!Layered || lId == null) return;
            lStCol[i] = col; lStA[i] = (float)a;
        }

        private void PaintSolid((int X, int Y, int W, int H) r, V c)
        {
            string slot = Palette.Literal(c);
            for (int y = 0; y < r.H; y++) for (int x = 0; x < r.W; x++) Put(r.X + x, r.Y + y, slot, 1, 0);
        }

        /// <summary>Weathering as a multiplier on the base colour: paint noise, grime streaks, specks.</summary>
        private static double Weather(Skin s, double fx, double fy, int sd)
        {
            double n = Tex.Fbm(fx * 6, fy * 6, sd) - 0.5;
            double streak = Tex.Fbm(fx * 1.5, fy * 14, sd + 7);
            double grime = Math.Max(0, streak - 0.55) * 2.2 * s.Grime;
            double k = (1 + n * s.Noise * 2) * (1 - grime);
            double speck = Tex.Hash((int)(fx * 300), (int)(fy * 300), sd + 3);
            if (speck > 0.995) k *= 0.7;
            return k;
        }

        private void PaintLathe((int X, int Y, int W, int H) r, Skin s, double x0, double len, double rad)
        {
            if (Sh(s)) return;
            if (Clay) { PaintSolid(r, ClayCol); return; }
            cur = s;
            int sd = seed++ * 31;
            double circ = Math.PI * 2 * Math.Max(0.05, rad);
            for (int py = 0; py < r.H; py++)
                for (int px = 0; px < r.W; px++)
                {
                    double x = x0 + (px + 0.5) / r.W * len, around = (py + 0.5) / r.H * circ;
                    double k = Weather(s, x, around, sd), h = 0;
                    double pxCal = len / r.W;
                    foreach (var b in s.Bands) // a cut groove at each band edge
                    {
                        double d = Math.Min(Math.Abs(x - b.X0), Math.Abs(x - b.X1)) / pxCal;
                        if (d < 0.8) { k *= 0.75; h -= 1.1; } else if (d < 1.8) h -= 0.45 * (1.8 - d);
                    }
                    foreach (double seam in s.Seams)
                    {
                        double d = Math.Abs(x - seam) / pxCal;
                        if (d < 1.0) { k *= 0.45; h -= 1.2; } else if (d < 2.0) { k *= 1.12; h += 0.25; }
                    }
                    foreach (var (rx, count) in s.Rivets)
                    {
                        double step = circ / count;
                        double dxp = (x - rx) / pxCal, dyp = (around - Math.Round(around / step) * step) / pxCal;
                        double d = Math.Sqrt(dxp * dxp + dyp * dyp);
                        if (d < 2.2) { k *= d < 1.2 ? 1.18 : 0.6; h += d < 1.2 ? 1.2 * Math.Sqrt(1 - d / 1.2 * (d / 1.2)) : -0.3; }
                    }
                    Put(r.X + px, r.Y + py, s.SlotAt(x), k, 0, h);
                }
            // Stencils: text runs along the axis; lines stack around the body.
            foreach (var st in s.Stencils)
            {
                double pxPerCal = r.W / len;
                double glyphPx = st.H / 7 * pxPerCal;                    // one font pixel, in atlas pixels along x
                double aroundPerCal = r.H / circ;
                double glyphPy = st.H / 7 * aroundPerCal;
                double lineGap = glyphPy * 9;
                double centrePy = st.AngleDeg / 360.0 * r.H;
                for (int li = 0; li < st.Lines.Length; li++)
                {
                    string text = st.Lines[li];
                    double top = centrePy - st.Lines.Length * lineGap * 0.5 + li * lineGap;
                    double left = (st.X - x0) * pxPerCal;
                    for (int ci = 0; ci < text.Length; ci++)
                        for (int gr = 0; gr < 7; gr++)
                            for (int gc = 0; gc < 5; gc++)
                            {
                                if (!Font.On(text[ci], gr, gc)) continue;
                                // read from the tail end towards the nose as seen from the viewer's side: run the text towards -x
                                double gx = left + (text.Length * 6 - (ci * 6 + gc) - 1) * glyphPx, gy = top + gr * glyphPy;
                                for (int yy = (int)Math.Floor(gy); yy < (int)Math.Ceiling(gy + glyphPy); yy++)
                                    for (int xx = (int)Math.Floor(gx); xx < (int)Math.Ceiling(gx + glyphPx); xx++)
                                    {
                                        int wy = ((yy % r.H) + r.H) % r.H;
                                        if (xx < 0 || xx >= r.W) continue;
                                        // worn paint: a few letter pixels are missing
                                        if (Tex.Hash(xx, wy, 77) < 0.08) continue;
                                        PutStencil((r.Y + wy) * Atlas.W + r.X + xx, st.Col, 0.85);
                                    }
                            }
                }
            }
            // Labels: each line runs round the body; the first line's top at st.X, the rest stacked towards the base.
            foreach (var st in s.Labels)
            {
                double g = st.H / 7, pxPerCal = r.W / len, aroundPerCal = r.H / circ;
                double centre = st.AngleDeg / 360.0 * r.H;
                for (int li = 0; li < st.Lines.Length; li++)
                {
                    string text = st.Lines[li];
                    double xTop = st.X - li * g * 10;
                    double width = (text.Length * 6 - 1) * g;
                    for (int ci = 0; ci < text.Length; ci++)
                        for (int gr = 0; gr < 7; gr++)
                            for (int gc = 0; gc < 5; gc++)
                            {
                                if (!Font.On(text[ci], gr, gc)) continue;
                                double ax = (xTop - (gr + 1) * g - x0) * pxPerCal;
                                double ay = centre + ((ci * 6 + gc) * g - width * 0.5) * aroundPerCal;
                                for (int yy = (int)Math.Floor(ay); yy < (int)Math.Ceiling(ay + g * aroundPerCal); yy++)
                                    for (int xx = (int)Math.Floor(ax); xx < (int)Math.Ceiling(ax + g * pxPerCal); xx++)
                                    {
                                        int wy = ((yy % r.H) + r.H) % r.H;
                                        if (xx < 0 || xx >= r.W) continue;
                                        if (Tex.Hash(xx, wy, 77) < 0.08) continue;
                                        PutStencil((r.Y + wy) * Atlas.W + r.X + xx, st.Col, 0.85);
                                    }
                            }
                }
            }
        }

        private void PaintFlat(
(int X, int Y, int W, int H) r, Skin s, (double X, double Y)[] shape, double minX, double w, double h, bool rootRivets)
        {
            if (Sh(s)) return;
            if (Clay) { PaintSolid(r, ClayCol); return; }
            cur = s;
            int sd = seed++ * 31;
            double pxCal = w / r.W;
            for (int py = 0; py < r.H; py++)
                for (int px = 0; px < r.W; px++)
                {
                    double x = minX + (px + 0.5) / r.W * w, y = (py + 0.5) / r.H * h;
                    double k = Weather(s, x, y, sd), wear = 0;
                    double edge = double.MaxValue;
                    for (int i = 0; i < shape.Length; i++)
                        edge = Math.Min(edge, SegDist(x, y, shape[i], shape[(i + 1) % shape.Length]) / pxCal);
                    if (s.EdgeWear && edge < 3.0 && edge > 0.8) { double t = s.Wear * (1 - edge / 3.0); k *= 1 - t; wear = t; }
                    double f = 1, hgt = 0;
                    if (edge < 0.8) { f *= 0.6; hgt -= 0.5; } // rounded edge
                    if (rootRivets && s.FinRivets && Math.Abs(y / pxCal - 5) < 2.2)
                    {
                        double dx = (x / pxCal) % 12 - 6;
                        double d = Math.Sqrt(dx * dx + Math.Pow(y / pxCal - 5, 2));
                        if (d < 2.0) { f *= d < 1.1 ? 1.2 : 0.6; hgt += d < 1.1 ? 1.1 * Math.Sqrt(1 - d / 1.1 * (d / 1.1)) : -0.3; }
                    }
                    if (rootRivets && s.FinRivets && Math.Abs(y - h * 0.55) < pxCal * 0.7) { f *= 0.7; hgt -= 0.7; } // panel line across the fin
                    Put(r.X + px, r.Y + py, s.Slot, k * f, wear * f, hgt);
                }
        }

        private void PaintPanel((int X, int Y, int W, int H) r, Skin s)
        {
            if (Sh(s)) return;
            if (Clay) { PaintSolid(r, ClayCol); return; }
            cur = s;
            int sd = seed++ * 31;
            for (int py = 0; py < r.H; py++)
                for (int px = 0; px < r.W; px++)
                {
                    double fx = (px + 0.5) / r.W, fy = (py + 0.5) / r.H;
                    double k = Weather(s, fx * 3, fy * 3, sd), wear = 0, f = 1, hgt = 0;
                    int e = Math.Min(Math.Min(px, py), Math.Min(r.W - 1 - px, r.H - 1 - py));
                    if (e < 2) { f *= 0.55; hgt -= 0.5; }
                    else if (e < 4 && s.EdgeWear) { double t = s.Wear * 0.6; k *= 1 - t; wear = t; }
                    if (s.FinRivets)
                    {
                        int m = 7;
                        foreach (var (cx, cy) in new[] { (m, m), (r.W - 1 - m, m), (m, r.H - 1 - m), (r.W - 1 - m, r.H - 1 - m) })
                        {
                            double d = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
                            if (d < 2.2) { f *= d < 1.2 ? 1.2 : 0.6; hgt += d < 1.2 ? 1.2 * Math.Sqrt(1 - d / 1.2 * (d / 1.2)) : -0.3; }
                        }
                    }
                    Put(r.X + px, r.Y + py, s.Slot, k * f, wear * f, hgt);
                }
        }

        // ------------------------------------------------------------------ layers

        /// <summary>Repaint the atlas from the kept layers with the palette's current slot colours (needs Layered).</summary>
        public void Recompose()
        {
            if (lId == null) return;
            var cols = new V[slots.Count];
            for (int i = 0; i < cols.Length; i++) cols[i] = Palette.Get(slots[i]);
            for (int i = 0; i < lId.Length; i++)
            {
                if (lId[i] < 0) continue;
                V c = cols[lId[i]] * lShade[i] + Bare * lWear[i];
                if (lStA[i] > 0) c = V.Lerp(c, lStCol[i], lStA[i]);
                Atlas.Px[i] = c;
            }
        }

        /// <summary>
        /// The used part of one layer as an image: "base" (flat slot colours), "detail" (shade and wear on
        /// mid-grey, as the multiply/add overlay) or "stencil" (markings over black).
        /// </summary>
        public Image LayerImage(string layer)
        {
            int h = UsedHeight, w = Atlas.W;
            var img = new Image(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * Atlas.W + x;
                    V c = Atlas.Px[i];
                    if (lId != null && lId[i] >= 0)
                        c = layer switch
                        {
                            "base" => Palette.Get(slots[lId[i]]),
                            "detail" => new V(0.5, 0.5, 0.5) * lShade[i] + Bare * lWear[i],
                            "stencil" => lStCol[i] * lStA[i],
                            _ => c,
                        };
                    img.Px[y * w + x] = c;
                }
            return img;
        }

        /// <summary>The palette slots this mesh paints with.</summary>
        public IReadOnlyList<string> Slots => slots;

        private static double SegDist(double x, double y, (double X, double Y) a, (double X, double Y) b)
        {
            double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - a.X) * vx + (y - a.Y) * vy) / l2, 0, 1);
            double dx = x - (a.X + t * vx), dy = y - (a.Y + t * vy);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Tangent-space normal (x along the atlas row, y down the rows, z out), from the relief by central
        /// differences; strength scales the slopes. Flat where nothing was painted.
        /// </summary>
        public V NormalAt(int x, int y, double strength = 0.5)
        {
            if (HeightMap == null) return new V(0, 0, 1);
            int w = Atlas.W, h = Atlas.H;
            float H(int xx, int yy) => HeightMap[Math.Clamp(yy, 0, h - 1) * w + Math.Clamp(xx, 0, w - 1)];
            double dx = (H(x + 1, y) - H(x - 1, y)) * 0.5 * strength, dy = (H(x, y + 1) - H(x, y - 1)) * 0.5 * strength;
            return new V(-dx, -dy, 1).N;
        }

        /// <summary>Review images of the surface maps (used part): "normal" (as a normal map shows) or "mask" (metal red, smoothness grey).</summary>
        public Image MapImage(string which)
        {
            int h = UsedHeight, w = Atlas.W;
            var img = new Image(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * Atlas.W + x;
                    if (which == "normal") { var n = NormalAt(x, y); img.Px[y * w + x] = new V(n.X * 0.5 + 0.5, n.Y * 0.5 + 0.5, n.Z * 0.5 + 0.5); }
                    else
                    {
                        double s = SmoothMap?[i] ?? 0.3, m = MetalMap?[i] ?? 0;
                        img.Px[y * w + x] = new V(s * (1 - m) + m, s * (1 - m) + m * 0.35, s * (1 - m) + m * 0.2);
                    }
                }
            return img;
        }

        /// <summary>The used part of the atlas (for the texture sheet).</summary>
        public Image UsedAtlas()
        {
            int h = UsedHeight, w = Atlas.W;
            var img = new Image(w, h);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) img.Px[y * w + x] = Atlas.Px[y * Atlas.W + x];
            return img;
        }
    }

    /// <summary>Hash-based value noise.</summary>
    public static class Tex
    {
        public static double Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216.0;
            }
        }

        private static double Smooth(double t) => t * t * (3 - 2 * t);

        public static double Noise(double x, double y, int s)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double fx = Smooth(x - xi), fy = Smooth(y - yi);
            double a = Hash(xi, yi, s), b = Hash(xi + 1, yi, s), c = Hash(xi, yi + 1, s), d = Hash(xi + 1, yi + 1, s);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        public static double Fbm(double x, double y, int s)
        {
            double sum = 0, amp = 0.5, tot = 0;
            for (int o = 0; o < 4; o++) { sum += Noise(x, y, s + o * 101) * amp; tot += amp; x *= 2.03; y *= 2.03; amp *= 0.5; }
            return sum / tot;
        }
    }
}
