using System;
using System.IO;
using System.Linq;
using System.Numerics;

/// <summary>
/// Engine loop model, for making new loops in the family of an existing one: a loop is split into the part that
/// repeats every engine cycle (the cycle waveform, by averaging all cycles on top of each other) and the rest
/// (noise: its average spectrum and how its level moves through the cycle). `resynth` rebuilds a loop from that.
/// </summary>
static class Engine
{
    internal sealed class Model
    {
        public int Rate;
        public double Period;        // samples per engine cycle
        public float[] Cycle;        // one cycle, Cycle.Length samples spanning Period
        public float[] NoiseMag;     // residual magnitude per bin of an NFFT frame (linear, per unit white input)
        public float[] PhaseGain;    // residual rms through the cycle (mean square 1)
        public float PeriodicShare;  // share of the loop's energy in the repeating part
    }

    internal const int NF = 2048, NHop = 512, PhaseBins = 64;

    /// <summary>Samples per cycle: the lag with the strongest self-similarity in 12..260 ms, refined over ten cycles.</summary>
    internal static double FindPeriod(float[] x, int rate, double minMs = 12, double maxMs = 260)
    {
        int n = 1; while (n < x.Length * 2) n <<= 1;
        var c = new Complex[n];
        for (int i = 0; i < x.Length; i++) c[i] = x[i];
        Program.Fft(c, false);
        for (int i = 0; i < n; i++) c[i] = c[i].Real * c[i].Real + c[i].Imaginary * c[i].Imaginary;
        Program.Fft(c, true);
        // Unbiased: divide by the overlap length.
        double R(int lag) => c[lag].Real / (x.Length - lag);
        int lo = (int)(minMs * rate / 1000), hi = Math.Min((int)(maxMs * rate / 1000), x.Length / 3);
        double best = double.MinValue;
        for (int l = lo; l <= hi; l++) best = Math.Max(best, R(l));
        int pick = lo;
        for (int l = lo + 1; l < hi; l++)
            if (R(l) >= 0.985 * best && R(l) >= R(l - 1) && R(l) >= R(l + 1)) { pick = l; break; }
        double Refine(int l)
        {
            double a = R(l - 1), b = R(l), d = R(l + 1), den = a - 2 * b + d;
            return l + (Math.Abs(den) < 1e-12 ? 0 : 0.5 * (a - d) / den);
        }
        double p = Refine(pick);
        // Ten cycles on: the same peak, ten times finer.
        for (int k = 2; k <= 10; k++)
        {
            int near = (int)Math.Round(p * k);
            if (near + 3 >= x.Length / 2) break;
            int bl = near;
            for (int l = near - 3; l <= near + 3; l++) if (R(l) > R(bl)) bl = l;
            p = Refine(bl) / k;
        }
        return p;
    }

