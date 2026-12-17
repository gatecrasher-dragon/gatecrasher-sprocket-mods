using System;
using System.IO;
using System.Linq;

/// <summary>Coarse figures of a folder of guide sounds, per bank: length, decay, brightness, bass share. No samples are kept.</summary>
static class Measure
{
    static readonly float[] Mu = BuildMu();
    static float[] BuildMu()
    {
        var t = new float[256];
        for (int i = 0; i < 256; i++)
        {
            int u = ~i & 0xFF, sign = u & 0x80, e = (u >> 4) & 7, m = u & 0x0F;
            int s = (((m << 3) + 0x84) << e) - 0x84;
            t[i] = (sign != 0 ? -s : s) / 32768f;
        }
        return t;
    }

    internal static (float[] x, int rate) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        if (path.EndsWith(".ulw", StringComparison.OrdinalIgnoreCase))
        {
            int rate = BitConverter.ToInt32(b, 4), n = BitConverter.ToInt32(b, 8);
            var x = new float[n];
            for (int i = 0; i < n; i++) x[i] = Mu[b[12 + i]];
            return (x, rate);
        }
        // 16-bit WAV
        int p = 12, r = 44100, ch = 1; float[] d = null;
        while (p + 8 <= b.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(b, p, 4); int len = BitConverter.ToInt32(b, p + 4); p += 8;
            if (id == "fmt ") { ch = BitConverter.ToInt16(b, p + 2); r = BitConverter.ToInt32(b, p + 4); }
            else if (id == "data") { int n = len / 2 / ch; d = new float[n]; for (int i = 0; i < n; i++) d[i] = BitConverter.ToInt16(b, p + i * 2 * ch) / 32768f; }
            p += len + (len & 1);
        }
        return (d, r);
    }

    static float Zcr(float[] x, int a, int b, int rate)
    {
        a = Math.Clamp(a, 0, x.Length - 1); b = Math.Clamp(b, a + 1, x.Length);
        int z = 0; for (int i = a + 1; i < b; i++) if ((x[i] >= 0) != (x[i - 1] >= 0)) z++;
        return z * 0.5f * rate / Math.Max(1, b - a); // rough dominant frequency, Hz
    }

    static float Band(float[] x, int rate, float cut)
    {
        double a = Math.Exp(-2 * Math.PI * cut / rate), y = 0, lo = 0, all = 0;
        foreach (var s in x) { y = a * y + (1 - a) * s; lo += y * y; all += s * s; }
        return (float)(lo / Math.Max(1e-12, all));
    }

    internal static void Run(string dir)
    {
        var groups = Directory.GetFiles(dir).Where(f => f.EndsWith(".ulw") || f.EndsWith(".wav"))
            .GroupBy(f => System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(f), @"_\d+$", "")).OrderBy(g => g.Key);
        Console.WriteLine("bank                 n   len    atk    t-20   t-40   peak  rms    f0-50ms f.2-.5s  <150Hz <600Hz");
        foreach (var g in groups)
        {
            var rows = g.Select(f =>
            {
                var (x, rate) = Read(f);
                int win = rate / 200; var env = new float[x.Length / win + 1];
                for (int i = 0; i < x.Length; i++) env[i / win] = Math.Max(env[i / win], Math.Abs(x[i]));
                float peak = env.Max(); int ip = Array.IndexOf(env, peak);
                int a10 = Array.FindIndex(env, e => e >= 0.1f * peak);
                int Last(float lv) { for (int i = env.Length - 1; i >= 0; i--) if (env[i] >= lv * peak) return i; return 0; }
                float rms = (float)Math.Sqrt(x.Sum(s => (double)s * s) / x.Length);
                int on = a10 * win;
                return new[] { x.Length / (float)rate, (ip - a10) * win / (float)rate, (Last(0.1f) - ip) * win / (float)rate, (Last(0.01f) - ip) * win / (float)rate,
                               peak, rms, Zcr(x, on, on + rate / 20, rate), Zcr(x, on + rate / 5, on + rate / 2, rate), Band(x, rate, 150f), Band(x, rate, 600f) };
            }).ToArray();
            var m = Enumerable.Range(0, 10).Select(i => rows.Average(r => r[i])).ToArray();
            Console.WriteLine($"{g.Key,-20} {rows.Length}  {m[0],5:0.00}  {m[1],5:0.000}  {m[2],5:0.00}  {m[3],5:0.00}  {m[4],4:0.00}  {m[5],5:0.000}  {m[6],6:0}  {m[7],6:0}   {m[8],5:0.00}  {m[9],5:0.00}   len {rows.Min(r => r[0]):0.00}-{rows.Max(r => r[0]):0.00}");
        }
    }
}
