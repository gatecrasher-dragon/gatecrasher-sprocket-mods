// mp3wav <in.mp3> <out.wav>: decodes an mp3 to 16-bit PCM wav (NAudio, Windows ACM decoder).
// mp3wav env <in.wav>: 10 ms peak envelope (dBFS) and the onsets (jumps of 12 dB+ within 20 ms).
using NAudio.Wave;
if (args[0] == "cut") { var ci = System.Globalization.CultureInfo.InvariantCulture; Cut.Run(args[1], float.Parse(args[2], ci), float.Parse(args[3], ci), float.Parse(args[4], ci), args[5], args[6]); return; }
if (args[0] == "env")
{
    using var w = new AudioFileReader(args[1]);
    var buf = new float[w.WaveFormat.SampleRate * w.WaveFormat.Channels / 100];
    var env = new System.Collections.Generic.List<float>();
    int n;
    while ((n = w.Read(buf, 0, buf.Length)) > 0) { float p = 0; for (int i = 0; i < n; i++) p = System.Math.Max(p, System.Math.Abs(buf[i])); env.Add(20f * (float)System.Math.Log10(System.Math.Max(p, 1e-6f))); }
    var line = new System.Text.StringBuilder();
    for (int i = 0; i < env.Count; i++)
    {
        if (i % 10 == 0) { if (line.Length > 0) System.Console.WriteLine(line); line.Clear(); line.Append($"{i / 100f,5:0.00}s "); }
        line.Append($"{env[i],4:0} ");
    }
    System.Console.WriteLine(line);
    for (int i = 2; i < env.Count; i++) if (env[i] - env[i - 2] >= 12f && env[i] > -30f) System.Console.WriteLine($"onset {i / 100f:0.00}s peak {env[i]:0} dB");
    return;
}
using var r = new Mp3FileReader(args[0]);
System.Console.WriteLine($"{r.Mp3WaveFormat.SampleRate} Hz, {r.Mp3WaveFormat.Channels} ch, {r.TotalTime.TotalSeconds:0.000} s");
WaveFileWriter.CreateWaveFile(args[1], r);
