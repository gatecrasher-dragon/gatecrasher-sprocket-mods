using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Localization;
using Sprocket.PartImporting;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PartImporting;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Mod parts (design §2): fixed size (no scale handles), internal, health pool from the vanilla radio component
    /// they reuse, told apart by GUID. Placeholder look: the vanilla radio mesh, stretched to the part's size,
    /// until each part's own model is made and approved.
    /// </summary>
    internal static class Parts
    {
        internal sealed class Def
        {
            internal string Guid, Name, Title, Description;
            internal ModuleKind Kind;
            internal StabType Stab;
            internal EraType Era;
            internal int EraPlates = 2;      // Kontakt-1: 2 = box, 1 = wedge
            internal bool EraBolted = true;  // Kontakt-5, Blazer: bolts (and Kontakt-5 poles) or none
            internal bool EraHex;            // Kontakt-5: the six-sided plate
            internal string Variant;         // ERA, driver controls: the variant's name in the part's dropdown
            internal bool Hidden;            // not in any spawn list (an ERA variant: reached from its style's dropdown)
            internal RangefinderType Rf;
            internal FcsType Fcs; // FCS parts: which type
            internal Models.BatteryModel.Variant Bat; // Battery parts: which arrangement
            internal Models.DriverModel.Variant Drv; // Driver controls: which model
            internal Models.DigitalModel.Variant Dig; // Digital FCS: which model
            internal Models.RadiatorModel.Variant Rad; // Radiators: which model
            internal Vector3 MinSize, MaxSize; // resizable parts only (zero = fixed size)
            internal Vector3 Size; // metres
        }

        private static readonly Vector3 RadioSize = new(0.317f, 0.178f, 0.206f);

        private static Vector3 BatSize(Models.BatteryModel.Variant v)
        {
            var s = Models.BatteryModel.Size(v);
            return new Vector3(s.X, s.Y, s.Z);
        }

        internal static readonly Def[] All =
        {
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c01", Name = "moBattery", Title = "Battery",
                Description = "Electrical storage.", Kind = ModuleKind.Battery,
                Size = BatSize(Models.BatteryModel.Variant.Single) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c03", Name = "moBatteryPair", Title = "Battery Pair",
                Description = "Electrical storage.", Kind = ModuleKind.Battery, Bat = Models.BatteryModel.Variant.Pair,
                Size = BatSize(Models.BatteryModel.Variant.Pair) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c04", Name = "moBatteryStacked", Title = "Battery Stack",
                Description = "Electrical storage.", Kind = ModuleKind.Battery, Bat = Models.BatteryModel.Variant.Stacked,
                Size = BatSize(Models.BatteryModel.Variant.Stacked) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c05", Name = "moFcsMechanical", Title = "Mechanical FCS",
                Description = "Mechanical fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Mechanical,
                Size = FcsSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c02", Name = "moFcs", Title = "Electronic FCS",
                Description = "Electronic fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Electronic,
                Size = ElecSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c06", Name = "moFcsDigital", Title = "Digital FCS",
                Description = "Digital fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Digital, Dig = Models.DigitalModel.Variant.A,
                Variant = "Display", Size = DigSize(Models.DigitalModel.Variant.A) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c07", Name = "moFcsDigitalB", Title = "Digital FCS",
                Description = "Digital fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Digital, Dig = Models.DigitalModel.Variant.B,
                Variant = "Cabinet", Hidden = true, Size = DigSize(Models.DigitalModel.Variant.B) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c20", Name = "moPoweredElevation", Title = "Powered Elevation Drive",
                Description = "Powered elevation drive.", Kind = ModuleKind.ElevationBooster, Size = new Vector3(0.35f, 0.25f, 0.25f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c40", Name = "moDriverControls", Title = "Driver Controls",
                Description = "Power-assisted driver controls.", Kind = ModuleKind.DriverControls, Drv = Models.DriverModel.Variant.A,
                Variant = "Console", Size = DrvSize(Models.DriverModel.Variant.A) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c42", Name = "moDriverControlsB", Title = "Driver Controls",
                Description = "Power-assisted driver controls.", Kind = ModuleKind.DriverControls, Drv = Models.DriverModel.Variant.B,
                Variant = "Panel", Hidden = true, Size = DrvSize(Models.DriverModel.Variant.B) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c41", Name = "moRecuperator", Title = "Recuperator",
                Description = "Turbine exhaust heat exchanger.", Kind = ModuleKind.Recuperator, Size = RecSize(),
                MinSize = new Vector3(0.30f, 0.10f, 0.20f), MaxSize = new Vector3(2.0f, 0.8f, 1.2f) },
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c10", "moGyroStabilizer", "Gyro Stabilizer", StabType.Gyro, StabSize(StabType.Gyro)),
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c11", "moElecVertStabilizer", "Electrical Vertical Stabilizer", StabType.ElectricalVertical, StabSize(StabType.ElectricalVertical)),
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c12", "moHydVertStabilizer", "Hydraulic Vertical Stabilizer", StabType.HydraulicVertical, StabSize(StabType.HydraulicVertical)),
            // ERA: each variant is its own part. Kontakt-1 is fixed in size; Kontakt-5 and Blazer resize in length and width.
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c30", "moEraKontakt1", "Kontakt-1", EraType.Kontakt1, 0.315f, 0.065f, 0.148f, variant: "Box"),
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c34", "moEraKontakt1Wedge", "Kontakt-1", EraType.Kontakt1, 0.315f, 0.065f, 0.148f, plates: 1, variant: "Wedge", hidden: true),
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c31", "moEraKontakt5", "Kontakt-5", EraType.Kontakt5, 0.30f, 0.075f, 0.16f, variant: "Bolted", Lmin: 0.20f, Lmax: 0.60f, Wmin: 0.10f, Wmax: 0.30f),
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c35", "moEraKontakt5Unbolted", "Kontakt-5", EraType.Kontakt5, 0.30f, 0.075f, 0.16f, bolted: false, variant: "Unbolted", hidden: true, Lmin: 0.20f, Lmax: 0.60f, Wmin: 0.10f, Wmax: 0.30f),
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c36", "moEraKontakt5Hex", "Kontakt-5", EraType.Kontakt5, 0.30f, 0.075f, 0.16f, hex: true, variant: "Six-sided", hidden: true),   // fixed size
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c32", "moEraBlazer", "Blazer", EraType.Blazer, 0.20f, 0.045f, 0.20f, variant: "Bolted", Lmin: 0.10f, Lmax: 0.50f, Wmin: 0.10f, Wmax: 0.50f),
            Era("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c37", "moEraBlazerNoBolts", "Blazer", EraType.Blazer, 0.20f, 0.045f, 0.20f, bolted: false, variant: "Unbolted", hidden: true, Lmin: 0.10f, Lmax: 0.50f, Wmin: 0.10f, Wmax: 0.50f),
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c33", Name = "moEraCustom", Title = "Custom ERA", Description = "Custom ERA.",
                Kind = ModuleKind.Era, Era = EraType.Custom, Size = new Vector3(0.25f, 0.06f, 0.15f),
                MinSize = new Vector3(0.05f, 0.02f, 0.05f), MaxSize = new Vector3(1.0f, 0.2f, 1.0f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c50", Name = "moStereoRangefinder", Title = "Stereoscopic Rangefinder",
                Description = "Stereoscopic rangefinder.", Kind = ModuleKind.Rangefinder, Rf = RangefinderType.Stereoscopic,
                Size = new Vector3(1.20f, 0.20f, 0.20f),
                MinSize = new Vector3(Models.StereoModel.MinBaseline, 0.20f, 0.20f), MaxSize = new Vector3(Models.StereoModel.MaxBaseline, 0.20f, 0.20f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c51", Name = "moLaserRangefinder", Title = "Laser Rangefinder",
                Description = "Laser rangefinder.", Kind = ModuleKind.Rangefinder, Rf = RangefinderType.Laser,
                Size = new Vector3(0.24f, 0.18f, 0.33f) },
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c13", "moElecHorzStabilizer", "Electrical Horizontal Stabilizer", StabType.ElectricalHorizontal, StabSize(StabType.ElectricalHorizontal)),
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c14", "moHydHorzStabilizer", "Hydraulic Horizontal Stabilizer", StabType.HydraulicHorizontal, StabSize(StabType.HydraulicHorizontal)),
            Radiator("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c60", "moRadiator", Models.RadiatorModel.Variant.Square, "Square", new Vector3(0.15f, 0.15f, 0.04f), new Vector3(1.6f, 1.6f, 0.30f), false),
            Radiator("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c61", "moRadiatorRect", Models.RadiatorModel.Variant.Rectangle, "Rectangle", new Vector3(0.20f, 0.12f, 0.04f), new Vector3(2.4f, 1.4f, 0.30f), true),
        };

        private static Def Era(string guid, string name, string title, EraType t, float x, float y, float z, int plates = 2, bool bolted = true,
                               bool hex = false, float Lmin = 0f, float Lmax = 0f, float Wmin = 0f, float Wmax = 0f, string variant = null, bool hidden = false)
        {
            var d = new Def { Guid = guid, Name = name, Title = title, Description = title + ".", Kind = ModuleKind.Era, Era = t, Size = new Vector3(x, y, z),
                              EraPlates = plates, EraBolted = bolted, EraHex = hex, Variant = variant, Hidden = hidden };
            if (Lmax > 0f) { d.MinSize = new Vector3(Lmin, y, Wmin); d.MaxSize = new Vector3(Lmax, y, Wmax); }   // height fixed
            return d;
        }

        private static Def Stab(string guid, string name, string title, StabType t, float x, float y, float z) =>
            new Def { Guid = guid, Name = name, Title = title, Description = title + ".", Kind = ModuleKind.Stabiliser, Stab = t, Size = new Vector3(x, y, z) };
        private static Def Stab(string guid, string name, string title, StabType t, Vector3 size) => Stab(guid, name, title, t, size.x, size.y, size.z);

        private static Def Radiator(string guid, string name, Models.RadiatorModel.Variant v, string variant, Vector3 min, Vector3 max, bool hidden)
        {
            var s = Models.RadiatorModel.ModelSize(v);
            return new Def { Guid = guid, Name = name, Title = "Radiator", Description = "Engine coolant radiator.", Kind = ModuleKind.Radiator, Rad = v,
                             Variant = variant, Hidden = hidden, Size = new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f), MinSize = min, MaxSize = max };
        }

        /// <summary>The stabiliser's model (same order as StabType, less None).</summary>
        internal static Models.StabModel.Variant StabVariant(StabType t) => (Models.StabModel.Variant)((int)t - 1);
        private static Vector3 StabSize(StabType t) { var s = Models.StabModel.ModelSize(StabVariant(t)); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }

        private static readonly Dictionary<string, Def> byGuid = new(StringComparer.OrdinalIgnoreCase);

        static Parts()
        {
            foreach (var d in All) byGuid[d.Guid] = d;
        }

        private static Vector3 RecSize() { var s = Models.RecuperatorModel.ModelSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 FcsSize() { var s = Models.FcsModel.MechanicalSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 ElecSize() { var s = Models.FcsModel.ElectronicSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 DrvSize(Models.DriverModel.Variant v) { var s = Models.DriverModel.Size(v); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 DigSize(Models.DigitalModel.Variant v) { var s = Models.DigitalModel.Size(v); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }

        internal static Def OfGuid(string guid) => guid != null && byGuid.TryGetValue(guid, out var d) ? d : null;

        internal static Def Of(VehicleComponent c)
        {
            try
            {
                var obj = c.VehicleObject;
                if (obj != null && OfGuid(obj.GUID) is Def d) return d;
                foreach (var o in c.GetComponentsInParent<VehicleObject>(true))
                    if (o != null && OfGuid(o.GUID) is Def d2) return d2;
            }
            catch { }
            return null;
        }

        internal static string Json(Def d)
        {
            var ci = CultureInfo.InvariantCulture;
            string f(float v) => v.ToString("0.####", ci);
            var s = new Vector3(d.Size.x / RadioSize.x, d.Size.y / RadioSize.y, d.Size.z / RadioSize.z);
            string scale = $"[{f(s.x)}, {f(s.y)}, {f(s.z)}]";
            bool resizable = d.MaxSize != Vector3.zero;
            string V(Vector3 m) => $"[{f(m.x / RadioSize.x)}, {f(m.y / RadioSize.y)}, {f(m.z / RadioSize.z)}]";
            string minScale = resizable ? V(d.MinSize) : scale, maxScale = resizable ? V(d.MaxSize) : scale;
            string scaling = resizable ? "true" : "false";
            return "{\"v\":\"0.0\",\"guid\":\"" + d.Guid + "\",\"name\":\"" + d.Name + "\",\"tags\":" + Tags(d) + "," +
                   "\"components\":[" +
                   "{\"fileID\":\"model\",\"type\":\"model\",\"info\":{\"v\":\"0.2\",\"meshGuid\":\"73bbf75141ec1ca449b05e3755719904\"," +
                   "\"materialGuids\":[\"8035bef3cbca93b4eb73edb1527ef0d8\"],\"scaling\":" + scaling + ",\"flipping\":true,\"selectable\":true," +
                   "\"placementSurface\":false,\"damageable\":false}}," +
                   "{\"fileID\":\"radio\",\"type\":\"radio\",\"info\":{\"v\":\"0.0\",\"modelFileID\":\"model\"," +
                   $"\"size\":[{f(RadioSize.x)}, {f(RadioSize.y)}, {f(RadioSize.z)}]}}}}" +
                   "]," +
                   "\"transform\":{\"mirroring\":true,\"duplication\":true,\"pickup\":true,\"snapToCentre\":true,\"autoRotate\":false," +
                   "\"airPlacement\":true,\"translation\":true,\"rotation\":" + (d.Rf != RangefinderType.None ? "false" : "true") + ",\"scaling\":" + scaling + ",\"dynamic\":false," +
                   $"\"placementMode\":\"{(d.Kind == ModuleKind.Era ? "upFaceNormal" : "upright")}\",\"scale\":{scale},\"maxScale\":{maxScale},\"minScale\":{minScale},\"objects\":[]}}}}";
        }

        /// <summary>The designer tab whose spawn list a part goes in, by the tags of the vanilla parts in that list:
        /// our Engine Modules (Powertrain) and Fire Control (Firepower) folders, Crew in its crew equipment list, Compartments
        /// in its structure list (DesignerFolders). TagProbe logs the tags each list asks for.</summary>
        private static string Tags(Def d) => d.Hidden ? "[]" : d.Kind switch
        {
            ModuleKind.Battery or ModuleKind.Recuperator or ModuleKind.Radiator => "[\"" + DesignerFolders.EngineModulesTag + "\",\"internal\"]",
            ModuleKind.DriverControls => "[\"crewEquipment\",\"driver\",\"internal\"]",
            ModuleKind.Era => "[\"structure\",\"external\"]",
            ModuleKind.Rangefinder => "[\"" + DesignerFolders.FireControlTag + "\"]",
            _ => "[\"" + DesignerFolders.FireControlTag + "\",\"internal\"]", // FCS, stabilisers, powered elevation
        };

        /// <summary>Borrows the vanilla radio icon for every mod part until each has its own.</summary>
        internal static bool RegisterIcons()
        {
            try
            {
                var lookup = Sprocket.GameIcons.lookup;
                if (lookup == null || lookup.Count == 0 || !lookup.ContainsKey("radio")) return false;
                var radio = lookup["radio"];
                foreach (var d in All)
                    if (!lookup.ContainsKey(d.Name))
                        lookup[d.Name] = new Sprocket.GameIcons.Icon { identifier = d.Name, sprite = radio?.sprite };
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Part icons could not be added: {e.Message}");
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(PartDefinitionIO), nameof(PartDefinitionIO.LoadAllPartDefinitions))]
    internal static class PartDatabasePatch
    {
        private const string VanillaRadioGuid = "945303c3-4da2-42d9-9b05-d8d277c20265";

        private static void Postfix(GetComponentDefinitionType componentDefinitionSource,
                                    ref Il2CppReferenceArray<PartDefinition> __result)
        {
            try
            {
                var parts = new List<PartDefinition>();
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (__result != null)
                    foreach (var p in __result)
                    {
                        parts.Add(p);
                        if (p != null && p.guid != null) known.Add(p.guid);
                    }
                if (!known.Contains(VanillaRadioGuid)) return;

                int added = 0;
                foreach (var d in Parts.All)
                {
                    if (known.Contains(d.Guid)) continue;
                    var def = PartDefinitionIO.DeserializePartDefinitionJSON(Parts.Json(d), componentDefinitionSource);
                    if (def == null) { Plugin.Logger.LogError($"Part {d.Name} deserialized to null."); continue; }
                    parts.Add(def);
                    added++;
                }
                DesignerFolders.Retag(parts);
                try { ModelLook.Prewarm(); RangefinderLook.Prewarm(); EraTileLook.Prewarm(); }
                catch (Exception e) { Plugin.Logger.LogError($"Model bakes could not start: {e.Message}"); }
                __result = new Il2CppReferenceArray<PartDefinition>(parts.ToArray());
                Plugin.Logger.LogInfo($"Registered {added} Module Overhaul part(s).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Failed to register Module Overhaul parts: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(PartLocalizationIO), nameof(PartLocalizationIO.GetPartLocalization))]
    internal static class PartLocalizationPatch
    {
        private static bool Prefix(string localizationID, ref PartLocalization __result)
        {
            if (string.IsNullOrEmpty(localizationID)) return true;
            var id = System.IO.Path.GetFileNameWithoutExtension(localizationID.Replace('\\', '/'));
            foreach (var d in Parts.All)
            {
                if (!id.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) continue;
                __result = new PartLocalization { name = d.Title, description = d.Description };
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Sprocket.GameIcons), nameof(Sprocket.GameIcons.Initiate))]
    internal static class GameIconsInitiatePatch
    {
        private static void Postfix() => Parts.RegisterIcons();
    }
}
