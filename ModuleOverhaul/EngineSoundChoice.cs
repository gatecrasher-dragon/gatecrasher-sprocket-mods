using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Sprocket.Vehicles.Engines;

namespace ModuleOverhaul
{
    /// <summary>
    /// Game side of the recorded engine sounds: reads the set folders, works out each engine's sound set from its
    /// blueprint (EngineSoundSelect has the rules) and keeps the choice per engine behaviour for the player.
    /// Sets live in BepInEx\plugins\ModuleOverhaul\EngineSounds\&lt;set&gt;\ plus EngineSounds\common\.
    ///
    /// Turbo: the turbocharger is a separate module on the tank (not written yet). It plugs in through
    /// <see cref="HasTurbo"/> and calls <see cref="Refresh"/> when an engine gains or loses its turbo.
    /// </summary>
    internal static class EngineSoundChoice
    {
        private static ConfigEntry<float> smallBelow, largeFrom;

        internal static void Bind(ConfigFile cfg)
        {
            smallBelow = cfg.Bind("Engine sound", "Small engine below (litres per cylinder)", 0.8f,
                "Cylinders smaller than this use small-engine sounds where a set has them.");
            largeFrom = cfg.Bind("Engine sound", "Large engine from (litres per cylinder)", 1.6f,
                "Cylinders this size or bigger use large-engine sounds where a set has them.");
        }

        /// <summary>Folder holding the set folders.</summary>
        internal static string Root
        {
            get
            {
                string dir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? "";
                // the DLL may sit in plugins\ itself or in plugins\ModuleOverhaul\
                if (!string.Equals(Path.GetFileName(dir), "ModuleOverhaul", StringComparison.OrdinalIgnoreCase))
                    dir = Path.Combine(dir, "ModuleOverhaul");
                return Path.Combine(dir, "EngineSounds");
            }
        }

        private static List<EngineSoundSelect.SetInfo> sets;

        /// <summary>The set folders found on disk (read once).</summary>
        internal static List<EngineSoundSelect.SetInfo> Sets
        {
            get
            {
                if (sets != null) return sets;
                sets = new List<EngineSoundSelect.SetInfo>();
                try
                {
                    if (Directory.Exists(Root))
                        foreach (var dir in Directory.GetDirectories(Root))
                        {
                            var s = EngineSoundSelect.Parse(Path.GetFileName(dir));
                            if (s != null) sets.Add(s);
                        }
                    Plugin.Verb($"Engine sound sets: {sets.Count} in {Root}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Reading engine sound sets failed: {e.Message}"); }
                return sets;
            }
        }

        // ---- turbo hook ---------------------------------------------------------------------------------

        /// <summary>
        /// Set by the turbocharger module: does this engine (an EngineBehaviour pointer) have a working turbo?
        /// Null (no turbo module yet) means no engine has one.
        /// </summary>
        internal static Func<IntPtr, bool> HasTurbo;

        /// <summary>The turbocharger module calls this when an engine's turbo appears, is destroyed or repaired.</summary>
        internal static void Refresh(IntPtr engineBehaviour)
        {
            if (!blueprints.TryGetValue(engineBehaviour, out var bp)) return;
            choices[engineBehaviour] = Choose(engineBehaviour, bp);
            Changed?.Invoke(engineBehaviour);
        }

        /// <summary>Raised when an engine's choice changes after spawn (the player swaps its clips).</summary>
        internal static event Action<IntPtr> Changed;

        private static bool TurboOf(IntPtr engine)
        {
            try { return HasTurbo != null && HasTurbo(engine); }
            catch (Exception e) { Plugin.Logger.LogError($"Turbo check failed: {e.Message}"); return false; }
        }

        // ---- per engine ---------------------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, EngineBlueprint> blueprints = new();
        private static readonly Dictionary<IntPtr, EngineSoundSelect.Choice> choices = new();

        /// <summary>The sound files of an engine; null when no set folder exists.</summary>
        internal static EngineSoundSelect.Choice Of(IntPtr engineBehaviour)
        {
            if (choices.TryGetValue(engineBehaviour, out var c)) return c;
            if (!blueprints.TryGetValue(engineBehaviour, out var bp)) return null;
            c = Choose(engineBehaviour, bp);
            choices[engineBehaviour] = c;
            return c;
        }

