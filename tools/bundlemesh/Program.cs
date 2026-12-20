// Reads meshes out of Sprocket's Addressables bundles (UnityFS, LZ4) and writes them as OBJ, for reference while
// modelling. Usage: bundlemesh <out folder> <bundle> [bundle...]. Handles plain (uncompressed) meshes with their
// vertex data inline or in the bundle's .resS; blend shapes and bones must be empty.
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

static class P
{
    static void Main(string[] a)
    {
        Directory.CreateDirectory(a[0]);
        foreach (var path in a.Skip(1))
        {
            try { Bundle(path, a[0]); }
            catch (Exception e) { Console.WriteLine($"{Path.GetFileName(path)}: {e.Message}"); }
        }
    }

    // ---- UnityFS --------------------------------------------------------------------------------------------
    static void Bundle(string path, string outDir)
    {
        var b = File.ReadAllBytes(path);
        int p = 0;
        string sig = CStr(b, ref p);
        if (sig != "UnityFS") throw new Exception("not UnityFS");
        uint ver = BE32(b, ref p); CStr(b, ref p); CStr(b, ref p);
        p += 8; // size
        int cInfo = (int)BE32(b, ref p), uInfo = (int)BE32(b, ref p);
        uint flags = BE32(b, ref p);
        if (ver >= 7) p = Align(p, 16);
        if ((flags & 0x80) != 0) throw new Exception("block info at end not handled");
        var info = Decomp(b, p, cInfo, uInfo, (int)(flags & 0x3F));
        p += cInfo;
        if ((flags & 0x200) != 0) p = Align(p, 16);
        int q = 16;
        int blocks = (int)BE32(info, ref q);
        using var data = new MemoryStream();
        for (int i = 0; i < blocks; i++)
        {
            int us = (int)BE32(info, ref q), cs = (int)BE32(info, ref q);
            int bf = (info[q] << 8) | info[q + 1]; q += 2;
            data.Write(Decomp(b, p, cs, us, bf & 0x3F));
            p += cs;
        }
        var all = data.ToArray();
        int nodes = (int)BE32(info, ref q);
        var files = new Dictionary<string, byte[]>();
        for (int i = 0; i < nodes; i++)
        {
            long off = BE64(info, ref q), size = BE64(info, ref q); BE32(info, ref q);
            string name = CStr(info, ref q);
            files[name] = all[(int)off..(int)(off + size)];
        }
        foreach (var kv in files)
            if (!kv.Key.EndsWith(".resS") && !kv.Key.EndsWith(".resource"))
                Serialized(kv.Value, files, outDir);
    }

    static byte[] Decomp(byte[] src, int so, int cs, int us, int kind)
    {
        if (kind == 0) return src[so..(so + cs)];
        if (kind != 2 && kind != 3) throw new Exception("compression " + kind);
        var d = new byte[us];
        int s = so, e = so + cs, o = 0;
        while (s < e)
        {
            int tok = src[s++];
            int lit = tok >> 4;
            if (lit == 15) { int x; do { x = src[s++]; lit += x; } while (x == 255); }
            Buffer.BlockCopy(src, s, d, o, lit); s += lit; o += lit;
            if (s >= e) break;
            int off = src[s] | (src[s + 1] << 8); s += 2;
            int ml = tok & 15;
            if (ml == 15) { int x; do { x = src[s++]; ml += x; } while (x == 255); }
            ml += 4;
            for (int i = 0; i < ml; i++, o++) d[o] = d[o - off];
        }
        return d;
    }

