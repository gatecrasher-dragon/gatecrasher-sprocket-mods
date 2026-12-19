using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>Which part of a shot a penetration simulation is running for.</summary>
    public enum ShellPart
    {
        /// <summary>The shell itself.</summary>
        Shell,
        /// <summary>A HEAT shaped-charge jet fragment.</summary>
        HeatJet,
        /// <summary>Spall knocked off armour by any penetrator.</summary>
        Spall,
        /// <summary>A shell-body fragment from an APHE / APC-HE / HE burst.</summary>
        Fragment,
    }

    /// <summary>One armour material, as a resistance rule sees it.</summary>
    public readonly struct ArmourQuery
    {
        /// <summary>The damage model's material index (the index into the simulation's material table).</summary>
        public readonly short MaterialIndex;
        /// <summary>The material's own resistance (RHA factor) before any rule.</summary>
        public readonly float RhaFactor;
        /// <summary>Ammo type label: "AP", "APHE", "HE", "HEAT", "APC" or "APC-HE".</summary>
        public readonly string AmmoType;
        public readonly ShellPart Part;

        public ArmourQuery(short materialIndex, float rhaFactor, string ammoType, ShellPart part)
        {
            MaterialIndex = materialIndex;
            RhaFactor = rhaFactor;
            AmmoType = ammoType;
            Part = part;
        }
    }

    /// <summary>Returns how much harder this material is to penetrate for this shot (1 = unchanged, 2 = twice as resistant).</summary>
    public delegate float ArmourResistanceRule(in ArmourQuery query);

    /// <summary>
    /// Special armour: per-material, per-shell-type resistance. Composite and explosive-reactive armour
    /// register a rule that makes their material resist e.g. HEAT jets (ShellPart.HeatJet) far more than
    /// kinetic shells. The multiplier scales the material's RHA factor for that simulation step only, so
    /// the game's own penetration maths (line of sight thickness x RHA factor) does the rest.
    /// </summary>
    public static class ArmourResistance
    {
        private static readonly Dictionary<string, ArmourResistanceRule> rules = new(StringComparer.OrdinalIgnoreCase);
        private static ArmourResistanceRule[] active = Array.Empty<ArmourResistanceRule>();

        /// <summary>Adds or replaces a rule under this id.</summary>
        public static void Register(string id, ArmourResistanceRule rule)
        {
            if (string.IsNullOrEmpty(id) || rule == null) throw new ArgumentException("id and rule are required");
            lock (rules) { rules[id] = rule; active = new List<ArmourResistanceRule>(rules.Values).ToArray(); }
            Plugin.Logger.LogInfo($"Armour resistance rule '{id}' registered.");
        }

        public static bool Unregister(string id)
        {
            lock (rules)
            {
                bool removed = rules.Remove(id);
                active = new List<ArmourResistanceRule>(rules.Values).ToArray();
                return removed;
            }
        }

        internal static bool Any => active.Length > 0;

        /// <summary>Product of every rule's multiplier (a failing rule counts as 1).</summary>
        internal static float Multiplier(in ArmourQuery q)
        {
            float m = 1f;
            foreach (var rule in active)
            {
                try
                {
                    float r = rule(q);
                    if (float.IsFinite(r) && r > 0f) m *= r;
                }
                catch (Exception e) { Plugin.Verb($"Armour resistance rule failed: {e.Message}"); }
            }
            return m;
        }

        /// <summary>The game's armour material table seen in the last simulation: (index, RHA factor, density).</summary>
        public static IReadOnlyList<(short index, float rhaFactor, float density)> Materials => SimRules.MaterialTable;
    }

    internal enum SimRole { Shell, HeatJet, Fragment, Probe }

    /// <summary>
    /// Per-shell-type rules inside the game's penetration simulation, applied by a native detour on
    /// CompoundStructure.SimulateFragment(sim, index): the step that takes one fragment through the
    /// next block of material and spawns its children (penetrating continuation, deflection, spall).
    ///
    /// Decoded from the step (GameAssembly, 2026-12-14):
    ///   penetration = basePen x profile.apModifier / material.rhaFactor, then scaled by
    ///   cos(obliquity)^(profile.obliquityExponent - 1) (blended by overmatch), compared with the
    ///   line-of-sight thickness;
    ///   a penetrating child is turned away from the plate normal ("denormalised") by
    ///   ComputeNormalizationAngle(obliquity, 30 deg) x (line-of-sight thickness / penetration),
    ///   via Quaternion.AngleAxis inside the step.
    ///
    /// HEAT (shell and jet): obliquity exponent forced to 1 (only line-of-sight thickness counts) and
    /// the penetrating child keeps its parent's direction (no turn).
    /// Capped shells (APC, APC-HE): the turn is mirrored, towards the normal, and a lower obliquity exponent.
    /// APCR: a higher obliquity exponent (slopes count for more).
    /// Special armour: <see cref="ArmourResistance"/> scales material RHA factors for the step.
    /// </summary>
    internal static unsafe class SimRules
    {
        // Context, set by whoever runs a simulation (main thread).
        [ThreadStatic] private static int kindPlusOne;
        [ThreadStatic] internal static SimRole Role;

        internal static int Kind => kindPlusOne - 1;

        /// <summary>The rod being simulated (APDS / APFSDS), and its penetration if fixed (NaN = from the speed).</summary>
        [ThreadStatic] internal static RodSpec Rod;
        [ThreadStatic] internal static float RodTargetMm;

        /// <summary>
        /// The obliquity exponent this ammo type's shell is tested with (the thickest plate it goes
        /// through = penetration x cos(angle)^this), or NaN for the game's own (1.33).
        /// </summary>
        internal static float SlopeExponent(int kind, RodSpec rod = null)
        {
            // Battle and the armour overlay use War Thunder's tables by angle and calibre / thickness (SlopeTable);
            // these are their typical exponents at 40-65 deg, D/T 1, for estimates (AI, quick ratings).
            if (kind == AmmoKinds.APFSDS) return (rod ?? PenSim.RodSpec(kind)).SlopeExponent;
            if (kind == AmmoKinds.APDS) return 1.35f;
            if (AmmoKinds.IsHeat(kind)) return 1f;
            if (AmmoKinds.IsCapped(kind)) return 1.65f;
            if (kind == AmmoKinds.APCR) return 2.2f;
            return 1.5f;
        }

        /// <summary>War Thunder's slope table for a shell of this type (null: APFSDS keeps the rod formula, HEAT line of sight).</summary>
        internal static WtTable SlopeTable(int kind) =>
            kind == AmmoKinds.APFSDS || AmmoKinds.IsHeat(kind) ? null :
            kind == AmmoKinds.APDS ? WtTables.Slope_apds :
            kind == AmmoKinds.APCR ? WtTables.Slope_apcr :
            AmmoKinds.IsCapped(kind) ? WtTables.Slope_apc : WtTables.Slope_ap;

        /// <summary>
        /// The obliquity exponent that makes the game's cos^(e-1) slope rule give War Thunder's table
        /// multiplier M (effective thickness = line of sight x M x cos): e = ln(M) / ln(1 / cos).
        /// </summary>
        internal static float TableExponent(WtTable table, float angleDeg, float calibreOverThickness)
        {
            float cos = MathF.Cos(Math.Clamp(angleDeg, 0f, 89.5f) * MathF.PI / 180f);
            if (angleDeg < 2f || table == null) return 1f;
            float m = Math.Max(1e-3f, table.At(angleDeg, calibreOverThickness));
            return Math.Clamp(MathF.Log(m) / MathF.Log(1f / cos), -2f, 6f);
        }

        /// <summary>Thickest plate (along the normal, mm) this penetration goes through at this angle, by the type's table.</summary>
        internal static float TablePlateMm(int kind, float penMm, float angleDeg, float calibreMm)
        {
            var table = SlopeTable(kind);
            if (table == null) return penMm * MathF.Pow(MathF.Cos(angleDeg * MathF.PI / 180f), SlopeExponent(kind));
            // The multiplier depends on the plate's own thickness: solve t = pen / M(angle, d / t) by iteration.
            float t = Math.Max(0.1f, penMm * MathF.Cos(angleDeg * MathF.PI / 180f));
            for (int i = 0; i < 12; i++)
            {
                float m = Math.Max(1f, table.At(angleDeg, calibreMm / Math.Max(0.1f, t)));
                float next = penMm / m;
                if (Math.Abs(next - t) < 0.05f) { t = next; break; }
                t = 0.5f * (t + next);
            }
            return t;
        }

        // --- the slope rule inside the step: a detour on DamageModelRules.ComputeOvermatchFactor ---------
        // SimulateFragment calls it right before reading the profile's obliquity exponent, with the plate's
        // thickness along the normal and the impact angle (deg). While a shell step with a War Thunder table
        // runs, the detour writes the table's exponent for this plate into the profile and returns 0 (the
        // table already carries the calibre / thickness effect, so the game's own overmatch blend is off).
        [ThreadStatic] private static float* stepExponent;
        [ThreadStatic] private static WtTable stepTable;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate float OvermatchFn(float mass, float speed, float calibre, float rawThickness, float incidence, IntPtr methodInfo);
        private static OvermatchFn overmatchHook, overmatchOriginal;
        private static INativeDetour overmatchDetour;
        private static int loggedTable;

        private static float Overmatch(float mass, float speed, float calibre, float rawThickness, float incidence, IntPtr methodInfo)
        {
            var table = stepTable;
            float* exponent = stepExponent;
            if (table == null || exponent == null) return overmatchOriginal(mass, speed, calibre, rawThickness, incidence, methodInfo);
            float dt = rawThickness > 1e-6f ? calibre / rawThickness : 10f;
            float e = TableExponent(table, incidence, dt);
            *exponent = e;
            if (loggedTable < 12 && Plugin.Verbose.Value)
            {
                loggedTable++;
                Plugin.Logger.LogInfo($"Slope table: calibre {calibre * 1000f:0.#} mm, plate {rawThickness * 1000f:0.#} mm (D/T {dt:0.##}), " +
                                      $"{incidence:0.#} deg -> x{table.At(incidence, dt):0.###} (exponent {e:0.###}); game overmatch " +
                                      $"{overmatchOriginal(mass, speed, calibre, rawThickness, incidence, methodInfo):0.###} not used.");
            }
            return 0f;
        }

        private static void InstallOvermatch()
        {
            IntPtr methodInfo = IntPtr.Zero;
            foreach (var f in typeof(DamageModelRules).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.FieldType == typeof(IntPtr) && f.Name.StartsWith("NativeMethodInfoPtr_ComputeOvermatchFactor_"))
                {
                    methodInfo = (IntPtr)f.GetValue(null);
                    break;
                }
            if (methodInfo == IntPtr.Zero) throw new MissingMethodException("DamageModelRules.ComputeOvermatchFactor");
            IntPtr native = *(IntPtr*)methodInfo;
            overmatchHook = Overmatch;
            overmatchDetour = INativeDetour.CreateAndApply(native, overmatchHook, out overmatchOriginal);
            SlopeTablesInstalled = true;
            Plugin.Verb($"Slope tables hook installed at 0x{native.ToInt64():X}.");
        }

        /// <summary>War Thunder's slope tables apply inside the simulation.</summary>
        internal static bool SlopeTablesInstalled { get; private set; }

        /// <summary>
        /// Sets the shot a simulation runs for. Rods fired in battle pass their registered spec; the
        /// editor previews pass none and get the penetration simulator's rod and penetration.
        /// </summary>
        internal static void Begin(int kind, RodSpec rod = null)
        {
            kindPlusOne = kind + 1;
            Role = SimRole.Shell;
            ApcrSlot.Current = null; // the hit patch sets a battle shell's own core after this
            if (kind == AmmoKinds.APCR && PenSim.Active) ApcrSlot.Current = PenSim.Core(); // the designer's test shot: the threat's core
            Rod = rod;
            RodTargetMm = float.NaN;
            if (rod == null && AmmoKinds.IsRod(kind))
            {
                Rod = PenSim.RodSpec(kind);
                if (PenSim.T.Index == kind && PenSim.T.KineticMm > 0f) RodTargetMm = PenSim.T.KineticMm;
            }
        }

        internal static void End() { kindPlusOne = 0; Role = SimRole.Shell; Rod = null; RodTargetMm = float.NaN; }

        /// <summary>The shot context, to run another simulation in between and put it back.</summary>
        internal static (int kind, SimRole role, RodSpec rod, float target, Penetrator core) Save() => (kindPlusOne, Role, Rod, RodTargetMm, ApcrSlot.Current);

        internal static void Restore((int kind, SimRole role, RodSpec rod, float target, Penetrator core) s)
        {
            kindPlusOne = s.kind; Role = s.role; Rod = s.rod; RodTargetMm = s.target; ApcrSlot.Current = s.core;
        }

        /// <summary>Runs a penetrate callback with this role, restoring the previous one after.</summary>
        internal static Func<PenetratorInfo, IPenetrationSimulation> As(SimRole role, Func<PenetratorInfo, IPenetrationSimulation> penetrate)
        {
            if (penetrate == null) return null;
            return pi =>
            {
                var previous = Role;
                Role = role;
                try { return penetrate(pi); }
                finally { Role = previous; }
            };
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SimulateFragmentFn(IntPtr self, IntPtr sim, short index, IntPtr methodInfo);

        private static SimulateFragmentFn hook, original;
        private static INativeDetour detour;

        // Layout (resolved from the interop field infos at install; defaults from the disassembly).
        private static int simFragments = 0x80, simFragCount = 0x88, simProfiles = 0x40, simMaterials = -1;
        private static int fragSize = 0x50, fDiameter = 0, fMass = 4, fSpeed = 8, fSpawn = 0x10, fDirection = 0x1C, fParent = 0x40, fProfile = 0x47, fFlags = 0x48;
        private static int loggedCore;
        private static int profSize = 24, pObliquityExp = 8, pApModifier = 0xC, pFlags = 0x14, pConstant = 0x12;
        private static int loggedRod;

        /// <summary>The detour is in: per-step rules (and the HEAT jet's distance falloff) run inside the simulation.</summary>
        internal static bool Installed { get; private set; }
        private static int loggedExponent;
        private static int matSize = 16, mRha = 4, mDensity = 8;
        private const int ArrayData = 0x20;
        private const byte ProfileSpall = 2;              // ProjectileFlags.Spall
        private const ushort ChildPenetrated = 0x80;      // set on the penetrating / exiting continuation
        private const ushort ChildDeflectOrEmbed = 0x30;  // Deflected | Embedded
        private const ushort ChildThroughPlate = 0x100;   // with 0x80: the child that went through the plate

        internal static readonly List<(short, float, float)> MaterialTable = new();
        private static int logged;

        internal static void Install()
        {
            try
            {
                ResolveLayout();
                IntPtr methodInfo = IntPtr.Zero;
                foreach (var f in typeof(CompoundStructure).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (f.FieldType == typeof(IntPtr) && f.Name.StartsWith("NativeMethodInfoPtr_SimulateFragment_"))
                    {
                        methodInfo = (IntPtr)f.GetValue(null);
                        break;
                    }
                }
                if (methodInfo == IntPtr.Zero) throw new MissingMethodException("CompoundStructure.SimulateFragment");
                IntPtr native = *(IntPtr*)methodInfo;
                hook = Hook;
                detour = INativeDetour.CreateAndApply(native, hook, out original);
                Installed = true;
                Plugin.Verb($"Penetration rules hook installed at 0x{native.ToInt64():X} (fragment {fragSize} bytes, profile {profSize}, material {matSize}).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Penetration rules unavailable (HEAT angles, capped shells and special armour stay vanilla): {e.Message}");
            }
            try { if (Installed) InstallOvermatch(); }
            catch (Exception e) { Plugin.Logger.LogError($"Slope tables unavailable (slopes use the game's exponent): {e.Message}"); }
        }

        private static int FieldOffset(Type t, string field, int fallback, bool valueType)
        {
            try
            {
                var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (f == null) return fallback;
                int off = (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
                return valueType ? off - 0x10 : off; // value-type field offsets include the boxed object header
            }
            catch { return fallback; }
        }

        private static int ValueSize(Type t, int fallback)
        {
            try
            {
                var cls = (IntPtr)typeof(Il2CppClassPointerStore<>).MakeGenericType(t).GetField("NativeClassPtr").GetValue(null);
                uint align = 0;
                int size = IL2CPP.il2cpp_class_value_size(cls, ref align);
                return size > 0 ? size : fallback;
            }
            catch { return fallback; }
        }

        private static void ResolveLayout()
        {
            var sim = typeof(PenetrationSimulation);
            simFragments = FieldOffset(sim, "fragments", simFragments, false);
            simFragCount = FieldOffset(sim, "fragCount", simFragCount, false);
            simProfiles = FieldOffset(sim, "projectileProfiles", simProfiles, false);
            simMaterials = FieldOffset(sim, "materials", simMaterials, false);

            var frag = typeof(Fragment);
            fragSize = ValueSize(frag, fragSize);
            fDirection = FieldOffset(frag, "direction", fDirection, true);
            fDiameter = FieldOffset(frag, "diameter", fDiameter, true);
            fMass = FieldOffset(frag, "mass", fMass, true);
            fSpeed = FieldOffset(frag, "speed", fSpeed, true);
            fSpawn = FieldOffset(frag, "spawnPoint", fSpawn, true);
            fParent = FieldOffset(frag, "parentIndex", fParent, true);
            fProfile = FieldOffset(frag, "projectileProfileIndex", fProfile, true);
            fFlags = FieldOffset(frag, "flags", fFlags, true);

            var prof = typeof(ProjectileProfile);
            profSize = ValueSize(prof, profSize);
            pObliquityExp = FieldOffset(prof, "obliquityExponent", pObliquityExp, true);
            pApModifier = FieldOffset(prof, "apModifier", pApModifier, true);
            pFlags = FieldOffset(prof, "flags", pFlags, true);
            pConstant = FieldOffset(prof, "penetratorConstant", pConstant, true);

            var mat = typeof(MaterialInfo);
            matSize = ValueSize(mat, matSize);
            mRha = FieldOffset(mat, "rhaFactor", mRha, true);
            mDensity = FieldOffset(mat, "density", mDensity, true);
            Plugin.Verb($"Penetration rules layout: sim fragments 0x{simFragments:X}, count 0x{simFragCount:X}, profiles 0x{simProfiles:X}, " +
                        $"materials 0x{simMaterials:X}; fragment dir 0x{fDirection:X} parent 0x{fParent:X} profile 0x{fProfile:X} flags 0x{fFlags:X}; " +
                        $"profile exponent 0x{pObliquityExp:X} flags 0x{pFlags:X}; material rha 0x{mRha:X}.");
        }

        private static byte* Fragment(IntPtr array, int i) => (byte*)array + ArrayData + (long)i * fragSize;

        /// <summary>The catalogue material of a simulation's material slot (null if unknown or not resolved).</summary>
        internal static ArmourDef MaterialOf(IPenetrationSimulation sim, int index)
        {
            try
            {
                if (sim == null || simMaterials < 0 || index < 0) return null;
                IntPtr s = ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)sim).Pointer;
                if (s == IntPtr.Zero) return null;
                IntPtr materials = *(IntPtr*)((byte*)s + simMaterials);
                if (materials == IntPtr.Zero || index >= *(int*)((byte*)materials + 0x18)) return null;
                byte* m = (byte*)materials + ArrayData + (long)index * matSize;
                return ArmourCatalog.Match(*(float*)(m + mRha), *(float*)(m + mDensity));
            }
            catch { return null; }
        }

        private static void Hook(IntPtr self, IntPtr sim, short index, IntPtr methodInfo)
        {
            int kind = Kind;
            SimRole role = Role;
            if (kind < 0 || sim == IntPtr.Zero || role == SimRole.Probe)
            {
                original(self, sim, index, methodInfo);
                return;
            }

            bool heat = AmmoKinds.IsHeat(kind) && (role == SimRole.Shell || role == SimRole.HeatJet);
            bool capped = AmmoKinds.IsCapped(kind) && role == SimRole.Shell;
            bool apcr = kind == AmmoKinds.APCR && role == SimRole.Shell;
            var rod = AmmoKinds.IsRod(kind) && role == SimRole.Shell ? Rod : null;
            var table = role == SimRole.Shell && SlopeTablesInstalled ? SlopeTable(kind) : null;
            bool composite = ArmourCatalog.Installed || ArmourCatalog.External.Count > 0;
            bool armour = ArmourResistance.Any || composite;
            if (!heat && !capped && !apcr && rod == null && table == null && !armour)
            {
                original(self, sim, index, methodInfo);
                return;
            }

            IntPtr frags = IntPtr.Zero, profiles = IntPtr.Zero, materials = IntPtr.Zero;
            int before = 0, profileIndex = -1;
            bool spall = false;
            Vector3 parentDir = default;
            float* exponent = null, apModifier = null;
            float savedExponent = 0f, savedApModifier = 0f;
            float* savedStepExponent = stepExponent;
            WtTable savedStepTable = stepTable;
            List<(IntPtr at, float value)> savedRha = null;

            try
            {
                frags = *(IntPtr*)((byte*)sim + simFragments);
                profiles = *(IntPtr*)((byte*)sim + simProfiles);
                before = *(int*)((byte*)sim + simFragCount);
                if (frags != IntPtr.Zero && index >= 0 && index < *(int*)((byte*)frags + 0x18))
                {
                    byte* f = Fragment(frags, index);
                    profileIndex = f[fProfile];
                    parentDir = *(Vector3*)(f + fDirection);
                    if (profiles != IntPtr.Zero && profileIndex < *(int*)((byte*)profiles + 0x18))
                    {
                        byte* p = (byte*)profiles + ArrayData + (long)profileIndex * profSize;
                        spall = (p[pFlags] & ProfileSpall) != 0;
                        // HEAT: only the line-of-sight thickness counts (no extra slope effect).
                        if (heat && !spall)
                        {
                            exponent = (float*)(p + pObliquityExp);
                            savedExponent = *exponent;
                            *exponent = 1f;
                            if (loggedExponent++ == 0)
                                Plugin.Verb($"Penetration rules: vanilla obliquity exponent {savedExponent:0.###} -> 1 for HEAT (line of sight only).");
                        }
                        // AP family, capped shells, APCR, APDS: War Thunder's slope table for this plate, set by the
                        // overmatch detour (it knows the plate's thickness and angle); APFSDS keeps its rod formula.
                        else if (table != null && !spall && rod == null)
                        {
                            exponent = (float*)(p + pObliquityExp);
                            savedExponent = *exponent;
                            stepExponent = exponent;
                            stepTable = table;
                        }
                        // APDS / APFSDS: the long-rod model. Its own slope exponent, and the penetration of
                        // the round as fired (fragment 0) set to the long-rod figure; the game's residual
                        // speed after each plate then carries the same ratio through the later plates.
                        else if (rod != null && !spall)
                        {
                            exponent = (float*)(p + pObliquityExp);
                            savedExponent = *exponent;
                            *exponent = rod.SlopeExponent;
                            if (table != null) { stepExponent = exponent; stepTable = table; } // APDS: its table
                            byte* root = Fragment(frags, 0);
                            float v0 = *(float*)(root + fSpeed), d0 = *(float*)(root + fDiameter), m0 = *(float*)(root + fMass);
                            ushort c = *(ushort*)(p + pConstant);
                            float game = GamePen.Mm(d0, m0, v0, c);
                            float want = float.IsNaN(RodTargetMm) ? rod.PenetrationMm(v0) : RodTargetMm;
                            if (game > 0.01f && want > 0f)
                            {
                                apModifier = (float*)(p + pApModifier);
                                savedApModifier = *apModifier;
                                *apModifier *= want / game;
                            }
                            if (loggedRod < 20 && index == 0 && Plugin.Verbose.Value)
                            {
                                loggedRod++;
                                Plugin.Logger.LogInfo($"Penetration rules: {AmmoKinds.Label(kind)} {rod.DiameterM * 1000f:0.#} x {rod.LengthM * 1000f:0} mm at {v0:0} m/s: " +
                                                      $"{want:0} mm (game formula {game:0} mm, constant {c}), slope exponent {rod.SlopeExponent:0.##}.");
                            }
                        }
                        // APCR core (past the first plate, already stripped of its body): it now penetrates with
                        // its own mass and diameter, which the round's constant already counted once (see
                        // ApcrConfig: the constant carries the core-against-round geometry for the first
                        // plate). Take that geometry back out, leaving the core's density bonus.
                        if (apcr && !spall && IsApcrCore(frags, f))
                        {
                            float g = ApcrSlot.CurrentOrConfig.GeometryFactor;
                            if (g > 1e-4f && Math.Abs(g - 1f) > 1e-4f)
                            {
                                apModifier = (float*)(p + pApModifier);
                                savedApModifier = *apModifier;
                                *apModifier /= g;
                            }
                        }
                        // HEAT jet: penetration falls with the distance from the burst to where this step starts
                        // (a plate right at the burst gets the full jet, plates deeper inside get less).
                        if (heat && !spall && role == SimRole.HeatJet && HeatConfig.FalloffPerMetre.Value > 1f)
                        {
                            Vector3 origin = *(Vector3*)(Fragment(frags, 0) + fSpawn);
                            float k = HeatConfig.Falloff(Vector3.Distance(*(Vector3*)(f + fSpawn), origin));
                            if (k < 0.9999f)
                            {
                                apModifier = (float*)(p + pApModifier);
                                savedApModifier = *apModifier;
                                *apModifier *= k;
                            }
                        }
                    }
                }

                if (armour && simMaterials >= 0)
                {
                    materials = *(IntPtr*)((byte*)sim + simMaterials);
                    if (materials != IntPtr.Zero)
                    {
                        int count = *(int*)((byte*)materials + 0x18);
                        string label = AmmoKinds.Label(kind);
                        ShellPart part = spall ? ShellPart.Spall : role == SimRole.HeatJet ? ShellPart.HeatJet :
                                         role == SimRole.Fragment ? ShellPart.Fragment : ShellPart.Shell;
                        NoteMaterials(materials, count);
                        for (int m = 0; m < count; m++)
                        {
                            float* rha = (float*)((byte*)materials + ArrayData + (long)m * matSize + mRha);
                            float mult = ArmourResistance.Any ? ArmourResistance.Multiplier(new ArmourQuery((short)m, *rha, label, part)) : 1f;
                            // Armour materials, by channel: kinetic shells Ke, shaped-charge jets Heat, HE shells,
                            // shell fragments and spall Blast (each over the tech entry's own rhaFactor).
                            if (composite)
                            {
                                float density = *(float*)((byte*)materials + ArrayData + (long)m * matSize + mDensity);
                                var def = ArmourCatalog.Match(*rha, density);
                                if (def != null && def.GameRha > 1e-4f)
                                {
                                    float want = part == ShellPart.Spall || part == ShellPart.Fragment || (kind == AmmoKinds.HE && part == ShellPart.Shell) ? def.Blast
                                               : heat ? def.Heat : def.Ke;
                                    // Tandem main jet: the precursor already set the reactive armour off; only its steel remains.
                                    if (def.Reactive && heat && LauncherWarheads.MainJet) want = 1f;
                                    mult *= want / def.GameRha;
                                }
                            }
                            if (Math.Abs(mult - 1f) < 1e-5f) continue;
                            (savedRha ??= new List<(IntPtr, float)>()).Add(((IntPtr)rha, *rha));
                            *rha *= mult;
                        }
                    }
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration rules: setup failed: {e.Message}"); }

            try { original(self, sim, index, methodInfo); }
            finally
            {
                stepExponent = savedStepExponent;
                stepTable = savedStepTable;
                if (exponent != null) *exponent = savedExponent;
                if (apModifier != null) *apModifier = savedApModifier;
                if (savedRha != null) foreach (var (at, value) in savedRha) *(float*)at = value;
            }

            if ((!heat && !capped && !apcr) || spall || frags == IntPtr.Zero || parentDir.sqrMagnitude < 1e-8f) return;
            try
            {
                frags = *(IntPtr*)((byte*)sim + simFragments); // the array may have grown
                int after = *(int*)((byte*)sim + simFragCount);
                int length = *(int*)((byte*)frags + 0x18);
                bool parentIsCore = apcr && IsApcrCore(frags, Fragment(frags, index));
                for (int j = Math.Max(0, before); j < after && j < length; j++)
                {
                    byte* c = Fragment(frags, j);
                    if (*(short*)(c + fParent) != index || c[fProfile] != profileIndex) continue;
                    ushort flags = *(ushort*)(c + fFlags);
                    if ((flags & ChildPenetrated) == 0 || (flags & ChildDeflectOrEmbed) != 0) continue;
                    if (apcr)
                    {
                        // Only the child that went through the plate (0x100 with 0x80); air continuations keep the whole round.
                        if (!parentIsCore && (flags & ChildThroughPlate) != 0) StripToCore(c);
                        continue;
                    }
                    Vector3* dir = (Vector3*)(c + fDirection);
                    Turn(dir, parentDir.normalized, heat, kind);
                }
            }
            catch (Exception e) { Plugin.Verb($"Penetration rules: child fix failed: {e.Message}"); }
        }

        /// <summary>An APCR fragment that is the bare core: narrower than the round that was fired (fragment 0).</summary>
        private static bool IsApcrCore(IntPtr frags, byte* f)
        {
            float root = *(float*)(Fragment(frags, 0) + fDiameter);
            float d = *(float*)(f + fDiameter);
            return root > 0f && d < root * 0.98f;
        }

        /// <summary>
        /// APCR through its first plate: the light alloy body is stripped off and only the core carries on,
        /// at the speed the whole round came out with. The core's mass and diameter then set its speed
        /// after each later plate (the game divides the energy left by the core plus the plug of armour it
        /// pushes out), its penetration, and the spall it knocks off the back of each plate (volume ~ diameter^3).
        /// </summary>
        private static void StripToCore(byte* c)
        {
            var round = ApcrSlot.CurrentOrConfig;
            float* mass = (float*)(c + fMass);
            float* diameter = (float*)(c + fDiameter);
            float m0 = *mass, d0 = *diameter;
            *mass = m0 * round.CoreShare;
            *diameter = d0 * Math.Clamp(round.CoreDiameter, 0.01f, 1f);
            if (loggedCore < 10 && Plugin.Verbose.Value)
            {
                loggedCore++;
                Plugin.Logger.LogInfo($"Penetration rules: APCR body stripped at the plate; core carries on at {*(float*)(c + fSpeed):0} m/s " +
                                      $"({m0:0.##} kg, {d0 * 1000f:0} mm -> {*mass:0.##} kg, {*diameter * 1000f:0} mm).");
            }
        }

        /// <summary>Undoes (HEAT) or mirrors (capped) the step's turn of a penetrating child.</summary>
        private static void Turn(Vector3* dir, Vector3 parent, bool heat, int kind)
        {
            Vector3 child = *dir;
            float speedScale = child.magnitude; // directions are unit vectors; keep whatever length it had
            if (speedScale < 1e-6f) return;
            Vector3 c = child / speedScale;
            float cos = Mathf.Clamp(Vector3.Dot(c, parent), -1f, 1f);
            if (cos > 0.999999f) return; // not turned
            float turned = Mathf.Acos(cos) * Mathf.Rad2Deg;
            Vector3 result;
            if (heat) result = parent;
            else
            {
                // Rotate the parent direction by -s x angle in the plane of the vanilla turn.
                float s = CapConfig.NormalizationStrength?.Value ?? 1f;
                Vector3 e = (c - parent * cos).normalized;
                float a = s * Mathf.Acos(cos);
                result = (parent * Mathf.Cos(a) - e * Mathf.Sin(a)).normalized;
            }
            *dir = result * speedScale;
            if (logged < 40 && Plugin.Verbose.Value)
            {
                logged++;
                Plugin.Logger.LogInfo(heat
                    ? $"Penetration rules: HEAT path inside armour kept straight (vanilla turned it {turned:0.##} deg)."
                    : $"Penetration rules: {AmmoKinds.Label(kind)} cap turned the shell {Vector3.Angle(parent, result):0.##} deg towards the plate normal " +
                      $"(uncapped would turn {turned:0.##} deg away).");
            }
        }

        private static IntPtr notedMaterials;

        private static void NoteMaterials(IntPtr materials, int count)
        {
            if (materials == notedMaterials) return;
            notedMaterials = materials;
            lock (MaterialTable)
            {
                MaterialTable.Clear();
                var sb = new System.Text.StringBuilder();
                for (int m = 0; m < count; m++)
                {
                    byte* at = (byte*)materials + ArrayData + (long)m * matSize;
                    float rha = *(float*)(at + mRha), density = *(float*)(at + mDensity);
                    MaterialTable.Add(((short)m, rha, density));
                    sb.Append($" [{m}] rha {rha:0.###} density {density:0}");
                }
                Plugin.Verb($"Armour materials ({count}):{sb}");
            }
        }
    }
}
