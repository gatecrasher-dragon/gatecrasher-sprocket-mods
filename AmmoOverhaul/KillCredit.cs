using System;
using System.Collections.Generic;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>Who fired each shell and the last shell to hit each vehicle, for Battle Overhaul's killfeed. Blast, fragment
    /// and shrapnel damage counts too: it is credited to the projectile being processed when it lands.</summary>
    internal static class KillCredit
    {
        private const float HitMemory = 60f;
        private static readonly Dictionary<int, GameObject> shooterOf = new();
        private static readonly Dictionary<int, string> labelOf = new();
        private static readonly Dictionary<IntPtr, (GameObject Shooter, string Shell, float Time)> lastHit = new();
        private static readonly Dictionary<IntPtr, GameObject> rootOfRegister = new();
        internal static GameObject Launching;
        private static string launchingShell;

        // The projectile whose hit, detonation or fragments the game is processing now: damage done meanwhile is its.
        private static int ctxId = -1;
        private static GameObject ctxShooter;
        private static string ctxShell;

        /// <summary>The firing vehicle from Launch's source (a part of it), else the nearest vehicle to the muzzle. Launched
        /// while another projectile is processed (shrapnel), it inherits that projectile's shooter and shell.</summary>
        internal static void BeginLaunch(object[] args)
        {
            Launching = null; launchingShell = null;
            if (ctxId >= 0) { Launching = ctxShooter; launchingShell = ctxShell; return; }
            try
            {
                if (args != null && args.Length > 0 && args[0] is Il2CppSystem.Object src)
                {
                    var c = src.TryCast<Component>();
                    if (c != null) { Launching = c.transform.root.gameObject; return; }
                    var g = src.TryCast<GameObject>();
                    if (g != null) { Launching = g.transform.root.gameObject; return; }
                }
                if (args != null && args.Length > 1 && args[1] is Sprocket.DamageModelling.ProjectileLaunchState st)
                {
                    float best = 15f * 15f;
                    foreach (var v in UnityEngine.Object.FindObjectsOfType<Sprocket.Vehicles.VehicleBehaviour>())
                    {
                        if (v == null) continue;
                        float d = (v.transform.position - st.Position).sqrMagnitude;
                        if (d < best) { best = d; Launching = v.transform.root.gameObject; }
                    }
                }
            }
            catch { Launching = null; }
        }

        internal static void Launched(int id)
        {
            if (shooterOf.Count > 4096) { shooterOf.Clear(); labelOf.Clear(); }
            // Set or clear both: the register reuses IDs (a new battle restarts them), so nothing from an earlier shell may stay.
            if (launchingShell != null) labelOf[id] = launchingShell; else labelOf.Remove(id);
            if (Launching != null) shooterOf[id] = Launching; else shooterOf.Remove(id);
        }

        internal static (int, GameObject, string) Enter(int id, Sprocket.DamageModelling.ProjectileDefinition def)
        {
            var prev = (ctxId, ctxShooter, ctxShell);
            ctxId = id;
            shooterOf.TryGetValue(id, out ctxShooter);
            if (!labelOf.TryGetValue(id, out ctxShell))
            {
                try { ctxShell = def == null ? null : $"{def.Diameter * 1000f:0} mm {AmmoKinds.Label(AmmoKinds.OfTypeId(def.ID.Value))}"; }
                catch { ctxShell = null; }
            }
            return prev;
        }

        internal static void Exit((int, GameObject, string) prev) => (ctxId, ctxShooter, ctxShell) = prev;

        /// <summary>A shell struck a vehicle's damage model.</summary>
        internal static void Hit(Sprocket.DamageModelling.IDamageModelStructure s, int projectileId, string shell)
        {
            try
            {
                var rb = s?.RigidBody;
                if (rb == null) return;
                var victim = rb.transform.root.gameObject;
                shooterOf.TryGetValue(projectileId, out var shooter);
                if (labelOf.TryGetValue(projectileId, out var inherited)) shell = inherited;
                Record(victim, shooter, shell);
            }
            catch { }
        }

        /// <summary>Health taken from a vehicle while a projectile is being processed (blast, fragments, shrapnel).</summary>
        internal static void Damaged(Sprocket.Vehicles.VehicleHealthRegister register)
        {
            if (ctxId < 0 || register == null || (ctxShooter == null && ctxShell == null)) return;
            try
            {
                if (!rootOfRegister.TryGetValue(register.Pointer, out var root) || root == null || root.WasCollected)
                {
                    rootOfRegister.Clear();
                    foreach (var v in UnityEngine.Object.FindObjectsOfType<Sprocket.Vehicles.VehicleBehaviour>())
                    {
                        var r = v != null ? v.healthRegister : null;
                        if (r != null) rootOfRegister[r.Pointer] = v.transform.root.gameObject;
                    }
                    if (!rootOfRegister.TryGetValue(register.Pointer, out root) || root == null) return;
                }
                Record(root, ctxShooter, ctxShell);
            }
            catch { }
        }

        private static void Record(GameObject victim, GameObject shooter, string shell)
        {
            if (shooter != null && !shooter.WasCollected && shooter.Pointer == victim.Pointer) return; // its own shell
            if (lastHit.Count > 512) lastHit.Clear();
            lastHit[victim.Pointer] = (shooter, shell, Time.time);
        }

        internal static bool Last(GameObject victim, out GameObject shooter, out string shell)
        {
            shooter = null; shell = null;
            if (victim == null) return false;
            if (!lastHit.TryGetValue(victim.transform.root.gameObject.Pointer, out var h) || Time.time - h.Time > HitMemory) return false;
            shooter = h.Shooter != null && !h.Shooter.WasCollected ? h.Shooter : null;
            shell = h.Shell;
            return true;
        }
    }

    /// <summary>Sets the projectile context around every projectile function's hit and detonation, first in and last out.</summary>
    [HarmonyLib.HarmonyPatch]
    internal static class KillCreditContextPatch
    {
        private static readonly List<string> hooked = new();

        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var t in new[] { typeof(Sprocket.DamageModelling.ArmourPiercingProjectileFunction),
                                      typeof(Sprocket.DamageModelling.ExplosiveProjectileFunction),
                                      typeof(Sprocket.DamageModelling.ShrapnelProjectileFunction) })
                foreach (var n in new[] { "HitDamageModel", "HitPhysicsObject", "Detonate" })
                {
                    // Shrapnel's HitDamageModel is a two-byte "return 4" stub whose native code is shared with unrelated methods
                    // (BsonArray.get_Type, a mesh edit's callee): hooking it crashed face deletion in the designer.
                    if (t == typeof(Sprocket.DamageModelling.ShrapnelProjectileFunction) && n == "HitDamageModel") continue;
                    // Only the explosive function has Detonate: looked up quietly, so the two that lack it leave no warning.
                    var m = t.GetMethod(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly);
                    if (m != null) hooked.Add($"{t.Name.Replace("ProjectileFunction", "")}.{n}");
                    if (m != null) yield return m;
                }
            Plugin.Logger.LogInfo($"Kill credit: follows {string.Join(", ", hooked)}.");
        }

        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
        private static void Prefix(ref Sprocket.DamageModelling.ProjectileInstance projectile, out (int, GameObject, string) __state)
        {
            __state = (-1, null, null);
            try { __state = KillCredit.Enter(projectile.ID, projectile.def); } catch { }
        }

        private static Exception Finalizer(Exception __exception, (int, GameObject, string) __state)
        {
            KillCredit.Exit(__state);
            return __exception;
        }
    }

    /// <summary>For other mods, by reflection: the last shell that hit a vehicle in the past minute.</summary>
    public static class KillApi
    {
        /// <summary>The vehicle that fired it, or null when unknown.</summary>
        public static GameObject LastHitBy(GameObject victim) => KillCredit.Last(victim, out var s, out _) ? s : null;

        /// <summary>"125 mm APFSDS", or null.</summary>
        public static string LastHitShell(GameObject victim) => KillCredit.Last(victim, out _, out var s) ? s : null;
    }
}
