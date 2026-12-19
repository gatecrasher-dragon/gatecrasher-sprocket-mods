using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Diagnostic (verbose only): times our work in each frame. After a frame over 60 ms it logs what took the time; after a
    /// shell hit it logs every frame's length for two seconds, with our share where it is over 2 ms and the time scale.
    /// Wrap a step in <c>using (Hitch.Time("name"))</c>.
    /// </summary>
    internal static class Hitch
    {
        private static readonly Dictionary<string, double> spent = new();
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static int logged, traces;
        private static float traceUntil = -1f;
        private static readonly List<string> trace = new();

        internal readonly struct Span : System.IDisposable
        {
            private readonly string name;
            private readonly double start;
            internal Span(string name) { this.name = name; start = clock.Elapsed.TotalMilliseconds; }
            public void Dispose()
            {
                if (name == null) return;
                double ms = clock.Elapsed.TotalMilliseconds - start;
                spent[name] = spent.TryGetValue(name, out var had) ? had + ms : ms;
            }
        }

        internal static Span Time(string name) => Plugin.Verbose.Value ? new Span(name) : default;

        /// <summary>A shell hit: trace the next two seconds of frames (one trace at a time, 12 in all).</summary>
        internal static void Hit()
        {
            if (!Plugin.Verbose.Value || traceUntil >= 0f || traces >= 12) return;
            traces++;
            traceUntil = UnityEngine.Time.unscaledTime + 2f;
            trace.Clear();
            trace.Add($"before {UnityEngine.Time.unscaledDeltaTime * 1000f:0}");
        }

        /// <summary>Once a frame (start of our Update): reports the last frame, then starts over.</summary>
        internal static void Tick()
        {
            float frameMs = UnityEngine.Time.unscaledDeltaTime * 1000f;
            double ours = 0;
            foreach (var kv in spent) ours += kv.Value;
            if ((frameMs > 60f || ours > 50.0) && spent.Count > 0 && logged < 40)
            {
                logged++;
                var parts = new List<string>();
                foreach (var kv in spent) if (kv.Value >= 0.5) parts.Add($"{kv.Key} {kv.Value:0.0}");
                parts.Sort((a, b) => string.CompareOrdinal(a, b));
                Plugin.Logger.LogInfo($"Hitch: frame {frameMs:0} ms, ours {ours:0.0} ms (nested steps count twice): {string.Join(", ", parts)}.");
            }
            if (traceUntil >= 0f)
            {
                string top = "";
                if (ours > 2.0)
                {
                    string best = null; double most = 0;
                    foreach (var kv in spent) if (kv.Value > most) { most = kv.Value; best = kv.Key; }
                    top = $" (ours {ours:0}: {best} {most:0})";
                }
                trace.Add($"{frameMs:0}{top}");
                if (UnityEngine.Time.unscaledTime >= traceUntil)
                {
                    traceUntil = -1f;
                    Plugin.Logger.LogInfo($"Frame trace after a hit (ms per frame, time scale {UnityEngine.Time.timeScale:0.##}, fixed step {UnityEngine.Time.fixedDeltaTime * 1000f:0} ms): {string.Join(", ", trace)}.");
                }
            }
            spent.Clear();
        }
    }
}
