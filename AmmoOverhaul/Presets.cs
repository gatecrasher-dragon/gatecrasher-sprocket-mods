using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DynamicGUI;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine.Events;

namespace AmmoOverhaul
{
    /// <summary>
    /// Ammunition presets: real rounds read from BepInEx\plugins\AmmoOverhaul\presets.txt (figures from the War Thunder
    /// datamine). The Presets button under the ammo type lists the rounds of the gun's calibre; picking one sets the
    /// propellant length, the combustible case and that round type's settings, solved so its mass, filler and core or
    /// rod match, and selects the type.
    /// </summary>
    internal static class Presets
    {
        internal sealed class Preset
        {
            public int CalibreMm, Kind, CaseMm;
            public string Gun, Name, Material;
            public bool Combustible;
            public int TwoPiece = -1; // -1: column missing, keep the gun's setting
            public float MassKg, Velocity, FillerKg, CoreMm, RodMm;
            public UnityAction Pick;
            public string Label => $"{Name} ({AmmoKinds.Label(Kind)}, {Gun}) {Velocity:0} m/s";
        }

        private static List<Preset> all;
        private static DateTime loadedAt;
        private static bool open;
        private static UnityAction onToggle;
        private static UITooltip noTip;

        internal static string FilePath => Path.Combine(BepInEx.Paths.PluginPath, "AmmoOverhaul", "presets.txt");

        private static readonly Dictionary<string, int> kinds = new(StringComparer.OrdinalIgnoreCase)
        {
            ["AP"] = AmmoKinds.AP, ["APHE"] = AmmoKinds.APHE, ["HE"] = AmmoKinds.HE, ["HEAT"] = AmmoKinds.HEAT, ["APC"] = AmmoKinds.APC,
            ["APCHE"] = AmmoKinds.APCHE, ["APCR"] = AmmoKinds.APCR, ["APDS"] = AmmoKinds.APDS, ["APFSDS"] = AmmoKinds.APFSDS,
            ["HEATFS"] = AmmoKinds.HEATFS, ["APCBC"] = AmmoKinds.APCBC, ["APCBCHE"] = AmmoKinds.APCBCHE,
        };