    private static float At(float[] x, double t)
    {
        int i = (int)Math.Floor(t);
        if (i < 1 || i + 2 >= x.Length) return i >= 0 && i < x.Length ? x[i] : 0f;
        float f = (float)(t - i), a = x[i - 1], b = x[i], c = x[i + 1], d = x[i + 2];
        return b + 0.5f * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));   // Catmull-Rom
    }

    private static float CycleAt(float[] cyc, double phase)
    {
        double t = (phase - Math.Floor(phase)) * cyc.Length;
        int i = (int)t, m = cyc.Length;
        float f = (float)(t - i), a = cyc[(i - 1 + m) % m], b = cyc[i % m], c = cyc[(i + 1) % m], d = cyc[(i + 2) % m];
        return b + 0.5f * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));
    }

    internal static Model Analyse(float[] x, int rate, double period = 0)
    {
        var m = new Model { Rate = rate, Period = period > 0 ? period : FindPeriod(x, rate) };
        int len = (int)Math.Ceiling(m.Period), cycles = (int)((x.Length - 4) / m.Period);
        m.Cycle = new float[len];
        for (int k = 0; k < len; k++)
        {
            double s = 0;
            for (int c = 0; c < cycles; c++) s += At(x, (c + (double)k / len) * m.Period);
            m.Cycle[k] = (float)(s / cycles);
        }
        var r = new float[x.Length];
        double ex = 0, er = 0;
        var pg = new double[PhaseBins]; var pn = new int[PhaseBins];
        for (int i = 0; i < x.Length; i++)
        {
            double ph = i / m.Period;
            r[i] = x[i] - CycleAt(m.Cycle, ph);
            ex += (double)x[i] * x[i]; er += (double)r[i] * r[i];
            int b = (int)((ph - Math.Floor(ph)) * PhaseBins) % PhaseBins;
            pg[b] += (double)r[i] * r[i]; pn[b]++;
        }
        m.PeriodicShare = (float)(1 - er / Math.Max(ex, 1e-20));
        double mean = 0;
        for (int b = 0; b < PhaseBins; b++) { pg[b] /= Math.Max(pn[b], 1); mean += pg[b] / PhaseBins; }
        m.PhaseGain = pg.Select(v => (float)Math.Sqrt(v / Math.Max(mean, 1e-20))).ToArray();
        // Residual spectrum: mean power per bin, as a gain on white noise of unit variance through the same frames.
        var win = Hann(NF);
        double wsum = win.Sum(w => (double)w * w);
        var pw = new double[NF / 2 + 1]; int frames = 0;
        var buf = new Complex[NF];
        for (int s = 0; s + NF <= r.Length; s += NHop, frames++)
        {
            for (int i = 0; i < NF; i++) buf[i] = r[s + i] * win[i];
            Program.Fft(buf, false);
            for (int k = 0; k <= NF / 2; k++) pw[k] += buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary;
        }
        m.NoiseMag = pw.Select(v => (float)Math.Sqrt(v / Math.Max(frames, 1) / wsum)).ToArray();
        return m;
    }

    private static float[] Hann(int n) { var w = new float[n]; for (int i = 0; i < n; i++) w[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / n); return w; }

    /// <summary>Noise of the model's spectrum, n samples (before the cycle-phase gain).</summary>
    internal static float[] Noise(float[] mag, int n, Random rng)
    {
        var win = Hann(NF);
        var y = new float[n + NF * 2]; var norm = new float[y.Length];
        var buf = new Complex[NF];
        for (int s = 0; s + NF <= y.Length; s += NHop)
        {
            for (int k = 0; k <= NF / 2; k++)
            {
                // Complex gaussian per bin: white noise through the measured magnitude.
                double u = 1 - rng.NextDouble(), v = rng.NextDouble();
                double g = Math.Sqrt(-Math.Log(u)) * mag[k], ph = 2 * Math.PI * v;
                buf[k] = new Complex(g * Math.Cos(ph), g * Math.Sin(ph));
                if (k > 0 && k < NF / 2) buf[NF - k] = Complex.Conjugate(buf[k]);
            }
            buf[0] = new Complex(buf[0].Real, 0); buf[NF / 2] = new Complex(buf[NF / 2].Real, 0);
            Program.Fft(buf, true);
            for (int i = 0; i < NF; i++) { y[s + i] += (float)buf[i].Real * win[i]; norm[s + i] += win[i] * win[i]; }
        }
        // The frames were scaled for an analysis window energy of 1: put the synthesis scale back.
        float scale = MathF.Sqrt(NF) ;
        var o = new float[n];
        for (int i = 0; i < n; i++) o[i] = y[i + NF] / MathF.Sqrt(Math.Max(norm[i + NF], 1e-6f)) * scale * MathF.Sqrt((float)NHop / NF) ;
        return o;
    }

    internal static float[] Render(Model m, int n, int seed = 1)
    {
        var rng = new Random(seed);
        var noise = Noise(m.NoiseMag, n, rng);
        var o = new float[n];
        for (int i = 0; i < n; i++)
        {
            double ph = i / m.Period, f = (ph - Math.Floor(ph)) * PhaseBins;
            int b = (int)f; float t = (float)(f - b);
            float g = m.PhaseGain[b % PhaseBins] * (1 - t) + m.PhaseGain[(b + 1) % PhaseBins] * t;
            o[i] = CycleAt(m.Cycle, ph) + noise[i] * g;
        }
        return o;
    }

    internal static double Rms(float[] x) { double s = 0; foreach (var v in x) s += (double)v * v; return Math.Sqrt(s / Math.Max(x.Length, 1)); }

    /// <summary>Octave band levels in dB (centres 63 Hz .. 16 kHz).</summary>
    internal static double[] Bands(float[] x, int rate)
    {
        var win = Hann(8192); var buf = new Complex[8192];
        var pw = new double[4097]; int frames = 0;
        for (int s = 0; s + 8192 <= x.Length; s += 2048, frames++)
        {
            for (int i = 0; i < 8192; i++) buf[i] = x[s + i] * win[i];
            Program.Fft(buf, false);
            for (int k = 0; k <= 4096; k++) pw[k] += buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary;
        }
        var o = new double[9];
        for (int b = 0; b < 9; b++)
        {
            double c = 63 * Math.Pow(2, b), lo = c / Math.Sqrt(2), hi = c * Math.Sqrt(2), s = 0;
            for (int k = 1; k <= 4096; k++) { double f = (double)k * rate / 8192; if (f >= lo && f < hi) s += pw[k]; }
            o[b] = 10 * Math.Log10(s / Math.Max(frames, 1) + 1e-20);
        }
        return o;
    }

    internal static void Info(string path)
    {
        var (ch, rate) = Program.ReadWav(path);
        var x = Program.Mono(ch);
        var m = Analyse(x, rate);
        // Strongest repeat inside the cycle: how many even pulses it holds.
        Console.WriteLine($"{Path.GetFileName(path)}: cycle {m.Period / rate * 1000:F2} ms ({rate / m.Period:F2} Hz, {120.0 * rate / m.Period:F0} rpm if four-stroke), repeating part {m.PeriodicShare * 100:F1}% of energy, rms {20 * Math.Log10(Rms(x) + 1e-12):F1} dB");
    }

    internal static void Resynth(string src, string dst)
    {
        var (ch, rate) = Program.ReadWav(src);
        var x = Program.Mono(ch);
        var m = Analyse(x, rate);
        var y = Render(m, x.Length);
        Program.WriteWav(dst, new[] { y }, rate);
        var a = Bands(x, rate); var b = Bands(y, rate);
        Console.WriteLine($"{Path.GetFileName(src)}: cycle {m.Period / rate * 1000:F2} ms, repeating part {m.PeriodicShare * 100:F1}%, rms {20 * Math.Log10(Rms(x)):F1} -> {20 * Math.Log10(Rms(y)):F1} dB");
        Console.WriteLine("  octave band difference, rebuilt minus original (63 Hz .. 16 kHz), dB: " + string.Join(" ", a.Zip(b, (p, q) => (q - p).ToString("+0.0;-0.0"))));
    }
}

