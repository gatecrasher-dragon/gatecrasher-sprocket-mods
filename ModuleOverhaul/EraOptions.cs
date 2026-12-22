using System;
using System.Collections.Generic;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>
    /// Dropdowns gated by the design's era: an option shows once its tech date is reached, and the current value always
    /// shows so a loaded design never changes silently. Positions map back to the stored values.
    /// </summary>
    internal static class EraOptions
    {
        internal sealed class Options
        {
            public Il2CppGeneric.IReadOnlyList<string> List;
            public int[] Values;
            public int Position(int value) => Math.Max(0, Array.IndexOf(Values, value));
            public int Value(int position) => position >= 0 && position < Values.Length ? Values[position] : -1;
        }

        private static readonly Dictionary<(string, int), Options> cache = new();

        /// <summary>The options offered for this dropdown (labels/keys by stored value), rebuilt when availability changes.</summary>
        internal static Options Get(string id, string[] labels, string[] keys, int current)
        {
            int mask = 0;
            for (int i = 0; i < labels.Length; i++)
                if (i == current || global::Gatecrasher.Shared.TechDates.Available(keys[i])) mask |= 1 << i;
            if (cache.TryGetValue((id, mask), out var o)) return o;
            var list = new Il2CppGeneric.List<string>();
            var values = new List<int>();
            for (int i = 0; i < labels.Length; i++)
                if ((mask & (1 << i)) != 0) { list.Add(labels[i]); values.Add(i); }
            o = new Options { List = new Il2CppGeneric.IReadOnlyList<string>(list.Pointer), Values = values.ToArray() };
            cache[(id, mask)] = o;
            return o;
        }
    }
}
