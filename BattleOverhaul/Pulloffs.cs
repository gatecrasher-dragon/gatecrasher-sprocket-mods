using System;
using System.Collections.Generic;
using UnityEngine;

namespace BattleOverhaul
{
    /// <summary>
    /// Road pull-offs (lay-bys): a trapezoid of extra road on one side, tapering out over BayTaper, running flat at
    /// BayDepth for the bay's length, and tapering back in. The road simply counts as wider on that side there, so the
    /// height shaping, raise, gravel, ditches (pushed out behind the bay) and grass clearing all follow through
    /// Roads.Widen. A guardrail runs along the bay's outer edge (RoadProps), and the asphalt and gravel decals cover
    /// it (RoadDecals).
    /// Planned on straight, gentle stretches away from road ends and other roads, about Plugin.Pulloffs per km.
    /// </summary>
    internal sealed class Pulloff
    {
        public int Line, Side;      // side +1: left of the line's direction (the left normal), -1: right
        public float S0, S1;        // along the line, metres (S1 - S0 = 2 tapers + the flat bay)

        public const float Depth = 3.6f, Taper = 14f;

        /// <summary>Extra road width at this distance along the line (0 outside the bay).</summary>
        public float Extra(float along)
        {
            if (along <= S0 || along >= S1) return 0f;
            float k = Math.Min(along - S0, S1 - along) / Taper;
            if (k >= 1f) return Depth;
            return Depth * k * k * (3f - 2f * k); // eased, so the taper's corners are not knife edges
        }
    }

    internal sealed partial class Roads
    {
        public readonly List<Pulloff> Pulloffs = new();
        private readonly Dictionary<int, List<Pulloff>> pulloffsByLine = new();

        /// <summary>Extra road width beside the last Query's nearest point, on the side the queried point lies (0 when it is
        /// not beside a pull-off). Call straight after Query.</summary>
        public float Widen(float x, float z)
        {
            if (pulloffsByLine.Count == 0 || !pulloffsByLine.TryGetValue(LastLine, out var list)) return 0f;
            var line = Lines[LastLine];
            if (LastSeg < 0 || LastSeg + 1 >= line.Length) return 0f;
            Vector2 a = line[LastSeg], b = line[LastSeg + 1];
            float cross = (b.x - a.x) * (z - a.y) - (b.y - a.y) * (x - a.x); // > 0: left of the direction
            int side = cross >= 0f ? 1 : -1;
            float along = (LastSeg + LastT) * Step;
            float best = 0f;
            foreach (var p in list) if (p.Side == side) best = Math.Max(best, p.Extra(along));
            return best;
        }

        /// <summary>Extra width on a given side at a distance along a line (for decals and rails).</summary>
        public float Extra(int li, float along, int side)
        {
            if (!pulloffsByLine.TryGetValue(li, out var list)) return 0f;
            float best = 0f;
            foreach (var p in list) if (p.Side == side) best = Math.Max(best, p.Extra(along));
            return best;
        }


        /// <summary>Any other road (or this road more than 40 m along from point i) within r of q.</summary>
        private bool NearOther(Vector2 q, int li, int i, float r)
        {
            float r2 = r * r;
            for (int l = 0; l < Lines.Count; l++)
            {
                var pts = Lines[l];
                for (int k = 0; k < pts.Length; k++)
                {
                    if (l == li && Math.Abs(k - i) * Step < 40f) continue;
                    if ((pts[k] - q).sqrMagnitude < r2) return true;
                }
            }
            return false;
        }
        /// <summary>Picks pull-off spots: every 300-700 m of road (scaled by the per-km setting), on a stretch that turns
        /// less than 15 degrees and climbs less than 5 %, at least 40 m from either end and 30 m clear of other roads.</summary>
        public string PlanPulloffs(System.Random rng)
        {
            Pulloffs.Clear(); pulloffsByLine.Clear();
            float perKm = Plugin.Pulloffs.Value;
            if (perKm <= 0f) return "pull-offs off";
            int tried = 0;
            for (int li = 0; li < Lines.Count; li++)
            {
                var line = Lines[li]; var lev = Levels[li];
                float len = (line.Length - 1) * Step;
                if (len < 200f) continue;
                float gap = 1000f / perKm;
                for (float s = 40f + (float)rng.NextDouble() * gap; s < len - 120f; s += gap * (0.6f + 0.8f * (float)rng.NextDouble()))
                {
                    tried++;
                    float bay = 25f + (float)rng.NextDouble() * 15f, total = bay + 2f * Pulloff.Taper;
                    float s0 = s, s1 = s + total;
                    if (s1 > len - 40f) break;
                    int i0 = (int)(s0 / Step), i1 = Math.Min(line.Length - 1, (int)Math.Ceiling(s1 / Step));
                    // Straight and gentle.
                    var d0 = (line[Math.Min(i0 + 1, line.Length - 1)] - line[i0]).normalized;
                    var d1 = (line[i1] - line[Math.Max(i1 - 1, 0)]).normalized;
                    if (Vector2.Dot(d0, d1) < Mathf.Cos(15f * Mathf.Deg2Rad)) continue;
                    if (Math.Abs(lev[i1] - lev[i0]) > 0.05f * total) continue;
                    int side = rng.NextDouble() < 0.5 ? 1 : -1;
                    // Clear of other roads (and of this road's own bends coming back) beside the bay.
                    bool clear = true;
                    for (int i = i0; i <= i1 && clear; i += 2)
                    {
                        var t = (line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)]).normalized;
                        var n = new Vector2(-t.y, t.x) * side;
                        var q = line[i] + n * (HalfWidth + Pulloff.Depth + 3f);
                        if (NearOther(q, li, i, 30f)) clear = false;
                    }
                    if (!clear) continue;
                    var p = new Pulloff { Line = li, Side = side, S0 = s0, S1 = s1 };
                    Pulloffs.Add(p);
                    if (!pulloffsByLine.TryGetValue(li, out var l)) pulloffsByLine[li] = l = new List<Pulloff>();
                    l.Add(p);
                    s = s1; // the next one starts after this
                }
            }
            return $"{Pulloffs.Count} pull-offs ({tried} spots tried)";
        }
    }
}