static class EnginePeaks
{
    /// <summary>Strongest spectral lines below maxHz: frequency, level, and how far each stands above its surroundings.</summary>
    internal static void Run(string path, double maxHz, int count)
    {
        var (ch, rate) = Program.ReadWav(path);
        var x = Program.Mono(ch);
        int n = 65536;
        var buf = new Complex[n]; var pw = new double[n / 2 + 1]; int frames = 0;
        for (int s = 0; s + n <= x.Length; s += n / 4, frames++)
        {
            for (int i = 0; i < n; i++) buf[i] = x[s + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n));
            Program.Fft(buf, false);
            for (int k = 0; k <= n / 2; k++) pw[k] += buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary;
        }
        double binHz = (double)rate / n; int kmax = (int)(maxHz / binHz);
        var found = new System.Collections.Generic.List<(double hz, double db, double prom)>();
        for (int k = 6; k < kmax; k++)
        {
            if (pw[k] < pw[k - 1] || pw[k] < pw[k + 1]) continue;
            var near = new System.Collections.Generic.List<double>();
            for (int j = Math.Max(1, k - 60); j <= k + 60; j++) if (Math.Abs(j - k) > 4) near.Add(pw[j]);
            near.Sort();
            double med = near[near.Count / 2], prom = 10 * Math.Log10(pw[k] / Math.Max(med, 1e-30));
            if (prom < 8) continue;
            double a = Math.Log(pw[k - 1] + 1e-30), b = Math.Log(pw[k] + 1e-30), c = Math.Log(pw[k + 1] + 1e-30);
            double off = 0.5 * (a - c) / (a - 2 * b + c);
            found.Add(((k + off) * binHz, 10 * Math.Log10(pw[k] / frames), prom));
        }
        Console.WriteLine($"{Path.GetFileName(path)}: {found.Count} lines below {maxHz:F0} Hz; strongest:");
        foreach (var f in found.OrderByDescending(f => f.db).Take(count).OrderBy(f => f.hz))
            Console.WriteLine($"  {f.hz,8:F2} Hz  {f.db,6:F1} dB  +{f.prom:F0}");
    }
}

/// <summary>
/// Lines-and-noise model of an engine loop: every steady spectral line (frequency, level) plus the noise floor
/// between them. The vanilla loops are built this way (sharp lines on a two-spacing lattice, not one harmonic
/// series, over broadband noise), so a loop rebuilt or altered through this model stays in their family.
/// </summary>
static class LineModel
{
    internal sealed class Model
    {
        public int Rate;
        public System.Collections.Generic.List<(double hz, double amp, double phase)> Lines = new();
        public float[] NoiseMag;   // per bin of an Engine.NF frame, 1 = white noise of unit variance
        public double Residual;    // rms of what the lines leave
        public float[][] Burst;    // the leftover's short-time magnitudes (BN frames, BHop apart): its bursts, in time and pitch
    }

    private const int N = 65536;

