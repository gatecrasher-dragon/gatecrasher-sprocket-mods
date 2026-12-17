using System;
using System.IO;

/// <summary>
/// A trial only: an existing recording as the character of a sound, with generated layers for the hit and the
/// bass, in the same generated space as the fully generated sounds. Writes WAVs to listen to; nothing here goes
/// into the mod.
/// </summary>
static partial class Synth
{
    static float[] Clean(float[] x, int rate)
    {
        // Rumble below 55 Hz and the hiss above 9 kHz off; level to 1.
        double ah = Math.Exp(-2 * Math.PI * 55.0 / rate), al = 1 - Math.Exp(-2 * Math.PI * 9000.0 / rate), hp = 0, prev = 0, lp = 0;
        var y = new float[x.Length];
        float max = 1e-6f;
        for (int i = 0; i < x.Length; i++)
        {
            hp = ah * (hp + x[i] - prev); prev = x[i];
            lp += al * (hp - lp);
            y[i] = (float)lp; max = Math.Max(max, Math.Abs(y[i]));
        }
        for (int i = 0; i < y.Length; i++) y[i] /= max;
        return y;
    }

    static int Onset(float[] x)
    {
        for (int i = 0; i < x.Length; i++) if (Math.Abs(x[i]) >= 0.1f) return i;
        return 0;
    }

    static float[] MixOne(string source, int seed, float knockHz, float knockWeight, float knockGain, float thumpFrom, float thumpTo, float thumpTau,
        float thumpGain, float rumbleGain, float peak, float wet, float room)
    {
        var (raw, rate) = Measure.Read(source);
        if (rate != Rate) throw new InvalidDataException(source + ": not 44.1 kHz");
        var src = Clean(raw, rate);
        var r = new R(seed);
        var x = new float[src.Length];
        Add(x, src, 0.8f);
        float at = Onset(src) / (float)Rate;
        if (knockGain > 0f) Add(x, Knock(r, knockHz, knockWeight), knockGain, at);
        if (thumpGain > 0f) Add(x, Thump(Math.Min(1.5f, thumpTau * 6f), thumpFrom, thumpTo, 0.06f, thumpTau, 0.003f), thumpGain, at);
        if (rumbleGain > 0f)
        {
            float len = src.Length / (float)Rate, tau = len / 4.5f;
            var rumble = SweptNoise(r, len, 900f, 300f, 0.3f, t => Math.Min(1f, t / 0.1f) * MathF.Exp(-t / tau));
            Wobble(r, rumble, 0.4f, 1.5f);
            Add(x, rumble, rumbleGain, at);
        }
        return Finish(x, peak, 1.5f, 0.1f, 1.0f, wet, room, seed);
    }

