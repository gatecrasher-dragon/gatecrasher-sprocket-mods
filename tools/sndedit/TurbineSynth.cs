using System;
using System.IO;
using System.Linq;
using System.Numerics;

/// <summary>
/// Turbine loops built from nothing but sines and shaped noise (no recording goes in): a dominant shaft tone, a
/// gear-mesh pair a few turns above it, two compressor whine pairs high up, a handful of weak accessory tones, and
/// an air rush whose colour rises with speed. Every tone sits on a whole number of turns per loop and the noise is
/// made in the frequency domain, so the loops are seamless.
/// </summary>
static class TurbineSynth
{
    const int Rate = 44100, N = 1 << 18;
    static readonly double Grid = (double)Rate / N;

    // stage: shaft tone Hz, tone level, noise level relative to tones (dB), whine boost (dB), output rms (dB)
    static readonly (string name, double f0, double tone, double noiseDb, double whineDb, double rmsDb)[] Stages =
    {
        ("idle",      70, 0.30,  7, 10, -15.0),
        ("low",      104, 1.00, -1,  0, -13.5),
        ("mid",      150, 1.00, -1,  0, -12.5),
        ("high",     188, 1.00, -1,  1, -12.0),
        ("unstable", 226, 1.00,  0,  2, -11.5),
    };

    // octave centres 63..16k: air rush level per octave (dB), running and idle
    static readonly double[] Oct = { 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    static readonly double[] RunDb = { -28, -17, -12, -9, -7, -12, -16, -20, -25 };
    static readonly double[] IdleDb = { -8, -8, -8, -9, -10, -9, -16, -18, -32 };

    internal static void Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (var s in Stages)
        {
            var rng = new Random(7919 + (int)s.f0);
            var tones = new double[N];
            void Tone(double hz, double amp)
            {
                if (hz > 15000 || hz < 20) return;
                double f = Math.Round(hz / Grid) * Grid, ph = rng.NextDouble() * 2 * Math.PI, w = 2 * Math.PI * f / Rate;
                for (int i = 0; i < N; i++) tones[i] += amp * Math.Sin(w * i + ph);
            }
            void Pair(double hz, double a, double b, double apart) { Tone(hz, a); Tone(hz + apart, b); }
            double wh = Math.Pow(10, s.whineDb / 20);
            Tone(s.f0, s.tone);
            Tone(s.f0 * 0.5, 0.004); Tone(s.f0 * 2, 0.05); Tone(s.f0 * 3, 0.025);
            Pair(s.f0 * 6, 0.17, 0.10, 1.9);                    // gear mesh
            Pair(s.f0 * 18, 0.034 * wh, 0.026 * wh, 3.1);       // compressor whine
            Pair(s.f0 * 23, 0.022 * wh, 0.023 * wh, 3.7);
            Tone(s.f0 * 46, 0.018 * wh);
            foreach (var (r, a) in new[] { (1.19, 0.05), (1.74, 0.07), (2.07, 0.05), (2.62, 0.06), (3.21, 0.05), (4.04, 0.045), (5.02, 0.04), (7.3, 0.03) })
                Pair(s.f0 * r, a, a * 0.8, 1.3 + r * 0.4);      // accessories

            // air rush: shaped noise; the hump rides up with speed
            bool idle = s.name == "idle";
            double shift = idle ? 1 : Math.Pow(s.f0 / 150.0, 0.6);
            var spec = new Complex[N];
            for (int k = 1; k < N / 2; k++)
            {
                double hz = k * Grid; if (hz < 25 || hz > 19000) continue;
                double x = Math.Log2(hz / shift / 63.0), db;
                var t = idle ? IdleDb : RunDb;
                if (x <= 0) db = t[0] + x * 12; else if (x >= 8) db = t[8] + (x - 8) * -18;
                else { int j = (int)x; db = t[j] + (t[j + 1] - t[j]) * (x - j); }
                double mag = Math.Pow(10, (db - 10 * Math.Log10(hz)) / 20), ph = rng.NextDouble() * 2 * Math.PI;
                spec[k] = Complex.FromPolarCoordinates(mag, ph); spec[N - k] = Complex.Conjugate(spec[k]);
            }
            Program.Fft(spec, true);
            var noise = spec.Select(c => c.Real).ToArray();

            // slow breathing on the rush, a little on the tones (whole turns per loop)
            double[] Wander(double depth)
            {
                var m = Enumerable.Repeat(1.0, N).ToArray();
                for (int j = 0; j < 5; j++)
                {
                    double f = Math.Round((0.3 + rng.NextDouble() * 3.2) / Grid) * Grid, ph = rng.NextDouble() * 6.283, a = depth * (0.5 + rng.NextDouble()) / 5;
                    for (int i = 0; i < N; i++) m[i] += a * Math.Sin(2 * Math.PI * f * i / Rate + ph);
                }
                return m;
            }
            var mn = Wander(0.35); var mt = Wander(0.08);
            double rt = Math.Sqrt(tones.Sum(v => v * v) / N), rn = Math.Sqrt(noise.Sum(v => v * v) / N);
            double gn = rt / rn * Math.Pow(10, s.noiseDb / 20);
            var y = new float[N]; double sum = 0;
            for (int i = 0; i < N; i++) { double v = tones[i] * mt[i] + noise[i] * gn * mn[i]; y[i] = (float)v; sum += v * v; }
            double g = Math.Pow(10, s.rmsDb / 20) / Math.Sqrt(sum / N); float peak = 0;
            for (int i = 0; i < N; i++)
            {
                double v = y[i] * g, a = Math.Abs(v);
                if (a > 0.7) v = Math.Sign(v) * (0.7 + 0.28 * Math.Tanh((a - 0.7) / 0.28));   // rare noise peaks eased, never clipped
                y[i] = (float)v; peak = Math.Max(peak, Math.Abs(y[i]));
            }
            string path = Path.Combine(outDir, $"turbine_{s.name}.wav");
            Program.WriteWav(path, new[] { y }, Rate);
            Console.WriteLine($"turbine_{s.name}.wav: shaft {s.f0:F0} Hz, rms {s.rmsDb:F1} dB, peak {peak:F2}");
        }
    }
}
