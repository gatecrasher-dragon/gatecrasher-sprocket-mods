using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AmmoOverhaul
{
    /// <summary>Flight figures of one Launcher's round (from the single formula, per guidance type).</summary>
    internal sealed class MissileSpec
    {
        public Guidance Guidance;
        public float Calibre, Mass, MaxSpeed, LaunchSpeed, BoostTime, BurnTime, StatedRange, AccelCap, Omega, Dispersion;

        private static readonly float[] RefMass = { 0f, 10.2f, 11.9f, 13.4f, 18.1f };
        private static readonly float[] RefPropellant = { 0f, 0.634f, 1.3f, 1.3f, 1.3f };
        private static readonly float[] Speed = { 0f, 140f, 250f, 300f, 180f };
        private static readonly float[] RefRange = { 0f, 3000f, 3600f, 4000f, 4200f };
        private static readonly float[] Omegas = { 0f, 1.0f, 1.6f, 2.0f, 1.5f };

        internal static MissileSpec For(LauncherSettings s, float calibreM)
        {
            var g = s.Guidance;
            var spec = new MissileSpec { Guidance = g, Calibre = calibreM };
            float k = s.PropellantLength;
            if (g == Guidance.Rocket)
            {
                // FFAR reference: 8.0 kg at 70 mm, 5.9 kg of it motor, 701 m/s (motor x2 included).
                float scale = Mathf.Pow(calibreM / 0.07f, 3f);
                float dry = 2.1f, prop = 5.9f * k;
                spec.Mass = (dry + prop) * scale;
                spec.MaxSpeed = 524f * Mathf.Log((dry + prop) / dry);
                spec.LaunchSpeed = 50f;
                spec.BurnTime = 0.8f * k;
                spec.BoostTime = spec.BurnTime;
                spec.StatedRange = 0f;
                // Dispersion: a U-curve in mass, best at the 150 mm mass, poor at 70 mm and 300 mm.
                float m70 = 8.0f, m150 = 8.0f * Mathf.Pow(150f / 70f, 3f);
                float x = Mathf.Log(spec.Mass / m150) / Mathf.Log(m70 / m150);
                spec.Dispersion = Math.Max(0f, LauncherConfig.RocketDispersion.Value) * x * x;
                return spec;
            }
            int i = (int)g;
            float sc = Mathf.Pow(calibreM / 0.125f, 3f);
            spec.Mass = Math.Max(0.5f, (RefMass[i] + RefPropellant[i] * (k - 1f)) * sc);
            // More grain: a faster missile (rocket equation, relative to the reference round) that also
            // burns longer, so the range grows with both.
            float empty = RefMass[i] - RefPropellant[i];
            float gain = Mathf.Log((empty + RefPropellant[i] * k) / empty) / Mathf.Log((empty + RefPropellant[i]) / empty);
            spec.MaxSpeed = Speed[i] * Mathf.Clamp(gain, 0.6f, 1.4f);
            spec.LaunchSpeed = 60f;
            spec.BoostTime = 0.5f;
            float cruise = RefRange[i] / Speed[i] * k;
            spec.BurnTime = spec.BoostTime * 0.5f + cruise;
            spec.StatedRange = spec.MaxSpeed * cruise;
            float force = LauncherConfig.SteeringForce(g) * Mathf.Pow(calibreM / 0.125f, 2f);
            spec.AccelCap = force / spec.Mass;
            spec.Omega = Omegas[i];
            return spec;
        }

        public override string ToString() => Guidance == Guidance.Rocket
            ? $"{Calibre * 1000f:0} mm rocket, {Mass:0.#} kg, {MaxSpeed:0} m/s after {BurnTime:0.##} s, dispersion {Dispersion:0.###} deg"
            : $"{Calibre * 1000f:0} mm {GuidanceNames.Label(Guidance)}, {Mass:0.#} kg, {MaxSpeed:0} m/s, range {StatedRange:0} m, " +
              $"burn {BurnTime:0.#} s, steering {AccelCap:0.#} m/s2";
    }

    /// <summary>Weapon / cannon lookups for Launchers at runtime.</summary>
    internal static class LauncherRuntime
    {
        private static readonly Dictionary<IntPtr, Cannon> cannons = new();
        private static Sprocket.Gameplay.VehicleControl.VehicleController controller;
        private static float controllerSearch = -10f;

        internal static Cannon CannonOf(WeaponBehaviour behaviour)
        {
            if (behaviour == null) return null;
            if (cannons.TryGetValue(behaviour.Pointer, out var c) && c != null && !c.WasCollected) return c;
            c = null;
            try
            {
                var mount = behaviour.mount;
                if (mount != null) c = new Il2CppSystem.Object(mount.Pointer).TryCast<Cannon>();
            }
            catch { }
            cannons[behaviour.Pointer] = c;
            return c;
        }

        internal static Cannon LauncherOf(WeaponBehaviour behaviour)
        {
            var c = CannonOf(behaviour);
            return c != null && Launchers.Is(c) ? c : null;
        }

        internal static CannonBehaviour BehaviourOf(LoadTask task)
        {
            try
            {
                var target = task?.target;
                return target == null ? null : new Il2CppSystem.Object(target.Pointer).TryCast<CannonBehaviour>();
            }
            catch { return null; }
        }

        internal static bool IsLauncherTask(LoadTask task) => LauncherOf(BehaviourOf(task)) != null;

        internal static LauncherSettings SettingsOf(Cannon cannon)
        {
            try { return LauncherData.For(cannon.Blueprint) ?? new LauncherSettings(); }
            catch { return new LauncherSettings(); }
        }

        internal static float CalibreOf(Cannon cannon)
        {
            try { return cannon.Blueprint.Caliber / 1000f; } catch { return 0.1f; }
        }

        internal static Sprocket.Gameplay.VehicleControl.VehicleController Controller()
        {
            if ((controller == null || controller.WasCollected) && Time.unscaledTime - controllerSearch > 2f)
            {
                controllerSearch = Time.unscaledTime;
                controller = UnityEngine.Object.FindObjectOfType<Sprocket.Gameplay.VehicleControl.VehicleController>();
            }
            return controller != null && !controller.WasCollected ? controller : null;
        }

        internal static bool IsPlayer(Cannon cannon)
        {
            try
            {
                var go = Controller()?.ControlledVehicleGameObject;
                return go != null && cannon != null && cannon.transform.IsChildOf(go.transform);
            }
            catch { return false; }
        }

        internal static bool TryPlayerAim(out Ray ray)
        {
            ray = default;
            try
            {
                var c = Controller();
                if (c == null) return false;
                ray = c.AimRay;
                return ray.direction.sqrMagnitude > 0.5f;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// Salvo loading: one vanilla load cycle per salvo, with its pick-up and drop-off times multiplied by
    /// the number of rounds and the extra rounds taken from the rack when it completes, so "loaded" means
    /// full. With too few rounds left the salvo is what could be loaded.
    /// </summary>
    internal static class SalvoLoad
    {
        internal static readonly Dictionary<IntPtr, int> Loaded = new();   // behaviour -> rounds loaded
        private static readonly HashSet<IntPtr> scaled = new();          // load tasks whose times are scaled

        internal static int Take(CannonBehaviour b)
        {
            if (b == null || !Loaded.TryGetValue(b.Pointer, out int n)) return 0;
            Loaded.Remove(b.Pointer);
            return n;
        }

        [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.SetState))]
        internal static class SetStatePatch
        {
            private static void Prefix(LoadTask __instance, LoadState newState)
            {
                BreechModels.OnLoadState(__instance, newState);
                try
                {
                    if (newState != LoadState.Loading) scaled.Remove(__instance.Pointer);
                    if (newState != LoadState.Loaded) return;
                    var b = LauncherRuntime.BehaviourOf(__instance);
                    var cannon = LauncherRuntime.LauncherOf(b);
                    if (cannon == null) return;
                    int n = LauncherRuntime.SettingsOf(cannon).RoundsPerLoad;
                    var rack = __instance.rack;
                    int taken;
                    if (rack == null) taken = n; // instant load (battle start)
                    else
                    {
                        taken = 1;
                        while (taken < n && rack.TakeShell()) taken++;
                    }
                    Loaded[b.Pointer] = taken;
                    LauncherArt.Loaded(cannon, taken);
                    LauncherLog.Verb($"Salvo loaded: {taken}/{n} round(s){(rack == null ? " (instant)" : "")}.");
                }
                catch (Exception e) { LauncherLog.Error($"Salvo load failed: {e.Message}"); }
            }
        }

        [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Update))]
        internal static class UpdatePatch
        {
            private static void Prefix(LoadTask __instance)
            {
                try
                {
                    if (__instance.state != LoadState.Loading || scaled.Contains(__instance.Pointer)) return;
                    var cannon = LauncherRuntime.LauncherOf(LauncherRuntime.BehaviourOf(__instance));
                    scaled.Add(__instance.Pointer);
                    if (cannon == null) return;
                    int n = LauncherRuntime.SettingsOf(cannon).RoundsPerLoad;
                    if (n <= 1) return;
                    __instance.pickupTime *= n;
                    __instance.dropoffTime *= n;
                    LauncherLog.Verb($"Salvo reload started: {n} rounds, pick-up {__instance.pickupTime:0.#} s, drop-off {__instance.dropoffTime:0.#} s.");
                }
                catch (Exception e) { LauncherLog.Error($"Salvo reload timing failed: {e.Message}"); }
            }
        }
    }

    /// <summary>
    /// Firing: the first round of a salvo is the vanilla shot; the rest are fired through the same
    /// FireInternal, one per tube, after the ripple delay. Every round is moved to its own tube.
    /// No recoil on Launchers.
    /// </summary>
    [HarmonyPatch(typeof(CannonBehaviour), nameof(CannonBehaviour.FireInternal))]
    internal static class LauncherFirePatch
    {
        internal static bool Child;
        internal static int ChildTube;

        private static void Prefix(CannonBehaviour __instance)
        {
            try
            {
                var launcher = LauncherRuntime.LauncherOf(__instance);
                if (launcher != null) { __instance.recoilCoefficient = 0f; LauncherFx.Begin(launcher); }
            }
            catch { }
        }

        private static void Finalizer() => LauncherFx.End();

        private static void Postfix(CannonBehaviour __instance, ProjectileTypeID projectileID, WeaponFireInfo __result)
        {
            try
            {
                var cannon = LauncherRuntime.LauncherOf(__instance);
                if (cannon == null) return;
                var s = LauncherRuntime.SettingsOf(cannon);
                int tube = Child ? ChildTube : s.SalvoFire ? 0 : NextTube(cannon, s);
                LauncherFlight.Launch(cannon, s, __result.ProjectileID, tube);
                LauncherArt.Fired(cannon, s, tube, __result.ProjectileID, AmmoKinds.OfTypeId(ProjectileKill.TypeIdOf(__result.ProjectileID)));
                if (Child) return;

                int n = SalvoLoad.Take(__instance);
                if (n <= 0) n = 1;
                n = Math.Min(n, s.RoundsPerLoad);
                LauncherLog.Info($"Launch: {GuidanceNames.Label(s.Guidance)} salvo of {n} from '{LauncherData.SafeName(cannon.Blueprint)}'" +
                                 $"{(LauncherRuntime.IsPlayer(cannon) ? " (player)" : "")}, ripple {s.RippleDelay:0.##} s.");
                for (int k = 1; k < n; k++)
                {
                    if (s.RippleDelay <= 0f) FireChild(__instance, projectileID, k);
                    else LauncherTicker.Schedule(Time.time + k * s.RippleDelay, __instance, projectileID, k);
                }
            }
            catch (Exception e) { LauncherLog.Error($"Launcher fire failed: {e}"); }
        }

        private static readonly Dictionary<IntPtr, int> nextTube = new();

        /// <summary>Single shots: each press fires the next tube in turn.</summary>
        private static int NextTube(Cannon cannon, LauncherSettings s)
        {
            nextTube.TryGetValue(cannon.Pointer, out int i);
            int n = Math.Max(1, s.EffectiveSalvo);
            nextTube[cannon.Pointer] = (i + 1) % n;
            return i % n;
        }

        internal static void FireChild(CannonBehaviour b, ProjectileTypeID type, int tube)
        {
            if (b == null || b.WasCollected) return;
            Child = true;
            ChildTube = tube;
            try { b.FireInternal(type); }
            catch (Exception e) { LauncherLog.Error($"Salvo round {tube} failed: {e.Message}"); }
            finally { Child = false; }
        }
    }

    /// <summary>
    /// The Fire missile key is used automatically when the vehicle also has a cannon (a non-Launcher gun);
    /// on a vehicle whose only guns are Launchers they fire on the normal fire input.
    /// </summary>
    internal static class MissileKey
    {
        private static readonly Dictionary<IntPtr, (float Time, bool Value)> cache = new();

        internal static bool Uses(Cannon launcher)
        {
            try
            {
                var root = launcher.transform.root;
                if (cache.TryGetValue(root.Pointer, out var c) && Time.unscaledTime - c.Time < 2f) return c.Value;
                bool other = false;
                foreach (var gun in root.GetComponentsInChildren<Cannon>(true))
                    if (gun != null && !Launchers.Is(gun)) { other = true; break; }
                cache[root.Pointer] = (Time.unscaledTime, other);
                return other;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// The player's controller never picks the gunner of a Launcher that fires on the Fire missile key: that gunner took
    /// the fire press and ignored it, so the cannon could not fire until the Launcher had been fired.
    /// </summary>
    [HarmonyPatch(typeof(Sprocket.Gameplay.VehicleControl.VehicleController), nameof(Sprocket.Gameplay.VehicleControl.VehicleController.GetGunner))]
    internal static class LauncherGunnerSkipPatch
    {
        private static IntPtr lastIn; private static int lastCount; private static float lastTime;
        private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Sprocket.VehicleControl.IGunnerControl> lastOut;
        private static bool logged;

        private static void Prefix(ref Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Sprocket.VehicleControl.IGunnerControl> gunners)
        {
            try
            {
                if (gunners == null || gunners.Length < 2) return;
                if (gunners.Pointer == lastIn && gunners.Length == lastCount && Time.unscaledTime - lastTime < 1f)
                {
                    if (lastOut != null) gunners = lastOut;
                    return;
                }
                lastIn = gunners.Pointer; lastCount = gunners.Length; lastTime = Time.unscaledTime; lastOut = null;
                var keep = new List<Sprocket.VehicleControl.IGunnerControl>();
                for (int i = 0; i < gunners.Length; i++)
                {
                    var g = gunners[i];
                    if (g == null) continue;
                    bool skip = false;
                    try
                    {
                        var behaviour = g.TryCast<Sprocket.Vehicles.CrewSystems.Gunner>()?.AssignedWeapon?.TryCast<WeaponBehaviour>();
                        var cannon = behaviour != null ? LauncherRuntime.LauncherOf(behaviour) : null;
                        skip = cannon != null && MissileKey.Uses(cannon);
                    }
                    catch { }
                    if (!skip) keep.Add(g);
                }
                if (keep.Count == 0 || keep.Count == gunners.Length) return;
                lastOut = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Sprocket.VehicleControl.IGunnerControl>(keep.ToArray());
                if (!logged) { logged = true; LauncherLog.Info($"Fire control: {gunners.Length - keep.Count} missile-key Launcher gunner(s) kept out of the fire button's gunners ({keep.Count} left)."); }
                gunners = lastOut;
            }
            catch (Exception e) { LauncherLog.Error($"Launcher gunner skip failed: {e.Message}"); }
        }
    }

    /// <summary>
    /// One gunner works every weapon of his station, one task at a time, and a task whose weapon is loaded while the
    /// fire button is held outranks the rest. A loaded missile-key Launcher (which ignores that button) tied with the
    /// cannon and won, so the cannon's task never ran until the Launcher was empty. The fire button no longer reaches
    /// the gunner task of a player's missile-key Launcher.
    /// </summary>
    [HarmonyPatch(typeof(Sprocket.Vehicles.CrewSystems.Gunner), nameof(Sprocket.Vehicles.CrewSystems.Gunner.Firing), MethodType.Setter)]
    internal static class LauncherGunnerFiringPatch
    {
        private static bool logged;

        private static void Prefix(Sprocket.Vehicles.CrewSystems.Gunner __instance, ref bool value)
        {
            if (!value) return;
            try
            {
                var behaviour = __instance.AssignedWeapon?.TryCast<WeaponBehaviour>();
                var cannon = behaviour != null ? LauncherRuntime.LauncherOf(behaviour) : null;
                if (cannon == null || !MissileKey.Uses(cannon) || !LauncherRuntime.IsPlayer(cannon)) return;
                value = false;
                if (!logged) { logged = true; LauncherLog.Info("Fire control: the fire button is kept from the missile-key Launcher's gunner task, so the cannon's task runs."); }
            }
            catch { }
        }
    }

    /// <summary>Launchers using the Fire missile key ignore the normal fire input on the player's vehicle.</summary>
    [HarmonyPatch(typeof(WeaponBehaviour), nameof(WeaponBehaviour.Fire))]
    internal static class LauncherFireKeyBlockPatch
    {
        internal static bool KeyFiring;

        private static bool Prefix(WeaponBehaviour __instance)
        {
            if (LauncherFirePatch.Child) return true;
            try
            {
                var cannon = LauncherRuntime.LauncherOf(__instance);
                if (cannon == null || !LauncherRuntime.IsPlayer(cannon)) return true;
                var s = LauncherRuntime.SettingsOf(cannon);
                if (MissileKey.Uses(cannon) && !KeyFiring) return false; // the normal fire input does not fire this Launcher
                // Player TV: first press locks, second press fires.
                if (s.Guidance == Guidance.Tv) return TvLock.OnFirePress(cannon, __instance);
                return true;
            }
            catch { return true; }
        }
    }

    /// <summary>Ripple schedule and the Fire missile key.</summary>
    public class LauncherTicker : MonoBehaviour
    {
        public LauncherTicker(IntPtr ptr) : base(ptr) { }

        private struct Shot { public float Time; public CannonBehaviour B; public ProjectileTypeID Type; public int Tube; }
        private static readonly List<Shot> shots = new();

        internal static void Schedule(float time, CannonBehaviour b, ProjectileTypeID type, int tube) =>
            shots.Add(new Shot { Time = time, B = b, Type = type, Tube = tube });

        private void Update()
        {
            Hitch.Tick();
            try { TvLock.Update(); } catch (Exception e) { LauncherLog.Error($"TV lock update failed: {e.Message}"); }
            try { LauncherModel.KeepTilts(); } catch (Exception e) { LauncherLog.Error($"Launcher tilt failed: {e.Message}"); }
            try { LauncherArt.Tick();
                LauncherBuilderUi.Tick(); AutocannonUi.Tick(); } catch (Exception e) { LauncherLog.Error($"Launcher art update failed: {e.Message}"); }
            try { AutoloaderFeeds.Tick(); } catch (Exception e) { LauncherLog.Error($"Autoloader tick failed: {e.Message}"); }
            try { RackArt.Tick(); } catch (Exception e) { LauncherLog.Error($"Rack art update failed: {e.Message}"); }

            try { using (Hitch.Time("hole and effect upkeep")) { PenetrationHoles.Tick(); HoleEffects.Tick(); PartDestruction.Tick(); ImpactEffects.Tick(); ParallaxMarks.Tick(); MaterialLook.Tick(); } } catch (Exception e) { LauncherLog.Error($"Hole effects update failed: {e.Message}"); }
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                if (shots[i].Time > Time.time) continue;
                var s = shots[i];
                shots.RemoveAt(i);
                LauncherFirePatch.FireChild(s.B, s.Type, s.Tube);
            }
            try { CheckKey(); } catch (Exception e) { LauncherLog.Error($"Fire missile key failed: {e.Message}"); }
        }

        // After Update and the game's coroutines (its barrel recoil), so the breech and barrel recoil win.
        private void LateUpdate()
        {
            try { BreechModels.Tick(); } catch (Exception e) { LauncherLog.Error($"Breech model update failed: {e.Message}"); }
        }

        private static void CheckKey()
        {
            if (!MissileKeyAction.Pressed()) return;
            var go = LauncherRuntime.Controller()?.ControlledVehicleGameObject;
            if (go == null) return;
            foreach (var cannon in go.GetComponentsInChildren<Cannon>())
            {
                if (cannon == null || !Launchers.Is(cannon) || !MissileKey.Uses(cannon)) continue;
                var b = cannon.Behaviour;
                if (b == null) continue;
                LauncherFireKeyBlockPatch.KeyFiring = true;   // also lifts the launcher's "not ready for the fire button" gate
                try { if (b.CanFire) b.Fire(); }
                finally { LauncherFireKeyBlockPatch.KeyFiring = false; }
            }
        }
    }

    /// <summary>
    /// Rocket and missile flight. Each round is a game projectile; while its motor burns its velocity is
    /// set every physics step (the game still moves it and processes its hits). Rockets boost along their
    /// launch line and then fly ballistic. Guided rounds keep their speed and steer with a quantised,
    /// held command (MCLOS coarse 3-level at 4 Hz, SACLOS fine steps at 10 Hz smoothed, beam-riding
    /// continuous), capped at steering force / mass; TV flies a top-attack profile to its lock point.
    /// At burnout guided rounds glide straight; more than 1 km past their stated range they self-destruct.
    /// </summary>
    internal static class LauncherFlight
    {
        private sealed class Round
        {
            public int Id;
            public MissileSpec Spec;
            public Cannon Cannon;
            public bool Player;
            public float Age, Travel, CmdUntil, NextAimHook;
            public Vector3 Cmd, Applied, LastPos;
            public bool Powered = true;
            // TV
            public Transform LockT;
            public Vector3 LockLocal, LockWorld;
            public float CruiseY, NextTerrain;
            public bool Diving;
        }

        private static readonly Dictionary<int, Round> rounds = new();

        /// <summary>Guided rounds of this Launcher still flying (they steer on its aim line, so its gunner must keep aiming).</summary>
        internal static int GuidedInFlight(Cannon cannon)
        {
            if (cannon == null) return 0;
            int n = 0;
            IntPtr p = cannon.Pointer;
            foreach (var r in rounds.Values)
                if (r.Spec.Guidance != Guidance.Rocket && r.Cannon != null && r.Cannon.Pointer == p) n++;
            return n;
        }
        private static float lastTick = -1f;

        internal static void Launch(Cannon cannon, LauncherSettings s, int id, int tube)
        {
            if (!ProjectileKill.TryReadMotion(id, out _, out _))
            {
                LauncherLog.Warn($"Launched round {id} not found in the projectile pool.");
                return;
            }
            float calibre = LauncherRuntime.CalibreOf(cannon);
            var spec = MissileSpec.For(s, calibre);
            if (!LauncherModel.TryLaunchPoint(cannon, tube, out Vector3 pos, out Vector3 dir))
            {
                if (!ProjectileKill.TryReadMotion(id, out pos, out Vector3 v)) return;
                dir = v.normalized;
            }
            if (spec.Guidance == Guidance.Rocket && spec.Dispersion > 0f)
            {
                Vector2 r = UnityEngine.Random.insideUnitCircle * spec.Dispersion;
                dir = Quaternion.AngleAxis(r.x, Vector3.Cross(dir, Vector3.up).normalized) * (Quaternion.AngleAxis(r.y, Vector3.up) * dir);
            }
            ProjectileKill.SetMotion(id, pos, dir * spec.LaunchSpeed);
            var round = new Round { Id = id, Spec = spec, Cannon = cannon, Player = LauncherRuntime.IsPlayer(cannon), LastPos = pos };
            if (spec.Guidance == Guidance.Tv) Lock(round, pos, dir);
            rounds[id] = round;
            var warhead = LauncherWarheads.Note(id, spec.Guidance, calibre, out int kind);
            if (tube == 0) LauncherLog.Verb($"Round: {spec}; {warhead.Describe(kind)}.");
        }

        private static void Lock(Round r, Vector3 muzzle, Vector3 dir)
        {
            var held = r.Player ? TvLock.FiredLock(r.Cannon) : null;
            if (held != null)
            {
                // The player's two-press lock: fly to the point they confirmed.
                r.LockT = held.Target != null && !held.Target.WasCollected ? held.Target : null;
                r.LockLocal = held.Local;
                r.LockWorld = held.Point;
                r.CruiseY = Math.Max(muzzle.y, r.LockWorld.y) + Math.Max(10f, LauncherConfig.TvCruiseHeight.Value);
                return;
            }
            Ray ray = r.Player && LauncherRuntime.TryPlayerAim(out Ray aim) ? aim
                : r.Cannon != null && LauncherModel.TryAimLine(r.Cannon, out Vector3 o0, out Vector3 d0) ? new Ray(o0, d0) : new Ray(muzzle, dir);
            Transform own = r.Cannon != null ? r.Cannon.transform.root : null;
            float best = float.MaxValue;
            RaycastHit hit = default;
            foreach (var h in Physics.RaycastAll(ray, 8000f))
            {
                var t = h.transform;
                if (t == null || (own != null && (t == own || t.IsChildOf(own)))) continue;
                if (h.distance < best) { best = h.distance; hit = h; }
            }
            if (best < float.MaxValue)
            {
                r.LockWorld = hit.point;
                r.LockT = hit.transform;
                r.LockLocal = hit.transform.InverseTransformPoint(hit.point);
            }
            else r.LockWorld = ray.origin + ray.direction * Math.Max(500f, r.Spec.StatedRange);
            r.CruiseY = Math.Max(muzzle.y, r.LockWorld.y) + Math.Max(10f, LauncherConfig.TvCruiseHeight.Value);
            LauncherLog.Verb($"TV lock at {r.LockWorld} ({(r.LockT != null ? r.LockT.name : "no hit")}), {Vector3.Distance(muzzle, r.LockWorld):0} m, cruise height {r.CruiseY:0.#} m.");
        }

        /// <summary>True (and logged once) if this is a Launcher round that has not yet flown its arming distance.</summary>
        internal static bool IsDud(int id)
        {
            if (!rounds.TryGetValue(id, out var r)) return false;
            float arm = r.Spec.Guidance == Guidance.Tv ? LauncherConfig.TvArmingDistance.Value : LauncherConfig.ArmingDistance.Value;
            float travel = r.Travel;
            if (ProjectileKill.TryReadMotion(id, out Vector3 p, out _)) travel += Vector3.Distance(p, r.LastPos);
            if (travel >= arm) return false;
            rounds.Remove(id);
            LauncherLog.Info($"{GuidanceNames.Label(r.Spec.Guidance)} hit after {travel:0} m, before arming at {arm:0} m: dud.");
            return true;
        }

        internal static void Tick()
        {
            if (rounds.Count == 0) return;
            if (Time.fixedTime == lastTick) return;
            lastTick = Time.fixedTime;
            float dt = Time.fixedDeltaTime;
            List<int> gone = null;
            foreach (var r in rounds.Values)
            {
                bool keep;
                try { keep = Step(r, dt); }
                catch (Exception e) { LauncherLog.Error($"Flight step failed: {e.Message}"); keep = false; }
                if (!keep) (gone ??= new List<int>()).Add(r.Id);
            }
            if (gone != null) foreach (int id in gone) rounds.Remove(id);
        }

        private static bool Step(Round r, float dt)
        {
            if (!ProjectileKill.TryReadMotion(r.Id, out Vector3 p, out Vector3 v)) return false;
            r.Age += dt;
            r.Travel += Vector3.Distance(p, r.LastPos);
            r.LastPos = p;
            var spec = r.Spec;

            if (spec.Guidance == Guidance.Rocket)
            {
                if (r.Age >= spec.BurnTime) return false; // burnt out: ballistic from here, the game's flight
                float speed = Mathf.Lerp(spec.LaunchSpeed, spec.MaxSpeed, r.Age / spec.BurnTime);
                Vector3 dirR = v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
                ProjectileKill.SetMotion(r.Id, p, dirR * speed);
                ProjectileKill.SetSpawnTime(r.Id, Time.time - 0.5f);
                return true;
            }

            if (r.Travel > spec.StatedRange + 1000f)
            {
                ProjectileKill.Release(r.Id);
                LauncherLog.Info($"{GuidanceNames.Label(spec.Guidance)} self-destructed after {r.Travel:0} m.");
                return false;
            }
            ProjectileKill.SetSpawnTime(r.Id, Time.time - 0.5f);
            if (!r.Powered) return true; // gliding: the game's flight

            if (r.Age >= spec.BurnTime)
            {
                r.Powered = false;
                LauncherLog.Verb($"{GuidanceNames.Label(spec.Guidance)} burnt out after {r.Travel:0} m; gliding.");
                return true;
            }

            float target = r.Age < spec.BoostTime ? Mathf.Lerp(spec.LaunchSpeed, spec.MaxSpeed, r.Age / spec.BoostTime) : spec.MaxSpeed;
            Vector3 vel = v.sqrMagnitude > 1e-4f ? v : Vector3.forward * target;
            Vector3 accel = spec.Guidance == Guidance.Tv ? TvSteer(r, p, vel, target) : ClosSteer(r, p, vel, dt);
            // Lift: the wings carry the round's weight while it is powered (the game's gravity is cancelled),
            // so steering is left for the guidance. Unpowered rounds glide and fall.
            vel += (accel - Physics.gravity) * dt;
            vel = vel.normalized * target;
            ProjectileKill.SetMotion(r.Id, p, vel);
            return true;
        }

        /// <summary>Command to line of sight: steer onto the gunner's aim line.</summary>
        private static Vector3 ClosSteer(Round r, Vector3 p, Vector3 v, float dt)
        {
            var spec = r.Spec;
            Vector3 origin, u;
            if (r.Player && LauncherRuntime.TryPlayerAim(out Ray aim)) { origin = aim.origin; u = aim.direction.normalized; }
            else if (r.Cannon != null && !r.Cannon.WasCollected && LauncherModel.TryAimLine(r.Cannon, out origin, out u)) { }
            else return Vector3.zero; // launcher gone: no commands, it flies straight

            Vector3 rel = p - origin;
            Vector3 e = rel - u * Vector3.Dot(rel, u);
            Vector3 vl = v - u * Vector3.Dot(v, u);
            float w = spec.Omega;
            Vector3 want = -w * w * e - 2f * 0.8f * w * vl;
            float cap = spec.AccelCap;
            if (want.magnitude > cap) want = want.normalized * cap;

            Vector3 ax1 = Vector3.Cross(Vector3.up, u);
            if (ax1.sqrMagnitude < 1e-4f) ax1 = Vector3.right;
            ax1.Normalize();
            Vector3 ax2 = Vector3.Cross(u, ax1).normalized;

            switch (spec.Guidance)
            {
                case Guidance.Mclos:
                    if (r.Age >= r.CmdUntil)
                    {
                        r.CmdUntil = r.Age + 0.25f;
                        r.Cmd = ax1 * Level(Vector3.Dot(want, ax1), cap) * cap + ax2 * Level(Vector3.Dot(want, ax2), cap) * cap;
                    }
                    r.Applied = r.Cmd;
                    break;
                case Guidance.Saclos:
                    if (r.Age >= r.NextAimHook && r.Cannon != null && !r.Cannon.WasCollected)
                    {
                        r.NextAimHook = r.Age + 0.25f;   // Module Overhaul: laser warning sensors on the aim line
                        ModuleOverhaulLink.SaclosAimed(r.Cannon.transform.root.gameObject, origin, u);
                    }
                    if (r.Age >= r.CmdUntil)
                    {
                        r.CmdUntil = r.Age + 0.1f;
                        float stepSize = cap / 4f;
                        r.Cmd = ax1 * Mathf.Round(Vector3.Dot(want, ax1) / stepSize) * stepSize +
                                ax2 * Mathf.Round(Vector3.Dot(want, ax2) / stepSize) * stepSize;
                    }
                    r.Applied = Vector3.Lerp(r.Applied, r.Cmd, 0.5f);
                    break;
                default: // beam-riding
                    r.Applied = Vector3.Lerp(r.Applied, want, 0.3f);
                    break;
            }
            return Vector3.ClampMagnitude(r.Applied, cap);
        }

        private static float Level(float value, float cap) => Math.Abs(value) < 0.25f * cap ? 0f : Math.Sign(value);

        /// <summary>TV: climb, cruise at a ratcheting height over terrain, then a steep dive onto the lock point.</summary>
        private static Vector3 TvSteer(Round r, Vector3 p, Vector3 v, float speed)
        {
            if (r.LockT != null && !r.LockT.WasCollected) r.LockWorld = r.LockT.TransformPoint(r.LockLocal);
            Vector3 target = r.LockWorld;
            Vector3 flat = new Vector3(target.x - p.x, 0f, target.z - p.z);
            float horizontal = flat.magnitude;

            if (!r.Diving && r.Age >= r.NextTerrain)
            {
                r.NextTerrain = r.Age + 0.5f;
                Vector3 ahead = p + (horizontal > 1f ? flat / horizontal : Vector3.forward) * Math.Min(250f, horizontal);
                if (Physics.Raycast(new Ray(new Vector3(ahead.x, p.y + 500f, ahead.z), Vector3.down), out RaycastHit ground, 1500f))
                {
                    float need = ground.point.y + 30f;
                    if (need > r.CruiseY) { r.CruiseY = need; LauncherLog.Verb($"TV climbs to {r.CruiseY:0} m for terrain."); }
                }
            }
            if (!r.Diving && r.Age > 1f && horizontal <= Math.Max(30f, p.y - target.y) * 1.0f) r.Diving = true;

            if (horizontal < 1f) r.Diving = true;
            Vector3 desired;
            if (r.Diving) desired = (target - p).normalized;
            else
            {
                // Hold the cruise height while closing horizontally.
                float climb = Mathf.Clamp((r.CruiseY - p.y) / 40f, -0.5f, 0.7f);
                desired = (flat.normalized + Vector3.up * climb).normalized;
            }
            Vector3 accel = (desired * speed - v) * 2.0f;
            return Vector3.ClampMagnitude(accel, r.Spec.AccelCap);
        }
    }

    [HarmonyPatch(typeof(ProjectileRegister), nameof(ProjectileRegister.FixedUpdate))]
    internal static class LauncherFlightTickPatch
    {
        private static void Postfix() => LauncherFlight.Tick();
    }
}
