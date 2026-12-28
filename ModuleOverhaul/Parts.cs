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
            internal Models.RadioModel.Variant Rdo; // Radios: which model
            internal Models.RadiatorModel.Variant Rad; // Radiators: which model
            internal float ViewSide, ViewUp, ViewDown, Range;   // APS radar sector: degrees each side, up and down of its facing, and reach in metres (0 = use ViewDeg, no limit)
            internal float ViewDeg = 360f; // Laser warning sensors: view angle about the part's forward (360 = all round)
            internal int Shots; // APS launchers: charges it spawns with
            internal bool PaintedRounds; // fixed APS launcher: its rounds take tank paint (else red)
            internal bool Turreted; // APS launchers: slews to any direction (else a cone along its facing)
            internal int Salvo; // Smoke launchers: salvo 1 to 10, 0 for none
            internal Models.AutoloaderModel.Variant Al; // Autoloaders: which carousel
            internal Vector3 MinSize, MaxSize; // resizable parts only (zero = fixed size)
            internal Vector3 Size; // metres
        }

        private static readonly Vector3 RadioSize = new(0.317f, 0.178f, 0.206f);

        /// <summary>
        /// The model a Battery of this size shows: two stacked in a frame once it is tall enough, two side by side once
        /// it is wide enough, else one. Larger still, that model is stretched (no further batteries are drawn). The old
        /// fixed Pair and Stack parts (hidden, kept for saved designs) keep their own.
        /// </summary>
        internal static Models.BatteryModel.Variant BatteryFor(Def d, Vector3 size)
        {
            if (d.MaxSize == Vector3.zero) return d.Bat;
            var st = Models.BatteryModel.Size(Models.BatteryModel.Variant.Stacked);
            var pr = Models.BatteryModel.Size(Models.BatteryModel.Variant.Pair);
            if (size.y >= st.Y * 0.97f) return Models.BatteryModel.Variant.Stacked;
            if (size.z >= pr.Z * 0.97f) return Models.BatteryModel.Variant.Pair;
            return Models.BatteryModel.Variant.Single;
        }

        /// <summary>Batteries a Battery part holds: its model's count, scaled by the part's volume against that model.</summary>
        internal static float BatteriesIn(Def d, Vector3 size)
        {
            var v = BatteryFor(d, size);
            int n = Models.BatteryModel.Batteries(v);
            if (d.MaxSize == Vector3.zero) return n;
            var m = BatSize(v);
            return n * Mathf.Max(0.25f, size.x * size.y * size.z / (m.x * m.y * m.z));
        }

        private static Vector3 BatSize(Models.BatteryModel.Variant v)
        {
            var s = Models.BatteryModel.Size(v);
            return new Vector3(s.X, s.Y, s.Z);
        }

        internal static readonly Def[] All =
        {
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c01", Name = "moBattery", Title = "Battery",
                Description = "Electrical storage.", Kind = ModuleKind.Battery,
                Size = BatSize(Models.BatteryModel.Variant.Single), MinSize = BatSize(Models.BatteryModel.Variant.Single), MaxSize = new Vector3(0.9f, 1.0f, 1.0f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c03", Name = "moBatteryPair", Title = "Battery Pair",
                Description = "Electrical storage.", Kind = ModuleKind.Battery, Bat = Models.BatteryModel.Variant.Pair,
                Size = BatSize(Models.BatteryModel.Variant.Pair), Hidden = true },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c04", Name = "moBatteryStacked", Title = "Battery Stack",
                Description = "Electrical storage.", Kind = ModuleKind.Battery, Bat = Models.BatteryModel.Variant.Stacked,
                Size = BatSize(Models.BatteryModel.Variant.Stacked), Hidden = true },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c05", Name = "moFcsMechanical", Title = "Mechanical Fire Control System",
                Description = "Mechanical fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Mechanical,
                Size = FcsSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c02", Name = "moFcs", Title = "Electronic Fire Control System",
                Description = "Electronic fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Electronic,
                Size = ElecSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c06", Name = "moFcsDigital", Title = "Digital Fire Control System",
                Description = "Digital fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Digital, Dig = Models.DigitalModel.Variant.A,
                Variant = "Display", Size = DigSize(Models.DigitalModel.Variant.A) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c07", Name = "moFcsDigitalB", Title = "Digital Fire Control System",
                Description = "Digital fire control computer.", Kind = ModuleKind.Fcs, Fcs = FcsType.Digital, Dig = Models.DigitalModel.Variant.B,
                Variant = "Cabinet", Hidden = true, Size = DigSize(Models.DigitalModel.Variant.B) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c20", Name = "moPoweredElevation", Title = "Powered Elevation Drive",
                Description = "Powered elevation drive.", Kind = ModuleKind.ElevationBooster, Size = new Vector3(0.35f, 0.25f, 0.25f), Hidden = true /* off the spawn list until it has a model; saved designs keep it */ },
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
                MinSize = new Vector3(Models.StereoModel.MinBaseline * RangefinderLook.MinDiameter / 0.20f, RangefinderLook.MinDiameter, 0.20f), MaxSize = new Vector3(Models.StereoModel.MaxBaseline, RangefinderLook.MaxDiameter, 0.20f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c51", Name = "moLaserRangefinder", Title = "Laser Rangefinder",
                Description = "Laser rangefinder.", Kind = ModuleKind.Rangefinder, Rf = RangefinderType.Laser,
                Size = new Vector3(0.24f, 0.18f, 0.33f) },
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c13", "moElecHorzStabilizer", "Electrical Horizontal Stabilizer", StabType.ElectricalHorizontal, StabSize(StabType.ElectricalHorizontal)),
            Stab("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c14", "moHydHorzStabilizer", "Hydraulic Horizontal Stabilizer", StabType.HydraulicHorizontal, StabSize(StabType.HydraulicHorizontal)),
            Radiator("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c60", "moRadiator", Models.RadiatorModel.Variant.Square, "Square", new Vector3(0.15f, 0.15f, 0.04f), new Vector3(1.6f, 1.6f, 0.30f), false),
            Radiator("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c61", "moRadiatorRect", Models.RadiatorModel.Variant.Rectangle, "Rectangle", new Vector3(0.20f, 0.12f, 0.04f), new Vector3(2.4f, 1.4f, 0.30f), true),
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c70", Name = "moRadio", Title = "Radio", Description = "Vehicle radio.",
                Kind = ModuleKind.Radio, Rdo = Models.RadioModel.Variant.Single, Variant = "Single", Size = RdoSize(Models.RadioModel.Variant.Single) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c71", Name = "moRadioPair", Title = "Radio", Description = "Vehicle radio.",
                Kind = ModuleKind.Radio, Rdo = Models.RadioModel.Variant.Pair, Variant = "Pair", Hidden = true, Size = RdoSize(Models.RadioModel.Variant.Pair) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c90", Name = "moExtinguisher", Title = "Fire Extinguisher", Description = "Automatic fire extinguisher.",
                Kind = ModuleKind.Extinguisher, Size = ExtSize() },
            Smoke(0), Smoke(1), Smoke(2), Smoke(3), Smoke(4), Smoke(5), Smoke(6), Smoke(7), Smoke(8), Smoke(9), Smoke(10),
            Autoloader("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1ca0", "moAutoloaderT72", Models.AutoloaderModel.Variant.T72, "AZ carousel", false),
            Autoloader("6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1ca1", "moAutoloaderT64", Models.AutoloaderModel.Variant.T64, "MZ carousel", true),
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cb0", Name = "moTurbocharger", Title = "Turbocharger", Description = "Turbocharger.",
                Kind = ModuleKind.Turbo, Size = TurboSize(), MinSize = TurboSize() * 0.5f, MaxSize = TurboSize() * 2.2f },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cb1", Name = "moIntercooler", Title = "Intercooler", Description = "Intercooler.",
                Kind = ModuleKind.Intercooler, Size = IcSize(), MinSize = new Vector3(0.25f, 0.10f, 0.05f), MaxSize = new Vector3(1.6f, 0.8f, 0.3f) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cc0", Name = "moLaserWarning", Title = "Laser Warning Sensor", Description = "Laser warning sensor.",
                Kind = ModuleKind.LaserWarning, Variant = "Mast", Size = LwsSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cc1", Name = "moLaserWarningBox", Title = "Laser Warning Sensor", Description = "Laser warning sensor.",
                Kind = ModuleKind.LaserWarning, Variant = "Box", Hidden = true, ViewDeg = 120f, Size = LwsBoxSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd0", Name = "moApsRadar", Title = "APS Radar", Description = "APS radar.",
                Kind = ModuleKind.ApsRadar, Variant = "Panel", ViewDeg = 80f, ViewSide = 40f, ViewUp = 20f, ViewDown = 6f, Range = 130f, Size = Pad(Models.ApsModel.PanelSize()) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd1", Name = "moApsRadarMast", Title = "APS Radar", Description = "APS radar.",
                Kind = ModuleKind.ApsRadar, Variant = "Mast", Hidden = true, Size = Pad(Models.ApsModel.MastSize()) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd2", Name = "moApsControl", Title = "APS Control Unit", Description = "APS control unit.",
                Kind = ModuleKind.ApsControl, Size = Pad(Models.ApsModel.ControlSize()) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd3", Name = "moApsLauncher", Title = "APS Launcher", Description = "APS launcher.",
                Kind = ModuleKind.ApsLauncher, Variant = "Fixed, red rounds", Shots = 2, Size = Pad(Models.ApsModel.FixedSize(2)) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd6", Name = "moApsLauncherPainted", Title = "APS Launcher", Description = "APS launcher.",
                Kind = ModuleKind.ApsLauncher, Variant = "Fixed, painted rounds", Hidden = true, Shots = 2, PaintedRounds = true, Size = Pad(Models.ApsModel.FixedSize(2)) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cd5", Name = "moApsLauncherTurret", Title = "APS Launcher", Description = "APS launcher.",
                Kind = ModuleKind.ApsLauncher, Variant = "Turret, 2 tubes", Hidden = true, Shots = 2, Turreted = true, Size = Pad(Models.ApsModel.TurretSize()) },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cb2", Name = "moAirFilter", Title = "Air Filter", Description = "Air filter.",
                Kind = ModuleKind.AirFilter, Variant = "Canister", Size = AfSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1cb3", Name = "moAirFilterPanel", Title = "Air Filter", Description = "Air filter.",
                Kind = ModuleKind.AirFilter, Variant = "Panel", Hidden = true, Size = AfPanelSize() },
            new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1ca2", Name = "moAutoloaderBustle", Title = "Bustle Autoloader", Description = "Bustle autoloader.",
                Kind = ModuleKind.BustleAutoloader, Size = new Vector3(1.6f, 0.45f, 1.05f), MinSize = new Vector3(0.4f, 0.2f, 0.4f), MaxSize = new Vector3(3.2f, 1.2f, 2.6f) },
        };

        private static Def Era(string guid, string name, string title, EraType t, float x, float y, float z, int plates = 2, bool bolted = true,
                               bool hex = false, float Lmin = 0f, float Lmax = 0f, float Wmin = 0f, float Wmax = 0f, string variant = null, bool hidden = false)
        {
            var d = new Def { Guid = guid, Name = name, Title = title, Description = title + ".", Kind = ModuleKind.Era, Era = t, Size = new Vector3(x, y, z),
                              EraPlates = plates, EraBolted = bolted, EraHex = hex, Variant = variant, Hidden = hidden };
            if (Lmax > 0f) { d.MinSize = new Vector3(Lmin, y, Wmin); d.MaxSize = new Vector3(Lmax, y, Wmax); }   // height fixed
            return d;
        }

        /// <summary>A smoke launcher; its salvo is the part (GUID), so the blueprint keeps it. Salvo 0 is the one in the list.</summary>
        private static Def Smoke(int salvo)
        {
            var s = Models.SmokeModel.Size();
            return new Def { Guid = "6f3c2a1e-8b4d-4c7a-9e21-5d0b7a3f1c" + (0x80 + salvo).ToString("x2"), Name = salvo == 0 ? "moSmokeLauncher" : "moSmokeLauncher" + salvo,
                             Title = "Smoke Launcher", Description = "Smoke grenade launcher.", Kind = ModuleKind.SmokeLauncher, Salvo = salvo, Hidden = salvo != 0,
                             Size = new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f) };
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

        /// <summary>The designer tooltip of each part: what it does, and the variants reached from its own dropdown.</summary>
        private static readonly Dictionary<string, string> Descriptions = new(StringComparer.Ordinal)
        {
            ["moBattery"] = "Stores electrical power for powered modules. Capacity grows with size; resize wider for a pair, taller for a stack.",
            ["moBatteryPair"] = "Stores electrical power for powered modules. Two batteries side by side.",
            ["moBatteryStacked"] = "Stores electrical power for powered modules. Two batteries stacked in a frame.",
            ["moFcsMechanical"] = "Fire control computer, earliest type. Required by powered stabilisers, autoloaders, laser rangefinders and guided missiles.",
            ["moFcs"] = "Fire control computer. Required by powered stabilisers, autoloaders, laser rangefinders and guided missiles.",
            ["moFcsDigital"] = "Fire control computer, latest type. Required by powered stabilisers, autoloaders, laser rangefinders and guided missiles. Variants: Display, Cabinet.",
            ["moPoweredElevation"] = "Speeds up gun elevation. Uses power while moving.",
            ["moDriverControls"] = "Power-assisted steering and brakes: quicker driver response. Variants: Console, Panel.",
            ["moRecuperator"] = "Turbine exhaust heat exchanger: more power and efficiency, less heat. Resizable.",
            ["moTurbocharger"] = "Turbocharger for the nearest piston engine: more power, heat and fuel use. Resizable.",
            ["moIntercooler"] = "Cools the charge air of the nearest turbocharger: removes its extra heat. Resizable.",
            ["moApsRadar"] = "Detects incoming rounds for the active protection system. Variants: Panel (looks along its radome), Mast (360).",
            ["moApsControl"] = "Runs the active protection system. The system needs a radar, this unit and a loaded launcher, all working, plus an FCS and power.",
            ["moApsLauncher"] = "Destroys incoming rounds inside its speed window. Spawns loaded; one charge per interception. Variants: Fixed (a cone along its tubes), Turret (any direction).",
            ["moLaserWarning"] ="Warns of laser rangefinders and SACLOS missiles aimed at the tank. Needs an FCS and power. Variants: Mast (360), Box (120, looks out of its window face).",
            ["moAirFilter"] = "Air filter for the nearest engine: +5% power. Variants: Canister, Panel.",
            ["moGyroStabilizer"] = "Early vertical gun stabiliser, for slow movement. Works without an FCS.",
            ["moElecVertStabilizer"] = "Electrical stabiliser for gun elevation. Needs an FCS and power.",
            ["moHydVertStabilizer"] = "Hydraulic stabiliser for gun elevation. Needs an FCS and power.",
            ["moElecHorzStabilizer"] = "Electrical stabiliser for turret traverse. Needs an FCS and power.",
            ["moHydHorzStabilizer"] = "Hydraulic stabiliser for turret traverse. Needs an FCS and power.",
            ["moEraKontakt1"] = "Explosive reactive armour against HEAT. Variants: Box, Wedge.",
            ["moEraKontakt5"] = "Heavy explosive reactive armour against HEAT and kinetic rounds. Resizable. Variants: Bolted, Unbolted, Six-sided.",
            ["moEraBlazer"] = "Explosive reactive armour against HEAT. Resizable. Variants: Bolted, Unbolted.",
            ["moEraCustom"] = "Explosive reactive armour of any size.",
            ["moStereoRangefinder"] = "Optical rangefinder. Works alone, faster and more accurate with an FCS. Width sets the baseline, height the tube diameter.",
            ["moLaserRangefinder"] = "Fast, precise rangefinder. Needs an FCS and power.",
            ["moRadiator"] = "Engine coolant radiator. Size it to the engine. Variants: Square, Rectangle.",
            ["moRadio"] = "Vehicle radio. Variants: Single set, Receiver and transmitter.",
            ["moExtinguisher"] = "Automatic fire extinguisher. Two bottles, one per fire. Manual release without power.",
            ["moSmokeLauncher"] = "Smoke grenade launcher. Salvo size 1 to 10, set in its panel.",
            ["moAutoloaderT72"] = "Carousel on the turret floor: loads the gun without a loader. Needs an FCS. Variants: AZ carousel, MZ carousel.",
            ["moAutoloaderBustle"] = "Belt magazine in the turret bustle: loads the gun without a loader. Resizable. Needs an FCS.",
        };

        private static readonly Dictionary<string, Def> byGuid = new(StringComparer.OrdinalIgnoreCase);

        static Parts()
        {
            foreach (var d in All) byGuid[d.Guid] = d;
            // Hidden variants share the tooltip of the part in the list (same title).
            var shown = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var d in All) if (Descriptions.TryGetValue(d.Name, out var t)) { d.Description = t; shown[d.Title + "|" + d.Kind] = t; }
            foreach (var d in All) if (!Descriptions.ContainsKey(d.Name) && shown.TryGetValue(d.Title + "|" + d.Kind, out var t)) d.Description = t;
        }

        private static Vector3 Pad(System.Numerics.Vector3 s) => new(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f);
        private static Vector3 TurboSize() { var s = Models.TurboModel.ModelSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 IcSize() { var s = Models.IntercoolerModel.ModelSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 AfPanelSize() { var s = Models.AirFilterModel.PanelSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 LwsBoxSize() { var s = Models.LwsModel.BoxSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 LwsSize() { var s = Models.LwsModel.Size(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 AfSize() { var s = Models.AirFilterModel.Size(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 RecSize() { var s = Models.RecuperatorModel.ModelSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 FcsSize() { var s = Models.FcsModel.MechanicalSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 ElecSize() { var s = Models.FcsModel.ElectronicSize(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 DrvSize(Models.DriverModel.Variant v) { var s = Models.DriverModel.Size(v); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 DigSize(Models.DigitalModel.Variant v) { var s = Models.DigitalModel.Size(v); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        /// <summary>Autoloader carousels: the radius is set by the part's width and depth (the smaller of the two); the
        /// height follows the gun's round and breech, so it is not scalable.</summary>
        private static Def Autoloader(string guid, string name, Models.AutoloaderModel.Variant v, string variant, bool hidden) => new Def
        {
            Guid = guid, Name = name, Title = "Carousel Autoloader", Description = "Carousel autoloader.", Kind = ModuleKind.Autoloader,
            Al = v, Variant = variant, Hidden = hidden,
            Size = new Vector3(2.0f, AutoloaderSizeY, 2.0f), MinSize = new Vector3(0.8f, AutoloaderSizeY, 0.8f), MaxSize = new Vector3(3.6f, AutoloaderSizeY, 3.6f),
        };
        internal const float AutoloaderSizeY = 0.3f;
        private static Vector3 ExtSize() { var s = Models.ExtinguisherModel.Size(); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }
        private static Vector3 RdoSize(Models.RadioModel.Variant v) { var s = Models.RadioModel.Size(v); return new Vector3(s.X + 0.002f, s.Y + 0.002f, s.Z + 0.002f); }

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
                   $"\"placementMode\":\"{((d.Kind is ModuleKind.Era or ModuleKind.SmokeLauncher or ModuleKind.ApsControl || (d.Kind is ModuleKind.LaserWarning or ModuleKind.ApsRadar && d.ViewDeg >= 360f)) ? "upFaceNormal" : "upright")}\",\"scale\":{scale},\"maxScale\":{maxScale},\"minScale\":{minScale},\"objects\":[]}}}}";
        }

        /// <summary>The designer tab whose spawn list a part goes in, by the tags of the vanilla parts in that list:
        /// our Engine Modules (Powertrain) and Fire Control (Firepower) folders, Crew in its crew equipment list, Compartments
        /// in its structure list (DesignerFolders). TagProbe logs the tags each list asks for.</summary>
        private static string Tags(Def d) => d.Hidden ? "[]" : d.Kind switch
        {
            ModuleKind.Battery or ModuleKind.Recuperator or ModuleKind.Radiator or ModuleKind.Turbo or ModuleKind.Intercooler or ModuleKind.AirFilter => "[\"" + DesignerFolders.EngineModulesTag + "\",\"internal\"]",
            ModuleKind.DriverControls or ModuleKind.Radio or ModuleKind.Extinguisher => "[\"" + DesignerFolders.CrewEquipmentTag + "\",\"internal\"]",
            ModuleKind.Era or ModuleKind.ApsRadar or ModuleKind.ApsLauncher or ModuleKind.ApsControl => "[\"" + DesignerFolders.ProtectionTag + "\",\"external\"]",
            ModuleKind.SmokeLauncher => "[\"" + DesignerFolders.SmokeTag + "\",\"external\"]",
            ModuleKind.Autoloader => "[\"" + DesignerFolders.AmmunitionTag + "\",\"internal\"]",
            ModuleKind.BustleAutoloader => "[\"" + DesignerFolders.AmmunitionTag + "\",\"internal\"]",
            ModuleKind.Rangefinder => "[\"" + DesignerFolders.FireControlTag + "\"]",
            ModuleKind.LaserWarning => "[\"" + DesignerFolders.FireControlTag + "\",\"external\"]",
            _ => "[\"" + DesignerFolders.FireControlTag + "\",\"internal\"]", // FCS, stabilisers, powered elevation
        };

        /// <summary>Each part's rendered icon (Resources/Icons/{Name}.png); the vanilla radio icon for a part without one.</summary>
        private static readonly Dictionary<string, Sprite> icons = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A part's rendered icon, loaded once (null for a part without one).</summary>
        internal static Sprite IconSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (icons.TryGetValue(name, out var have) && (have == null || !have.WasCollected)) return have;
            return icons[name] = LoadIcon(name);
        }

        private static Sprite LoadIcon(string name)
        {
            try
            {
                using var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ModuleOverhaul.Icons." + name + ".png");
                if (stream == null) return null;
                using var ms = new System.IO.MemoryStream();
                stream.CopyTo(ms);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "ModuleOverhaul icon " + name };
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(ms.ToArray()), false)) return null;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.hideFlags = HideFlags.HideAndDontSave;
                var s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                s.name = name;
                s.hideFlags = HideFlags.HideAndDontSave;
                return s;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Icon for {name} could not be loaded: {e.Message}");
                return null;
            }
        }

        internal static bool RegisterIcons()
        {
            try
            {
                var lookup = Sprocket.GameIcons.lookup;
                if (lookup == null || lookup.Count == 0 || !lookup.ContainsKey("radio")) return false;
                var radio = lookup["radio"];
                foreach (var d in All)
                    if (!lookup.ContainsKey(d.Name))
                        lookup[d.Name] = new Sprocket.GameIcons.Icon { identifier = d.Name, sprite = IconSprite(d.Name) ?? radio?.sprite };
                if (!lookup.ContainsKey(FuelShape.PartName))
                    lookup[FuelShape.PartName] = new Sprocket.GameIcons.Icon { identifier = FuelShape.PartName, sprite = IconSprite(FuelShape.PartName) ?? radio?.sprite };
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
                if (!known.Contains(FuelShape.PartGuid) && FuelShape.PartJson() is string wedgeJson)
                {
                    var wedge = PartDefinitionIO.DeserializePartDefinitionJSON(wedgeJson, componentDefinitionSource);
                    if (wedge == null) Plugin.Logger.LogError("Wedge fuel tank part deserialized to null.");
                    else { parts.Add(wedge); added++; }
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
            if (id.Equals(FuelShape.PartName, StringComparison.OrdinalIgnoreCase))
            {
                __result = new PartLocalization { name = FuelShape.PartTitle, description = FuelShape.PartDescription };
                return false;
            }
            foreach (var d in Parts.All)
            {
                if (!id.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) continue;
                __result = new PartLocalization { name = d.Title, description = d.Description };
                return false;
            }
            return true;
        }
    }

    /// <summary>The part menu shows PartDisplayCard.Icon, set when the card is made: put the part's own icon on it.</summary>
    [HarmonyPatch(typeof(PartDefinitionCardFactory), nameof(PartDefinitionCardFactory.CreateCard))]
    internal static class PartCardIconPatch
    {
        private static void Postfix(PartDefinition definition, PartDisplayCard __result)
        {
            try
            {
                if (__result == null || definition == null) return;
                var sprite = Parts.IconSprite(definition.name);
                if (sprite == null) return;
                __result.Icon = sprite;
                Plugin.Verb($"Part icon set on the '{definition.name}' card.");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Part icon for card failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Sprocket.GameIcons), nameof(Sprocket.GameIcons.Initiate))]
    internal static class GameIconsInitiatePatch
    {
        private static void Postfix() => Parts.RegisterIcons();
    }
}
