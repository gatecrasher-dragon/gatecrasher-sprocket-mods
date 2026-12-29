using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.Engines;
using Sprocket.Engines.Editor;
using Sprocket.Powertrains.Engines;
using Sprocket.Powertrains.FuelSystems;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Access.Editors;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Engines.Editor;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    internal enum TurbineArrangement { Transaxial = 0, Coaxial = 1 }

    internal sealed class TurbineSettings
    {
        public TurbineArrangement Arrangement = TurbineArrangement.Coaxial;   // the only one left; kept in the save text for old designs
        public float PowerKw = 1500f * Turbine.KwPerHp;
        public TurbineSettings Copy() => (TurbineSettings)MemberwiseClone();
        public override string ToString() =>
            $"type=turbine;arr={(int)Arrangement};kw={PowerKw.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        public static TurbineSettings Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || !text.Contains("type=turbine")) return null;
            var s = new TurbineSettings();
            foreach (var part in text.Split(';'))
            {
                var kv = part.Split('=');
                if (kv.Length != 2) continue;
                if (kv[0] == "arr") continue;   // one design now: a saved transaxial turbine loads as the single model
                if (kv[0] == "kw" && float.TryParse(kv[1], System.Globalization.NumberStyles.Float,
                             System.Globalization.CultureInfo.InvariantCulture, out float kw)) s.PowerKw = kw;
            }
            s.PowerKw = Math.Clamp(s.PowerKw, Turbine.MinKw, Turbine.MaxKw);
            return s;
        }
    }

    /// <summary>
    /// Gas turbine engine type (design §engines, research-turbine.md). A turbine is a vanilla Inline engine
    /// underneath (6 cylinders, displacement set from the power so the design still loads as a sensible piston
    /// engine without the mod), plus a mod key on the EngineBlueprint. Arrangement (transaxial / coaxial) changes
    /// only the model and the sound. Power sets torque, mass and size.
    /// </summary>
    internal static class Turbine
    {
        internal const string SaveKey = "moduleOverhaul.engine";
        internal const float KwPerHp = 0.7457f, MinHp = 150f, MaxHp = 2500f, MinKw = MinHp * KwPerHp, MaxKw = MaxHp * KwPerHp;
        internal const byte HiddenCylinders = 6;
        internal const int InlineLayout = 2;
        // Torque at x = speed / max speed: 1 - 0.9x up to max speed, then down to 0 at 1.2.
        // Peak power at x = 0.556: 0.2778 * stall torque * max speed.
        internal const float PeakPowerFactor = 0.27778f;

        internal static ConfigEntry<float> MaxRpm, MassCoefficient, MassExponent, SpoolTime, SpooledDownTorque, FuelFactor, IdleFuelShare;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Turbine";
            MaxRpm = cfg.Bind(s, "Output shaft maximum speed (rpm)", 4000f, "Turbine output speed where torque falls to its minimum.");
            MassCoefficient = cfg.Bind(s, "Mass coefficient", 5.2f, "Turbine mass (kg) = coefficient x hp ^ exponent (fit to ground-vehicle turbines, no recuperator).");
            MassExponent = cfg.Bind(s, "Mass exponent", 0.74f, "");
            SpoolTime = cfg.Bind(s, "Spool time", 1.5f, "Seconds for the gas generator to follow the throttle.");
            SpooledDownTorque = cfg.Bind(s, "Spooled-down torque share", 0.4f, "Share of torque available before the gas generator has spooled up.");
            FuelFactor = cfg.Bind(s, "Fuel use factor", 1.5f, "Full-power fuel use relative to a piston engine of the same power.");
            IdleFuelShare = cfg.Bind(s, "Idle fuel share", 0.3f, "Fuel burned at idle, as a share of full-power fuel use.");
        }

        // ---- per-blueprint settings -------------------------------------------------------------------

        private sealed class Entry { public EngineBlueprint Keep; public TurbineSettings Settings; }
        private static readonly Dictionary<IntPtr, Entry> byBlueprint = new();

        internal static TurbineSettings Get(EngineBlueprint bp) =>
            bp != null && byBlueprint.TryGetValue(bp.Pointer, out var e) ? e.Settings : null;

        internal static TurbineSettings Get(IntPtr bp) =>
            bp != IntPtr.Zero && byBlueprint.TryGetValue(bp, out var e) ? e.Settings : null;

        internal static void Set(EngineBlueprint bp, TurbineSettings s)
        {
            if (bp == null) return;
            if (s == null) byBlueprint.Remove(bp.Pointer);
            else byBlueprint[bp.Pointer] = new Entry { Keep = bp, Settings = s };
        }

        internal static float MaxSpeed => MaxRpm.Value * 0.10471976f;
        internal static float StallTorque(TurbineSettings s) => s.PowerKw * 1000f / (PeakPowerFactor * MaxSpeed);
        internal static float Hp(TurbineSettings s) => s.PowerKw / KwPerHp;
        internal static float Mass(TurbineSettings s) => MassCoefficient.Value * MathF.Pow(Hp(s), MassExponent.Value);

        /// <summary>Displacement per cylinder of the hidden 6-cylinder inline engine, close to the turbine's power.</summary>
        internal static float HiddenVolume(float kw) => Math.Clamp(MathF.Pow(kw / 136f, 1f / 0.7f), 0.5f, 3f);

        /// <summary>Turbine torque fraction at x = speed / max speed.</summary>
        internal static float Curve(float x)
        {
            if (x <= 0f) return 1f;
            if (x <= 1f) return 1f - 0.9f * x;
            return Math.Max(0f, 0.1f * (1.2f - x) / 0.2f);
        }

        /// <summary>Makes the blueprint a turbine (or updates it) and rebuilds the component.</summary>
        internal static void Apply(EngineBlueprint bp, TurbineSettings s)
        {
            if (bp == null) return;
            bool wasTurbine = Get(bp) != null;
            Set(bp, s);
            bp.EngineLayout = (EngineLayout)InlineLayout;
            bp.CylinderCount = HiddenCylinders;
            bp.CylinderVolume = HiddenVolume(s.PowerKw);
            if (!wasTurbine)
            {
                bp.Downshift = (ushort)(Math.Round(MaxRpm.Value * 0.35f / 50f) * 50);
                bp.Upshift = (ushort)(Math.Round(MaxRpm.Value * 0.8f / 50f) * 50);
            }
            bp.MarkModified();
        }

        // ---- saving -------------------------------------------------------------------------------------

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintSerializer info)
            {
                try
                {
                    var s = Get(__instance);
                    if (s != null && info != null) info.AddValue(SaveKey, s.ToString());
                }
                catch (Exception e) { Plugin.Logger.LogError($"Saving engine type failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(EngineBlueprint __instance, IBlueprintDeserializer info)
            {
                try { Set(__instance, TurbineSettings.Parse(Drivetrain.ReadOptionalString(info, SaveKey))); }
                catch (Exception e) { Plugin.Logger.LogError($"Loading engine type failed: {e.Message}"); }
            }
        }

        // ---- stats (getters) ------------------------------------------------------------------------------

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.MaxTorque), MethodType.Getter)]
        internal static class TorquePatch
        {
            private static void Postfix(EngineBlueprint __instance, ref float __result)
            { var s = Get(__instance.Pointer); if (s != null) __result = StallTorque(s); }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.MaxRPM), MethodType.Getter)]
        internal static class RpmPatch
        {
            private static void Postfix(EngineBlueprint __instance, ref int __result)
            { if (Get(__instance.Pointer) != null) __result = (int)MaxRpm.Value; }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.IdleRPM), MethodType.Getter)]
        internal static class IdlePatch
        {
            private static void Postfix(EngineBlueprint __instance, ref int __result)
            { if (Get(__instance.Pointer) != null) __result = (int)(MaxRpm.Value * 0.2f); }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Mass), MethodType.Getter)]
        internal static class MassPatch
        {
            private static void Postfix(EngineBlueprint __instance, ref float __result)
            { var s = Get(__instance.Pointer); if (s != null) __result = Mass(s); }
        }

        [HarmonyPatch(typeof(EngineBlueprint), nameof(EngineBlueprint.Volume), MethodType.Getter)]
        internal static class VolumePatch
        {
            private static void Postfix(EngineBlueprint __instance, ref float __result)
            { var s = Get(__instance.Pointer); if (s != null) __result = Mass(s) / 1000f; }
        }

        // ---- editor: the Turbine entry in the layout dropdown --------------------------------------------

        // CombustionEngineComponentEditor: AvailableLayoutOptions 0x50 (array of 0x18-byte structs, Layout +0x10),
        // availableLayoutOptionNames 0x58, blueprint 0x60.
        private const int EdOptions = 0x50, EdNames = 0x58;
        private static CombustionEngineComponentEditor current;

        private static int OptionCount(CombustionEngineComponentEditor ed)
        {
            IntPtr arr = Raw.P(ed.Pointer, EdOptions);
            return arr == IntPtr.Zero ? 0 : Raw.I(arr, 0x18);
        }

        private const int VLayout = 1;
        internal const string FlatName = "Flat", TurbineName = "Turbine";

        private static bool HasLayout(CombustionEngineComponentEditor ed, int layout)
        {
            IntPtr arr = Raw.P(ed.Pointer, EdOptions);
            int n = OptionCount(ed);
            for (int i = 0; i < n; i++) if (Raw.I(arr, 0x20 + i * 0x18 + 0x10) == layout) return true;
            return false;
        }

        /// <summary>Our entries follow the game's own in the layout dropdown: Flat (when the V is offered), then Turbine.</summary>
        private static int FlatIndex(CombustionEngineComponentEditor ed)
        {
            var names = ed.availableLayoutOptionNames;
            int count = OptionCount(ed);
            return names != null && names.Count > count && names[count] == FlatName ? count : -1;
        }

        private static int TurbineIndex(CombustionEngineComponentEditor ed)
        {
            var names = ed.availableLayoutOptionNames;
            int count = OptionCount(ed);
            if (names == null) return -1;
            for (int i = count; i < names.Count; i++) if (names[i] == TurbineName) return i;
            return -1;
        }

        private static bool IsFlat(EngineBlueprint bp) => bp != null && (int)bp.EngineLayout == VLayout && EngineOptions.Get(bp.Pointer)?.Flat == true;

        private static void SetFlat(EngineBlueprint bp, bool flat)
        {
            var o = EngineOptions.Get(bp.Pointer)?.Copy() ?? new PistonOptions();
            o.Flat = flat;
            EngineOptions.Set(bp, o);
        }

        private static bool HasInline(CombustionEngineComponentEditor ed)
        {
            IntPtr arr = Raw.P(ed.Pointer, EdOptions);
            int n = OptionCount(ed);
            for (int i = 0; i < n; i++) if (Raw.I(arr, 0x20 + i * 0x18 + 0x10) == InlineLayout) return true;
            return false;
        }

        // Done on the editor's first OnGUI: the game builds the editor in native code, which a constructor patch never
        // sees (Il2CppInterop cannot detour that constructor and falls back to the managed wrapper).
        private static void Register(CombustionEngineComponentEditor ed)
        {
            try
            {
                // Offered once the era has turbines; a design that already has one keeps showing it.
                var names = ed.availableLayoutOptionNames;
                bool offer = Get(ed.blueprint) != null || global::Gatecrasher.Shared.TechDates.Available("engine.turbine");
                int count = OptionCount(ed);
                if (names != null && names.Count >= count)
                {
                    bool flat = HasLayout(ed, VLayout) || IsFlat(ed.blueprint), turbine = offer && HasInline(ed);
                    int want = count + (flat ? 1 : 0) + (turbine ? 1 : 0);
                    bool ok = names.Count == want && (!flat || names[count] == FlatName) && (!turbine || names[want - 1] == TurbineName);
                    if (!ok)
                    {
                        while (names.Count > count) names.RemoveAt(names.Count - 1);
                        if (flat) names.Add(FlatName);
                        if (turbine) names.Add(TurbineName);
                    }
                }
                var drawer = ed.propertyDrawer;
                if (drawer != null && !(editorOfDrawer.TryGetValue(drawer.Pointer, out var known) && known != null && known.Pointer == ed.Pointer))
                {
                    if (editorOfDrawer.Count > 256) editorOfDrawer.Clear();
                    editorOfDrawer[drawer.Pointer] = ed;
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Turbine layout entry failed: {e.Message}"); }
        }

        /// <summary>Recomputes the designer's power preview and power category after a mod edit to the engine.</summary>
        internal static void RefreshPreview(EnginePropertyDrawer drawer, EngineBlueprint bp)
        {
            try { drawer?.properties?.UpdatePowerDisplay(bp); } catch (Exception e) { Plugin.Verb($"Power preview refresh failed: {e.Message}"); }
            try { EditorOf(drawer)?.UpdateContextMass(); } catch (Exception e) { Plugin.Verb($"Power category refresh failed: {e.Message}"); }
        }

        [HarmonyPatch(typeof(CombustionEngineComponentEditor), nameof(CombustionEngineComponentEditor.OnGUI))]
        internal static class EditorGuiPatch
        {
            private static void Prefix(CombustionEngineComponentEditor __instance) { current = __instance; Register(__instance); }
            private static Exception Finalizer(Exception __exception) { current = null; return __exception; }
        }

        [HarmonyPatch(typeof(DynamicGUI.DynamicGUILayout), nameof(DynamicGUI.DynamicGUILayout.Dropdown))]
        internal static class DropdownIndexPatch
        {
            private static void Prefix(Il2CppGeneric.IReadOnlyList<string> options, ref int selected)
            {
                var ed = current;
                if (ed == null || options == null) return;
                if (options.Pointer != Raw.P(ed.Pointer, EdNames)) return;
                if (Get(ed.blueprint) != null) { int t = TurbineIndex(ed); if (t >= 0) selected = t; }
                else if (IsFlat(ed.blueprint)) { int f = FlatIndex(ed); if (f >= 0) selected = f; }
            }
        }

        [HarmonyPatch(typeof(CombustionEngineComponentEditor), nameof(CombustionEngineComponentEditor.SetEngineLayoutRevertable))]
        internal static class SetLayoutPatch
        {
            private static bool Prefix(CombustionEngineComponentEditor __instance, int layout)
            {
                try
                {
                    var bp = __instance.blueprint;
                    if (bp == null) return true;
                    int count = OptionCount(__instance);
                    int flatAt = FlatIndex(__instance);
                    if (flatAt >= 0 && layout == flatAt)
                    {
                        if (Get(bp) == null && IsFlat(bp)) return false;
                        Undoable(__instance, "Engine type", bp, () =>
                        {
                            if (Get(bp) != null) { Set(bp, null); bp.CylinderCount = HiddenCylinders; }
                            else if ((int)bp.EngineLayout != VLayout)
                            {
                                // Two cylinders a section, as the V: an even count, at least two.
                                int c = bp.CylinderCount;
                                if ((c & 1) != 0) c++;
                                bp.CylinderCount = (byte)Math.Clamp(c, 2, 12);
                            }
                            bp.EngineLayout = (EngineLayout)VLayout;
                            SetFlat(bp, true);
                            bp.MarkModified();
                        });
                        RefreshPreview(__instance.propertyDrawer, bp);
                        Plugin.Verb("Engine type: flat.");
                        return false;
                    }
                    if (Get(bp) == null && IsFlat(bp) && layout >= 0 && layout < count)
                    {
                        // Off the flat, as one undoable edit that also restores it on undo.
                        int target = Raw.I(Raw.P(__instance.Pointer, EdOptions), 0x20 + layout * 0x18 + 0x10);
                        Undoable(__instance, "Engine type", bp, () =>
                        {
                            SetFlat(bp, false);
                            if (target != VLayout) { bp.EngineLayout = (EngineLayout)target; bp.CylinderCount = HiddenCylinders; }
                            bp.MarkModified();
                        });
                        RefreshPreview(__instance.propertyDrawer, bp);
                        Plugin.Verb($"Engine type: piston, layout {target}.");
                        return false;
                    }
                    if (layout >= count && layout == TurbineIndex(__instance))
                    {
                        if (Get(bp) != null) return false;
                        if (!global::Gatecrasher.Shared.TechDates.Available("engine.turbine")) return false;
                        Undoable(__instance, "Engine type", bp, () => Apply(bp, new TurbineSettings()));
                        RefreshPreview(__instance.propertyDrawer, bp);
                        Plugin.Verb("Engine type: turbine.");
                        return false;
                    }
                    if (Get(bp) != null && layout >= 0 && layout < count)
                    {
                        // Back to a piston engine, as one undoable edit (the vanilla layout operation would not
                        // restore the turbine on undo). 6 cylinders is valid for every layout.
                        int target = Raw.I(Raw.P(__instance.Pointer, EdOptions), 0x20 + layout * 0x18 + 0x10);
                        Undoable(__instance, "Engine type", bp, () =>
                        {
                            Set(bp, null);
                            SetFlat(bp, false);
                            bp.EngineLayout = (EngineLayout)target;
                            bp.CylinderCount = HiddenCylinders;
                            bp.MarkModified();
                        });
                        RefreshPreview(__instance.propertyDrawer, bp);
                        Plugin.Verb($"Engine type: piston, layout {target}.");
                        return false;
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine layout change failed: {e.Message}"); }
                return true;
            }
        }

        /// <summary>Editor of each engine property drawer, for undoable edits.</summary>
        internal static readonly Dictionary<IntPtr, CombustionEngineComponentEditor> editorOfDrawer = new();

        internal static CombustionEngineComponentEditor EditorOf(EnginePropertyDrawer drawer) =>
            drawer != null && editorOfDrawer.TryGetValue(drawer.Pointer, out var ed) && ed != null && !ed.WasCollected ? ed : null;

        /// <summary>Runs a change inside the designer's blueprint edit frame, so it is one undo step.</summary>
        internal static void Undoable(CombustionEngineComponentEditor ed, string name, Blueprint bp, Action change)
        {
            Il2CppSystem.IDisposable frame = null;
            try
            {
                if (ed != null)
                    frame = ed.NewBlueprintEditFrame(name, bp, null, ed.GetNewOperationGroupID(),
                        Sprocket.VehicleDesigner.Access.VehicleOpExecutionMode.Synchronous);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Undo frame failed: {e.Message}"); }
            try { change(); }
            finally { try { frame?.Dispose(); } catch (Exception e) { Plugin.Logger.LogError($"Undo frame close failed: {e.Message}"); } }
        }

        // ---- editor: the advanced page for a turbine ------------------------------------------------------

        private static Il2CppGeneric.IReadOnlyList<string> arrangementOptions;
        private static readonly Dictionary<IntPtr, (EnginePropertyDrawer keep, UnityAction<int> arr, Il2CppSystem.Action<float> power)> actions = new();

        [HarmonyPatch(typeof(EnginePropertyDrawer), nameof(EnginePropertyDrawer.OnGUI))]
        internal static class AdvancedPagePatch
        {
            private static bool Prefix(EnginePropertyDrawer __instance, IGUILayout layout)
            {
                try
                {
                    var props = __instance.properties;
                    var bp = props?.Target;
                    var s = Get(bp);
                    if (s == null || layout == null) return true;
                    if (arrangementOptions == null)
                    {
                        var list = new Il2CppGeneric.List<string>();
                        list.Add("Transaxial");
                        list.Add("Coaxial");
                        arrangementOptions = new Il2CppGeneric.IReadOnlyList<string>(list.Pointer);
                    }
                    if (!actions.TryGetValue(__instance.Pointer, out var a))
                    {
                        var owner = __instance;
                        a.keep = owner;
                        a.arr = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(i =>
                        {
                            var target = owner.properties?.Target;
                            var cur = Get(target);
                            if (cur == null || i < 0 || i > 1 || (int)cur.Arrangement == i) return;
                            var n = cur.Copy();
                            n.Arrangement = (TurbineArrangement)i;
                            Undoable(EditorOf(owner), "Turbine arrangement", target, () => Apply(target, n));
                            RefreshPreview(owner, target);
                        }));
                        a.power = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v =>
                        {
                            var target = owner.properties?.Target;
                            var cur = Get(target);
                            if (cur == null) return;
                            float kw = MathF.Round(Math.Clamp(v, MinHp, MaxHp) / 10f) * 10f * KwPerHp;
                            if (Math.Abs(kw - cur.PowerKw) < 0.5f) return;
                            var n = cur.Copy();
                            n.PowerKw = kw;
                            Undoable(EditorOf(owner), "Turbine power", target, () => Apply(target, n));
                            RefreshPreview(owner, target);
                        }));
                        actions[__instance.Pointer] = a;
                    }

                    var drawer = new IGUIElementDrawer(layout.Pointer);
                    __instance.DisplayPhysical(layout);
                    drawer.Slider("Power (hp)", MathF.Round(s.PowerKw / KwPerHp), MinHp, MaxHp, a.power);
                    drawer.Readonly(props.torque);
                    drawer.Readonly(props.maxSafeRPM);
                    drawer.Readonly(props.idleRPM);
                    drawer.Float(props.upshift);
                    drawer.Float(props.downshift);
                    try { __instance.powertrainInfoProperties?.OnGUI(layout); } catch { }
                    return false;
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine editor failed: {e.Message}"); return true; }
            }
        }

        // ---- battle: powerband, no stall, fuel per second, spool ------------------------------------------

        // EngineBehaviour: fuelSystem 0x10, state 0x1C, s.speed 0x28, s.fuelInjectionFraction 0x3C,
        // maxFuelUsePerRotation 0x50, job: maxTorque 0x60, healthFraction 0x68, maxSpeed 0x6C, throttle 0x70,
        // internal-state NativeArray ptr 0x88 (speed +0), torque table ptr 0x98 / length 0xA0 (float2).
        private const int EbFuel = 0x10, EbState = 0x1C, EbSpeed = 0x28, EbInjection = 0x3C, EbFuelPerRev = 0x50,
            EbTorque = 0x60, EbHealth = 0x68, EbMaxSpeed = 0x6C, EbThrottle = 0x70, EbStateArray = 0x88,
            EbTable = 0x98, EbTableLen = 0xA0;
        private const float StallSpeed = 5.4f;
        // Vanilla piston fuel use is about 1.7e-4 units per second per kW at full power.
        private const float PistonFuelPerKwSecond = 1.7e-4f;

        internal sealed class Live
        {
            public EngineBehaviour Keep;
            public TurbineSettings Settings;
            public float Spool;           // gas generator level 0..1
            public float BaseHealth = 1f, LastHealth = -1f;
            public IFuelProvider Fuel;
            public IntPtr FuelPtr;
        }

        internal static readonly Dictionary<IntPtr, Live> live = new();
        internal static readonly HashSet<IntPtr> seenBehaviours = new();

        [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.SetBlueprint))]
        internal static class SetBlueprintPatch
        {
            private static unsafe void Postfix(EngineBehaviour __instance, IEngineBlueprint blueprint)
            {
                try
                {
                    IntPtr beh = __instance.Pointer;
                    seenBehaviours.Add(beh);
                    var s = blueprint == null ? null : Get(blueprint.Pointer);
                    if (s == null) { live.Remove(beh); return; }
                    live[beh] = new Live { Keep = __instance, Settings = s.Copy(), Spool = 0.2f };

                    float maxSpeed = Raw.F(beh, EbMaxSpeed), maxTorque = Raw.F(beh, EbTorque);
                    float* table = (float*)Raw.P(beh, EbTable);
                    int n = Raw.I(beh, EbTableLen);
                    if (table != null && maxSpeed > 1f)
                        for (int i = 0; i < n; i++) table[i * 2 + 1] = Curve(table[i * 2] / maxSpeed) * maxTorque;
                    Plugin.Verb($"Turbine engine: {s.PowerKw:F0} kW, stall torque {maxTorque:F0} Nm, max {maxSpeed * 9.549f:F0} rpm.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine powerband failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(EngineBehaviour), nameof(EngineBehaviour.Update))]
        internal static class UpdatePatch
        {
            [HarmonyPriority(Priority.Low)]
            private static unsafe void Prefix(EngineBehaviour __instance, float deltaTime)
            {
                if (!live.TryGetValue(__instance.Pointer, out var t)) return;
                try
                {
                    IntPtr beh = __instance.Pointer;
                    float dt = Math.Max(deltaTime, 0f);
                    float thr = Math.Clamp(Raw.F(beh, EbThrottle), 0f, 1f);
                    bool running = Raw.B(beh, EbState) == 4;
                    float target = running ? thr : 0f;
                    t.Spool += (target - t.Spool) * Math.Min(1f, dt / Math.Max(0.05f, SpoolTime.Value));

                    // Spool lag: torque follows the gas generator, not the throttle (health is a plain torque multiplier).
                    float h = Raw.F(beh, EbHealth);
                    if (h != t.LastHealth) t.BaseHealth = h;
                    float floor = Math.Clamp(SpooledDownTorque.Value, 0f, 1f);
                    float recup = Recuperator.Effect(beh);
                    float factor = thr > 0.01f ? floor + (1f - floor) * Math.Min(1f, t.Spool / thr) : 1f;
                    factor *= Recuperator.Power(recup);
                    t.LastHealth = t.BaseHealth * factor;
                    Raw.F(beh, EbHealth, t.LastHealth);

                    if (!running) return;

                    // No stall: a free power turbine can be held at zero output speed.
                    if (Raw.F(beh, EbSpeed) < StallSpeed)
                    {
                        Raw.F(beh, EbSpeed, StallSpeed);
                        float* st = (float*)Raw.P(beh, EbStateArray);
                        if (st != null && *st < StallSpeed) *st = StallSpeed;
                    }

                    // Fuel per second at gas generator level, not per revolution.
                    float full = t.Settings.PowerKw * PistonFuelPerKwSecond * FuelFactor.Value * Recuperator.Fuel(recup);
                    float idle = Math.Clamp(IdleFuelShare.Value, 0f, 1f);
                    float want = full * (idle + (1f - idle) * t.Spool) * dt;
                    float perRev = Raw.F(beh, EbSpeed) / (2f * MathF.PI) * dt * Raw.F(beh, EbInjection);
                    if (perRev > 1e-5f) Raw.F(beh, EbFuelPerRev, want / perRev);
                    else
                    {
                        Raw.F(beh, EbFuelPerRev, 0f);
                        IntPtr fp = Raw.P(beh, EbFuel);
                        if (fp != IntPtr.Zero && want > 0f)
                        {
                            if (t.FuelPtr != fp) { t.Fuel = new IFuelProvider(fp); t.FuelPtr = fp; }
                            t.Fuel.Pull(want);
                        }
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"Turbine update failed: {e.Message}"); live.Remove(__instance.Pointer); }
            }
        }

        /// <summary>Gas generator level (0..1) of a turbine behaviour, or -1 when it is not a turbine.</summary>
        internal static float SpoolOf(IntPtr behaviour) => live.TryGetValue(behaviour, out var t) ? t.Spool : -1f;

        internal static TurbineSettings SettingsOf(IntPtr behaviour) => live.TryGetValue(behaviour, out var t) ? t.Settings : null;

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(live.Keys))
                if (live[k].Keep == null || live[k].Keep.WasCollected) live.Remove(k);
            foreach (var k in new List<IntPtr>(byBlueprint.Keys))
                if (byBlueprint[k].Keep == null || byBlueprint[k].Keep.WasCollected) byBlueprint.Remove(k);
            foreach (var k in new List<IntPtr>(actions.Keys))
                if (actions[k].keep == null || actions[k].keep.WasCollected) actions.Remove(k);
            if (seenBehaviours.Count > 4096) seenBehaviours.Clear();
            foreach (var k in new List<IntPtr>(editorOfDrawer.Keys))
                if (editorOfDrawer[k] == null || editorOfDrawer[k].WasCollected) editorOfDrawer.Remove(k);
            TurbineModel.Prune();
            PistonModel.Prune();
            TurbineSound.Prune();
            EngineCoast.Prune();
        }
    }
}
