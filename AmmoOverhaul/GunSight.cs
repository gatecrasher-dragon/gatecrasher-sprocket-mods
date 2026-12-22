using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.AttachedBehaviours;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.UI;
using UnityEngine;

namespace AmmoOverhaul
{
    /*
     * Range marks in the gunner's sight.
     *
     * Each ammo type a cannon carries gets a range table: the shell's flight is simulated with the
     * game's own physics (ProjectileInstance.Update: v += (-v/|v| * drag/mass + gravity) * dt, then
     * p += v * dt, at the fixed time step, drag from ProjectileDefinition.CalculateDragForce). The
     * table holds, for every range step, how far the shell has fallen below the bore line.
     *
     * While scoped, each mark is placed where the shell will be at that range: the point on the
     * bore line at that distance, lowered by the drop, projected through the scope camera. Put the
     * mark for the target's range on the target and the shell hits it. Because the marks come from
     * the gun's actual bore and the camera's actual projection, they follow zoom, gun lag and
     * sight offset by themselves.
     *
     * Several tables (one per ammo type) are drawn as side-by-side columns, each headed by its
     * ammo type's name; more ammo types only need an entry in AmmoTypes().
     */
    internal static class GunSight
    {
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ElevateForRange;

        internal static void Bind(ConfigFile config)
        {
            Enabled = config.Bind("Gun sight", "Show range marks", true,
                "Draws range marks for each ammo type in the gunner's sight, from the shell's simulated drop.");
            ApheConfig.RemoveOrphan(config, "Gun sight", "Disable horizontal convergence");
            ElevateForRange = config.Bind("Gun sight", "Elevate gun for set range", true,
                "Raise the gun for the shell's drop at the range set with the game's convergence keys, so a " +
                "target at that range is hit at the centre of the sight. The sight's range scales show the setting.");
        }

        internal sealed class Mark
        {
            public float Range;   // metres from the muzzle
            public float Along;   // distance along the bore line when the shell is at that range
            public float Drop;    // metres below the bore line
            public bool Major;    // labelled
            public bool Medium;
        }

        internal sealed class RangeTable
        {
            public string Label;
            public int Type;
            public float MuzzleVelocity;
            public float Step, MaxRange;
            public readonly List<Mark> Marks = new();
        }

        private static readonly Dictionary<IntPtr, List<RangeTable>> tables = new();
        private static readonly HashSet<IntPtr> confirmed = new();
        private static readonly HashSet<IntPtr> unresolved = new();
        private static readonly Dictionary<IntPtr, float> retryAt = new();
        private static int lastFound;

        /// <summary>
        /// Tables for the sight in use. The spawn-time tables are rebuilt once on first use: at spawn
        /// the APHE projectile is not registered yet, so its rack type and drag are not known.
        /// </summary>
        internal static List<RangeTable> TablesInUse(Cannon cannon)
        {
            if (cannon == null) return null;
            if (confirmed.Add(cannon.Pointer)) tables.Remove(cannon.Pointer);
            else if (unresolved.Contains(cannon.Pointer) &&
                     (!retryAt.TryGetValue(cannon.Pointer, out float at) || Time.unscaledTime >= at))
                tables.Remove(cannon.Pointer); // no racks were found last time: try again
            bool rebuilding = !tables.ContainsKey(cannon.Pointer);
            var list = TablesFor(cannon);
            if (rebuilding)
            {
                if (lastFound == 0) { unresolved.Add(cannon.Pointer); retryAt[cannon.Pointer] = Time.unscaledTime + 1f; }
                else unresolved.Remove(cannon.Pointer);
            }
            return list;
        }

        /// <summary>Range tables for a cannon, built once (when the tank spawns, or the first time its sight is used).</summary>
        internal static List<RangeTable> TablesFor(Cannon cannon)
        {
            if (cannon == null) return null;
            if (tables.TryGetValue(cannon.Pointer, out var list)) return list;
            list = new List<RangeTable>();
            tables[cannon.Pointer] = list;
            try { Build(cannon, list); }
            catch (Exception e) { Plugin.Logger.LogError($"Range tables could not be built: {e}"); }
            return list;
        }

        private static void Build(Cannon cannon, List<RangeTable> list)
        {
            if (Launchers.Is(cannon)) { BuildLauncher(cannon, list); return; }
            float velocity = 0f;
            try { velocity = cannon.muzzleVelocity; } catch { }
            if (velocity <= 1f) try { velocity = cannon.Blueprint.MuzzleVelocity; } catch { }
            if (velocity <= 1f)
            {
                Plugin.Logger.LogWarning("Range tables: the cannon has no muzzle velocity.");
                return;
            }

            ShellSlotBlueprint slot = null;
            try { slot = cannon.ShellBlueprint; } catch { }

            foreach (var (type, label, entry) in AmmoTypes(cannon, slot))
            {
                // Each ammo type leaves the barrel at its own speed (mass multiplier, see AmmoKinds.VelocityMultiplier).
                float v = velocity * AmmoKinds.VelocityMultiplier(type, slot);
                try { v *= NeckedCase.VelocityFactorFor(slot, cannon.Blueprint, type); } catch { }
                var def = Definition(entry);
                var table = Simulate(label, v, def);
                table.Type = type;
                list.Add(table);
                Plugin.Verb($"Range table {label}: {v:0} m/s, {table.Step:0} m steps to {table.MaxRange:0} m" +
                            (def == null ? " (no projectile data: gravity only)" : $", {def.Mass:0.00} kg") + ": " +
                            string.Join(", ", Sample(table)));
            }
        }

