using System;
using DynamicGUI;
using Il2CppInterop.Runtime;
using Properties;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine.Events;

namespace AmmoOverhaul
{
    /// <summary>
    /// Cannon panel, APDS / APFSDS selected: penetrator diameter and length (shown in mm, stored in calibres) and material,
    /// stored on the cannon's shell slot (every gun and rack of that shell size uses the same round).
    /// </summary>
    internal static class RodUi
    {
        private static FloatProperty diameter, length;
        private static StringProperty rod, ld, rodMass, launch, flight;
        private static UnityAction<int> onMaterial;

        private static ShellSlotBlueprint Slot() => CannonUi.Slot();

        private static string pending;

        private static bool Held()
        {
            try { var m = UnityEngine.InputSystem.Mouse.current; return m != null && m.leftButton.isPressed; } catch { return false; }
        }

        /// <summary>
        /// After a slider change. Laying the panel out again under a dragged slider ends the drag, so while the
        /// mouse is held the read-outs are set in place and the rebuild (panel and racks) waits for the release.
        /// </summary>
        internal static void Redraw(string what, bool racks = true)
        {
            if (Held())
            {
                pending = what;
                pendingRacks |= racks;
                try { CannonUi.Refresh(CannonUi.Current ?? CannonUi.LastDrawn); SetReadouts(); } catch { }
                return;
            }
            pending = null; pendingRacks = false;
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.RequestRedraw(); } catch { }
            if (racks) RebuildRacks(what);
        }

        private static bool pendingRacks;

