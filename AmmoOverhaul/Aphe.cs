using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace AmmoOverhaul
{
    /// <summary>
    /// Which generated projectile types are APHE.
    ///
    /// The game already has the plumbing: a cannon's ShellSlotBlueprint holds a list of generated
    /// projectiles (vanilla only creates AP now, older vanilla saves also carried an "AP + HE"
    /// entry), and every ammo rack stores the GUID of the entry it holds (AmmoRackBlueprint.ShellTypeGuid).
    /// We make sure every shell slot has an APHE entry next to the AP one and let racks pick it.
    ///
    /// At runtime the HE function is removed from the APHE projectile, so it behaves exactly like
    /// vanilla AP; ApheDetonation adds the delayed fuze on top.
    /// </summary>
    internal static class ApheShells
    {
        private static readonly HashSet<string> apheGuids = new(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<int, ApheType> TypesById = new();

        internal sealed class ApheType
        {
            public string Name;
            public float Mass;      // kg, mass multiplier applied
            public float Diameter;  // m
        }

        internal static bool IsApheGuid(string guid) => guid != null && apheGuids.Contains(guid);

        internal static bool IsApheGuid(Il2CppSystem.Guid guid)
        {
            try { return IsApheGuid(guid.ToString()); } catch { return false; }
        }

        internal static bool IsApheTypeId(int id) => TypesById.ContainsKey(id);

        internal static bool HasHe(IEnumerable<ProjectileFunctionDefinition> defs, out bool hasAp)
        {
            bool he = false;
            hasAp = false;
            foreach (var d in defs)
            {
                if (d == null) continue;
                if (d.TryCast<HighExplosiveProjectileFunctionDefinition>() != null) he = true;
                else if (d.TryCast<ArmouredPiercingProjectileFunctionDefinition>() != null) hasAp = true;
            }
            return he;
        }

        internal static bool IsAphe(ShellBlueprint shell)
        {
            try
            {
                // Any entry of another known type is not APHE, whatever its functions (APC-HE and APCBC-HE carry the
                // same AP + HE functions; APCBC-HE taken for APHE left new cannons without a real APHE entry).
                if (shell != null && (LauncherWarheads.IsTandemGuid(shell.ProjectileTypeGuid)
                                      || AmmoKinds.OfGuid(shell.ProjectileTypeGuid) is int k && k != AmmoKinds.AP && k != AmmoKinds.APHE))
                    return false;
            }
            catch { }
            var defs = shell?.functionDefinitions;
            if (defs == null) return false;
            return HasHe(defs, out bool ap) && ap;
        }

        /// <summary>Deterministic APHE GUID derived from the AP entry, so saves stay stable.</summary>
        private static string DeriveGuid(string apGuid)
        {
            using var md5 = MD5.Create();
            var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes("AmmoOverhaul.APHE:" + apGuid.ToLowerInvariant()));
            bytes[7] = (byte)((bytes[7] & 0x0F) | 0x40); // RFC 4122 version 4 layout
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes).ToString();
        }

        /// <summary>Adds an APHE entry to the shell slot if it has none. Returns the APHE entry.</summary>
        internal static ShellBlueprint EnsureAphe(ShellSlotBlueprint slot)
        {
            if (slot == null) return null;
            HeShells.EnsureHe(slot);
            HeatShells.EnsureHeat(slot);
            CappedShells.Ensure(slot);
            ApcrShells.Ensure(slot);
            RodShells.Ensure(slot);
            LauncherWarheads.EnsureTandem(slot);
            NeckedCase.Note(slot);
            try
            {
                var list = slot.generatedProjectileBlueprint;
                if (list == null || list.Length == 0) return null;

                foreach (var entry in list)
                {
                    if (entry != null && IsAphe(entry))
                    {
                        apheGuids.Add(entry.ProjectileTypeGuid.ToString());
                        return entry;
                    }
                }

                ShellBlueprint ap = list[0];
                if (ap == null) return null;

                ushort penetratorConstant = 1800;
                foreach (var d in ap.functionDefinitions)
                {
                    var apDef = d?.TryCast<ArmouredPiercingProjectileFunctionDefinition>();
                    if (apDef != null) { penetratorConstant = apDef.PenetratorConstant; break; }
                }

                // The stored HE values only mark the entry as APHE (same format as old vanilla saves);
                // the real filler and power are computed from the current config at detonation.
                var defs = ShellSlotBlueprint.CreateAPHEShellFunctionDefinitions(
                    penetratorConstant, ApheConfig.FuzeDelayMs.Value / 1000f, 0f, slot.PropellantLength);

                string guid = DeriveGuid(ap.ProjectileTypeGuid.ToString());
                var aphe = new ShellBlueprint(Il2CppSystem.Guid.Parse(guid), defs);

                var grown = new Il2CppReferenceArray<ShellBlueprint>(list.Length + 1);
                for (int i = 0; i < list.Length; i++) grown[i] = list[i];
                grown[list.Length] = aphe;
                slot.generatedProjectileBlueprint = grown;

                apheGuids.Add(guid);
                Plugin.Verb($"Added APHE shell {guid} to {slot.Diameter} mm shell slot.");
                NeckedCase.Note(slot);
                return aphe;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Could not add APHE to shell slot: {e}");
                return null;
            }
        }

        internal static ShellBlueprint FindEntry(ShellSlotBlueprint slot, bool aphe) =>
            AmmoKinds.Entry(slot, aphe ? AmmoKinds.APHE : AmmoKinds.AP);
    }

    /// <summary>
    /// When the game registers the APHE projectile type for a battle: apply the mass multiplier and
    /// strip the vanilla HE function (it would detonate on any contact). Detonation is ours.
    /// </summary>
    [HarmonyPatch(typeof(ProjectileTypeRegister), nameof(ProjectileTypeRegister.Create))]
    internal static class ApheRegisterPatch
    {
        [ThreadStatic] private static RodShells.RodType pendingRod;

        private static void Prefix(string name, Il2CppSystem.Guid guid, ref float mass, ref float diameter, ref float length,
            ref Il2CppGeneric.IReadOnlyList<ProjectileFunctionDefinition> functionDefs, out int __state)
        {
            __state = AmmoKinds.AP;
            pendingRod = null;
            try
            {
                if (functionDefs == null) return;
                int count = new Il2CppGeneric.IReadOnlyCollection<ProjectileFunctionDefinition>(functionDefs.Pointer).Count;
                var defs = new List<ProjectileFunctionDefinition>(count);
                for (int i = 0; i < count; i++) defs.Add(functionDefs[i]);

                int rodKind = RodShells.KindOfGuid(guid);
                if (AmmoKinds.IsRod(rodKind))
                {
                    // APDS / APFSDS: the rod itself flies (sub-calibre diameter, its own mass and length);
                    // penetration is the long-rod model, applied in the simulation (SimRules).
                    var slot = RodShells.SlotOfGuid(guid);
                    var spec = RodData.Spec(slot, rodKind);
                    float apMass = mass;
                    try { if (slot != null && slot.ProjectileMass > 0f) apMass = slot.ProjectileMass; } catch { }
                    float before = mass, beforeD = diameter;
                    mass = spec.FlightMassKg;
                    diameter = spec.DiameterM;
                    length = spec.ProjectileLengthM;
                    pendingRod = new RodShells.RodType { Kind = rodKind, Spec = spec, ApMassKg = apMass };
                    __state = rodKind;
                    Plugin.Verb($"Registering {AmmoKinds.Label(rodKind)} projectile '{name}' ({guid}): {spec}; mass {before:0.###} -> {mass:0.###} kg, " +
                                $"diameter {beforeD * 1000f:0} -> {diameter * 1000f:0.#} mm, muzzle velocity x{spec.VelocityMultiplier(apMass):0.###}.");
                    return;
                }

                // Projectile length (ShellLength): mass in proportion, before the type's own multipliers.
                float lengthFactor = ShellLength.FactorOfGuid(guid);
                if (Math.Abs(lengthFactor - 1f) >= 1e-4f)
                {
                    Plugin.Verb($"Registering '{name}' ({guid}): projectile length x{lengthFactor:0.###}, mass {mass:0.###} -> {mass * lengthFactor:0.###} kg.");
                    mass *= lengthFactor;
                }

                if (!ApheShells.HasHe(defs, out bool hasAp))
                {
                    if (hasAp && ApcrShells.IsApcrGuid(guid))
                    {
                        // APCR: light round (mass from its materials); the core sets the constant (KineticRule).
                        float plain = mass;
                        mass = plain * AmmoKinds.MassMultiplier(AmmoKinds.APCR);
                        var apcrSlot = NeckedCase.SlotOfGuid(guid);
                        float apcrScale = KineticRule.Scale(AmmoKinds.APCR, diameter * 1000f, mass, 0f, apcrSlot);
                        functionDefs = ApBuff.Apply(name, defs, c => KineticRule.Constant(c, apcrScale), $"APCR core rule, constant x{apcrScale:0.###}") ?? functionDefs;
                        __state = AmmoKinds.APCR;
                        Plugin.Verb($"Registering APCR projectile '{name}' ({guid}): mass {plain:0.###} -> {mass:0.###} kg " +
                                    $"(core {ApcrSlot.Of(apcrSlot).CoreShare * 100f:0}% of it), muzzle velocity x{AmmoKinds.VelocityMultiplier(AmmoKinds.APCR):0.###}.");
                        return;
                    }
                    if (hasAp)
                    {
                        int apKind = CappedShells.IsApcbcGuid(guid) ? AmmoKinds.APCBC : CappedShells.IsApcGuid(guid) ? AmmoKinds.APC : AmmoKinds.AP;
                        float apMass = mass * AmmoKinds.MassMultiplier(apKind);
                        float apScale = KineticRule.Scale(apKind, diameter * 1000f, apMass, 0f);
                        functionDefs = ApBuff.Apply(name, defs, c => KineticRule.Constant(c, apScale),
                            $"{AmmoKinds.Label(apKind)} de Marre K {KineticRule.K(apKind):0.##}, constant x{apScale:0.###}") ?? functionDefs;
                    }
                    if (hasAp && CappedShells.IsApcbcGuid(guid))
                    {
                        // APCBC: APC under a pointed ballistic cap (a little heavier, much less drag).
                        float plain = mass;
                        mass = plain * AmmoKinds.MassMultiplier(AmmoKinds.APCBC);
                        __state = AmmoKinds.APCBC;
                        Plugin.Verb($"Registering APCBC projectile '{name}' ({guid}): mass {plain:0.###} -> {mass:0.###} kg, " +
                                    $"muzzle velocity x{AmmoKinds.VelocityMultiplier(AmmoKinds.APCBC):0.###}.");
                    }
                    if (hasAp && CappedShells.IsApcGuid(guid))
                    {
                        // APC: plain AP (same buff) with the cap's extra mass.
                        float plain = mass;
                        mass = plain * AmmoKinds.MassMultiplier(AmmoKinds.APC);
                        __state = AmmoKinds.APC;
                        Plugin.Verb($"Registering APC projectile '{name}' ({guid}): mass {plain:0.###} -> {mass:0.###} kg, " +
                                    $"muzzle velocity x{AmmoKinds.VelocityMultiplier(AmmoKinds.APC):0.###}.");
                    }
                    return;
                }
                if (!hasAp) return;

                int kind = rodKind == AmmoKinds.HEATFS ? AmmoKinds.HEATFS :
                           HeShells.IsHeGuid(guid) ? AmmoKinds.HE : HeatShells.IsHeatGuid(guid) || LauncherWarheads.IsTandemGuid(guid) ? AmmoKinds.HEAT :
                           CappedShells.IsApcHeGuid(guid) ? AmmoKinds.APCHE : CappedShells.IsApcbcHeGuid(guid) ? AmmoKinds.APCBCHE : AmmoKinds.APHE;
                var warhead = AmmoKinds.WarheadOf(kind);
                float vanilla = mass;
                mass = vanilla * AmmoKinds.MassMultiplier(kind);

                // APHE, APC-HE, APCBC-HE: de Marre K and the filler's penetration loss (KineticRule) in the constant.
                // The filler share is the type's default (the Filler % setting is applied per shell, not here).
                bool explosiveAp = kind == AmmoKinds.APHE || kind == AmmoKinds.APCHE || kind == AmmoKinds.APCBCHE;
                float frac = 0f, heScale = 1f;
                if (explosiveAp)
                {
                    float m0 = vanilla / Math.Max(1e-4f, lengthFactor) * AmmoKinds.MassMultiplier(kind); // usual length
                    frac = warhead.FillerKg(m0, diameter) * Math.Max(1e-4f, lengthFactor) / Math.Max(1e-4f, mass);
                    heScale = KineticRule.Scale(kind, diameter * 1000f, mass, frac);
                }
                var kept = new Il2CppGeneric.List<ProjectileFunctionDefinition>();
                foreach (var d in defs)
                {
                    if (d == null || d.TryCast<HighExplosiveProjectileFunctionDefinition>() != null) continue;
                    var apDef = explosiveAp ? d.TryCast<ArmouredPiercingProjectileFunctionDefinition>() : null;
                    if (apDef != null)
                    {
                        ushort before = apDef.PenetratorConstant, after = KineticRule.Constant(before, heScale);
                        kept.Add(new ArmouredPiercingProjectileFunctionDefinition(after));
                        Plugin.Verb($"{AmmoKinds.Label(kind)} projectile '{name}': penetrator constant {before} -> {after} " +
                                    $"(de Marre K {KineticRule.K(kind):0.##}, filler {frac * 100f:0.##}% of the mass -> x{KineticRule.Efficiency(frac):0.###}).");
                        continue;
                    }
                    kept.Add(d);
                }
                functionDefs = new Il2CppGeneric.IReadOnlyList<ProjectileFunctionDefinition>(kept.Pointer);
                __state = kind;
                Plugin.Verb($"Registering {warhead.Label} projectile '{name}' ({guid}): mass {vanilla:0.###} -> {mass:0.###} kg, " +
                            $"filler {warhead.FillerKg(mass, diameter) * 1000f:0.##} g" +
                            (AmmoKinds.IsHeat(kind) ? $", jet penetration {HeatSlot.PenetrationMm(NeckedCase.SlotOfGuid(guid), kind, diameter):0} mm." : "."));
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"APHE registration patch failed: {e}");
            }
        }

        private static void Postfix(IProjectileType __result, string name, Il2CppSystem.Guid guid, float mass, float diameter, int __state)
        {
            if (__result != null)
            {
                NeckedCase.NoteType(__result.ID.Value, guid);
                ShellLength.NoteType(__result.ID.Value, guid);
                try
                {
                    var slot = NeckedCase.SlotOfGuid(guid);
                    if (__state == AmmoKinds.APCR) ApcrSlot.NoteType(__result.ID.Value, slot);
                    if (AmmoKinds.IsHeat(__state)) HeatSlot.NoteType(__result.ID.Value, __state, slot);
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Shell slot settings for type {__result.ID.Value}: {e.Message}"); }
            }
            if (__state == AmmoKinds.AP || __result == null) return;
            try
            {
                var info = new ApheShells.ApheType { Name = name, Mass = mass, Diameter = diameter };
                if (AmmoKinds.IsRod(__state))
                {
                    var rod = pendingRod;
                    pendingRod = null;
                    if (rod == null) return;
                    RodShells.ById[__result.ID.Value] = rod;
                    // Drag: deceleration = k v^2 d / m (design section 3), matched to the game's drag at 1500 m/s.
                    var def = new ProjectileDefinition(__result.Pointer);
                    float before = def.dragConstant;
                    float f = 0f;
                    try { f = def.CalculateDragForce(1500f); } catch { }
                    float want = Math.Max(0f, RodConfig.DragK.Value) * 1500f * 1500f * rod.Spec.DiameterM;
                    if (f > 1e-6f && want > 0f) def.dragConstant = before * want / f;
                    Plugin.Verb($"{AmmoKinds.Label(__state)} projectile '{name}': drag constant {before:0.#####} -> {def.dragConstant:0.#####} " +
                                $"(game drag at 1500 m/s {f:0.#} N -> {want:0.#} N).");
                    return;
                }
                if (__state == AmmoKinds.HEATFS) { RodShells.HeatFsById[__result.ID.Value] = info; return; }
                if (__state == AmmoKinds.HE) HeShells.TypesById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.HEAT) HeatShells.TypesById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.APC) CappedShells.ApcById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.APCHE) CappedShells.ApcHeById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.APCBC) CappedShells.ApcbcById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.APCBCHE) CappedShells.ApcbcHeById[__result.ID.Value] = info;
                else if (__state == AmmoKinds.APCR)
                {
                    ApcrShells.ById[__result.ID.Value] = info;
                    // Harsher falloff with range: more drag (deceleration = drag / mass, and the mass is already low).
                    var def = new ProjectileDefinition(__result.Pointer);
                    float before = def.dragConstant;
                    def.dragConstant = before * ApcrConfig.Drag;
                    Plugin.Verb($"APCR projectile '{name}': drag constant {before:0.#####} -> {def.dragConstant:0.#####}.");
                }
                else ApheShells.TypesById[__result.ID.Value] = info;
                // Capped shells: the nose shape sets the drag (blunt cap more, ballistic cap less than a pointed shot).
                if (AmmoKinds.IsCapped(__state))
                {
                    var def = new ProjectileDefinition(__result.Pointer);
                    float before = def.dragConstant;
                    def.dragConstant = before * CapConfig.Drag(__state);
                    Plugin.Verb($"{AmmoKinds.Label(__state)} projectile '{name}': drag constant {before:0.#####} -> {def.dragConstant:0.#####} (x{CapConfig.Drag(__state):0.##}).");
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"APHE registration bookkeeping failed: {e}");
            }
        }
    }

    /// <summary>The detonation itself, shared by battles and the editor's armour overlay.</summary>
    internal static class ApheDetonation
    {
        internal struct Plan
        {
            public bool Armed;
            public float ArmourMm;
            public Vector3 Point;
            public Vector3 Direction;
            public float Speed;
            public float TravelAfterArming;
            public string Note;
            /// <summary>Where the burst was, for the live feed: "on the armour", "inside" or "after exiting".</summary>
            public string Where;
            /// <summary>Fragment indices of the original penetrator path, in order.</summary>
            public List<int> PathFragments;
            /// <summary>Index into PathFragments of the segment the shell detonated in; -1 = no cut needed.</summary>
            public int CutSegment;
            /// <summary>How far along the cut segment the shell detonated (0..1).</summary>
            public float CutFraction;
        }

        private struct Segment
        {
            public Vector3 Start, End, Dir;
            public float Length, Speed;
            public PenetrationFragmentFlag Flags;
            public int Index;
        }

        private static int detailedLogs;
        /// <summary>Set for live hits so their path is always logged (the editor overlay calls Analyse every frame).</summary>
        [ThreadStatic] internal static bool LogPath;

        /// <summary>
        /// Walks the original penetrator's path through the simulation. Armour is counted from the
        /// path inside material (and any gap between consecutive penetrator segments, which is
        /// material the simulation stepped over). Once the arming thickness is reached the fuze
        /// starts; the shell then travels speed x delay further along its path before detonating.
        /// </summary>
        internal static Plan Analyse(IPenetrationSimulation sim, Vector3 fallbackDir, float fallbackSpeed, Warhead w = null)
        {
            w ??= Warhead.Aphe;
            float armingMm = w.ArmingMm(), delayMs = w.DelayMs();
            var plan = new Plan { Direction = fallbackDir.normalized, Speed = fallbackSpeed, CutSegment = -1, PathFragments = new List<int>() };
            var segments = new List<Segment>();
            int n = sim.FragmentCount;
            bool log = Plugin.Verbose.Value && (LogPath || detailedLogs < 6);
            var sb = log ? new StringBuilder($"{w.Label} path:") : null;

            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                var flags = f.Flags;
                if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;

                var start = sim.SimToWorldSpacePoint(f.SpawnPoint);
                var end = sim.SimToWorldSpacePoint(f.SpawnPoint + f.Direction * f.TravelDistance);
                var dir = sim.SimToWorldSpaceDirection(f.Direction);
                if (dir.sqrMagnitude < 1e-8f) dir = end - start;
                var seg = new Segment
                {
                    Start = start,
                    End = end,
                    Dir = dir.normalized,
                    Length = Vector3.Distance(start, end),
                    Speed = f.Speed,
                    Flags = flags,
                    Index = i,
                };
                segments.Add(seg);
                plan.PathFragments.Add(i);
                sb?.Append($" [{i}: {flags}, {seg.Length * 1000f:0.#} mm, {seg.Speed:0} m/s]");
            }
            if (sb != null) { detailedLogs++; Plugin.Verb(sb.ToString()); }

            if (segments.Count == 0) { plan.Note = "no penetrator path"; return plan; }

            float threshold = Math.Max(0.0001f, armingMm / 1000f); // metres
            float armour = 0f;
            int armedSeg = -1;
            Vector3 armPoint = default;

            for (int s = 0; s < segments.Count && armedSeg < 0; s++)
            {
                var seg = segments[s];
                if (s > 0)
                {
                    float gap = Vector3.Distance(segments[s - 1].End, seg.Start);
                    if (gap > 1e-4f)
                    {
                        armour += gap;
                        if (armour >= threshold) { armedSeg = s; armPoint = seg.Start; break; }
                    }
                }
                if ((seg.Flags & PenetrationFragmentFlag.InMaterial) != 0)
                {
                    if (armour + seg.Length >= threshold)
                    {
                        armedSeg = s;
                        armPoint = seg.Start + seg.Dir * (threshold - armour);
                        armour = threshold;
                        break;
                    }
                    armour += seg.Length;
                }
            }

            // Total armour on the path, for reporting.
            float total = 0f;
            for (int s = 0; s < segments.Count; s++)
            {
                if (s > 0) { float gap = Vector3.Distance(segments[s - 1].End, segments[s].Start); if (gap > 1e-4f) total += gap; }
                if ((segments[s].Flags & PenetrationFragmentFlag.InMaterial) != 0) total += segments[s].Length;
            }
            plan.ArmourMm = total * 1000f;

            if (armedSeg < 0)
            {
                plan.Note = $"dud: {plan.ArmourMm:0.#} mm < {armingMm:0.#} mm arming thickness";
                return plan;
            }

            float speed = segments[armedSeg].Speed > 1f ? segments[armedSeg].Speed : fallbackSpeed;
            float remaining = Math.Max(0f, speed * delayMs / 1000f);
            plan.TravelAfterArming = remaining;

            Vector3 point = armPoint;
            Vector3 dirOut = segments[armedSeg].Dir;
            float speedOut = speed;
            bool placed = false, leftModel = false;
            for (int s = armedSeg; s < segments.Count; s++)
            {
                var seg = segments[s];
                Vector3 from = s == armedSeg ? armPoint : seg.Start;
                float len = Vector3.Distance(from, seg.End);
                dirOut = seg.Dir;
                if (seg.Speed > 1f) speedOut = seg.Speed;
                // The segment that leaves the vehicle has no end (NaN length): the shell is outside.
                if (!float.IsFinite(len) && (seg.Flags & PenetrationFragmentFlag.InMaterial) == 0)
                {
                    point = from + seg.Dir * remaining;
                    leftModel = true;
                    break;
                }
                if (remaining <= len)
                {
                    point = from + seg.Dir * remaining;
                    placed = true;
                    plan.CutSegment = s;
                    float full = Vector3.Distance(seg.Start, seg.End);
                    plan.CutFraction = full > 1e-6f ? Math.Clamp(Vector3.Distance(seg.Start, point) / full, 0f, 1f) : 0f;
                    break;
                }
                remaining -= len;
                point = seg.End;
            }

            // The game flags the last segment ModelExit even when the shell stopped inside the armour
            // (InMaterial, 0 m/s). Only a shell still moving, and not ending inside a plate it failed to
            // penetrate, really left the vehicle.
            var last = segments[segments.Count - 1];
            bool endsInArmour = (last.Flags & PenetrationFragmentFlag.InMaterial) != 0
                                && (last.Flags & PenetrationFragmentFlag.Penetrated) == 0;
            bool exited = (last.Flags & PenetrationFragmentFlag.ModelExit) != 0
                          && !endsInArmour
                          && last.Speed > 1f;
            exited |= leftModel;
            if (!placed && exited && !leftModel && float.IsFinite(last.End.x))
                point = last.End + last.Dir * remaining; // left the vehicle before the fuze fired

            bool stopped = !placed && !exited;

            // Fragments and blast must start in air. A fragment simulated from inside a plate sees the
            // armour inverted (air as steel, steel as air) and passes straight through real armour.
            const float faceOffset = 0.003f;
            string moved = null;
            // The first plate the shell met: bursting at its entry face, or stuck in it, is outside the vehicle.
            int outerFirst = -1;
            for (int s = 0; s < segments.Count; s++) if (IsArmour(segments[s])) { FindBlock(segments, s, out outerFirst, out _); break; }
            plan.Where = exited && !placed ? "after exiting" : "inside";
            if (placed && IsArmour(segments[plan.CutSegment]))
            {
                int s = plan.CutSegment;
                FindBlock(segments, s, out int first, out int lastSeg);
                var entry = segments[first].Start;
                var exit = segments[lastSeg].End;
                bool through = lastSeg < segments.Count - 1 || (segments[lastSeg].Flags & PenetrationFragmentFlag.Penetrated) != 0;
                bool exitBurst;
                if (w.BurstBehindPenetratedPlate)
                {
                    // Contact fuze: behind the plate only if the shell really came out of it still moving.
                    bool penetrated = (segments[lastSeg].Flags & PenetrationFragmentFlag.Penetrated) != 0;
                    bool movingAfter = lastSeg < segments.Count - 1 && segments[lastSeg + 1].Speed > 1f;
                    exitBurst = penetrated || movingAfter;
                }
                else exitBurst = through && Vector3.Distance(point, exit) < Vector3.Distance(point, entry);
                if (exitBurst)
                {
                    point = exit + segments[lastSeg].Dir * faceOffset;
                    moved = "inside armour, moved to the plate's exit face";
                }
                else
                {
                    point = entry - segments[first].Dir * faceOffset;
                    moved = "inside armour, moved back to the plate's entry face";
                    if (first == outerFirst) plan.Where = "on the armour";
                    // The shell never went into this plate: nothing it would have done from the plate's first
                    // piece on happens (a plate is several pieces where meshes overlap, and a module set against
                    // the inside wall can reach into them).
                    plan.CutSegment = s = first;
                }
                var cutSeg = segments[s];
                float full = Vector3.Distance(cutSeg.Start, cutSeg.End);
                plan.CutFraction = full > 1e-6f ? Math.Clamp(Vector3.Dot(point - cutSeg.Start, cutSeg.Dir) / full, 0f, 1f) : 0f;
            }
            else if (stopped && IsArmour(last))
            {
                FindBlock(segments, segments.Count - 1, out int first, out _);
                point = segments[first].Start - segments[first].Dir * faceOffset;
                moved = "stopped in armour, detonated at the plate's entry face";
                if (first == outerFirst) plan.Where = "on the armour";
                // Burst on the face: the body's own hits inside the plate (and anything thrown from them) are removed.
                plan.CutSegment = first;
                plan.CutFraction = 0f;
            }
            if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
            {
                plan.Note = "detonation point could not be resolved";
                return plan; // not armed: no fragments rather than fragments from nowhere
            }
            plan.Armed = true;
            plan.Point = point;
            plan.Direction = dirOut;
            plan.Speed = stopped ? 0f : speedOut;
            plan.Note = stopped
                ? $"armed after {armingMm:0.#} mm, shell stopped before the fuze fired - detonated where it stopped"
                : (!placed ? "armed, but the shell left the vehicle before detonating"
                           : $"armed after {armingMm:0.#} mm, detonated {plan.TravelAfterArming:0.00} m later");
            if (moved != null) plan.Note += $" ({moved})";
            return plan;
        }

        private static bool IsArmour(Segment s) =>
            (s.Flags & PenetrationFragmentFlag.InMaterial) != 0 && float.IsFinite(s.Length);

        /// <summary>The run of touching in-material segments (one plate, or plates stacked face to face) around index s.</summary>
        private static void FindBlock(List<Segment> segments, int s, out int first, out int last)
        {
            first = last = s;
            // An ERA tile is its own block: a tile laid on the hull touches it, but the shell meets the tile first and
            // its fuze fires there, not on the far side of the hull.
            bool era = InEra(segments[s]);
            while (first > 0 && IsArmour(segments[first - 1]) && Vector3.Distance(segments[first - 1].End, segments[first].Start) < 0.002f
                   && InEra(segments[first - 1]) == era) first--;
            while (last < segments.Count - 1 && IsArmour(segments[last + 1]) && Vector3.Distance(segments[last].End, segments[last + 1].Start) < 0.002f
                   && InEra(segments[last + 1]) == era) last++;
        }

        private static bool InEra(Segment s) => ModuleOverhaulLink.InEraTile((s.Start + s.End) * 0.5f);

        /// <summary>
        /// Fragment penetrators for a detonation. Burst speed follows the Gurney equation for the
        /// filler/body mass ratio; fragments also carry the shell's residual velocity.
        /// </summary>

        /// <summary>
        /// Runs one fragment through the structure. With an air falloff (HE), the fragment is traced
        /// once to find how far it flies before its first hit, then traced again with its speed cut
        /// so its penetration is halved every FragmentHalfDistanceM metres of that flight
        /// (penetration grows with speed^1.43, so speed x exp(-ln2 x d / (1.43 x half))).
        /// </summary>
        internal static IPenetrationSimulation TraceFragment(IDamageModelStructure structure, PenetratorInfo info, Warhead w, out float airM) =>
            TraceFragment(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), info, w, out airM);

        internal static IPenetrationSimulation TraceFragment(Func<PenetratorInfo, IPenetrationSimulation> penetrate, PenetratorInfo info, Warhead w, out float airM)
        {
            airM = -1f;
            penetrate = SimRules.As(SimRole.Fragment, penetrate); // burst fragments: vanilla sim rules
            var sim = penetrate(info);
            float half = w?.FragmentHalfDistanceM?.Invoke() ?? 0f;
            if (sim == null || !sim.Hit || half <= 0f) return sim;
            airM = FirstHitDistance(sim, info.Position);
            if (airM <= 0.001f) return sim;
            float k = MathF.Exp(-MathF.Log(2f) * airM / (1.43f * half));
            var velocity = info.Velocity * k;
            if (velocity.sqrMagnitude < 1f) return null; // spent before it got there
            var slowed = new PenetratorInfo(info.Mass, info.Diameter, info.Density, info.MaxNormalizationAngle,
                info.PenetratorConstant, info.Position, velocity);
            return penetrate(slowed) ?? sim;
        }

        /// <summary>Air distance (m) from the burst to the first material the fragment entered; -1 if none.</summary>
        private static float FirstHitDistance(IPenetrationSimulation sim, Vector3 origin)
        {
            int n = sim.FragmentCount;
            for (int i = 0; i < n; i++)
            {
                var f = SimInterop.GetFragment(sim, i);
                if (f == null) break;
                if ((f.Flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;
                if ((f.Flags & PenetrationFragmentFlag.InMaterial) == 0) continue;
                return Vector3.Distance(origin, sim.SimToWorldSpacePoint(f.SpawnPoint));
            }
            return -1f;
        }

        /// <summary>APHE, APC-HE and APCBC-HE: the solid nose ahead of the filler cavity carries on as one piece.</summary>
        internal static bool HasSlug(int kind) => AmmoKinds.Base(kind) == AmmoKinds.APHE;

        /// <summary>
        /// The slug's share of the shell's mass. The cavity sits in the rear half, so the nose is a little over a
        /// third of a shell with a token filler (38%), and gives up three times the filler's own share as the cavity
        /// grows forward (filler is about a fifth as dense as steel, and the cavity takes wall with it):
        /// 1% filler 35%, 3% 29%, 5% 23%, never under 15%.
        /// </summary>
        internal static float SlugFraction(float fillerKg, float massKg) =>
            massKg > 0f ? Math.Clamp(0.38f - 3f * Math.Max(0f, fillerKg) / massKg, 0.15f, 0.38f) : 0f;

        /// <summary>A blunt lump, base first as often as not: it penetrates 0.6 times what a shell of its mass and speed would.</summary>
        internal const float SlugPenetration = 0.6f;

        /// <summary>
        /// The slug as a penetrator: full calibre, the shell's speed and direction at the burst, from the burst
        /// point. False when the shell had stopped (there is nothing to carry it on).
        /// </summary>
        internal static bool Slug(Plan plan, float massKg, float fillerKg, float calibreM, ushort shellConstant, out PenetratorInfo info)
        {
            info = default;
            float slugKg = massKg * SlugFraction(fillerKg, massKg);
            if (plan.Speed <= 1f || slugKg <= 0f || calibreM <= 0f || shellConstant == 0 || plan.Direction.sqrMagnitude < 1e-8f) return false;
            ushort constant = KineticRule.Constant(shellConstant, MathF.Pow(SlugPenetration, -1f / 1.43f));
            info = new PenetratorInfo(slugKg, calibreM, 7850f, 5f, constant, plan.Point, plan.Direction.normalized * plan.Speed);
            return true;
        }

        internal static List<PenetratorInfo> Fragments(Plan plan, float projectileMass, System.Random rng, out float fillerKg, out float burstSpeed, Warhead w = null, float calibreM = 0f, float setFillerKg = -1f, float slugKg = 0f)
        {
            w ??= Warhead.Aphe;
            fillerKg = setFillerKg >= 0f ? setFillerKg : w.FillerKg(projectileMass, calibreM);
            float body = Math.Max(0.001f, projectileMass - fillerKg);
            burstSpeed = HeConfig.BurstSpeed(fillerKg, body);

            int count = Math.Clamp(w.FragmentCount(), 0, 400);
            var list = new List<PenetratorInfo>(count);
            if (count == 0) return list;

            // Fixed fragment size, but never more steel than the shell body has.
            float fragMass = Math.Min(Math.Max(0f, w.FragmentMassGrams()) / 1000f, Math.Max(0.001f, body - Math.Max(0f, slugKg)) / count); // the slug is not shattered
            if (fragMass <= 0f) return list;
            const float steel = 7850f;
            float fragDiameter = HeConfig.FragmentDiameterM(fragMass);

            ushort constant;
            if (w.FragmentConstant != null) constant = w.FragmentConstant();
            else try { constant = DamageModelRules.SpallFragmentPenetratorConstant; } catch { constant = 1000; }

            float spread = Math.Max(0f, w.FragmentSpread());
            Vector3 carried = plan.Direction * plan.Speed * Math.Max(0f, ApheConfig.ShellVelocityCarried.Value);
            for (int i = 0; i < count; i++)
            {
                // Uniform direction on a sphere.
                float z = (float)(rng.NextDouble() * 2.0 - 1.0);
                float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                float r = MathF.Sqrt(1f - z * z);
                var dir = new Vector3(r * MathF.Cos(a), r * MathF.Sin(a), z);
                var burstVelocity = dir * burstSpeed;
                var along = plan.Direction * Vector3.Dot(burstVelocity, plan.Direction);
                var velocity = carried + along + (burstVelocity - along) * spread;
                if (velocity.sqrMagnitude < 1f) continue;
                list.Add(new PenetratorInfo(fragMass, fragDiameter, steel, 5f, constant, plan.Point, velocity));
            }
            return list;
        }

        /// <summary>
        /// HE pressure damage, vanilla strength (min(power, power/d^2)) within sqrt(power/10) m, but
        /// applied module by module instead of to the whole vehicle at once: the vanilla structure
        /// damage call hits every module and crew member in the vehicle regardless of internal walls.
        /// A module only takes blast damage if less than "Blast blocked by armour" mm of armour lies
        /// between the detonation point and the module's centre.
        /// </summary>

        internal static int ApplyBlast(Vector3 point, float power, float overpressureMm, float radius, out int modulesHit, out int modulesShielded)
        {
            modulesHit = modulesShielded = 0;
            float mult = ApheConfig.BlastDamageMultiplier.Value;
            if (power <= 0f || mult <= 0f || radius <= 0f) return 0;
            var hits = DamageModel.SphereCast(point, radius);
            if (hits == null) return 0;

            // The interop wrapper misreads this array (its elements are structs, not references), so
            // read the raw IL2CPP layout: { IDamageModelStructure model; float distance; } x length.
            IntPtr arr = hits.Pointer;
            int length = Marshal.ReadInt32(arr, 0x18);
            int applied = 0;
            var modifiers = DamageModelDamageModifiers.PressureModifier;
            for (int i = 0; i < length; i++)
            {
                IntPtr element = arr + 0x20 + i * 16;
                IntPtr model = Marshal.ReadIntPtr(element);
                float distance = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(element, 8));
                if (model == IntPtr.Zero) continue;
                var structure = new IDamageModelStructure(model);
                var applier = structure.DamageApplier;
                if (applier == null) continue;
                var register = applier.TryCast<Sprocket.Vehicles.VehicleHealthRegister>();
                if (register != null)
                {
                    BlastVehicle(structure, register, point, power, mult, overpressureMm, radius, ref modulesHit, ref modulesShielded);
                }
                else
                {
                    if (distance > radius) continue;
                    float damage = Math.Min(power, power / Math.Max(1e-4f, distance * distance)) * mult;
                    applier.HealthDelta(-damage, modifiers);
                }
                applied++;
            }
            return applied;
        }

        private static void BlastVehicle(IDamageModelStructure structure, Sprocket.Vehicles.VehicleHealthRegister register,
            Vector3 point, float power, float mult, float overpressureMm, float radius, ref int modulesHit, ref int modulesShielded)
        {
            var lookup = register.register?.lookup;
            var entries = register.entries;
            if (lookup == null || entries == null) return;
            var ids = new Dictionary<IntPtr, int>();
            foreach (var kv in lookup)
                if (kv.Value != null) ids[kv.Value.Pointer] = kv.Key;

            var modifiers = DamageModelDamageModifiers.PressureModifier;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var pool = entry.HealthPool;
                var owner = entry.Owner;
                if (pool == null || owner == null || !ids.TryGetValue(pool.Pointer, out int id)) continue;
                Vector3 centre;
                try
                {
                    var vt = owner.VehicleTransform;
                    if (vt == null) continue;
                    centre = vt.transform.TransformPoint(owner.LocalBounds.center);
                }
                catch { continue; }

                float d = Vector3.Distance(point, centre);
                if (d > radius) continue;
                float damage = Math.Min(power, power / Math.Max(1e-4f, d * d)) * mult;
                if (damage < 0.5f) continue;
                // ERA tiles are set off by Module Overhaul's own burst rule; an armour probe to each (dozens on a
                // bricked hull) stalled the game for up to a second.
                bool era = false;
                try { var c = owner.TryCast<Component>(); era = c != null && ModuleOverhaulLink.EraBox(c, out _, out _, out _, out _, out _); }
                catch { }
                if (era) continue;
                float armour;
                using (Hitch.Time("blast armour probes")) armour = ArmourBetween(structure, point, centre);
                bool shielded = armour > overpressureMm;
                if (Plugin.Verbose.Value)
                {
                    string kind = "?";
                    try { kind = owner.GetIl2CppType().Name; } catch { }
                    Plugin.Logger.LogInfo($"  blast -> {kind}: {d:0.00} m, {armour:0} mm armour in between, " +
                                          (shielded ? "shielded" : $"{damage:0} damage"));
                }
                if (shielded) { modulesShielded++; continue; }
                register.Sprocket_DamageModelling_IDamageApplier_HealthDelta(id, -damage, modifiers);
                modulesHit++;
            }
        }

        /// <summary>
        /// Effective armour (mm, RHA-equivalent) between two points inside a structure. Fires an
        /// unstoppable probe from a to b through the game's penetration simulation and adds up the
        /// armour plates (materials with an RHA factor of 0.5 or more) it crosses before reaching b.
        /// </summary>
        /// <summary>Thinnest armour plate the game lets players build.</summary>
        internal const float MinArmourMm = 5f;

        /// <summary>Shortest path through a plate that counts as armour: a 5 mm plate crossed square measures 4.9 mm in the
        /// simulation, so the floor sits a little under the thinnest plate.</summary>
        internal const float ArmourFloorMm = 4.5f;

        internal static float ArmourBetween(IDamageModelStructure structure, Vector3 a, Vector3 b) =>
            ArmourBetween(pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default), a, b);

        internal static float ArmourBetween(Func<PenetratorInfo, IPenetrationSimulation> penetrate, Vector3 a, Vector3 b)
        {
            penetrate = SimRules.As(SimRole.Probe, penetrate);
            Vector3 delta = b - a;
            float dist = delta.magnitude;
            if (dist < 0.01f) return 0f;
            Vector3 dir = delta / dist;
            try
            {
                var probe = new PenetratorInfo(1000f, 0.01f, 7850f, 5f, 1, a, dir * 3000f);
                var sim = penetrate(probe);
                if (sim == null || !sim.Hit) return 0f;
                var materials = new PenetrationSimulation(sim.Pointer).materials;
                float total = 0f;
                int n = sim.FragmentCount;
                for (int i = 0; i < n; i++)
                {
                    var f = SimInterop.GetFragment(sim, i);
                    if (f == null) break;
                    var flags = f.Flags;
                    if ((flags & PenetrationFragmentFlag.OriginalPenetrator) == 0) continue;
                    if ((flags & PenetrationFragmentFlag.InMaterial) == 0) continue;
                    Vector3 start = sim.SimToWorldSpacePoint(f.SpawnPoint);
                    float along = Vector3.Dot(start - a, dir);
                    if (along >= dist) break;
                    int m = f.MaterialIndex;
                    // Plate materials count with their blast rating (textolite and quartz have a low KE factor but
                    // stop blast like steel; structural steel and aluminium are weak, not absent). Only materials the
                    // catalogue doesn't know (module casings etc.) are skipped by the old 0.5 RHA rule.
                    var def = SimRules.MaterialOf(sim, m);
                    float rha = def != null ? def.Blast : materials != null && m >= 0 && m < materials.Length ? materials[m].rhaFactor : 1f;
                    if (def == null && rha < 0.5f) continue;
                    if (rha <= 0f) continue;
                    // The probe glanced off armour (a burst on a plate's face looks along the plate at a module
                    // just behind it): it never crossed, so nothing was measured. A plate seen that flat is a wall.
                    if ((flags & PenetrationFragmentFlag.Bounced) != 0) return float.PositiveInfinity;
                    // Under 5 mm is not player armour (the minimum plate is 5 mm): module casings etc.
                    if (f.TravelDistance * 1000f < ArmourFloorMm) continue;
                    float los = Math.Min(f.TravelDistance, dist - Math.Max(0f, along));
                    total += los * 1000f * rha;
                }
                return total;
            }
            catch (Exception e)
            {
                Plugin.Verb($"APHE blast line-of-sight check failed: {e.Message}");
                return 0f;
            }
        }
    }
    /// <summary>
    /// Captures the penetration simulation run by the AP function during a shell hit. For APHE the
    /// detonation is worked out here, right after the simulation and before the AP function applies
    /// its hits, so the kinetic path beyond the detonation point can be removed in time.
    /// </summary>
    [HarmonyPatch]
    internal static class ApheSimCapturePatch
    {
        [ThreadStatic] internal static bool Capturing;
        [ThreadStatic] internal static IPenetrationSimulation Captured;
        [ThreadStatic] internal static bool CapturingAphe;
        [ThreadStatic] internal static Vector3 ShellVelocity;
        [ThreadStatic] internal static bool HasPlan;
        [ThreadStatic] internal static ApheDetonation.Plan Plan;
        [ThreadStatic] internal static int CutHits;
        [ThreadStatic] internal static Warhead Warhead;
        [ThreadStatic] internal static HeatContact.Surface HeatSurface;

        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CompoundStructure), nameof(CompoundStructure.Penetrate));
            yield return AccessTools.Method(typeof(CompoundStructure),
                nameof(CompoundStructure.Sprocket_DamageModelling_IDamageModelStructure_Penetrate));
        }

        internal static void Reset()
        {
            Capturing = false;
            Captured = null;
            CapturingAphe = false;
            HasPlan = false;
            CutHits = 0;
            Warhead = null;
            HeatSurface = default;
        }

        private static void Postfix(IPenetrationSimulation __result)
        {
            if (!Capturing || __result == null || Captured != null) return;
            // The mod's own measuring probes (unstoppable, 3000 m/s: ricochet angle, edge contact, armour between) run
            // during the hit too: only the game's simulation of the shell is the shell's path.
            if (SimRules.Role == SimRole.Probe) return;
            Captured = __result;
            if (Warhead != null && Warhead.Is(AmmoOverhaul.Warhead.Heat))
            {
                // HEAT bursts outside the vehicle: the shell body itself does no damage, so every hit of
                // its kinetic path (and any spall from it) is removed before the game applies them.
                try
                {
                    HeatSurface = HeatContact.Find(__result);
                    var path = HeatContact.Path(__result);
                    if (path.Count > 0) CutHits = SimInterop.CutAfterDetonation(__result, path, 0);
                }
                catch (Exception e) { Plugin.Logger.LogError($"HEAT kinetic path removal failed: {e}"); }
                return;
            }
            if (!CapturingAphe) return;
            try
            {
                ApheDetonation.LogPath = true;
                try { Plan = ApheDetonation.Analyse(__result, ShellVelocity, ShellVelocity.magnitude, Warhead); }
                finally { ApheDetonation.LogPath = false; }
                HasPlan = true;
                if (Plan.Armed && Plan.CutSegment >= 0)
                    CutHits = SimInterop.CutAfterDetonation(__result, Plan.PathFragments, Plan.CutSegment);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Explosive shell path cut failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(ArmourPiercingProjectileFunction), nameof(ArmourPiercingProjectileFunction.HitDamageModel))]
    internal static class ApheHitPatch
    {
        private static readonly System.Random rng = new();
        // HE: the AP function's constant is changed for one hit (fixed kinetic penetration), then restored.
        [ThreadStatic] private static ArmourPiercingProjectileFunction heFunction;
        [ThreadStatic] private static ushort heSavedConstant;
        [ThreadStatic] private static bool Deflected;   // this hit was turned into a ricochet by the prefix
        private static int motionLogged;

        /// <summary>A moving target at the moment of the hit (diagnostic): its speed, how fast it closes on the shell, and how far
        /// the damage model's own pose is from the physics body (a lag there would start the simulation inside the armour).</summary>
        private static void LogMotion(int id, ProjectileDamageModelHit hit, Vector3 shellVelocity)
        {
            try
            {
                var s = hit.ModelHit.Model;
                if (s == null) return;
                var rb = s.RigidBody;
                if (rb == null) { Plugin.Logger.LogInfo($"Hit motion (projectile {id}): target has no body."); return; }
                Vector3 v = rb.velocity, dir = shellVelocity.normalized;
                float closing = -Vector3.Dot(v, dir);
                Vector3 gap = s.Position - rb.position;
                float turn = Quaternion.Angle(s.Orientation, rb.rotation);
                Vector3 local = Quaternion.Inverse(s.Orientation) * (hit.HitPoint - s.Position);
                Vector3 physicsPoint = rb.position + rb.rotation * local;
                Plugin.Logger.LogInfo($"Hit motion (projectile {id}): target {v.magnitude:0.0} m/s, closing on the shell at {closing:0.0} m/s; " +
                    $"damage-model pose vs body: {gap.magnitude * 1000f:0} mm (along the shot {Vector3.Dot(gap, dir) * 1000f:0} mm), {turn:0.00} deg; " +
                    $"the hit point on the body is {(physicsPoint - hit.HitPoint).magnitude * 1000f:0} mm away; fixed step {Time.fixedDeltaTime * 1000f:0} ms, " +
                    $"in physics step {Time.inFixedTimeStep}; ray from {(hit.HitPoint - hit.Position).magnitude:0.00} m before the hit.");
            }
            catch (Exception e) { Plugin.Logger.LogInfo($"Hit motion log failed: {e.Message}"); }
        }

        private static bool Prefix(ArmourPiercingProjectileFunction __instance, ref ProjectileInstance projectile,
            ref ProjectileDamageModelHit hit, ref DamageModelHitResult __result, out ShellRecord __state)
        {
            __state = null;
            ApheSimCapturePatch.Reset();
            try
            {
                var def = projectile.def;
                if (def == null) return true;
                int kind = AmmoKinds.OfTypeId(def.ID.Value);
                bool aphe = !AmmoKinds.IsKinetic(kind); // any explosive shell
                // Set off in flight by an active protection system: only the solid slug arrives (no fuze, no burst).
                bool slugOnly = ModuleOverhaulLink.TakeStripped(projectile.ID);
                if (slugOnly) aphe = false;
                SimRules.Begin(kind, RodShells.ById.TryGetValue(def.ID.Value, out var rodType) ? rodType.Spec : null);
                ShellEffects.CurrentKind = kind;
                ShellEffects.CurrentPenetratorCal = kind == AmmoKinds.APCR ? (ApcrSlot.OfType(def.ID.Value) ?? ApcrConfig.Round).CoreDiameter
                    : rodType != null ? rodType.Spec.Settings.DiameterCal : 1f;
                var velocity = projectile.velocity;
                ApheSimCapturePatch.Capturing = true;
                ApheSimCapturePatch.CapturingAphe = aphe && !AmmoKinds.IsHeat(kind); // HEAT bursts on the face: no fuze path
                ApheSimCapturePatch.Warhead = AmmoKinds.WarheadOf(kind)?.WithFiller(ShellFiller.Of(projectile.ID));
                if (kind == AmmoKinds.HE)
                {
                    var missileHe = LauncherWarheads.HeWarhead(projectile.ID);
                    if (missileHe != null) ApheSimCapturePatch.Warhead = missileHe;
                }
                ApheSimCapturePatch.ShellVelocity = velocity;
                SpallDetour.Active = aphe;

                ushort constant = 0;
                try { constant = __instance.PenetratorConstant; } catch { }
                // Edge contact (volumetric shells): edge bonus for this hit, or a tumble penalty after a glance.
                float edgeMult = EdgeContact.TakePenetrationMultiplier(projectile.ID);
                if (slugOnly) edgeMult *= ApheDetonation.SlugPenetration;
                ApcrSlot.Current = kind == AmmoKinds.APCR ? ApcrSlot.OfType(def.ID.Value) : null;
                // APHE family: the constant holds the default filler's penetration loss; this shell's Filler % changes it.
                if ((kind == AmmoKinds.APHE || kind == AmmoKinds.APCHE || kind == AmmoKinds.APCBCHE) && def.Mass > 0f)
                {
                    try
                    {
                        var wk = AmmoKinds.WarheadOf(kind);
                        float now = wk.WithFiller(ShellFiller.Of(projectile.ID)).FillerKg(def.Mass, def.Diameter) / def.Mass;
                        float reg = wk.WithFiller(ShellLength.FillerOfType(def.ID.Value)).FillerKg(def.Mass, def.Diameter) / def.Mass;
                        edgeMult *= KineticRule.Efficiency(now) / KineticRule.Efficiency(reg);
                    }
                    catch { }
                }
                if ((kind == AmmoKinds.HE || AmmoKinds.IsHeat(kind)) && constant > 0)
                {
                    float target = AmmoKinds.IsHeat(kind) ? Math.Max(0.01f, HeatConfig.KineticPenetrationMm.Value)
                        : HeConfig.PenetrationMm(def.Mass, def.Diameter, velocity.magnitude) * edgeMult;
                    ushort he = HeConfig.ConstantForTarget(def.Diameter, def.Mass, velocity.magnitude, constant, target);
                    heFunction = __instance;
                    heSavedConstant = constant;
                    __instance.PenetratorConstant = he;
                    constant = he;
                    float check = 0f;
                    try { check = HeConfig.Penetration(def.Diameter, def.Mass, velocity.magnitude, he); } catch { }
                    Plugin.Verb($"{AmmoKinds.Label(kind)} hit: kinetic penetration set to {target:0.#} mm ({def.Mass:0.##} kg at {velocity.magnitude:0} m/s, " +
                                $"constant {heSavedConstant} -> {he}, game formula gives {check:0.#} mm).");
                }
                else if (constant > 0 && Math.Abs(edgeMult - 1f) > 1e-4f)
                {
                    ushort scaled = EdgeContact.ScaleConstant(constant, edgeMult);
                    heFunction = __instance;
                    heSavedConstant = constant;
                    __instance.PenetratorConstant = scaled;
                    Plugin.Verb($"{AmmoKinds.Label(kind)} hit (projectile {projectile.ID}): edge contact penetration x{edgeMult:0.00} " +
                                $"(constant {constant} -> {scaled}).");
                    constant = scaled;
                }
                Vector3 normal = default;
                try { normal = hit.ModelHit.Normal; } catch { }
                if (motionLogged < 40 && Plugin.Verbose.Value) { motionLogged++; LogMotion(projectile.ID, hit, velocity); }
                __state = ShellFeed.Begin(projectile.ID, kind, def.Mass, def.Diameter, velocity, normal, constant, aphe);
                KillCredit.Hit(hit.ModelHit.Model, projectile.ID, $"{def.Diameter * 1000f:0} mm {AmmoKinds.Label(kind)}");
                // War Thunder's ricochet table on the struck face, before the game simulates the hit (HEAT: HeatHit).
                if (ShellRicochet.Try(__instance, ref projectile, ref hit, kind, rodType?.Spec, __state))
                {
                    Deflected = true;   // the postfix still runs: it must not treat this as a hit
                    __result = DamageModelHitResult.Deflected;
                    return false;
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Shell hit tracking failed: {e.Message}");
            }
            return true;
        }

        private static void Postfix(ArmourPiercingProjectileFunction __instance, ref ProjectileInstance projectile,
            ref ProjectileDamageModelHit hit, ref DamageModelHitResult __result, ShellRecord __state)
        {
            SpallDetour.Active = false;
            if (heFunction != null)
            {
                try { heFunction.PenetratorConstant = heSavedConstant; } catch { }
                heFunction = null;
            }
            var sim = ApheSimCapturePatch.Captured;
            bool aphe = ApheSimCapturePatch.CapturingAphe;
            var w = ApheSimCapturePatch.Warhead ?? Warhead.Aphe;
            bool hasPlan = ApheSimCapturePatch.HasPlan;
            var plan = ApheSimCapturePatch.Plan;
            int cutHits = ApheSimCapturePatch.CutHits;
            var heatSurface = ApheSimCapturePatch.HeatSurface;
            ApheSimCapturePatch.Reset();

            var record = __state;
            if (Deflected)
            {
                // The ricochet table turned the shell away and the game's hit was skipped: whatever simulation was captured
                // is not this shell's path (no detonation inside, no holes, no plates for the feed).
                Deflected = false;
                if (record != null) record.Result = __result.ToString();
                return;
            }
            try
            {
                record?.ReadPath(sim);
                if (record != null) record.Result = __result.ToString();
                if (w.Is(Warhead.Heat))
                {
                    HeatHit.Resolve(__instance, ref projectile, ref hit, ref __result, record, heatSurface, cutHits);
                    return;
                }
                if (!aphe) return;

                if (sim == null) { Plugin.Verb($"{w.Label} hit: no penetration simulation captured."); return; }
                if (!hasPlan) plan = ApheDetonation.Analyse(sim, projectile.velocity, projectile.velocity.magnitude, w);
                if (!plan.Armed)
                {
                    if (record != null) record.Aphe = $"{w.Label} dud: {plan.Note}";
                    Plugin.Verb($"{w.Label} hit ({__result}): {plan.Note}.");
                    return;
                }

                var structure = hit.ModelHit.Model;
                float mass = projectile.def.Mass;
                int shellKind = record?.Kind ?? -1;
                bool hasSlug = ApheDetonation.HasSlug(shellKind);
                float slugKg = hasSlug ? mass * ApheDetonation.SlugFraction(w.FillerKg(mass, projectile.def.Diameter), mass) : 0f;
                var fragments = ApheDetonation.Fragments(plan, mass, rng, out float fillerKg, out float burst, w, projectile.def.Diameter, -1f, slugKg);
                float power = w.Power(fillerKg);
                string slugText = "";

                int fragmentHits = 0;
                if (structure != null)
                {
                    ShellFeed.Phase = "fragment";
                    foreach (var info in fragments)
                    {
                        var fragSim = ApheDetonation.TraceFragment(structure, info, w, out _);
                        bool fragHit = fragSim != null && fragSim.Hit;
                        record?.AddFragment(fragHit ? fragSim : null);
                        if (fragHit) { SimInterop.ApplyHits(fragSim); fragmentHits++; }
                    }
                    // The nose carries on along the shell's path as one solid piece.
                    ushort shellConstant = 0;
                    try { shellConstant = __instance.PenetratorConstant; } catch { }
                    if (hasSlug && ApheDetonation.Slug(plan, mass, fillerKg, projectile.def.Diameter, shellConstant, out var slug))
                    {
                        ShellFeed.Phase = "slug";
                        var slugSim = SimRules.As(SimRole.Fragment, pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default))(slug);
                        bool slugHit = slugSim != null && slugSim.Hit;
                        if (slugHit) SimInterop.ApplyHits(slugSim);
                        slugText = $"; slug {slug.Mass:0.##} kg at {plan.Speed:0} m/s {(slugHit ? "hit" : "hit nothing")}";
                    }
                    else if (hasSlug) slugText = "; no slug (shell had stopped)";
                }

                int blasted = 0;
                ShellFeed.Phase = "blast";
                int blastHit = 0, blastShielded = 0;
                float overpressure = w.OverpressureMm(fillerKg);
                float blastRadius = w.Radius(fillerKg);
                CameraShakeDamping.Arm(); // every explosive shell (APHE, HE; HEAT arms it in HeatHit)
                try { blasted = ApheDetonation.ApplyBlast(plan.Point, power, overpressure, blastRadius, out blastHit, out blastShielded); }
                catch (Exception e) { Plugin.Logger.LogWarning($"{w.Label} blast damage skipped: {e.Message}"); }
                ShellFeed.Phase = "shell";

                try
                {
                    var effect = new ProjectileEffectInfo
                    {
                        Type = ProjectileEffectType.Explosion,
                        Position = plan.Point,
                        HitNormal = -plan.Direction,
                        HitVelocity = plan.Direction * plan.Speed,
                        Calibre = (ushort)Math.Clamp(projectile.def.Diameter * 1000f, 1f, 65535f),
                    };
                    __instance.NewEffect(ref effect);
                }
                catch (Exception e) { Plugin.Verb($"APHE explosion effect skipped: {e.Message}"); }

                __result = DamageModelHitResult.Absorbed; // the shell is gone
                // Destroy the projectile so it cannot keep penetrating after the blast.
                bool released = ProjectileKill.Release(projectile.ID);
                if (!released) Plugin.Logger.LogWarning($"{w.Label} projectile {projectile.ID} could not be released after detonation.");
                string cut = plan.CutSegment >= 0 ? $"{cutHits} kinetic hit(s) past the blast removed" : "no kinetic path past the blast";
                if (record != null)
                {
                    record.Result = w.Is(Warhead.Aphe) ? "Detonated" : $"{w.Label} detonated";
                    record.BurstWhere = plan.Where;
                    record.Aphe = $"{w.Label} {plan.Note}; filler {fillerKg * 1000f:0} g, power {power:0}, " +
                                  $"{fragmentHits}/{fragments.Count} fragments hit{slugText}; overpressure {overpressure:0.0} mm: blast reached {blastHit} module(s), {blastShielded} shielded by armour; {cut}; shell {(released ? "destroyed" : "NOT destroyed")}";
                }
                Plugin.Verb($"{w.Label} detonated (projectile {projectile.ID} {(released ? "destroyed" : "NOT destroyed")}): {plan.Note}; {plan.ArmourMm:0.#} mm on path, filler {fillerKg * 1000f:0.##} g, " +
                            $"power {power:0}, blast radius {blastRadius:0.0} m, burst {burst:0} m/s, {fragmentHits}/{fragments.Count} fragments hit{slugText}, overpressure {overpressure:0.0} mm, blast on {blasted} structure(s) ({blastHit} modules hit, {blastShielded} shielded), {cut}.");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"APHE detonation failed: {e}");
            }
            finally
            {
                ShellFeed.End(record);
                SimRules.End();
                ShellEffects.CurrentKind = -1;
                ShellEffects.CurrentPenetratorCal = 1f;
            }
        }
    }
}