        /// <summary>Launcher rounds: the table comes from the round's own flight, not the gun's muzzle velocity.</summary>
        private static void BuildLauncher(Cannon cannon, List<RangeTable> list)
        {
            var bp = cannon.Blueprint;
            var s = LauncherData.Find(bp);
            float cal = LauncherRuntime.CalibreOf(cannon);
            if (s == null || cal <= 0f) return;
            if (s.Guidance != Guidance.Rocket)
            {
                // Guided rounds fly the sight line: no range table.
                lastFound = 1; // settled: do not retry the rack search
                Plugin.Verb($"Range tables: {GuidanceNames.Label(s.Guidance)} Launcher, no range table.");
                return;
            }
            var spec = MissileSpec.For(s, cal);
            ShellSlotBlueprint slot = null;
            try { slot = cannon.ShellBlueprint; } catch { }
            foreach (var (type, label, entry) in AmmoTypes(cannon, slot))
            {
                var def = Definition(entry);
                var table = SimulateLauncher(label, spec, s.LaunchAngle, def);
                table.Type = type;
                list.Add(table);
                Plugin.Verb($"Range table {label} (Launcher, {spec}): {table.Step:0} m steps to {table.MaxRange:0} m: " +
                            string.Join(", ", Sample(table)));
            }
        }

        /// <summary>
        /// A Launcher round's flight as LauncherFlight flies it. Rockets: launched at the launch angle above the
        /// sight line, speed raised from launch to top speed over the burn while gravity bends the path, then
        /// the game's ballistic flight with drag. Guided rounds hold the sight line while powered.
        /// </summary>
        internal static RangeTable SimulateLauncher(string label, MissileSpec spec, int launchAngle, ProjectileDefinition def)
        {
            bool guided = spec.Guidance != Guidance.Rocket;
            float reach = guided ? spec.StatedRange : 3000f;
            bool longRange = reach > 2500f;
            var table = new RangeTable
            {
                Label = label,
                MuzzleVelocity = spec.LaunchSpeed,
                Step = longRange ? 100f : 50f,
                MaxRange = Math.Max(500f, (float)Math.Floor(reach / 100f) * 100f),
            };
            int majorEvery = longRange ? 5 : 4, mediumEvery = longRange ? 1 : 2;

            if (guided)
            {
                for (int n = 1; n * table.Step <= table.MaxRange + 0.1f; n++)
                    table.Marks.Add(new Mark { Range = n * table.Step, Along = n * table.Step, Drop = 0f, Major = n % majorEvery == 0, Medium = n % mediumEvery == 0 });
                return table;
            }

            float g = 9.81f;
            try { g = Physics.gravity.magnitude; } catch { }
            float dt = 0.02f;
            try { if (Time.fixedDeltaTime > 0f) dt = Time.fixedDeltaTime; } catch { }
            float mass = 0f, minSpeed = 0f, lifetime = 60f;
            if (def != null) try { mass = def.Mass; minSpeed = def.MinSpeed; if (def.Lifetime > 0f) lifetime = def.Lifetime; } catch { }

            double ang = launchAngle * Math.PI / 180.0;
            double x = 0, y = 0, vx = spec.LaunchSpeed * Math.Cos(ang), vy = spec.LaunchSpeed * Math.Sin(ang), t = 0;
            int next = 1;
            bool dragFailed = false;
            while (t < spec.BurnTime + lifetime && next * table.Step <= table.MaxRange + 0.1f)
            {
                double speed = Math.Sqrt(vx * vx + vy * vy);
                double ax = 0, ay = -g;
                bool burning = t < spec.BurnTime;
                if (!burning && mass > 0f && !dragFailed && speed > 1)
                {
                    try { double a = def.CalculateDragForce((float)speed) / mass; ax -= vx / speed * a; ay -= vy / speed * a; }
                    catch { dragFailed = true; }
                }
                vx += ax * dt; vy += ay * dt;
                if (burning)
                {
                    double want = spec.LaunchSpeed + (spec.MaxSpeed - spec.LaunchSpeed) * Math.Min(1.0, t / spec.BurnTime);
                    double s2 = Math.Sqrt(vx * vx + vy * vy);
                    if (s2 > 1e-6) { vx *= want / s2; vy *= want / s2; }
                }
                else if (speed <= minSpeed || speed < 1) break;
                double px = x, py = y;
                x += vx * dt; y += vy * dt;
                t += dt;
                if (vx <= 0) break;
                while (next * table.Step <= table.MaxRange + 0.1f && x >= next * table.Step)
                {
                    float range = next * table.Step;
                    double f = (range - px) / Math.Max(1e-6, x - px);
                    double yy = py + (y - py) * f;
                    table.Marks.Add(new Mark { Range = range, Along = range, Drop = (float)-yy, Major = next % majorEvery == 0, Medium = next % mediumEvery == 0 });
                    next++;
                }
            }
            return table;
        }

        private static IEnumerable<string> Sample(RangeTable t)
        {
            foreach (var m in t.Marks)
                if (m.Major) yield return $"{m.Range:0} m drop {m.Drop:0.00} m";
        }