    internal static Model Analyse(float[] x, int rate, double minProm = 8)
    {
        var m = new Model { Rate = rate };
        var buf = new Complex[N]; var pw = new double[N / 2 + 1]; int frames = 0;
        var w = new double[N]; double wsum = 0, w2 = 0;
        for (int i = 0; i < N; i++) { w[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N); wsum += w[i]; w2 += w[i] * w[i]; }
        for (int s = 0; s + N <= x.Length; s += N / 8, frames++)
        {
            for (int i = 0; i < N; i++) buf[i] = x[s + i] * w[i];
            Program.Fft(buf, false);
            for (int k = 0; k <= N / 2; k++) pw[k] += buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary;
        }
        for (int k = 0; k <= N / 2; k++) pw[k] /= Math.Max(frames, 1);
        // Floor: the median of the surroundings (lines are narrow, so they drop out).
        var floor = new double[N / 2 + 1];
        var near = new double[121];
        for (int k = 0; k <= N / 2; k++)
        {
            int c = 0;
            for (int j = k - 60; j <= k + 60; j++) if (j >= 1 && j <= N / 2) near[c++] = pw[j];
            Array.Sort(near, 0, c);
            floor[k] = near[c / 2];
        }
        double binHz = (double)rate / N;
        for (int k = 4; k < N / 2 - 1; k++)
        {
            if (pw[k] < pw[k - 1] || pw[k] < pw[k + 1]) continue;
            if (10 * Math.Log10(pw[k] / Math.Max(floor[k], 1e-30)) < minProm) continue;
            double a = Math.Log(pw[k - 1] + 1e-30), b = Math.Log(pw[k] + 1e-30), c = Math.Log(pw[k + 1] + 1e-30);
            double off = 0.5 * (a - c) / (a - 2 * b + c), peak = Math.Exp(b - 0.25 * (a - c) * off);
            // Power above the floor is the line's.
            double amp = 2 * Math.Sqrt(Math.Max(peak - floor[k], 0)) / wsum;
            m.Lines.Add(((k + off) * binHz, amp, 0));
        }
        // Each line's level and phase over the whole loop (a Hann-weighted projection), then what is left is the noise.
        {
            int n = x.Length; double ws = 0;
            var hw = new double[n];
            for (int i = 0; i < n; i++) { hw[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / n); ws += hw[i]; }
            var r = (float[])x.Clone();
            for (int l = 0; l < m.Lines.Count; l++)
            {
                double step = 2 * Math.PI * m.Lines[l].hz / rate, re = 0, im = 0;
                double cr = Math.Cos(step), ci = Math.Sin(step), pr = 1, pi = 0;
                for (int i = 0; i < n; i++)
                {
                    re += x[i] * hw[i] * pr; im -= x[i] * hw[i] * pi;
                    double t = pr * cr - pi * ci; pi = pr * ci + pi * cr; pr = t;
                    if ((i & 4095) == 0) { pr = Math.Cos(step * (i + 1)); pi = Math.Sin(step * (i + 1)); }
                }
                double amp = 2 * Math.Sqrt(re * re + im * im) / ws, ph = Math.Atan2(im, re);
                m.Lines[l] = (m.Lines[l].hz, amp, ph);
                for (int i = 0; i < n; i++) r[i] -= (float)(amp * Math.Cos(step * i + ph));
            }
            var win = new double[Engine.NF]; double e2 = 0;
            for (int i = 0; i < Engine.NF; i++) { win[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Engine.NF); e2 += win[i] * win[i]; }
            var acc = new double[Engine.NF / 2 + 1]; int fr = 0; var fb = new Complex[Engine.NF];
            for (int s = 0; s + Engine.NF <= n; s += Engine.NHop, fr++)
            {
                for (int i = 0; i < Engine.NF; i++) fb[i] = r[s + i] * win[i];
                Program.Fft(fb, false);
                for (int k = 0; k <= Engine.NF / 2; k++) acc[k] += fb[k].Real * fb[k].Real + fb[k].Imaginary * fb[k].Imaginary;
            }
            m.NoiseMag = acc.Select(v => (float)Math.Sqrt(v / Math.Max(fr, 1) / e2)).ToArray();
            m.Residual = Engine.Rms(r);
            m.Burst = ShortMag(r);
        }
        return m;
    }

    internal const int BN = 256, BHop = 64;

    /// <summary>Short-time magnitudes: 5.8 ms frames every 1.5 ms at 44.1 kHz, fine enough to keep each firing's burst.</summary>
    internal static float[][] ShortMag(float[] x)
    {
        int frames = (x.Length + BN) / BHop;
        var o = new float[frames][]; var buf = new Complex[BN];
        for (int f = 0; f < frames; f++)
        {
            int s = f * BHop - BN;
            for (int i = 0; i < BN; i++)
            {
                int j = s + i;
                buf[i] = j >= 0 && j < x.Length ? x[j] * Math.Sin(Math.PI * (i + 0.5) / BN) : 0;
            }
            Program.Fft(buf, false);
            o[f] = new float[BN / 2 + 1];
            for (int k = 0; k <= BN / 2; k++) o[f][k] = (float)buf[k].Magnitude;
        }
        return o;
    }

