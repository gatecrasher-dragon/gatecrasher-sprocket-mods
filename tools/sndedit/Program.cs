using System;
using System.IO;
using System.Linq;
using System.Numerics;

/// <summary>Editing tool for engine recordings: spectrograms, band profiles, tonal removal.</summary>
static class Program
{
    static int Main(string[] a)
    {
        switch (a[0])
        {
            case "engine": Engine.Info(a[1]); return 0;
            case "variant": Variant.Run(a[1], a[2], a[3], a.Length > 4 ? double.Parse(a[4]) : 1); return 0;
            case "bands": BandsCmd.Run(a[1]); return 0;
            case "turbine": TurbineSynth.Run(a[1]); return 0;
            case "corr": Corr.Run(a[1], a[2]); return 0;
            case "rebuild": LineModel.Rebuild(a[1], a[2]); return 0;
            case "lines": EnginePeaks.Run(a[1], double.Parse(a[2]), int.Parse(a[3])); return 0;
            case "resynth": Engine.Resynth(a[1], a[2]); return 0;
            case "spec": Spec(a[1], a[2], a.Length > 3 ? float.Parse(a[3]) : 24000f, a.Length > 4 ? float.Parse(a[4]) : 40f, a.Length > 5 && a[5] == "w"); return 0;
            case "profile": Profile(a[1]); return 0;
            case "dehiss":
                // dehiss <in> <out> <path.txt> <halfWidthFrac> [smoothFrames]
                Dehiss(a[1], a[2], a[3], float.Parse(a[4]), a.Length > 5 ? int.Parse(a[5]) : 10);
                return 0;
            case "bandtrack":
            {
                // bandtrack <in> <loHz> <hiHz> <out.txt>: centre of a moving energy band, "seconds hz excessDb" per frame
                var (x, rate) = ReadWav(a[1]);
                var s = Stft(Mono(x), TN, THop);
                float binHz = (float)rate / TN;
                var (bins, excess) = BandTrack(s, (int)(float.Parse(a[2]) / binHz), (int)(float.Parse(a[3]) / binHz));
                using var w = new StreamWriter(a[4]);
                for (int f = 0; f < s.Length; f++) w.WriteLine($"{(f * THop + TN / 2f) / rate:F3} {bins[f] * binHz:F0} {excess[f]:F1}");
                return 0;
            }
            case "avgprom":
            {
                // avgprom <in> <loHz> <hiHz> <t0> <t1> <stepHz>: time-averaged prominence over local median, per band step
                var (x, rate) = ReadWav(a[1]);
                var s = Stft(Mono(x), TN, THop);
                float binHz = (float)rate / TN, lo = float.Parse(a[2]), hi = float.Parse(a[3]), t0 = float.Parse(a[4]), t1 = float.Parse(a[5]), step = float.Parse(a[6]);
                int f0 = Math.Max(0, (int)(t0 * rate / THop)), f1 = Math.Min(s.Length - 1, (int)(t1 * rate / THop));
                var acc = new double[s[0].Length];
                for (int f = f0; f <= f1; f++) for (int k = (int)(lo / binHz) - 2; k <= (int)(hi / binHz) + 2; k++) acc[k] += s[f][k] - LocalMedian(s[f], k);
                for (float hz = lo; hz < hi; hz += step)
                {
                    double m = 0; int c = 0;
                    for (int k = (int)(hz / binHz); k < (int)((hz + step) / binHz); k++) { m = Math.Max(m, acc[k] / (f1 - f0 + 1)); c++; }
                    Console.WriteLine($"{hz,6:F0} Hz {m,5:F1} dB {new string('#', Math.Max(0, (int)(m * 4)))}");
                }
                return 0;
            }
            case "harm": TrackHarmonics(a[1], float.Parse(a[2]), float.Parse(a[3])); return 0;
            case "ratio":
            {
                // ratio <a> <b>: pitch ratio b/a from the shift between their average log-frequency spectra
                var la = LogSpec(a[1], 0, 1e9); var lb = LogSpec(a[2], 0, 1e9);
                Console.WriteLine($"ratio b/a = {BestShift(la, lb):F3}");
                return 0;
            }
            case "contour":
            {
                // contour <in> <refStartSec> <refLenSec> [stepSec]: pitch over time relative to a reference stretch, plus loudness
                var (x, rate) = ReadWav(a[1]);
                double len = x[0].Length / (double)rate, step = a.Length > 4 ? double.Parse(a[4]) : 0.05;
                var refS = LogSpec(a[1], double.Parse(a[2]), double.Parse(a[3]));
                var m = Mono(x);
                for (double t = 0; t + 0.2 <= len; t += step)
                {
                    var ls = LogSpec(a[1], t, 0.2);
                    double e = 0; int i0 = (int)(t * rate), i1 = Math.Min(m.Length, (int)((t + 0.2) * rate));
                    for (int i = i0; i < i1; i++) e += m[i] * m[i];
                    Console.WriteLine($"{t + 0.1:F2}s ratio {BestShift(refS, ls):F3}  level {10 * Math.Log10(e / Math.Max(1, i1 - i0) + 1e-12):F1} dB");
                }
                return 0;
            }
            case "ceps":
            {
                // ceps <in> [t0] [len]: firing rate from the cepstrum (harmonic spacing), top 4 candidates 20..250 Hz
                var (x, rate) = ReadWav(a[1]);
                var m = Mono(x);
                double t0 = a.Length > 2 ? double.Parse(a[2]) : 0, ln = a.Length > 3 ? double.Parse(a[3]) : 1e9;
                int N = 16384, hop = 4096;
                int i0 = (int)(t0 * rate), i1 = Math.Min(m.Length, ln > 1e6 ? m.Length : (int)((t0 + ln) * rate));
                var acc = new double[N]; int fr = 0;
                var buf = new Complex[N];
                for (int st = i0; st + N <= i1 || st == i0; st += hop)
                {
                    for (int i = 0; i < N; i++) { int j = st + i; buf[i] = new Complex(j < m.Length ? m[j] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)) : 0, 0); }
                    Fft(buf, false);
                    // log magnitude, band-limited 80..4000 Hz, then inverse -> cepstrum
                    double binHz = (double)rate / N;
                    for (int k = 0; k < N; k++)
                    {
                        int kk = k <= N / 2 ? k : N - k; double f = kk * binHz;
                        double lm = Math.Log(buf[k].Magnitude + 1e-9);
                        double wgt = f < 80 || f > 4000 ? 0 : 1;
                        buf[k] = new Complex(lm * wgt, 0);
                    }
                    Fft(buf, true);
                    for (int i = 0; i < N; i++) acc[i] += buf[i].Real;
                    fr++;
                    if (st + N > i1) break;
                }
                var cand = new System.Collections.Generic.List<(double hz, double v)>();
                for (int q = (int)(rate / 250.0); q <= (int)(rate / 20.0); q++)
                    if (acc[q] > acc[q - 1] && acc[q] >= acc[q + 1]) cand.Add(((double)rate / q, acc[q] / fr));
                foreach (var c in cand.OrderByDescending(c => c.v).Take(4)) Console.Write($"{c.hz:F1}Hz({c.v:F3}) ");
                Console.WriteLine();
                return 0;
            }
            case "pulse":
            {
                // pulse <in>: firing rate from the autocorrelation of the loudness envelope (8..120 Hz), top 4 peaks
                var (x, rate) = ReadWav(a[1]);
                var m = Mono(x);
                int dec = 48; int n = m.Length / dec;
                var env = new double[n];
                // envelope: |x| smoothed over 2 ms, decimated to 1 kHz
                for (int i = 0; i < n; i++) { double s = 0; for (int j = 0; j < dec; j++) s += Math.Abs(m[i * dec + j]); env[i] = s / dec; }
                double mean = env.Average(); for (int i = 0; i < n; i++) env[i] -= mean;
                int er = rate / dec;
                var ac = new double[er / 8 + 2];
                double z = 0; for (int i = 0; i < n; i++) z += env[i] * env[i];
                for (int lag = 1; lag < ac.Length; lag++) { double s = 0; for (int i = 0; i + lag < n; i++) s += env[i] * env[i + lag]; ac[lag] = s / z; }
                var pk = new System.Collections.Generic.List<(double hz, double v)>();
                for (int lag = er / 120; lag < ac.Length - 1; lag++)
                    if (ac[lag] > ac[lag - 1] && ac[lag] >= ac[lag + 1])
                    {
                        double d = 0.5 * (ac[lag - 1] - ac[lag + 1]) / (ac[lag - 1] - 2 * ac[lag] + ac[lag + 1]);
                        pk.Add((er / (lag + d), ac[lag]));
                    }
                foreach (var p in pk.OrderByDescending(p => p.v).Take(4)) Console.Write($"{p.hz:F1}Hz({p.v:F2}) ");
                Console.WriteLine();
                return 0;
            }
            case "mratio":
            {
                // mratio <a> <b> <expected> [spread=1.35]: engine-speed ratio b/a from their firing-rhythm (loudness
                // modulation) spectra: whitened log-frequency modulation spectra, b's slid against a's over
                // expected/spread .. expected*spread; best 3 ratios with their correlation. Uses the whole rhythm
                // pattern, not single peaks (pulse/ceps picked inconsistent harmonics on the v12 gas loops).
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                double exp = double.Parse(a[3], inv), spread = a.Length > 4 ? double.Parse(a[4], inv) : 1.35;
                double[] Mod(string path)
                {
                    var (x, rate) = ReadWav(path); var m = Mono(x);
                    int dec = rate / 1000, n = m.Length / dec;
                    var env = new double[n];
                    for (int i = 0; i < n; i++) { double s = 0; for (int j = 0; j < dec; j++) s += Math.Abs(m[i * dec + j]); env[i] = s / dec; }
                    int seg = Math.Min(1024, n), N = 8192, hop = Math.Max(1, seg / 4);
                    var pw = new double[N / 2];
                    int cnt = 0;
                    for (int st = 0; st + seg <= n; st += hop, cnt++)
                    {
                        double mu = 0; for (int i = 0; i < seg; i++) mu += env[st + i]; mu /= seg;
                        var buf = new Complex[N];
                        for (int i = 0; i < seg; i++) buf[i] = new Complex((env[st + i] - mu) * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / seg)), 0);
                        Fft(buf, false);
                        for (int k = 0; k < N / 2; k++) pw[k] += buf[k].Magnitude * buf[k].Magnitude;
                    }
                    // log-frequency 3..250 Hz, 240 points per octave
                    int P = (int)(Math.Log2(250.0 / 3) * 240);
                    var lg = new double[P];
                    for (int p = 0; p < P; p++)
                    {
                        double f = 3 * Math.Pow(2, p / 240.0), k = f * N / 1000.0;
                        int k0 = (int)k; double fr = k - k0;
                        lg[p] = Math.Log(1e-12 + pw[k0] * (1 - fr) + pw[k0 + 1] * fr);
                    }
                    var wh = new double[P]; int W = 80; // whiten: minus a third-octave moving average
                    for (int p = 0; p < P; p++) { double s = 0; int c = 0; for (int q = Math.Max(0, p - W); q <= Math.Min(P - 1, p + W); q++) { s += lg[q]; c++; } wh[p] = lg[p] - s / c; }
                    return wh;
                }
                var A = Mod(a[1]); var B = Mod(a[2]);
                var res = new System.Collections.Generic.List<(double r, double c)>();
                int lo = (int)Math.Floor(Math.Log2(exp / spread) * 240), hi = (int)Math.Ceiling(Math.Log2(exp * spread) * 240);
                int from = (int)(Math.Log2(5.0 / 3) * 240); // ignore below 5 Hz
                for (int sh = lo; sh <= hi; sh++)
                {
                    double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0; int c = 0;
                    for (int p = from; p < A.Length; p++)
                    {
                        int q = p + sh; if (q < from || q >= B.Length) continue;
                        sa += A[p]; sb += B[q]; saa += A[p] * A[p]; sbb += B[q] * B[q]; sab += A[p] * B[q]; c++;
                    }
                    if (c < 240) continue;
                    double cov = sab / c - sa / c * sb / c, va = saa / c - sa * sa / c / c, vb = sbb / c - sb * sb / c / c;
                    res.Add((Math.Pow(2, sh / 240.0), cov / Math.Sqrt(va * vb + 1e-12)));
                }
                var peaks = new System.Collections.Generic.List<(double r, double c)>();
                for (int i = 1; i < res.Count - 1; i++) if (res[i].c >= res[i - 1].c && res[i].c >= res[i + 1].c) peaks.Add(res[i]);
                foreach (var p in peaks.OrderByDescending(p => p.c).Take(3)) Console.Write($"{p.r:F3}({p.c:F2}) ");
                Console.WriteLine();
                return 0;
            }
            case "desweep":
            {
                // desweep <in> <out> <loHz> <hiHz> <thrDb>: removes MOVING tones (sweeps) but keeps steady lines.
                // A bin is cut when it stands > thr above its +-20-bin neighbourhood in this frame AND > thr above
                // its own median over the whole file; it is pulled down to the larger of those two references.
                // Circular STFT so seamless loops stay seamless.
                var (x, rate) = ReadWav(a[1]);
                float lo = float.Parse(a[3]), hi = float.Parse(a[4]); double thr = Math.Pow(10, double.Parse(a[5]) / 20);
                int N = TN, hop = THop, half = N / 2; float binHz = (float)rate / N;
                int k0 = Math.Max(21, (int)(lo / binHz)), k1 = Math.Min(half - 21, (int)(hi / binHz));
                var win = new double[N];
                for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
                double norm = 0; for (int i = 0; i < N; i += hop) norm += win[i] * win[i];
                int L = x[0].Length, F = (L + hop - 1) / hop;
                var y = new float[x.Length][];
                double cut = 0, tot = 0;
                for (int c = 0; c < x.Length; c++)
                {
                    var spec = new Complex[F][];
                    var buf = new Complex[N];
                    for (int f = 0; f < F; f++)
                    {
                        for (int i = 0; i < N; i++) buf[i] = new Complex(x[c][(f * hop + i) % L] * win[i], 0);
                        Fft(buf, false); spec[f] = (Complex[])buf.Clone();
                    }
                    // long-term median magnitude per bin
                    var tmed = new double[half]; var col = new double[F];
                    for (int k = k0 - 20; k <= k1 + 20; k++) { for (int f = 0; f < F; f++) col[f] = spec[f][k].Magnitude; Array.Sort(col); tmed[k] = col[F / 2]; }
                    var nb = new double[41];
                    var acc = new double[L];
                    for (int f = 0; f < F; f++)
                    {
                        var s = spec[f];
                        var g = new double[half]; for (int k = 0; k < half; k++) g[k] = 1;
                        for (int k = k0; k <= k1; k++)
                        {
                            for (int j = -20; j <= 20; j++) nb[j + 20] = s[k + j].Magnitude;
                            Array.Sort(nb);
                            double m = s[k].Magnitude, fmed = nb[20];
                            if (m > fmed * thr && m > tmed[k] * thr) g[k] = Math.Max(fmed, tmed[k]) / m;
                        }
                        // spread each cut to its neighbours (half the cut in dB), so the peak's skirts go too
                        var gs = (double[])g.Clone();
                        for (int k = k0; k <= k1; k++) for (int j = -2; j <= 2; j++) if (j != 0) gs[k] = Math.Min(gs[k], Math.Sqrt(g[k + j]));
                        for (int k = k0; k <= k1; k++) { tot += s[k].Magnitude * s[k].Magnitude; cut += s[k].Magnitude * s[k].Magnitude * (1 - gs[k] * gs[k]); s[k] *= gs[k]; s[N - k] *= gs[k]; }
                        Array.Copy(s, buf, N);
                        Fft(buf, true);
                        for (int i = 0; i < N; i++) acc[(f * hop + i) % L] += buf[i].Real * win[i] / norm;
                    }
                    y[c] = acc.Select(v => (float)v).ToArray();
                }
                WriteWav(a[2], y, rate);
                Console.WriteLine($"desweep: {100 * cut / Math.Max(tot, 1e-12):F1}% of band energy removed");
                return 0;
            }
            case "turbolay":
            {
                // turbolay <rev> <turbo loop> <out> [levelDb=-6] [peak=1.5]: adds a turbo whine to an existing
                // (recorded) rev whose pitch curve is unknown. The rev's loudness stands in for engine speed:
                // drive = level within the top 18 dB, P = 1 + (peak-1)*drive. The turbo then spools as in `rev`
                // (tau 0.25 s up, 0.6 s down), plays at T/peak, and its level follows spool, scaled to the rev's
                // loudest 100 ms so the mix matches the builder's (-6 dB against equal-rms loops).
                var (x, rate) = ReadWav(a[1]); var tb = ReadWav(a[2]).ch;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                double lvl = Math.Pow(10, (a.Length > 4 ? double.Parse(a[4], ci) : -6) / 20), peak = a.Length > 5 ? double.Parse(a[5], ci) : 1.5, top = a.Length > 6 ? double.Parse(a[6], ci) : 1.0; // top: whistle pitch at full spool vs its recording
                int L = x[0].Length, C = x.Length, w = rate / 50;
                var env = new double[L]; // 20 ms rms, centred
                var sq = new double[L + 1];
                for (int i = 0; i < L; i++) { double s = 0; for (int c = 0; c < C; c++) s += x[c][i] * x[c][i]; sq[i + 1] = sq[i] + s / C; }
                for (int i = 0; i < L; i++) { int lo = Math.Max(0, i - w / 2), hi = Math.Min(L, i + w / 2); env[i] = Math.Sqrt((sq[hi] - sq[lo]) / Math.Max(1, hi - lo)); }
                double emax = env.Max(), emaxDb = 20 * Math.Log10(emax + 1e-12);
                int pw = rate / 10; double best = 0; // loudest 100 ms
                for (int i = 0; i + pw <= L; i += rate / 100) best = Math.Max(best, Math.Sqrt((sq[i + pw] - sq[i]) / pw));
                double trms = 0; foreach (var ch in tb) foreach (var v in ch) trms += v * v; trms = Math.Sqrt(trms / (tb.Length * tb[0].Length));
                int lastLoud = 0; for (int i = 0; i < L; i++) if (env[i] > emax * 0.5) lastLoud = i;
                double T = 1, pos = tb[0].Length * 0.23, scale = lvl * best / Math.Max(trms, 1e-9);
                var y = new float[C][]; for (int c = 0; c < C; c++) y[c] = (float[])x[c].Clone();
                for (int i = 0; i < L; i++)
                {
                    double t = (double)i / rate, dDb = 20 * Math.Log10(env[i] + 1e-12) - emaxDb;
                    double drive = Math.Clamp((dDb + 18) / 18, 0, 1), p = 1 + (peak - 1) * drive;
                    T += (p - T) / ((p > T ? 0.25 : 0.6) * rate);
                    double spool = Math.Pow(Math.Clamp((T - 1) / (peak - 1), 0, 1), 1.5);
                    double tail = (L - i) / (double)rate, tg = tail < 0.12 ? 0.5 - 0.5 * Math.Cos(Math.PI * tail / 0.12) : 1;
                    double head = Math.Min(1, t / 0.02);
                    double gd = scale * spool * tg * head * Math.Min(1, Math.Exp(-Math.Max(0, t - (double)lastLoud / rate - 0.3) * 2.2));
                    for (int c = 0; c < C; c++) y[c][i] += (float)(gd * CubicWrap(tb[Math.Min(c, tb.Length - 1)], pos));
                    pos += T / peak * top;
                }
                float pk = 0; foreach (var ch in y) foreach (var v in ch) pk = Math.Max(pk, Math.Abs(v));
                float ceil = (float)Math.Pow(10, -1 / 20.0);
                if (pk > ceil) foreach (var ch in y) for (int i = 0; i < ch.Length; i++) ch[i] *= ceil / pk;
                WriteWav(a[3], y, rate);
                return 0;
            }
            case "shift":
            {
                // shift <in> <out> <ratio>: pitch+speed change of a seamless loop by resampling with wrap-around
                // (an engine at higher rpm), so the result still loops. ratio > 1 = higher and shorter.
                var (x, rate) = ReadWav(a[1]); double r = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
                int L = x[0].Length, n = (int)Math.Round(L / r);
                double step = (double)L / n; // exact so the end meets the start
                var y = new float[x.Length][];
                for (int c = 0; c < x.Length; c++)
                {
                    y[c] = new float[n];
                    for (int i = 0; i < n; i++) y[c][i] = CubicWrap(x[c], i * step);
                }
                WriteWav(a[2], y, rate);
                return 0;
            }
            case "sweep":
            {
                // sweep <out> <rpmFrom> <rpmTo> <seconds> <band> <file> <slotRpm> <nativeRpm> [...]: an rpm sweep blended
                // like the game's engine player: equal-power crossfades in log rpm between neighbouring slots (band = share
                // of each gap), every loop pitched x / nativeRpm so it sounds at engine speed x. For judging stage pitches.
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                double r0 = double.Parse(a[2], inv), r1 = double.Parse(a[3], inv), secs = double.Parse(a[4], inv), band = double.Parse(a[5], inv);
                var files = new System.Collections.Generic.List<float[][]>(); var slot = new System.Collections.Generic.List<double>(); var nat = new System.Collections.Generic.List<double>(); int rate = 48000;
                for (int i = 6; i + 2 < a.Length + 0 && i + 2 <= a.Length - 1; i += 3)
                {
                    var (x, rr) = ReadWav(a[i]); rate = rr; files.Add(x);
                    slot.Add(double.Parse(a[i + 1], inv)); nat.Add(double.Parse(a[i + 2], inv));
                }
                int S = files.Count, n = (int)(secs * rate);
                var outp = new float[2][] { new float[n], new float[n] };
                var pos = new double[S];
                for (int t = 0; t < n; t++)
                {
                    double u = (double)t / n, rpm = r0 * Math.Pow(r1 / r0, u);
                    var w = new double[S];
                    if (rpm <= slot[0]) w[0] = 1; else if (rpm >= slot[S - 1]) w[S - 1] = 1;
                    else for (int i = 0; i < S - 1; i++) if (rpm < slot[i + 1])
                    {
                        double f = Math.Log(rpm / slot[i]) / Math.Log(slot[i + 1] / slot[i]);
                        f = Math.Clamp((f - 0.5) / band + 0.5, 0, 1);
                        w[i] = Math.Cos(f * Math.PI / 2); w[i + 1] = Math.Sin(f * Math.PI / 2); break;
                    }
                    for (int i = 0; i < S; i++)
                    {
                        var x = files[i]; int L = x[0].Length;
                        if (w[i] > 0.0005)
                            for (int c = 0; c < 2; c++) outp[c][t] += (float)(w[i] * CubicWrap(x[Math.Min(c, x.Length - 1)], pos[i]));
                        pos[i] = (pos[i] + rpm / nat[i]) % L;
                    }
                }
                float pk = 0; foreach (var ch in outp) foreach (var v in ch) pk = Math.Max(pk, Math.Abs(v));
                if (pk > 0.89f) foreach (var ch in outp) for (int i = 0; i < ch.Length; i++) ch[i] *= 0.89f / pk;
                WriteWav(a[1], outp, rate);
                return 0;
            }
            case "offify":
            {
                // offify <in> <out>: off-throttle stand-in from an on-throttle loop: -4 dB, and a smooth high shelf
                // to -8 dB above ~2.5 kHz (less combustion bark). Phase kept; seamless loops stay seamless (circular STFT).
                var (x, rate) = ReadWav(a[1]);
                int N = TN, hop = THop, half = N / 2; float binHz = (float)rate / N;
                var g = new double[half + 1];
                for (int k = 0; k <= half; k++)
                {
                    double f = k * binHz, u = Math.Clamp(Math.Log2(Math.Max(f, 1) / 1250.0), 0, 2) / 2; // 1.25k..5k transition
                    double shelfDb = -8 * (0.5 - 0.5 * Math.Cos(Math.PI * u));
                    g[k] = Math.Pow(10, (shelfDb - 4) / 20);
                }
                var win = new double[N];
                for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
                double norm = 0; for (int i = 0; i < N; i += hop) norm += win[i] * win[i];
                int L = x[0].Length;
                var y = new float[x.Length][];
                for (int c = 0; c < x.Length; c++)
                {
                    var acc = new double[L]; var buf = new Complex[N];
                    for (int st = 0; st < L; st += hop) // circular frames: treat the loop as periodic
                    {
                        for (int i = 0; i < N; i++) buf[i] = new Complex(x[c][(st + i) % L] * win[i], 0);
                        Fft(buf, false);
                        for (int k = 0; k <= half; k++) { buf[k] *= g[k]; if (k > 0 && k < half) buf[N - k] *= g[k]; }
                        Fft(buf, true);
                        for (int i = 0; i < N; i++) acc[(st + i) % L] += buf[i].Real * win[i] / norm;
                    }
                    y[c] = acc.Select(v => (float)v).ToArray();
                }
                WriteWav(a[2], y, rate);
                return 0;
            }
            case "rev":
                // rev <idleLoop> <lowOffLoop> <out> [lowRatio=1.62] [peakSec=0.30] [lengthSec=1.30] [peakGainDb=1.5] [decayDbPerSec=38]
                MakeRev(a[1], a[2], a[3],
                    a.Length > 4 ? double.Parse(a[4]) : 1.62, a.Length > 5 ? double.Parse(a[5]) : 0.30,
                    a.Length > 6 ? double.Parse(a[6]) : 1.30, a.Length > 7 ? double.Parse(a[7]) : 1.5,
                    a.Length > 8 ? double.Parse(a[8]) : 38);
                return 0;
            case "f0":
            {
                // f0 <in> [windowSec] [hopSec]: engine firing frequency over time by harmonic sum (25..300 Hz, 6 harmonics)
                var (x, rate) = ReadWav(a[1]);
                var m = Mono(x);
                double winS = a.Length > 2 ? double.Parse(a[2]) : 0.5, hopS = a.Length > 3 ? double.Parse(a[3]) : 0.1;
                int N = 1; while (N < winS * rate) N <<= 1;
                int hop = (int)(hopS * rate);
                var buf = new Complex[N * 4];
                for (int st = 0; st + N <= m.Length || st == 0; st += hop)
                {
                    Array.Clear(buf);
                    for (int i = 0; i < N && st + i < m.Length; i++) buf[i] = new Complex(m[st + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)), 0);
                    Fft(buf, false);
                    double bin = (double)rate / buf.Length;
                    var mag = new double[buf.Length / 2];
                    for (int k = 0; k < mag.Length; k++) mag[k] = Math.Log(buf[k].Magnitude + 1e-9);
                    double best = double.MinValue, bf = 0;
                    for (double f = 25; f <= 300; f += 0.25)
                    {
                        double sc = 0;
                        for (int h = 1; h <= 6; h++) { int k = (int)Math.Round(f * h / bin); if (k < mag.Length) sc += Math.Max(mag[k], Math.Max(mag[k - 1], mag[k + 1])); }
                        // penalise sub-harmonic picks: compare against half-frequency odd harmonics
                        double sub = 0;
                        for (int h = 1; h <= 6; h++) { int k = (int)Math.Round(f * (h - 0.5) / bin); if (k > 1 && k < mag.Length) sub += mag[k]; }
                        sc -= 0.5 * sub;
                        if (sc > best) { best = sc; bf = f; }
                    }
                    Console.WriteLine($"{(st + N / 2.0) / rate:F2}s {bf:F1} Hz");
                    if (st + N > m.Length) break;
                }
                return 0;
            }
            case "bandsolo":
            {
                // bandsolo <in> <out> <loHz> <hiHz>: keeps only lo..hi (raised-cosine edges, 1/6 octave), for listening
                var (x, rate) = ReadWav(a[1]);
                float lo = float.Parse(a[3]), hi = float.Parse(a[4]);
                int N = TN, hop = THop, half = N / 2; float binHz = (float)rate / N;
                var g = new double[half];
                double edge = Math.Pow(2, 1 / 6.0);
                for (int k = 0; k < half; k++)
                {
                    double f = Math.Max(k * binHz, 1);
                    double up = f <= lo / edge ? 0 : f >= lo ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * Math.Log(f / (lo / edge)) / Math.Log(edge));
                    double dn = f >= hi * edge ? 0 : f <= hi ? 1 : 0.5 + 0.5 * Math.Cos(Math.PI * Math.Log(f / hi) / Math.Log(edge));
                    g[k] = (lo <= 0 ? 1 : up) * dn;
                }
                var win = new double[N];
                for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
                double norm = 0; for (int i = 0; i < N; i += hop) norm += win[i] * win[i];
                int len = x[0].Length;
                var res = new float[x.Length][];
                float peak = 0;
                for (int c = 0; c < x.Length; c++)
                {
                    var xp = new double[len + 2 * N]; for (int i = 0; i < len; i++) xp[i + N] = x[c][i];
                    var y = new double[xp.Length]; var buf = new Complex[N];
                    for (int st = 0; st + N <= xp.Length; st += hop)
                    {
                        for (int i = 0; i < N; i++) buf[i] = new Complex(xp[st + i] * win[i], 0);
                        Fft(buf, false);
                        for (int k = 0; k < half; k++) { buf[k] *= g[k]; if (k > 0) buf[N - k] *= g[k]; }
                        buf[half] = 0;
                        Fft(buf, true);
                        for (int i = 0; i < N; i++) y[st + i] += buf[i].Real * win[i] / norm;
                    }
                    res[c] = new float[len];
                    for (int i = 0; i < len; i++) { res[c][i] = (float)y[i + N]; peak = Math.Max(peak, Math.Abs(res[c][i])); }
                }
                // normalise each solo to -3 dBFS peak so quiet bands are audible
                float gain = peak > 0 ? 0.707f / peak : 1;
                foreach (var r in res) for (int i = 0; i < r.Length; i++) r[i] *= gain;
                WriteWav(a[2], res, rate);
                return 0;
            }
            case "linetrack":
            {
                // linetrack <in> <loHz> <hiHz> [out.txt]: Viterbi line through the band; reports mean prominence on the
                // path vs the same path shifted +-6% / +-10% (noise reference). A real line stands well above the shifted ones.
                var (x, rate) = ReadWav(a[1]);
                var s = Stft(Mono(x), TN, THop);
                float binHz = (float)rate / TN;
                var p = TrackDp(s, (int)(float.Parse(a[2]) / binHz), (int)(float.Parse(a[3]) / binHz), 1.5f, 6);
                double On(float mul) { double acc = 0; for (int f = 0; f < s.Length; f++) acc += PromAt(s[f], p[f] * mul); return acc / s.Length; }
                double on = On(1), off = (On(0.94f) + On(1.06f) + On(0.90f) + On(1.10f)) / 4;
                Console.WriteLine($"{a[2]}-{a[3]}: path {p.Min() * binHz:F0}..{p.Max() * binHz:F0} Hz, on-path {on:F1} dB, shifted {off:F1} dB, contrast {on - off:F1} dB");
                if (a.Length > 4)
                {
                    using var w = new StreamWriter(a[4]);
                    for (int f = 0; f < s.Length; f++) w.WriteLine($"{(f * THop + TN / 2f) / rate:F3} {p[f] * binHz:F0} {PromAt(s[f], p[f]):F1}");
                }
                return 0;
            }
            case "track":
                foreach (var (t, hz, prom) in Track(a[1], float.Parse(a[2]), float.Parse(a[3])))
                    Console.WriteLine($"{t,6:F3}s {hz,7:F0} Hz  +{prom:F1} dB");
                return 0;
            case "dewhine":
                // dewhine <in> <out> <loHz> <hiHz> <widthFrac> <harmonics> [fromSec] [toSec]
                Dewhine(a[1], a[2], float.Parse(a[3]), float.Parse(a[4]), float.Parse(a[5]), int.Parse(a[6]),
                    a.Length > 7 ? float.Parse(a[7]) : 0f, a.Length > 8 ? float.Parse(a[8]) : 1e9f);
                return 0;
            case "detone":
                // detone <in> <out> <loHz> <hiHz> <thresholdDb> <fromSec> <toSec>
                Detone(a[1], a[2], float.Parse(a[3]), float.Parse(a[4]), float.Parse(a[5]), float.Parse(a[6]), float.Parse(a[7]));
                return 0;
            case "sub":
            {
                // sub <a> <b> <out>: a - b, same length/rate
                var (x, r) = ReadWav(a[1]); var (y, _) = ReadWav(a[2]);
                for (int c = 0; c < x.Length; c++) for (int i = 0; i < x[c].Length; i++) x[c][i] -= y[c][i];
                WriteWav(a[3], x, r); return 0;
            }
            case "peak":
            {
                var (x, _) = ReadWav(a[1]); float pk = 0; double e = 0; long n = 0;
                foreach (var c in x) foreach (var v in c) { pk = Math.Max(pk, Math.Abs(v)); e += v * v; n++; }
                Console.WriteLine($"peak {20 * Math.Log10(pk):F1} dBFS, rms {10 * Math.Log10(e / n):F1} dBFS"); return 0;
            }
            default: Console.WriteLine("unknown command"); return 1;
        }
    }

    /// <summary>
    /// Removes a gliding tonal whine (e.g. a turbo whistle): traces it with TrackDp on the mono mix, then in
    /// each channel's STFT pulls the bins within +-widthFrac of f0 (and of its harmonics) down to the median
    /// level of the bins just outside the notch, keeping phase. Weighted overlap-add resynthesis.
    /// </summary>
    static void Dewhine(string inp, string outp, float lo, float hi, float widthFrac, int harmonics, float t0, float t1)
    {
        var (ch, rate) = ReadWav(inp);
        var sMono = Stft(Mono(ch), TN, THop);
        float binHz = (float)rate / TN;
        var track = TrackDp(sMono, (int)(lo / binHz), (int)(hi / binHz), 1.5f, 6);
        int N = TN, hop = THop, half = N / 2;
        var win = new double[N];
        for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)); // sqrt-Hann both sides
        double norm = 0; for (int i = 0; i < N; i += hop) norm += win[i] * win[i];
        int len = ch[0].Length;
        var result = new float[ch.Length][];
        double removed = 0, total = 0;
        for (int c = 0; c < ch.Length; c++)
        {
            // pad so every sample is covered by full overlap
            var x = new double[len + 2 * N];
            for (int i = 0; i < len; i++) x[i + N] = ch[c][i];
            var y = new double[x.Length];
            var buf = new Complex[N];
            for (int start = 0; start + N <= x.Length; start += hop)
            {
                for (int i = 0; i < N; i++) buf[i] = new Complex(x[start + i] * win[i], 0);
                Fft(buf, false);
                double tc = (start - N + N / 2.0) / rate;
                // track frame for this time (track frames centre at f*hop + N/2 in unpadded time)
                int tf = (int)Math.Round((start - N) / (double)hop);
                tf = Math.Clamp(tf, 0, track.Length - 1);
                // fade the effect in/out at the requested range edges (50 ms)
                double amount = Math.Clamp(Math.Min(tc - t0, t1 - tc) / 0.05 + 1, 0, 1);
                if (amount > 0)
                {
                    var mag = new double[half];
                    for (int k = 0; k < half; k++) mag[k] = buf[k].Magnitude;
                    for (int h = 1; h <= harmonics; h++)
                    {
                        double fb = track[tf] * h;
                        int a = (int)Math.Floor(fb * (1 - widthFrac)), b = (int)Math.Ceiling(fb * (1 + widthFrac));
                        if (b + 30 >= half) break;
                        int span = b - a + 1;
                        var nb = new System.Collections.Generic.List<double>();
                        for (int k = a - span - 4; k < a; k++) nb.Add(mag[k]);
                        for (int k = b + 1; k <= b + span + 4; k++) nb.Add(mag[k]);
                        nb.Sort();
                        double target = nb[nb.Count / 2];
                        for (int k = a; k <= b; k++)
                        {
                            if (mag[k] <= target) continue;
                            double g = target / mag[k];
                            g = 1 - amount * (1 - g);
                            total += mag[k] * mag[k]; removed += mag[k] * mag[k] * (1 - g * g);
                            buf[k] *= g;
                            if (k > 0) buf[N - k] *= g;
                        }
                    }
                }
                Fft(buf, true);
                for (int i = 0; i < N; i++) y[start + i] += buf[i].Real * win[i] / norm;
            }
            result[c] = new float[len];
            for (int i = 0; i < len; i++) result[c][i] = (float)y[i + N];
        }
        WriteWav(outp, result, rate);
        // difference file for listening to what was taken out
        var diff = new float[ch.Length][];
        for (int c = 0; c < ch.Length; c++) { diff[c] = new float[len]; for (int i = 0; i < len; i++) diff[c][i] = ch[c][i] - result[c][i]; }
        WriteWav(Path.ChangeExtension(outp, null) + "_removed.wav", diff, rate);
        Console.WriteLine($"track {track.Min() * binHz:F0}..{track.Max() * binHz:F0} Hz; energy pulled from notch bins: {10 * Math.Log10(1 - removed / Math.Max(total, 1e-12)):F1} dB");
    }

    /// <summary>
    /// One-shot throttle-tap rev bridging idle and low, built like an engine sound player: the idle loop is played
    /// faster as revs rise (pitch P(t) relative to idle, 1 -> lowRatio by peakSec, ease-out), then crossfades into
    /// the low off-throttle loop played at P/lowRatio as revs fall back exponentially toward idle. Loudness: 20 ms
    /// fade-in, peakGainDb around the peak, then decayDbPerSec, with a 120 ms fade to silence at the end (an overlay,
    /// like the V6/V12 revs). Loops wrap; playback uses cubic interpolation.
    /// </summary>
    static void MakeRev(string idlePath, string offPath, string outPath, double lowRatio, double peakT, double length, double peakGainDb, double decay)
    {
        var (idle, rate) = ReadWav(idlePath);
        var (off, rate2) = ReadWav(offPath);
        if (rate2 != rate) throw new Exception("sample rates differ");
        int n = (int)(length * rate), C = idle.Length;
        // optional hold at low revs before the fall: REV_HOLD=<seconds>
        double hold = double.Parse(Environment.GetEnvironmentVariable("REV_HOLD") ?? "0"), fallT = peakT + hold;
        // optional top pitch above the low loop's own pitch: REV_PEAK=<pitch vs idle> (default = lowRatio)
        double peak = double.Parse(Environment.GetEnvironmentVariable("REV_PEAK") ?? lowRatio.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var outp = new float[C][];
        for (int c = 0; c < C; c++) outp[c] = new float[n];
        double P(double t)
        {
            if (t <= peakT) { double u = t / peakT; return 1 + (peak - 1) * (1 - (1 - u) * (1 - u)); }   // ease-out rise
            if (t <= fallT) return peak;                                                                      // hold
            return 1 + (peak - 1) * Math.Exp(-(t - fallT) / 0.35);                                          // fall toward idle
        }
        double Gain(double t)
        {
            double db = t < peakT ? -3 + (peakGainDb + 3) * (t / peakT) : t < fallT ? peakGainDb - 1.0 * (t - peakT) / Math.Max(hold, 1e-6) : peakGainDb - (hold > 0 ? 1.0 : 0) - decay * Math.Max(0, t - fallT - 0.05);
            double g = Math.Pow(10, db / 20);
            if (t < 0.02) g *= t / 0.02;
            double tail = length - t; if (tail < 0.12) g *= 0.5 - 0.5 * Math.Cos(Math.PI * Math.Max(0, tail) / 0.12);
            return g;
        }
        double MixOff(double t) // weight of the off-throttle voice
        {
            double a0 = fallT - 0.08, a1 = fallT + 0.12;
            if (t <= a0) return 0; if (t >= a1) return 1;
            return 0.5 - 0.5 * Math.Cos(Math.PI * (t - a0) / (a1 - a0));
        }
        static float Cubic(float[] s, double pos)
        {
            int L = s.Length; int i = (int)Math.Floor(pos); double f = pos - i;
            float y0 = s[((i - 1) % L + L) % L], y1 = s[i % L], y2 = s[(i + 1) % L], y3 = s[(i + 2) % L];
            double a = -0.5 * y0 + 1.5 * y1 - 1.5 * y2 + 0.5 * y3, b = y0 - 2.5 * y1 + 2 * y2 - 0.5 * y3, cc = -0.5 * y0 + 0.5 * y2;
            return (float)(((a * f + b) * f + cc) * f + y1);
        }
        // start the off voice at a random-ish offset so it does not begin on the loop seam
        // optional on-throttle "load" layer during the rise: REV_LOAD=<loop>, REV_LOAD_RATIO=<its pitch vs idle>, REV_LOAD_MIX=<0..1>
        float[][] load = null; double loadRatio = 1, loadMix = 0;
        if (Environment.GetEnvironmentVariable("REV_LOAD") is string lp && lp.Length > 0)
        {
            load = ReadWav(lp).ch;
            loadRatio = double.Parse(Environment.GetEnvironmentVariable("REV_LOAD_RATIO") ?? "1.8");
            loadMix = double.Parse(Environment.GetEnvironmentVariable("REV_LOAD_MIX") ?? "0.6");
        }
        double LoadW(double t)
        {
            if (load == null) return 0;
            double up = Math.Clamp(t / 0.12, 0, 1), down = Math.Clamp((fallT + 0.12 - t) / 0.2, 0, 1);
            return loadMix * Math.Min(0.5 - 0.5 * Math.Cos(Math.PI * up), 0.5 - 0.5 * Math.Cos(Math.PI * down));
        }
        // optional turbo whine layer: REV_TURBO=<turbo loop>, REV_TURBO_DB=<level vs the engine, default -6>.
        // The turbo lags the engine: its speed T follows P with tau 0.25 s spooling up and 0.6 s winding down;
        // it plays at T/peak of its own pitch and its level grows with spool ((T-1)/(peak-1))^1.5.
        float[][] turbo = null; double turboGain = 0;
        if (Environment.GetEnvironmentVariable("REV_TURBO") is string tp && tp.Length > 0)
        {
            turbo = ReadWav(tp).ch;
            turboGain = Math.Pow(10, double.Parse(Environment.GetEnvironmentVariable("REV_TURBO_DB") ?? "-6", System.Globalization.CultureInfo.InvariantCulture) / 20);
        }
        double T = 1, posD = turbo != null ? turbo[0].Length * 0.23 : 0;
        double posA = 0, posB = off[0].Length * 0.37, posC = load != null ? load[0].Length * 0.61 : 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate, p = P(t), w = MixOff(t), g = Gain(t), lw = LoadW(t);
            if (turbo != null)
            {
                double tau = p > T ? 0.25 : 0.6;
                T += (p - T) / (tau * rate);
                double spool = Math.Pow(Math.Clamp((T - 1) / (peak - 1), 0, 1), 1.5);
                // turbo keeps its own fade: only the end-of-file fade from Gain() applies, so it can outlast the engine decay a little
                double tail = length - t, tg = tail < 0.12 ? 0.5 - 0.5 * Math.Cos(Math.PI * Math.Max(0, tail) / 0.12) : 1;
                double gd = turboGain * spool * tg * Math.Pow(10, peakGainDb / 20) * Math.Min(1, Math.Exp(-Math.Max(0, t - fallT - 0.3) * 2.2));
                for (int c = 0; c < C; c++) outp[c][i] += (float)(gd * Cubic(turbo[Math.Min(c, turbo.Length - 1)], posD));
                posD += T / peak;
            }
            // equal-power mix of three voices: off takes w; the rest splits between idle and load
            double ga = Math.Sqrt((1 - w) * (1 - lw)), gc = Math.Sqrt((1 - w) * lw), gb = Math.Sqrt(w);
            for (int c = 0; c < C; c++)
            {
                float va = Cubic(idle[c], posA), vb = Cubic(off[Math.Min(c, off.Length - 1)], posB);
                float vc = load != null ? Cubic(load[Math.Min(c, load.Length - 1)], posC) : 0;
                outp[c][i] += (float)(g * (ga * va + gb * vb + gc * vc));
            }
            posA += p; posB += p / lowRatio; posC += p / loadRatio;
        }
        // ceiling: never write above -1 dBFS (loud source loops would otherwise clip); quieter revs are untouched
        float pk = 0; foreach (var ch in outp) foreach (var v in ch) pk = Math.Max(pk, Math.Abs(v));
        float ceil = (float)Math.Pow(10, -1 / 20.0);
        if (pk > ceil) foreach (var ch in outp) for (int i = 0; i < ch.Length; i++) ch[i] *= ceil / pk;
        WriteWav(outPath, outp, rate);
        Console.WriteLine($"rev: {length:F2} s, pitch 1 -> {lowRatio:F2}x at {peakT:F2} s, back toward idle; crossfade to off-throttle {peakT - 0.08:F2}-{peakT + 0.12:F2} s");
    }

    internal static float CubicWrap(float[] s, double pos)
    {
        int L = s.Length; int i = (int)Math.Floor(pos); double f = pos - i;
        float y0 = s[((i - 1) % L + L) % L], y1 = s[(i % L + L) % L], y2 = s[((i + 1) % L + L) % L], y3 = s[((i + 2) % L + L) % L];
        double a = -0.5 * y0 + 1.5 * y1 - 1.5 * y2 + 0.5 * y3, b = y0 - 2.5 * y1 + 2 * y2 - 0.5 * y3, cc = -0.5 * y0 + 0.5 * y2;
        return (float)(((a * f + b) * f + cc) * f + y1);
    }

    // ---------- log-frequency spectra for pitch-ratio estimates ----------
    const double LsLo = 60, LsHi = 3000; const int LsPerOct = 96;
    static readonly System.Collections.Generic.Dictionary<string, (float[][], int)> wavCache = new();

    /// <summary>Average log-magnitude spectrum on a log-frequency axis over t0..t0+len, spectral tilt removed.</summary>
    internal static double[] LogSpec(string path, double t0, double len)
    {
        if (!wavCache.TryGetValue(path, out var w)) wavCache[path] = w = ReadWav(path);
        var (ch, rate) = w;
        var m = Mono(ch);
        int N = 8192, hop = 1024;
        int i0 = Math.Max(0, (int)(t0 * rate)), i1 = Math.Min(m.Length, len > 1e6 ? m.Length : (int)((t0 + len) * rate));
        var pow = new double[N / 2]; int frames = 0;
        var buf = new Complex[N];
        for (int st = i0; st == i0 || st + N <= i1; st += hop)
        {
            for (int i = 0; i < N; i++) { int j = st + i; buf[i] = new Complex(j < m.Length ? m[j] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)) : 0, 0); }
            Fft(buf, false);
            for (int k = 0; k < N / 2; k++) pow[k] += buf[k].Magnitude * buf[k].Magnitude;
            frames++;
            if (st + N > i1) break;
        }
        int bins = (int)(Math.Log2(LsHi / LsLo) * LsPerOct);
        var r = new double[bins];
        double binHz = (double)rate / N;
        for (int b = 0; b < bins; b++)
        {
            double f = LsLo * Math.Pow(2, (double)b / LsPerOct), k = f / binHz;
            int k0 = (int)k; double u = k - k0;
            r[b] = Math.Log((pow[k0] * (1 - u) + pow[k0 + 1] * u) / frames + 1e-18);
        }
        // remove tilt: subtract a 1-octave moving average so harmonic pattern dominates
        var o = new double[bins];
        for (int b = 0; b < bins; b++)
        {
            double s = 0; int c = 0;
            for (int j = Math.Max(0, b - LsPerOct / 2); j < Math.Min(bins, b + LsPerOct / 2); j++) { s += r[j]; c++; }
            o[b] = r[b] - s / c;
        }
        return o;
    }

    /// <summary>Pitch ratio b/a maximising correlation of the two log-frequency patterns (shift range 0.5x..2x).</summary>
    internal static double BestShift(double[] a, double[] b)
    {
        double best = double.MinValue; int bs = 0;
        for (int s = -LsPerOct; s <= LsPerOct; s++)
        {
            double acc = 0, na = 0, nb = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int j = i + s; if (j < 0 || j >= b.Length) continue;
                acc += a[i] * b[j]; na += a[i] * a[i]; nb += b[j] * b[j];
            }
            double c = acc / Math.Sqrt(na * nb + 1e-18);
            if (c > best) { best = c; bs = s; }
        }
        return Math.Pow(2, (double)bs / LsPerOct);
    }

    // ---------- WAV I/O (16-bit PCM) ----------
    internal static (float[][] ch, int rate) ReadWav(string path)
    {
        var b = File.ReadAllBytes(path);
        int p = 12, chans = 0, rate = 0, bits = 0;
        while (p < b.Length - 8)
        {
            string id = System.Text.Encoding.ASCII.GetString(b, p, 4);
            int sz = BitConverter.ToInt32(b, p + 4);
            if (id == "fmt ") { chans = BitConverter.ToInt16(b, p + 10); rate = BitConverter.ToInt32(b, p + 12); bits = BitConverter.ToInt16(b, p + 22); }
            if (id == "data")
            {
                if (bits != 16) throw new Exception("16-bit only");
                int n = sz / (2 * chans);
                var ch = new float[chans][];
                for (int c = 0; c < chans; c++) ch[c] = new float[n];
                for (int i = 0; i < n; i++)
                    for (int c = 0; c < chans; c++)
                        ch[c][i] = BitConverter.ToInt16(b, p + 8 + (i * chans + c) * 2) / 32768f;
                return (ch, rate);
            }
            p += 8 + sz + (sz & 1);
        }
        throw new Exception("no data");
    }

    internal static void WriteWav(string path, float[][] ch, int rate)
    {
        int n = ch[0].Length, c = ch.Length;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + n * c * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)c); w.Write(rate); w.Write(rate * c * 2); w.Write((short)(c * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(n * c * 2);
        for (int i = 0; i < n; i++)
            for (int k = 0; k < c; k++)
                w.Write((short)Math.Clamp(MathF.Round(ch[k][i] * 32767f), -32768, 32767));
    }

    // ---------- FFT ----------
    internal static void Fft(Complex[] x, bool inverse)
    {
        int n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
            var wl = new Complex(Math.Cos(ang), Math.Sin(ang));
            for (int i = 0; i < n; i += len)
            {
                var w = Complex.One;
                for (int k = 0; k < len / 2; k++)
                {
                    var u = x[i + k]; var v = x[i + k + len / 2] * w;
                    x[i + k] = u + v; x[i + k + len / 2] = u - v; w *= wl;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) x[i] /= n;
    }

    internal static float[] Mono(float[][] ch)
    {
        var m = new float[ch[0].Length];
        for (int i = 0; i < m.Length; i++) { float s = 0; foreach (var c in ch) s += c[i]; m[i] = s / ch.Length; }
        return m;
    }

    /// <summary>Magnitude STFT in dB, [frame][bin].</summary>
    internal static float[][] Stft(float[] x, int n, int hop)
    {
        int frames = Math.Max(1, (x.Length - n) / hop + 1);
        var r = new float[frames][];
        var buf = new Complex[n];
        for (int f = 0; f < frames; f++)
        {
            for (int i = 0; i < n; i++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n);
                buf[i] = new Complex(x[f * hop + i] * w, 0);
            }
            Fft(buf, false);
            r[f] = new float[n / 2];
            for (int k = 0; k < n / 2; k++) r[f][k] = (float)(20 * Math.Log10(buf[k].Magnitude / (n / 4.0) + 1e-9));
        }
        return r;
    }

    // ---------- spectrogram image (24-bit BMP) ----------
    static void Spec(string wav, string bmp, float maxHz, float minHz, bool whiten = false)
    {
        var (ch, rate) = ReadWav(wav);
        var m = Mono(ch);
        int n = 4096, hop = Math.Max(64, (m.Length - n) / 900 / 64 * 64);
        var s = Stft(m, n, hop);
        int H = 600, W = s.Length;
        float binHz = (float)rate / n;
        var img = new byte[W * H * 3];
        float[] rowNorm = null;
        if (Environment.GetEnvironmentVariable("SPEC_ROWNORM") == "1")
        {
            // each frequency row relative to its own median over time: shows how energy moves
            rowNorm = new float[n / 2];
            var col = new float[W];
            for (int k = 0; k < n / 2; k++) { for (int x = 0; x < W; x++) col[x] = s[x][k]; Array.Sort(col); rowNorm[k] = col[W / 2]; }
        }
        float top = s.Max(f => f.Max()), floor = top - 90;
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
            {
                // log frequency axis 40 Hz .. maxHz
                double hz = minHz * Math.Pow(maxHz / minHz, (double)y / (H - 1));
                int k = Math.Min(n / 2 - 1, (int)(hz / binHz));
                float v = rowNorm != null ? Math.Clamp((s[x][k] - rowNorm[k] + 6f) / 24f, 0, 1) : whiten ? Math.Clamp((s[x][k] - LocalMedian(s[x], k)) / (Environment.GetEnvironmentVariable("SPEC_RANGE") is string sr ? float.Parse(sr) : 20f), 0, 1) : Math.Clamp((s[x][k] - floor) / 90f, 0, 1);
                var (r, g, b) = Heat(v);
                int o = (y * W + x) * 3; img[o] = b; img[o + 1] = g; img[o + 2] = r;
            }
        // optional overlay: a track file of "seconds hz" lines, drawn in cyan
        var trackFile = Environment.GetEnvironmentVariable("SPEC_TRACK");
        if (!string.IsNullOrEmpty(trackFile))
            foreach (var line in File.ReadAllLines(trackFile))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2) continue;
                double t = double.Parse(p[0]), hz = double.Parse(p[1]);
                int x = (int)Math.Round((t * rate - n / 2.0) / hop);
                if (x < 0 || x >= W || hz < minHz || hz > maxHz) continue;
                int y = (int)Math.Round(Math.Log(hz / minHz) / Math.Log(maxHz / minHz) * (H - 1));
                for (int dy = -1; dy <= 1; dy++) { int yy = Math.Clamp(y + dy, 0, H - 1); int o = (yy * W + x) * 3; img[o] = 255; img[o + 1] = 255; img[o + 2] = 0; }
            }
        // frequency gridlines every octave from 125 Hz
        for (double hz = 500; hz < maxHz; hz *= Math.Sqrt(2))
        {
            if (hz < minHz) continue; int y = (int)Math.Round(Math.Log(hz / minHz) / Math.Log(maxHz / minHz) * (H - 1));
            for (int x = 0; x < W; x += 4) { int o = (y * W + x) * 3; img[o] = img[o + 1] = img[o + 2] = 255; }
        }
        WriteBmp(bmp, W, H, img);
        Console.WriteLine($"{Path.GetFileName(wav)}: {W} frames x {hop / (float)rate * 1000:F1} ms, gridlines at 125,250,500,1k,2k,4k,8k,16k Hz (bottom up), log axis 40..{maxHz} Hz");
    }

    static float LocalMedian(float[] f, int k)
    {
        var w = new float[61];
        for (int j = -30; j <= 30; j++) w[j + 30] = f[Math.Clamp(k + j, 0, f.Length - 1)];
        Array.Sort(w); return w[30];
    }

    static (byte, byte, byte) Heat(float v)
    {
        float r = Math.Clamp(v * 3f, 0, 1), g = Math.Clamp(v * 3f - 1f, 0, 1), b = Math.Clamp(v * 3f - 2f, 0, 1);
        return ((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    static void WriteBmp(string path, int w, int h, byte[] rgb)
    {
        int stride = (w * 3 + 3) & ~3;
        using var o = new BinaryWriter(File.Create(path));
        o.Write("BM"u8); o.Write(54 + stride * h); o.Write(0); o.Write(54);
        o.Write(40); o.Write(w); o.Write(h); o.Write((short)1); o.Write((short)24); o.Write(0); o.Write(stride * h); o.Write(2835); o.Write(2835); o.Write(0); o.Write(0);
        var row = new byte[stride];
        for (int y = 0; y < h; y++) { Array.Copy(rgb, y * w * 3, row, 0, w * 3); o.Write(row); }
    }

    /// <summary>
    /// Flattens every tonal peak in a band over a time range: bins standing more than thresholdDb above the
    /// median of their +-20-bin neighbourhood are pulled down to that median (gain smoothed over +-2 bins so a
    /// peak's skirts go too). Phase kept; same sqrt-Hann overlap-add as Dewhine. Edges fade over 50 ms.
    /// </summary>
    static void Detone(string inp, string outp, float lo, float hi, float thrDb, float t0, float t1)
    {
        var (ch, rate) = ReadWav(inp);
        int N = TN, hop = THop, half = N / 2;
        float binHz = (float)rate / N;
        int k0 = (int)(lo / binHz), k1 = (int)(hi / binHz);
        double thr = Math.Pow(10, thrDb / 20);
        var win = new double[N];
        for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
        double norm = 0; for (int i = 0; i < N; i += hop) norm += win[i] * win[i];
        int len = ch[0].Length;
        var result = new float[ch.Length][];
        for (int c = 0; c < ch.Length; c++)
        {
            var x = new double[len + 2 * N];
            for (int i = 0; i < len; i++) x[i + N] = ch[c][i];
            var y = new double[x.Length];
            var buf = new Complex[N];
            for (int start = 0; start + N <= x.Length; start += hop)
            {
                for (int i = 0; i < N; i++) buf[i] = new Complex(x[start + i] * win[i], 0);
                Fft(buf, false);
                double tc = (start - N + N / 2.0) / rate;
                double amount = Math.Clamp(Math.Min(tc - t0, t1 - tc) / 0.05 + 1, 0, 1);
                if (amount > 0)
                {
                    var mag = new double[half];
                    for (int k = 0; k < half; k++) mag[k] = buf[k].Magnitude;
                    var g = new double[half];
                    for (int k = 0; k < half; k++) g[k] = 1;
                    var nb = new double[41];
                    for (int k = k0; k <= k1; k++)
                    {
                        for (int j = -20; j <= 20; j++) nb[j + 20] = mag[k + j];
                        Array.Sort(nb);
                        double med = nb[20];
                        if (mag[k] > med * thr) g[k] = med / mag[k];
                    }
                    // spread each cut to its neighbours (min over +-2)
                    var gs = (double[])g.Clone();
                    for (int k = k0; k <= k1; k++)
                        for (int j = -2; j <= 2; j++)
                        {
                            double spread = Math.Sqrt(g[k + j]); // half the cut (in dB) on the skirts
                            if (j != 0 && spread < gs[k]) gs[k] = spread;
                        }
                    for (int k = k0; k <= k1; k++)
                    {
                        double gg = 1 - amount * (1 - gs[k]);
                        buf[k] *= gg; buf[N - k] *= gg;
                    }
                }
                Fft(buf, true);
                for (int i = 0; i < N; i++) y[start + i] += buf[i].Real * win[i] / norm;
            }
            result[c] = new float[len];
            for (int i = 0; i < len; i++) result[c][i] = (float)y[i + N];
        }
        WriteWav(outp, result, rate);
    }

    // ---------- strongest tonal line per frame in a band: (time, Hz, prominence over local median) ----------
    internal const int TN = 4096, THop = 512;
    internal static (float t, float hz, float prom)[] Track(string wav, float lo, float hi)
    {
        var (ch, rate) = ReadWav(wav);
        var s = Stft(Mono(ch), TN, THop);
        float binHz = (float)rate / TN;
        int k0 = (int)(lo / binHz), k1 = (int)(hi / binHz);
        var r = new (float, float, float)[s.Length];
        for (int f = 0; f < s.Length; f++)
        {
            float best = -999; int bk = k0;
            for (int k = k0; k <= k1; k++)
            {
                var win = new float[41];
                for (int j = -20; j <= 20; j++) win[j + 20] = s[f][Math.Clamp(k + j, 0, s[f].Length - 1)];
                Array.Sort(win);
                float p = s[f][k] - win[20];
                if (p > best) { best = p; bk = k; }
            }
            // parabolic refinement
            float a = s[f][bk - 1], b = s[f][bk], c = s[f][bk + 1];
            float d = 0.5f * (a - c) / (a - 2 * b + c + 1e-9f);
            r[f] = ((f * THop + TN / 2f) / rate, (bk + d) * binHz, best);
        }
        return r;
    }

    /// <summary>
    /// Turns down a moving hiss band along a path ("seconds hz ..." lines, median-smoothed over +-smoothFrames).
    /// Per frame the band is fc*(1 +- w); the level just outside it on both sides (median of a 4-bin-smoothed
    /// dB spectrum over half a band width) is interpolated across it, and whatever stands above that line is
    /// cut back to it, weighted by a raised cosine so the band edges blend. Where there is no hiss, no cut.
    /// </summary>
    static void Dehiss(string inp, string outp, string pathFile, float w, int smoothFrames)
    {
        var (ch, rate) = ReadWav(inp);
        var pts = File.ReadAllLines(pathFile).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length >= 2).Select(p => (t: double.Parse(p[0]), hz: double.Parse(p[1]))).ToArray();
        var raw = pts.Select(p => p.hz).ToArray();
        var smooth = new double[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            var win = raw.Skip(Math.Max(0, i - smoothFrames)).Take(2 * smoothFrames + 1).OrderBy(v => v).ToArray();
            smooth[i] = win[win.Length / 2];
        }
        double FcAt(double t)
        {
            if (t < pts[0].t - 0.05 || t > pts[^1].t + 0.05) return double.NaN; // outside the path: untouched
            if (t <= pts[0].t) return smooth[0];
            for (int i = 1; i < pts.Length; i++)
                if (t <= pts[i].t) { double u = (t - pts[i - 1].t) / (pts[i].t - pts[i - 1].t); return smooth[i - 1] + u * (smooth[i] - smooth[i - 1]); }
            return smooth[^1];
        }
        int N = TN, hop = THop, half = N / 2;
        float binHz = (float)rate / N;
        var win2 = new double[N];
        for (int i = 0; i < N; i++) win2[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
        double norm = 0; for (int i = 0; i < N; i += hop) norm += win2[i] * win2[i];
        int len = ch[0].Length;
        var result = new float[ch.Length][];
        double cutSum = 0; int cutN = 0;
        for (int c = 0; c < ch.Length; c++)
        {
            var x = new double[len + 2 * N];
            for (int i = 0; i < len; i++) x[i + N] = ch[c][i];
            var y = new double[x.Length];
            var buf = new Complex[N];
            var L = new double[half];
            for (int start = 0; start + N <= x.Length; start += hop)
            {
                for (int i = 0; i < N; i++) buf[i] = new Complex(x[start + i] * win2[i], 0);
                Fft(buf, false);
                double tc = (start - N + N / 2.0) / rate;
                double fc = FcAt(tc);
                int a = double.IsNaN(fc) ? 0 : (int)(fc * (1 - w) / binHz), b = double.IsNaN(fc) ? 0 : (int)Math.Ceiling(fc * (1 + w) / binHz);
                int span = Math.Max(4, (b - a) / 2);
                if (!double.IsNaN(fc) && b + span + 4 < half && a - span - 4 > 0)
                {
                    for (int k = a - span - 4; k <= b + span + 4; k++)
                    {
                        double p = 0;
                        for (int j = -4; j <= 4; j++) p += buf[k + j].Magnitude * buf[k + j].Magnitude;
                        L[k] = 10 * Math.Log10(p / 9 + 1e-20);
                    }
                    double left = Median(L, a - span, a - 1), right = Median(L, b + 1, b + span);
                    for (int k = a; k <= b; k++)
                    {
                        double u = (k - a) / (double)(b - a);
                        double line = left + u * (right - left);
                        double excess = L[k] - line;
                        if (excess <= 0) continue;
                        double weight = 0.5 - 0.5 * Math.Cos(2 * Math.PI * Math.Clamp(u, 0, 1)); // 0 at edges, 1 at centre
                        weight = Math.Min(1, weight * 1.6);
                        double g = Math.Pow(10, -excess * weight / 20);
                        buf[k] *= g; buf[N - k] *= g;
                        cutSum += excess * weight; cutN++;
                    }
                }
                Fft(buf, true);
                for (int i = 0; i < N; i++) y[start + i] += buf[i].Real * win2[i] / norm;
            }
            result[c] = new float[len];
            for (int i = 0; i < len; i++) result[c][i] = (float)y[i + N];
        }
        WriteWav(outp, result, rate);
        Console.WriteLine($"mean cut where cut: {cutSum / Math.Max(1, cutN):F1} dB");
    }

    static double Median(double[] v, int from, int to)
    {
        var t = new double[to - from + 1];
        Array.Copy(v, from, t, 0, t.Length);
        Array.Sort(t); return t[t.Length / 2];
    }

    /// <summary>
    /// Centre of a moving energy band (a hiss, not a line): each bin is taken relative to its own median over
    /// time and to the frame's median across the band, smoothed over +-10 bins and +-3 frames, then a
    /// Viterbi path with a jump penalty. Returns the path in bins and its excess (dB) per frame.
    /// </summary>
    internal static (float[] bins, float[] excess) BandTrack(float[][] s, int k0, int k1)
    {
        int F = s.Length, K = k1 - k0 + 1;
        var rowMed = new float[K]; var col = new float[F];
        for (int k = 0; k < K; k++) { for (int f = 0; f < F; f++) col[f] = s[f][k0 + k]; Array.Sort(col); rowMed[k] = col[F / 2]; }
        var v = new float[F][];
        var tmp = new float[K];
        for (int f = 0; f < F; f++)
        {
            v[f] = new float[K];
            for (int k = 0; k < K; k++) tmp[k] = v[f][k] = s[f][k0 + k] - rowMed[k];
            Array.Sort(tmp); float fm = tmp[K / 2];
            for (int k = 0; k < K; k++) v[f][k] -= fm;
        }
        var sm = new float[F][];
        for (int f = 0; f < F; f++)
        {
            sm[f] = new float[K];
            for (int k = 0; k < K; k++)
            {
                double acc = 0; int c = 0;
                for (int df = -3; df <= 3; df++) for (int dk = -10; dk <= 10; dk++)
                {
                    int ff = f + df, kk = k + dk;
                    if (ff < 0 || ff >= F || kk < 0 || kk >= K) continue;
                    acc += v[ff][kk]; c++;
                }
                sm[f][k] = (float)(acc / c);
            }
        }
        var score = new float[F][]; var back = new int[F][];
        score[0] = (float[])sm[0].Clone(); back[0] = new int[K];
        const int maxJump = 8; const float pen = 0.4f;
        for (int f = 1; f < F; f++)
        {
            score[f] = new float[K]; back[f] = new int[K];
            for (int k = 0; k < K; k++)
            {
                float best = float.MinValue; int bj = k;
                for (int j = Math.Max(0, k - maxJump); j <= Math.Min(K - 1, k + maxJump); j++)
                {
                    float val = score[f - 1][j] - pen * Math.Abs(j - k);
                    if (val > best) { best = val; bj = j; }
                }
                score[f][k] = best + sm[f][k]; back[f][k] = bj;
            }
        }
        var path = new float[F]; var ex = new float[F];
        int cur = Array.IndexOf(score[F - 1], score[F - 1].Max());
        for (int f = F - 1; f >= 0; f--) { path[f] = k0 + cur; ex[f] = sm[f][cur]; cur = back[f][cur]; }
        return (path, ex);
    }

    /// <summary>Continuous tonal line through a band (Viterbi over prominence, jump penalty per bin).</summary>
    internal static float[] TrackDp(float[][] s, int k0, int k1, float jumpPenalty, int maxJump)
    {
        int F = s.Length, K = k1 - k0 + 1;
        var prom = new float[F][];
        for (int f = 0; f < F; f++)
        {
            prom[f] = new float[K];
            for (int k = 0; k < K; k++)
            {
                var win = new float[41];
                for (int j = -20; j <= 20; j++) win[j + 20] = s[f][Math.Clamp(k0 + k + j, 0, s[f].Length - 1)];
                Array.Sort(win);
                prom[f][k] = s[f][k0 + k] - win[20];
            }
        }
        var score = new float[F][]; var back = new int[F][];
        score[0] = (float[])prom[0].Clone(); back[0] = new int[K];
        for (int f = 1; f < F; f++)
        {
            score[f] = new float[K]; back[f] = new int[K];
            for (int k = 0; k < K; k++)
            {
                float best = float.MinValue; int bj = k;
                for (int j = Math.Max(0, k - maxJump); j <= Math.Min(K - 1, k + maxJump); j++)
                {
                    float v = score[f - 1][j] - jumpPenalty * Math.Abs(j - k);
                    if (v > best) { best = v; bj = j; }
                }
                score[f][k] = best + prom[f][k]; back[f][k] = bj;
            }
        }
        var path = new float[F];
        int cur = Array.IndexOf(score[F - 1], score[F - 1].Max());
        for (int f = F - 1; f >= 0; f--)
        {
            int bk = k0 + cur;
            float a = s[f][bk - 1], b = s[f][bk], c = s[f][bk + 1];
            path[f] = bk + 0.5f * (a - c) / (a - 2 * b + c + 1e-9f);
            cur = back[f][cur];
        }
        return path; // in bins
    }

    internal static float PromAt(float[] frame, float bin)
    {
        int k = (int)Math.Round(bin);
        if (k < 21 || k >= frame.Length - 21) return 0;
        var win = new float[41];
        for (int j = -20; j <= 20; j++) win[j + 20] = frame[k + j];
        Array.Sort(win);
        return Math.Max(frame[k - 1], Math.Max(frame[k], frame[k + 1])) - win[20];
    }

    static void TrackHarmonics(string wav, float lo, float hi)
    {
        var (ch, rate) = ReadWav(wav);
        var s = Stft(Mono(ch), TN, THop);
        float binHz = (float)rate / TN;
        var p = TrackDp(s, (int)(lo / binHz), (int)(hi / binHz), 1.5f, 6);
        Console.WriteLine("  time      f0    f0/2    f0    2f0    3f0   (prominence dB)");
        for (int f = 0; f < s.Length; f++)
            Console.WriteLine($"{(f * THop + TN / 2f) / rate,6:F3}s {p[f] * binHz,6:F0}  {PromAt(s[f], p[f] / 2),5:F1} {PromAt(s[f], p[f]),5:F1} {PromAt(s[f], p[f] * 2),5:F1} {PromAt(s[f], p[f] * 3),5:F1}");
    }

    // ---------- average spectrum, printed per 1/6 octave ----------
    static void Profile(string wav)
    {
        var (ch, rate) = ReadWav(wav);
        var s = Stft(Mono(ch), 8192, 2048);
        int bins = s[0].Length; float binHz = rate / 8192f;
        var avg = new double[bins];
        foreach (var f in s) for (int k = 0; k < bins; k++) avg[k] += Math.Pow(10, f[k] / 10);
        for (double lo = 50; lo < 20000; lo *= Math.Pow(2, 1 / 6.0))
        {
            double hi = lo * Math.Pow(2, 1 / 6.0), e = 0; int c = 0;
            for (int k = (int)(lo / binHz); k < Math.Min(bins, (int)(hi / binHz)); k++) { e += avg[k]; c++; }
            if (c == 0) continue;
            double db = 10 * Math.Log10(e / c / s.Length + 1e-18);
            Console.WriteLine($"{lo,7:F0} Hz {db,6:F1} dB {new string('#', Math.Max(0, (int)((db + 100) / 2)))}");
        }
    }
}