        /// <summary>
        /// The ammo types this cannon carries (racks of its shell size), in dropdown order, each with
        /// its projectile entry. A cannon with no racks found shows the default (AP) table.
        /// </summary>
        private static List<(int, string, ShellBlueprint)> AmmoTypes(Cannon cannon, ShellSlotBlueprint slot)
        {
            var types = new SortedSet<int>();
            int found = 0;
            try
            {
                // In battle: the racks this cannon's loader actually uses, by the projectile type they hold.
                if (Restock.TaskByWeapon.TryGetValue(cannon.gameObject.GetInstanceID(), out var task) && task != null)
                {
                    foreach (var r in Restock.RacksOf(task))
                    {
                        if (r.Kind == RackKind.Charge) continue;
                        int stored = 0, spawn = 0, typeId = -1;
                        try { stored = r.Behaviour.AmountStored; spawn = Restock.SpawnStock(r.Behaviour); typeId = r.Behaviour.StoredTypeID.Value; } catch { }
                        int type = AmmoKinds.OfTypeId(typeId);
                        Plugin.Verb($"Range tables: {r.Kind} rack at {r.Distance:0.00} m holds {stored} (spawned with {spawn}), projectile type {typeId} = {AmmoLabel(type)}.");
                        if (stored <= 0 && spawn <= 0) continue; // empty rack: no ammo of its type on board
                        types.Add(type);
                        found++;
                    }
                }
            }
            catch (Exception e) { Plugin.Verb($"Range tables: loader rack search failed ({e.Message})."); }
            if (found == 0)
            try
            {
                var root = cannon.VehicleRoot;
                int size = cannon.ShellSizeBlueprintID;
                if (root != null)
                    foreach (var rack in root.GetComponentsInChildren<AmmoRack>(true))
                    {
                        if (rack == null) continue;
                        try { if (rack.ShellSizeBlueprintID != size) continue; } catch { continue; }
                        if (RackKinds.Of(rack) == RackKind.Charge) continue;
                        int capacity = 0;
                        try { capacity = rack.Capacity; } catch { }
                        if (capacity <= 0) continue;
                        int type = AmmoCapacity.AmmoTypeOf(rack, slot);
                        try
                        {
                            // In battle the rack's stored projectile type is authoritative.
                            var b = rack.behaviour;
                            if (b != null && AmmoKinds.OfTypeId(b.StoredTypeID.Value) != AmmoKinds.AP) type = AmmoKinds.OfTypeId(b.StoredTypeID.Value);
                        }
                        catch { }
                        types.Add(type);
                        found++;
                    }
            }
            catch (Exception e) { Plugin.Verb($"Range tables: rack search failed ({e.Message})."); }
            Plugin.Verb($"Range tables: {found} projectile/round rack(s) for this cannon, ammo types [{string.Join(", ", types)}].");
            lastFound = found;
            if (types.Count == 0) types.Add(0);

            var result = new List<(int, string, ShellBlueprint)>();
            foreach (int t in types)
            {
                ShellBlueprint entry = AmmoKinds.Entry(slot, t);
                if (entry == null && t == 0)
                    try { var l = slot?.generatedProjectileBlueprint; if (l != null && l.Length > 0) entry = l[0]; } catch { }
                result.Add((t, AmmoLabel(t), entry));
            }
            return result;
        }

        internal static string AmmoLabel(int type) => AmmoKinds.Label(type);

        /// <summary>Speed after flying this far, with the game's drag (flat fire; gravity barely changes the speed).</summary>
        internal static float SpeedAt(float muzzleVelocity, ProjectileDefinition def, float range)
        {
            float mass = 0f;
            try { if (def != null) mass = def.Mass; } catch { }
            if (mass <= 0f || range <= 0f) return muzzleVelocity;
            const float dt = 0.005f;
            double x = 0, v = muzzleVelocity;
            try
            {
                for (int i = 0; i < 200000 && x < range && v > 1; i++)
                {
                    double a = def.CalculateDragForce((float)v) / mass;
                    double step = Math.Min(dt, (range - x) / v);
                    x += v * step;
                    v -= a * step;
                }
            }
            catch { }
            return (float)Math.Max(0, v);
        }

        internal static ProjectileDefinition Definition(ShellBlueprint entry)
        {
            if (entry == null) return null;
            try
            {
                var register = IProjectileTypeRegister.Instance;
                if (register != null && register.TryGet(entry.ProjectileTypeGuid, out IProjectileType type) && type != null)
                    return type.TryCast<ProjectileDefinition>();
            }
            catch (Exception e) { Plugin.Verb($"Range tables: projectile lookup failed ({e.Message})."); }
            return null;
        }

        /// <summary>Flat-fire flight with the game's integration; records the drop at every range step.</summary>
        internal static RangeTable Simulate(string label, float muzzleVelocity, ProjectileDefinition def)
        {
            bool fast = muzzleVelocity >= 1000f;
            var table = new RangeTable
            {
                Label = label,
                MuzzleVelocity = muzzleVelocity,
                Step = fast ? 100f : 50f,
                MaxRange = fast ? 5000f : 2000f,
            };
            int majorEvery = fast ? 5 : 4;  // labels every 500 m / 200 m
            int mediumEvery = fast ? 1 : 2; // longer ticks every 100 m

            float g = 9.81f;
            try { g = Physics.gravity.magnitude; } catch { }
            float dt = 0.02f;
            try { if (Time.fixedDeltaTime > 0f) dt = Time.fixedDeltaTime; } catch { }
            float mass = 0f, minSpeed = 0f, lifetime = 60f;
            if (def != null)
            {
                try { mass = def.Mass; minSpeed = def.MinSpeed; if (def.Lifetime > 0f) lifetime = def.Lifetime; } catch { }
            }

            // x along the bore line, y up from it (world down ~ perpendicular for near-flat fire).
            double x = 0, y = 0, vx = muzzleVelocity, vy = 0, t = 0;
            int next = 1;
            bool dragFailed = false;
            while (t < lifetime && next * table.Step <= table.MaxRange + 0.1f)
            {
                double speed = Math.Sqrt(vx * vx + vy * vy);
                if (speed <= minSpeed || speed < 1) break;
                double ax = 0, ay = -g;
                if (mass > 0f && !dragFailed)
                {
                    try
                    {
                        double a = def.CalculateDragForce((float)speed) / mass;
                        ax -= vx / speed * a;
                        ay -= vy / speed * a;
                    }
                    catch (Exception e)
                    {
                        dragFailed = true;
                        Plugin.Verb($"Range tables: drag unavailable ({e.Message}); using gravity only.");
                    }
                }
                vx += ax * dt; vy += ay * dt;
                double px = x, py = y;
                x += vx * dt; y += vy * dt;
                t += dt;
                while (next * table.Step <= table.MaxRange + 0.1f && x >= next * table.Step)
                {
                    float range = next * table.Step;
                    double f = (range - px) / Math.Max(1e-6, x - px);
                    double yy = py + (y - py) * f;
                    table.Marks.Add(new Mark
                    {
                        Range = range,
                        Along = range,
                        Drop = (float)-yy,
                        Major = next % majorEvery == 0,
                        Medium = next % mediumEvery == 0,
                    });
                    next++;
                }
            }
            return table;
        }