        /// <summary>Every frame: the rebuild a drag put off.</summary>
        internal static void Tick()
        {
            if (pending == null || Held()) return;
            string what = pending;
            bool racks = pendingRacks;
            pending = null; pendingRacks = false;
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.RequestRedraw(); } catch { }
            if (racks) RebuildRacks(what);
        }

        private static void SetReadouts()
        {
            int kind = CannonUi.Mode;
            var slot = Slot();
            if (slot == null || rod == null || !AmmoKinds.IsRod(kind)) return;
            var spec = RodData.Spec(slot, kind);
            rod.Value = $"{spec.DiameterM * 1000f:0.#} x {spec.LengthM * 1000f:0} mm";
            ld.Value = $"{spec.LengthOverDiameter:0.#}";
            rodMass.Value = $"{spec.RodMassKg:0.##} kg";
            launch.Value = $"{spec.LaunchMassKg:0.##} kg";
            flight.Value = $"{spec.FlightMassKg:0.##} kg";
        }

        private static RodSettings Current() => RodData.For(Slot(), CannonUi.Mode).Copy();

        private static void Change(Action<RodSettings> edit)
        {
            var slot = Slot();
            int kind = CannonUi.Mode;
            if (slot == null || !AmmoKinds.IsRod(kind)) return;
            var s = RodData.For(slot, kind).Copy();
            edit(s);
            s.Clamp(kind);
            RodData.Set(slot, kind, s);
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            Redraw("Rod change");
            Plugin.Verb($"{AmmoKinds.Label(kind)} round of the {slot.Diameter} mm shell: {RodData.Spec(slot, kind)}.");
        }

        /// <summary>Racks of this shell size: the round's size (and so how many fit) may have changed.</summary>
        internal static void RebuildRacks(string what)
        {
            int rebuilt = 0;
            try
            {
                var cannon = (CannonUi.Current ?? CannonUi.LastDrawn)?.Component;
                var root = cannon?.VehicleRoot;
                if (root != null)
                    foreach (var rack in root.GetComponentsInChildren<AmmoRack>(true))
                    {
                        if (rack == null || rack.ShellSizeBlueprintID != cannon.ShellSizeBlueprintID) continue;
                        rack.RequestRebuild();
                        rebuilt++;
                    }
            }
            catch (Exception e) { Plugin.Verb($"{what}: rack rebuild request failed ({e.Message})."); }
            Plugin.Verb($"{what}: {rebuilt} rack(s) of this shell size rebuilt.");
        }

        private static readonly System.Collections.Generic.Dictionary<int, FloatProperty> lengthProps = new();   // one per round type: each has its own range

        private static void SetLength(float v)
        {
            var slot = Slot();
            int kind = CannonUi.Mode;
            if (slot == null || !ShellLength.Applies(kind)) return;
            float ratio = ShellLength.Clamp((float)Math.Round(v) / 100f, kind);
            if (Math.Abs(ratio - ShellLength.Factor(slot, kind)) < 1e-4f && Math.Abs(ratio - RodData.Length(slot, kind)) < 1e-4f) return;
            RodData.SetLength(slot, kind, ratio);
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            Redraw("Projectile length change");
            Plugin.Verb($"{AmmoKinds.Label(kind)} of the {slot.Diameter} mm shell: projectile {ratio * 100f:0}% ({ShellLength.Cal(slot, kind):0.00} cal), mass x{ShellLength.Factor(slot, kind):0.###}, velocity x{ShellLength.VelocityFactor(slot, kind):0.###}.");
        }

        /// <summary>Projectile length slider and the round's mass, under Projectile mass (not for APDS / APFSDS: their rod sliders).</summary>
        internal static void DrawLength(DynamicGUILayout gui)
        {
            int kind = CannonUi.Mode;
            var slot = Slot();
            if (slot == null || !ShellLength.Applies(kind)) return;
            if (!lengthProps.TryGetValue(kind, out var lengthProp)) lengthProps[kind] = lengthProp = new FloatProperty("Length (%)",
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => ShellLength.Factor(Slot(), CannonUi.Mode) * 100f)),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(SetLength)),
                ShellLength.MinRatio * 100f, ShellLength.MaxOf(kind) * 100f, 1f, "0", null, "");
            gui.Float(lengthProp);
            if (kind == AmmoKinds.APCR)
            {
                coreDiaProp ??= Prop("Core (cal)", () => ApcrSlot.Of(Slot()).CoreDiameter, v => SetCore(v, -1f), ApcrSlot.DiaMin, ApcrSlot.DiaMax, 0.01f, "0.00");
                coreLenProp ??= Prop("Core length (cal)", () => ApcrSlot.Of(Slot()).CoreLength, v => SetCore(-1f, v), ApcrSlot.LenMin, ApcrSlot.LenMax, 0.05f, "0.00");
                gui.Float(coreDiaProp);
                gui.Float(coreLenProp);
            }
            bool launcher = false;
            try { var c = (CannonUi.Current ?? CannonUi.LastDrawn)?.Component; launcher = c != null && Launchers.Is(c); } catch { }
            if (AmmoKinds.IsHeat(kind) && !launcher)
            {
                var (min, max) = HeatSlot.Limits(kind);
                ref FloatProperty p = ref kind == AmmoKinds.HEATFS ? ref jetFsProp : ref jetProp;
                p ??= Prop("Jet (cal)", () => HeatSlot.Cal(Slot(), CannonUi.Mode), SetJet, min, max, 0.05f, "0.00");
                gui.Float(p);
            }
        }

        private static FloatProperty coreDiaProp, coreLenProp, jetProp, jetFsProp;

        private static FloatProperty Prop(string label, Func<float> get, Action<float> set, float min, float max, float step, string format) =>
            new FloatProperty(label, DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(get),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(set), min, max, step, format, null, "");

        private static void Changed(ShellSlotBlueprint slot, string what)
        {
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            Redraw(what);
        }

        private static void SetCore(float dia, float len)
        {
            var slot = Slot();
            if (slot == null || CannonUi.Mode != AmmoKinds.APCR) return;
            var p = ApcrSlot.Of(slot);
            float d = dia > 0f ? Math.Clamp((float)Math.Round(dia, 2), ApcrSlot.DiaMin, ApcrSlot.DiaMax) : p.CoreDiameter;
            float l = len > 0f ? Math.Clamp((float)Math.Round(len / 0.05f) * 0.05f, ApcrSlot.LenMin, ApcrSlot.LenMax) : p.CoreLength;
            if (Math.Abs(d - p.CoreDiameter) < 1e-4f && Math.Abs(l - p.CoreLength) < 1e-4f) return;
            RodData.SetApcrCore(slot, d, l);
            Changed(slot, "APCR core change");
            var n = ApcrSlot.Of(slot);
            Plugin.Verb($"APCR of the {slot.Diameter} mm shell: core {d:0.00} x {l:0.00} calibres ({n.CoreShare * 100f:0}% of the round), round mass x{n.MassMultiplier:0.###} of AP.");
        }

        private static void SetJet(float v)
        {
            var slot = Slot();
            int kind = CannonUi.Mode;
            if (slot == null || !AmmoKinds.IsHeat(kind)) return;
            float before = HeatSlot.Cal(slot, kind);
            HeatSlot.Set(slot, kind, (float)Math.Round(v / 0.05f) * 0.05f);
            if (Math.Abs(HeatSlot.Cal(slot, kind) - before) < 1e-4f) return;
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            Redraw("Jet change");
            Plugin.Verb($"{AmmoKinds.Label(kind)} of the {slot.Diameter} mm shell: jet {HeatSlot.Cal(slot, kind):0.00} calibres.");
        }

        private static BoolProperty bagProp;
        private static BoolProperty twoPieceProp;

        private static void SetTwoPiece(bool on)
        {
            var slot = Slot();
            if (slot == null || RodData.TwoPiece(slot) == on) return;
            RodData.SetTwoPiece(slot, on);
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            Redraw("Two-piece change");
        }

        private static void SetBag(bool on)
        {
            var slot = Slot();
            if (slot == null || RodData.Bag(slot) == on) return;
            if (on && !Gatecrasher.Shared.TechDates.Available("case.combustible")) return; // not yet invented in the design's era
            RodData.SetBag(slot, on);
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            RebuildRacks("Combustible case change");
        }
        private static StringProperty caseBody, caseVelocity;

        private static FloatProperty chargeProp;
        private static int chargePropMax = -1;

        private static void SetCharge(float percent)
        {
            var slot = Slot();
            if (slot == null) return;
            float max = NeckedCase.MaxCharge(slot);
            float ratio = (float)Math.Round(percent) / 100f;
            // The top of the slider is the necked case filled right up, whatever fraction of a percent that is.
            ratio = percent >= max * 100f - 0.5f ? max : Math.Clamp(ratio, NeckedCase.MinCharge, max);
            if (Math.Abs(ratio - NeckedCase.Charge(slot)) < 1e-4f) return;
            bool was = NeckedCase.IsNecked(slot);
            RodData.SetPropellant(slot, ratio);
            try { slot.MarkModified(); } catch { }
            try { (CannonUi.Current ?? CannonUi.LastDrawn)?.Component?.Blueprint?.MarkModified(); } catch { }
            try
            {
                if (caseBody != null) caseBody.Value = $"{NeckedCase.RackWidthMm(slot)} mm";
                if (caseVelocity != null) caseVelocity.Value = $"x{CannonUi.NeckedVelocity():0.000}";
            }
            catch { }
            Redraw("Propellant change");
            if (was != NeckedCase.IsNecked(slot) || Plugin.Verbose.Value)
                Plugin.Verb($"{slot.Diameter} x {slot.PropellantLength} mm shell: propellant {ratio * 100f:0}% ({(NeckedCase.IsNecked(slot) ? $"necked case, {NeckedCase.RackWidthMm(slot)} mm body" : "straight case")}), velocity x{CannonUi.NeckedVelocity():0.###}.");
        }

        /// <summary>Propellant slider (80% to what a necked case holds; over 100% the case is necked) and its figures, for every round type.</summary>
        private static void DrawCase(DynamicGUILayout gui, ShellSlotBlueprint slot)
        {
            float max = NeckedCase.MaxCharge(slot) * 100f;
            int key = (int)Math.Round(max * 10f);
            if (chargeProp == null || chargePropMax != key)
            {
                chargePropMax = key;
                chargeProp = new FloatProperty("Propellant (%)",
                    DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(() => NeckedCase.Charge(Slot()) * 100f)),
                    DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(SetCharge)),
                    NeckedCase.MinCharge * 100f, max, 1f, "0", null, "");
            }
            caseBody ??= new StringProperty("Case body", "", "");
            caseVelocity ??= new StringProperty("Velocity", "", "");
            bagProp ??= new BoolProperty("Combustible case",
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<bool>>(new Func<bool>(() => RodData.Bag(Slot()))),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(SetBag)), "");
            bool necked = NeckedCase.IsNecked(slot);
            gui.Float(chargeProp);
            if (Math.Abs(NeckedCase.Charge(slot) - 1f) > 1e-4f)
            {
                caseVelocity.Value = $"x{CannonUi.NeckedVelocity():0.000}";
                gui.Readonly(caseVelocity);
            }
            // Bag charge, straight or necked case. No bag charges on an autocannon: its rounds are fixed, cased ammunition.
            bool auto = false;
            try { auto = Autocannons.Is((CannonUi.Current ?? CannonUi.LastDrawn)?.Component); } catch { }
            twoPieceProp ??= new BoolProperty("Two-piece",
                DelegateSupport.ConvertDelegate<Il2CppSystem.Func<bool>>(new Func<bool>(() => RodData.TwoPiece(Slot()))),
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(SetTwoPiece)), "");
            if (auto) { if (RodData.Bag(slot)) SetBag(false); if (RodData.TwoPiece(slot)) SetTwoPiece(false); }
            else
            {
                gui.Bool(twoPieceProp);
                if (RodData.Bag(slot) || Gatecrasher.Shared.TechDates.Available("case.combustible")) gui.Bool(bagProp);
            }
            if (!necked) return;
            caseBody.Value = $"{NeckedCase.RackWidthMm(slot)} mm";
            gui.Readonly(caseBody);
        }
        private static FloatProperty Number(string name, Func<float> get, Action<float> set, float min, float max, float step, string format)
        {
            var getter = DelegateSupport.ConvertDelegate<Il2CppSystem.Func<float>>(new Func<float>(get));
            var setter = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(set));
            return new FloatProperty(name, getter, setter, min, max, step, format, null, "");
        }

        /// <summary>The shell's calibre, mm.</summary>
        private static float CalibreMm()
        {
            try { return Math.Max(1f, Slot()?.Diameter ?? 100f); } catch { return 100f; }
        }

        private static void Ensure()
        {
            if (diameter != null) return;
            // Shown and set in mm; stored in calibres, so a rod keeps its proportions when the gun's calibre changes.
            diameter = Number("Rod diameter (mm)", () => Current().DiameterCal * CalibreMm(),
                v => Change(s => s.DiameterCal = (float)Math.Round(v, 1) / CalibreMm()), 10f, 100f, 0.5f, "0.0");
            length = Number("Rod length (mm)", () => Current().LengthCal * CalibreMm(),
                v => Change(s => s.LengthCal = (float)Math.Round(v) / CalibreMm()), 100f, 1000f, 1f, "0");
            rod = new StringProperty("Rod", "", "");
            ld = new StringProperty("L/D", "", "");
            rodMass = new StringProperty("Rod mass", "", "");
            launch = new StringProperty("Launch mass", "", "");
            flight = new StringProperty("Flight mass", "", "");
            onMaterial = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i => Change(s => s.Material = RodMaterial.FromEntry(CannonUi.Mode, i, true, s.Material))));
        }

        internal static void Draw(DynamicGUILayout gui)
        {
            int kind = CannonUi.Mode;
            var slot = Slot();
            if (slot == null) return;
            DrawCase(gui, slot);
            if (!AmmoKinds.IsRod(kind)) return;
            Ensure();
            var limits = RodSettings.Limits(kind);
            float cal = CalibreMm();
            diameter.min = limits.dMin * cal; diameter.max = limits.dMax * cal;
            length.min = limits.lMin * cal; length.max = limits.lMax * cal;
            gui.Float(diameter);
            gui.Float(length);
            var s = RodData.For(slot, kind);
            gui.Dropdown("Rod material", GuiUtil.Options(RodMaterial.LabelsFor(kind, true, s.Material)), RodMaterial.Entry(kind, s.Material, true), onMaterial, null);
            SetReadouts();
            gui.Readonly(rodMass);
        }
    }
}
