using System;
using System.Diagnostics;
using System.Reflection;
using ModuleOverhaul.Models;

/// <summary>MZ carousel swing plan: the cached answer equals a fresh search, and what a miss and a hit cost.</summary>
internal static class SwingCacheCheck
{
    internal static void Run()
    {
        var search = typeof(AutoloaderRules).GetMethod("SearchSwing", BindingFlags.NonPublic | BindingFlags.Static);
        var cases = new (AutoloaderModel.Round R, float Radius, float RamY, float RingY)[]
        {
            (new AutoloaderModel.Round { Cal = 0.125f, Proj = 0.375f, Charge = 0.45f }, 1.0f, 0.55f, 0.32f),
            (new AutoloaderModel.Round { Cal = 0.125f, Proj = 0.375f, Charge = 0.45f }, 1.6f, 0.62f, 0.32f),
            (new AutoloaderModel.Round { Cal = 0.057f, Proj = 0.171f, Charge = 0.55f, Necked = true, BodyCal = 1.6f }, 1.0f, 0.5f, 0.3f),
        };
        foreach (var (r, radius, ramY, ringY) in cases)
        {
            float q = AutoloaderModel.ChargeDia(r) * 0.5f * 0.95f + 0.012f, hz = 0.6f - q;
            var sw = Stopwatch.StartNew();
            var miss = AutoloaderRules.PlanSwing(r, radius, hz, q, ramY, ringY);
            double tMiss = sw.Elapsed.TotalMilliseconds; sw.Restart();
            var hit = AutoloaderRules.PlanSwing(r, radius, hz, q, ramY, ringY);
            double tHit = sw.Elapsed.TotalMilliseconds;
            var fresh = ((float, float, float))search.Invoke(null, new object[] { r, radius, hz, q, ramY, ringY });
            bool same = miss.Equals(fresh) && hit.Equals(fresh);
            Console.WriteLine($"{r.Cal * 1000f:0} x {r.Charge * 1000f:0}, radius {radius}: roof {hit.Roof:0.000}, swing {hit.Start:0.00}+{hit.Time:0.00}; matches a fresh search: {same}; miss {tMiss:0.00} ms, hit {tHit:0.000} ms");
        }
    }
}
