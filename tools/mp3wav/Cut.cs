using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

/// <summary>cut in.wav start end fade out.wav out.ulw: one take from start to end (s), mono, 44.1 kHz, a 2 ms fade in,
/// a fade out over the last fade seconds, peak at -1 dBFS; written as a wav to listen to and as the mod's ULW1 sound.</summary>
static class Cut
{
    internal static void Run(string inWav, float start, float end, float fade, string outWav, string outUlw)
    {
        const int Rate = 44100;
        using var r = new AudioFileReader(inWav);
        ISampleProvider p = r.WaveFormat.Channels == 2 ? new StereoToMonoSampleProvider(r) { LeftVolume = 0.5f, RightVolume = 0.5f } : r;
        if (p.WaveFormat.SampleRate != Rate) p = new WdlResamplingSampleProvider(p, Rate);
        var all = new List<float>();
        var buf = new float[Rate];
        int n;
        while ((n = p.Read(buf, 0, buf.Length)) > 0) for (int i = 0; i < n; i++) all.Add(buf[i]);
        int a = (int)(start * Rate), b = Math.Min(all.Count, (int)(end * Rate));
        var x = all.GetRange(a, b - a).ToArray();
        int fin = Rate / 500, fout = (int)(fade * Rate);
        for (int i = 0; i < Math.Min(fin, x.Length); i++) x[i] *= (float)i / fin;
        for (int i = 0; i < Math.Min(fout, x.Length); i++) { float t = (float)i / fout; x[x.Length - 1 - i] *= t * t; }
        float peak = 0; foreach (var v in x) peak = Math.Max(peak, Math.Abs(v));
        float g = peak > 0 ? 0.891f / peak : 1f;
        for (int i = 0; i < x.Length; i++) x[i] *= g;
        using (var w = new WaveFileWriter(outWav, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1))) w.WriteSamples(x, 0, x.Length);
        using (var w = new BinaryWriter(File.Create(outUlw)))
        {
            w.Write(new[] { (byte)'U', (byte)'L', (byte)'W', (byte)'1' });
            w.Write(Rate); w.Write(x.Length);
            foreach (var v in x) w.Write(MuLaw(v));
        }
        Console.WriteLine($"{x.Length / (float)Rate:0.000} s, gain {20 * Math.Log10(g):0.0} dB");
    }

    static byte MuLaw(float v)
    {
        int s = (int)(Math.Clamp(v, -1f, 1f) * 32767f), sign = 0;
        if (s < 0) { sign = 0x80; s = -s; }
        if (s > 32635) s = 32635;
        s += 0x84;
        int exp = 7;
        for (int mask = 0x4000; (s & mask) == 0 && exp > 0; exp--, mask >>= 1) { }
        int mant = (s >> (exp + 3)) & 0x0F;
        return (byte)~(sign | (exp << 4) | mant);
    }
}
