// clipdump <Sprocket_Data dir> [outDir [name filter substrings...]]
// Lists every AudioClip in the sharedassets files (name, channels, rate, seconds, bank) and, with outDir, writes the
// PCM16 ones whose name contains a filter (or all) as WAV. AudioClips are found by their m_Resource source string.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class P
{
    static int Main(string[] a)
    {
        string dir = a[0], outDir = a.Length > 1 ? a[1] : null;
        var filters = new List<string>();
        for (int i = 2; i < a.Length; i++) filters.Add(a[i].ToLowerInvariant());
        if (outDir != null) Directory.CreateDirectory(outDir);
        foreach (var res in Directory.GetFiles(dir, "*.resource"))
        {
            string resName = Path.GetFileName(res), assets = Path.Combine(dir, Path.GetFileNameWithoutExtension(res) + ".assets");
            if (!File.Exists(assets)) assets = Path.Combine(dir, Path.GetFileNameWithoutExtension(res));
            if (!File.Exists(assets)) continue;
            byte[] d = File.ReadAllBytes(assets), key = Encoding.ASCII.GetBytes(resName);
            using var rf = File.OpenRead(res);
            for (int p = 0; p + key.Length < d.Length; p++)
            {
                bool hit = true;
                for (int k = 0; k < key.Length; k++) if (d[p + k] != key[k]) { hit = false; break; }
                if (!hit || p < 40 || BitConverter.ToInt32(d, p - 4) != key.Length) continue;
                int after = p + ((key.Length + 3) & ~3);
                if (after + 16 > d.Length) continue;
                long off = BitConverter.ToInt64(d, after), size = BitConverter.ToInt64(d, after + 8);
                int f = p - 4 - 32;   // loadType, channels, frequency, bits, length, flags, subsound, flags
                int ch = BitConverter.ToInt32(d, f + 4), hz = BitConverter.ToInt32(d, f + 8);
                float secs = BitConverter.ToSingle(d, f + 16);
                if (ch < 1 || ch > 8 || hz < 4000 || hz > 192000) continue;
                string name = null;
                for (int len = 1; len <= 120 && name == null; len++)
                {
                    int s = f - ((len + 3) & ~3);
                    if (s - 4 < 0 || BitConverter.ToInt32(d, s - 4) != len) continue;
                    bool ok = true;
                    for (int k = 0; k < len; k++) if (d[s + k] < 32 || d[s + k] > 126) { ok = false; break; }
                    if (ok) name = Encoding.ASCII.GetString(d, s, len);
                }
                if (name == null) continue;
                Console.WriteLine($"{name}\t{ch}ch\t{hz}Hz\t{secs:F2}s\t{resName}@{off}+{size}");
                if (outDir == null) continue;
                bool want = filters.Count == 0;
                foreach (var fl in filters) if (name.ToLowerInvariant().Contains(fl)) want = true;
                if (!want) continue;
                var b = new byte[size];
                rf.Position = off; rf.ReadExactly(b, 0, (int)size);
                if (b[0] != 'F' || b[1] != 'S' || b[2] != 'B' || b[3] != '5') { Console.WriteLine("  not FSB5"); continue; }
                int ver = BitConverter.ToInt32(b, 4), shSize = BitConverter.ToInt32(b, 12), ntSize = BitConverter.ToInt32(b, 16), dataSize = BitConverter.ToInt32(b, 20), mode = BitConverter.ToInt32(b, 24);
                if (mode != 2) { Console.WriteLine($"  mode {mode}, not PCM16: skipped"); continue; }
                int start = (ver == 0 ? 64 : 60) + shSize + ntSize;
                dataSize = Math.Min(dataSize, b.Length - start);
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                string path = Path.Combine(outDir, name + ".wav");
                for (int n = 2; File.Exists(path); n++) path = Path.Combine(outDir, name + "_" + n + ".wav");
                using var w = new BinaryWriter(File.Create(path));
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + dataSize); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
                w.Write((short)1); w.Write((short)ch); w.Write(hz); w.Write(hz * ch * 2); w.Write((short)(ch * 2)); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(dataSize); w.Write(b, start, dataSize);
            }
        }
        return 0;
    }
}