    /// <summary>Noise with the given short-time magnitudes: every burst where and how it was, its fine detail random.</summary>
    internal static float[] BurstNoise(float[][] mag, int n, Random rng)
    {
        var y = new float[n + BN * 2]; var buf = new Complex[BN];
        for (int f = 0; f < mag.Length; f++)
        {
            for (int k = 0; k <= BN / 2; k++)
            {
                double ph = rng.NextDouble() * 2 * Math.PI;
                buf[k] = Complex.FromPolarCoordinates(mag[f][k], ph);
                if (k > 0 && k < BN / 2) buf[BN - k] = Complex.Conjugate(buf[k]);
            }
            buf[0] = new Complex(buf[0].Real, 0); buf[BN / 2] = new Complex(buf[BN / 2].Real, 0);
            Program.Fft(buf, true);
            int s = f * BHop;
            for (int i = 0; i < BN; i++) if (s + i < y.Length) y[s + i] += (float)(buf[i].Real * Math.Sin(Math.PI * (i + 0.5) / BN));
        }
        var o = new float[n];
        Array.Copy(y, BN, o, 0, n);
        return o;
    }

    private static float noiseCal;

    internal static float[] Render(Model m, int n, int seed = 1, double pitch = 1, bool keepPhase = true)
    {
        var rng = new Random(seed);
        if (noiseCal == 0)
        {
            var flat = Enumerable.Repeat(1f, Engine.NF / 2 + 1).ToArray();
            noiseCal = (float)(1.0 / Engine.Rms(Engine.Noise(flat, 60000, new Random(7))));
        }
        float[] o;
        if (m.Burst != null && pitch == 1)
        {
            // The leftover with its bursts kept; levelled to what was measured.
            o = BurstNoise(m.Burst, n, rng);
            float g = (float)(m.Residual / Math.Max(Engine.Rms(o), 1e-9));
            for (int i = 0; i < n; i++) o[i] *= g;
        }
        else
        {
            o = Engine.Noise(m.NoiseMag, n, rng);
            for (int i = 0; i < n; i++) o[i] *= noiseCal;
        }
        foreach (var (hz, amp, phase) in m.Lines)
        {
            double f = hz * pitch;
            if (f >= m.Rate * 0.49) continue;
            double ph = keepPhase ? phase : rng.NextDouble() * 2 * Math.PI, step = 2 * Math.PI * f / m.Rate;
            // Recurrence oscillator.
            double c = 2 * Math.Cos(step), y1 = Math.Cos(ph - step), y2 = Math.Cos(ph - 2 * step);
            y1 = Math.Cos(ph - step); y2 = Math.Cos(ph - 2 * step);
            for (int i = 0; i < n; i++) { double y = c * y1 - y2; y2 = y1; y1 = y; o[i] += (float)(amp * y); }
        }
        return o;
    }

    internal static void Rebuild(string src, string dst)
    {
        var (ch, rate) = Program.ReadWav(src);
        var x = Program.Mono(ch);
        var m = Analyse(x, rate);
        var y = Render(m, x.Length);
        Program.WriteWav(dst, new[] { y }, rate);
        var a = Engine.Bands(x, rate); var b = Engine.Bands(y, rate);
        double lineE = m.Lines.Sum(l => l.amp * l.amp / 2), tot = Engine.Rms(x); tot *= tot;
        Console.WriteLine($"{Path.GetFileName(src)}: {m.Lines.Count} lines carrying {100 * lineE / tot:F0}% of the energy; rms {20 * Math.Log10(Engine.Rms(x)):F1} -> {20 * Math.Log10(Engine.Rms(y)):F1} dB");
        Console.WriteLine($"  left over after the lines: {20 * Math.Log10(m.Residual / Engine.Rms(x)):F1} dB relative to the loop");
        Console.WriteLine("  rebuilt minus original per octave, 63 Hz .. 16 kHz, dB: " + string.Join(" ", a.Zip(b, (p, q) => (q - p).ToString("+0.0;-0.0"))));
    }
}