        // --- live sight state ----------------------------------------------------------------

        // The scope overlay plugin is captured when the player's tank spawns (Initiate). Its per-frame
        // ControlLateUpdate must not be patched: it takes a small struct by value (VehicleControlContext),
        // which the IL2CPP detour mishandles - that crashed the game on entering the sight.
        private static ScopeOverlayVehicleControllerPlugin scopePlugin;
        private static ScopeController scopeController;
        private static IntPtr scopeControllerPtr;
        private static readonly HashSet<string> breadcrumbs = new();

        /// <summary>Logs each step of the sight lookup once, so a crash shows how far it got.</summary>
        private static void Step(string text)
        {
            if (breadcrumbs.Add(text)) Plugin.Verb($"Range marks: {text}");
        }

        internal static void SetPlugin(ScopeOverlayVehicleControllerPlugin plugin)
        {
            scopePlugin = plugin;
            scopeController = null;
            scopeControllerPtr = IntPtr.Zero;
        }

        /// <summary>The cannon whose sight the player is looking through, or null when not scoped.</summary>
        internal static Cannon ScopedCannon(out Transform weapon)
        {
            weapon = null;
            var plugin = scopePlugin;
            if (plugin == null || plugin.WasCollected) return null;
            var c = plugin.controller;
            if (c == null) return null;
            if (scopeController == null || scopeControllerPtr != c.Pointer)
            {
                Step("reading the scope controller");
                scopeControllerPtr = c.Pointer;
                scopeController = c.TryCast<ScopeController>();
                Step(scopeController == null ? "the scope controller is not the expected type" : "scope controller found");
            }
            var sc = scopeController;
            if (sc == null || !sc.Scoped) return null;
            Step("scoped; reading the active sight");
            var sightRef = sc.activeSight;
            if (sightRef == null) return null;
            var sight = sightRef.TryCast<GunnerSight>();
            if (sight == null) { Step("the active sight is not a GunnerSight"); return null; }
            weapon = sight.LinkedWeapon;
            if (weapon == null) { Step("the sight has no linked weapon"); return null; }
            var cannon = CannonOf(weapon);
            Step(cannon == null ? "no cannon on the sight's linked weapon" : "sight's cannon found");
            return cannon;
        }
        /// <summary>The player's scope controller (also when not looking through the sight).</summary>
        internal static ScopeController Controller()
        {
            var plugin = scopePlugin;
            if (plugin == null || plugin.WasCollected) return null;
            var c = plugin.controller;
            return c?.TryCast<ScopeController>();
        }

        /// <summary>The weapon of the player's active sight, scoped or not.</summary>
        internal static Transform ActiveWeapon()
        {
            try
            {
                var sight = Controller()?.activeSight?.TryCast<GunnerSight>();
                return sight?.LinkedWeapon;
            }
            catch { return null; }
        }

        internal static Cannon CannonOf(Transform weapon)
        {
            var cannon = weapon.GetComponent<Cannon>();
            if (cannon == null) cannon = weapon.GetComponentInParent<Cannon>();
            if (cannon == null) cannon = weapon.GetComponentInChildren<Cannon>();
            return cannon;
        }

        /// <summary>Builds the tables for every sight's cannon as the player's tank spawns.</summary>
        internal static void BuildForVehicle(GameObject vehicle)
        {
            if (vehicle == null) return;
            foreach (var sight in vehicle.GetComponentsInChildren<GunnerSight>(true))
            {
                try
                {
                    var weapon = sight?.LinkedWeapon;
                    if (weapon == null) continue;
                    var cannon = CannonOf(weapon);
                    if (cannon != null) NoteVehicleTables(TablesFor(cannon));
                }
                catch (Exception e) { Plugin.Verb($"Range tables for a sight failed: {e.Message}"); }
            }
        }

        // --- gun aim: range setting and horizontal convergence -------------------------------

        /// <summary>The range set with the game's convergence keys, clamped to the table.</summary>
        internal static float SetRange(RangeTable table)
        {
            float d = 0f;
            try { d = scopeController?.gunConverganceDistance ?? 0f; } catch { }
            if (table != null) d = Mathf.Clamp(d, 0f, table.MaxRange);
            return Math.Max(0f, d);
        }

        /// <summary>Drop below the bore line at a range, interpolated from the table (0 at the muzzle).</summary>
        internal static float DropAt(RangeTable table, float range)
        {
            if (table == null || table.Marks.Count == 0 || range <= 0f) return 0f;
            float prevR = 0f, prevD = 0f;
            foreach (var m in table.Marks)
            {
                if (m.Range >= range)
                {
                    float f = (range - prevR) / Math.Max(1e-3f, m.Range - prevR);
                    return prevD + (m.Drop - prevD) * f;
                }
                prevR = m.Range; prevD = m.Drop;
            }
            return prevD;
        }

        /// <summary>Superelevation (radians) the gun needs above the sight line for a range.</summary>
        internal static float AngleAt(RangeTable table, float range) =>
            range <= 0f ? 0f : Mathf.Atan2(DropAt(table, range), range);