        /// <summary>The file's rows, read again whenever it changes on disk.</summary>
        private static List<Preset> All()
        {
            try
            {
                var at = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
                if (all != null && at == loadedAt) return all;
                loadedAt = at;
                all = new List<Preset>();
                if (at == DateTime.MinValue) { Plugin.Logger.LogWarning($"Ammunition presets: no file at {FilePath}."); return all; }
                var ci = CultureInfo.InvariantCulture;
                int line = 0;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    line++;
                    string s = raw.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    var f = s.Split('|');
                    for (int i = 0; i < f.Length; i++) f[i] = f[i].Trim();
                    float F(int i) => i < f.Length && float.TryParse(f[i], NumberStyles.Float, ci, out float v) ? v : 0f;
                    if (f.Length < 10 || !kinds.TryGetValue(f[3].Replace("-", ""), out int kind))
                    {
                        Plugin.Logger.LogWarning($"Ammunition presets: line {line} not read ({s}).");
                        continue;
                    }
                    var p = new Preset
                    {
                        CalibreMm = (int)Math.Round(F(0)), Gun = f[1], Name = f[2], Kind = kind, CaseMm = (int)Math.Round(F(4)),
                        Combustible = f[5].Equals("combustible", StringComparison.OrdinalIgnoreCase),
                        MassKg = F(6), Velocity = F(7), FillerKg = F(8), CoreMm = F(9),
                        Material = f.Length > 10 ? f[10] : "", RodMm = F(11),
                        TwoPiece = f.Length > 12 && f[12].Length > 0 ? (f[12].StartsWith("two", StringComparison.OrdinalIgnoreCase) ? 1 : 0) : -1,
                    };
                    p.Pick = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => Apply(p)));
                    all.Add(p);
                }
                Plugin.Logger.LogInfo($"Ammunition presets: {all.Count} read from {FilePath}.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Ammunition presets: reading failed ({e.Message})."); all ??= new List<Preset>(); }
            return all;
        }

        private static List<Preset> ForSlot(ShellSlotBlueprint slot)
        {
            var list = new List<Preset>();
            if (slot == null) return list;
            foreach (var p in All()) if (Math.Abs(p.CalibreMm - slot.Diameter) <= 1 && AmmoKinds.Invented(p.Kind)
                && (!p.Combustible || Gatecrasher.Shared.TechDates.Available("case.combustible"))) list.Add(p);
            return list;
        }

        /// <summary>The Presets button under the ammo type, and while open the presets of the gun's calibre.</summary>
        internal static void Draw(DynamicGUILayout gui)
        {
            var slot = CannonUi.Slot();
            if (slot == null) return;
            noTip ??= new UITooltip("", "");
            onToggle ??= DelegateSupport.ConvertDelegate<UnityAction>(new Action(() =>
            {
                open = !open;
                try { (CannonUi.Current ?? CannonUi.LastDrawn)?.RequestRedraw(); } catch { }
            }));
            var list = ForSlot(slot);
            gui.Button(open ? "Presets (close)" : $"Presets ({list.Count})", onToggle, ref noTip);
            if (!open) return;
            foreach (var p in list) gui.Button(p.Label, p.Pick, ref noTip);
        }

        private static void Apply(Preset p)
        {
            var editor = CannonUi.Current ?? CannonUi.LastDrawn;
            var slot = CannonUi.Slot();
            var bp = editor?.Component?.Blueprint;
            if (slot == null || bp == null) return;
            int kind = p.Kind;
            float cal = Math.Max(1f, slot.Diameter);
            var notes = new List<string>();
            try
            {
                // Propellant length, through the game's own property (it keeps its limits and updates the shell).
                if (p.CaseMm > 0)
                {
                    var prop = editor.shellSlotProperties?.propellantLength;
                    float want = p.CaseMm;
                    if (prop != null)
                    {
                        float v = Math.Clamp(want, prop.Min, prop.Max);
                        if (Math.Abs(v - want) > 0.5f) notes.Add($"case {want:0} mm limited to {v:0} mm");
                        prop.Value = v;
                    }
                    // If the property did not reach the shell (or there is none), set the shell itself.
                    ushort mm = (ushort)Math.Round(Math.Clamp(prop != null ? Math.Clamp(want, prop.Min, prop.Max) : want, 1f, ushort.MaxValue));
                    if (slot.PropellantLength != mm) { slot.PropellantLength = mm; Plugin.Verb($"Ammunition preset: propellant length set on the shell directly ({mm} mm)."); }
                }
                RodData.SetBag(slot, p.Combustible);
                if (p.TwoPiece >= 0) RodData.SetTwoPiece(slot, p.TwoPiece == 1);

                if (AmmoKinds.IsRod(kind))
                {
                    var s = RodData.For(slot, kind).Copy();
                    int mat = RodMaterial.IndexOf(string.IsNullOrEmpty(p.Material) ? "tungsten" : p.Material);
                    if (mat >= 0) s.Material = mat;
                    if (p.CoreMm > 0f) s.DiameterCal = p.CoreMm / cal;
                    var lim = RodSettings.Limits(kind);
                    if (p.RodMm > 0f) s.LengthCal = p.RodMm / cal;
                    else if (p.MassKg > 0f)
                    {
                        // The length whose flight mass (rod and fins, or core and sheath) is the round's.
                        float lo = lim.lMin, hi = lim.lMax;
                        for (int i = 0; i < 40; i++)
                        {
                            s.LengthCal = 0.5f * (lo + hi);
                            RodData.Set(slot, kind, s);
                            if (RodData.Spec(slot, kind).FlightMassKg < p.MassKg) lo = s.LengthCal; else hi = s.LengthCal;
                        }
                        s.LengthCal = 0.5f * (lo + hi);
                    }
                    float d0 = s.DiameterCal, l0 = s.LengthCal;
                    s.Clamp(kind);
                    if (Math.Abs(d0 - s.DiameterCal) > 1e-3f) notes.Add($"rod diameter limited to {s.DiameterCal * cal:0.#} mm");
                    if (Math.Abs(l0 - s.LengthCal) > 1e-3f) notes.Add($"rod length limited to {s.LengthCal * cal:0} mm");
                    RodData.Set(slot, kind, s);
                }
                else
                {
                    if (kind == AmmoKinds.APCR && p.CoreMm > 0f)
                    {
                        var core = ApcrSlot.Of(slot);
                        float d = Math.Clamp(p.CoreMm / cal, ApcrSlot.DiaMin, ApcrSlot.DiaMax);
                        if (Math.Abs(d - p.CoreMm / cal) > 1e-3f) notes.Add($"core limited to {d * cal:0.#} mm");
                        RodData.SetApcrCore(slot, d, core.CoreLength);
                    }
                    if (p.MassKg > 0f)
                    {
                        float baseKg = slot.ProjectileMass * AmmoKinds.BaseMassMultiplier(kind, slot);
                        float ratio = baseKg > 0f ? p.MassKg / baseKg : 1f;
                        float r = ShellLength.Clamp(ratio);
                        if (Math.Abs(r - ratio) > 0.01f) notes.Add($"length limited to {r * 100f:0}% (needs {ratio * 100f:0}%)");
                        RodData.SetLength(slot, kind, r);
                    }
                    if (ShellFiller.HasFiller(kind) && p.FillerKg > 0f)
                    {
                        var warhead = AmmoKinds.WarheadOf(kind) ?? Warhead.Aphe;
                        float baseKg = warhead.FillerKg(slot.ProjectileMass * AmmoKinds.MassMultiplier(kind), cal / 1000f) * ShellLength.Factor(slot, kind);
                        float ratio = baseKg > 0f ? p.FillerKg / baseKg : 1f;
                        float r = Math.Clamp(ratio, LauncherData.MinFiller, LauncherData.MaxFiller);
                        if (Math.Abs(r - ratio) > 0.01f) notes.Add($"filler limited to {r * 100f:0}% (needs {ratio * 100f:0}%)");
                        ShellFiller.Apply(bp, kind, r);
                    }
                }
                try { slot.MarkModified(); } catch { }
                try { bp.MarkModified(); } catch { }
                CannonUi.Mode = kind;
                open = false;
                CannonUi.RedrawPending = true;
                try { editor.RequestRedraw(); } catch { }
                RodUi.RebuildRacks("Ammunition preset");
                Plugin.Logger.LogInfo($"Ammunition preset {p.Name} ({AmmoKinds.Label(kind)}, {p.Gun}) applied to the {slot.Diameter} mm shell" +
                                      (notes.Count > 0 ? ": " + string.Join("; ", notes) + "." : "."));
            }
            catch (Exception e) { Plugin.Logger.LogError($"Ammunition preset {p.Name} failed: {e.Message}"); }
        }
    }
}
