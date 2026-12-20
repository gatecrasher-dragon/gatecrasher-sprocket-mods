using System;
using System.Collections.Generic;
using System.Linq;

namespace ModuleOverhaul
{
    /// <summary>
    /// Picks which recorded engine sound set an engine uses (pure logic, no game types: testable on its own).
    /// Set folders are named &lt;layout&gt;&lt;cylinders&gt;_&lt;fuel&gt;[_&lt;size&gt;] (l4_gas, l6_diesel_large, v8_gas_small),
    /// plus "radial" and "turbine". No size suffix = medium.
    ///
    /// Rules (user, 2026-12-20), in order:
    ///   fuel and layout must match (inline / V; radial and turbine have their own sets),
    ///   then prefer the right size (small / medium / large; nearest size next),
    ///   then the right cylinder count,
    ///   then the nearest count below, and only if there is none, the nearest above.
    /// e.g. L5 gas -> l4_gas; L5 diesel -> l6_diesel (no inline diesel below 6); L4 diesel -> l6_diesel.
    /// If nothing shares fuel and layout, the layout is dropped, then the fuel.
    /// </summary>
    public static class EngineSoundSelect
    {
        public enum Layout { Inline, V, Radial, Turbine }
        public enum Fuel { Gasoline, Diesel }
        public enum Size { Small = 0, Medium = 1, Large = 2 }

        public sealed class SetInfo
        {
            public string Name;
            public Layout Layout;
            public int Cylinders;      // 0 for radial / turbine
            public Fuel Fuel;
            public Size Size;
            public override string ToString() => Name;
        }

        /// <summary>Reads a set folder name; null if it doesn't follow the naming.</summary>
        public static SetInfo Parse(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.ToLowerInvariant();
            if (n == "radial") return new SetInfo { Name = name, Layout = Layout.Radial, Fuel = Fuel.Gasoline, Size = Size.Medium };
            if (n == "turbine") return new SetInfo { Name = name, Layout = Layout.Turbine, Fuel = Fuel.Gasoline, Size = Size.Medium };
            var p = n.Split('_');
            if (p.Length < 2 || p[0].Length < 2) return null;
            Layout layout;
            if (p[0][0] == 'l') layout = Layout.Inline;
            else if (p[0][0] == 'v') layout = Layout.V;
            else return null;
            if (!int.TryParse(p[0].Substring(1), out int cyl) || cyl <= 0) return null;
            Fuel fuel;
            if (p[1] == "gas") fuel = Fuel.Gasoline;
            else if (p[1] == "diesel") fuel = Fuel.Diesel;
            else return null;
            Size size = Size.Medium;
            if (p.Length > 2)
            {
                if (p[2] == "small") size = Size.Small;
                else if (p[2] == "medium") size = Size.Medium;
                else if (p[2] == "large") size = Size.Large;
                else return null;
            }
            return new SetInfo { Name = name, Layout = layout, Cylinders = cyl, Fuel = fuel, Size = size };
        }

        /// <summary>Size class from the volume of one cylinder (litres).</summary>
        public static Size SizeOf(float cylinderLitres, float smallBelow, float largeFrom) =>
            cylinderLitres < smallBelow ? Size.Small : cylinderLitres >= largeFrom ? Size.Large : Size.Medium;

        /// <summary>The best set for an engine, or null when there are no sets at all.</summary>
        public static SetInfo Select(IEnumerable<SetInfo> sets, Layout layout, Fuel fuel, int cylinders, Size size)
        {
            var all = sets.Where(s => s != null).ToList();
            if (all.Count == 0) return null;

            // radial and turbine: their own set whatever the fuel
            if (layout == Layout.Radial || layout == Layout.Turbine)
            {
                var own = all.FirstOrDefault(s => s.Layout == layout);
                if (own != null) return own;
                layout = Layout.V;   // no such set: sound like a piston engine
            }

            // fuel + layout; then fuel only; then anything piston
            var pool = all.Where(s => s.Fuel == fuel && s.Layout == layout).ToList();
            if (pool.Count == 0) pool = all.Where(s => s.Fuel == fuel && (s.Layout == Layout.Inline || s.Layout == Layout.V)).ToList();
            if (pool.Count == 0) pool = all.Where(s => s.Layout == Layout.Inline || s.Layout == Layout.V).ToList();
            if (pool.Count == 0) return all[0];

            return pool
                .OrderBy(s => Math.Abs((int)s.Size - (int)size))                 // 1. right size, else nearest size
                .ThenBy(s => s.Size > size ? 1 : 0)                                //    (equal distance: the smaller one)
                .ThenBy(s => s.Cylinders == cylinders ? 0 : 1)                     // 2. right cylinder count
                .ThenBy(s => s.Cylinders < cylinders ? 0 : 1)                      // 3. nearest below before above
                .ThenBy(s => Math.Abs(s.Cylinders - cylinders))
                .First();
        }

        /// <summary>The files an engine plays, relative to the sound root (paths use '/').</summary>
        public sealed class Choice
        {
            public SetInfo Set;
            public bool Turbo;
            public string Idle, Low, Mid, High, Top, LowOff, HighOff, RevShort, RevLong;
            /// <summary>Turbo whistle loop, played over the engine at turbo speed; null without a turbo.</summary>
            public string TurboWhistle;
            public string[] Blowoffs = Array.Empty<string>();
            /// <summary>Gear shift one-shot: the set's own &lt;set&gt;_shift.wav, else common/default_shift.wav.</summary>
            public string Shift;
            public override string ToString() =>
                $"{Set?.Name}{(Turbo ? " + turbo (" + TurboWhistle + ")" : "")}";
        }

        /// <summary>
        /// Files for a chosen set. With a turbo: the set's turbo revs, and its own turbo whistle if it has one,
        /// otherwise the common one (gas engines common/turbo_gas.wav, the rest common/turbo.wav).
        /// Radial and turbine sets never take a turbo. <paramref name="exists"/> checks a relative path.
        /// </summary>
        public static Choice Files(SetInfo set, bool turbo, Func<string, bool> exists)
        {
            if (set == null) return null;
            string P(string slot) => $"{set.Name}/{set.Name}_{slot}.wav";
            bool canTurbo = turbo && set.Layout != Layout.Radial && set.Layout != Layout.Turbine;
            var c = new Choice
            {
                Set = set, Turbo = canTurbo,
                Idle = P("idle"), Low = P("low"), Mid = P("mid"), High = P("high"), Top = P("top"),
                LowOff = P("low_off"), HighOff = P("high_off"),
                RevShort = P("rev_short"), RevLong = P("rev_long"),
                Shift = exists(P("shift")) ? P("shift") : exists("common/default_shift.wav") ? "common/default_shift.wav" : null,
            };
            if (canTurbo)
            {
                if (exists(P("rev_short_turbo"))) c.RevShort = P("rev_short_turbo");
                if (exists(P("rev_long_turbo"))) c.RevLong = P("rev_long_turbo");
                c.TurboWhistle = exists(P("turbo")) ? P("turbo")
                    : set.Fuel == Fuel.Gasoline && exists("common/turbo_gas.wav") ? "common/turbo_gas.wav"
                    : "common/turbo.wav";
                var blow = new List<string>();
                for (int i = 1; exists(P($"blowoff_{i}")); i++) blow.Add(P($"blowoff_{i}"));
                c.Blowoffs = blow.ToArray();
            }
            return c;
        }
    }
}