        /// <summary>
        /// The table the gun is laid for: the ammo type in the breech (or about to be), else the first.
        /// </summary>
        internal static RangeTable ActiveTable(Cannon cannon, List<RangeTable> list)
        {
            if (list == null || list.Count == 0) return null;
            int type = BreechType(cannon);
            foreach (var table in list) if (table.Type == type) return table;
            return list[0];
        }

        /// <summary>Ammo type in the cannon's breech (or being loaded), or -1 when not known.</summary>
        internal static int BreechType(Cannon cannon)
        {
            try
            {
                if (cannon == null || !Restock.TaskByWeapon.TryGetValue(cannon.gameObject.GetInstanceID(), out var task) || task == null)
                    return -1;
                if (Loading.LoadedType.TryGetValue(task.Pointer, out int t)) return t;
                // No load seen by the mod yet (the round the tank spawned with): the rack the loader took it from.
                var rack = task.rack?.TryCast<AmmoRackBehaviour>();
                if (rack != null) return AmmoKinds.OfTypeId(rack.StoredTypeID.Value);
            }
            catch { }
            return -1;
        }

        private static int correctionFrame = -1;
        private static bool correctionValid;
        private static Vector3 correctionAim;
        private static float correctionDrop, correctionTolerance;
        private static readonly HashSet<string> diagnosed = new();
        private static float loggedRange = -1f;

        private static bool PrepareCorrection()
        {
            if (correctionFrame == Time.frameCount) return correctionValid;
            correctionFrame = Time.frameCount;
            correctionValid = false;
            if (ElevateForRange == null || !ElevateForRange.Value) return false;
            var cannon = ScopedCannon(out _);
            if (cannon == null || scopeController == null) return false;

            var list = TablesInUse(cannon);
            var table = ActiveTable(cannon, list);
            if (table == null) return false;
            float range = SetRange(table);
            correctionDrop = DropAt(table, range);
            correctionAim = scopeController.scopeAimPoint;
            // The gun layer's target trails the sight's aim point slightly (it is set earlier in the
            // frame); anything this close is the player's gun being laid on the sight.
            correctionTolerance = Math.Max(3f, range * 0.05f);
            if (Mathf.Abs(range - loggedRange) > 1f)
            {
                loggedRange = range;
                Plugin.Verb($"Range set to {range:0} m ({table.Label}): gun raised {correctionDrop:0.00} m at the target, " +
                            $"{AngleAt(table, range) * 1000f:0.0} mrad.");
            }
            correctionValid = Math.Abs(correctionDrop) > 1e-4f; // negative: the round climbs above the line (launch angle)
            return correctionValid;
        }

        internal struct SavedAim
        {
            public bool Changed;
            public Vector3 Value;
        }

        /// <summary>
        /// Raises the gun layer's target by the shell's drop at the set range, just before the layer
        /// aims. The game's own target is kept as the reference (no sideways convergence change) and
        /// restored afterwards, so a target the game sets only once is never raised twice.
        /// </summary>
        internal static SavedAim CorrectGunLayer(Sprocket.Vehicles.CrewSystems.GunLayer layer)
        {
            var saved = new SavedAim();
            if (layer.mode != Sprocket.Vehicles.CrewSystems.GunLayer.AimMode.Position)
            {
                if (layer.mode == Sprocket.Vehicles.CrewSystems.GunLayer.AimMode.Direction) Diagnose("a gun layer aims by direction (not corrected)");
                return saved;
            }
            if (!PrepareCorrection()) return saved;
            Vector3 target = layer.targetPosition;
            float off = (target - correctionAim).magnitude;
            if (off > correctionTolerance)
            {
                Diagnose("a gun layer's target is away from the sight's aim point (another vehicle or weapon): not corrected");
                return saved;
            }
            Diagnose("the gun is being raised for the set range");
            saved = new SavedAim { Changed = true, Value = target };
            layer.targetPosition = target + Vector3.up * correctionDrop;
            return saved;
        }

        internal static void Restore(Sprocket.Vehicles.CrewSystems.GunLayer layer, SavedAim saved)
        {
            if (saved.Changed) layer.targetPosition = saved.Value;
        }

        private static void Diagnose(string text)
        {
            if (diagnosed.Add(text)) Plugin.Verb($"Gun aim correction: {text}.");
        }

        // --- range setting limits ------------------------------------------------------------

        /// <summary>Battle zero: the lowest range setting, and the setting on spawning.</summary>
        internal const float MinRange = 100f;
        private static float maxRange = 2000f;
        private static IntPtr zeroed;

        internal static float Clamp(float value) => Mathf.Clamp(value, MinRange, Math.Max(MinRange, maxRange));

        /// <summary>Sets the range (the game's convergence distance) and tells the game's display.</summary>
        internal static void SetConvergence(ScopeController sc, float value)
        {
            sc.gunConverganceDistance = value;
            try { sc.GunConverganceChanged?.Invoke(value); } catch { }
        }

        private static void UpdateMaxRange(List<RangeTable> list)
        {
            if (list == null || list.Count == 0) return;
            float max = 0f;
            foreach (var t in list) max = Math.Max(max, t.MaxRange);
            if (max > 0f && Math.Abs(max - maxRange) > 0.5f)
            {
                maxRange = max;
                Plugin.Verb($"Range setting limits: {MinRange:0} m to {maxRange:0} m.");
            }
        }

        /// <summary>Zeroes the range at 100 m on a new tank and keeps it within this cannon's limits.</summary>
        internal static void EnforceLimits()
        {
            var plugin = scopePlugin;
            if (plugin == null || plugin.WasCollected) return;
            var c = plugin.controller;
            var sc = c?.TryCast<ScopeController>();
            if (sc == null) return;
            var cannon = ScopedCannon(out _);
            if (cannon != null) UpdateMaxRange(TablesInUse(cannon));
            if (zeroed != sc.Pointer)
            {
                zeroed = sc.Pointer;
                SetConvergence(sc, MinRange);
                Plugin.Verb($"Range set to battle zero ({MinRange:0} m).");
                return;
            }
            float d = sc.gunConverganceDistance, clamped = Clamp(d);
            if (Mathf.Abs(clamped - d) > 0.01f) SetConvergence(sc, clamped);
        }

