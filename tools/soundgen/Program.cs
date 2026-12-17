using System;
static class Program
{
    static int Main(string[] a)
    {
        if (a.Length >= 2 && a[0] == "measure") { Measure.Run(a[1]); return 0; }
        if (a.Length >= 3 && a[0] == "mix") { Synth.RunMix(a[1], a[2]); return 0; }
        if (a.Length >= 3 && a[0] == "mixall") { Synth.RunMixAll(a[1], a[2]); return 0; }
        if (a.Length >= 2 && a[0] == "make") { Synth.Run(a[1], a.Length >= 3 ? a[2] : null); return 0; }
        Console.WriteLine("usage: soundgen make <resources folder> [preview folder]  |  soundgen measure <folder>");
        return 1;
    }
}