    // ---- serialized file -----------------------------------------------------------------------------------
    static void Serialized(byte[] f, Dictionary<string, byte[]> files, string outDir)
    {
        int p = 8;
        uint version = BE32(f, ref p);
        p = 16;
        bool be = f[p] != 0; p += 4;
        long dataOffset;
        if (version >= 22) { p += 4; p += 8; dataOffset = BE64(f, ref p); p += 8; }
        else throw new Exception("serialized version " + version);
        CStr(f, ref p);
        p += 4; // platform
        bool tt = f[p++] != 0;
        int typeCount = I32(f, ref p);
        var classes = new int[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            int cls = I32(f, ref p); p += 1; p += 2;
            classes[i] = cls;
            if (cls == 114) p += 16;
            p += 16;
            if (tt)
            {
                int nodes = I32(f, ref p), strSize = I32(f, ref p);
                p += nodes * 32 + strSize;
                if (version >= 21) { int deps = I32(f, ref p); p += deps * 4; }
            }
        }
        int objCount = I32(f, ref p);
        for (int i = 0; i < objCount; i++)
        {
            p = Align(p, 4);
            p += 8; // path id
            long start = I64(f, ref p);
            int size = I32(f, ref p);
            int type = I32(f, ref p);
            var o = f[(int)(dataOffset + start)..(int)(dataOffset + start + size)];
            if (Environment.GetEnvironmentVariable("BM_LIST") == "1")
            {
                int q0 = 0; string nm = classes[type] is 28 or 21 or 43 or 48 ? AStr(o, ref q0) : "";
                Console.WriteLine($"  class {classes[type]} size {size} {nm}");
                if (classes[type] == 28) Tex(o, q0, nm, files, outDir);
                if (classes[type] == 28) { var sbx = new StringBuilder(); for (int z = q0; z < Math.Min(q0 + 120, o.Length); z += 4) sbx.Append(BitConverter.ToInt32(o, z)).Append(' '); Console.WriteLine("    " + sbx); }
                continue;
            }
            if (classes[type] != 43) continue;
            Mesh(o, files, outDir);
        }
    }