        internal static void NoteVehicleTables(List<RangeTable> list) => UpdateMaxRange(list);
        private static readonly HashSet<IntPtr> boreChecked = new();
        private static readonly HashSet<string> tableChecks = new();

        /// <summary>Logs (once per case) when a shot leaves with a different type or speed than the table the gun was laid with.</summary>
        private static void CheckTable(Cannon cannon, float speed, int kind)
        {
            var table = ActiveTable(cannon, TablesInUse(cannon));
            if (table == null) return;
            if (table.Type != kind)
            {
                if (tableChecks.Add($"type {kind} {table.Type}"))
                    Plugin.Verb($"Range marks: {AmmoKinds.Label(kind)} fired with the gun laid for {table.Label} (breech type {BreechType(cannon)}).");
            }
            else if (Math.Abs(speed - table.MuzzleVelocity) > table.MuzzleVelocity * 0.03f && tableChecks.Add($"speed {kind}"))
                Plugin.Verb($"Range marks: {table.Label} left at {speed:0} m/s, its table assumes {table.MuzzleVelocity:0} m/s.");
        }

        /// <summary>One-off check that the sight's weapon transform points along the shell's launch direction.</summary>
        internal static void OnLaunch(Vector3 velocity, int kind, bool fresh)
        {
            try
            {
                var cannon = ScopedCannon(out var weapon);
                if (cannon == null) return;
                // Only shots along this gun's bore are the player's (every launch passes through here).
                if (fresh && weapon != null && Vector3.Angle(weapon.forward, velocity) < 1.5f) CheckTable(cannon, velocity.magnitude, kind);
                if (!boreChecked.Add(cannon.Pointer)) return;
                float angle = Vector3.Angle(weapon.forward, velocity);
                Plugin.Verb($"Range marks: bore check - launch {velocity.magnitude:0} m/s, {angle:0.00} deg from the sight's weapon axis.");
            }
            catch { }
        }
    }

    /// <summary>
    /// GunLayer.ExecuteUpdateEnd turns the layer's target into an aim for the turret or laying drive;
    /// the target is corrected for the set range and parallel convergence only for that call.
    /// </summary>
    [HarmonyPatch(typeof(Sprocket.Vehicles.CrewSystems.GunLayer), nameof(Sprocket.Vehicles.CrewSystems.GunLayer.ExecuteUpdateEnd))]
    internal static class GunLayerAimPatch
    {
        private static bool failed;

        private static void Prefix(Sprocket.Vehicles.CrewSystems.GunLayer __instance, out GunSight.SavedAim __state)
        {
            __state = default;
            if (failed) return;
            try { __state = GunSight.CorrectGunLayer(__instance); }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Gun aim correction disabled: {e.Message}");
            }
        }

