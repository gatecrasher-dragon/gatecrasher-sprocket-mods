using System;
using System.Collections.Generic;
using Gatecrasher.Shared;

namespace AmmoOverhaul
{
    /// <summary>
    /// A dropdown whose entries are dated (tech-dates.txt): it lists those invented by the design's era plus the current
    /// value (so a loaded design shows it), and maps dropdown positions back to values. The list is rebuilt when it changes.
    /// </summary>
    internal sealed class EraChoice
    {
        private readonly string[] labels, keys;
        private string sig;
        private List<int> offered = new();
        private Il2CppSystem.Collections.Generic.IReadOnlyList<string> options;

        internal EraChoice(string[] labels, string[] keys) { this.labels = labels; this.keys = keys; }

        /// <summary>The entries for this current value; call before Position and Value in the same draw.</summary>
        internal Il2CppSystem.Collections.Generic.IReadOnlyList<string> Options(int current)
        {
            var list = new List<int>();
            for (int i = 0; i < labels.Length; i++)
                if (i == current || i >= keys.Length || TechDates.Available(keys[i])) list.Add(i);
            if (list.Count == 0) list.Add(Math.Clamp(current, 0, labels.Length - 1));
            string s = string.Join(",", list);
            if (s != sig || options == null)
            {
                sig = s;
                offered = list;
                options = GuiUtil.Options(list.ConvertAll(i => labels[i]).ToArray());
            }
            return options;
        }

        internal int Position(int current) => Math.Max(0, offered.IndexOf(current));

        /// <summary>The value at a dropdown position (-1 if out of range).</summary>
        internal int Value(int position) => position >= 0 && position < offered.Count ? offered[position] : -1;
    }
}
