using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// A gun's mechanical loader (another mod's part, e.g. a carousel autoloader). The owner fills Stock at the start of
    /// a battle, keeps Working current and answers Begin; Ammo Overhaul runs the cycle: the gun goes to its loading
    /// position, and once RamAt seconds have passed with the loader working and the gun in position, the round is in.
    /// A type the loader does not carry, or a loader that is not working, falls back to the crew and the racks.
    /// </summary>
    public sealed class AutoloaderFeed
    {
        /// <summary>Rounds per ammo type (AutoloaderApi.Labels order). Set by the owner; Ammo Overhaul counts them down.</summary>
        public readonly int[] Stock = new int[AmmoKinds.Count];
        /// <summary>Power, fire control and the mechanism itself; while false a cycle under way is dropped (Aborted) and the crew loads.</summary>
        public bool Working = true;
        /// <summary>A cycle starts for this type: the owner picks the seat and returns the seconds until the round is rammed.</summary>
        public Func<int, float> Begin;
        /// <summary>A round of this type went back into the loader (ammunition switch); the owner gives it a seat.</summary>
        public Action<int> Returned;
        /// <summary>The cycle's round is in the gun.</summary>
        public Action<int> Rammed;
        /// <summary>The cycle was dropped before the ram (the mechanism stopped working): its round of this type went back into the
        /// loader (Stock already counts it); the owner puts it back in its seat and resets the cycle. Null: Returned is called.</summary>
        public Action<int> Aborted;
        public string Name = "autoloader";
        /// <summary>The rounds sitting in the loader, for hits: seat, ammo type and the drawn pieces from AutoloaderApi.SpawnPiece
        /// (either may be null). Null: the loader's rounds cannot be hit.</summary>
        public Func<List<SeatRound>> Rounds;
        /// <summary>A seated round was destroyed by a hit (already taken from Stock): the owner empties the seat.</summary>
        public Action<int> Destroyed;
        /// <summary>The loadout to restock towards (rounds per type); null: no restocking.</summary>
        public int[] Full;
        /// <summary>The mechanism is not destroyed (restocking needs only this, not power or a loader).</summary>
        public bool Intact = true;
        /// <summary>A round is being moved from a rack into the carousel (its type), for the owner's look; -1 none.</summary>
        public int Refilling { get; internal set; } = -1;
        internal AutoloaderFeeds.RefillJob Job;

        // The cycle, for the owner's animation.
        public bool Cycling { get; internal set; }
        public int Type { get; internal set; } = -1;
        public float Elapsed { get; internal set; }
        public float RamAt { get; internal set; }
        /// <summary>The mechanism is ready to ram but the gun is not at its loading position yet.</summary>
        public bool WaitingForGun { get; internal set; }

        // One storage per type: the game's own ammo source object, so the gun fires the right projectile.
        internal readonly AmmoRackBehaviour[] Stores = new AmmoRackBehaviour[AmmoKinds.Count];
        internal readonly bool[] Missing = new bool[AmmoKinds.Count];
        internal float LastTick;
        internal readonly IntPtr Owner = new IntPtr(-(++owners));
        private static long owners;
        /// <summary>The gun's elevation for loading, in degrees (the elevation the loader was built for).</summary>
        public float LoadAngle = 0f;
        /// <summary>The cycle holds at this many seconds until the gun is at its loading angle (the ram waits for the gun); -1: only the
        /// ram itself waits.</summary>
        public float GunBy = -1f;
        /// <summary>The gun is waiting on an empty autoloader (logged once).</summary>
        public bool Empty;
        /// <summary>Seconds the gunner has been idle (refills with no loader).</summary>
        public float GunnerIdle;
        internal int LoadedType = -1;
    }

    /// <summary>One round in a loader seat.</summary>
    public sealed class SeatRound
    {
        public int Seat, Type;
        public UnityEngine.GameObject Projectile, Charge;
    }

    internal static class AutoloaderFeeds
    {
        /// <summary>Every linked feed with its gun.</summary>
        internal static List<(Cannon Cannon, AutoloaderFeed Feed)> All()
        {
            var list = new List<(Cannon, AutoloaderFeed)>();
            foreach (var kv in byCannon) if (cannonObj.TryGetValue(kv.Key, out var c) && c != null && !c.WasCollected) list.Add((c, kv.Value));
            return list;
        }

        private static readonly Dictionary<IntPtr, AutoloaderFeed> byCannon = new();   // Cannon pointer
        private static readonly Dictionary<IntPtr, Cannon> cannonObj = new();   // the gun object each feed was linked to
        private static readonly Dictionary<IntPtr, IntPtr> cannonOfTask = new();
        private static readonly Dictionary<IntPtr, int> tookFrame = new();
        private static readonly HashSet<IntPtr> missLogged = new();

        internal static void Set(Cannon cannon, AutoloaderFeed feed)
        {
            if (cannon == null) return;
            if (feed != null && !AutoloaderApi.TakesAutoloader(cannon)) { Plugin.Logger.LogInfo($"Autoloader feed: {feed.Name} refused on Launcher or autocannon '{cannon.name}'."); return; }
            if (feed == null) { byCannon.Remove(cannon.Pointer); cannonObj.Remove(cannon.Pointer); }
            else { byCannon[cannon.Pointer] = feed; cannonObj[cannon.Pointer] = cannon; }
            if (feed != null) Plugin.Logger.LogInfo($"Autoloader feed: {feed.Name} on cannon {cannon.Pointer.ToInt64():X} '{cannon.name}'.");
            missLogged.Clear();
            cannonOfTask.Clear();
        }

        private static readonly Dictionary<IntPtr, float> nextTrace = new();
        private static string PathOf(Transform t) { string p = ""; for (int i = 0; t != null && i < 6; i++, t = t.parent) p = t.name + (p.Length > 0 ? "/" + p : ""); return p; }

        /// <summary>Every 3 s while a feed exists: each gun's load state and whether it reaches a feed (diagnostic).</summary>
        internal static void Trace(LoadTask task)
        {
            if (task == null || byCannon.Count == 0) return;
            if (nextTrace.TryGetValue(task.Pointer, out float due) && Time.unscaledTime < due) return;
            nextTrace[task.Pointer] = Time.unscaledTime + 3f;
            try
            {
                Cannon c = null;
                try { c = LauncherRuntime.CannonOf(LauncherRuntime.BehaviourOf(task)); } catch { }
                var f = Of(task);
                string feeds = "";
                foreach (var kv in cannonObj) feeds += $" [{kv.Key.ToInt64():X} {(kv.Value != null ? PathOf(kv.Value.transform) : "gone")}]";
                Plugin.Logger.LogInfo($"Autoloader trace: task {task.Pointer.ToInt64():X} state {task.state} player {AmmoSelect.IsPlayer(task)}, cannon {(c != null ? c.Pointer.ToInt64().ToString("X") + " " + PathOf(c.transform) : "none")}, feed {(f != null ? f.Name + (f.Working ? " working" : " not working") + " cycling " + f.Cycling : "none")}; feeds on:{feeds}");
            }
            catch (Exception e) { Plugin.Logger.LogInfo($"Autoloader trace failed: {e.Message}"); }
        }

        /// <summary>The load task of the gun a feed is linked to: its own Cannon or the nearest one above it with a behaviour.</summary>
        private static LoadTask TaskOf(Cannon c)
        {
            for (var t = c != null ? c.transform : null; t != null; t = t.parent)
            {
                var cc = t.GetComponent<Cannon>();
                var b = cc != null ? cc.behaviour : null;
                var lt = b?.loadTask?.TryCast<LoadTask>();
                if (lt != null) return lt;
            }
            return null;
        }

        /// <summary>
        /// Every frame: a working autoloader drives its gun's loading itself, so the gun loads with no loader in the crew
        /// (the game only updates a load task through a loader). Runs after the game's update in the same frame is skipped.
        /// </summary>
        /// <summary>Seconds of refill work the gunner does per second (half a loader's pace).</summary>
        private const float GunnerPace = 0.5f;

        /// <summary>
        /// With no loader at work on this gun (the game has not updated its load task for half a second), the gunner refills
        /// the autoloader from the racks once idle (gun loaded, nothing asked) for the restock idle time, at half pace. A
        /// loader refills from the restock update (Restock) at full pace.
        /// </summary>
        private static void GunnerRefill(LoadTask task, AutoloaderFeed feed)
        {
            if (Restock.Enabled == null || !Restock.Enabled.Value) return;
            var st = Restock.StateFor(task);
            if (Time.time - st.LastTick < 0.5f) { feed.GunnerIdle = 0f; return; }   // a loader is at work
            float dt = Time.deltaTime;
            feed.GunnerIdle = Restock.Idle(task) ? feed.GunnerIdle + dt : 0f;
            Refill(task, feed, dt * GunnerPace, feed.GunnerIdle >= Restock.IdleSeconds.Value);
        }

        internal static void Tick()
        {
            if (cannonObj.Count == 0) return;
            List<IntPtr> gone = null;
            foreach (var kv in cannonObj)
            {
                try
                {
                    if (kv.Value == null || kv.Value.WasCollected) { (gone ??= new()).Add(kv.Key); continue; }
                    if (!byCannon.TryGetValue(kv.Key, out var feed) || feed == null) continue;
                    var task = TaskOf(kv.Value);
                    if (task == null || AutocannonFeed.Handles(task)) continue;
                    cannonOfTask[task.Pointer] = kv.Key;
                    Restock.RememberWeapon(task);   // the ammo selector finds the gun through this (filled by a loader's update otherwise)
                    GunnerRefill(task, feed);
                    if (feed.Working && !Took(task)) UpdateRequest(task, feed);
                }
                catch (Exception e) { Plugin.Verb($"Autoloader tick failed: {e.Message}"); }
            }
            if (gone != null) foreach (var p in gone) { cannonObj.Remove(p); byCannon.Remove(p); }
        }

        internal static void Clear() { byCannon.Clear(); cannonObj.Clear(); cannonOfTask.Clear(); tookFrame.Clear(); }

        internal static AutoloaderFeed Of(LoadTask task)
        {
            if (task == null || byCannon.Count == 0) return null;
            if (!cannonOfTask.TryGetValue(task.Pointer, out var cp))
            {
                cp = IntPtr.Zero;
                try
                {
                    var c = LauncherRuntime.CannonOf(LauncherRuntime.BehaviourOf(task));
                    if (c != null && AutoloaderApi.TakesAutoloader(c))   // a Launcher or autocannon never takes a feed, even mounted on the gun that has one
                    {
                        cp = c.Pointer;
                        // A gun has more than one Cannon object (the mount and its model): a feed linked to one of its
                        // parents or children is this gun's.
                        if (!byCannon.ContainsKey(cp))
                            foreach (var kv in cannonObj)
                            {
                                var fc = kv.Value;
                                if (fc == null) continue;
                                if (fc.transform.IsChildOf(c.transform) || c.transform.IsChildOf(fc.transform)) { cp = kv.Key; break; }
                            }
                    }
                }
                catch { }
                cannonOfTask[task.Pointer] = cp;
            }
            if (cp != IntPtr.Zero && byCannon.TryGetValue(cp, out var f)) return f;
            if (missLogged.Add(task.Pointer))
            {
                string keys = string.Join(", ", byCannon.Keys);
                Plugin.Logger.LogInfo($"Autoloader feed: load task {task.Pointer.ToInt64():X} is on cannon {cp.ToInt64():X}, no feed there (feeds on: {keys}).");
            }
            return null;
        }

        /// <summary>Whether the feed ran this task's request this frame (the crew loader's patches stand aside).</summary>
        internal static bool Took(LoadTask task) => task != null && tookFrame.TryGetValue(task.Pointer, out int f) && f == Time.frameCount;

        /// <summary>Rounds of each label the feed can load now (for the ammunition choice).</summary>
        internal static void AddStock(LoadTask task, SortedDictionary<string, int> stock)
        {
            var feed = Of(task);
            if (feed == null || !feed.Working) return;
            for (int k = 0; k < AmmoKinds.Count; k++)
            {
                if (feed.Stock[k] <= 0 || feed.Missing[k]) continue;
                string label = AmmoKinds.Label(k);
                stock.TryGetValue(label, out int have);
                stock[label] = have + feed.Stock[k];
            }
        }

        private static int KindOf(string label)
        {
            if (label == null) return -1;
            for (int k = 0; k < AmmoKinds.Count; k++) if (AmmoKinds.Label(k) == label) return k;
            return -1;
        }

        private static bool Ours(AutoloaderFeed feed, IAmmoSource rack, out int type)
        {
            type = -1;
            if (rack == null) return false;
            for (int k = 0; k < feed.Stores.Length; k++)
                if (feed.Stores[k] != null && feed.Stores[k].Pointer == rack.Pointer) { type = k; return true; }
            return false;
        }

        /// <summary>The storage object for a type: the game's projectile type of this gun's shell for that ammunition.</summary>
        /// <summary>
        /// Registers a shell type for this battle the way a vanilla rack does (AmmoRack.EnableBehaviour, read from
        /// GameAssembly): name "{calibre}{identifier}", mass 1.59e-5 x calibre^3 (mm), diameter and length 1x and 3x the
        /// calibre, minimum speed 1, lifetime 10 s. The game registers only the types its racks hold, so a type carried
        /// only in an autoloader is not there otherwise.
        /// </summary>
        private static void RegisterType(IProjectileTypeRegister register, ShellSlotBlueprint slot, ShellBlueprint entry)
        {
            float d = slot.Diameter;
            string name = slot.Diameter.ToString();
            try { name += Sprocket.DamageModelling.ProjectileFunctionDefinition.GetProjectileIdentifier(entry.FunctionDefinitions.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Sprocket.DamageModelling.ProjectileFunctionDefinition>>()); } catch { }
            register.Create(name, entry.ProjectileTypeGuid, Mathf.Pow(d, 3f) * 1.59e-5f, d * 0.001f, d * 3f * 0.001f, 1f, 10f, entry.FunctionDefinitions);
            Plugin.Logger.LogInfo($"Autoloader: registered shell type {name} for this battle.");
        }

        private static AmmoRackBehaviour Store(AutoloaderFeed feed, LoadTask task, int type)
        {
            if (feed.Stores[type] != null) return feed.Stores[type];
            if (feed.Missing[type]) return null;
            try
            {
                var cannon = LauncherRuntime.CannonOf(LauncherRuntime.BehaviourOf(task));
                var entry = AmmoKinds.Entry(cannon?.ShellBlueprint, type);
                var register = IProjectileTypeRegister.Instance;
                if (entry != null && register != null && !register.IsRegistered(entry.ProjectileTypeGuid)) RegisterType(register, cannon.ShellBlueprint, entry);
                if (entry != null && register != null && register.IsRegistered(entry.ProjectileTypeGuid))
                {
                    var id = register.GetID(entry.ProjectileTypeGuid);
                    var s = new AmmoRackBehaviour(feed.Name + " " + AmmoKinds.Label(type), id, task.Request.SizeID, 1);
                    feed.Stores[type] = s;
                    return s;
                }
                Plugin.Logger.LogWarning($"Autoloader: {AmmoKinds.Label(type)} is not a projectile type of this battle; the {feed.Name} cannot load it.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autoloader: no {AmmoKinds.Label(type)} storage: {e.Message}"); }
            feed.Missing[type] = true;
            return null;
        }

        internal sealed class RefillJob
        {
            public int Type;
            public AmmoRackBehaviour Source, Charge;
            public float Seconds, Progress;
        }

        /// <summary>Restock multiplier for refilling an autoloader from the racks (balance: twice a crew restock).</summary>
        internal const float RefillFactor = 2f;

        /// <summary>
        /// Refills the autoloader from the vehicle's racks towards its loadout while the gun is loaded and idle. Needs only
        /// the mechanism intact: no loader, no power. True while a refill is under way (the crew's restock waits).
        /// </summary>
        internal static bool Refill(LoadTask task, AutoloaderFeed feed, float dt, bool idle)
        {
            if (feed.Job != null)
            {
                if (!feed.Intact) return true;   // paused
                var j = feed.Job;
                j.Progress += dt / Mathf.Max(0.05f, j.Seconds);
                if (j.Progress < 1f) return true;
                feed.Stock[j.Type]++;
                try { feed.Returned?.Invoke(j.Type); } catch { }
                feed.Job = null;
                feed.Refilling = -1;
                Plugin.Verb($"Autoloader refill: {AmmoKinds.Label(j.Type)} into the {feed.Name} ({feed.Stock[j.Type]} now).");
                return true;
            }
            if (!idle || !feed.Intact || feed.Cycling || feed.Full == null) return false;
            int chambered = -1;
            try { if (task.state == LoadState.Loaded && Ours(feed, task.rack, out int t0)) chambered = t0; } catch { }
            var racks = Restock.RacksOf(task);
            for (int k = 0; k < AmmoKinds.Count && k < feed.Full.Length; k++)
            {
                int want = feed.Full[k] - (chambered == k ? 1 : 0);
                if (feed.Stock[k] >= want || feed.Missing[k]) continue;
                string label = AmmoKinds.Label(k);
                Restock.Rack whole = null, proj = null, charge = null;
                foreach (var r in racks)
                {
                    int n; try { n = r.Behaviour.AmountStored; } catch { continue; }
                    if (n < 1) continue;
                    if (r.Kind == RackKind.Charge) { if (charge == null || r.Distance < charge.Distance) charge = r; continue; }
                    RackMix.Prefer(r.Behaviour, label);
                    if (AmmoSelect.LabelOf(r.Behaviour) != label) continue;
                    if (r.Kind == RackKind.Projectile) { if (proj == null || r.Distance < proj.Distance) proj = r; }
                    else if (whole == null || r.Distance < whole.Distance) whole = r;
                }
                float m, tr, seconds;
                var job = new RefillJob { Type = k };
                try
                {
                    if (whole != null)
                    {
                        Loading.RackWork(whole.Behaviour, whole.Kind, whole.Distance, out m, out tr);
                        seconds = m + tr;
                        if (!whole.Behaviour.TakeShell()) continue;
                        job.Source = whole.Behaviour;
                    }
                    else if (proj != null && charge != null)
                    {
                        Loading.RackWork(proj.Behaviour, proj.Kind, proj.Distance, out m, out tr);
                        Loading.RackWork(charge.Behaviour, charge.Kind, charge.Distance, out float cm, out float ct);
                        seconds = m + tr + cm + ct;
                        if (!proj.Behaviour.TakeShell()) continue;
                        if (!charge.Behaviour.TakeShell()) { proj.Behaviour.LoadAmmo(1); continue; }
                        job.Source = proj.Behaviour; job.Charge = charge.Behaviour;
                    }
                    else continue;
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"Autoloader refill timing failed: {e.Message}"); return false; }
                job.Seconds = seconds * RefillFactor * Mathf.Max(0.01f, Restock.TimeMultiplier.Value);
                feed.Job = job;
                feed.Refilling = k;
                Plugin.Verb($"Autoloader refill started: {label} from the racks into the {feed.Name}, {job.Seconds:0.0} s.");
                return true;
            }
            return false;
        }

        /// <summary>LoadTask.UpdateRequest for a gun with a feed. True: let the crew loader (and vanilla) run.</summary>
        internal static bool UpdateRequest(LoadTask task, AutoloaderFeed feed)
        {
            var state = task.state;
            var request = task.currentRequest;
            float now = Time.time, dt = Mathf.Clamp(now - feed.LastTick, 0f, 0.2f);
            feed.LastTick = now;

            if (state == LoadState.Loading) return true;   // a crew load is under way: let it finish
            if (state == LoadState.Loaded)
            {
                if (!Ours(feed, task.rack, out int t)) return true;
                if (request == LoadRequest.Unused)
                {
                    feed.Stock[t]++;   // the round goes back to the carousel
                    feed.Returned?.Invoke(t);
                    task.rack = null;
                    task.SetState(LoadState.Unloaded);
                    Plugin.Verb($"Autoloader: {AmmoKinds.Label(t)} round returned to the {feed.Name}.");
                }
                else if (request == LoadRequest.Consumed)
                {
                    task.rack = null;
                    task.SetState(LoadState.Unloaded);
                }
                else { tookFrame[task.Pointer] = Time.frameCount; return false; }
            }

            if (feed.Cycling)
            {
                tookFrame[task.Pointer] = Time.frameCount;
                if (!feed.Working) { Abort(feed); return true; }   // the mechanism stopped: the round goes back and the crew loads
                var behaviour = LauncherRuntime.BehaviourOf(task);
                bool inPosition = LoadingPosition.Hold(feed.Owner, LauncherRuntime.CannonOf(behaviour), behaviour,
                    new List<Vector2> { new Vector2(feed.LoadAngle - 0.5f, feed.LoadAngle + 0.5f) });
                float cap = feed.GunBy >= 0f && !inPosition ? Mathf.Min(feed.GunBy, feed.RamAt) : feed.RamAt;
                if (feed.Elapsed < cap) feed.Elapsed = Mathf.Min(feed.Elapsed + dt, cap);   // never back: a gun leaving position mid-ram only delays the finish
                feed.WaitingForGun = feed.Elapsed >= feed.RamAt && !inPosition;
                if (feed.Elapsed < feed.RamAt || !inPosition) return false;
                Complete(task, feed);
                return false;
            }

            string want = null;
            try { want = AmmoSelect.Want(task); } catch { }
            int kind = KindOf(want);
            // The pick is not in the loader but the loader has rounds: it loads one of its own (the last type it loaded first),
            // and the pick follows, so the selector shows what is coming.
            if (feed.Working && (kind < 0 || feed.Stock[kind] <= 0 || feed.Missing[kind]))
            {
                int alt = feed.LoadedType >= 0 && feed.Stock[feed.LoadedType] > 0 && !feed.Missing[feed.LoadedType] ? feed.LoadedType : -1;
                for (int k = 0; alt < 0 && k < AmmoKinds.Count; k++) if (feed.Stock[k] > 0 && !feed.Missing[k]) alt = k;
                if (alt >= 0)
                {
                    Plugin.Verb($"Autoloader: {want ?? "nothing"} is not in the {feed.Name}; loading {AmmoKinds.Label(alt)} from it.");
                    kind = alt; want = AmmoKinds.Label(alt);
                    try { if (AmmoSelect.IsPlayer(task)) AmmoSelect.Choose(task, want); } catch { }
                }
            }
            if (!feed.Working) return true;   // hand loading around the mechanism
            // A working autoloader is the only way into the gun: with nothing it can load, the gun waits for the refill
            // (the crew restocks the carousel from the racks) rather than the crew loading from a rack.
            if (kind < 0 || feed.Stock[kind] <= 0 || Store(feed, task, kind) == null)
            {
                if (!feed.Empty) { feed.Empty = true; Plugin.Verb($"Autoloader: the {feed.Name} has nothing to load; the gun waits for a refill."); }
                tookFrame[task.Pointer] = Time.frameCount;
                return false;
            }
            feed.Empty = false;

            feed.Stock[kind]--;
            float ram = 3f;
            try { if (feed.Begin != null) ram = feed.Begin(kind); } catch (Exception e) { Plugin.Logger.LogError($"Autoloader begin failed: {e.Message}"); }
            feed.Type = kind;
            feed.RamAt = Mathf.Max(0.1f, ram);
            feed.Elapsed = 0f;
            feed.Cycling = true;
            feed.WaitingForGun = false;
            task.rack = null;
            tookFrame[task.Pointer] = Time.frameCount;
            Plugin.Verb($"Autoloader: {feed.Name} cycling {want} ({feed.Stock[kind]} left), rammed in {feed.RamAt:0.0} s.");
            return false;
        }

        /// <summary>Drops the cycle before the ram: the round back into the loader, the gun released from its loading position.</summary>
        private static void Abort(AutoloaderFeed feed)
        {
            int t = feed.Type;
            feed.Cycling = false;
            feed.WaitingForGun = false;
            feed.Elapsed = 0f;
            LoadingPosition.Release(feed.Owner);
            if (t < 0 || t >= feed.Stock.Length) return;
            feed.Stock[t]++;
            try { if (feed.Aborted != null) feed.Aborted(t); else feed.Returned?.Invoke(t); } catch { }
            Plugin.Verb($"Autoloader: {feed.Name} stopped mid-cycle; the {AmmoKinds.Label(t)} round went back and the crew loads by hand.");
        }

        private static void Complete(LoadTask task, AutoloaderFeed feed)
        {
            int t = feed.Type;
            var s = feed.Stores[t];
            feed.Cycling = false;
            feed.WaitingForGun = false;
            LoadingPosition.Release(feed.Owner);
            s.LoadAmmo(1);
            s.TakeShell();
            task.rack = new IAmmoSource(s.Pointer);
            try
            {
                var cannon = LauncherRuntime.CannonOf(LauncherRuntime.BehaviourOf(task));
                var slot = cannon?.ShellBlueprint;
                if (slot != null)
                {
                    float pm = AutoloaderApi.RoundMass(cannon, t);
                    task.currentLoadInfo = new ShellLoadInfo(pm, 0f, (slot.PropellantLength * 0.001f) + AutoloaderApi.ProjectileLength(cannon, t));
                }
            }
            catch { }
            task.currentRequest = LoadRequest.None;
            task.SetState(LoadState.Loaded);
            feed.LoadedType = t;
            try { feed.Rammed?.Invoke(t); } catch { }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.UpdateRequest))]
    internal static class AutoloaderUpdateRequestPatch
    {
        [HarmonyPriority(Priority.First + 1)]
        private static bool Prefix(LoadTask __instance)
        {
            try
            {
                var feed = AutoloaderFeeds.Of(__instance);
                if (feed == null || AutocannonFeed.Handles(__instance)) return true;
                return AutoloaderFeeds.UpdateRequest(__instance, feed);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Autoloader feed failed: {e}");
                return true;
            }
        }
    }
}