static class Corr
{
    internal static void Run(string a, string b)
    {
        var x = Program.Mono(Program.ReadWav(a).ch); var y = Program.Mono(Program.ReadWav(b).ch);
        int n = Math.Min(x.Length, y.Length); double sxy = 0, sx = 0, sy = 0;
        for (int i = 0; i < n; i++) { sxy += (double)x[i] * y[i]; sx += (double)x[i] * x[i]; sy += (double)y[i] * y[i]; }
        // Crest factor: peak over rms, a measure of how pulsed the sound is.
        double Crest(float[] v) { double p = 0; foreach (var s in v) p = Math.Max(p, Math.Abs(s)); return 20 * Math.Log10(p / Engine.Rms(v)); }
        Console.WriteLine($"correlation {sxy / Math.Sqrt(sx * sy):F3}; crest {Crest(x):F1} dB vs {Crest(y):F1} dB");
        // How alike the two are above 1 kHz in time: the level every 1.5 ms, compared.
        var ma = LineModel.ShortMag(x); var mb = LineModel.ShortMag(y);
        int fr = Math.Min(ma.Length, mb.Length), k0 = (int)(1000.0 * LineModel.BN / Program.ReadWav(a).rate);
        var ea = new double[fr]; var eb = new double[fr];
        for (int f = 0; f < fr; f++) for (int k = k0; k <= LineModel.BN / 2; k++) { ea[f] += ma[f][k] * ma[f][k]; eb[f] += mb[f][k] * mb[f][k]; }
        double am = ea.Average(), bm = eb.Average(), cab = 0, caa = 0, cbb = 0;
        for (int f = 0; f < fr; f++) { cab += (ea[f] - am) * (eb[f] - bm); caa += (ea[f] - am) * (ea[f] - am); cbb += (eb[f] - bm) * (eb[f] - bm); }
        Console.WriteLine($"  above 1 kHz: burst pattern correlation {cab / Math.Sqrt(caa * cbb):F3}; burstiness (level spread / mean) {Math.Sqrt(caa / fr) / am:F2} vs {Math.Sqrt(cbb / fr) / bm:F2}");
    }
}

static class BandsCmd
{
    internal static void Run(string path)
    {
        var (ch, rate) = Program.ReadWav(path);
        var x = Program.Mono(ch);
        var b = Engine.Bands(x, rate); double tot = 10 * Math.Log10(b.Sum(v => Math.Pow(10, v / 10)));
        var m = LineModel.ShortMag(x); int k0 = (int)(1000.0 * LineModel.BN / rate);
        var e = m.Select(f => { double s = 0; for (int k = k0; k < f.Length; k++) s += f[k] * f[k]; return s; }).ToArray();
        double mean = e.Average(), sd = Math.Sqrt(e.Select(v => (v - mean) * (v - mean)).Average());
        Console.WriteLine($"{Path.GetFileName(path),-28} octaves rel. total (63..16k): {string.Join(" ", b.Select(v => (v - tot).ToString("0").PadLeft(4)))}   burstiness {sd / mean:F2}");
    }
}

/// <summary>
/// New engine types from a vanilla loop, through its lines-and-bursts model, so the result keeps the vanilla style.
///   twostroke: a power stroke every revolution, so the cadence doubles: the firing bursts come twice as often, and
///              the tones move up an octave while their overall colour (the envelope over frequency) stays put, so it
///              is the same size of engine firing twice as fast, not the same engine at twice the speed. Every fourth
///              burst is weakened a little at low speed (two-strokes fire unevenly when lightly loaded).
///   diesel:    the same cadence with a harder knock: the bursts' swing is widened and their colour tilted up
///              (+3 dB at 1 kHz to +7 dB from 6 kHz, the average difference between our diesel and gas recordings),
///              and the lowest tones weighted up.
/// </summary>
static class Variant
{
    private static double Envelope(LineModel.Model m, double hz)
    {
        // Line level around hz: rms over a third of an octave each way (never empty: widened until it holds lines).
        for (double w = Math.Pow(2, 1.0 / 3); w < 16; w *= 1.5)
        {
            double s = 0; int c = 0;
            foreach (var l in m.Lines) if (l.hz >= hz / w && l.hz <= hz * w) { s += l.amp * l.amp; c++; }
            if (c >= 3) return Math.Sqrt(s / c);
        }
        return 1e-9;
    }