        private static void Postfix(Sprocket.Vehicles.CrewSystems.GunLayer __instance, GunSight.SavedAim __state)
        {
            try { GunSight.Restore(__instance, __state); } catch { }
        }
    }
    /// <summary>The game clamps the range to fixed limits; use 100 m to the cannon's longest range table.</summary>
    [HarmonyPatch(typeof(ScopeController), nameof(ScopeController.SetGunConvergance))]
    internal static class ConvergenceLimitsPatch
    {
        private static bool Prefix(ScopeController __instance, float value)
        {
            try
            {
                if (GunSight.Enabled == null || !GunSight.Enabled.Value) return true;
                GunSight.SetConvergence(__instance, GunSight.Clamp(value));
                return false;
            }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(ScopeOverlayVehicleControllerPlugin), nameof(ScopeOverlayVehicleControllerPlugin.Initiate))]
    internal static class ScopeInitiatePatch
    {
        private static void Postfix(ScopeOverlayVehicleControllerPlugin __instance, IVehicleController vc)
        {
            GunSight.SetPlugin(__instance);
            try { GunSight.BuildForVehicle(vc?.ControlledVehicleGameObject); }
            catch (Exception e) { Plugin.Verb($"Range tables at spawn failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// Range scales in the style of a sliding-scale tank sight: one vertical scale per ammo type, set
    /// off to the left and right of the centre so the view stays clear. A fixed horizontal index line
    /// runs across at the sight's centre; each scale slides so the range set with the game's
    /// convergence keys sits on the index line, and the gun is raised to match (GunSight.CorrectGunLayer).
    /// Mark spacing follows the gun's superelevation for each range. Numbers are hundreds of metres.
    /// Lines are uGUI Images, numbers IMGUI labels.
    /// </summary>
    public class GunSightOverlay : MonoBehaviour
    {
        public GunSightOverlay(IntPtr ptr) : base(ptr) { }

        private static readonly Color Ink = Color.black;

        // Same colours as the restock indicator: white fill over a faint dark track.
        private static readonly Color Ui = Color.white;
        private static readonly Color Track = new Color(0f, 0f, 0f, 0.35f);

        private struct Line { public Vector2 Centre; public Vector2 Size; public bool Hud; public bool Track; }
        private struct Label { public Vector2 Pos; public string Text; public TextAnchor Anchor; public bool Bold; public bool Hud; }

        private GameObject canvasObject;
        private readonly List<UnityEngine.UI.Image> images = new();
        private readonly List<Line> lines = new();
        private readonly List<Label> labels = new();
        private GUIStyle style;
        private string lastCamera;
        private bool failed;

        private bool finderFailed;

        private void Update()
        {
            if (finderFailed) return;
            try { RangeFinder.Update(); }
            catch (Exception e)
            {
                finderFailed = true;
                Plugin.Logger.LogError($"Range finder disabled: {e}");
            }
        }

        private void LateUpdate()
        {
            if (failed) return;
            lines.Clear();
            labels.Clear();
            try
            {
                LayoutRangeFinder();
                if (GunSight.Enabled != null && GunSight.Enabled.Value)
                {
                    try { GunSight.EnforceLimits(); } catch (Exception e) { Plugin.Verb($"Range limits failed: {e.Message}"); }
                    var cannon = GunSight.ScopedCannon(out _);
                    if (cannon != null && SightCamera() != null)
                    {
                        LayoutCrosshair();
                        var list = GunSight.TablesInUse(cannon);
                        if (list != null && list.Count > 0) Layout(cannon, list);
                    }
                }
                int used = 0;
                foreach (var l in lines) Draw(used++, l);
                for (int i = used; i < images.Count; i++)
                    if (images[i].gameObject.activeSelf) images[i].gameObject.SetActive(false);
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Range scales disabled: {e}");
                foreach (var img in images) if (img != null) img.gameObject.SetActive(false);
            }
        }

        private void Layout(Cannon cannon, List<GunSight.RangeTable> list)
        {
            float h = Screen.height, cx = Screen.width * 0.5f, cy = h * 0.5f;
            float reach = h * 0.42f;            // keep inside the scope's circle
            float firstColumn = h * 0.20f;      // distance of the nearest scales from the centre
            float columnStep = 64f;
            var active = GunSight.ActiveTable(cannon, list);

            // Index line, broken around the centre so the aiming area stays clear.
            float gap = h * 0.08f, lineEnd = firstColumn + (list.Count + 1) / 2 * columnStep + 20f;
            lines.Add(new Line { Centre = new Vector2(cx - (gap + lineEnd) / 2f, cy), Size = new Vector2(lineEnd - gap, 1f) });
            lines.Add(new Line { Centre = new Vector2(cx + (gap + lineEnd) / 2f, cy), Size = new Vector2(lineEnd - gap, 1f) });

            // Pixels per radian: the longest scale spans 34% of the screen height above zero.
            float maxAngle = 1e-4f;
            foreach (var t in list)
                foreach (var m in t.Marks) maxAngle = Math.Max(maxAngle, Math.Abs(GunSight.AngleAt(t, m.Range))); // a launch angle puts marks above the line
            float scale = h * 0.34f / maxAngle;

            for (int i = 0; i < list.Count; i++)
            {
                var table = list[i];
                bool left = i % 2 == 0;
                float x = cx + (left ? -1f : 1f) * (firstColumn + i / 2 * columnStep);
                float setAngle = GunSight.AngleAt(table, GunSight.SetRange(table));
                bool fast = table.Step >= 100f;

                // Zero mark, then every range step.
                AddMark(x, cy + (0f - setAngle) * scale, 6f, "0", left, cy, reach);
                foreach (var m in table.Marks)
                {
                    float y = cy + (GunSight.AngleAt(table, m.Range) - setAngle) * scale;
                    float half = m.Major ? 6f : m.Medium ? 4f : 2.5f;
                    string text = m.Major ? (m.Range / 100f).ToString("0") : null;
                    AddMark(x, y, half, text, left, cy, reach);
                }

                // Ammo name under the scale, at a fixed place below the index line; the loaded type underlined.
                var namePos = new Vector2(x, cy - 30f);
                labels.Add(new Label { Pos = namePos, Text = table.Label, Anchor = TextAnchor.MiddleCenter, Bold = table == active });
                if (table == active)
                    lines.Add(new Line { Centre = namePos + new Vector2(0f, -9f), Size = new Vector2(Math.Max(18f, table.Label.Length * 8f), 1f) });
            }
        }

        /// <summary>1 mm in screen pixels (96 dpi when the screen does not report its density).</summary>
        private static float Millimetre()
        {
            float dpi = 0f;
            try { dpi = Screen.dpi; } catch { }
            if (dpi < 40f || dpi > 1000f) dpi = 96f;
            return dpi / 25.4f;
        }

        /// <summary>Fixed 1 px aiming cross at the centre of the sight: the sight line, where the set range hits.</summary>
        private void LayoutCrosshair()
        {
            float thick = 1f; // same as the scale lines
            float length = Mathf.Round(Millimetre() * 8f);
            var c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            lines.Add(new Line { Centre = c, Size = new Vector2(length, thick) });
            lines.Add(new Line { Centre = c, Size = new Vector2(thick, length) });
        }

        /// <summary>Range finder progress bar and result, below the centre of the screen.</summary>
        private void LayoutRangeFinder()
        {
            // Off to the right, outside the sight's circle, level with its centre.
            float cx = Mathf.Min(Screen.width * 0.5f + Screen.height * 0.58f, Screen.width - 110f), y = Screen.height * 0.5f;
            if (RangeFinder.Measuring)
            {
                const float w = 96f, hgt = 12f;
                float p = RangeFinder.Duration <= 0f ? 1f : Mathf.Clamp01((Time.time - RangeFinder.Started) / RangeFinder.Duration);
                // Faint full-length track, then the white fill growing from the left.
                lines.Add(new Line { Centre = new Vector2(cx, y), Size = new Vector2(w, hgt), Track = true });
                float fill = Mathf.Round(w * p);
                if (fill >= 1f)
                    lines.Add(new Line { Centre = new Vector2(cx - w / 2f + fill / 2f, y), Size = new Vector2(fill, hgt), Hud = true });
                FinderText("Ranging", new Vector2(cx, y + 18f), false);
                return;
            }
            if (RangeFinder.Message != null && Time.time < RangeFinder.MessageUntil)
            {
                FinderText(RangeFinder.Message, new Vector2(cx, y), true);
                return;
            }
            FinderText(null, default, false);
        }

        // Range finder text in the font of the game's reload timer (a copy of LoadProgressDisplay's
        // timer text); IMGUI text is the fallback until that display exists.
        private TMPro.TMP_Text finderText;
        private float finderTextSearch = -10f;
        private bool finderTextFailed;

        private void FinderText(string text, Vector2 pos, bool bold)
        {
            if (text != null && !finderTextFailed && finderText == null && Time.unscaledTime - finderTextSearch > 2f)
            {
                finderTextSearch = Time.unscaledTime;
                try { CreateFinderText(); }
                catch (Exception e)
                {
                    finderTextFailed = true;
                    Plugin.Logger.LogWarning($"Range finder text: the reload timer font could not be used ({e.Message}).");
                }
            }
            if (finderText != null && !finderText.WasCollected)
            {
                var go = finderText.gameObject;
                if (text == null) { if (go.activeSelf) go.SetActive(false); return; }
                if (!go.activeSelf) go.SetActive(true);
                if (finderText.text != text) finderText.text = text;
                finderText.fontStyle = bold ? TMPro.FontStyles.Bold : TMPro.FontStyles.Normal;
                finderText.rectTransform.anchoredPosition = pos;
                return;
            }
            if (text != null)
                labels.Add(new Label { Pos = pos, Text = text, Anchor = TextAnchor.MiddleCenter, Bold = bold, Hud = true });
        }

        private void CreateFinderText()
        {
            var display = UnityEngine.Object.FindObjectOfType<Sprocket.Cannons.UI.LoadProgressDisplay>();
            var source = display != null ? display.mainTimerDisplay : null;
            if (source == null) return; // not in battle yet: try again later
            EnsureCanvas();
            var copy = UnityEngine.Object.Instantiate(source.gameObject, canvasObject.transform, false);
            copy.name = "AmmoOverhaul Range Finder Text";
            // Only the text itself is wanted: drop any children (bars, icons) that came with it.
            for (int i = copy.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(copy.transform.GetChild(i).gameObject);
            var text = copy.GetComponent<TMPro.TMP_Text>();
            var rt = text.rectTransform;
            rt.anchorMin = rt.anchorMax = Vector2.zero; // screen pixels from the bottom-left
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
            rt.sizeDelta = new Vector2(320f, 40f);
            text.alignment = TMPro.TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.color = Color.white;
            text.raycastTarget = false;
            finderText = text;
            copy.SetActive(false);
            string font = text.font != null ? text.font.name : "?";
            Plugin.Verb($"Range finder text: using the reload timer font '{font}', size {text.fontSize:0}.");
        }

        private void AddMark(float x, float y, float half, string text, bool left, float cy, float reach)
        {
            if (Mathf.Abs(y - cy) > reach) return;
            if (Mathf.Abs(y - cy) < 9f && text == null && half < 6f) { } // keep: the set range may sit between labels
            lines.Add(new Line { Centre = new Vector2(x, y), Size = new Vector2(half * 2f, 1f) });
            if (text != null)
                labels.Add(new Label
                {
                    Pos = new Vector2(left ? x - half - 3f : x + half + 3f, y),
                    Text = text,
                    Anchor = left ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft,
                });
        }

        private Camera SightCamera()
        {
            var cam = Camera.main;
            if (cam != null && cam.name != lastCamera)
            {
                lastCamera = cam.name;
                Plugin.Verb($"Range scales: drawing through camera '{cam.name}' (fov {cam.fieldOfView:0.0}).");
            }
            return cam;
        }

        private void Draw(int i, Line l)
        {
            EnsureCanvas();
            while (images.Count <= i)
            {
                var go = new GameObject("Range scale line");
                go.transform.SetParent(canvasObject.transform, false);
                var rt = go.AddComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = Vector2.zero; // screen pixels from the bottom-left
                rt.pivot = new Vector2(0.5f, 0.5f);
                var img = go.AddComponent<UnityEngine.UI.Image>();
                img.color = Ink;
                img.raycastTarget = false;
                images.Add(img);
            }
            var image = images[i];
            if (!image.gameObject.activeSelf) image.gameObject.SetActive(true);
            var colour = l.Track ? Track : l.Hud ? Ui : Ink;
            if (image.color != colour) image.color = colour;
            var r = image.rectTransform;
            r.anchoredPosition = new Vector2(Mathf.Round(l.Centre.x), Mathf.Round(l.Centre.y) + 0.5f); // crisp 1 px lines
            r.sizeDelta = l.Size;
        }

        private void EnsureCanvas()
        {
            if (canvasObject != null) return;
            canvasObject = new GameObject("AmmoOverhaul Range Scales Canvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasObject);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
        }

        private void OnGUI()
        {
            if (failed || labels.Count == 0) return;
            try
            {
                if (Event.current == null || Event.current.type != EventType.Repaint) return;
                style ??= new GUIStyle { fontSize = 11 };
                style.normal.textColor = Ink;
                const float w = 60f, hgt = 14f, wide = 320f;
                foreach (var l in labels)
                {
                    float y = Screen.height - l.Pos.y - hgt / 2f; // IMGUI y runs down
                    float bw = l.Anchor == TextAnchor.MiddleCenter ? wide : w;
                    float x = l.Anchor == TextAnchor.MiddleRight ? l.Pos.x - bw : l.Anchor == TextAnchor.MiddleLeft ? l.Pos.x : l.Pos.x - bw / 2f;
                    style.alignment = l.Anchor;
                    style.fontStyle = l.Bold ? FontStyle.Bold : FontStyle.Normal;
                    style.normal.textColor = l.Hud ? Ui : Ink;
                    GUI.Label(new Rect(x, y, bw, hgt), l.Text, style);
                }
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Logger.LogError($"Range scale labels disabled: {e.Message}");
            }
        }
    }
}