namespace AmmoOverhaul
{
    /// <summary>A gun whose autoloader is not working is loaded by hand around the mechanism: handling (pickup and ram)
    /// takes twice as long; the walk from the rack is unchanged.</summary>
    [HarmonyLib.HarmonyPatch(typeof(Sprocket.Vehicles.Weapons.LoadTask), nameof(Sprocket.Vehicles.Weapons.LoadTask.Update))]
    internal static class AutoloaderHandLoadPatch
    {
        internal const float Slowdown = 2f;

        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
        private static bool Prefix(Sprocket.Vehicles.Weapons.LoadTask __instance, ref float manipulationSpeed)
        {
            try
            {
                // A working autoloader is the only way in: the loader does not walk to a rack (the feed drives the task).
                var own = AutoloaderFeeds.Of(__instance);
                if (own != null && own.Working && !AutocannonFeed.Handles(__instance) && __instance.state != Sprocket.WeaponFramework.LoadState.Loading)
                {
                    if (!AutoloaderFeeds.Took(__instance)) AutoloaderFeeds.UpdateRequest(__instance, own);
                    return false;
                }
                AutoloaderFeeds.Trace(__instance);
                if (manipulationSpeed <= 0f) return true;
                var feed = AutoloaderFeeds.Of(__instance);
                if (feed != null && !feed.Working && __instance.state == Sprocket.WeaponFramework.LoadState.Loading)
                    manipulationSpeed /= Slowdown;
            }
            catch { }
            return true;
        }
    }
}