    internal static void Run(string src, string dst, string kind, double amount)
    {
        var (ch, rate) = Program.ReadWav(src);
        var x = Program.Mono(ch);
        var m = LineModel.Analyse(x, rate);
        int frames = m.Burst.Length, bins = LineModel.BN / 2 + 1;
        double binHz = (double)rate / LineModel.BN;
        double speed = 1;
        foreach (var step in kind.Split('+'))
        {
        frames = m.Burst.Length;
        if (step.StartsWith("speed=")) { speed = double.Parse(step.Substring(6), System.Globalization.CultureInfo.InvariantCulture); continue; }
        if (step == "twostroke")
        {
            var lines = new System.Collections.Generic.List<(double hz, double amp, double phase)>();
            foreach (var l in m.Lines)
            {
                double f = l.hz * 2;
                if (f > rate * 0.45) continue;
                lines.Add((f, l.amp * Envelope(m, f) / Envelope(m, l.hz), l.phase * 2));
            }
            // Keep the tones' total level.
            double e0 = m.Lines.Sum(l => l.amp * l.amp), e1 = lines.Sum(l => l.amp * l.amp), g = Math.Sqrt(e0 / Math.Max(e1, 1e-20));
            m.Lines = lines.Select(l => (l.hz, l.amp * g, l.phase)).ToList();
            // Bursts twice as often: the pattern at double speed, run through twice.
            var b = new float[frames][];
            for (int f = 0; f < frames; f++) b[f] = m.Burst[(int)((long)f * 2 % frames)];
            // The uneven beat: find the burst spacing, weaken every fourth.
            var env = b.Select(fr => { double s = 0; foreach (var v in fr) s += v * v; return s; }).ToArray();
            int best = 0; double bestR = 0, mean = env.Average();
            for (int lag = 3; lag < 200 && lag < frames / 4; lag++)
            {
                double r = 0; for (int f = 0; f + lag < frames; f++) r += (env[f] - mean) * (env[f + lag] - mean);
                if (r > bestR) { bestR = r; best = lag; }
            }
            if (best > 0 && amount > 0)
                for (int f = 0; f < frames; f++)
                {
                    double ph = (double)f / (best * 4); ph -= Math.Floor(ph);
                    float dip = ph < 0.25 ? (float)(1 - 0.45 * amount * Math.Sin(Math.PI * ph * 4)) : 1f;
                    if (dip < 1f) { var c = (float[])b[f].Clone(); for (int k = 0; k < bins; k++) c[k] *= dip; b[f] = c; }
                }
            m.Burst = b;
            Console.WriteLine($"  two-stroke: {m.Lines.Count} tones an octave up; burst spacing {best * LineModel.BHop * 1000.0 / rate:F1} ms");
        }
        else if (step.StartsWith("diesel"))
        {
            // With recordings named (diesel=a.wav,b.wav): the colour moves toward theirs, above 300 Hz, by up to -6..+14 dB.
            Func<double, double> toward = step.Contains('=') ? Colour.Toward(x, rate, step.Substring(step.IndexOf('=') + 1).Split(',')) : null;
            var energy = m.Burst.Select(fr => { double s = 0; foreach (var v in fr) s += v * v; return s; }).ToArray();
            double mean = energy.Average();
            var b = new float[frames][];
            for (int f = 0; f < frames; f++)
            {
                // Wider swing: loud bursts louder, the gaps quieter.
                float dyn = (float)Math.Pow(Math.Max(energy[f], 1e-12) / mean, 0.2 * amount);
                b[f] = new float[bins];
                for (int k = 0; k < bins; k++)
                {
                    double hz = k * binHz;
                    double tilt = hz < 500 ? 0 : hz < 1000 ? 3 * (hz - 500) / 500 : hz < 6000 ? 3 + 4 * Math.Log(hz / 1000) / Math.Log(6) : 7;
                    if (toward != null) tilt = hz < 300 ? 0 : Math.Clamp(toward(hz), -6, 14) * Math.Min(1, (hz - 300) / 300);
                    b[f][k] = m.Burst[f][k] * dyn * (float)Math.Pow(10, tilt * amount / 20);
                }
            }
            double before = Math.Sqrt(m.Burst.Sum(fr => fr.Sum(v => (double)v * v))), after = Math.Sqrt(b.Sum(fr => fr.Sum(v => (double)v * v)));
            m.Residual *= after / before;
            m.Burst = b;
            m.Lines = m.Lines.Select(l => (l.hz, l.amp * Math.Pow(10, (toward != null ? Math.Clamp(toward(l.hz), -6, 6) : l.hz < 110 ? 2.5 : l.hz < 220 ? 2.5 * (220 - l.hz) / 110 : 0) * amount / 20), l.phase)).ToList();
        }
        else if (step == "flat")
        {
            // (Half-rate tones are set on whole turns per loop, so the loop point stays clean.)
            // Opposed banks: the two banks answer each other, so the bursts alternate a little stronger and weaker,
            // and the tones gain a half-rate partner under them (the boxer's low throb), below 400 Hz.
            var extra = new System.Collections.Generic.List<(double hz, double amp, double phase)>();
            foreach (var l in m.Lines)
                if (l.hz < 400 && l.hz > 40) extra.Add((Math.Round(l.hz * 0.5 * x.Length / rate) * rate / x.Length, l.amp * 0.4 * amount * Math.Min(1.5, Envelope(m, l.hz * 0.5) / Envelope(m, l.hz)), l.phase * 0.5));
            m.Lines.AddRange(extra);
            var env = m.Burst.Select(fr => { double s = 0; foreach (var v in fr) s += v * v; return s; }).ToArray();
            int best = 0; double bestR = 0, mean = env.Average();
            for (int lag = 3; lag < 200 && lag < frames / 4; lag++)
            {
                double r = 0; for (int f = 0; f + lag < frames; f++) r += (env[f] - mean) * (env[f + lag] - mean);
                if (r > bestR) { bestR = r; best = lag; }
            }
            if (best > 0)
            {
                var b = new float[frames][];
                for (int f = 0; f < frames; f++)
                {
                    float g = (float)(1 + 0.22 * amount * Math.Cos(Math.PI * f / best));
                    b[f] = new float[bins];
                    for (int k = 0; k < bins; k++) b[f][k] = m.Burst[f][k] * g;
                }
                m.Burst = b;
            }
            Console.WriteLine($"  flat: {extra.Count} half-rate tones added; burst spacing {best * LineModel.BHop * 1000.0 / rate:F1} ms");
        }
        else throw new Exception("kind: twostroke | diesel | twostroke+diesel");
        }
        var y = LineModel.Render(m, x.Length);
        if (speed != 1)
        {
            // The whole loop slower or faster (cadence and pitch together), wrapped so it still loops.
            int n2 = (int)Math.Round(y.Length / speed); var z = new float[n2]; int len = y.Length;
            for (int i = 0; i < n2; i++)
            {
                double t = (double)i * len / n2; int j = (int)t; float f = (float)(t - j);
                float a = y[(j - 1 + len) % len], b = y[j % len], c = y[(j + 1) % len], d = y[(j + 2) % len];
                z[i] = b + 0.5f * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));
            }
            y = z;
        }
        // Same loudness as the loop it came from; never over full scale.
        double gain = Engine.Rms(x) / Engine.Rms(y), peak = 0;
        foreach (var v in y) peak = Math.Max(peak, Math.Abs(v * gain));
        // Peaks over 0.8 are rounded off (not scaled down: that would make the loop quieter than its source).
        for (int i = 0; i < y.Length; i++)
        {
            double v = y[i] * gain, a = Math.Abs(v);
            if (a > 0.8) v = Math.Sign(v) * (0.8 + 0.19 * Math.Tanh((a - 0.8) / 0.19));
            y[i] = (float)v;
        }
        Program.WriteWav(dst, new[] { y }, rate);
        Console.WriteLine($"{Path.GetFileName(src)} -> {Path.GetFileName(dst)}: rms {20 * Math.Log10(Engine.Rms(x)):F1} -> {20 * Math.Log10(Engine.Rms(y)):F1} dB");
    }
}

