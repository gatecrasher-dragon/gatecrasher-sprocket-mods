using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.DamageModelling;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Active protection system: three parts. The radar sees incoming rounds (panel: a sector along its facing; mast:
    /// all round), the control unit only has to be intact, and the launcher spends one charge per interception (it
    /// spawns loaded; the count is its variant's). A round is intercepted when it is closing on the vehicle on a line
    /// that passes near it, a working radar looks its way, and a loaded launcher covers that direction (fixed: a cone
    /// along its facing; turreted: any direction) and the round's speed is inside the launcher's window. Only a round
    /// with explosive filler can be destroyed (Api.ApsRoundQuery; Ammunition Overhaul answers): a solid round costs the
    /// launcher a charge and flies on, and an APHE round loses its filler and flies on as its slug. A destroyed round is
    /// deleted in flight (the Release bit in its pool slot, its velocity zeroed so its last update hits nothing) and
    /// Api.ApsIntercepted is raised for the explosion effect. Needs an FCS and power.
    /// Runs in a prefix of ProjectileRegister.FixedUpdate; idle (one list check) while no vehicle has a ready system.
    /// </summary>
    internal static unsafe class Aps
    {
        internal static ConfigEntry<float> FixedCone, FixedMin, FixedMax, TurretMin, TurretMax, InterceptDistance, ProtectRadius, Cycle, MinTravel,
            RadarKw, ControlKw, LauncherKw, Volume, TurretRate;
        internal static ConfigEntry<bool> LineOfSight;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "Active protection";
            FixedCone = cfg.Bind(s, "Fixed launcher cone (deg)", 60f, "Full angle of the cone a fixed launcher covers along its facing.");
            FixedMin = cfg.Bind(s, "Fixed launcher min speed (m/s)", 70f, "");
            FixedMax = cfg.Bind(s, "Fixed launcher max speed (m/s)", 700f, "");
            TurretMin = cfg.Bind(s, "Turret launcher min speed (m/s)", 70f, "");
            TurretMax = cfg.Bind(s, "Turret launcher max speed (m/s)", 1000f, "");
            InterceptDistance = cfg.Bind(s, "Intercept distance (m)", 7f, "How far from the vehicle a round is destroyed.");
            ProtectRadius = cfg.Bind(s, "Protected radius (m)", 3.5f, "A round is engaged when its line passes this close to the vehicle.");
            Cycle = cfg.Bind(s, "Launcher cycle (s)", 0.4f, "Seconds before the same launcher can fire again.");
            MinTravel = cfg.Bind(s, "Min round travel (m)", 12f, "Rounds that started closer to the vehicle than this are ignored (its own shots and fragments).");
            RadarKw = cfg.Bind(s, "Radar draw (kW)", 0.6f, "");
            ControlKw = cfg.Bind(s, "Control unit draw (kW)", 0.1f, "");
            LauncherKw = cfg.Bind(s, "Launcher draw (kW)", 0.05f, "");
            LineOfSight = cfg.Bind(s, "Line of sight checks", true, "A radar needs a clear line from its tip to the round, and a launcher a clear path from its mouth.");
            TurretRate = cfg.Bind(s, "Turret launcher turn rate (deg/s)", 720f, "How fast the turret launcher's head turns to a threat (visual).");
            Volume = cfg.Bind(s, "Interception volume", 0.8f, "Volume of the mod's own interception sound.");
        }

        internal static int ShotsOf(ModuleInfo m) => Parts.Of(m.Component)?.Shots ?? 0;
        internal static int ShotsLeft(ModuleInfo m) => Math.Max(0, ShotsOf(m) - m.ShotsUsed);

        // ---- the systems ready to fire, refreshed twice a second -------------------------------------------

        private sealed class Unit
        {
            internal VehicleRecord Vehicle;
            internal Transform Centre;                       // the control unit: inside the vehicle
            internal readonly List<ModuleInfo> Radars = new(), Launchers = new();
            internal bool HasTurret; internal Vector3 TrackAt; internal float TrackD2;   // turret launchers follow the nearest closing round
        }

        private static readonly List<Unit> units = new();
        private static readonly Dictionary<IntPtr, float> readyAt = new();   // launcher component -> time it can fire again
        private static float nextRefresh;
        private static readonly Dictionary<int, string> stateOf = new();   // vehicle -> last logged state

        private static void Refresh()
        {
            units.Clear();
            foreach (var v in Registry.Vehicles.Values)
            {
                if (!v.Alive) continue;
                Unit u = null;
                foreach (var m in v.Modules)
                {
                    if (m.Kind != ModuleKind.ApsControl && m.Kind != ModuleKind.ApsRadar && m.Kind != ModuleKind.ApsLauncher) continue;
                    if (m.Component == null || m.Fraction <= 0f) continue;
                    u ??= new Unit { Vehicle = v };
                    if (m.Kind == ModuleKind.ApsControl) u.Centre ??= m.Component.transform;
                    else if (m.Kind == ModuleKind.ApsRadar) u.Radars.Add(m);
                    else if (ShotsLeft(m) > 0) { u.Launchers.Add(m); if (Parts.Of(m.Component)?.Turreted ?? false) u.HasTurret = true; }
                }
                string off = u == null ? null : u.Centre == null ? "no working control unit" : u.Radars.Count == 0 ? "no working radar"
                    : u.Launchers.Count == 0 ? "no launcher with a charge" : !Power.Has(v) ? "no electrical power" : !Fcs.Available(v) ? "no working fire control system" : "";
                if (off != null && v.Root != null)
                {
                    int rid = v.Root.GetInstanceID();
                    if (stateOf.Count > 256) stateOf.Clear();
                    if (!stateOf.TryGetValue(rid, out var was) || was != off)
                    {
                        stateOf[rid] = off;
                        Plugin.Logger.LogInfo($"APS on '{v.Root.name}': {(off.Length == 0 ? $"active, {u.Radars.Count} radar(s), {u.Launchers.Count} launcher(s)" : "off, " + off)}.");
                    }
                }
                if (u == null || u.Centre == null || u.Radars.Count == 0 || u.Launchers.Count == 0) continue;
                if (!Power.Has(v) || !Fcs.Available(v)) continue;
                units.Add(u);
            }
        }

        private static Vector3 Facing(ModuleInfo m)
        {
            try
            {
                var radio = m.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                if (radio != null) { BakedLook.Anchor(radio, out _, out var rot, out _); return rot * Vector3.forward; }
            }
            catch { }
            return m.Component.transform.forward;
        }

        // ---- the projectile pool ---------------------------------------------------------------------------

        private const byte ActiveFlag = 1, ReleaseFlag = 2;
        private static bool layoutTried;
        private static int stride, flagsOff, posOff, velOff, spawnOff, idOff;
        private static readonly Dictionary<int, float> engaged = new();   // rounds a launcher has already fired at (one charge per round)

        private static bool Layout()
        {
            if (layoutTried) return stride > 0;
            layoutTried = true;
            try
            {
                uint align = 0;
                stride = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<ProjectileInstance>.NativeClassPtr, ref align);
                flagsOff = Offset("flags"); posOff = Offset("position"); velOff = Offset("velocity"); spawnOff = Offset("spawnPoint"); idOff = Offset("ID");
                if (idOff < 0) stride = 0;
                if (stride <= 0 || flagsOff < 0 || posOff < 0 || velOff < 0 || spawnOff < 0) stride = 0;
                Plugin.Verb($"APS: projectile slot 0x{stride:X}, flags 0x{flagsOff:X}, position 0x{posOff:X}, velocity 0x{velOff:X}, spawn 0x{spawnOff:X}.");
            }
            catch (Exception e) { stride = 0; Plugin.Logger.LogError($"APS: projectile layout lookup failed: {e.Message}"); }
            return stride > 0;
        }

        /// <summary>Offset of a ProjectileInstance field inside a pool slot (a value type: the object header removed).</summary>
        private static int Offset(string field)
        {
            var f = typeof(ProjectileInstance).GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return f == null ? -1 : (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null)) - 0x10;
        }

        [HarmonyPatch(typeof(ProjectileRegister), nameof(ProjectileRegister.FixedUpdate))]
        internal static class TickPatch
        {
            private static void Prefix(ProjectileRegister __instance)
            {
                try { Tick(__instance); }
                catch (Exception e) { Plugin.Logger.LogError($"APS tick failed: {e.Message}"); }
            }
        }

        private static void Tick(ProjectileRegister register)
        {
            float now = Time.time;
            if (now >= nextRefresh || now < nextRefresh - 1f) { nextRefresh = now + 0.5f; Refresh(); }
            if (units.Count == 0 || !Layout()) return;
            if (register.Pointer != lastRegister) { lastRegister = register.Pointer; engaged.Clear(); missed.Clear(); }   // a new battle
            var pool = register.pool;
            if (pool == null) return;
            IntPtr array = pool.Pointer;
            long length = *(long*)((byte*)array + 0x18);
            float dt = Time.fixedDeltaTime, reach = InterceptDistance.Value, guard = ProtectRadius.Value, minTravel = MinTravel.Value;
            foreach (var u in units) u.TrackD2 = float.MaxValue;
            for (long i = 0; i < length; i++)
            {
                byte* slot = (byte*)array + 0x20 + i * stride;
                byte flags = slot[flagsOff];
                if ((flags & ActiveFlag) == 0 || (flags & ReleaseFlag) != 0) continue;
                Vector3 p = *(Vector3*)(slot + posOff), vel = *(Vector3*)(slot + velOff);
                float speed = vel.magnitude;
                if (speed < 1f) continue;
                float trigger = reach + speed * dt * 1.5f;   // a fast round must not step past the intercept point
                foreach (var u in units)
                {
                    if (u.Centre == null) continue;
                    Vector3 c = u.Centre.position, rel = c - p;
                    float d2 = rel.sqrMagnitude;
                    if (u.HasTurret && d2 < u.TrackD2 && d2 < TrackRange * TrackRange && speed >= TurretMin.Value && speed <= TurretMax.Value)
                    {
                        Vector3 td = vel / speed;
                        float ta = Vector3.Dot(rel, td);
                        if (ta > 0f && (rel - td * ta).sqrMagnitude < guard * guard * 4f
                            && (*(Vector3*)(slot + spawnOff) - c).sqrMagnitude >= minTravel * minTravel) { u.TrackD2 = d2; u.TrackAt = p; }
                    }
                    if (d2 > (trigger + guard) * (trigger + guard) || d2 < 4f) continue;
                    Vector3 dir = vel / speed;
                    float along = Vector3.Dot(rel, dir);
                    if (along <= 0f || along > trigger) continue;                       // not closing, or not there yet
                    Vector3 sp = *(Vector3*)(slot + spawnOff);
                    int id = *(int*)(slot + idOff);
                    // One charge per round. A new battle hands the ids out again: the register check above clears the set.
                    long key = ((long)id << 32) ^ (uint)u.Centre.GetInstanceID();
                    float side = (rel - dir * along).magnitude;
                    if (side > guard) { if (side < guard + 6f) Missed(key, speed, $"its line passes {side:0.0} m from the control unit (protected radius {guard:0.0} m)"); continue; }   // would pass clear
                    if ((sp - c).sqrMagnitude < minTravel * minTravel) { Missed(key, speed, $"fired from under {minTravel:0} m away"); continue; }
                    // The game hands projectile ids out again (a respawn or new battle starts over), so an entry only counts
                    // for the few seconds its round can still be flying past.
                    if (engaged.TryGetValue(id, out float when) && now - when >= 0f && now - when < 3f) break;
                    if (!Seen(u, p)) { Missed(key, speed, "no working radar has it in view with a clear line"); continue; }
                    var launcher = Pick(u, p, speed, now, out string why);
                    if (launcher == null) { Missed(key, speed, why); continue; }
                    // 0: no filler, the charge is spent for nothing; 1: destroyed; 2: its filler is set off and the solid
                    // slug flies on (the plugin that answered keeps track of it). With no one to ask, every round has filler.
                    int outcome = 1;
                    try { var q = Api.ApsRoundQuery; if (q != null) outcome = q(id); }
                    catch (Exception e) { Plugin.Verb($"APS round query failed: {e.Message}"); }
                    if (outcome == 1)
                    {
                        *(Vector3*)(slot + velOff) = Vector3.zero;
                        slot[flagsOff] = (byte)(flags | ReleaseFlag);
                    }
                    if (engaged.Count > 2048) engaged.Clear();
                    engaged[id] = now;
                    Fired(u, launcher, p, dir, speed, now, outcome);
                    break;
                }
            }
            foreach (var u in units)
            {
                if (!u.HasTurret || u.TrackD2 == float.MaxValue) continue;
                foreach (var l in u.Launchers)
                    if (l.Component != null && l.Fraction > 0f && (Parts.Of(l.Component)?.Turreted ?? false)) Aim(l, u.TrackAt);
            }
        }

        private const float TrackRange = 150f;   // turret launchers turn to a closing round inside this
        private static readonly HashSet<long> missed = new();
        private static IntPtr lastRegister;

        /// <summary>Logs, once per round, why a round inside the engagement zone was not fired at.</summary>
        private static void Missed(long key, float speed, string why)
        {
            if (missed.Count > 512) missed.Clear();
            if (missed.Add(key)) Plugin.Logger.LogInfo($"APS: round at {speed:0} m/s not engaged: {why}.");
        }

        private static bool Seen(Unit u, Vector3 p)
        {
            foreach (var r in u.Radars)
            {
                if (r.Component == null || r.Fraction <= 0f) continue;
                var def = Parts.Of(r.Component);
                Vector3 eye = Origin(r), to = p - eye;
                if (def != null && def.Range > 0f && to.sqrMagnitude > def.Range * def.Range) continue;
                if (def != null && def.ViewSide > 0f)
                {
                    // A sector: so far to each side of the facing, so far above it and below it.
                    Vector3 l = Quaternion.Inverse(Frame(r)) * to;
                    float az = Mathf.Atan2(l.x, l.z) * Mathf.Rad2Deg, el = Mathf.Atan2(l.y, Mathf.Sqrt(l.x * l.x + l.z * l.z)) * Mathf.Rad2Deg;
                    if (Mathf.Abs(az) > def.ViewSide || el > def.ViewUp || el < -def.ViewDown) continue;
                }
                else
                {
                    float view = def?.ViewDeg ?? 360f;
                    if (view < 359.5f && Vector3.Angle(Facing(r), to) > view * 0.5f) continue;
                }
                if (Clear(eye, p)) return true;     // the radar's tip must have a clear line to the round
            }
            return false;
        }

        /// <summary>
        /// Where a part looks or fires from: a radar's tip, a fixed launcher's mouth, the top of a mast or turret. Just
        /// outside its own model, so its ray does not start inside the part.
        /// </summary>
        private static Vector3 Origin(ModuleInfo m)
        {
            var def = Parts.Of(m.Component);
            Vector3 pos = m.Component.transform.position; Quaternion rot = m.Component.transform.rotation;
            try
            {
                var radio = m.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                if (radio != null) BakedLook.Anchor(radio, out pos, out rot, out _);
            }
            catch { }
            if (def == null) return pos;
            bool round = def.Turreted || (def.Kind == ModuleKind.ApsRadar && def.ViewSide <= 0f && def.ViewDeg >= 359.5f);
            return pos + rot * (round ? new Vector3(0f, def.Size.y + 0.05f, 0f) : new Vector3(0f, def.Size.y * 0.5f, def.Size.z * 0.5f + 0.05f));
        }

        /// <summary>Nothing solid (the vehicle itself included) stands between the two points.</summary>
        private static bool Clear(Vector3 from, Vector3 to)
        {
            if (!LineOfSight.Value) return true;
            Vector3 d = to - from;
            float dist = d.magnitude;
            if (dist < 0.6f) return true;
            try { return !Physics.Raycast(new Ray(from, d / dist), dist - 0.3f, -1, QueryTriggerInteraction.Ignore); }
            catch { return true; }
        }

        private static Quaternion Frame(ModuleInfo m)
        {
            try
            {
                var radio = m.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                if (radio != null) { BakedLook.Anchor(radio, out _, out var rot, out _); return rot; }
            }
            catch { }
            return m.Component.transform.rotation;
        }

        private static ModuleInfo Pick(Unit u, Vector3 p, float speed, float now, out string why)
        {
            why = "no launcher has a charge left";
            foreach (var l in u.Launchers)
            {
                if (l.Component == null || l.Fraction <= 0f || ShotsLeft(l) <= 0) continue;
                if (readyAt.TryGetValue(l.Component.Pointer, out float t) && now < t) { why = "launcher still cycling"; continue; }
                bool turret = Parts.Of(l.Component)?.Turreted ?? false;
                float lo = turret ? TurretMin.Value : FixedMin.Value, hi = turret ? TurretMax.Value : FixedMax.Value;
                if (speed < lo || speed > hi) { why = $"outside the launcher's {lo:0}-{hi:0} m/s window"; continue; }
                Vector3 mouth = Origin(l);
                float off = turret ? 0f : Vector3.Angle(Facing(l), p - mouth);
                if (off > FixedCone.Value * 0.5f) { why = $"{off:0} deg off the nearest fixed launcher's facing (covers {FixedCone.Value * 0.5f:0} deg each side)"; continue; }
                if (!Clear(mouth, p)) { why = "the launcher's path to it is blocked"; continue; }      // the charge needs a clear path to the round
                return l;
            }
            return null;
        }

        private static readonly Dictionary<IntPtr, float> yawOf = new();   // turret launcher component -> head yaw (deg, model space)
        private static readonly Dictionary<IntPtr, int> usedOf = new();     // launcher component -> charges spent (for its model)

        /// <summary>Charges a launcher has spent this battle.</summary>
        internal static int Used(IntPtr component) => usedOf.TryGetValue(component, out int n) ? n : 0;

        /// <summary>Where a turret launcher's head points: at the last threat it fired at (0 until then).</summary>
        internal static float TurretYaw(IntPtr component) => yawOf.TryGetValue(component, out float y) ? y : 0f;

        private static void Aim(ModuleInfo launcher, Vector3 at)
        {
            try
            {
                var radio = launcher.Component.TryCast<Sprocket.Vehicles.Radios.Radio>();
                var look = ModelLook.LookOf(radio);
                if (look == null) return;
                Vector3 local = look.InverseTransformPoint(at);
                if (local.x * local.x + local.z * local.z < 1e-6f) return;
                if (yawOf.Count > 512) yawOf.Clear();
                yawOf[launcher.Component.Pointer] = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            }
            catch (Exception e) { Plugin.Verb($"APS turret aim failed: {e.Message}"); }
        }

        private static void Fired(Unit u, ModuleInfo launcher, Vector3 at, Vector3 dir, float speed, float now, int outcome)
        {
            if (Parts.Of(launcher.Component)?.Turreted ?? false) Aim(launcher, at);
            Launch(u, launcher, at);
            launcher.ShotsUsed++;
            if (usedOf.Count > 512) usedOf.Clear();
            usedOf[launcher.Component.Pointer] = launcher.ShotsUsed;
            if (readyAt.Count > 512) readyAt.Clear();
            readyAt[launcher.Component.Pointer] = now + Cycle.Value;
            if (ShotsLeft(launcher) <= 0) nextRefresh = 0f;
            Plugin.Verb($"APS: round at {speed:0} m/s {(outcome == 1 ? "destroyed" : outcome == 2 ? "stripped to its slug" : "engaged, no filler: not stopped")} {Vector3.Distance(at, u.Centre.position):0.0} m out; launcher has {ShotsLeft(launcher)} left.");
            if (!Api.RaiseApsIntercepted(u.Vehicle.Root, at, dir)) Pop(at);
        }

        // ---- the launch: a flash and a thump at the launcher ------------------------------------------------

        private static AudioClip thump;

        private static void Launch(Unit u, ModuleInfo launcher, Vector3 threat)
        {
            try
            {
                var t = launcher.Component.transform;
                Vector3 to = threat - t.position;
                Vector3 dir = to.sqrMagnitude > 1e-6f ? to.normalized : t.forward;
                Vector3 muzzle = Origin(launcher);
                if (thump == null)
                {
                    const int rate = 22050;
                    var data = new float[rate * 3 / 10];
                    var rng = new System.Random(11);
                    float phase = 0f, hiss = 0f;
                    for (int i = 0; i < data.Length; i++)
                    {
                        float s = i / (float)rate;
                        phase += (110f - 180f * s) * 2f * MathF.PI / rate;          // a falling thump
                        float n = (float)rng.NextDouble() * 2f - 1f;
                        hiss += (n - hiss) * 0.6f;                                  // the charge leaving the tube
                        data[i] = MathF.Sin(phase) * MathF.Exp(-s * 18f) * 0.8f + hiss * MathF.Exp(-s * 30f) * 0.5f;
                    }
                    thump = TurbineSound.MakeClip("aps launch", data, 1, rate);
                }
                AudioSource.PlayClipAtPoint(thump, muzzle, Volume.Value);
                var go = new GameObject("aps launch flash");
                go.transform.position = muzzle;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point; light.range = 10f; light.intensity = 1500f; light.color = new Color(1f, 0.85f, 0.6f);
                UnityEngine.Object.Destroy(go, 0.06f);
                Api.RaiseApsLaunched(u.Vehicle.Root, muzzle, dir);
            }
            catch (Exception e) { Plugin.Verb($"APS launch effect failed: {e.Message}"); }
        }

        // ---- fallback effect (no other plugin draws the explosion) -----------------------------------------

        private static AudioClip pop;

        private static void Pop(Vector3 at)
        {
            try
            {
                if (pop == null)
                {
                    const int rate = 22050;
                    var data = new float[rate / 3];
                    var rng = new System.Random(7);
                    float low = 0f;
                    for (int i = 0; i < data.Length; i++)
                    {
                        float t = i / (float)rate;
                        low += ((float)rng.NextDouble() * 2f - 1f - low) * 0.25f;
                        data[i] = low * MathF.Exp(-t * 14f) * 0.9f;
                    }
                    pop = TurbineSound.MakeClip("aps interception", data, 1, rate);
                }
                AudioSource.PlayClipAtPoint(pop, at, Volume.Value);
                var go = new GameObject("aps flash");
                go.transform.position = at;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point; light.range = 25f; light.intensity = 4000f; light.color = new Color(1f, 0.82f, 0.55f);
                UnityEngine.Object.Destroy(go, 0.08f);
            }
            catch (Exception e) { Plugin.Verb($"APS flash failed: {e.Message}"); }
        }

        // ---- designer panel --------------------------------------------------------------------------------

        [HarmonyPatch(typeof(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor), nameof(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor.OnGUI))]
        internal static class PanelPatch
        {
            private static void Postfix(Sprocket.VehicleDesigner.Modules.VehicleObjectEditor __instance, Sprocket.UI.IGUILayout layout)
            {
                try
                {
                    var def = Parts.OfGuid(__instance.target?.GUID);
                    if (layout == null || def == null) return;
                    if (def.Kind != ModuleKind.ApsRadar && def.Kind != ModuleKind.ApsLauncher) return;
                    var d = new Sprocket.UI.IGUIElementDrawer(layout.Pointer);
                    layout.BeginDropdown("Active protection", true, null);
                    if (def.Kind == ModuleKind.ApsRadar)
                    {
                        if (def.ViewSide > 0f)
                        {
                            d.InfoField($"Sides: \u00b1{def.ViewSide:0}\u00b0", 1);
                            d.InfoField($"Up: {def.ViewUp:0}\u00b0  Down: {def.ViewDown:0}\u00b0", 1);
                        }
                        else d.InfoField($"View: {def.ViewDeg:0}\u00b0", 1);
                        if (def.Range > 0f) d.InfoField($"Range: {def.Range:0} m", 1);
                    }
                    else
                    {
                        d.InfoField($"Charges: {def.Shots}", 1);
                        d.InfoField(def.Turreted ? "Cover: 360\u00b0" : $"Cover: {FixedCone.Value:0}\u00b0", 1);
                        d.InfoField($"Speed: {(def.Turreted ? TurretMin.Value : FixedMin.Value):0}\u2013{(def.Turreted ? TurretMax.Value : FixedMax.Value):0} m/s", 1);
                    }
                    layout.EndDropdown();
                }
                catch (Exception e) { Plugin.Logger.LogError($"APS panel failed: {e.Message}"); }
            }
        }
    }
}
