using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Every sound of the mod, made from nothing but noise, sine waves and envelopes (no recordings). Each bank has a
/// recipe and five variations from different random seeds. Lengths, decay times and brightness were set by ear
/// and by the coarse figures Measure prints.
/// </summary>
static partial class Synth
{
    const int Rate = 44100;

    // ------------------------------------------------------------------ building blocks

    sealed class R
    {
        readonly Random r;
        public R(int seed) { r = new Random(seed); }
        public float U() => (float)r.NextDouble();
        public float N() => (float)(r.NextDouble() * 2 - 1);
        public float J(float v, float share) => v * (1f + share * N());
        public float Range(float a, float b) => a + (b - a) * U();
    }

    static float[] New(float seconds) => new float[(int)(seconds * Rate)];

    static void Add(float[] to, float[] x, float gain = 1f, float delay = 0f)
    {
        int d = (int)(delay * Rate);
        for (int i = 0; i < x.Length && i + d < to.Length; i++) to[i + d] += x[i] * gain;
    }

    /// <summary>Noise through a two-pole low-pass whose cutoff moves from f0 to f1 (time constant tau), then an envelope.</summary>
    static float[] SweptNoise(R r, float seconds, float f0, float f1, float tau, Func<float, float> env)
    {
        var x = New(seconds);
        double y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            float t = i / (float)Rate;
            double fc = f1 + (f0 - f1) * Math.Exp(-t / tau);
            double a = 1 - Math.Exp(-2 * Math.PI * fc / Rate);
            y1 += a * (r.N() - y1);
            y2 += a * (y1 - y2);
            x[i] = (float)y2 * env(t) * (float)Math.Sqrt(Rate / (2 * fc)) * 0.5f; // keep the level as the band narrows
        }
        return x;
    }

    /// <summary>Noise between two cutoffs (low-pass minus low-pass).</summary>
    static float[] BandNoise(R r, float seconds, float lo, float hi, Func<float, float> env)
    {
        var x = New(seconds);
        double al = 1 - Math.Exp(-2 * Math.PI * lo / Rate), ah = 1 - Math.Exp(-2 * Math.PI * hi / Rate), yl = 0, yh = 0;
        for (int i = 0; i < x.Length; i++)
        {
            float n = r.N();
            yl += al * (n - yl);
            yh += ah * (n - yh);
            x[i] = (float)(yh - yl) * env(i / (float)Rate);
        }
        return x;
    }

    /// <summary>A sine whose pitch falls from f0 to f1.</summary>
    static float[] Thump(float seconds, float f0, float f1, float pitchTau, float ampTau, float attack = 0.003f)
    {
        var x = New(seconds);
        double ph = 0;
        for (int i = 0; i < x.Length; i++)
        {
            float t = i / (float)Rate;
            double f = f1 + (f0 - f1) * Math.Exp(-t / pitchTau);
            ph += 2 * Math.PI * f / Rate;
            x[i] = (float)(Math.Sin(ph) * Math.Min(1f, t / attack) * Math.Exp(-t / ampTau));
        }
        return x;
    }

    /// <summary>A struck piece of metal: decaying partials at uneven ratios, each doubled slightly off pitch so it beats.</summary>
    static float[] Ring(R r, float seconds, float baseHz, int partials, float tau0, float spread = 0.35f, float tilt = 0.5f)
    {
        float[] ratios = { 1f, 1.59f, 2.14f, 2.83f, 3.61f, 4.30f, 5.42f, 6.90f, 8.70f, 10.6f, 12.9f };
        var x = New(seconds);
        for (int p = 0; p < Math.Min(partials, ratios.Length); p++)
        {
            float f = r.J(baseHz * ratios[p], 0.04f);
            if (f > Rate * 0.45f) break;
            float tau = tau0 / (1f + spread * p) * r.Range(0.75f, 1.25f);
            float amp = r.Range(0.5f, 1f) / (1f + tilt * p);
            float f2 = f * (1f + r.Range(0.002f, 0.007f)), ph1 = r.U() * 6.283f, ph2 = r.U() * 6.283f;
            int n = Math.Min(x.Length, (int)(tau * 7f * Rate));
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                x[i] += amp * (float)Math.Exp(-t / tau) * (float)(Math.Sin(6.2831853 * f * t + ph1) + 0.6 * Math.Sin(6.2831853 * f2 * t + ph2));
            }
        }
        return x;
    }

    /// <summary>Scattered short grains of noise (falling fragments, dirt), thinning out over the given time.</summary>
    static float[] Grains(R r, float seconds, float rate0, float span, float lo, float hi, float grainMs0, float grainMs1)
    {
        var x = New(seconds);
        float t = 0.01f;
        while (t < span)
        {
            float density = rate0 * (1f - t / span) * (1f - t / span) + 2f;
            t += -MathF.Log(Math.Max(1e-4f, r.U())) / density;
            if (t >= seconds) break;
            float len = r.Range(grainMs0, grainMs1) / 1000f, amp = r.Range(0.2f, 1f) * (1f - 0.7f * t / span);
            var g = BandNoise(r, len * 4f, r.J(lo, 0.3f), r.J(hi, 0.3f), u => MathF.Exp(-u / len));
            Add(x, g, amp, t);
        }
        return x;
    }

    /// <summary>Slow random wobble around 1 (rumble that is not steady).</summary>
    static void Wobble(R r, float[] x, float depth, float hz)
    {
        float a = r.U() * 6.28f, b = r.U() * 6.28f, c = r.U() * 6.28f;
        for (int i = 0; i < x.Length; i++)
        {
            float t = i / (float)Rate;
            x[i] *= 1f + depth * (0.5f * MathF.Sin(6.2832f * hz * t + a) + 0.3f * MathF.Sin(6.2832f * hz * 2.3f * t + b) + 0.2f * MathF.Sin(6.2832f * hz * 5.1f * t + c));
        }
    }

    /// <summary>The blow itself: a broadband snap and a hard, short knock whose pitch drops (mass meeting mass).</summary>
    static float[] Knock(R r, float hz, float weight)
    {
        var x = New(0.25f);
        Add(x, BandNoise(r, 0.03f, 150f, 15000f, Exp(0.0025f, 0.0002f)), 1.0f);
        Add(x, Thump(0.2f, r.J(hz * 2.6f, 0.08f), hz, 0.012f, 0.028f + 0.02f * weight, 0.0008f), 1.3f);
        Add(x, BandNoise(r, 0.12f, 180f, 1400f, Exp(0.018f + 0.012f * weight, 0.0005f)), 0.9f);
        return x;
    }

    // ------------------------------------------------------------------ space and unevenness

    static void Fft(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? -1 : 1), wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }

    static float[] Convolve(float[] x, float[] h)
    {
        int n = 1; while (n < x.Length + h.Length) n <<= 1;
        var ar = new double[n]; var ai = new double[n]; var br = new double[n]; var bi = new double[n];
        for (int i = 0; i < x.Length; i++) ar[i] = x[i];
        for (int i = 0; i < h.Length; i++) br[i] = h[i];
        Fft(ar, ai, false); Fft(br, bi, false);
        for (int i = 0; i < n; i++) { double r = ar[i] * br[i] - ai[i] * bi[i]; ai[i] = ar[i] * bi[i] + ai[i] * br[i]; ar[i] = r; }
        Fft(ar, ai, true);
        var y = new float[x.Length];
        for (int i = 0; i < y.Length; i++) y[i] = (float)ar[i];
        return y;
    }

    /// <summary>
    /// The place a sound happens in: open ground with things standing around. A made-up response (no recording):
    /// a few dozen separate reflections in the first quarter second, then a dense tail of noise that gets darker
    /// as it dies. room scales its size. The same response family is put on every sound, so they sit together.
    /// </summary>
    static float[] Space(R r, float[] x, float room, float wet)
    {
        if (wet <= 0f) return x;
        float rt = 0.55f * room + 0.25f; // time for the tail to fall away
        var h = new float[(int)(Math.Min(3.5f, rt * 2.2f) * Rate)];
        int taps = 26 + (int)(10 * room);
        for (int k = 0; k < taps; k++)
        {
            float t = r.Range(0.012f, 0.26f) * (0.6f + 0.5f * room);
            int i = (int)(t * Rate); if (i >= h.Length - 64) continue;
            float g = r.Range(0.25f, 1f) * MathF.Exp(-t / (0.16f * room + 0.05f)) * (r.U() < 0.5f ? -1f : 1f);
            int w = 2 + (int)(r.U() * 30 * t / 0.26f); // later reflections are duller (smeared)
            for (int j = 0; j < w; j++) h[i + j] += g / w;
        }
        double a = 0, lp = 0;
        for (int i = (int)(0.03f * Rate); i < h.Length; i++)
        {
            float t = i / (float)Rate;
            a = 1 - Math.Exp(-2 * Math.PI * (700.0 + 5500.0 * Math.Exp(-t / (rt * 0.35))) / Rate);
            lp += a * (r.N() - lp);
            h[i] += (float)lp * 0.22f * MathF.Min(1f, (t - 0.03f) / 0.05f) * MathF.Exp(-t / (rt / 3f));
        }
        var y = Convolve(x, h);
        float mx = 1e-6f, my = 1e-6f;
        foreach (var s in x) mx = Math.Max(mx, Math.Abs(s));
        foreach (var s in y) my = Math.Max(my, Math.Abs(s));
        float k2 = wet * mx / my;
        for (int i = 0; i < x.Length; i++) y[i] = x[i] + y[i] * k2;
        return y;
    }

    /// <summary>Makes a decay uneven: the level wanders by a few dB (nothing real dies away smoothly).</summary>
    static void Ragged(R r, float[] x, float db)
    {
        double slow = 0, fast = 0;
        double a1 = 1 - Math.Exp(-2 * Math.PI * 3.0 / Rate), a2 = 1 - Math.Exp(-2 * Math.PI * 17.0 / Rate);
        for (int i = 0; i < x.Length; i++)
        {
            float n = r.N();
            slow += a1 * (n - slow); fast += a2 * (n - fast);
            float t = i / (float)Rate;
            float g = (float)(slow * 55.0 + fast * 22.0) * db * MathF.Min(1f, t / 0.08f); // not on the hit itself
            x[i] *= MathF.Pow(10f, Math.Clamp(g, -db * 1.5f, db * 1.5f) / 20f);
        }
    }

    /// <summary>Soft saturation, level to the wanted peak, and clean ends. punch: how far the first instants are pushed up.</summary>
    static float[] Finish(float[] x, float peak, float drive, float fadeOut = 0.08f, float punch = 1.6f, float wet = 0.3f, float room = 1f, int seed = 1)
    {
        var fr = new R(seed * 31 + 7);
        for (int i = 0; i < x.Length && i < Rate / 3; i++) x[i] *= 1f + punch * MathF.Exp(-i / (0.028f * Rate));
        Ragged(fr, x, 2.5f);
        var spaced = Space(fr, x, room, wet);
        Array.Copy(spaced, x, x.Length);
        float max = 1e-6f;
        foreach (var s in x) max = Math.Max(max, Math.Abs(s));
        float norm = MathF.Tanh(drive);
        int fo = (int)(fadeOut * Rate), fi = Rate / 1000;
        for (int i = 0; i < x.Length; i++)
        {
            float v = MathF.Tanh(x[i] / max * drive) / norm * peak;
            if (i < fi) v *= i / (float)fi;
            int left = x.Length - 1 - i;
            if (left < fo) { float k = left / (float)fo; v *= k * k; }
            x[i] = v;
        }
        return x;
    }

    static Func<float, float> Exp(float tau, float attack = 0.002f) => t => Math.Min(1f, t / attack) * MathF.Exp(-t / tau);

    // ------------------------------------------------------------------ recipes

    /// <summary>size 0..5: small shell burst to a magazine going up.</summary>
    static float[] Explosion(int size, int seed)
    {
        var r = new R(seed);
        float[] lengths = { 1.77f, 2.91f, 3.93f, 4.95f, 5.97f, 13.2f };
        float len = r.J(lengths[size], 0.02f), s = size;
        var x = New(len);
        var crack = BandNoise(r, 0.2f, 1200f, 9000f, Exp(r.J(0.012f + 0.003f * s, 0.2f), 0.0008f));
        var body = SweptNoise(r, Math.Min(len, 1.2f + 0.5f * s), r.J(5200f, 0.15f), 430f - 20f * s, r.J(0.07f + 0.035f * s, 0.15f), Exp(r.J(0.16f + 0.11f * s, 0.15f), 0.004f));
        var sub = Thump(Math.Min(len, 1.5f + 0.5f * s), r.J(112f - 6f * s, 0.08f), r.J(40f - 2.5f * s, 0.08f), 0.13f + 0.03f * s, r.J(0.24f + 0.16f * s, 0.15f), 0.006f);
        float rtau = len / 4.6f;
        var rumble = SweptNoise(r, len, 1400f, r.J(440f - 25f * s, 0.1f), 0.4f, t => Math.Min(1f, t / 0.12f) * MathF.Exp(-t / rtau));
        Wobble(r, rumble, 0.45f, 1.3f + 0.4f * r.U());
        Add(x, Knock(r, 70f - 4f * s, 1f + 0.4f * s), 1.3f);
        Add(x, crack, 0.9f);
        Add(x, body, 1f);
        Add(x, sub, 0.85f);
        Add(x, rumble, 0.85f, 0.03f);
        float[] edges = { 90f, 220f, 520f, 1200f, 2800f, 6500f };
        for (int b = 0; b < edges.Length - 1; b++)
        {
            float tau = r.J((0.55f - 0.09f * b) * (1f + 0.45f * s), 0.3f), on = r.Range(0f, 0.03f);
            Add(x, BandNoise(r, Math.Min(len, tau * 6f), edges[b], edges[b + 1], Exp(tau, 0.004f + 0.004f * b)), r.Range(0.25f, 0.5f), on);
        }
        Add(x, Thump(Math.Min(len, 1.2f + 0.4f * s), r.J(85f - 5f * s, 0.1f), 36f - 2f * s, 0.12f, r.J(0.22f + 0.12f * s, 0.2f), 0.02f), 0.5f, r.Range(0.07f, 0.16f) * (1f + 0.2f * s));
        Add(x, BandNoise(r, Math.Min(len, 1.5f + 0.6f * s), 350f, 2600f, Exp(r.J(0.28f + 0.2f * s, 0.15f), 0.01f)), 0.5f, 0.01f); // the tearing middle of the blast
        // The blast coming back off the ground and whatever stands around.
        int echoes = 3 + size;
        for (int e = 0; e < echoes; e++)
        {
            float d = r.Range(0.10f, 0.55f) * (1f + 0.45f * s) * (0.5f + e * 0.35f);
            if (d > len * 0.7f) break;
            var echo = SweptNoise(r, 0.9f + 0.3f * s, r.Range(1600f, 3600f), 420f, 0.12f, Exp(r.Range(0.12f, 0.3f) * (1f + 0.3f * s), 0.01f));
            Add(x, echo, r.Range(0.16f, 0.34f) / (1f + 0.25f * e), d);
        }
        if (size <= 1) Add(x, Grains(r, len, 35f, len * 0.7f, 900f, 5000f, 2f, 6f), 0.10f, 0.08f); // bits landing
        return Finish(x, 0.98f, 2.6f + 0.15f * s, 0.12f + 0.08f * s, 1.6f, 0.55f, 1.5f + 0.35f * s, seed);
    }

    /// <summary>size 0..2: a shell going through a plate. Clang, a thud, then fragments rattling inside.</summary>
    static float[] Penetration(int size, int seed)
    {
        var r = new R(seed);
        float len = r.J(1.92f + 0.49f * size, 0.02f);
        var x = New(len);
        Add(x, Knock(r, 95f - 14f * size, size), 1.5f);
        Add(x, BandNoise(r, 0.08f, 600f, 11000f, Exp(0.005f + 0.002f * size, 0.0005f)), 1.0f);
        Add(x, Thump(0.6f, r.J(135f - 22f * size, 0.1f), 55f - 6f * size, 0.05f, r.J(0.11f + 0.04f * size, 0.15f)), 1.25f);
        Add(x, Ring(r, len, r.J(520f - 130f * size, 0.12f), 9, r.J(0.42f + 0.18f * size, 0.15f)), 0.33f);
        Add(x, Ring(r, len, r.J(1750f - 380f * size, 0.15f), 5, r.J(0.16f + 0.05f * size, 0.15f), 0.5f, 0.7f), 0.14f, 0.004f);
        Add(x, SweptNoise(r, 1.2f, 1800f, 260f, 0.12f, Exp(r.J(0.32f + 0.1f * size, 0.15f), 0.01f)), 0.35f, 0.01f);
        Add(x, Grains(r, len, 110f + 30f * size, len * 0.72f, 1400f, 6500f, 1.5f, 5f), 0.20f, 0.03f);
        return Finish(x, 0.73f + 0.055f * size, 1.7f, 0.1f, 1.6f, 0.30f, 0.8f, seed);
    }

    /// <summary>A shell stopped by the plate: a dull, short clank.</summary>
    static float[] NonPenetration(int seed)
    {
        var r = new R(seed);
        float len = r.J(1.48f, 0.02f);
        var x = New(len);
        Add(x, Knock(r, 105f, 1f), 1.6f);
        Add(x, BandNoise(r, 0.06f, 400f, 7000f, Exp(0.006f, 0.0005f)), 0.9f);
        Add(x, Thump(0.5f, r.J(150f, 0.1f), 62f, 0.04f, r.J(0.10f, 0.15f)), 0.85f);
        Add(x, Ring(r, len, r.J(310f, 0.15f), 6, r.J(0.24f, 0.2f), 0.45f, 0.6f), 0.50f);
        Add(x, SweptNoise(r, 0.8f, 2400f, 500f, 0.08f, Exp(0.22f, 0.008f)), 0.40f, 0.008f);
        Add(x, Grains(r, len, 30f, len * 0.5f, 900f, 4000f, 2f, 5f), 0.07f, 0.05f);
        return Finish(x, 0.40f, 1.5f, 0.1f, 1.6f, 0.30f, 0.8f, seed);
    }

    /// <summary>size 0..2: a shell glancing off: a sharp ping and its whine falling away.</summary>
    static float[] Ricochet(int size, int seed)
    {
        var r = new R(seed);
        float[] lengths = { 1.75f, 2.78f, 2.84f };
        float len = r.J(lengths[size], 0.03f);
        var x = New(len);
        Add(x, Knock(r, 160f - 20f * size, 0.3f * size), 0.9f);
        Add(x, BandNoise(r, 0.05f, 2500f, 14000f, Exp(0.004f, 0.0004f)), 0.9f);
        Add(x, Ring(r, len, r.J(1500f - 330f * size, 0.15f), 7, r.J(0.22f + 0.06f * size, 0.2f), 0.4f, 0.4f), 0.22f);
        Add(x, Thump(0.3f, 170f - 20f * size, 80f, 0.03f, 0.05f), 0.25f + 0.1f * size);
        // The whine: the tumbling shell, pitch falling as it slows and goes away.
        float f0 = r.J(5200f - 850f * size, 0.12f), f1 = r.J(1500f - 330f * size, 0.12f), ptau = r.J(0.33f + 0.07f * size, 0.2f);
        float atau = r.J(0.42f + 0.16f * size, 0.15f), vib = r.Range(17f, 31f), vdepth = r.Range(0.015f, 0.04f);
        var whine = New(len);
        double ph = 0, ph2 = 0, bp1 = 0, bp2 = 0;
        for (int i = 0; i < whine.Length; i++)
        {
            float t = i / (float)Rate;
            double f = f1 + (f0 - f1) * Math.Exp(-t / ptau);
            f *= 1 + vdepth * Math.Min(1f, t / 0.3f) * Math.Sin(6.2832 * vib * t);
            ph += 6.2831853 * f / Rate; ph2 += 6.2831853 * f * 1.503 / Rate;
            // Air noise around the same pitch (a resonant band-pass on noise).
            double w = 2 * Math.Sin(Math.PI * f / Rate), q = 0.06;
            bp2 += w * bp1; double hp = r.N() - bp2 - q * bp1; bp1 += w * hp;
            float env = Math.Min(1f, t / 0.02f) * MathF.Exp(-t / atau) * (0.75f + 0.25f * MathF.Sin(6.2832f * vib * 0.5f * t));
            whine[i] = env * (float)(0.6 * Math.Sin(ph) + 0.18 * Math.Sin(ph2) + 0.05 * bp1);
        }
        Add(x, whine, 0.55f, 0.006f);
        return Finish(x, 0.77f + 0.04f * size, 1.4f, 0.12f, 1.6f, 0.35f, 1.3f, seed);
    }

    /// <summary>size 0..3: a shell striking the ground: a thud and dirt coming down.</summary>
    static float[] Impact(int size, int seed)
    {
        var r = new R(seed);
        float[] lengths = { 0.72f, 1.48f, 1.99f, 2.46f };
        float len = r.J(lengths[size], 0.03f);
        var x = New(len);
        Add(x, Knock(r, 90f - 10f * size, size * 0.7f), 1.5f);
        Add(x, BandNoise(r, 0.06f, 500f, 8000f - 900f * size, Exp(0.006f + 0.002f * size, 0.0006f)), 1.1f);
        Add(x, Thump(Math.Min(len, 0.7f), r.J(165f - 25f * size, 0.1f), 60f - 5f * size, 0.04f + 0.01f * size, r.J(0.07f + 0.035f * size, 0.15f)), 0.8f);
        Add(x, SweptNoise(r, Math.Min(len, 1.0f), r.J(3600f, 0.15f), 650f, 0.06f + 0.02f * size, Exp(r.J(0.10f + 0.06f * size, 0.15f), 0.004f)), 0.9f);
        Add(x, Grains(r, len, 70f + 25f * size, len * 0.8f, size == 0 ? 1500f : 700f, size == 0 ? 6000f : 3800f, 2f, 7f), 0.34f, 0.04f);
        return Finish(x, 0.42f, 1.5f, 0.1f, 1.6f, 0.38f, 1.0f + 0.2f * size, seed);
    }

    /// <summary>A module struck inside the vehicle: a short hard clack.</summary>
    static float[] Module(int seed)
    {
        var r = new R(seed);
        float len = r.J(0.46f, 0.05f);
        var x = New(len);
        Add(x, Knock(r, 170f, 0f), 1.2f);
        Add(x, BandNoise(r, 0.04f, 2000f, 12000f, Exp(0.004f, 0.0004f)), 1.0f);
        Add(x, Ring(r, len, r.J(900f, 0.2f), 6, r.J(0.05f, 0.2f), 0.3f, 0.4f), 0.30f);
        Add(x, Thump(0.2f, 210f, 110f, 0.02f, 0.035f), 0.5f);
        return Finish(x, 0.47f, 1.6f, 0.05f, 1.6f, 0.15f, 0.4f, seed);
    }

    /// <summary>An autocannon's report: 0 the small gun, 1 the large gun.</summary>
    static float[] Autocannon(int size, int seed)
    {
        var r = new R(seed);
        float len = size == 0 ? 1.71f : 1.57f;
        var x = New(len);
        Add(x, BandNoise(r, 0.08f, size == 0 ? 900f : 600f, 12000f, Exp(size == 0 ? 0.007f : 0.010f, 0.0004f)), 1.0f);
        Add(x, Thump(0.8f, size == 0 ? 170f : 128f, size == 0 ? 55f : 42f, 0.05f, size == 0 ? 0.11f : 0.16f, 0.002f), 0.95f);
        Add(x, SweptNoise(r, 0.8f, 4200f, 480f, size == 0 ? 0.045f : 0.06f, Exp(size == 0 ? 0.09f : 0.13f, 0.002f)), 0.9f);
        var tail = SweptNoise(r, len, 1600f, 420f, 0.2f, t => Math.Min(1f, t / 0.06f) * MathF.Exp(-t / 0.33f));
        Wobble(r, tail, 0.3f, 2.1f);
        Add(x, tail, 0.26f, 0.04f);
        Add(x, SweptNoise(r, 0.6f, 1500f, 260f, 0.06f, Exp(0.12f, 0.01f)), 0.20f, 0.19f);
        Add(x, SweptNoise(r, 0.6f, 1100f, 240f, 0.06f, Exp(0.15f, 0.01f)), 0.13f, 0.41f);
        return Finish(x, 0.98f, 3.0f, 0.1f, 1.6f, 0.45f, 1.5f, seed);
    }

    /// <summary>A rocket motor in flight, as a loop with no seam: the end is blended into the start.</summary>
    static float[] MissileLoop(int rate, float seconds, int seed)
    {
        var r = new R(seed);
        int n = (int)(seconds * rate), extra = rate / 3;
        var x = new float[n + extra];
        double a1 = 1 - Math.Exp(-2 * Math.PI * 2600.0 / rate), a2 = 1 - Math.Exp(-2 * Math.PI * 240.0 / rate), a3 = 1 - Math.Exp(-2 * Math.PI * 90.0 / rate);
        double y1 = 0, y2 = 0, lo = 0, sub = 0;
        for (int i = 0; i < x.Length; i++)
        {
            float t = i / (float)rate, n0 = r.N();
            y1 += a1 * (n0 - y1); y2 += a1 * (y1 - y2);
            lo += a2 * (n0 - lo);
            sub += a3 * (r.N() - sub);
            // Flutter at whole cycles per loop, so it joins up.
            float k = 6.2832f / seconds;
            float flutter = 1f + 0.10f * MathF.Sin(k * 3f * t) + 0.07f * MathF.Sin(k * 7f * t + 1.3f) + 0.05f * MathF.Sin(k * 17f * t + 0.4f);
            x[i] = (float)((y2 - lo * 0.85) * 2.2 + sub * 1.6 + n0 * 0.035) * flutter;
        }
        var loop = new float[n];
        for (int i = 0; i < n; i++)
        {
            if (i < extra) { float k = i / (float)extra; loop[i] = x[i] * MathF.Sqrt(k) + x[n + i] * MathF.Sqrt(1f - k); }
            else loop[i] = x[i];
        }
        float max = 1e-6f; foreach (var s in loop) max = Math.Max(max, Math.Abs(s));
        for (int i = 0; i < n; i++) loop[i] = MathF.Tanh(loop[i] / max * 1.3f) / MathF.Tanh(1.3f) * 0.84f;
        return loop;
    }

    // ------------------------------------------------------------------ files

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

    /// <summary>The mod's sound format: "ULW1", rate, sample count, mu-law samples.</summary>
    static void WriteUlw(string path, float[] x)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write(new[] { (byte)'U', (byte)'L', (byte)'W', (byte)'1' });
        w.Write(Rate); w.Write(x.Length);
        var b = new byte[x.Length];
        for (int i = 0; i < x.Length; i++) b[i] = MuLaw(x[i]);
        w.Write(b);
    }

    internal static void WriteWav(string path, float[] x, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + x.Length * 2); w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(x.Length * 2);
        foreach (var s in x) w.Write((short)(Math.Clamp(s, -1f, 1f) * 32767f));
    }

    /// <summary>Writes every bank to the mod's Resources folder, and one of each as a WAV to listen to.</summary>
    internal static void Run(string resources, string preview)
    {
        Directory.CreateDirectory(resources);
        if (preview != null) Directory.CreateDirectory(preview);
        var banks = new List<(string name, Func<int, float[]> make)>
        {
            ("pen-s", s => Penetration(0, s)), ("pen-m", s => Penetration(1, s)), ("pen-l", s => Penetration(2, s)),
            ("ricochet-s", s => Ricochet(0, s)), ("ricochet-m", s => Ricochet(1, s)), ("ricochet-l", s => Ricochet(2, s)),
            ("nonpen", s => NonPenetration(s)), ("module", s => Module(s)),
            ("impact-t", s => Impact(0, s)), ("impact-s", s => Impact(1, s)), ("impact-m", s => Impact(2, s)), ("impact-l", s => Impact(3, s)),
            ("explosion-s", s => Explosion(0, s)), ("explosion-ms", s => Explosion(1, s)), ("explosion-m", s => Explosion(2, s)),
            ("explosion-ml", s => Explosion(3, s)), ("explosion-l", s => Explosion(4, s)), ("explosion-xl", s => Explosion(5, s)),
        };
        int count = 0;
        for (int b = 0; b < banks.Count; b++)
            for (int v = 1; v <= 5; v++)
            {
                var x = banks[b].make(1000 + b * 37 + v * 101);
                WriteUlw(Path.Combine(resources, $"sfx_{banks[b].name}_{v}.ulw"), x);
                if (preview != null && v == 1) WriteWav(Path.Combine(preview, $"sfx_{banks[b].name}_{v}.wav"), x, Rate);
                count++;
            }
        var small = Autocannon(0, 501); var large = Autocannon(1, 502);
        WriteUlw(Path.Combine(resources, "gun_autocannon-s.ulw"), small);
        WriteUlw(Path.Combine(resources, "gun_autocannon-l.ulw"), large);
        var loop = MissileLoop(24000, 1.53f, 77);
        WriteWav(Path.Combine(resources, "missile_flight.wav"), loop, 24000);
        if (preview != null)
        {
            WriteWav(Path.Combine(preview, "gun_autocannon-s.wav"), small, Rate);
            WriteWav(Path.Combine(preview, "gun_autocannon-l.wav"), large, Rate);
            var twice = new float[loop.Length * 2]; loop.CopyTo(twice, 0); loop.CopyTo(twice, loop.Length);
            WriteWav(Path.Combine(preview, "missile_flight_twice.wav"), twice, 24000);
        }
        Console.WriteLine($"{count} bank sounds, 2 autocannon reports and the missile loop written to {resources}");
    }
}