static class Colour
{
    /// <summary>Third-octave smoothed power spectrum of a sound, as a function of frequency in Hz.</summary>
    internal static Func<double, double> Of(float[] x, int rate)
    {
        int n = 4096; var buf = new Complex[n]; var pw = new double[n / 2 + 1]; int frames = 0;
        for (int s = 0; s + n <= x.Length; s += n / 2, frames++)
        {
            for (int i = 0; i < n; i++) buf[i] = x[s + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n));
            Program.Fft(buf, false);
            for (int k = 0; k <= n / 2; k++) pw[k] += buf[k].Real * buf[k].Real + buf[k].Imaginary * buf[k].Imaginary;
        }
        double tot = pw.Sum(); for (int k = 0; k < pw.Length; k++) pw[k] /= Math.Max(tot, 1e-30);
        double binHz = (double)rate / n;
        return hz =>
        {
            int a = Math.Max(1, (int)(hz / 1.26 / binHz)), b = Math.Min(n / 2, Math.Max(a + 1, (int)(hz * 1.26 / binHz)));
            double s = 0; for (int k = a; k <= b; k++) s += pw[k];
            return s / (b - a + 1) / binHz;   // density per Hz, share of the sound's total
        };
    }

    /// <summary>dB by which the references (averaged) are brighter or darker than x at each frequency.</summary>
    internal static Func<double, double> Toward(float[] x, int rate, string[] refs)
    {
        var mine = Of(x, rate);
        var theirs = refs.Select(p => { var (ch, r) = Program.ReadWav(p); return Of(Program.Mono(ch), r); }).ToArray();
        return hz => theirs.Average(t => 10 * Math.Log10(t(hz) + 1e-30)) - 10 * Math.Log10(mine(hz) + 1e-30);
    }
}