    // ---- Mesh (class 43), Unity 6 layout ------------------------------------------------------------------
    static void Mesh(byte[] d, Dictionary<string, byte[]> files, string outDir)
    {
        int p = 0;
        string name = AStr(d, ref p);
        int sm = I32(d, ref p);
        var subs = new List<(int first, int count, int baseV)>();
        for (int i = 0; i < sm; i++)
        {
            int first = I32(d, ref p), count = I32(d, ref p); p += 4; int bv = I32(d, ref p); p += 8 + 24;
            subs.Add((first, count, bv));
        }
        // Blend shapes (vertices, shapes, channels, full weights), bind poses, bone hashes, root hash, bone AABBs,
        // variable bone weights: all empty in these parts.
        for (int i = 0; i < 9; i++) if (I32(d, ref p) != 0 && i != 6) throw new Exception(name + ": skinned or blend shapes");
        byte comp = d[p]; p += 4;
        if (comp != 0) throw new Exception(name + ": compressed mesh");
        int idxFormat = I32(d, ref p);
        int ibLen = I32(d, ref p);
        var ib = d[p..(p + ibLen)]; p = Align(p + ibLen, 4);
        int vCount = I32(d, ref p);
        int chN = I32(d, ref p);
        var ch = new (int stream, int offset, int format, int dim)[chN];
        for (int i = 0; i < chN; i++) { ch[i] = (d[p], d[p + 1], d[p + 2], d[p + 3] & 0xF); p += 4; }
        int vdLen = I32(d, ref p);
        byte[] vd = d[p..(p + vdLen)]; p = Align(p + vdLen, 4);
        if (vdLen == 0)
        {
            // Stream data at the end of the object: offset u64, size u32, path.
            int t = d.Length;
            // Find it from the end: path string is last.
            vd = StreamData(d, files, name);
        }
        // Stream strides.
        int streams = ch.Max(c => c.stream) + 1;
        var stride = new int[streams];
        foreach (var c in ch) if (c.dim > 0) stride[c.stream] += Size(c.format) * c.dim;
        var sOff = new int[streams];
        int acc = 0;
        for (int s = 0; s < streams; s++) { sOff[s] = acc; acc = Align(acc + stride[s] * vCount, 16); }
        Vector3 Get(int channel, int v)
        {
            var c = ch[channel];
            int o = sOff[c.stream] + v * stride[c.stream] + c.offset;
            float F(int k) => c.format switch
            {
                0 => BitConverter.ToSingle(vd, o + k * 4),
                1 => (float)BitConverter.ToHalf(vd, o + k * 2),
                2 => vd[o + k] / 255f,
                3 => (sbyte)vd[o + k] / 127f,
                4 => BitConverter.ToUInt16(vd, o + k * 2) / 65535f,
                5 => BitConverter.ToInt16(vd, o + k * 2) / 32767f,
                _ => 0f,
            };
            return new Vector3(F(0), c.dim > 1 ? F(1) : 0f, c.dim > 2 ? F(2) : 0f);
        }
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (int v = 0; v < vCount; v++) { var q = Get(0, v); lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); sb.AppendLine(string.Format(ci, "v {0} {1} {2}", q.X, q.Y, q.Z)); }
        bool hasN = chN > 1 && ch[1].dim > 0;
        if (hasN) for (int v = 0; v < vCount; v++) { var q = Get(1, v); sb.AppendLine(string.Format(ci, "vn {0} {1} {2}", q.X, q.Y, q.Z)); }
        int tris = 0;
        for (int s = 0; s < subs.Count; s++)
        {
            sb.AppendLine("g sub" + s);
            var (first, count, bv) = subs[s];
            int isz = idxFormat == 0 ? 2 : 4;
            for (int i = 0; i + 2 < count; i += 3)
            {
                int Ix(int k) => (isz == 2 ? BitConverter.ToUInt16(ib, first + k * 2) : BitConverter.ToInt32(ib, first + k * 4)) + bv + 1;
                int a = Ix(i), b2 = Ix(i + 1), c2 = Ix(i + 2);
                sb.AppendLine(hasN ? $"f {a}//{a} {b2}//{b2} {c2}//{c2}" : $"f {a} {b2} {c2}");
                tris++;
            }
        }
        sb.Insert(0, string.Format(ci, "# {0}: {1} verts, {2} tris, bounds {3:F4} {4:F4} {5:F4} .. {6:F4} {7:F4} {8:F4}\n", name, vCount, tris, lo.X, lo.Y, lo.Z, hi.X, hi.Y, hi.Z));
        File.WriteAllText(Path.Combine(outDir, name + ".obj"), sb.ToString());
        Console.WriteLine($"{name}: {vCount} verts, {tris} tris, size {hi.X - lo.X:F3} x {hi.Y - lo.Y:F3} x {hi.Z - lo.Z:F3} (min {lo.X:F3} {lo.Y:F3} {lo.Z:F3})");
    }

    // Texture2D: DXT1 (10) or DXT5 (12) mip 0 from the stream data, as a BMP (BGRA, bottom row first as stored).
    static void Tex(byte[] o, int q, string name, Dictionary<string, byte[]> files, string outDir)
    {
        int w = BitConverter.ToInt32(o, q + 4), h = BitConverter.ToInt32(o, q + 8), fmt = BitConverter.ToInt32(o, q + 20);
        if (fmt != 10 && fmt != 12) return;
        var px = StreamData(o, files, name);
        int bs = fmt == 10 ? 8 : 16;
        var rgba = new byte[w * h * 4];
        int bi = 0;
        for (int by = 0; by < h / 4; by++)
            for (int bx = 0; bx < w / 4; bx++, bi += bs)
            {
                int c = bi + (fmt == 12 ? 8 : 0);
                ushort c0 = BitConverter.ToUInt16(px, c), c1 = BitConverter.ToUInt16(px, c + 2);
                uint bits = BitConverter.ToUInt32(px, c + 4);
                var col = new int[4, 3];
                void Rgb(int i, ushort v) { col[i, 0] = (v >> 11) * 255 / 31; col[i, 1] = ((v >> 5) & 63) * 255 / 63; col[i, 2] = (v & 31) * 255 / 31; }
                Rgb(0, c0); Rgb(1, c1);
                for (int k = 0; k < 3; k++)
                {
                    if (c0 > c1 || fmt == 12) { col[2, k] = (2 * col[0, k] + col[1, k]) / 3; col[3, k] = (col[0, k] + 2 * col[1, k]) / 3; }
                    else { col[2, k] = (col[0, k] + col[1, k]) / 2; col[3, k] = 0; }
                }
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int sel = (int)((bits >> (2 * (4 * y + x))) & 3);
                        int d = 4 * ((by * 4 + y) * w + bx * 4 + x);
                        rgba[d] = (byte)col[sel, 0]; rgba[d + 1] = (byte)col[sel, 1]; rgba[d + 2] = (byte)col[sel, 2]; rgba[d + 3] = 255;
                    }
            }
        using var f = File.Create(Path.Combine(outDir, name + ".bmp"));
        var bw = new BinaryWriter(f);
        bw.Write((ushort)0x4D42); bw.Write(54 + rgba.Length); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((ushort)1); bw.Write((ushort)32); bw.Write(0); bw.Write(rgba.Length); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        for (int i = 0; i < rgba.Length; i += 4) { bw.Write(rgba[i + 2]); bw.Write(rgba[i + 1]); bw.Write(rgba[i]); bw.Write(rgba[i + 3]); }
        long sr = 0, sg = 0, sb2 = 0; for (int i = 0; i < rgba.Length; i += 4) { sr += rgba[i]; sg += rgba[i + 1]; sb2 += rgba[i + 2]; }
        int n = rgba.Length / 4;
        Console.WriteLine($"    {name}: {w}x{h} fmt {fmt}, mean rgb {sr / n} {sg / n} {sb2 / n}");
    }

    static byte[] StreamData(byte[] d, Dictionary<string, byte[]> files, string name)
    {
        // Scan from the end for "archive:/" path preceded by its length, offset and size.
        var s = Encoding.ASCII.GetString(d);
        int k = s.LastIndexOf("archive:/", StringComparison.Ordinal);
        if (k < 0) throw new Exception(name + ": no vertex data");
        int len = BitConverter.ToInt32(d, k - 4);
        string path = s.Substring(k, len);
        uint size = BitConverter.ToUInt32(d, k - 8);
        long off = BitConverter.ToInt64(d, k - 16);
        var file = files[Path.GetFileName(path)];
        return file[(int)off..(int)(off + size)];
    }

    static int Size(int fmt) => fmt switch { 0 => 4, 1 => 2, 2 or 3 => 1, 4 or 5 => 2, 6 or 7 => 1, 8 or 9 => 2, _ => 4 };

    // ---- primitives ---------------------------------------------------------------------------------------
    static int Align(int p, int a) => (p + a - 1) / a * a;
    static string CStr(byte[] b, ref int p) { int s = p; while (b[p] != 0) p++; var r = Encoding.UTF8.GetString(b, s, p - s); p++; return r; }
    static string AStr(byte[] b, ref int p) { int n = I32(b, ref p); var r = Encoding.UTF8.GetString(b, p, n); p = Align(p + n, 4); return r; }
    static uint BE32(byte[] b, ref int p) { var v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p)); p += 4; return v; }
    static long BE64(byte[] b, ref int p) { var v = BinaryPrimitives.ReadInt64BigEndian(b.AsSpan(p)); p += 8; return v; }
    static int I32(byte[] b, ref int p) { var v = BitConverter.ToInt32(b, p); p += 4; return v; }
    static long I64(byte[] b, ref int p) { var v = BitConverter.ToInt64(b, p); p += 8; return v; }
}

static class TexDump
{
}
