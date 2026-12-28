using System;
using System.Collections.Generic;
using DynamicGUI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Properties;
using Sprocket.DamageModelling;
using Sprocket.GizmoRendering;
using Sprocket.PlateMesh;
using Sprocket.UI;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.VehicleDesigner.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /// <summary>The simulated threat: a shell, rocket or missile, its settings and what it gets through.</summary>
    internal sealed class Threat
    {
        internal const int MissileBase = AmmoKinds.Count; // indices below are AmmoKinds, then Guidance
        internal static readonly string[] Labels =
            { "AP", "APHE", "HE", "HEAT", "APC", "APCHE", "APCR", "APDS", "APFSDS", "HEAT-FS", "APCBC", "APCBC-HE", "Rocket", "MCLOS", "SACLOS", "Beam-riding", "TV" };

        /// <summary>Rod settings of the threat (APDS, APFSDS): the own gun's after Own shells, else defaults.</summary>
        public RodSettings Apds = RodSettings.Default(AmmoKinds.APDS), Apfsds = RodSettings.Default(AmmoKinds.APFSDS);
        internal static readonly string[] Warheads = { "HE", "HEAT", "Tandem" };

        public int Index;
        public int Warhead = 1;                  // missiles: 0 HE, 1 HEAT, 2 tandem
        public float CalibreMm = 75f, MuzzleVelocity = 600f, Filler = 1f, RangeM = 500f;

        // The shell's own settings, as the cannon's ammunition data has them.
        /// <summary>Projectile length per round type, as a ratio of the usual.</summary>
        public readonly float[] Length = NewLengths();
        /// <summary>APCR core (calibres); 0 = the config's.</summary>
        public float CoreDia, CoreLen;
        /// <summary>HEAT and HEAT-FS jet (calibres); 0 = the config's.</summary>
        public float JetCal, JetCalFs;
        /// <summary>Read-outs: the shell's mass and filler (kg; filler below 0 = none).</summary>
        public float ShellMassKg, FillerKg = -1f;

        private static float[] NewLengths()
        {
            var a = new float[AmmoKinds.Count];
            Array.Fill(a, 1f);
            return a;
        }

        public bool IsMissile => Index >= MissileBase;
        public Guidance Guidance => (Guidance)Math.Clamp(Index - MissileBase, 0, 4);
        public int Kind => IsMissile ? (Warhead == 0 ? AmmoKinds.HE : AmmoKinds.HEAT) : Index;
        public bool HasFiller => IsMissile || ShellFiller.HasFiller(Index);
        public string Label => IsMissile ? $"{Labels[Index]} {Warheads[Math.Clamp(Warhead, 0, 2)]}" : Labels[Index];

        // Results
        public float PenetrationMm, MuzzlePenetrationMm, KineticMm, OverpressureMm = -1f, SlopeExponent = 1.33f, MaxRangeM;
        public bool OutOfRange;
        /// <summary>Kinetic penetration at range with the vanilla constant (drives the game's own hover preview).</summary>
        public float PreviewPenetrationMm;
    }

    /// <summary>
    /// Penetration simulator (designer armour view). The vehicle is drawn as normal; the plate under the
    /// mouse (the whole continuous plate, as the freeform editor's plate select finds it: smoothing angle,
    /// corners and marked welds) is drawn over everything at 50% opacity, coloured from green (easily
    /// penetrated) to red (stops the threat) by its rating against the threat set in the right panel.
    /// </summary>
    internal static class PenSim
    {
        internal static readonly Threat T = new();

        /// <summary>The threat's rod (APDS / APFSDS) at its calibre.</summary>
        internal static RodSpec RodSpec(int kind) =>
            AmmoOverhaul.RodSpec.Of(kind, Math.Max(1f, T.CalibreMm) / 1000f, kind == AmmoKinds.APDS ? T.Apds : T.Apfsds);

        // ---- the threat shell's own settings (length, APCR core, jet, filler) ----------------------

        /// <summary>A gun shell (not a missile) of this type is the threat: its shell settings apply.</summary>
        private static bool ShellOf(int kind) => !T.IsMissile && kind >= 0 && kind < T.Length.Length;

        /// <summary>Projectile length over the usual (1 for rods and missiles).</summary>
        internal static float LengthOf(int kind) =>
            ShellOf(kind) && ShellLength.Applies(kind) ? Math.Clamp(T.Length[kind], ShellLength.MinRatio, ShellLength.MaxOf(kind)) : 1f;

        /// <summary>The threat's APCR core.</summary>
        internal static Penetrator Core()
        {
            var p = ApcrConfig.Round;
            if (T.CoreDia > 0f) p.CoreDiameter = Math.Clamp(T.CoreDia, ApcrSlot.DiaMin, ApcrSlot.DiaMax);
            if (T.CoreLen > 0f) p.CoreLength = Math.Clamp(T.CoreLen, ApcrSlot.LenMin, ApcrSlot.LenMax);
            return p;
        }

        /// <summary>Jet (calibres) of the threat's HEAT type.</summary>
        internal static float JetCal(int kind)
        {
            float j = T.IsMissile ? 0f : kind == AmmoKinds.HEATFS ? T.JetCalFs : T.JetCal;
            var (min, max) = HeatSlot.Limits(kind);
            return j > 0f ? Math.Clamp(j, min, max) : HeatSlot.Default(kind);
        }

        /// <summary>The Filler % of a gun shell (missiles keep their own scale).</summary>
        internal static float FillerRatio => T.IsMissile ? 1f : T.Filler;

        /// <summary>Mass over the gun's AP shot at the usual length (APCR: from its core).</summary>
        internal static float BaseMass(int kind) =>
            kind == AmmoKinds.APCR && !T.IsMissile ? Core().MassMultiplier : AmmoKinds.MassMultiplier(kind);

        /// <summary>Mass over the gun's AP shot at the set length.</summary>
        internal static float MassFactor(int kind) => BaseMass(kind) * LengthOf(kind);

        /// <summary>Muzzle velocity over the gun's: the type's, then the set length (a heavier shell leaves slower).</summary>
        internal static float VelocityFactor(int kind, float apMassKg, float calibreM)
        {
            float v = AmmoKinds.VelocityMultiplier(kind);
            if (kind == AmmoKinds.APCR && !T.IsMissile)
            {
                float e = ApcrConfig.VelocityExponent?.Value ?? 0f;
                v = Math.Abs(e) < 1e-6f ? 1f : Math.Clamp(MathF.Pow(Core().MassMultiplier, -e), 0.1f, 10f);
            }
            float f = LengthOf(kind);
            if (Math.Abs(f - 1f) < 1e-4f || apMassKg <= 0f) return v;
            float m = Math.Max(0.001f, apMassKg * BaseMass(kind));
            float c3 = ChargeKg(calibreM) / 3f;
            return v * Math.Clamp(MathF.Sqrt((m + c3) / (m * f + c3)), 0.2f, 2f);
        }

        /// <summary>Charge mass at this calibre: the own gun's case, scaled by calibre cubed; else a case 6 calibres long.</summary>
        private static float ChargeKg(float d)
        {
            if (ownChargeKg > 0f && ownCalibreMm > 0f) return ownChargeKg * MathF.Pow(d * 1000f / ownCalibreMm, 3f);
            return MathF.PI * 0.25f * d * d * 6f * d * 1150f;
        }

        /// <summary>The shell's penetrator constant: its type, filler share and (APCR) core. Mass at the set length, AP mass of the gun.</summary>
        internal static ushort Constant(int kind, ushort vanilla, float calibreM, float massKg, float apMassKg)
        {
            if (kind == AmmoKinds.APCR && !T.IsMissile)
            {
                var core = Core();
                float coreKg = apMassKg * core.MassMultiplier * core.CoreShare; // fixed by its size, whatever the length
                return KineticRule.Constant(vanilla, KineticRule.ApcrScale(calibreM * 1000f, massKg, core, coreKg));
            }
            float m0 = massKg / Math.Max(1e-4f, LengthOf(kind));
            return AmmoKinds.OwnConstant(kind, vanilla, calibreM * 1000f, massKg, KineticRule.FillerFraction(kind, m0, calibreM, FillerRatio));
        }

        /// <summary>Filler (kg) of a shell of this type and mass (at the set length): the usual length's x the Filler % x the length.</summary>
        internal static float FillerKg(int kind, Warhead w, float massKg, float calibreM)
        {
            float f = LengthOf(kind);
            return w.FillerKg(massKg / Math.Max(1e-4f, f), calibreM) * FillerRatio * f;
        }

        // Own-gun data for kinetic rounds (mass and drag scale with calibre from these).
        private static float ownCalibreMm, ownApMassKg, ownChargeKg;
        private static ProjectileDefinition ownDef;
        private static ushort vanillaConstant = 1800;

        private static bool wasOpen;
        internal static bool Active;
        private static float nextPlateScan;
        private static PlateStructure[] plates = Array.Empty<PlateStructure>();

        // Hover result

        internal static void Tick()
        {
            bool open = PenReplay.ViewIsOpen;
            if (open && !wasOpen) Opened();
            if (!open && wasOpen) Closed();
            wasOpen = open;
            Active = open;
            if (!open) return;
            Unhover();
            NormalLook();
            Loadout();
            Panel.Keep();
            Compute();
            Hover();
            Render();
        }

        /// <summary>
        /// Drops the designer's own hover. A part under the mouse when the view opens stays lit grey otherwise:
        /// the operator that would clear it does not always run in this view.
        /// </summary>
        private static void Unhover()
        {
            try
            {
                var h = DefaultOperatorBlock.Hoverer;
                if (h == null || h.WasCollected || !h.HasHovered) return;
                h.Clear();
                h.Apply();
            }
            catch { }
        }

        private static void Opened()
        {
            Plugin.Verb("Penetration simulator: opened.");
            Unhover();
            Deselect();
            if (ownApMassKg <= 0f) OwnShells(quiet: true);
            Compute();
            SyncPreview();
            Panel.Redraw();
        }

        /// <summary>
        /// Draw the vehicle as normal in the armour view: the overlay's solid colour is its X-ray material
        /// (null = each part's own material) and its hide filter hides parts (0 = nothing hidden). Set on
        /// the overlay itself, then re-applied, as patching those tiny methods is not safe.
        /// </summary>
        private static void NormalLook()
        {
            try
            {
                var overlay = ApheOverlay.LastConfig?.overlay;
                if (overlay == null) return;
                bool changed = false;
                if (overlay.XRayMaterial != null) { overlay.XRayMaterial = null; changed = true; }
                if (overlay.HideFilter != 0) { overlay.HideFilter = 0; changed = true; }
                if (overlay.ShowModules) { overlay.ShowModules = false; changed = true; }
                if (HoverMask.Apply(overlay)) changed = true;
                if (!changed) return;
                overlay.ReapplyReqested = true;
                overlay.RedrawRequired = true;
                Plugin.Verb("Penetration simulator: armour view set to the vehicle's own materials.");
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: normal look failed: {e.Message}"); }
        }

        private static void Closed()
        {
            HoverMask.Restore();
            PlateMap.Reset();
            Panel.Release();
            Panel.Redraw();
        }

        // ---- threat ---------------------------------------------------------------------------

        internal static void Compute()
        {
            var t = T;
            float d = Math.Max(1f, t.CalibreMm) / 1000f;
            t.OverpressureMm = -1f;
            t.OutOfRange = false;
            t.MaxRangeM = 0f;
            t.ShellMassKg = 0f;
            t.FillerKg = -1f;
            if (t.IsMissile)
            {
                var m = new MissileWarhead { Guidance = t.Guidance, Calibre = d, FillerSlider = LauncherData.MissileFiller(t.Filler), Tandem = t.Warhead == 2 && t.Guidance != Guidance.Rocket };
                try { t.MaxRangeM = MissileSpec.For(new LauncherSettings { Guidance = t.Guidance }, d).StatedRange; } catch { }
                t.OutOfRange = t.MaxRangeM > 0f && t.RangeM > t.MaxRangeM;
                if (t.Warhead == 0)
                {
                    float filler = m.HeFillerKg;
                    t.OverpressureMm = HeConfig.OverpressureMm(filler) * Math.Max(0f, MissileWarheadConfig.HeOverpressure.Value);
                    t.KineticMm = 0f;
                    t.PenetrationMm = t.MuzzlePenetrationMm = t.OverpressureMm;
                    t.SlopeExponent = 0f; // blast: the plate's angle does not matter
                }
                else
                {
                    float jet = m.Tandem ? m.PrecursorMm + m.MainMm : m.JetMm;
                    t.OverpressureMm = MissileWarheadConfig.OverpressureMm(m.Tandem ? m.TandemFillerKg : m.HeatFillerKg);
                    t.KineticMm = 0f;
                    t.PenetrationMm = t.MuzzlePenetrationMm = jet;
                    t.SlopeExponent = 1f;
                }
                if (t.OutOfRange) t.PenetrationMm = 0f;
                t.PreviewPenetrationMm = Math.Max(1f, t.PenetrationMm);
                return;
            }

            int kind = t.Index;
            float massAp = ApMass(d);
            if (AmmoKinds.IsRod(kind))
            {
                var rod = RodSpec(kind);
                float rv0 = Math.Max(1f, t.MuzzleVelocity) * rod.VelocityMultiplier(massAp);
                if (kind == AmmoKinds.APFSDS && (int)Math.Round(t.CalibreMm) == ownCalibreMm) rv0 *= apfsdsCharge; // its case section's charge
                float rv = rod.SpeedAt(rv0, t.RangeM);
                t.SlopeExponent = rod.SlopeExponent;
                t.KineticMm = t.PenetrationMm = rod.PenetrationMm(rv);
                t.MuzzlePenetrationMm = rod.PenetrationMm(rv0);
                t.PreviewPenetrationMm = Math.Max(1f, t.KineticMm);
                return;
            }
            float len = LengthOf(kind);
            float mass = massAp * MassFactor(kind);
            float v0 = Math.Max(1f, t.MuzzleVelocity) * VelocityFactor(kind, massAp, d);
            float drag = kind == AmmoKinds.APCR ? ApcrConfig.Drag : CapConfig.Drag(kind);
            float v = SpeedAt(v0, d, mass, drag, t.RangeM);
            float slope = SimRules.SlopeExponent(kind);
            t.SlopeExponent = float.IsNaN(slope) ? 1.33f : slope;
            t.ShellMassKg = mass;

            if (AmmoKinds.IsHeat(kind))
            {
                // The jet follows the filler setting but not the projectile's length; the blast follows both.
                t.PenetrationMm = t.MuzzlePenetrationMm = kind == AmmoKinds.HEATFS
                    ? RodConfig.HeatFsPenetrationMm(d, t.Filler, JetCal(kind)) : HeatConfig.ChemicalPenetrationMm(d, t.Filler, JetCal(kind));
                t.FillerKg = HeatConfig.FillerKg(d) * t.Filler * len;
                t.OverpressureMm = HeatConfig.OverpressureMm(t.FillerKg);
                t.KineticMm = Math.Max(0f, HeatConfig.KineticPenetrationMm.Value);
                t.SlopeExponent = 1f;
                t.PreviewPenetrationMm = Math.Max(1f, t.KineticMm);
                return;
            }
            if (kind == AmmoKinds.HE)
            {
                t.KineticMm = HeConfig.PenetrationMm(mass, d, v);
                float filler = FillerKg(kind, Warhead.He, mass, d);
                t.FillerKg = filler;
                t.OverpressureMm = Warhead.He.OverpressureMm(filler);
                t.PenetrationMm = Math.Max(t.KineticMm, t.OverpressureMm);
                t.MuzzlePenetrationMm = Math.Max(HeConfig.PenetrationMm(mass, d, v0), t.OverpressureMm);
                if (t.OverpressureMm >= t.KineticMm) t.SlopeExponent = 0f;
                t.PreviewPenetrationMm = Math.Max(1f, t.KineticMm);
                return;
            }

            ushort own = Constant(kind, vanillaConstant, d, mass, massAp);
            t.KineticMm = Pen(d, mass, v, own);
            t.PenetrationMm = t.KineticMm;
            t.MuzzlePenetrationMm = Pen(d, mass, v0, own);
            t.PreviewPenetrationMm = Math.Max(1f, Pen(d, massAp, SpeedAt(Math.Max(1f, t.MuzzleVelocity), d, massAp, 1f, t.RangeM), vanillaConstant));
            var w = AmmoKinds.WarheadOf(kind);
            if (w != null && ShellFiller.HasFiller(kind))
            {
                t.FillerKg = FillerKg(kind, w, mass, d);
                t.OverpressureMm = w.OverpressureMm(t.FillerKg);
            }
        }

        private static float Pen(float d, float mass, float speed, ushort constant)
        {
            try { return Math.Max(0f, PenetrationUtils.ComputePenetration(d * 1000f, mass, speed, constant)); }
            catch { return 0f; }
        }

        /// <summary>
        /// AP shot mass at this calibre. The own gun's calibre: its shell size's figure (what the ammunition data
        /// shows). Any other calibre: the game's own formula for a shell of that calibre, so it does not depend on
        /// the gun fitted. Every other round type is this mass times its own factor, unchanged.
        /// </summary>
        private static float ApMass(float d)
        {
            float mm = d * 1000f;
            if (ownApMassKg > 0f && ownCalibreMm > 0f && Math.Abs(mm - ownCalibreMm) < 0.5f) return ownApMassKg;
            float game = GameApMass(mm);
            if (game > 0f) return game;
            if (ownApMassKg > 0f && ownCalibreMm > 0f) return ownApMassKg * MathF.Pow(mm / ownCalibreMm, 3f);
            return 7850f * MathF.PI * 0.25f * d * d * 3.2f * d;
        }

        /// <summary>The game's AP shot mass (kg) for a calibre in mm; 0 if it cannot be read.</summary>
        private static float GameApMass(float mm)
        {
            try
            {
                float m = Sprocket.ProjectilePhysicsSystems.ShellProperties.GetProjectileMass((ushort)Math.Clamp((int)Math.Round(mm), 1, ushort.MaxValue));
                return float.IsFinite(m) && m > 0f ? m : 0f;
            }
            catch { return 0f; }
        }

        /// <summary>The threat shell's real speed at the target (muzzle velocity less drag over the range): the replay flies a
        /// shell in at this, not at the hover preview's speed.</summary>
        internal static float ImpactSpeed(int kind)
        {
            if (AmmoKinds.IsRod(kind))
            {
                // The rod: launched faster than the full-bore shell, with its own drag.
                var rod = RodSpec(kind);
                float rv0 = Math.Max(1f, T.MuzzleVelocity) * rod.VelocityMultiplier(ApMass(Math.Max(0.001f, T.CalibreMm / 1000f)));
                float rv = rod.SpeedAt(rv0, T.RangeM);
                return float.IsFinite(rv) && rv > 1f ? rv : rv0;
            }
            float d = Math.Max(0.001f, T.CalibreMm / 1000f);
            float massAp = ApMass(d);
            float mass = massAp * MassFactor(kind);
            float v0 = Math.Max(1f, T.MuzzleVelocity) * VelocityFactor(kind, massAp, d);
            float drag = kind == AmmoKinds.APCR ? ApcrConfig.Drag : CapConfig.Drag(kind);
            float v = SpeedAt(v0, d, mass, drag, T.RangeM);
            return float.IsFinite(v) && v > 1f ? v : v0;
        }

        /// <summary>Speed after flying this far: the game's drag (own round, scaled by calibre squared) over the scaled mass.</summary>
        private static float SpeedAt(float v0, float d, float mass, float dragMul, float range)
        {
            if (range <= 0f || mass <= 0f) return v0;
            float s2 = ownCalibreMm > 0f ? MathF.Pow(d * 1000f / ownCalibreMm, 2f) : 1f;
            double x = 0, v = v0;
            const float dt = 0.005f;
            for (int i = 0; i < 200000 && x < range && v > 1; i++)
            {
                double f;
                if (ownDef != null)
                {
                    try { f = ownDef.CalculateDragForce((float)v) * s2; }
                    catch { ownDef = null; f = 0.5 * 1.225 * 0.3 * Math.PI * 0.25 * d * d * v * v; }
                }
                else f = 0.5 * 1.225 * 0.3 * Math.PI * 0.25 * d * d * v * v;
                double a = f * dragMul / mass;
                double step = Math.Min(dt, (range - x) / v);
                x += v * step;
                v -= a * step;
            }
            return (float)Math.Max(0, v);
        }

        /// <summary>Resets calibre, muzzle velocity and filler to the vehicle's own gun (a Launcher for missiles).</summary>
        internal static void OwnShells(bool quiet = false)
        {
            try
            {
                Cannon pick = null, fallback = null;
                foreach (var c in UnityEngine.Object.FindObjectsOfType<Cannon>())
                {
                    if (c == null) continue;
                    bool launcher = Launchers.Is(c);
                    if (launcher == T.IsMissile) { pick = c; break; }
                    fallback ??= c;
                }
                pick ??= fallback;
                if (pick == null) { if (!quiet) Plugin.Verb("Penetration simulator: no gun on the vehicle."); return; }
                Load(pick);
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Penetration simulator: own shells failed: {e.Message}"); }
        }

        /// <summary>The threat becomes this round of this gun on the vehicle (its saved calibre, velocity, filler and rod).</summary>
        internal static void Use(Cannon gun, int kind)
        {
            try
            {
                if (gun == null || gun.WasCollected) return;
                if (Launchers.Is(gun))
                {
                    T.Index = Threat.MissileBase + (int)LauncherData.For(gun.Blueprint).Guidance;
                    T.Warhead = kind == AmmoKinds.HE ? 0 : 1;
                }
                else T.Index = Math.Clamp(kind, 0, Threat.MissileBase - 1);
                Load(gun);
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Penetration simulator: loading the round failed: {e.Message}"); }
        }

        /// <summary>The loaded gun's APFSDS velocity over its other rounds' (the case section's charge).</summary>
        private static float apfsdsCharge = 1f;

        private static void Load(Cannon pick)
        {
            {
                var slot = pick.ShellBlueprint;
                if (slot != null) T.CalibreMm = slot.Diameter;
                bool isLauncher = Launchers.Is(pick);
                if (isLauncher)
                {
                    if (!T.IsMissile) T.Index = Threat.MissileBase + (int)LauncherData.For(pick.Blueprint).Guidance;
                    else T.Index = Threat.MissileBase + (int)LauncherData.For(pick.Blueprint).Guidance;
                }
                else
                {
                    float v0 = 0f;
                    try { v0 = pick.muzzleVelocity; } catch { }
                    if (v0 <= 1f) try { v0 = pick.Blueprint.MuzzleVelocity; } catch { }
                    try { v0 *= NeckedCase.VelocityFactor(slot, pick.Blueprint); } catch { }
                    apfsdsCharge = 1f;
                    try { float n = NeckedCase.VelocityFactor(slot, pick.Blueprint); if (n > 0f) apfsdsCharge = NeckedCase.VelocityFactorFor(slot, pick.Blueprint, AmmoKinds.APFSDS) / n; } catch { }
                    if (v0 > 1f) T.MuzzleVelocity = v0;
                    if (slot != null)
                    {
                        T.Apds = RodData.For(slot, AmmoKinds.APDS).Copy();
                        T.Apfsds = RodData.For(slot, AmmoKinds.APFSDS).Copy();
                        ownCalibreMm = slot.Diameter;
                        // The shell's own settings on this gun: lengths, APCR core, jets, the case's charge.
                        for (int k = 0; k < T.Length.Length; k++) T.Length[k] = ShellLength.Factor(slot, k);
                        var core = ApcrSlot.Of(slot);
                        T.CoreDia = core.CoreDiameter; T.CoreLen = core.CoreLength;
                        T.JetCal = HeatSlot.Cal(slot, AmmoKinds.HEAT);
                        T.JetCalFs = HeatSlot.Cal(slot, AmmoKinds.HEATFS);
                        try
                        {
                            float cd = slot.Diameter / 1000f;
                            ownChargeKg = MathF.PI * 0.25f * cd * cd * (slot.PropellantLength / 1000f) * 1150f * NeckedCase.MassFactor(slot);
                        }
                        catch { ownChargeKg = 0f; }
                        var ap = AmmoKinds.Entry(slot, AmmoKinds.AP);
                        ownDef = GunSight.Definition(ap);
                        // The AP shot's mass as the ammunition data shows it: the shell size's own figure. The
                        // registered AP round carries its set Length (%) already, and the last gun's figure must
                        // not linger, so those are only fallbacks.
                        float slotMass = 0f, defMass = 0f;
                        try { slotMass = slot.ProjectileMass; } catch { }
                        try { if (ownDef != null) defMass = ownDef.Mass / Math.Max(0.01f, ShellLength.Factor(slot, AmmoKinds.AP)); } catch { }
                        ownApMassKg = slotMass > 0f ? slotMass : defMass;
                        if (ownApMassKg <= 0f)
                            try { ownApMassKg = CannonUi.ApMass(); } catch { }
                        Plugin.Verb($"Penetration simulator: AP mass {ownApMassKg:0.###} kg (shell size {slotMass:0.###} kg, registered round at usual length {defMass:0.###} kg, game formula for {slot.Diameter} mm {GameApMass(slot.Diameter):0.###} kg).");
                        if (ap != null)
                            foreach (var fd in ap.functionDefinitions)
                            {
                                var apDef = fd?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                                if (apDef != null) { vanillaConstant = apDef.PenetratorConstant; break; }
                            }
                    }
                }
                T.Filler = ShellFiller.Saved(pick.Blueprint, T.Kind);
                Compute();
                SyncPreview();
                Plugin.Verb($"Penetration simulator: {T.Label} of {LauncherData.SafeName(pick.Blueprint)}: {T.CalibreMm:0} mm, {T.MuzzleVelocity:0} m/s, " +
                            $"filler {T.Filler * 100f:0}%, AP mass {ownApMassKg:0.###} kg, constant {vanillaConstant}{(ownDef == null ? ", estimated drag" : "")}.");
            }
        }

        /// <summary>A round carried on the vehicle: a gun and an ammo type stowed for it.</summary>
        internal sealed class Carried
        {
            public Cannon Gun;
            public int Kind;
            public string Label;
            public UnityAction Pick;
        }

        private static readonly List<Carried> carried = new();
        /// <summary>The loadout as last scanned (drawing reads this; the scan runs from the tick, never while a panel draws).</summary>
        internal static List<Carried> CarriedRounds => carried;
        private static string carriedKey = "";
        private static float nextCarriedScan;

        /// <summary>Each gun's ammo types in the racks that feed it (charge racks hold no type), named "gun name TYPE".</summary>
        internal static List<Carried> Loadout()
        {
            if (Time.unscaledTime < nextCarriedScan) return carried;
            nextCarriedScan = Time.unscaledTime + 1f;
            var found = new List<(Cannon gun, int kind)>();
            try
            {
                foreach (var gun in UnityEngine.Object.FindObjectsOfType<Cannon>())
                {
                    if (gun == null) continue;
                    var root = gun.VehicleRoot;
                    var slot = gun.ShellBlueprint;
                    if (root == null || slot == null) continue;
                    var kinds = new SortedSet<int>();
                    foreach (var rack in root.GetComponentsInChildren<Sprocket.Vehicles.AmmunitionStorage.AmmoRack>(true))
                    {
                        if (rack == null || rack.ShellSizeBlueprintID != gun.ShellSizeBlueprintID) continue;
                        if (RackKinds.Of(rack) == RackKind.Charge) continue;
                        kinds.Add(AmmoCapacity.AmmoTypeOf(rack, slot));
                    }
                    foreach (int k in kinds) found.Add((gun, k));
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: loadout scan failed: {e.Message}"); }
            string key = string.Join(";", found.ConvertAll(f => $"{f.gun.Pointer}:{f.kind}:{LauncherData.SafeName(f.gun.Blueprint)}"));
            if (key == carriedKey) return carried;
            carriedKey = key;
            carried.Clear();
            foreach (var (gun, kind) in found)
            {
                var g = gun; int k = kind;
                carried.Add(new Carried
                {
                    Gun = g, Kind = k,
                    Label = $"{LauncherData.SafeName(g.Blueprint)} {AmmoKinds.Label(k)}",
                    Pick = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => { Use(g, k); Changed(); })),
                });
            }
            Panel.Redraw();
            return carried;
        }

        /// <summary>Points the game's own hover preview and click replay at the threat (round type, calibre, penetration).</summary>
        internal static void SyncPreview()
        {
            try
            {
                ApheOverlay.Mode = T.Kind;
                ApheOverlay.Clear();
                var cfg = ApheOverlay.LastConfig;
                if (cfg == null) return;
                float calibreMm = AmmoKinds.IsRod(T.Kind) ? RodSpec(T.Kind).DiameterM * 1000f : T.CalibreMm; // the rod's own width
                cfg.Calibre.Value = Math.Clamp(calibreMm, 1f, 1000f);
                cfg.Penetration.Value = Math.Max(1f, T.PreviewPenetrationMm);
                cfg.overlay.RedrawRequired = true;
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: preview sync failed: {e.Message}"); }
        }

        internal static void Changed()
        {
            Compute();
            SyncPreview();
            PlateMap.Dirty(); // recolour the hovered plate
            Panel.Redraw();
        }

        // ---- selection --------------------------------------------------------------------------

        internal static Sprocket.VehicleDesigner.VehicleEditor Editor;

        private static void Deselect()
        {
            try
            {
                var ops = Editor?.operations;
                if (ops == null) { Plugin.Verb("Penetration simulator: editor not found, selection kept."); return; }
                ops.DeselectAll(0);
                Plugin.Verb("Penetration simulator: selection cleared.");
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: deselect failed: {e.Message}"); }
        }

        // ---- hovered plate (see PlateMap) -------------------------------------------------------

        internal static string PlateText = "";

        internal static bool EffectiveMode()
        {
            try { return ApheOverlay.LastConfig?.thicknessMode == ArmourOverlayConfig.ThicknessMode.Effective; } catch { return false; }
        }

        private static void Hover() => PlateMap.Hover();

        private static void Render() => PlateMap.Render();
    }

    /// <summary>Own gizmo renderer for the plate highlight (a copy of the game's), drawing over the vehicle.</summary>
    /// <summary>
    /// The armour view's selection mask, narrowed to plate structures while the simulator is open (and its
    /// replay plays), so modules show no hover; the view's own mask comes back when it closes.
    /// </summary>
    internal static class HoverMask
    {
        internal const Sprocket.Vehicles.Colliders.VehicleColliderLayerMask Plates =
            Sprocket.Vehicles.Colliders.VehicleColliderLayerMask.PlateStructure | Sprocket.Vehicles.Colliders.VehicleColliderLayerMask.PlateStructureInterior;
        private static Sprocket.Vehicles.VehicleOverlay held;
        private static Sprocket.Vehicles.Colliders.VehicleColliderLayerMask saved;

        /// <summary>The tester is open, or a replay is shown in it: no part may be hovered, selected or picked up.</summary>
        internal static bool Suppressed => PenSim.Active || (PenReplay.Active && PenReplay.ViewIsOpen);

        /// <returns>True when the mask was changed (the view must be re-applied).</returns>
        internal static bool Apply(Sprocket.Vehicles.VehicleOverlay overlay)
        {
            if (overlay == null) return false;
            if (held != null && held.Pointer == overlay.Pointer && overlay.SelectLayerMask == (saved & Plates)) return false;
            if (held == null || held.Pointer != overlay.Pointer) { Restore(); held = overlay; saved = overlay.SelectLayerMask; }
            overlay.SelectLayerMask = saved & Plates;
            Plugin.Verb($"Penetration simulator: armour view selection {saved} -> {overlay.SelectLayerMask}.");
            return true;
        }

        internal static void Restore()
        {
            if (held == null) return;
            try
            {
                if (!held.WasCollected)
                {
                    held.SelectLayerMask = saved;
                    held.ReapplyReqested = true;
                    Plugin.Verb($"Penetration simulator: armour view selection restored to {saved}.");
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: selection restore failed: {e.Message}"); }
            held = null;
        }
    }

    /// <summary>The designer's hover and click cast: plates only while the simulator is open (the cast keeps its own copy of the mask).</summary>
    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.PartCaster), nameof(Sprocket.VehicleDesigner.PartCaster.Sample))]
    internal static class PartCasterMaskPatch
    {
        private static void Prefix(Sprocket.VehicleDesigner.PartCaster __instance, out int __state)
        {
            __state = int.MinValue;
            if (!HoverMask.Suppressed) return;
            try { __state = __instance.SelectLayerMask; __instance.SelectLayerMask = __state & (int)HoverMask.Plates; } catch { }
        }

        private static void Postfix(Sprocket.VehicleDesigner.PartCaster __instance, int __state)
        {
            if (__state == int.MinValue) return;
            try { __instance.SelectLayerMask = __state; } catch { }
        }
    }

    /// <summary>
    /// While the tester or a replay is shown, the designer's own part handling is off: the default pointer
    /// operator (hover, click to select) and the transform operator (pick up, drag, duplicate) do nothing, so a
    /// click meant for a shot never grabs a module. The tester's own clicks go through the armour overlay's operator.
    /// </summary>
    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.VehicleEditorDefaultPointerOperator), nameof(Sprocket.VehicleDesigner.VehicleEditorDefaultPointerOperator.Update))]
    internal static class DefaultOperatorBlock
    {
        private static bool cleared;

        internal static Sprocket.VehicleDesigner.VehicleComponentHoverer Hoverer;

        private static bool Prefix(Sprocket.VehicleDesigner.VehicleEditorDefaultPointerOperator __instance,
            Sprocket.PointerOperators.PointerInputHandleResult aggregatedResult, ref Sprocket.PointerOperators.PointerInputHandleResult __result)
        {
            try { Hoverer = __instance.hoverer; } catch { }
            if (!HoverMask.Suppressed) { cleared = false; return true; }
            if (!cleared)
            {
                cleared = true;
                Plugin.Verb("Penetration simulator: part hover, selection and pick-up off.");
            }
            // Drop any hover that got through (it would otherwise stay lit, the operator that clears it being off).
            try { var h = Hoverer; if (h != null && h.HasHovered) { h.Clear(); h.Apply(); } } catch { }
            __result = aggregatedResult;
            return false;
        }
    }

    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.VehiclePartTransformManipulationOperator), nameof(Sprocket.VehicleDesigner.VehiclePartTransformManipulationOperator.Update))]
    internal static class TransformOperatorBlock
    {
        private static bool Prefix(Sprocket.PointerOperators.PointerInputHandleResult aggregatedResult, ref Sprocket.PointerOperators.PointerInputHandleResult __result)
        {
            if (!HoverMask.Suppressed) return true;
            __result = aggregatedResult;
            return false;
        }
    }

    /// <summary>Keyboard routes to picking up or duplicating the part under the cursor: off as well.</summary>
    [HarmonyPatch]
    internal static class PickupBlock
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            var t = typeof(Sprocket.VehicleDesigner.VehiclePartTransformManipulationOperator);
            foreach (var name in new[] { "TryPickupPartUnderCursor", "DuplicatePartUnderCursor", "DuplicateAndBeginTransform", "BeginTransform" })
            {
                var m = AccessTools.Method(t, name);
                if (m != null) yield return m;
            }
        }

        private static bool Prefix(ref bool __result)
        {
            if (!HoverMask.Suppressed) return true;
            __result = false;
            return false;
        }
    }

    /// <summary>No part takes a hover while the tester or a replay is shown.</summary>
    [HarmonyPatch(typeof(Sprocket.VehicleDesigner.VehicleComponentHoverer), nameof(Sprocket.VehicleDesigner.VehicleComponentHoverer.SetHoverCandidate))]
    internal static class HoverCandidateBlock
    {
        private static bool Prefix() => !HoverMask.Suppressed;
    }

    /// <summary>Parts draw no hover or selection outline while the tester or a replay is shown.</summary>
    [HarmonyPatch]
    internal static class PartOutlineBlock
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var t in new[] { typeof(Sprocket.Vehicles.VehicleComponentQuery), typeof(Sprocket.Vehicles.Colliders.VehicleColliderMarking) })
                foreach (var name in new[] { "IsHovered", "IsSelected" })
                {
                    var m = AccessTools.Method(t, name);
                    if (m != null) yield return m;
                }
        }

        private static bool Prefix(ref bool __result)
        {
            if (!HoverMask.Suppressed) return true;
            __result = false;
            return false;
        }
    }

    /// <summary>No damage-model collider outlines (wheels, modules) while the tester or a replay is shown.</summary>
    [HarmonyPatch]
    internal static class ColliderGizmoBlock
    {
        private static bool logged;

        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var t in new[] { typeof(Sprocket.Vehicles.Colliders.VehicleCollider), typeof(Sprocket.Vehicles.Colliders.VehicleBoxCollider),
                                      typeof(Sprocket.Vehicles.Colliders.VehicleMeshCollider), typeof(Sprocket.Vehicles.Colliders.VehicleSphereCollider) })
            {
                var m = AccessTools.DeclaredMethod(t, "DrawGizmos");
                if (m != null) yield return m;
            }
        }

        private static bool Prefix(Sprocket.Vehicles.Colliders.VehicleCollider __instance)
        {
            if (!HoverMask.Suppressed) return true;
            if (!logged)
            {
                logged = true;
                string owner = "?";
                try { owner = __instance.Owner?.GetIl2CppType()?.Name ?? "?"; } catch { }
                Plugin.Verb($"Penetration simulator: collider outlines hidden (first: {__instance.GetIl2CppType().Name} of {owner}).");
            }
            return false;
        }
    }

    /// <summary>
    /// The armour view also draws the vehicle's damage model (wheel and part hitboxes in thickness colours) through
    /// its damage-model renderer: switched off while the tester or a replay is shown, back on when it closes.
    /// </summary>
    internal static class DamageModelHide
    {
        private static readonly List<MeshRenderer> hidden = new();
        private static float next;
        private static bool logged;

        internal static void Update()
        {
            if (!HoverMask.Suppressed) { Restore(); return; }
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.25f; // the game rebuilds the models when the vehicle changes
            int count = 0;
            var vehicles = UnityEngine.Object.FindObjectsOfType<Sprocket.Vehicles.Vehicle>();
            if (vehicles == null) return;
            var damageMats = new HashSet<IntPtr>();
            foreach (var v in vehicles)
            {
                Sprocket.DamageModelling.CompoundStructureRenderer r = null;
                try { r = v?.damageModelRenderer?.TryCast<Sprocket.DamageModelling.CompoundStructureRenderer>(); } catch { }
                if (r == null) continue;
                try { if (r.material != null) damageMats.Add(r.material.Pointer); } catch { }
                if (r.renderers == null) continue;
                foreach (var sr in r.renderers)
                {
                    MeshRenderer mr = null;
                    try { mr = sr?.TryCast<Sprocket.DamageModelling.CompoundStructureRenderer.PlateStructureRenderer>()?.model?.meshRenderer; } catch { }
                    if (mr == null || !mr.enabled) continue;
                    mr.enabled = false;
                    hidden.Add(mr);
                    count++;
                }
            }
            // Shadow proxies (simplified copies of wheels, guns and modules that only cast shadows): with the view
            // on the vehicle's own materials the game draws them as well, a second smaller set inside each part.
            {
                var all = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
                if (all != null)
                    foreach (var mr in all)
                    {
                        if (mr == null || !mr.enabled) continue;
                        try
                        {
                            if (mr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                            var m = mr.sharedMaterial;
                            if (m == null || !m.name.StartsWith("VehicleShadowProxy")) continue;
                            proxies.Add((mr, mr.shadowCastingMode));
                            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                            proxyCount++;
                        }
                        catch { }
                    }
                foreach (var smr in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>() ?? new Il2CppReferenceArray<SkinnedMeshRenderer>(0))
                {
                    if (smr == null || !smr.enabled) continue;
                    try
                    {
                        if (smr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                        var m = smr.sharedMaterial;
                        if (m == null || !m.name.StartsWith("VehicleShadowProxy")) continue;
                        proxies.Add((smr, smr.shadowCastingMode));
                        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                        proxyCount++;
                    }
                    catch { }
                }
                if (proxyCount > 0) { Plugin.Verb($"Penetration simulator: {proxyCount} shadow prox(ies) back to shadows only."); proxyCount = 0; }
            }
            // Any other model drawn with the damage model's material (not every structure is in that list).
            if (damageMats.Count > 0)
            {
                var all = UnityEngine.Object.FindObjectsOfType<MeshRenderer>();
                if (all != null)
                    foreach (var mr in all)
                    {
                        if (mr == null || !mr.enabled) continue;
                        Material m = null;
                        try { m = mr.sharedMaterial; } catch { }
                        if (m == null || !damageMats.Contains(m.Pointer)) continue;
                        mr.enabled = false;
                        hidden.Add(mr);
                        count++;
                    }
            }
            if (count > 0) Plugin.Verb($"Penetration simulator: damage model display hidden ({count} more part(s), {hidden.Count} in all).");
            if (!logged) { logged = true; Census(vehicles); }
        }

        /// <summary>Once per opening: what is drawn around the vehicle, by material, so stray geometry can be named.</summary>
        private static void Census(Il2CppArrayBase<Sprocket.Vehicles.Vehicle> vehicles)
        {
            try
            {
                Bounds? box = null;
                foreach (var v in vehicles)
                {
                    if (v == null) continue;
                    foreach (var r in v.GetComponentsInChildren<Renderer>())
                        if (r != null && r.enabled) { if (box == null) box = r.bounds; else { var b = box.Value; b.Encapsulate(r.bounds); box = b; } }
                }
                if (box == null) return;
                var near = box.Value; near.Expand(0.5f);
                var groups = new Dictionary<string, (int n, string path)>();
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !near.Intersects(r.bounds)) continue;
                    string mat = "none", shader = "";
                    try { var m = r.sharedMaterial; if (m != null) { mat = m.name; shader = m.shader != null ? m.shader.name : ""; } } catch { }
                    string key = $"{r.GetIl2CppType().Name} | {mat} | {shader}";
                    if (groups.TryGetValue(key, out var g)) groups[key] = (g.n + 1, g.path);
                    else
                    {
                        var t = r.transform; string path = t.name;
                        for (int i = 0; i < 4 && t.parent != null; i++) { t = t.parent; path = t.name + "/" + path; }
                        groups[key] = (1, path);
                    }
                }
                var sb = new System.Text.StringBuilder("Penetration simulator: drawn around the vehicle (renderer | material | shader: count, e.g. path):");
                foreach (var kv in groups) sb.Append($"\n  {kv.Key}: {kv.Value.n}, e.g. {kv.Value.path}");
                Plugin.Verb(sb.ToString());
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: census failed: {e.Message}"); }
        }

        private static readonly List<(Renderer r, UnityEngine.Rendering.ShadowCastingMode mode)> proxies = new();
        private static int proxyCount;

        internal static void Restore()
        {
            if (proxies.Count > 0)
            {
                // Shadows only is a proxy's own state; the mode taken from it was the armour view's, which drew it.
                // The tester closes when that view does, so putting the view's mode back left every proxy drawn in
                // the normal view (white copies inside wheels and modules). They stay shadows only.
                Plugin.Verb($"Penetration simulator: {proxies.Count} shadow prox(ies) left as shadows only.");
                proxies.Clear();
            }
            if (hidden.Count == 0) return;
            foreach (var mr in hidden) try { if (mr != null && !mr.WasCollected && mr) mr.enabled = true; } catch { }
            Plugin.Verb($"Penetration simulator: damage model display restored ({hidden.Count} part(s)).");
            hidden.Clear();
            logged = false;
        }
    }

    internal static class HighlightCanvas
    {
        private static Visualizer viz;
        private static Material through;
        private static bool failed, dirty;

        private static bool Ensure()
        {
            if (failed) return false;
            if (viz != null && viz) return true;
            try
            {
                var all = UnityEngine.Object.FindObjectsOfType<Visualizer>();
                Visualizer source = null;
                if (all != null) foreach (var v in all) if (v != null && !v.gameObject.name.StartsWith("AmmoOverhaul")) { source = v; break; }
                if (source == null) return false;
                var go = UnityEngine.Object.Instantiate(source.gameObject);
                go.name = "AmmoOverhaul_PlateHighlight";
                go.hideFlags = HideFlags.DontSave;
                viz = go.GetComponent<Visualizer>();
                try { viz.Initiate(); } catch { }
                try { if (Camera.main != null) viz.SetActiveCamera(Camera.main); } catch { }
                viz.Clear();
                viz.Apply();
                through = MakeThrough(viz.meshGizmoRenderer?.defaultMat ?? viz.meshGizmoRenderer?.defaultMaterialSource);
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogWarning($"Penetration simulator: highlight renderer unavailable ({e.Message}).");
                return false;
            }
        }

        /// <summary>A copy of the gizmo material that ignores depth, so the plate shows through decorative parts.</summary>
        private static Material MakeThrough(Material source)
        {
            if (source == null) { Plugin.Verb("Penetration simulator: no gizmo material; using the default."); return null; }
            var m = new Material(source) { name = "AmmoOverhaul plate highlight", hideFlags = HideFlags.HideAndDontSave };
            var set = new List<string>();
            foreach (var p in new[] { "_ZTest", "_ZTestTransparent", "_ZTestDepthEqualForOpaque", "_ZTestGBuffer" })
                if (m.HasProperty(p)) { m.SetFloat(p, (float)UnityEngine.Rendering.CompareFunction.Always); set.Add(p); }
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            // Keep the source's queue: HDRP draws nothing outside its opaque and transparent ranges (4000, Overlay, is skipped).
            // Within its range it goes last, so the vehicle drawn before it cannot cover it.
            m.renderQueue = source.renderQueue <= 2500 ? 2500 : Math.Max(source.renderQueue, 3000);
            float surface = m.HasProperty("_SurfaceType") ? m.GetFloat("_SurfaceType") : -1f;
            Plugin.Verb($"Penetration simulator: highlight material from shader '{source.shader?.name}' (queue {m.renderQueue}, surface {surface}), depth test off via [{string.Join(", ", set)}].");
            return m;
        }

        private static Camera camera;

        internal static void Draw(List<(Mesh mesh, Color colour)> parts)
        {
            if (!Ensure()) return;
            try
            {
                // The designer's camera can be replaced (view changes): the renderer must follow it, or it draws nowhere.
                var cam = Camera.main;
                if (cam != null && cam != camera)
                {
                    camera = cam;
                    try { viz.SetActiveCamera(cam); } catch { }
                    Plugin.Verb($"Penetration simulator: highlight drawn for camera '{cam.name}'.");
                }
                if (!viz.gameObject.activeSelf) viz.gameObject.SetActive(true);
                if (through == null || through.WasCollected)
                {
                    tinted.Clear();
                    through = MakeThrough(viz.meshGizmoRenderer?.defaultMat ?? viz.meshGizmoRenderer?.defaultMaterialSource);
                }
                viz.Clear();
                foreach (var (mesh, colour) in parts)
                    viz.meshGizmoRenderer.Draw(mesh, Vector3.zero, Quaternion.identity, Vector3.one, colour, Tinted(colour));
                viz.Apply();
                dirty = true;
            }
            catch (Exception e)
            {
                // Rebuild the renderer next time rather than giving up for the session.
                Plugin.Logger.LogWarning($"Penetration simulator: highlight drawing failed ({e.Message}); rebuilding the renderer.");
                try { if (viz != null && viz) UnityEngine.Object.Destroy(viz.gameObject); } catch { }
                viz = null; camera = null;
            }
        }

        /// <summary>The highlight colour for armour over penetration: green (trivially penetrated) to red (stops it), half see-through.</summary>
        internal static Color Ramp(float ratio)
        {
            var c = Color.HSVToRGB(0.33f * (1f - Mathf.Clamp01(ratio)), 1f, 1f);
            c.a = 0.5f;
            return c;
        }

        private static Texture2D rampTex;
        private static Material ramp, depthOnly;

        /// <summary>
        /// The depth pass: draws nothing visible, ignores the vehicle's depth and writes its own, so the colour pass
        /// after it (depth test less-or-equal) shows only the highlight's nearest surface at each pixel.
        /// </summary>
        private static Material DepthMaterial()
        {
            if (through == null) return null;
            if (depthOnly != null && !depthOnly.WasCollected) return depthOnly;
            depthOnly = new Material(through) { name = "AmmoOverhaul plate highlight depth", hideFlags = HideFlags.HideAndDontSave };
            foreach (var p in new[] { "_ZWrite", "_TransparentZWrite" }) if (depthOnly.HasProperty(p)) depthOnly.SetFloat(p, 1f);
            foreach (var p in new[] { "_UnlitColor", "_BaseColor", "_Color", "_TintColor" }) if (depthOnly.HasProperty(p)) depthOnly.SetColor(p, new Color(0f, 0f, 0f, 0f));
            depthOnly.renderQueue = through.renderQueue;
            Plugin.Verb($"Penetration simulator: highlight depth pass (queue {depthOnly.renderQueue}, z write {(depthOnly.HasProperty("_ZWrite") ? depthOnly.GetFloat("_ZWrite") : -1f)}).");
            return depthOnly;
        }

        /// <summary>The see-through material with the colour ramp as its texture: the mesh's texture coordinate picks the colour, blended between vertices.</summary>
        private static Material RampMaterial()
        {
            if (through == null) return null;
            if (ramp != null && !ramp.WasCollected && rampTex != null && !rampTex.WasCollected) return ramp;
            // Across: armour over penetration (green to red). Down: brightness, 0 to 1 (the edge shading).
            const int W = 256, H = 32;
            rampTex = new Texture2D(W, H, TextureFormat.RGBA32, false, false)
            {
                name = "AmmoOverhaul highlight ramp", hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            var px = new Il2CppStructArray<Color>(W * H);
            for (int y = 0; y < H; y++)
            {
                float b = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var c = Ramp(x / (float)(W - 1));
                    px[y * W + x] = new Color(c.r * b, c.g * b, c.b * b, c.a);
                }
            }
            rampTex.SetPixels(px);
            rampTex.Apply(false, false);
            ramp = new Material(through) { name = "AmmoOverhaul plate highlight ramp", hideFlags = HideFlags.HideAndDontSave };
            var maps = new List<string>();
            foreach (var p in new[] { "_UnlitColorMap", "_BaseColorMap", "_MainTex", "_ColorMap" })
                if (ramp.HasProperty(p)) { ramp.SetTexture(p, rampTex); ramp.SetTextureScale(p, Vector2.one); ramp.SetTextureOffset(p, Vector2.zero); maps.Add(p); }
            foreach (var p in new[] { "_UnlitColor", "_BaseColor", "_Color", "_TintColor" })
                if (ramp.HasProperty(p)) ramp.SetColor(p, Color.white);
            // After the depth pass: only the nearest surface of the highlight passes.
            // HDRP's forward pass tests depth with _ZTestDepthEqualForOpaque (set from _ZTestTransparent for
            // transparent surfaces): all of them, or the see-through copy's "always" stays in force.
            var zt = new List<string>();
            foreach (var p in new[] { "_ZTestTransparent", "_ZTestDepthEqualForOpaque", "_ZTest" })
                if (ramp.HasProperty(p)) { ramp.SetFloat(p, (float)UnityEngine.Rendering.CompareFunction.LessEqual); zt.Add(p); }
            ramp.renderQueue = through.renderQueue + 1;
            Plugin.Verb($"Penetration simulator: highlight colour pass depth test less-or-equal via [{string.Join(", ", zt)}], queue {ramp.renderQueue}.");
            Plugin.Verb($"Penetration simulator: highlight colour ramp on [{string.Join(", ", maps)}].");
            return ramp;
        }

        /// <summary>The highlight as one mesh, its colours blended across the surface.</summary>
        internal static void DrawRamp(Mesh mesh)
        {
            if (!Ensure()) return;
            try
            {
                var cam = Camera.main;
                if (cam != null && cam != camera)
                {
                    camera = cam;
                    try { viz.SetActiveCamera(cam); } catch { }
                    Plugin.Verb($"Penetration simulator: highlight drawn for camera '{cam.name}'.");
                }
                if (!viz.gameObject.activeSelf) viz.gameObject.SetActive(true);
                if (through == null || through.WasCollected)
                {
                    tinted.Clear(); ramp = null; depthOnly = null;
                    through = MakeThrough(viz.meshGizmoRenderer?.defaultMat ?? viz.meshGizmoRenderer?.defaultMaterialSource);
                }
                viz.Clear();
                viz.Apply();
                // Own renderers, not the gizmo pool (its pooled objects keep a material copy of their own, so the
                // depth pass could end up drawn with the colour material): the depth pass first, then the colour.
                var depth = DepthMaterial();
                var colour = RampMaterial();
                if (!EnsureRenderers()) return;
                depthFilter.sharedMesh = mesh;
                colourFilter.sharedMesh = mesh;
                depthRenderer.sharedMaterial = depth;
                colourRenderer.sharedMaterial = colour;
                depthRenderer.enabled = depth != null;
                colourRenderer.enabled = colour != null;
                if (!meshRoot.activeSelf) meshRoot.SetActive(true);
                dirty = true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Penetration simulator: highlight drawing failed ({e.Message}); rebuilding the renderer.");
                try { if (viz != null && viz) UnityEngine.Object.Destroy(viz.gameObject); } catch { }
                viz = null; camera = null;
            }
        }

        private static readonly Dictionary<Color, Material> tinted = new();

        /// <summary>The see-through material in this colour: the gizmo renderer does not pass its colour to a given material.</summary>
        private static Material Tinted(Color c)
        {
            if (through == null) return null;
            if (tinted.TryGetValue(c, out var m) && m != null && !m.WasCollected) return m;
            m = new Material(through) { name = "AmmoOverhaul plate highlight tint", hideFlags = HideFlags.HideAndDontSave };
            foreach (var p in new[] { "_UnlitColor", "_BaseColor", "_Color", "_TintColor" })
                if (m.HasProperty(p)) m.SetColor(p, c);
            tinted[c] = m;
            if (tinted.Count == 1) Plugin.Verb($"Penetration simulator: highlight colours set on [{string.Join(", ", Array.FindAll(new[] { "_UnlitColor", "_BaseColor", "_Color", "_TintColor" }, p => m.HasProperty(p)))}].");
            return m;
        }

        internal static void Blank()
        {
            if (!dirty) return;
            dirty = false;
            try { if (meshRoot != null && meshRoot) meshRoot.SetActive(false); } catch { }
            if (viz == null) return;
            try { if (viz) { viz.Clear(); viz.Apply(); } } catch { }
        }

        private static GameObject meshRoot;
        private static MeshFilter depthFilter, colourFilter;
        private static MeshRenderer depthRenderer, colourRenderer;

        private static bool EnsureRenderers()
        {
            if (meshRoot != null && meshRoot && depthRenderer != null && colourRenderer != null) return true;
            try
            {
                meshRoot = new GameObject("AmmoOverhaul_PlateHighlightMesh") { hideFlags = HideFlags.DontSave };
                int layer = viz != null && viz ? viz.gameObject.layer : 0;
                meshRoot.layer = layer;
                (depthFilter, depthRenderer) = Part("depth", layer, 0);
                (colourFilter, colourRenderer) = Part("colour", layer, 1);
                Plugin.Verb($"Penetration simulator: highlight renderers on layer {layer}.");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Penetration simulator: highlight renderers unavailable ({e.Message}).");
                meshRoot = null;
                return false;
            }
        }

        private static (MeshFilter, MeshRenderer) Part(string name, int layer, int priority)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave, layer = layer };
            go.transform.SetParent(meshRoot.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            mr.allowOcclusionWhenDynamic = false;
            mr.rendererPriority = priority; // HDRP: within the queue, the depth pass first
            return (mf, mr);
        }
    }

    /// <summary>The threat settings panel, drawn in the right-hand editor slot (left empty by the deselect).</summary>
    internal static class Panel
    {
        private static DesignerFramework.UI.EditorGUIDrawer drawer;
        internal static float LastRightDraw = -10f;
        private static FloatProperty calibre, velocity, filler, range, simSpeed;
        private static FloatProperty length, coreDia, coreLen, jet, jetFs, rodDia, rodLen;
        private static StringProperty penetration, muzzle, maxRange, overpressure, plate, los, effective;
        private static StringProperty shellMass, fillerMass, rod, rodLd, rodMass, rodLaunch, rodFlight;
        private static UnityAction<int> onThreat, onWarhead, onRodMaterial;

        /// <summary>The rod settings of the threat's type (APDS or APFSDS).</summary>
        private static RodSettings Rod() => PenSim.T.Index == AmmoKinds.APDS ? PenSim.T.Apds : PenSim.T.Apfsds;

        private static float SimCalibreMm() => Math.Max(1f, PenSim.T.CalibreMm);

        private static void EditRod(Action<RodSettings> edit)
        {
            int kind = PenSim.T.Index;
            if (!AmmoKinds.IsRod(kind)) return;
            var s = Rod();
            edit(s);
            s.Clamp(kind);
        }

        private static string Kg(float kg) => kg >= 1f ? $"{kg:0.##} kg" : kg >= 0.1f ? $"{kg * 1000f:0} g" : $"{kg * 1000f:0.#} g";
        private static UnityAction onOwn;
        private static UITooltip noTip;
        private static Il2CppSystem.Object header;
        private static Il2CppSystem.Action<bool> onExpand;
        private static bool expanded = true;
        private static float pendingRedraw = -1f;

        private static bool PointerHeld()
        {
            try { var m = Mouse.current; return m != null && (m.leftButton.isPressed || m.rightButton.isPressed); } catch { return false; }
        }

        internal static void Redraw()
        {
            // Same rows as drawn: update the values in place. Laying the panel out again closes an open
            // dropdown (the threat list), so that happens only when the rows themselves change.
            if (rightShown && calibre != null && drawnKey != null && LayoutKey() == drawnKey)
            {
                try { SetValues(); return; } catch { }
            }
            pendingRedraw = Time.unscaledTime;
            redrawRight = true;
            try { if (ApheOverlay.LastConfig != null) ApheOverlay.LastConfig.GUIRedrawRequired = true; } catch { }
        }

        private static string drawnKey;

        /// <summary>What decides the panel's rows: when it changes the panel is laid out again.</summary>
        private static string LayoutKey()
        {
            var t = PenSim.T;
            var sb = new System.Text.StringBuilder();
            sb.Append(t.Index).Append('|').Append(t.Warhead).Append('|').Append(t.IsMissile).Append('|').Append(t.Guidance)
              .Append('|').Append(t.HasFiller).Append('|').Append(t.OutOfRange).Append('|').Append(t.IsMissile || AmmoKinds.IsHeat(t.Kind))
              .Append('|').Append(t.OverpressureMm >= 0f).Append('|').Append(PenSim.EffectiveMode()).Append('|').Append(ApheOverlay.Result)
              .Append('|').Append(t.Apds.Material).Append('|').Append(t.Apfsds.Material);
            foreach (var c in PenSim.CarriedRounds) sb.Append('|').Append(c.Label);
            return sb.ToString();
        }

        /// <summary>The read-out rows' text from the current threat and hover.</summary>
        private static void SetValues()
        {
            var t = PenSim.T;
            void Put(StringProperty p, string v) { if (p != null && p.Value != v) p.Value = v; }
            Put(penetration, t.OutOfRange ? "Out of range" : $"{t.PenetrationMm:0} mm");
            Put(maxRange, $"{t.MaxRangeM:0} m");
            Put(muzzle, $"{t.MuzzlePenetrationMm:0} mm");
            Put(overpressure, $"{t.OverpressureMm:0.0} mm");
            Put(shellMass, $"{t.ShellMassKg:0.###} kg");
            Put(fillerMass, t.FillerKg >= 0f ? Kg(t.FillerKg) : "-");
            if (!t.IsMissile && AmmoKinds.IsRod(t.Index))
            {
                var spec = PenSim.RodSpec(t.Index);
                Put(rod, $"{spec.DiameterM * 1000f:0.#} x {spec.LengthM * 1000f:0} mm");
                Put(rodLd, $"{spec.LengthOverDiameter:0.#}");
                Put(rodMass, $"{spec.RodMassKg:0.##} kg");
                Put(rodLaunch, $"{spec.LaunchMassKg:0.##} kg");
                Put(rodFlight, $"{spec.FlightMassKg:0.##} kg");
            }
            var rows = string.IsNullOrEmpty(PenSim.PlateText) ? null : PenSim.PlateText.Split('|');
            Put(plate, rows != null ? rows[0] : "-");
            Put(los, rows != null && rows.Length >= 4 ? rows[1] : "-");
            Put(effective, rows != null && rows.Length >= 4 ? rows[2] : "-");
        }

        private static bool redrawRight;

        /// <summary>Lays the right-hand slot's panel out again from the current values (the game never redraws it).</summary>
        private static void RedrawRight()
        {
            redrawRight = false;
            if (!rightShown || drawer == null || drawer.WasCollected) return;
            try
            {
                var gui = drawer.layout;
                if (gui == null) return;
                gui.Clear();
                Draw(gui, foldout: false);
                gui.Apply();
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: right-hand redraw failed: {e.Message}"); rightShown = false; }
        }

        private static void Ensure()
        {
            if (calibre != null) return;
            calibre = Number("Calibre (mm)", () => PenSim.T.CalibreMm, v => PenSim.T.CalibreMm = v, 10f, 350f, 1f, "0");
            velocity = Number("Velocity (m/s)", () => PenSim.T.MuzzleVelocity, v => PenSim.T.MuzzleVelocity = v, 100f, 2000f, 10f, "0");
            filler = Number("Filler (%)", () => PenSim.T.Filler * 100f, v => PenSim.T.Filler = Math.Clamp(v / 100f, LauncherData.MinFiller, LauncherData.MaxFiller),
                LauncherData.MinFiller * 100f, LauncherData.MaxFiller * 100f, 1f, "0");
            range = Number("Range (m)", () => PenSim.T.RangeM, v => PenSim.T.RangeM = v, 0f, 2000f, 25f, "0");
            // The shell's own settings, as the cannon's ammunition data has them.
            length = Number("Length (%)", () => PenSim.LengthOf(PenSim.T.Index) * 100f,
                v => { int k = PenSim.T.Index; if (k >= 0 && k < PenSim.T.Length.Length) PenSim.T.Length[k] = ShellLength.Clamp((float)Math.Round(v) / 100f); },
                ShellLength.MinRatio * 100f, ShellLength.MaxRatio * 100f, 1f, "0");
            coreDia = Number("Core (cal)", () => PenSim.Core().CoreDiameter,
                v => PenSim.T.CoreDia = Math.Clamp((float)Math.Round(v, 2), ApcrSlot.DiaMin, ApcrSlot.DiaMax), ApcrSlot.DiaMin, ApcrSlot.DiaMax, 0.01f, "0.00");
            coreLen = Number("Core length (cal)", () => PenSim.Core().CoreLength,
                v => PenSim.T.CoreLen = Math.Clamp((float)Math.Round(v / 0.05f) * 0.05f, ApcrSlot.LenMin, ApcrSlot.LenMax), ApcrSlot.LenMin, ApcrSlot.LenMax, 0.05f, "0.00");
            var (jMin, jMax) = HeatSlot.Limits(AmmoKinds.HEAT);
            jet = Number("Jet (cal)", () => PenSim.JetCal(AmmoKinds.HEAT),
                v => PenSim.T.JetCal = Math.Clamp((float)Math.Round(v / 0.05f) * 0.05f, jMin, jMax), jMin, jMax, 0.05f, "0.00");
            var (fMin, fMax) = HeatSlot.Limits(AmmoKinds.HEATFS);
            jetFs = Number("Jet (cal)", () => PenSim.JetCal(AmmoKinds.HEATFS),
                v => PenSim.T.JetCalFs = Math.Clamp((float)Math.Round(v / 0.05f) * 0.05f, fMin, fMax), fMin, fMax, 0.05f, "0.00");
            rodDia = Number("Rod diameter (mm)", () => Rod().DiameterCal * SimCalibreMm(), v => EditRod(s => s.DiameterCal = (float)Math.Round(v, 1) / SimCalibreMm()), 10f, 100f, 0.5f, "0.0");
            rodLen = Number("Rod length (mm)", () => Rod().LengthCal * SimCalibreMm(), v => EditRod(s => s.LengthCal = (float)Math.Round(v) / SimCalibreMm()), 100f, 1000f, 1f, "0");
            onRodMaterial = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => { EditRod(s => s.Material = RodMaterial.FromEntry(PenSim.T.Index, i)); PenSim.Changed(); }));
            shellMass = new StringProperty("Shell mass", "", "");
            fillerMass = new StringProperty("Filler", "", "");
            rod = new StringProperty("Rod", "", "");
            rodLd = new StringProperty("L/D", "", "");
            rodMass = new StringProperty("Rod mass", "", "");
            rodLaunch = new StringProperty("Launch mass", "", "");
            rodFlight = new StringProperty("Flight mass", "", "");
            simSpeed = new FloatProperty("Sim Speed",
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => PenReplay.Speed)),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(PenReplay.SetSpeed)),
                PenReplay.MinSpeed, PenReplay.MaxSpeed, 0.1f, "0.0", null, "");
            penetration = new StringProperty("Penetration", "", "");
            muzzle = new StringProperty("At muzzle", "", "");
            maxRange = new StringProperty("Max range", "", "");
            overpressure = new StringProperty("Overpressure", "", "");
            plate = new StringProperty("Plate", "", "");
            los = new StringProperty("LOS", "", "");
            effective = new StringProperty("Effective", "", "");
            onThreat = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
            {
                PenSim.T.Index = Math.Clamp(i, 0, Threat.Labels.Length - 1);
                if (PenSim.T.Index == Threat.MissileBase && PenSim.T.Warhead == 2) PenSim.T.Warhead = 1; // rockets: no tandem
                PenSim.Changed();
            }));
            onWarhead = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => { PenSim.T.Warhead = Math.Clamp(i, 0, 2); PenSim.Changed(); }));
            onOwn = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => { PenSim.OwnShells(); PenSim.Changed(); }));
            noTip = new UITooltip("", "");
            header = new Il2CppSystem.Object(IL2CPP.ManagedStringToIl2Cpp("Penetration simulator"));
            onExpand = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v => expanded = v));
        }

        private static FloatProperty Number(string name, Func<float> get, Action<float> set, float min, float max, float step, string format)
        {
            var getter = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(get));
            var setter = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => { set(v); PenSim.Changed(); }));
            return new FloatProperty(name, getter, setter, min, max, step, format, null, "");
        }

        /// <param name="foldout">In the overlay settings: a foldout of its own. In the right-hand slot (the panel is the
        /// slot's only content) a plain header: a foldout there was laid over its first row.</param>
        internal static void Draw(DynamicGUILayout gui, bool foldout = true)
        {
            Ensure();
            var t = PenSim.T;
            if (foldout) gui.BeginDropdown(header, expanded, onExpand);
            else { gui.AddSpace(6f); gui.Header("Penetration simulator"); } // clear of the slot's shaded top edge
            try
            {
                if (foldout && !expanded) return;
                gui.Dropdown("Threat", GuiUtil.Options(Threat.Labels), t.Index, onThreat, null);
                if (t.IsMissile)
                {
                    var w = t.Guidance == Guidance.Rocket ? GuiUtil.Options("HE", "HEAT") : GuiUtil.Options(Threat.Warheads);
                    gui.Dropdown("Warhead", w, Math.Min(t.Warhead, t.Guidance == Guidance.Rocket ? 1 : 2), onWarhead, null);
                }
                gui.Float(calibre);
                if (!t.IsMissile) gui.Float(velocity);
                // The shell's own settings, in the order of the cannon's ammunition data.
                bool shell = !t.IsMissile, isRod = shell && AmmoKinds.IsRod(t.Index);
                if (shell && ShellLength.Applies(t.Index)) gui.Float(length);
                if (shell && t.Index == AmmoKinds.APCR) { gui.Float(coreDia); gui.Float(coreLen); }
                if (shell && AmmoKinds.IsHeat(t.Index)) gui.Float(t.Index == AmmoKinds.HEATFS ? jetFs : jet);
                if (t.HasFiller) gui.Float(filler);
                if (isRod)
                {
                    var limits = RodSettings.Limits(t.Index);
                    float cal = SimCalibreMm();
                    rodDia.min = limits.dMin * cal; rodDia.max = limits.dMax * cal;
                    rodLen.min = limits.lMin * cal; rodLen.max = limits.lMax * cal;
                    gui.Float(rodDia);
                    gui.Float(rodLen);
                    gui.Dropdown("Rod material", GuiUtil.Options(RodMaterial.LabelsFor(t.Index)), RodMaterial.Entry(t.Index, Rod().Material), onRodMaterial, null);
                }
                gui.Float(range);
                gui.Float(simSpeed);
                bool chemical = t.IsMissile || AmmoKinds.IsHeat(t.Kind);
                drawnKey = LayoutKey();
                SetValues();
                if (isRod) gui.Readonly(rodMass);
                else if (shell) { gui.Readonly(shellMass); if (t.HasFiller) gui.Readonly(fillerMass); }
                gui.Readonly(penetration);
                if (t.OutOfRange) gui.Readonly(maxRange);
                else if (!chemical) gui.Readonly(muzzle);
                if (t.OverpressureMm >= 0f) gui.Readonly(overpressure);
                // Always shown ("-" off the vehicle), so hovering never changes the panel's rows.
                gui.Readonly(plate);
                gui.Readonly(los);
                gui.Readonly(effective);
                foreach (var c in PenSim.CarriedRounds) gui.Button(c.Label, c.Pick, ref noTip);
                if (ArmourOverlayConfigPatch.onMode != null)
                    gui.TabGroup(ArmourOverlayConfigPatch.onMode, PenSim.EffectiveMode() ? 1 : 0, ArmourOverlayConfigPatch.modeNames);
                // The last test shot's log (the game's window used to show it).
                if (!string.IsNullOrEmpty(ApheOverlay.Result))
                {
                    gui.Header("Shot log");
                    int lines = 1;
                    foreach (var line in ApheOverlay.Result.Split('\n')) lines += 1 + line.Length / 40;
                    new IGUIElementDrawer(gui.Pointer).InfoField(ApheOverlay.Result, Math.Clamp(lines, 2, 24));
                }
            }
            finally { if (foldout) gui.EndDropdown(); }
        }

        [HarmonyPatch(typeof(DesignerFramework.UI.EditorGUIDrawer), nameof(DesignerFramework.UI.EditorGUIDrawer.Draw))]
        internal static class RightSlotPatch
        {
            private static bool logged;

            private static void Postfix(DesignerFramework.UI.EditorGUIDrawer __instance)
            {
                if (!PenSim.Active) return;
                try
                {
                    drawer = __instance;
                    var gui = __instance.layout;
                    if (gui == null) return;
                    if (!__instance.gameObject.activeSelf) { __instance.gameObject.SetActive(true); activated = true; }
                    Draw(gui, foldout: false);
                    gui.Apply(); // the game applied its layout before this postfix: lay out the rows added here
                    LastRightDraw = Time.unscaledTime;
                    if (!rightShown)
                    {
                        rightShown = true;
                        try { if (ApheOverlay.LastConfig != null) ApheOverlay.LastConfig.GUIRedrawRequired = true; } catch { } // drop the fallback copy
                    }
                    if (!logged) { logged = true; Plugin.Verb("Penetration simulator: threat panel drawn in the right-hand slot."); }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Penetration simulator panel failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(Sprocket.VehicleDesigner.VehicleEditor), nameof(Sprocket.VehicleDesigner.VehicleEditor.DrawGizmos))]
        internal static class EditorCapturePatch
        {
            private static void Postfix(Sprocket.VehicleDesigner.VehicleEditor __instance) => PenSim.Editor = __instance;
        }

        /// <summary>The game cleared the right-hand slot (a selection change): draw the panel there again.</summary>
        [HarmonyPatch(typeof(DesignerFramework.UI.EditorGUIDrawer), nameof(DesignerFramework.UI.EditorGUIDrawer.Clear))]
        internal static class RightSlotClearPatch
        {
            private static void Postfix(DesignerFramework.UI.EditorGUIDrawer __instance)
            {
                try { if (drawer != null && __instance.Pointer == drawer.Pointer) { rightShown = false; nextPush = 0f; } } catch { }
            }
        }

        private static bool rightShown, activated, listed;
        private static float nextPush;
        private static Il2CppSystem.Collections.Generic.IReadOnlyList<Sprocket.VehicleDesigner.DesignerEditor> noEditors;

        /// <summary>True while the right-hand slot does not show the panel (the overlay settings show it instead).</summary>
        internal static bool NeedsFallback => !rightShown;

        /// <summary>
        /// Every frame while the simulator is open. With nothing selected the game never draws the right-hand
        /// slot, so the panel is drawn there by asking that slot's drawer to draw no editors (the postfix adds
        /// the panel).
        /// </summary>
        internal static void Keep()
        {
            if (rightShown)
            {
                try { if (drawer == null || drawer.WasCollected || !drawer.gameObject.activeInHierarchy) rightShown = false; }
                catch { rightShown = false; }
                // Not mid-drag: laying the panel out again under a dragged slider hands the drag to another row.
                if (rightShown) { if (redrawRight && !PointerHeld()) RedrawRight(); return; }
            }
            if (Time.unscaledTime < nextPush) return;
            nextPush = Time.unscaledTime + 0.5f;
            var d = FindDrawer();
            if (d == null) return;
            try
            {
                noEditors ??= new Il2CppSystem.Collections.Generic.List<Sprocket.VehicleDesigner.DesignerEditor>()
                    .Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<Sprocket.VehicleDesigner.DesignerEditor>>();
                d.Draw(noEditors);
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: right-hand slot draw failed: {e.Message}"); nextPush = Time.unscaledTime + 5f; }
        }

        /// <summary>Simulator closed: empty the right-hand slot again (and hide it if it was hidden).</summary>
        internal static void Release()
        {
            if (!rightShown && !activated) return;
            rightShown = false;
            try
            {
                if (drawer != null && !drawer.WasCollected)
                {
                    drawer.Clear();
                    if (activated) drawer.gameObject.SetActive(false);
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: right-hand slot release failed: {e.Message}"); }
            activated = false;
        }

        /// <summary>The designer's right-hand editor slot: the scene's editor drawer (the one parts are edited in).</summary>
        private static DesignerFramework.UI.EditorGUIDrawer FindDrawer()
        {
            if (drawer != null && !drawer.WasCollected) return drawer;
            try
            {
                DesignerFramework.UI.EditorGUIDrawer pick = null;
                var all = Resources.FindObjectsOfTypeAll<DesignerFramework.UI.EditorGUIDrawer>();
                var names = new List<string>();
                foreach (var d in all)
                {
                    if (d == null || !d.gameObject.scene.IsValid()) continue; // prefabs
                    names.Add(PathOf(d.transform) + (d.gameObject.activeInHierarchy ? "" : " (hidden)"));
                    pick ??= d;
                }
                if (!listed && names.Count > 0) { listed = true; Plugin.Verb($"Penetration simulator: editor drawers: {string.Join("; ", names)}."); }
                return drawer = pick;
            }
            catch (Exception e) { Plugin.Verb($"Penetration simulator: editor drawer search failed: {e.Message}"); return null; }
        }

        private static string PathOf(Transform t)
        {
            var s = t.name;
            for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s;
            return s;
        }
    }
}
