using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.Blueprints;
using Sprocket.UI;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Powertrains.Layouts;
using Sprocket.Vehicles.Transmissions;
using Sprocket.Vehicles.Transmissions.Editor;
using UnityEngine.Events;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace ModuleOverhaul
{
    /// <summary>Saved by number. DoubleDifferentialTransverse drives exactly as DoubleDifferential; only the model differs.</summary>
    internal enum TransmissionType { ClutchBrake = 0, DoubleDifferential = 1, Cvt = 2, DoubleDifferentialTransverse = 3 }

    internal sealed class DriveSettings
    {
        public TransmissionType Type;
        public bool Regen;
        public bool IsDoubleDiff => Type == TransmissionType.DoubleDifferential || Type == TransmissionType.DoubleDifferentialTransverse;
        public float EngineSpeed = float.NaN;   // CVT: held engine speed, 0 = downshift speed, 1 = maximum (NaN: the config value)
        public float RatioRate = float.NaN;     // CVT: ratio change rate, range-fractions per second (NaN: the config value)
        public float PivotSpeed = float.NaN;    // neutral pivot track speed, share of first gear (NaN: the config value)
        /// <summary>Plain clutch-brake: the default, not saved.</summary>
        public bool IsDefault => Type == TransmissionType.ClutchBrake && !Regen && float.IsNaN(EngineSpeed) && float.IsNaN(RatioRate) && float.IsNaN(PivotSpeed);
        public float Pivot => Math.Clamp(float.IsNaN(PivotSpeed) ? Drivetrain.PivotFactor.Value : PivotSpeed, MinPivot, 1f);
        internal const float MinPivot = 0.1f;
        public float HeldSpeed => float.IsNaN(EngineSpeed) ? Drivetrain.CvtEngineSpeed.Value : EngineSpeed;
        public float Rate => float.IsNaN(RatioRate) ? Drivetrain.CvtRatioRate.Value : RatioRate;
        public DriveSettings Copy() => (DriveSettings)MemberwiseClone();
        public override string ToString()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string t = $"type={(int)Type};regen={(Regen ? 1 : 0)}";
            if (!float.IsNaN(EngineSpeed)) t += ";speed=" + EngineSpeed.ToString("0.###", ci);
            if (!float.IsNaN(RatioRate)) t += ";rate=" + RatioRate.ToString("0.###", ci);
            if (!float.IsNaN(PivotSpeed)) t += ";pivot=" + PivotSpeed.ToString("0.###", ci);
            return t;
        }

        public static DriveSettings Parse(string text)
        {
            var s = new DriveSettings();
            if (string.IsNullOrEmpty(text)) return s;
            foreach (var part in text.Split(';'))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && (kv[0] == "speed" || kv[0] == "rate" || kv[0] == "pivot") && float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f))
                {
                    if (kv[0] == "speed") s.EngineSpeed = Math.Clamp(f, 0f, 1f);
                    else if (kv[0] == "pivot") s.PivotSpeed = Math.Clamp(f, MinPivot, 1f);
                    else s.RatioRate = Math.Clamp(f, 0.05f, 20f);
                    continue;
                }
                if (kv.Length != 2 || !int.TryParse(kv[1], out int v)) continue;
                if (kv[0] == "type" && v >= 0 && v <= 3) s.Type = (TransmissionType)v;
                else if (kv[0] == "regen") s.Regen = v != 0;
            }
            return s;
        }
    }

    /// <summary>
    /// New transmission types on the vanilla clutch-braking layout (one gearbox), design §4d, research-drivetrain.md.
    /// The vanilla force job drives both tracks from one split shaft; each track's finalDriveRatio (outputs[side] +0)
    /// is a gear between that shaft and its sprocket. Writing a different ratio per side each tick, with both steering
    /// clutches engaged, gives a kinematic steering link (regenerative: the inner track's drag drives the outer one).
    /// - Double differential: fixed turn radius per gear (in track widths, first gear's to top gear's), on/off steer.
    /// - CVT: one continuous ratio between the gearbox's lowest and highest gear, holding the engine at a set speed.
    /// - Regenerative steering on: the inner side's speed cut is applied to the outer side x the balance multiplier.
    ///   Off: the inner track is released and braked to the turn speed instead (the cut power is lost).
    /// All writes are main-thread data before the job is scheduled; the tracks rewrite outputs[] next tick.
    /// </summary>
    internal static class Drivetrain
    {
        internal const string SaveKey = "moduleOverhaul.drive";

        internal static ConfigEntry<float> RegenMultiplier, FirstGearRadius, TopGearRadius, CvtMinRadius, CvtRadius, CvtTopRadius, CvtEngineSpeed, CvtRatioRate, PivotFactor, RegenOffBrakeGain, ClutchBrakeLowSpeed;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Transmission";
            RegenMultiplier = cfg.Bind(s, "Regenerative steering multiplier", 1f,
                "Share of the inner track's speed cut applied to the outer track (0 = only the inner track slows).");
            FirstGearRadius = cfg.Bind(s, "Double differential first gear radius", 1.5f,
                "Turn radius in first gear, in track widths (centre to centre).");
            TopGearRadius = cfg.Bind(s, "Double differential top gear radius", 3f,
                "Turn radius in top gear, in track widths. The gears between change geometrically with the ratio.");
            CvtRadius = cfg.Bind(s, "CVT slow turn radius", 0.8f,
                "CVT turn radius at the CVT's highest ratio (lowest speed), in track widths.");
            CvtTopRadius = cfg.Bind(s, "CVT fast turn radius", 2.5f,
                "CVT turn radius at the CVT's lowest ratio (top speed), in track widths. In between it changes geometrically with the ratio; it never grows past this.");
            CvtMinRadius = cfg.Bind(s, "Regenerative clutch-brake minimum turn radius", 1.2f, "Tightest regenerative clutch-brake turn at full steer, in track widths.");
            CvtEngineSpeed = cfg.Bind(s, "CVT engine speed", 0.6f,
                "Engine speed the CVT holds: 0 = the engine's downshift speed, 1 = its maximum speed.");
            CvtRatioRate = cfg.Bind(s, "CVT ratio change rate", 1.5f, "How fast the CVT ratio may change, in ratio-fractions per second.");
            PivotFactor = cfg.Bind(s, "Neutral pivot speed (default)", 0.3f,
                "Track speed held in a neutral pivot, as a share of first gear's top speed, for gearboxes that do not set their own (designer: Pivot speed %).");
            RegenOffBrakeGain = cfg.Bind(s, "Steering brake gain", 8f, "How hard the inner brake works to hold the turn when regenerative steering is off.");
            ClutchBrakeLowSpeed = cfg.Bind(s, "Clutch-brake vanilla steering below speed", 16.1f,
                "Below this speed (km/h) a clutch-brake transmission steers the vanilla way (steering clutch and brake), regenerative or not.");
        }

        // ---- per-blueprint settings (saved with the gearbox) ----------------------------------------

        private sealed class Entry { public TransmissionBlueprint Keep; public DriveSettings Settings; }
        private static readonly Dictionary<IntPtr, Entry> byBlueprint = new();

        internal static DriveSettings Get(TransmissionBlueprint bp)
        {
            if (bp == null) return null;
            return byBlueprint.TryGetValue(bp.Pointer, out var e) ? e.Settings : null;
        }

        internal static DriveSettings GetOrAdd(TransmissionBlueprint bp)
        {
            if (!byBlueprint.TryGetValue(bp.Pointer, out var e))
                byBlueprint[bp.Pointer] = e = new Entry { Keep = bp, Settings = new DriveSettings() };
            return e.Settings;
        }

        internal static void Set(TransmissionBlueprint bp, DriveSettings s)
        {
            if (bp == null) return;
            if (s == null || s.IsDefault) { byBlueprint.Remove(bp.Pointer); return; }
            byBlueprint[bp.Pointer] = new Entry { Keep = bp, Settings = s };
        }

        [HarmonyPatch(typeof(TransmissionBlueprint), nameof(TransmissionBlueprint.Save))]
        internal static class SavePatch
        {
            private static void Postfix(TransmissionBlueprint __instance, IBlueprintSerializer info)
            {
                try
                {
                    var s = Get(__instance);
                    if (s != null && info != null) info.AddValue(SaveKey, s.ToString());
                }
                catch (Exception e) { Plugin.Logger.LogError($"Saving transmission type failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(TransmissionBlueprint), nameof(TransmissionBlueprint.Load))]
        internal static class LoadPatch
        {
            private static void Postfix(TransmissionBlueprint __instance, IBlueprintDeserializer info)
            {
                try
                {
                    string text = ReadOptionalString(info, SaveKey);
                    Set(__instance, text == null ? null : DriveSettings.Parse(text));
                }
                catch (Exception e) { Plugin.Logger.LogError($"Loading transmission type failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(TransmissionBlueprint), nameof(TransmissionBlueprint.Clone))]
        internal static class ClonePatch
        {
            private static void Postfix(TransmissionBlueprint __instance, Il2CppSystem.Object __result)
            {
                try
                {
                    var copy = __result?.TryCast<TransmissionBlueprint>();
                    if (copy != null) Set(copy, Get(__instance)?.Copy());
                }
                catch { }
            }
        }

        internal static string ReadOptionalString(IBlueprintDeserializer info, string key)
        {
            if (info == null) return null;
            try
            {
                var copier = info.TryCast<BlueprintCopier>();
                if (copier != null)
                {
                    Il2CppSystem.Object value = null;
                    return copier.TryGetValue(key, out value) && value != null ? value.ToString() : null;
                }
                var wrapper = info.TryCast<SerializationBlueprintWrapper>();
                if (wrapper?.info != null)
                {
                    var it = wrapper.info.GetEnumerator();
                    bool found = false;
                    while (it.MoveNext()) if (it.Name == key) { found = true; break; }
                    if (!found) return null;
                }
                return info.GetString(key);
            }
            catch { return null; }
        }

        // ---- editor --------------------------------------------------------------------------------

        [HarmonyPatch(typeof(TransmissionPropertyDrawer), nameof(TransmissionPropertyDrawer.DisplayBasicEdit))]
        internal static class BasicEditPatch
        {
            private static void Prefix(TransmissionPropertyDrawer __instance) => Track(__instance);
            private static void Postfix(TransmissionPropertyDrawer __instance, IGUILayout layout) => Draw(__instance, layout);
        }

        [HarmonyPatch(typeof(TransmissionPropertyDrawer), nameof(TransmissionPropertyDrawer.DisplayAdvancedEdit))]
        internal static class AdvancedEditPatch
        {
            private static void Prefix(TransmissionPropertyDrawer __instance) => Track(__instance);
            private static void Postfix(TransmissionPropertyDrawer __instance, IGUILayout layout) => Draw(__instance, layout);
        }

        // The drive gears' GearUI of each drawer, so its rows can give way to the CVT's settings.
        private static readonly Dictionary<IntPtr, TransmissionPropertyDrawer> driveOwners = new();

        private static void Track(TransmissionPropertyDrawer d)
        {
            try
            {
                var ui = d?.driveUI;
                if (ui != null) driveOwners[ui.Pointer] = d;
            }
            catch { }
        }

        /// <summary>CVT: the drive gear rows give way to the CVT's own settings (its ratio range is written to the
        /// gearbox's first and last gear, the gears between spaced evenly, so the vanilla stats still read it).</summary>
        [HarmonyPatch(typeof(TransmissionPropertyDrawer.GearUI), nameof(TransmissionPropertyDrawer.GearUI.OnGUI))]
        internal static class GearRowsPatch
        {
            private static bool Prefix(TransmissionPropertyDrawer.GearUI __instance, GearAssemblyProperties properties, IGUILayout layout)
            {
                try
                {
                    if (properties == null || layout == null || !driveOwners.TryGetValue(__instance.Pointer, out var owner)) return true;
                    var bp = owner.properties?.Target;
                    var s = bp == null ? null : Get(bp);
                    if (s == null || s.Type != TransmissionType.Cvt) return true;
                    DrawCvt(__instance, owner, properties, s, layout);
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"CVT settings failed: {e.Message}");
                    return true;
                }
            }
        }

        private sealed class CvtActions
        {
            public GearAssemblyProperties Props;
            public Il2CppSystem.Action<float> High, Low, Speed, Rate;
        }

        private static readonly Dictionary<IntPtr, CvtActions> cvtActions = new();

        private static void DrawCvt(TransmissionPropertyDrawer.GearUI ui, TransmissionPropertyDrawer owner, GearAssemblyProperties props, DriveSettings s, IGUILayout layout)
        {
            if (!cvtActions.TryGetValue(ui.Pointer, out var a))
            {
                a = new CvtActions();
                var held = a;
                void Edit(Action<DriveSettings> change)
                {
                    var target = owner.properties?.Target;
                    if (target == null) return;
                    var c = (Get(target) ?? new DriveSettings()).Copy();
                    change(c);
                    Set(target, c);
                }
                a.High = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => { if (held.Props != null) { var (_, lo) = Ends(held.Props); Spread(held.Props, v, Math.Min(lo, v)); } }));
                a.Low = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => { if (held.Props != null) { var (hi, _) = Ends(held.Props); Spread(held.Props, Math.Max(hi, v), v); } }));
                a.Speed = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Edit(c => c.EngineSpeed = Math.Clamp(v / 100f, 0f, 1f))));
                a.Rate = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v => Edit(c => c.RatioRate = Math.Clamp(v, 0.05f, 20f))));
                cvtActions[ui.Pointer] = a;
            }
            a.Props = props;
            if (props.GearCount < 2) props.SetCount(2);
            var (high, low) = Ends(props);
            float min = Math.Max(0.01f, props.minRatio), max = Math.Max(min + 0.01f, props.maxRatio);
            var drawer = new IGUIElementDrawer(layout.Pointer);
            drawer.Header("CVT");
            drawer.Slider("Low gear", high, min, max, a.High);
            drawer.Slider("Top gear", low, min, max, a.Low);
            drawer.Slider("Engine %", s.HeldSpeed * 100f, 0f, 100f, a.Speed);
            drawer.Slider("Shift rate", s.Rate, 0.2f, 5f, a.Rate);
        }

        /// <summary>The highest and lowest drive ratio of a gear set.</summary>
        private static (float high, float low) Ends(GearAssemblyProperties props)
        {
            float hi = 0f, lo = float.MaxValue;
            for (int i = 0; i < props.GearCount; i++)
            {
                float v = Math.Abs(props.GetGearRatio(i).Value);
                hi = Math.Max(hi, v); lo = Math.Min(lo, v);
            }
            if (hi <= 0f) hi = lo = 1f;
            return (hi, lo);
        }

        /// <summary>Sets the first gear to high and the last to low, the gears between spaced evenly (geometric).</summary>
        private static void Spread(GearAssemblyProperties props, float high, float low)
        {
            int n = props.GearCount;
            if (n < 2) return;
            low = Math.Max(0.01f, Math.Min(low, high));
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / (n - 1);
                props.GetGearRatio(i).Value = high * MathF.Pow(low / high, t);
            }
        }

        private static readonly string[] TypeLabels = { "Clutch-brake", "Double differential, inline", "CVT", "Double differential, transverse" };
        private static readonly string[] TypeKeys = { "trans.clutchBrake", "trans.doubleDiff", "trans.cvt", "trans.doubleDiff" };
        private static readonly Dictionary<IntPtr, EraOptions.Options> shownOptions = new();   // drawer -> last drawn options
        private static readonly Dictionary<IntPtr, (UnityAction<int> type, Il2CppSystem.Action<bool> regen)> actions = new();

        private static readonly Dictionary<IntPtr, Il2CppSystem.Action<float>> pivotActions = new();

        private static void Draw(TransmissionPropertyDrawer drawerOwner, IGUILayout layout)
        {
            try
            {
                var bp = drawerOwner?.properties?.Target;
                if (bp == null || layout == null) return;
                var current = Get(bp) ?? new DriveSettings();
                var shown = EraOptions.Get("transmission", TypeLabels, TypeKeys, (int)current.Type);
                shownOptions[drawerOwner.Pointer] = shown;
                if (!actions.TryGetValue(drawerOwner.Pointer, out var a))
                {
                    var owner = drawerOwner;
                    a.type = DelegateSupport.ConvertDelegate<UnityAction<int>>(new Action<int>(pos =>
                    {
                        var target = owner.properties?.Target;
                        int i = shownOptions.TryGetValue(owner.Pointer, out var opts) ? opts.Value(pos) : -1;
                        if (target == null || i < 0 || i > 3) return;
                        if ((int)(Get(target)?.Type ?? TransmissionType.ClutchBrake) != i
                            && !global::Gatecrasher.Shared.TechDates.Available(TypeKeys[i])) return;
                        var s = (Get(target) ?? new DriveSettings()).Copy();
                        s.Type = (TransmissionType)i;
                        Set(target, s);
                        Plugin.Verb($"Transmission type: {s.Type}.");
                    }));
                    a.regen = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>(new Action<bool>(v =>
                    {
                        var target = owner.properties?.Target;
                        if (target == null) return;
                        if (v && !global::Gatecrasher.Shared.TechDates.Available("trans.regen")) return;
                        var s = (Get(target) ?? new DriveSettings()).Copy();
                        s.Regen = v;
                        Set(target, s);
                        Plugin.Verb($"Regenerative steering: {v}.");
                    }));
                    actions[drawerOwner.Pointer] = a;
                }
                var drawer = new IGUIElementDrawer(layout.Pointer);
                drawer.Dropdown("Transmission type", shown.List, shown.Position((int)current.Type), a.type, null);
                if (current.Regen || global::Gatecrasher.Shared.TechDates.Available("trans.regen"))
                    drawer.ToggleField("Regenerative steering", current.Regen, a.regen, null);
                if (current.Type != TransmissionType.ClutchBrake)
                {
                    if (!pivotActions.TryGetValue(drawerOwner.Pointer, out var pivot))
                    {
                        var owner = drawerOwner;
                        pivot = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>(new Action<float>(v =>
                        {
                            var target = owner.properties?.Target;
                            if (target == null) return;
                            var s = (Get(target) ?? new DriveSettings()).Copy();
                            s.PivotSpeed = Math.Clamp(v / 100f, DriveSettings.MinPivot, 1f);
                            Set(target, s);
                        }));
                        pivotActions[drawerOwner.Pointer] = pivot;
                    }
                    drawer.Slider("Pivot speed %", current.Pivot * 100f, DriveSettings.MinPivot * 100f, 100f, pivot);
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Transmission type controls failed: {e.Message}"); }
        }

        // ---- battle: tag behaviours ------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, DriveSettings> byTransmission = new();
        private static readonly Dictionary<IntPtr, Live> live = new();

        /// <summary>True when the drivetrain steers this behaviour through the ratios (a new type, or regen clutch-brake).</summary>
        internal static bool Steers(IntPtr behaviour) =>
            live.TryGetValue(behaviour, out var l) && !(l.Settings.Type == TransmissionType.ClutchBrake && (!l.Settings.Regen || LowSpeed(behaviour, l)));

        /// <summary>
        /// Clutch-brake below the set speed: the vanilla clutch-and-brake steering runs untouched (sharp turns and the
        /// vanilla turn from rest, for the AI too). 4 km/h band (2 either side) so the AI cruising near the line does not flicker.
        /// </summary>
        private const float Band = 2f; // km/h either side of the line

        private static bool LowSpeed(IntPtr beh, Live l)
        {
            if (l.Settings.Type != TransmissionType.ClutchBrake) return false;
            IntPtr ls = P(beh, LeftState), rs = P(beh, RightState);
            if (ls == IntPtr.Zero || rs == IntPtr.Zero) return l.LowSpeed;
            float kmh = Math.Abs(0.5f * (F(ls, BeltGroundVelocity) + F(rs, BeltGroundVelocity))) * 3.6f;
            float line = Math.Max(0f, ClutchBrakeLowSpeed.Value);
            // Into regenerative steering only above the band and while driving straight (no mode change mid-turn);
            // back to vanilla as soon as the speed drops below the band.
            bool straight = Math.Abs(F(beh, SteerTarget)) <= 0.05f;
            bool low = l.LowSpeed ? !(kmh > line + Band && straight) : kmh < line - Band;
            if (low != l.LowSpeed)
            {
                l.LowSpeed = low;
                Plugin.Verb($"Drivetrain: clutch-brake {(low ? "vanilla steering" : "regenerative steering")} at {kmh:0.0} km/h.");
            }
            return low;
        }

        private sealed class Live
        {
            public ClutchBraking Keep;
            public DriveSettings Settings;
            public bool HaveBase;
            public float BaseL, BaseR, Ks0, Cap0;
            public float Brake;        // regen off: inner brake fraction
            public float CvtRatio;     // CVT: current continuous ratio
            public float CvtWant;      // CVT: ratio that would hold the engine speed now (unclamped; falls as speed rises)
            public float CvtHigh;      // CVT: highest ratio (lowest speed)
            public float CvtLow;       // CVT: lowest ratio (top speed)
            public bool Pivot;         // neutral pivot this tick (double differential / CVT only), set by the driver postfix
            public float PivotLimit = 1f; // neutral pivot: throttle ceiling's integral part (speed governor)
            public float PivotBrake;   // neutral pivot: brake on both tracks when the throttle alone cannot hold the speed
            public bool ServiceBrake;  // driver is braking or holding stopped: vanilla brakes untouched
            public bool WasPivoting;   // last tick's action was Pivoting (for the log)
            public bool LowSpeed = true; // clutch-brake below the vanilla-steering speed (starts at rest)
            public bool LoggedSetup, LoggedPivot;
        }

        [HarmonyPatch(typeof(TransmissionBlock), nameof(TransmissionBlock.GetBehaviour))]
        internal static class TransmissionBehaviourPatch
        {
            private static void Postfix(TransmissionBlock __instance, Sprocket.Powertrains.Transmissions.ITransmission __result)
            {
                try
                {
                    if (__result == null) return;
                    // No saved settings = plain clutch-brake, which still needs the drivetrain: clutch-brake never pivots.
                    var s = Get(__instance.Blueprint) ?? new DriveSettings();
                    byTransmission[__result.Pointer] = s.Copy();
                }
                catch (Exception e) { Plugin.Logger.LogError($"Transmission type setup failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(ClutchBrakingPowertrain), nameof(ClutchBrakingPowertrain.GetBehaviour))]
        internal static class PowertrainBehaviourPatch
        {
            private static void Postfix(PowertrainBehaviour __result)
            {
                try
                {
                    var cb = __result?.TryCast<ClutchBraking>();
                    if (cb == null) return;
                    var tb = cb.Transmission;
                    if (tb == null || !byTransmission.TryGetValue(tb.Pointer, out var s)) { live.Remove(cb.Pointer); return; }
                    live[cb.Pointer] = new Live { Keep = cb, Settings = s };
                    Plugin.Verb($"Drivetrain: {s.Type}, regenerative steering {(s.Regen ? "on" : "off")}, pivot {(s.Type != TransmissionType.ClutchBrake ? "on" : "off")}.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"Drivetrain setup failed: {e.Message}"); }
            }
        }

        // ---- battle: per tick ------------------------------------------------------------------------

        // ClutchBraking / PowertrainBehaviour raw offsets (research-powertrain.md, research-drivetrain.md).
        private const int SteerTarget = 0x1C, LeftState = 0x20, RightState = 0x30, Outputs = 0x40, SteerBuildup = 0xD8, TransmissionField = 0xD0;
        private const int Ks = 0x100, Cap = 0x104, MainEngaged = 0x1F8, LeftEngaged = 0x1F9, RightEngaged = 0x1FA, LeftBrake = 0x1FC, RightBrake = 0x200;
        private const int ClutchInternal = 0x1B8, IdealGear = 0x40, AppliedThrottle = 0xC8;
        private const int OutStride = 0x34, SprocketSpeed = 0x1C, BeltGroundVelocity = 0x3C;
        // TransmissionBehaviour: managed driveRatios 0x10, job 0x20 (driveGears ptr +0), externalState ptr 0x58, internalState ptr 0x68.
        private const int TbDriveRatios = 0x10, TbDriveGears = 0x20, TbExternal = 0x58, TbInternal = 0x68, ActiveRatio = 0x10, ActiveGear = 0x15;
        private const int EngineMaxSpeed = 0x6C, EngineOperating = 0x7C;

        private static unsafe float F(IntPtr p, int off) => *(float*)((byte*)p + off);
        private static unsafe void W(IntPtr p, int off, float v) => *(float*)((byte*)p + off) = v;
        private static unsafe IntPtr P(IntPtr p, int off) => *(IntPtr*)((byte*)p + off);
        private static unsafe void B(IntPtr p, int off, byte v) => *((byte*)p + off) = v;

        [HarmonyPatch(typeof(ClutchBraking), nameof(ClutchBraking.ExecuteDriverFixedUpdate))]
        internal static class DriverPatch
        {
            /// <summary>CVT: the shift logic never sees a better gear (the ratio is continuous).</summary>
            private static unsafe void Prefix(ClutchBraking __instance)
            {
                try
                {
                    if (!live.TryGetValue(__instance.Pointer, out var l) || l.Settings.Type != TransmissionType.Cvt) return;
                    IntPtr beh = __instance.Pointer, tb = P(beh, TransmissionField), st = P(beh, ClutchInternal), ti = tb == IntPtr.Zero ? IntPtr.Zero : P(tb, TbInternal);
                    if (st != IntPtr.Zero && ti != IntPtr.Zero) *(int*)((byte*)st + IdealGear) = *((byte*)ti + ActiveGear);
                }
                catch { }
            }

            /// <summary>Steering: both steering clutches stay in (regen) or the inner one is released and braked (no regen).</summary>
            private static void Postfix(ClutchBraking __instance, PowertrainBehaviour.DriveAction __result)
            {
                try
                {
                    if (!live.TryGetValue(__instance.Pointer, out var l)) return;
                    IntPtr beh = __instance.Pointer;
                    float steer = F(beh, SteerTarget);
                    bool pivoting = __result == PowertrainBehaviour.DriveAction.Pivoting;
                    // Clutch-brake below the set speed: vanilla steering, nothing written.
                    if (LowSpeed(beh, l))
                    {
                        if (pivoting && !l.WasPivoting) Plugin.Verb("Drivetrain: turning from rest (ClutchBrake, vanilla clutch and brake).");
                        l.Pivot = false; l.WasPivoting = pivoting; l.Brake = 0f; l.ServiceBrake = false;
                        return;
                    }
                    if (pivoting && !l.WasPivoting) Plugin.Verb($"Drivetrain: turning from rest ({l.Settings.Type}, {(l.Settings.Type != TransmissionType.ClutchBrake ? "pivot" : "no pivot: tightest turn")}).");
                    l.WasPivoting = pivoting;
                    // Clutch-brake never pivots: its Pivoting action is driven as an ordinary tightest turn instead.
                    l.Pivot = pivoting && l.Settings.Type != TransmissionType.ClutchBrake;
                    // Plain clutch-brake keeps the vanilla controls, except that turn from rest.
                    if (l.Settings.Type == TransmissionType.ClutchBrake && !l.Settings.Regen && !pivoting) return;
                    W(beh, SteerBuildup, 0f);
                    // Service and parking brakes stay vanilla: only the steering brake is replaced, never the driver's brake.
                    // Stopped holds the tank only without steering input; a steer from rest goes to the steering link.
                    bool serviceBrake = __result == PowertrainBehaviour.DriveAction.Braking
                        || (__result == PowertrainBehaviour.DriveAction.Stopped && Math.Abs(steer) <= 0.05f);
                    if (serviceBrake != l.ServiceBrake)
                    {
                        l.ServiceBrake = serviceBrake;
                        if (serviceBrake) Plugin.Verb($"Drivetrain: service brakes kept ({__result}, brakes {F(beh, LeftBrake):0.##}/{F(beh, RightBrake):0.##}).");
                    }
                    if (serviceBrake) { l.Brake = 0f; return; }
                    if (l.Pivot)
                    {
                        // Neutral pivot through the steering link: gear in, every clutch in, brakes only from the speed governor.
                        B(beh, MainEngaged, 1); B(beh, LeftEngaged, 1); B(beh, RightEngaged, 1);
                        W(beh, LeftBrake, l.PivotBrake); W(beh, RightBrake, l.PivotBrake);
                        return;
                    }
                    bool turning = Math.Abs(steer) > 0.05f;
                    // Straight: the vanilla clutches and brakes stand (no steering brake to replace).
                    if (!turning) { l.Brake = 0f; return; }
                    B(beh, LeftEngaged, 1); B(beh, RightEngaged, 1);
                    if (l.Settings.Regen)
                    {
                        // The steering link replaces the vanilla steering brake.
                        W(beh, LeftBrake, 0f); W(beh, RightBrake, 0f);
                        l.Brake = 0f;
                        return;
                    }
                    // Regen off: release the inner track (steer > 0 turns right: right is inner) and brake it.
                    bool rightInner = steer > 0f;
                    B(beh, rightInner ? RightEngaged : LeftEngaged, 0);
                    W(beh, rightInner ? RightBrake : LeftBrake, l.Brake);
                    W(beh, rightInner ? LeftBrake : RightBrake, 0f);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Drivetrain driver update failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(ClutchBraking), nameof(ClutchBraking.ScheduleForceUpdate))]
        internal static class ForcePatch
        {
            private static void Prefix(ClutchBraking __instance, float deltaTime)
            {
                try
                {
                    if (!live.TryGetValue(__instance.Pointer, out var l)) return;
                    Apply(__instance.Pointer, l, deltaTime);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Drivetrain ratio update failed: {e.Message}"); }
            }
        }

        private static unsafe void Apply(IntPtr beh, Live l, float dt)
        {
            IntPtr outs = P(beh, Outputs);
            if (outs == IntPtr.Zero) return;
            if (!l.HaveBase)
            {
                l.BaseL = F(outs, 0); l.BaseR = F(outs, OutStride);
                l.Ks0 = F(beh, Ks); l.Cap0 = F(beh, Cap);
                if (Math.Abs(l.BaseL) < 1e-4f || Math.Abs(l.BaseR) < 1e-4f) return;
                l.HaveBase = true;
            }
            if (l.LowSpeed && l.Settings.Type == TransmissionType.ClutchBrake)
            {
                // Vanilla clutch-brake steering: even final drives, vanilla clutch stiffness and capacity.
                W(outs, 0, l.BaseL); W(outs, OutStride, l.BaseR);
                W(beh, Ks, l.Ks0); W(beh, Cap, l.Cap0);
                return;
            }
            IntPtr tb = P(beh, TransmissionField);
            IntPtr ti = tb == IntPtr.Zero ? IntPtr.Zero : P(tb, TbInternal);
            float steer = F(beh, SteerTarget);
            bool turning = Math.Abs(steer) > 0.05f;
            bool rightInner = steer > 0f;

            // CVT: one continuous ratio between the lowest and highest gear.
            if (l.Settings.Type == TransmissionType.Cvt && tb != IntPtr.Zero && ti != IntPtr.Zero) Cvt(beh, tb, ti, l, dt);

            // Speed ratio outer/inner from the turn radius in track widths: q = (rho + 1/2) / (rho - 1/2).
            float rho = 0f;
            if (turning && !l.Pivot)
            {
                if (l.Settings.IsDoubleDiff)
                {
                    // First gear's radius to top gear's, geometrically in the ratio (in proportion to the ratio, top
                    // gear ran near-straight at speed).
                    float[] range = tb == IntPtr.Zero ? null : Range(tb);
                    float r0 = Math.Max(0.6f, FirstGearRadius.Value), rTop = Math.Max(r0, TopGearRadius.Value);
                    float t = 0f;
                    if (range != null && ti != IntPtr.Zero && range[1] > range[0] * 1.001f)
                    {
                        float r = Math.Clamp(Math.Abs(F(ti, ActiveRatio)), range[0], range[1]);
                        t = MathF.Log(range[1] / r) / MathF.Log(range[1] / range[0]);
                    }
                    rho = r0 * MathF.Pow(rTop / r0, Math.Clamp(t, 0f, 1f));
                }
                else if (l.Settings.Type == TransmissionType.Cvt)
                {
                    // No gears to pick a radius from: it widens with speed, from the low-speed radius at the highest
                    // ratio to the top-speed radius at the lowest, geometrically in the ratio, capped (never wider).
                    float r0 = Math.Max(0.6f, CvtRadius.Value), r1 = Math.Max(r0, CvtTopRadius.Value);
                    float want = l.CvtWant > 0f ? l.CvtWant : l.CvtHigh;
                    float t = 0f;
                    if (l.CvtHigh > 0f && l.CvtLow > 0f && l.CvtHigh > l.CvtLow * 1.001f)
                        t = MathF.Log(l.CvtHigh / Math.Clamp(want, l.CvtLow, l.CvtHigh)) / MathF.Log(l.CvtHigh / l.CvtLow);
                    rho = r0 * MathF.Pow(r1 / r0, Math.Clamp(t, 0f, 1f));
                }
                else
                {
                    rho = Math.Max(0.6f, CvtMinRadius.Value) / Math.Max(0.05f, Math.Abs(steer));
                }
                // Partial steer (the AI's small corrections) widens the turn; full steer gives the gear's or speed's radius.
                if (l.Settings.Type != TransmissionType.ClutchBrake) rho /= Math.Clamp(Math.Abs(steer), 0.05f, 1f);
            }

            float left = l.BaseL, right = l.BaseR;
            if (!(l.Pivot && turning)) { l.PivotLimit = 1f; l.PivotBrake = 0f; l.LoggedPivot = false; }
            if (l.Pivot && turning)
            {
                // Neutral pivot: the tracks counter-rotate (outer forward, inner back) in first gear's own final drive.
                // The pivot share is a governed speed, not a gearing: the measured track speed is held at that share of
                // first gear's top speed by a throttle ceiling, and by the brakes where idle alone turns the tank faster.
                // (Scaling the final drive by the share ran backwards either way: a shallower drive pivots faster on a
                // tank with power to spare, a deeper one on a tank without.)
                if (rightInner) right = -right; else left = -left;
                float wt = 0f;
                IntPtr engine = IntPtr.Zero;
                try { engine = l.Keep.Engine?.Pointer ?? IntPtr.Zero; } catch { }
                float[] range = tb == IntPtr.Zero ? null : Range(tb);
                IntPtr ls = P(beh, LeftState), rs = P(beh, RightState);
                if (engine != IntPtr.Zero && range != null && ls != IntPtr.Zero && rs != IntPtr.Zero)
                    wt = l.Settings.Pivot * F(engine, EngineMaxSpeed) / (range[1] * Math.Max(1e-4f, Math.Abs(l.BaseL)));
                if (wt > 1e-3f)
                {
                    float w = 0.5f * (Math.Abs(F(ls, SprocketSpeed)) + Math.Abs(F(rs, SprocketSpeed)));
                    float e = Math.Clamp((wt - w) / wt, -1f, 1f);
                    l.PivotLimit = Math.Clamp(l.PivotLimit + 2f * e * dt, 0f, 1f);
                    float ceiling = Math.Clamp(l.PivotLimit + 1.5f * e, 0f, 1f);
                    if (F(beh, AppliedThrottle) > ceiling) W(beh, AppliedThrottle, ceiling);
                    // Past 10% over with the throttle already cut: brake both tracks.
                    float brake = Math.Clamp((w / wt - 1.1f) * 3f, 0f, 1f);
                    l.PivotBrake += Math.Clamp(brake - l.PivotBrake, -4f * dt, 4f * dt);
                    W(beh, LeftBrake, l.PivotBrake); W(beh, RightBrake, l.PivotBrake);
                    if (!l.LoggedPivot && Plugin.Verbose.Value)
                    {
                        l.LoggedPivot = true;
                        Plugin.Verb($"Drivetrain: pivot governed at {l.Settings.Pivot * 100f:0}% of first gear, sprocket speed {wt:0.##} (first gear ratio {range[1]:0.##}, final drive {Math.Abs(l.BaseL):0.##}).");
                    }
                }
            }
            else if (rho > 0f)
            {
                float q = (rho + 0.5f) / (rho - 0.5f);
                if (l.Settings.Regen)
                {
                    // (1 + a) / (1 - b) = q with a = m b: the outer side gains m x what the inner side loses.
                    float m = Math.Max(0f, RegenMultiplier.Value);
                    float b = (q - 1f) / (q + m), a = m * b;
                    float outer = 1f / (1f + a), inner = 1f / Math.Max(0.05f, 1f - b);
                    if (rightInner) { left *= outer; right *= inner; } else { left *= inner; right *= outer; }
                }
                else
                {
                    // No regen: the inner track is braked to 1/q of the outer one; the cut is lost in the brake.
                    IntPtr ls = P(beh, LeftState), rs = P(beh, RightState);
                    if (ls != IntPtr.Zero && rs != IntPtr.Zero)
                    {
                        float wl = Math.Abs(F(ls, SprocketSpeed)), wr = Math.Abs(F(rs, SprocketSpeed));
                        float wOuter = rightInner ? wl : wr, wInner = rightInner ? wr : wl;
                        float err = wOuter > 0.05f ? wInner / wOuter - 1f / q : 0f;
                        l.Brake = Math.Clamp(l.Brake + err * RegenOffBrakeGain.Value * dt, 0f, 1f);
                    }
                }
            }
            else l.Brake = 0f;

            W(outs, 0, left);
            W(outs, OutStride, right);

            // Clutch damper stability: k_s * FDR^2 must not grow past vanilla.
            float baseMax = Math.Max(Math.Abs(l.BaseL), Math.Abs(l.BaseR));
            float max = Math.Max(Math.Abs(left), Math.Abs(right));
            float scale = max > baseMax ? baseMax / max : 1f;
            W(beh, Ks, l.Ks0 * scale * scale);
            W(beh, Cap, l.Cap0 * (l.Settings.Regen ? 1.5f : 1f)); // regenerative load runs through the steering clutches

            if (!l.LoggedSetup && Plugin.Verbose.Value)
            {
                l.LoggedSetup = true;
                Plugin.Verb($"Drivetrain: base final drive {l.BaseL:0.###}/{l.BaseR:0.###}, clutch stiffness {l.Ks0:0}, capacity {l.Cap0:0}.");
            }
        }

        /// <summary>
        /// CVT ratio: hold the engine at the configured speed for the current track speed, within the gearbox's lowest
        /// and highest drive ratio, rate-limited. Written to the active ratio, the transmission output state and the
        /// active gear's entry, so the driver logic and the job agree.
        /// </summary>
        private static unsafe void Cvt(IntPtr beh, IntPtr tb, IntPtr ti, Live l, float dt)
        {
            float[] range = Range(tb);
            if (range == null) return;
            float lo = range[0], hi = range[1];
            if (l.CvtRatio <= 0f) l.CvtRatio = hi;

            IntPtr engine = IntPtr.Zero;
            try { engine = l.Keep.Engine?.Pointer ?? IntPtr.Zero; } catch { }
            IntPtr ls = P(beh, LeftState), rs = P(beh, RightState), outs = P(beh, Outputs);
            if (engine != IntPtr.Zero && ls != IntPtr.Zero && rs != IntPtr.Zero && outs != IntPtr.Zero)
            {
                float op = F(engine, EngineOperating), max = F(engine, EngineMaxSpeed);
                float target = op + Math.Clamp(l.Settings.HeldSpeed, 0f, 1f) * Math.Max(0f, max - op);
                // Split shaft speed = sprocket speed x final drive; engine speed = split speed x ratio.
                float split = 0.5f * (Math.Abs(F(ls, SprocketSpeed) * F(outs, 0)) + Math.Abs(F(rs, SprocketSpeed) * F(outs, OutStride)));
                // A neutral pivot stays in the highest ratio (first gear): its speed is a share of first gear's.
                float want = l.Pivot ? hi : split > 0.5f ? target / split : hi;
                l.CvtWant = want; l.CvtHigh = hi; l.CvtLow = lo;
                want = Math.Clamp(want, lo, hi);
                float step = Math.Max(0.01f, l.Settings.Rate) * (hi - lo) * dt;
                l.CvtRatio += Math.Clamp(want - l.CvtRatio, -step, step);
            }

            // Reverse keeps the vanilla reverse gear.
            if (F(ti, ActiveRatio) < 0f) return;
            int gear = *((byte*)ti + ActiveGear);
            W(ti, ActiveRatio, l.CvtRatio);
            IntPtr ext = P(tb, TbExternal);
            if (ext != IntPtr.Zero) W(ext, 0, l.CvtRatio);
            IntPtr gears = P(tb, TbDriveGears);
            if (gears != IntPtr.Zero) *(float*)((byte*)gears + gear * 4) = l.CvtRatio;
            try
            {
                var ratios = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(P(tb, TbDriveRatios));
                if (gear < ratios.Length) ratios[gear] = l.CvtRatio;
            }
            catch { }
        }

        private static readonly Dictionary<IntPtr, float[]> ranges = new();

        /// <summary>The gearbox's lowest and highest drive ratio, read once (the CVT overwrites the live entries).</summary>
        private static float[] Range(IntPtr tb)
        {
            if (ranges.TryGetValue(tb, out var r)) return r;
            try
            {
                var ratios = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(P(tb, TbDriveRatios));
                if (ratios.Length == 0) return null;
                float lo = float.MaxValue, hi = 0f;
                for (int i = 0; i < ratios.Length; i++) { float v = Math.Abs(ratios[i]); lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                if (hi <= 0f) return null;
                return ranges[tb] = new[] { lo, hi };
            }
            catch { return null; }
        }

        internal static void Prune()
        {
            foreach (var k in new List<IntPtr>(live.Keys))
                if (live[k].Keep == null || live[k].Keep.WasCollected) live.Remove(k);
        }
    }
}