        /// <summary>Called when an engine behaviour gets its blueprint (EngineSound's SetBlueprint hook).</summary>
        /// <summary>Idle and max rpm from the engine's blueprint (0 if unknown).</summary>
        internal static (float idle, float max) RpmOf(IntPtr engineBehaviour)
        {
            try { return blueprints.TryGetValue(engineBehaviour, out var bp) && bp != null ? (bp.IdleRPM, bp.MaxRPM) : (0f, 0f); }
            catch { return (0f, 0f); }
        }

        internal static void Track(IntPtr engineBehaviour, EngineBlueprint bp)
        {
            if (blueprints.Count > 1024) { blueprints.Clear(); choices.Clear(); }
            blueprints[engineBehaviour] = bp;
            choices.Remove(engineBehaviour);
        }

        /// <summary>Folder name of the set the automatic rules pick for an engine (null if none).</summary>
        internal static string AutoSet(EngineBlueprint bp) => AutoInfo(bp)?.Name;

        private static EngineSoundSelect.SetInfo AutoInfo(EngineBlueprint bp)
        {
            if (bp == null || Sets.Count == 0) return null;
            var (layout, fuel, size) = Traits(bp);
            return EngineSoundSelect.Select(Sets, layout, fuel, bp.CylinderCount, size);
        }

        private static EngineSoundSelect.Choice Choose(IntPtr engine, EngineBlueprint bp)
        {
            if (bp == null || Sets.Count == 0) return null;
            // the engine editor's dropdown (EngineSoundPick) wins; radial and turbine engines always use their own
            string picked = EngineSoundPick.Pickable(bp) ? EngineSoundPick.Get(bp.Pointer) : null;
            var set = picked != null ? Sets.Find(s => s.Name == picked) : null;
            if (set != null)
            {
                var pc = EngineSoundSelect.Files(set, TurboOf(engine), rel => File.Exists(Path.Combine(Root, rel)));
                Plugin.Verb($"Engine sound: picked {picked} -> {pc}.");
                return pc;
            }
            return ChooseAuto(engine, bp);
        }

        private static (EngineSoundSelect.Layout, EngineSoundSelect.Fuel, EngineSoundSelect.Size) Traits(EngineBlueprint bp)
        {
            EngineSoundSelect.Layout layout;
            if (Turbine.Get(bp) != null) layout = EngineSoundSelect.Layout.Turbine;
            else layout = (int)bp.EngineLayout switch
            {
                1 => EngineSoundSelect.Layout.V,
                3 => EngineSoundSelect.Layout.Radial,
                _ => EngineSoundSelect.Layout.Inline,
            };
            var fuel = EngineOptions.FuelOf(bp) == FuelType.Diesel ? EngineSoundSelect.Fuel.Diesel : EngineSoundSelect.Fuel.Gasoline;
            var size = EngineSoundSelect.SizeOf(bp.CylinderVolume, smallBelow?.Value ?? 0.8f, largeFrom?.Value ?? 1.6f);
            return (layout, fuel, size);
        }

        private static EngineSoundSelect.Choice ChooseAuto(IntPtr engine, EngineBlueprint bp)
        {
            EngineSoundSelect.Layout layout;
            if (Turbine.Get(bp) != null) layout = EngineSoundSelect.Layout.Turbine;
            else layout = (int)bp.EngineLayout switch
            {
                1 => EngineSoundSelect.Layout.V,
                3 => EngineSoundSelect.Layout.Radial,
                _ => EngineSoundSelect.Layout.Inline,
            };
            var fuel = EngineOptions.FuelOf(bp) == FuelType.Diesel ? EngineSoundSelect.Fuel.Diesel : EngineSoundSelect.Fuel.Gasoline;
            var size = EngineSoundSelect.SizeOf(bp.CylinderVolume, smallBelow?.Value ?? 0.8f, largeFrom?.Value ?? 1.6f);
            var set = EngineSoundSelect.Select(Sets, layout, fuel, bp.CylinderCount, size);
            var c = EngineSoundSelect.Files(set, TurboOf(engine), rel => File.Exists(Path.Combine(Root, rel)));
            Plugin.Verb($"Engine sound: {layout} {bp.CylinderCount} cyl {bp.CylinderVolume:0.##} L/cyl {fuel} {size} -> {c}.");
            return c;
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(blueprints.Keys))
                if (blueprints[k] == null || blueprints[k].WasCollected) { blueprints.Remove(k); choices.Remove(k); }
        }
    }
}
