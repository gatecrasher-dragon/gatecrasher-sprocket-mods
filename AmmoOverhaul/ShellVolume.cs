using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Hook;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Gives shells in flight their real width ([Shell volume] config).
    ///
    /// Vanilla checks each physics tick with one zero-width ray, from where the shell was to where it
    /// is now (ProjectileInstance.Update -> static DamageModel.Raycast), so a shell slips through any
    /// gap in the armour, however narrow. Three native hooks widen it:
    ///  1. ProjectileInstance.Update: remembers which pool slot (shell) is being updated.
    ///  2. DamageModel.Raycast, only for that shell's own hit test: casts a ring of parallel rays at
    ///     the shell's radius as well. If an edge ray strikes armour the centre ray misses (or meets
    ///     much deeper), the edge ray's hit is reported instead.
    ///  3. ArmourPiercingProjectileFunction.HitDamageModel (its virtual-table entry, so it stacks
    ///     cleanly on the mod's own Harmony patch of that method): moves the hit's start point sideways
    ///     by the same offset. Vanilla builds the hit from the shell's centre line, and the hit point
    ///     is start + direction x distance, so without this the penetration would begin in the gap.
    /// Everything after that (penetration, effects, APHE/HE/HEAT handling) runs from the edge contact.
    /// </summary>
    internal static unsafe class ShellVolume
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> WidthMultiplier, MinCalibreMm, MuzzleClearanceM, DepthToleranceCalibres;
        internal static ConfigEntry<int> EdgeRays;

        internal static void Bind(ConfigFile config)
        {
            const string s = "Shell volume";
            Enabled = config.Bind(s, "Volumetric shells", true,
                "Shells in flight are as wide as their calibre: a shell whose edge strikes armour hits it, so shells no " +
                "longer slip through gaps narrower than themselves. Off = vanilla (a shell is an infinitely thin line).");
            WidthMultiplier = config.Bind(s, "Width multiplier", 1f,
                "Hit width = calibre x this (1 = the shell's full calibre).");
            EdgeRays = config.Bind(s, "Edge rays", 8,
                "Rays cast around the shell's rim each physics tick, besides the centre ray (4 to 16). More rays catch " +
                "narrower edges at a small performance cost.");
            MinCalibreMm = config.Bind(s, "Minimum calibre (mm)", 20f,
                "Projectiles narrower than this (machine-gun bullets) stay infinitely thin.");
            MuzzleClearanceM = config.Bind(s, "Muzzle clearance (m)", 1.5f,
                "The rim rays only start this far from where the shell was fired, so a shell leaving the barrel " +
                "does not catch its own gun or mantlet.");
            DepthToleranceCalibres = config.Bind(s, "Edge hit depth tolerance (calibres)", 2f,
                "An edge hit is only used if the centre ray misses, or meets armour more than this many calibres " +
                "further on. Ordinary hits on sloped plates (up to about 75 deg) stay on the centre line.");
            EdgeContact.Bind(config);
        }

        // --- hooks ---------------------------------------------------------------------------

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void UpdateFn(IntPtr slot, IntPtr acceleration, IntPtr methodInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte RaycastFn(IntPtr origin, IntPtr direction, float maxDistance, IntPtr hit, IntPtr methodInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int HitDamageModelFn(IntPtr function, IntPtr projectile, IntPtr hit, IntPtr methodInfo);

        private static UpdateFn updateHook, updateOriginal;
        private static RaycastFn raycastHook, raycastOriginal;
        private static HitDamageModelFn hitHook, hitOriginal;
        private static INativeDetour updateDetour, raycastDetour;

        // ProjectileDamageModelHit: ModelHit (DamageModelHit, 0x18 bytes: Distance @0, Normal @4,
        // Model @0x10), Position @0x18, Direction @0x24. DamageModelHit is the same first 0x18 bytes.
        private const int HitSize = 0x18, HitPositionOffset = 0x18;

        private static int defOffset = -1, idOffset = -1, spawnOffset = -1;
        private static bool installed;

        // State of the shell being updated (the game updates projectiles one at a time on the main thread).
        private static IntPtr currentSlot;
        private static bool castDone, inEdgeCast;
        private static IntPtr pendingSlot;
        private static Vector3 pendingOffset;

        internal static void Install()
        {
            if (installed) return;
            installed = true;
            try
            {
                defOffset = ProjectileKill.SlotOffset("NativeFieldInfoPtr_def");
                idOffset = ProjectileKill.SlotOffset("NativeFieldInfoPtr_ID");
                spawnOffset = ProjectileKill.SlotOffset("NativeFieldInfoPtr_spawnPoint");
                positionOffset = ProjectileKill.SlotOffset("NativeFieldInfoPtr_position");
                velocityOffset = ProjectileKill.SlotOffset("NativeFieldInfoPtr_velocity");

                IntPtr update = MethodPointer(typeof(ProjectileInstance), "NativeMethodInfoPtr_Update_", out _);
                IntPtr raycast = MethodPointer(typeof(DamageModel), "NativeMethodInfoPtr_Raycast_", out _);

                updateHook = UpdateHook;
                raycastHook = RaycastHook;
                hitHook = HitHook;
                // The flight hooks only take effect once the hit hook is in (see TryHookHit).
                updateDetour = INativeDetour.CreateAndApply(update, updateHook, out updateOriginal);
                raycastDetour = INativeDetour.CreateAndApply(raycast, raycastHook, out raycastOriginal);
                Plugin.Logger.LogInfo($"Volumetric shells: flight hooks installed (update 0x{update.ToInt64():X}, raycast 0x{raycast.ToInt64():X}).");
                TryHookHit(false);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Volumetric shells unavailable (shells stay infinitely thin): {e.Message}");
            }
        }

        private static bool hitHooked, hitGaveUp;
        private const int KnownHitSlotOffset = 0x1A8; // from ProjectileInstance.Update: call [klass+1A8h]

        /// <summary>
        /// Replaces ArmourPiercingProjectileFunction's virtual-table entry for HitDamageModel. Retried
        /// from the projectile register's update until it succeeds, since the class's virtual table may
        /// only be filled once the game has created the class's first object.
        /// </summary>
        internal static void TryHookHit(bool final)
        {
            if (hitHooked || hitGaveUp || hitHook == null) return;
            try
            {
                IntPtr methodPtr = MethodPointer(typeof(ArmourPiercingProjectileFunction), "NativeMethodInfoPtr_HitDamageModel_", out IntPtr hitInfo);
                IntPtr klass = Il2CppClassPointerStore<ArmourPiercingProjectileFunction>.NativeClassPtr;
                IntPtr* slot = FindVtableSlot(klass, hitInfo, methodPtr);
                if (slot == null)
                {
                    if (final)
                    {
                        hitGaveUp = true;
                        IntPtr* known = (IntPtr*)((byte*)klass + KnownHitSlotOffset);
                        Plugin.Logger.LogError("Volumetric shells unavailable (shells stay infinitely thin): HitDamageModel's virtual-table " +
                            $"entry not found (method 0x{hitInfo.ToInt64():X}, code 0x{methodPtr.ToInt64():X}; class+0x{KnownHitSlotOffset:X} holds " +
                            $"0x{known[0].ToInt64():X} / 0x{known[1].ToInt64():X}).");
                    }
                    return;
                }
                hitOriginal = Marshal.GetDelegateForFunctionPointer<HitDamageModelFn>(*slot);
                *slot = Marshal.GetFunctionPointerForDelegate(hitHook);
                hitHooked = true;
                Plugin.Logger.LogInfo($"Volumetric shells: hit hook installed at class+0x{(long)slot - klass.ToInt64():X}.");
            }
            catch (Exception e)
            {
                hitGaveUp = true;
                Plugin.Logger.LogError($"Volumetric shells unavailable (shells stay infinitely thin): {e.Message}");
            }
        }

        private static IntPtr MethodPointer(Type type, string prefix, out IntPtr methodInfo)
        {
            methodInfo = IntPtr.Zero;
            foreach (var f in type.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (f.FieldType == typeof(IntPtr) && f.Name.StartsWith(prefix))
                {
                    methodInfo = (IntPtr)f.GetValue(null);
                    break;
                }
            }
            if (methodInfo == IntPtr.Zero) throw new MissingMethodException(type.Name, prefix);
            return *(IntPtr*)methodInfo; // Il2CppMethodInfo.methodPointer
        }

        /// <summary>The virtual-table entry {methodPtr, method} whose method is this MethodInfo; returns &methodPtr.</summary>
        private static IntPtr* FindVtableSlot(IntPtr klass, IntPtr methodInfo, IntPtr methodPtr)
        {
            // The entry the game calls through first (offset read from its code), then a scan.
            IntPtr* known = (IntPtr*)((byte*)klass + KnownHitSlotOffset);
            if (known[0] != IntPtr.Zero && (known[1] == methodInfo || known[0] == methodPtr)) return known;
            for (int off = 0x100; off < 0x1000; off += 8)
            {
                IntPtr* p = (IntPtr*)((byte*)klass + off);
                if (p[0] != IntPtr.Zero && (p[1] == methodInfo || p[0] == methodPtr)) return p;
            }
            return null;
        }

        private static void UpdateHook(IntPtr slot, IntPtr acceleration, IntPtr methodInfo)
        {
            currentSlot = slot;
            castDone = false;
            pendingSlot = IntPtr.Zero;
            try { updateOriginal(slot, acceleration, methodInfo); }
            finally
            {
                currentSlot = IntPtr.Zero;
                pendingSlot = IntPtr.Zero;
                if (pendingClip.HasValue)
                {
                    var clip = pendingClip.Value;
                    pendingClip = null;
                    try { ResolveClip(clip); }
                    catch (Exception e) { Plugin.Verb($"Edge clip failed: {e.Message}"); }
                }
            }
        }

        private static int HitHook(IntPtr function, IntPtr projectile, IntPtr hit, IntPtr methodInfo)
        {
            if (projectile != IntPtr.Zero && idOffset >= 0)
            {
                try
                {
                    // Rockets and missiles that hit before their arming distance are duds: no damage, removed.
                    int pid = *(int*)((byte*)projectile + idOffset);
                    if (LauncherFlight.IsDud(pid))
                    {
                        ProjectileKill.Release(pid);
                        return 0;
                    }
                }
                catch { }
            }
            if (pendingSlot != IntPtr.Zero && projectile == pendingSlot && hit != IntPtr.Zero)
            {
                // Start the hit on the edge contact line instead of the centre line (once per update:
                // every function of the shell receives the same hit buffer).
                *(Vector3*)((byte*)hit + HitPositionOffset) += pendingOffset;
                pendingSlot = IntPtr.Zero;
            }
            Hitch.Hit();
            using (Hitch.Time("shell hit (game + our patches)")) return hitOriginal(function, projectile, hit, methodInfo);
        }

        private static readonly Dictionary<IntPtr, float> diameterByDef = new Dictionary<IntPtr, float>();
        private static readonly HashSet<int> logged = new HashSet<int>();
        private static readonly Stopwatch clock = new Stopwatch();
        private static long checks, edgeHits;
        private static float nextReport;

        private static byte RaycastHook(IntPtr origin, IntPtr direction, float maxDistance, IntPtr hit, IntPtr methodInfo)
        {
            byte result = raycastOriginal(origin, direction, maxDistance, hit, methodInfo);
            // Only the shell's own hit test: the first raycast of a projectile update, never our own rays.
            if (inEdgeCast || currentSlot == IntPtr.Zero || castDone || !hitHooked) return result;
            castDone = true;
            try
            {
                if (!Enabled.Value || hit == IntPtr.Zero || origin == IntPtr.Zero || direction == IntPtr.Zero) return result;
                Widen(origin, direction, maxDistance, hit, methodInfo, ref result);
            }
            catch (Exception e)
            {
                if (!failedOnce) { failedOnce = true; Plugin.Logger.LogWarning($"Volumetric shell check failed: {e.Message}"); }
            }
            return result;
        }

        private static bool failedOnce;

        private static void Widen(IntPtr originPtr, IntPtr directionPtr, float maxDistance, IntPtr hit, IntPtr methodInfo, ref byte result)
        {
            byte* slot = (byte*)currentSlot;
            float diameter = Diameter(*(IntPtr*)(slot + defOffset));
            if (diameter * 1000f < MinCalibreMm.Value) return;
            float radius = diameter * 0.5f * Math.Max(0f, WidthMultiplier.Value);
            if (radius <= 0f || maxDistance <= 0f) return;

            Vector3 origin = *(Vector3*)originPtr;
            Vector3 dir = *(Vector3*)directionPtr;
            if (dir.sqrMagnitude < 0.5f) return;

            // Keep the rim clear of the shooter: the rim rays start MuzzleClearance from the spawn point.
            float fromSpawn = Vector3.Distance(origin, *(Vector3*)(slot + spawnOffset));
            float skip = Math.Max(0f, MuzzleClearanceM.Value - fromSpawn);
            if (skip >= maxDistance) return;

            clock.Start();
            checks++;
            float centre = result != 0 ? *(float*)hit : float.PositiveInfinity;
            float tolerance = Math.Max(0f, DepthToleranceCalibres.Value) * diameter;

            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 w = Vector3.Cross(dir, u).normalized;
            int rays = Math.Clamp(EdgeRays.Value, 4, 16);

            byte* buffer = stackalloc byte[HitSize];
            byte* best = stackalloc byte[HitSize];
            float bestDistance = float.PositiveInfinity;
            Vector3 bestOffset = default;
            Vector3 start = origin + dir * skip;
            inEdgeCast = true;
            try
            {
                for (int i = 0; i < rays; i++)
                {
                    float a = i * (2f * Mathf.PI / rays);
                    Vector3 offset = (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * radius;
                    Vector3 o = start + offset;
                    for (int b = 0; b < HitSize; b++) buffer[b] = 0;
                    if (raycastOriginal((IntPtr)(&o), directionPtr, maxDistance - skip, (IntPtr)buffer, methodInfo) == 0) continue;
                    float d = *(float*)buffer + skip;
                    if (d >= bestDistance) continue;
                    bestDistance = d;
                    bestOffset = offset;
                    for (int b = 0; b < HitSize; b++) best[b] = buffer[b];
                }
            }
            finally { inEdgeCast = false; }

            if (bestDistance < float.PositiveInfinity && bestDistance + tolerance < centre
                && !RepeatGlance(*(int*)(slot + idOffset), origin + dir * bestDistance, diameter))
            {
                edgeHits++;
                int id = *(int*)(slot + idOffset);
                int kind = KindOf(*(IntPtr*)(slot + defOffset));

                // How much of the shell meets armour, and what that does (shared with the overlay).
                probeStart = start;
                probeDirection = directionPtr;
                probeMax = maxDistance - skip + diameter; // the contact window reaches past this tick's path
                probeMethod = methodInfo;
                EdgeContact.Result edge;
                inEdgeCast = true;
                try { edge = EdgeContact.Evaluate(ProbeBattle, dir, radius, bestDistance - skip, diameter, kind, rng); }
                finally { inEdgeCast = false; }

                Vector3 lineOffset = bestOffset;
                if (edge.Outcome == EdgeContact.Kind.Glance)
                {
                    // Knocked off the edge: no hit this tick; the shell flies on from the contact,
                    // turned away, slower and clear of the edge, and its next hit is weakened.
                    Vector3 velocity = *(Vector3*)(slot + velocityOffset);
                    Vector3 contact = origin + dir * bestDistance;
                    *(Vector3*)(slot + positionOffset) = contact + edge.GlanceShift;
                    *(Vector3*)(slot + velocityOffset) = edge.GlanceDirection * (velocity.magnitude * edge.GlanceSpeedFactor);
                    EdgeContact.AddPenetrationMultiplier(id, edge.TumbleMultiplier);
                    if (glanced.Count > 512) glanced.Clear();
                    glanced[id] = contact;
                    result = 0;
                    // The rim cut through the edge: measured, slowed and its fragments flown once this update ends
                    // (outside the game's raycast).
                    IntPtr model = *(IntPtr*)(best + 0x10);
                    if (model != IntPtr.Zero)
                        pendingClip = new PendingClip
                        {
                            Slot = (IntPtr)slot, Model = model, Def = *(IntPtr*)(slot + defOffset), Id = id, Kind = kind,
                            Start = start, Dir = dir, Edge = edge, Radius = radius, Speed = velocity.magnitude,
                        };
                    try
                    {
                        ShellEffects.Raise(new ShellEventInfo
                        {
                            Event = ShellEvent.EdgeGlance, AmmoType = AmmoKinds.Label(kind), Position = contact,
                            Normal = -dir, Velocity = *(Vector3*)(slot + velocityOffset), Departure = *(Vector3*)(slot + velocityOffset),
                            CalibreMm = diameter * 1000f,
                        });
                    }
                    catch (Exception e) { Plugin.Verb($"Edge glance event failed: {e.Message}"); }
                }
                else
                {
                    if (edge.Outcome != EdgeContact.Kind.None) lineOffset = edge.Offset;
                    // Report the hit on the chosen contact line (re-cast so the hit data belongs to it).
                    Vector3 o = start + lineOffset;
                    for (int b = 0; b < HitSize; b++) buffer[b] = 0;
                    inEdgeCast = true;
                    bool ok;
                    try { ok = raycastOriginal((IntPtr)(&o), directionPtr, maxDistance - skip, (IntPtr)buffer, methodInfo) != 0; }
                    finally { inEdgeCast = false; }
                    if (ok) *(float*)buffer += skip;
                    else { lineOffset = bestOffset; for (int b = 0; b < HitSize; b++) buffer[b] = best[b]; *(float*)buffer = bestDistance; }
                    for (int b = 0; b < HitSize; b++) ((byte*)hit)[b] = buffer[b];
                    result = 1;
                    pendingSlot = currentSlot;
                    pendingOffset = lineOffset;
                    if (edge.PenetrationMultiplier != 1f) EdgeContact.AddPenetrationMultiplier(id, edge.PenetrationMultiplier);
                    if (AmmoKinds.IsHeat(kind)) EdgeContact.SetHeatAxis(id, lineOffset);
                }

                if (Plugin.Verbose.Value && logged.Add(id) && logged.Count < 500)
                    Plugin.Logger.LogInfo($"Volumetric shell: projectile {id} ({AmmoKinds.Label(kind)}, {diameter * 1000f:0} mm) met armour with its edge " +
                                          $"{bestDistance:0.00} m along this tick's path; " +
                                          (float.IsPositiveInfinity(centre) ? "the centre line missed. " : $"the centre line met armour {centre - bestDistance:0.00} m further on. ") +
                                          (edge.Outcome == EdgeContact.Kind.None ? "Caught on the rim." : edge.Describe()) +
                                          (edge.Outcome != EdgeContact.Kind.Glance ? $" Hit processed {lineOffset.magnitude * 1000f:0} mm off the centre line." : ""));
            }
            clock.Stop();

            if (Plugin.Verbose.Value && Time.unscaledTime >= nextReport)
            {
                nextReport = Time.unscaledTime + 30f;
                double us = checks > 0 ? clock.Elapsed.TotalMilliseconds * 1000.0 / checks : 0;
                Plugin.Logger.LogInfo($"Volumetric shells: {checks} shell checks, {edgeHits} edge hits, {us:0.0} microseconds per check on average.");
            }
        }

        private static readonly System.Random rng = new System.Random();

        private struct PendingClip
        {
            public IntPtr Slot, Model, Def;
            public int Id, Kind;
            public Vector3 Start, Dir;
            public EdgeContact.Result Edge;
            public float Radius, Speed;
        }
        private static PendingClip? pendingClip;
        private static int loggedClips;

        /// <summary>Kinetic penetration (mm) of this shell at this speed, from its own type's function.</summary>
        private static float PenetrationMm(ProjectileDefinition def, int kind, float speed)
        {
            if (RodShells.ById.TryGetValue(def.ID.Value, out var rod)) return rod.Spec.PenetrationMm(speed);
            ushort constant = 1800;
            try
            {
                foreach (var f in def.Functions)
                {
                    var ap = f?.TryCast<ArmourPiercingProjectileFunction>();
                    if (ap != null) { constant = ap.PenetratorConstant; break; }
                }
            }
            catch { }
            return GamePen.Mm(def.Diameter, def.Mass, speed, constant);
        }

        /// <summary>A glancing shell's clip: the armour it cut, its slowdown, and the fragments it threw (applied as hits).</summary>
        private static void ResolveClip(PendingClip c)
        {
            byte* slot = (byte*)c.Slot;
            if (*(int*)(slot + idOffset) != c.Id || *(IntPtr*)(slot + defOffset) != c.Def) return; // the shell is gone
            var structure = new IDamageModelStructure(c.Model);
            var def = new ProjectileDefinition(c.Def);
            Func<PenetratorInfo, IPenetrationSimulation> penetrate = pi => structure.Penetrate(ref pi, PenetrationSimulationOptions.Default);
            float pen = PenetrationMm(def, c.Kind, c.Speed);
            var clip = EdgeContact.MeasureClip(SimRules.As(SimRole.Probe, penetrate), c.Start, c.Dir, c.Edge, c.Radius, pen);
            if (!clip.Found) return;

            Vector3* velocity = (Vector3*)(slot + velocityOffset);
            *velocity *= clip.SpeedFactor;
            float speed = velocity->magnitude;
            var fragments = EdgeContact.ClipFragments(clip, c.Dir, speed, rng);
            int hits = 0;
            if (fragments.Count > 0)
            {
                var saved = SimRules.Save();
                SimRules.Begin(c.Kind);
                try
                {
                    var fly = SimRules.As(SimRole.Fragment, penetrate);
                    foreach (var info in fragments)
                    {
                        var sim = fly(info);
                        if (sim == null || !sim.Hit) continue;
                        SimInterop.ApplyHits(sim);
                        hits++;
                    }
                }
                finally { SimRules.Restore(saved); }
            }
            if (Plugin.Verbose.Value && loggedClips++ < 200)
                Plugin.Logger.LogInfo($"Edge clip: projectile {c.Id} ({AmmoKinds.Label(c.Kind)}) cut {clip.VolumeM3 * 1e6f:0.#} cm3 " +
                                      $"({clip.RemovedKg * 1000f:0} g) of {clip.LosM * 1000f:0} mm {clip.Material?.Label ?? "armour"} with " +
                                      $"{c.Edge.Fraction * 100f:0}% of its face ({pen:0} mm penetration): {clip.EnergyLoss * 100f:0.#}% of its energy, " +
                                      $"{(1f - clip.SpeedFactor) * 100f:0.#}% slower; {fragments.Count} fragments, {hits} hit something.");
        }

        // Where each shell last glanced off an edge. Its rim can still graze the same edge on the next
        // ticks; that is the same contact, already resolved, not a new one to roll again.
        private static readonly Dictionary<int, Vector3> glanced = new Dictionary<int, Vector3>();
        private static int repeatGlances;

        private static bool RepeatGlance(int id, Vector3 contact, float diameter)
        {
            if (!glanced.TryGetValue(id, out var previous)) return false;
            float reach = Math.Max(0.5f, diameter * 5f);
            if ((contact - previous).sqrMagnitude > reach * reach) return false;
            if (++repeatGlances <= 20) Plugin.Verb($"Volumetric shell: projectile {id} grazed the edge it already glanced off; no second roll.");
            return true;
        }
        private static int positionOffset = -1, velocityOffset = -1;
        private static readonly Dictionary<IntPtr, int> kindByDef = new Dictionary<IntPtr, int>();

        // Probe state for EdgeContact.Evaluate (set right before it runs; main thread only).
        private static Vector3 probeStart;
        private static IntPtr probeDirection, probeMethod;
        private static float probeMax;
        private static IntPtr probeBuffer;

        private static float ProbeBattle(Vector3 lateral)
        {
            if (probeBuffer == IntPtr.Zero) probeBuffer = Marshal.AllocHGlobal(HitSize);
            for (int b = 0; b < HitSize; b++) ((byte*)probeBuffer)[b] = 0;
            Vector3 o = probeStart + lateral;
            return raycastOriginal((IntPtr)(&o), probeDirection, probeMax, probeBuffer, probeMethod) != 0
                ? *(float*)probeBuffer : float.PositiveInfinity;
        }

        private static int KindOf(IntPtr def)
        {
            if (def == IntPtr.Zero) return AmmoKinds.AP;
            if (kindByDef.TryGetValue(def, out int kind)) return kind;
            kind = AmmoKinds.AP;
            try { kind = AmmoKinds.OfTypeId(new ProjectileDefinition(def).ID.Value); } catch { }
            kindByDef[def] = kind;
            return kind;
        }

        private static float Diameter(IntPtr def)
        {
            if (def == IntPtr.Zero) return 0f;
            if (diameterByDef.TryGetValue(def, out float d)) return d;
            try { d = new ProjectileDefinition(def).Diameter; } catch { d = 0f; }
            diameterByDef[def] = d;
            return d;
        }
    }
}