    /// <summary>Every bank from the recordings in the guide folder, mixed as MixOne does, written in the mod's format.</summary>
    internal static void RunMixAll(string guide, string resources)
    {
        Directory.CreateDirectory(resources);
        int made = 0, missing = 0;
        void Bank(string bank, int seed, Func<string, int, float[]> f)
        {
            for (int take = 1; take <= 5; take++)
            {
                string src = Path.Combine(guide, $"sfx_{bank}_{take}.ulw");
                if (!File.Exists(src)) { missing++; Console.WriteLine("missing " + src); continue; }
                WriteUlw(Path.Combine(resources, $"sfx_{bank}_{take}.ulw"), f(src, seed * 10 + take));
                made++;
            }
        }
        string[] sml = { "s", "m", "l" };
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            Bank("pen-" + sml[k], 10 + k, (s, sd) => MixOne(s, sd, 95f - 13f * k, 0.6f + 0.4f * k, 0.9f, 140f - 15f * k, 55f - 5f * k, 0.09f + 0.02f * k, 0.55f, 0f, 0.76f + 0.05f * k, 0.28f, 0.8f));
            Bank("ricochet-" + sml[k], 20 + k, (s, sd) => MixOne(s, sd, 170f - 20f * k, 0.3f, 0.5f, 0f, 0f, 0.1f, 0f, 0f, 0.78f + 0.035f * k, 0.32f, 1.3f));
        }
        Bank("nonpen", 30, (s, sd) => MixOne(s, sd, 105f, 1f, 0.9f, 140f, 60f, 0.09f, 0.45f, 0f, 0.55f, 0.28f, 0.8f));
        Bank("module", 31, (s, sd) => MixOne(s, sd, 170f, 0f, 0.6f, 0f, 0f, 0.1f, 0f, 0f, 0.5f, 0.15f, 0.4f));
        string[] tsml = { "t", "s", "m", "l" };
        for (int i = 0; i < 4; i++)
        {
            int k = i;
            Bank("impact-" + tsml[k], 40 + k, (s, sd) => MixOne(s, sd, 110f - 12f * k, 0.4f + 0.5f * k, 0.9f, 170f - 11f * k, 60f - 3f * k, 0.06f + 0.02f * k, 0.6f, 0f, 0.5f + 0.05f * k, 0.35f, 1.0f + 0.1f * k));
        }
        string[] ex = { "s", "ms", "m", "ml", "l", "xl" };
        for (int i = 0; i < 6; i++)
        {
            int k = i;
            Bank("explosion-" + ex[k], 50 + k, (s, sd) => MixOne(s, sd, 78f - 4f * k, 1f + 0.4f * k, 0.8f, 115f - 6f * k, 42f - 2f * k, 0.25f + 0.08f * k, 0.7f, 0.35f, 0.98f, 0.5f, 1.6f + 0.3f * k));
        }
        for (int k = 0; k < 2; k++)
        {
            string name = k == 0 ? "gun_autocannon-s.ulw" : "gun_autocannon-l.ulw", src = Path.Combine(guide, name);
            if (!File.Exists(src)) { missing++; Console.WriteLine("missing " + src); continue; }
            WriteUlw(Path.Combine(resources, name), MixOne(src, 70 + k, 90f - 15f * k, 1f, 0.7f, 160f - 35f * k, 55f - 13f * k, 0.11f + 0.04f * k, 0.6f, 0f, 0.98f, 0.4f, 1.5f));
            made++;
        }
        Console.WriteLine($"{made} mixed sounds written to {resources} ({missing} missing).");
    }
    internal static void RunMix(string guide, string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (int take in new[] { 1, 3 })
        {
            void Make(string bank, Func<string, float[]> f)
            {
                string src = Path.Combine(guide, $"sfx_{bank}_{take}.ulw");
                if (!File.Exists(src)) { Console.WriteLine("missing " + src); return; }
                WriteWav(Path.Combine(outDir, $"mix_{bank}_{take}.wav"), f(src), Rate);
            }
            Make("pen-m", s => MixOne(s, 11 + take, 80f, 1f, 0.9f, 125f, 50f, 0.11f, 0.55f, 0f, 0.82f, 0.28f, 0.8f));
            Make("nonpen", s => MixOne(s, 21 + take, 105f, 1f, 0.9f, 140f, 60f, 0.09f, 0.45f, 0f, 0.55f, 0.28f, 0.8f));
            Make("ricochet-m", s => MixOne(s, 31 + take, 150f, 0.3f, 0.5f, 0f, 0f, 0.1f, 0f, 0f, 0.82f, 0.32f, 1.3f));
            Make("impact-m", s => MixOne(s, 41 + take, 85f, 1.4f, 0.9f, 150f, 55f, 0.10f, 0.6f, 0f, 0.6f, 0.35f, 1.2f));
            Make("explosion-m", s => MixOne(s, 51 + take, 65f, 2f, 0.8f, 100f, 38f, 0.40f, 0.7f, 0.35f, 0.98f, 0.5f, 2.2f));
        }
        Console.WriteLine("trial mixes written to " + outDir);
    }
}
