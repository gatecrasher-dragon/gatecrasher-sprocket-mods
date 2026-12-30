using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /*
     * Autocannon feed and rate of fire (read from GameAssembly, 2026-12-16):
     *  - WeaponBehaviour.get_CanFire = Functioning && loadTask.State == Loaded && a loaded type; there is no
     *    cooldown. A held trigger (Gunner.ExecutePerform) and the AI (GunnerAI.Step) fire whenever it is true.
     *  - CannonBehaviour.FireInternal launches, then RequestReload(Consumed) runs LoadTask.UpdateRequest at once.
     *
     * This mod:
     *  - feeds an autocannon from its Magazine only: in UpdateRequest the next round is taken from the magazine
     *    and the task goes straight to Loaded (no crew trip);
     *  - gates CanFire to the gun's rate of fire (60 / rpm between shots);
     *  - when the magazine is empty, or another ammunition type is selected, starts one crew trip to a rack
     *    holding rounds of the wanted type (a spare magazine's worth), timed with the vanilla loader rules for
     *    the full magazine's mass and size plus a fixed change time. When the trip completes the magazine is
     *    refilled from the racks and the first round chambered. A part-used magazine's rounds go back to a
     *    rack of their type.
     * Magazines are never a crew loading source (the rack finder drops them).
     */
    internal static class AutocannonFeed
    {
        internal static ConfigEntry<float> ChangeSeconds, ChangePerKg, GapLimitCm, SwapPatience;
        internal static ConfigEntry<bool> EnforceGap;

        internal static void Bind(ConfigFile config)
        {
            ChangeSeconds = config.Bind("Autocannon", "Magazine change time (s)", 10f,
                "Time to strip the empty magazine and seat the new one, added to the loader's trip to the rack (at full crew efficiency).");
            ChangePerKg = config.Bind("Autocannon", "Magazine change time per kg (s)", 0.1f,
                "Added to the magazine change for every kilogram of the full magazine (rounds and body): a big drum takes far longer to change than a small box.");
            if (Math.Abs(ChangeSeconds.Value - 2f) < 1e-3f || Math.Abs(ChangeSeconds.Value - 5f) < 1e-3f) ChangeSeconds.Value = 10f; // rebalanced: the old defaults give way
            if (Math.Abs(ChangePerKg.Value - 0.05f) < 1e-4f) ChangePerKg.Value = 0.1f;
            SwapPatience = config.Bind("Autocannon", "AI magazine swap patience", 1f,
                "The AI gives up a part-used magazine for another ammunition type only after it has wanted that type for this many times the duration of the magazine change. 0: it changes at once.");
            GapLimitCm = config.Bind("Autocannon", "Magazine gap limit (cm)", 3f,
                "The magazine must sit within this distance of the breech.");
            EnforceGap = config.Bind("Autocannon", "Enforce magazine gap", false,
                "When on, an autocannon whose magazine is further from the breech than the limit cannot fire. Off: the gap is only shown in the autocannon panel.");
        }

        // ------------------------------------------------------------------ magazine placement

        internal static bool LocalBox(Transform frame, Transform root, string namePrefix, out Vector3 lo, out Vector3 hi)
        {
            lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            bool any = false;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null) continue;
                if (namePrefix != null && !mf.gameObject.name.StartsWith(namePrefix)) continue;
                var mesh = mf.sharedMesh;
                if (mesh == null) continue;
                var b = mesh.bounds;
                Vector3 c = b.center, e = b.extents;
                for (int i = 0; i < 8; i++)
                {
                    var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                    var p = frame.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    any = true;
                }
            }
            return any;
        }

        /// <summary>
        /// Gap (m) between the magazine's body and the cannon's breech, measured between their boxes in the
        /// breech's own frame. NaN when either cannot be found.
        /// </summary>
        internal static float GapMetres(Cannon cannon, AmmoRack magazine)
        {
            try
            {
                if (cannon == null || magazine == null) return float.NaN;
                var breech = cannon.GetComponentInChildren<CannonBreech>(true);
                if (breech == null) return float.NaN;
                var frame = breech.transform;
                if (!LocalBox(frame, frame, null, out var blo, out var bhi)) return float.NaN;
                if (!LocalBox(frame, magazine.transform, Magazines.BodyName, out var mlo, out var mhi) &&
                    !LocalBox(frame, magazine.transform, null, out mlo, out mhi)) return float.NaN;
                float dx = Math.Max(0f, Math.Max(blo.x - mhi.x, mlo.x - bhi.x));
                float dy = Math.Max(0f, Math.Max(blo.y - mhi.y, mlo.y - bhi.y));
                float dz = Math.Max(0f, Math.Max(blo.z - mhi.z, mlo.z - bhi.z));
                float scale = Math.Max(1e-4f, frame.lossyScale.x);
                return MathF.Sqrt(dx * dx + dy * dy + dz * dz) * scale;
            }
            catch { return float.NaN; }
        }

        internal static float GapLimitMetres => Math.Max(0f, GapLimitCm?.Value ?? 3f) / 100f;

        internal sealed class MagazineEntry
        {
            public AmmoRack Rack;
            public VehicleComponentPath Path;
            public float Distance;
        }

        private static readonly Dictionary<IntPtr, List<MagazineEntry>> magazines = new();

        internal static void ResetMagazines(VehicleAmmoRackFinder finder)
        {
            if (finder != null) magazines[finder.Pointer] = new List<MagazineEntry>();
        }

        internal static void NoteMagazine(VehicleAmmoRackFinder finder, AmmoRack rack, VehicleComponentPath path)
        {
            if (finder == null || rack == null) return;
            if (!magazines.TryGetValue(finder.Pointer, out var list)) magazines[finder.Pointer] = list = new List<MagazineEntry>();
            float d = 0f;
            try { if (path != null) { path.Update(); d = path.Distance; } } catch { }
            list.Add(new MagazineEntry { Rack = rack, Path = path, Distance = d });
            list.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            Plugin.Verb($"Autocannon magazine found {d:0.###} m from the breech ({list.Count} magazine(s) for this gun).");
        }

        /// <summary>The magazine feeding the gun of this rack finder: the nearest one.</summary>
        /// <summary>The ammo box a gun with several is drawing from, by its rack finder.</summary>
        private static readonly Dictionary<IntPtr, MagazineEntry> activeBox = new();

        internal static MagazineEntry MagazineOf(VehicleAmmoRackFinder finder)
        {
            if (finder == null || !magazines.TryGetValue(finder.Pointer, out var list)) return null;
            activeBox.TryGetValue(finder.Pointer, out var active);
            MagazineEntry first = null;
            foreach (var m in list)
            {
                try
                {
                    if (m.Rack == null || m.Rack.behaviour == null || !AmmoBelts.Feeds(m.Rack)) continue; // an ammo box feeds only through a belt that fits
                    if (active != null && ReferenceEquals(m, active)) return m;
                    first ??= m;
                }
                catch { }
            }
            return first;
        }

        /// <summary>
        /// Ammo boxes (user, 2026-12-29): a gun fed by two boxes swaps between them freely, with no reload, while the
        /// box it turns to has rounds. Picks the box for the wanted type: one that holds only that type, else one whose
        /// pattern has it, else the box in use while it has rounds, else any box with rounds.
        /// </summary>
        private static MagazineEntry PickBox(VehicleAmmoRackFinder finder, string want, MagazineEntry current)
        {
            try
            {
                if (finder == null || current?.Rack == null || !magazines.TryGetValue(finder.Pointer, out var list) || list.Count < 2) return current;
                if (Magazines.StyleOf(current.Rack.shellSlotBlueprintSlot?.Blueprint) != MagazineStyle.Belt) return current;
                int kind = want == null ? -1 : Array.IndexOf(AmmoKinds.Labels, want);
                MagazineEntry best = null; int bestScore = 0;
                foreach (var m in list)
                {
                    AmmoRackBehaviour b = null;
                    try { b = m.Rack != null ? m.Rack.behaviour : null; } catch { }
                    if (b == null || b.AmountStored <= 0 || !AmmoBelts.Feeds(m.Rack)) continue;
                    bool mine = ReferenceEquals(m, current);
                    int score = mine ? 2 : 1;
                    if (want != null)
                    {
                        if (RackMix.IsMixed(b)) { if (kind >= 0 && RackMix.CountOf(b, kind) > 0) score += 10; }
                        else if (AmmoSelect.LabelOf(b) == want) score += 20;
                    }
                    if (score > bestScore) { bestScore = score; best = m; }
                }
                if (best == null) return current;
                if (!ReferenceEquals(best, current)) Plugin.Verb($"Autocannon: belt feed turned to ammo box '{best.Rack.name}'{(want != null ? $" for {want}" : "")}.");
                activeBox[finder.Pointer] = best;
                return best;
            }
            catch { return current; }
        }

        /// <summary>True when this load task belongs to an autocannon (its rack finder was refreshed as one).</summary>
        internal static bool Handles(LoadTask task)
        {
            try
            {
                var lookup = task?.rackLookup;
                return lookup != null && magazines.ContainsKey(lookup.Pointer);
            }
            catch { return false; }
        }

        private static VehicleAmmoRackFinder FinderOf(LoadTask task)
        {
            try { return task.rackLookup?.TryCast<VehicleAmmoRackFinder>(); } catch { return null; }
        }

        // ------------------------------------------------------------------ the load task

        private sealed class Reload
        {
            public AmmoRackBehaviour Magazine, Spare;
            public string Label;
        }

        private static readonly Dictionary<IntPtr, Reload> reloads = new();
        private static readonly Dictionary<IntPtr, string> lastNote = new();

        private static void Note(LoadTask task, string text)
        {
            if (lastNote.TryGetValue(task.Pointer, out var last) && last == text) return;
            lastNote[task.Pointer] = text;
            Plugin.Verb("Autocannon: " + text);
        }

        /// <summary>UpdateRequest for an autocannon. Returns false: vanilla never runs for these tasks.</summary>
        internal static bool UpdateRequest(LoadTask task)
        {
            var finder = FinderOf(task);
            var mag = MagazineOf(finder);
            AmmoRackBehaviour m = null;
            try { m = mag?.Rack?.behaviour; } catch { }
            var state = task.state;
            var request = task.currentRequest;

            if (state == LoadState.Loading)
            {
                // A crew trip of ours is under way (or a vanilla one from an older state): let it finish.
                if (reloads.ContainsKey(task.Pointer)) return false;
                ReturnHeld(task, m);
                task.SetState(LoadState.Unloaded);
            }
            else if (state == LoadState.Loaded && request == LoadRequest.Unused)
            {
                // Ammunition switch: the chambered round goes back into the magazine.
                ReturnHeld(task, m);
                task.SetState(LoadState.Unloaded);
            }
            else if (state == LoadState.Loaded && request == LoadRequest.Consumed)
            {
                task.rack = null;
                task.SetState(LoadState.Unloaded);
            }
            else if (state == LoadState.Loaded)
            {
                return false;
            }

            if (m == null)
            {
                Note(task, "no magazine (or it is destroyed): the gun cannot fire.");
                return false;
            }

            string want = null;
            try { want = AmmoSelect.Want(task); } catch { }
            // Two ammo boxes: turn to the one that holds what is wanted, at once.
            var picked = PickBox(finder, want, mag);
            if (picked != null && !ReferenceEquals(picked, mag)) { mag = picked; try { m = mag.Rack.behaviour; } catch { } }
            string have = AmmoSelect.LabelOf(m);
            bool typeOk = want == null || have == want || RackMix.IsMixed(m);
            // The AI weighs the magazine change before giving up a part-used magazine.
            if (!typeOk && m.AmountStored > 0 && !AmmoSelect.IsPlayer(task) && !AiSwapDue(task, finder, mag, m, want)) typeOk = true;

            if (m.AmountStored > 0 && typeOk)
            {
                if (m.TakeShell())
                {
                    task.rack = new IAmmoSource(m.Pointer);
                    task.currentRequest = LoadRequest.None;
                    task.SetState(LoadState.Loaded);
                    return false;
                }
            }

            // Magazine empty, or another type wanted: fetch a spare.
            var spare = FindSpare(task, finder, m, want ?? have, out float distance);
            if (spare == null)
            {
                if (m.AmountStored > 0 && m.TakeShell())
                {
                    // Nothing of the wanted type left: keep firing what is in the magazine.
                    Note(task, $"no spare of {want ?? "any type"}; firing the {have} left in the magazine.");
                    task.rack = new IAmmoSource(m.Pointer);
                    task.currentRequest = LoadRequest.None;
                    task.SetState(LoadState.Loaded);
                }
                else Note(task, "magazine empty and no rounds left in the racks.");
                return false;
            }

            StartReload(task, mag, m, spare, distance);
            return false;
        }

        /// <summary>Puts a round the task holds back where it came from (the magazine).</summary>
        private static void ReturnHeld(LoadTask task, AmmoRackBehaviour magazine)
        {
            try
            {
                var rack = task.rack;
                if (rack != null && magazine != null && rack.Pointer == magazine.Pointer) magazine.LoadAmmo(1);
            }
            catch { }
            task.rack = null;
        }

        private static AmmoRackBehaviour FindSpare(LoadTask task, VehicleAmmoRackFinder finder, AmmoRackBehaviour magazine, string label, out float distance)
        {
            distance = 0f;
            AmmoRackBehaviour best = null;
            float bestD = float.MaxValue;
            var sources = finder?.sources;
            var paths = finder?.paths;
            if (sources == null) return null;
            int size = 0;
            try { size = magazine.ShellSizeID.Value; } catch { }
            for (int i = 0; i < sources.Length; i++)
            {
                AmmoRackBehaviour b = null;
                try { b = sources[i]?.TryCast<AmmoRack>()?.behaviour; } catch { }
                if (b == null || b.Pointer == magazine.Pointer) continue;
                try { if (b.AmountStored < 1 || b.ShellSizeID.Value != size) continue; } catch { continue; }
                if (label != null && AmmoSelect.LabelOf(b) != label) continue;
                float d = 0f;
                try { var p = paths != null && i < paths.Length ? paths[i] : null; if (p != null) { p.Update(); d = p.Distance; } } catch { }
                if (d < bestD) { bestD = d; best = b; }
            }
            distance = best != null ? bestD : 0f;
            return best;
        }

        /// <summary>One loader trip with a full magazine, timed by the vanilla loader rules for its mass and size.</summary>
        private static void Trip(MagazineEntry mag, AmmoRackBehaviour m, AmmoRackBehaviour spare, float distance,
            out ShellLoadInfo info, out float pickup, out float travel, out float seat)
        {
            var layout = Magazines.LayoutOf(mag.Rack);
            float perRound = 0f;
            try
            {
                var slot = mag.Rack.shellSlotBlueprintSlot?.Blueprint;
                if (slot != null) perRound = RackMassPatch.PerPiece(RackKind.Vanilla, slot, AmmoKinds.OfTypeId(spare.StoredTypeID.Value));
            }
            catch { }
            int capacity = Math.Max(1, (int)m.Capacity);
            float mass = capacity * perRound + (layout?.BodyMassKg ?? 0f);
            float size = layout != null ? Math.Max(layout.Size.x, Math.Max(layout.Size.y, layout.Size.z)) : 0.3f;
            info = new ShellLoadInfo(Math.Max(0.1f, mass), 0f, size);
            var tech = LoaderRules.GetLoadTechnique(ref info);
            pickup = LoaderRules.CalculatePickupTime(ref info, tech) + Math.Max(0f, ChangeSeconds?.Value ?? 10f) + Math.Max(0f, ChangePerKg?.Value ?? 0.1f) * mass;
            seat = LoaderRules.CalculateBreechRamTime(ref info, tech);
            travel = 2f * distance * LoaderRules.GetTravelDistanceModifier(ref info, tech);
        }

        /// <summary>Seconds a magazine change would take this gun's loader now, from the task's last crew speeds.</summary>
        private static float SwapSeconds(LoadTask task, MagazineEntry mag, AmmoRackBehaviour m, AmmoRackBehaviour spare, float distance)
        {
            Trip(mag, m, spare, distance, out _, out float pickup, out float travel, out float seat);
            float walk = task.travelSpeed > 0.01f ? task.travelSpeed : 1f;
            float hands = task.manipulationSpeed > 0.01f ? task.manipulationSpeed : 1f;
            return Math.Max(0f, task.prepareTime) + (pickup + seat) / hands + travel / walk;
        }

        /// <summary>
        /// Whether an AI gun should give up a part-used magazine for another type now. The change silences
        /// the gun for its whole duration, so the AI must have wanted the other type for at least that long
        /// (times the config factor) before it pays.
        /// </summary>
        private static bool AiSwapDue(LoadTask task, VehicleAmmoRackFinder finder, MagazineEntry mag, AmmoRackBehaviour m, string want)
        {
            float factor = Math.Max(0f, SwapPatience?.Value ?? 1f);
            if (factor <= 0f) return true;
            var spare = FindSpare(task, finder, m, want, out float distance);
            if (spare == null) return false;
            float cost = SwapSeconds(task, mag, m, spare, distance);
            float held = AmmoSelect.WantedFor(task);
            if (held >= cost * factor) return true;
            Note(task, $"AI wants {want} but keeps its {AmmoSelect.LabelOf(m)} magazine ({m.AmountStored} left): the change takes {cost:0.#} s and {want} has been wanted for {held:0.#} s.");
            return false;
        }

        /// <summary>
        /// For other mods' AI: seconds to change to this type (0 when it is mounted or the gun is not an
        /// autocannon, -1 when no spare of it is left).
        /// </summary>
        internal static float SwitchSeconds(LoadTask task, string label)
        {
            if (task == null || label == null || !Handles(task)) return 0f;
            var finder = FinderOf(task);
            var mag = MagazineOf(finder);
            AmmoRackBehaviour m = null;
            try { m = mag?.Rack?.behaviour; } catch { }
            if (m == null) return -1f;
            if (AmmoSelect.LabelOf(m) == label && m.AmountStored > 0) return 0f;
            var spare = FindSpare(task, finder, m, label, out float distance);
            return spare == null ? -1f : SwapSeconds(task, mag, m, spare, distance);
        }

        /// <summary>Rounds ready in the mounted magazine and chamber, or -1 when the gun is not an autocannon.</summary>
        internal static int MagazineRounds(LoadTask task)
        {
            if (task == null || !Handles(task)) return -1;
            int rounds = 0;
            try { rounds = MagazineOf(FinderOf(task))?.Rack?.behaviour?.AmountStored ?? 0; } catch { }
            try { if (task.state == LoadState.Loaded) rounds++; } catch { }
            return rounds;
        }

        private static void StartReload(LoadTask task, MagazineEntry mag, AmmoRackBehaviour m, AmmoRackBehaviour spare, float distance)
        {
            string label = AmmoSelect.LabelOf(spare);
            // A part-used magazine of another type: its rounds go back to a rack of their type.
            if (m.AmountStored > 0 && AmmoSelect.LabelOf(m) != label) StowLeftovers(FinderOf(task), m);

            Trip(mag, m, spare, distance, out var info, out float pickup, out float travel, out float seat);

            task.rack = new IAmmoSource(spare.Pointer);
            task.currentLoadInfo = info;
            task.totalDistance = travel;
            task.pickupTime = pickup;
            task.dropoffTime = seat;
            task.currentRequest = LoadRequest.None;
            reloads[task.Pointer] = new Reload { Magazine = m, Spare = spare, Label = label };
            task.SetState(LoadState.Loading);
            Plugin.Logger.LogInfo($"Autocannon reload: {label} magazine, rack {distance:0.##} m away: pickup {pickup:0.##}, travel {travel:0.##}, seat {seat:0.##}.");
        }

        private static void StowLeftovers(VehicleAmmoRackFinder finder, AmmoRackBehaviour m)
        {
            string label = AmmoSelect.LabelOf(m);
            int left = m.AmountStored;
            var sources = finder?.sources;
            if (sources != null)
                for (int i = 0; i < sources.Length && left > 0; i++)
                {
                    AmmoRackBehaviour b = null;
                    try { b = sources[i]?.TryCast<AmmoRack>()?.behaviour; } catch { }
                    if (b == null || b.Pointer == m.Pointer || AmmoSelect.LabelOf(b) != label) continue;
                    try
                    {
                        int room = b.Capacity - b.AmountStored;
                        if (room <= 0) continue;
                        int n = Math.Min(room, left);
                        b.LoadAmmo((ushort)n);
                        left -= n;
                    }
                    catch { }
                }
            if (left > 0) Plugin.Verb($"Autocannon reload: {left} {label} round(s) from the old magazine had no room in the racks and were left behind.");
            // Empty the magazine (TakeShell keeps the game's storage events firing).
            for (int guard = 0; m.AmountStored > 0 && guard < 10000; guard++) if (!m.TakeShell()) break;
        }

        /// <summary>LoadTask.SetState(Loaded) prefix: our reload trip ended, so refill the magazine and chamber a round.</summary>
        internal static void OnLoaded(LoadTask task)
        {
            if (!reloads.TryGetValue(task.Pointer, out var r)) return;
            reloads.Remove(task.Pointer);
            var m = r.Magazine;
            try
            {
                if (m == null) return;
                var finder = FinderOf(task);
                m.StoredTypeID = r.Spare.StoredTypeID;
                MagazineDamage.Reset(m); // a fresh magazine
                int room = m.Capacity - m.AmountStored, taken = 0;
                // The spare first, then any other rack of the same type, until the magazine is full.
                foreach (var b in SpareOrder(finder, r))
                    while (taken < room && b.AmountStored > 0 && b.TakeShell()) taken++;
                if (taken > 0) m.LoadAmmo((ushort)taken);
                if (m.AmountStored > 0 && m.TakeShell())
                {
                    task.rack = new IAmmoSource(m.Pointer);
                    Plugin.Verb($"Autocannon reload done: {taken} {r.Label} round(s) in the magazine.");
                }
                else
                {
                    task.rack = null;
                    Plugin.Verb("Autocannon reload done, but the racks were empty.");
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon magazine refill failed: {e.Message}"); }
        }

        private static IEnumerable<AmmoRackBehaviour> SpareOrder(VehicleAmmoRackFinder finder, Reload r)
        {
            if (r.Spare != null) yield return r.Spare;
            var sources = finder?.sources;
            if (sources == null) yield break;
            for (int i = 0; i < sources.Length; i++)
            {
                AmmoRackBehaviour b = null;
                try { b = sources[i]?.TryCast<AmmoRack>()?.behaviour; } catch { }
                if (b == null || b.Pointer == r.Spare?.Pointer || b.Pointer == r.Magazine?.Pointer) continue;
                if (AmmoSelect.LabelOf(b) != r.Label) continue;
                yield return b;
            }
        }

        /// <summary>Cancel: our trip had taken nothing yet, so nothing goes back.</summary>
        internal static void OnCancel(LoadTask task)
        {
            if (!reloads.Remove(task.Pointer)) return;
            task.rack = null;
        }

        // ------------------------------------------------------------------ rate of fire

        private sealed class Gun
        {
            public bool Auto;
            public string Name;
            public bool TooFar;
            public float CalibreMm;
            public float Interval;
            public float Next;
            // Barrel heat (1 = soft limit).
            public float Heat, HeatAt, PerShot, Tau, Hard;
            public bool Overheated, PastSoft;
            public int Shots;
            // AI bursts.
            public int BurstMax, Burst;
            public float LastAiShot, HoldUntil;
        }

        private static readonly Dictionary<IntPtr, Gun> guns = new();
        private static readonly Dictionary<IntPtr, Gun> gunByTask = new();
        private static readonly System.Random spreadRng = new();

        /// <summary>
        /// Heat spread: past the soft limit the shot leaves off-axis. CannonBehaviour.FireInternal takes its
        /// direction from the last barrel transform's forward, so that transform is tilted for the call and
        /// put back after it.
        /// </summary>
        internal static bool SpreadBegin(CannonBehaviour b, out Transform barrel, out Quaternion rotation)
        {
            barrel = null; rotation = default;
            if (!guns.TryGetValue(b.Pointer, out var g) || !g.Auto || g.PerShot <= 0f) return false;
            Settle(g, Time.time);
            if (g.Heat <= 1f) return false;
            float atHard = Math.Max(0f, AutocannonRules.HeatSpread?.Value ?? 0.4f);
            if (atHard <= 0f) return false;
            // barrels is an array of RecoiledBarrel { Transform transform; float restZ; } (16 bytes each): read the
            // last one's transform straight from the array, as FireInternal does.
            var barrels = b.barrels;
            if (barrels == null) return false;
            IntPtr array = barrels.Pointer;
            long count = System.Runtime.InteropServices.Marshal.ReadInt64(array, 0x18);
            if (count <= 0 || count > 64) return false;
            IntPtr last = System.Runtime.InteropServices.Marshal.ReadIntPtr(array, 0x20 + (int)(count - 1) * 16);
            if (last == IntPtr.Zero) return false;
            barrel = new Transform(last);
            rotation = barrel.localRotation;
            // Overheated (the hard limit was reached): the widest spread, all the way back down to the soft limit.
            float cone = g.Overheated ? atHard : atHard * Math.Clamp((g.Heat - 1f) / Math.Max(0.05f, g.Hard - 1f), 0f, 1f);
            float angle = cone * MathF.Sqrt((float)spreadRng.NextDouble());
            float roll = (float)spreadRng.NextDouble() * 360f;
            barrel.localRotation = rotation * Quaternion.AngleAxis(roll, Vector3.forward) * Quaternion.AngleAxis(angle, Vector3.right);
            return true;
        }

        /// <summary>Battle HUD line for the player's autocannon: rounds in the magazine and barrel heat. Null for other guns.</summary>
        internal static string HudText(LoadTask task)
        {
            try
            {
                if (task == null || !Handles(task)) return null;
                var m = MagazineOf(FinderOf(task))?.Rack?.behaviour;
                int rounds = m != null ? m.AmountStored : 0, capacity = m != null ? m.Capacity : 0;
                try { if (task.State == LoadState.Loaded) rounds++; } catch { } // the chambered round
                string text = $"Magazine {rounds}/{capacity}";
                if (AutocannonRules.HeatEnabled == null || AutocannonRules.HeatEnabled.Value)
                {
                    float heat = 0f;
                    bool cooling = false;
                    if (gunByTask.TryGetValue(task.Pointer, out var g))
                    {
                        Settle(g, Time.time);
                        heat = g.Heat;
                        cooling = g.Overheated;
                    }
                    text += $"     Heat {heat * 100f:0}%{(cooling ? " (overheated)" : "")}";
                }
                return text;
            }
            catch { return null; }
        }

        /// <summary>True while an AI gunner's Step is running: shots and CanFire checks inside it are the AI's.</summary>
        internal static bool AiStepping;

        private static Gun GunOf(WeaponBehaviour b)
        {
            if (guns.TryGetValue(b.Pointer, out var g)) return g;
            g = new Gun();
            try
            {
                var cannon = LauncherRuntime.CannonOf(b);
                if (cannon != null && Autocannons.Is(cannon))
                {
                    var bp = cannon.Blueprint;
                    var s = LauncherData.AutocannonFind(bp) ?? new AutocannonSettings();
                    ShellSlotBlueprint slot = null;
                    try { slot = cannon.ShellBlueprint; } catch { }
                    int rpm = AutocannonRules.EffectiveRpm(bp, slot, s);
                    g.Auto = true;
                    g.Name = LauncherData.SafeName(bp);
                    try { g.CalibreMm = bp.Caliber; } catch { }
                    g.Interval = 60f / Math.Max(1, rpm);
                    bool heat = AutocannonRules.HeatEnabled == null || AutocannonRules.HeatEnabled.Value;
                    g.PerShot = heat ? AutocannonRules.HeatPerShot(bp, slot, s) : 0f;
                    g.Tau = AutocannonRules.CoolSeconds(bp, s);
                    g.Hard = Math.Max(1.05f, AutocannonRules.HeatHardLimit?.Value ?? 1.5f);
                    g.BurstMax = AutocannonRules.BurstRounds(rpm);
                    try
                    {
                        var task = b.loadTask;
                        if (task != null)
                        {
                            gunByTask[task.Pointer] = g;
                            var loadTask = task.TryCast<LoadTask>();
                            var magazine = loadTask != null ? MagazineOf(FinderOf(loadTask))?.Rack : null;
                            float gap = GapMetres(cannon, magazine);
                            g.TooFar = Magazines.StyleOf(slot) != MagazineStyle.Belt && EnforceGap != null && EnforceGap.Value && !float.IsNaN(gap) && gap > GapLimitMetres;
                            Plugin.Logger.LogInfo($"Autocannon '{g.Name}': magazine gap {(float.IsNaN(gap) ? "unknown" : $"{gap * 100f:0.#} cm")} (limit {GapLimitMetres * 100f:0.#} cm" +
                                                  $"{(g.TooFar ? ", too far: the gun cannot fire" : "")}).");
                        }
                    }
                    catch { }
                    Plugin.Logger.LogInfo($"Autocannon '{g.Name}' in battle: {rpm} rpm ({g.Interval:0.###} s between shots); heat {g.PerShot:0.####} per shot, " +
                                          $"cooling time {g.Tau:0.#} s, hard limit {g.Hard:0.##}, holds {AutocannonRules.SustainedRpm(bp, slot, s)} rpm; AI bursts of {g.BurstMax}.");
                }
            }
            catch { }
            guns[b.Pointer] = g;
            return g;
        }

        /// <summary>Rate of fire of an autocannon in battle; 0 for any other gun.</summary>
        /// <summary>An autocannon's calibre (mm); 0 for any other gun.</summary>
        internal static float CalibreOf(WeaponBehaviour b)
        {
            var g = GunOf(b);
            return g.Auto ? g.CalibreMm : 0f;
        }

        internal static float RpmOf(WeaponBehaviour b)
        {
            var g = GunOf(b);
            return g.Auto ? 60f / Math.Max(1e-3f, g.Interval) : 0f;
        }

        /// <summary>Cools the barrel to now, and ends the overheated state once it is back at the soft limit.</summary>
        private static void Settle(Gun g, float now)
        {
            Cool(g, now);
            if (!g.Overheated || g.Heat > 1f) return;
            g.Overheated = false;
            Plugin.Logger.LogInfo($"Autocannon '{g.Name}': barrel cooled to {g.Heat:0.##}, spread back to normal.");
        }

        private static void Cool(Gun g, float now)
        {
            if (g.Heat > 0f && now > g.HeatAt) g.Heat *= MathF.Exp(-(now - g.HeatAt) / Math.Max(0.1f, g.Tau));
            g.HeatAt = now;
        }

        /// <summary>
        /// CanFire gate: an autocannon waits out its cycle time between shots and (AI gunners only) pauses between
        /// bursts. Heat never stops it: from the hard limit it shoots at its widest spread until it has cooled.
        /// </summary>
        internal static bool Ready(WeaponBehaviour b)
        {
            var g = GunOf(b);
            if (!g.Auto) return true;
            if (g.TooFar) return false;
            float now = Time.time;
            if (now < g.Next) return false;
            Settle(g, now); // an overheated gun still fires, at its widest spread
            if (AiStepping && now < g.HoldUntil) return false;
            return true;
        }

        internal static void Fired(CannonBehaviour b)
        {
            var g = GunOf(b);
            if (!g.Auto) return;
            float now = Time.time;
            // Keep a steady cadence across frames while the trigger is held; start afresh after a pause.
            g.Next = now - g.Next < g.Interval ? g.Next + g.Interval : now + g.Interval;

            // Heat.
            if (g.PerShot > 0f)
            {
                Settle(g, now);
                g.Heat = Math.Min(g.Hard, g.Heat + g.PerShot); // no hotter than the hard limit
                g.Shots++;
                if (g.Heat < 0.9f) g.PastSoft = false;
                if (g.Heat >= 1f && !g.PastSoft)
                {
                    g.PastSoft = true;
                    Plugin.Logger.LogInfo($"Autocannon '{g.Name}': barrel past the soft heat limit ({g.Heat:0.##}) after {g.Shots} shots.");
                }
                else if (g.Shots % 10 == 0) Plugin.Verb($"Autocannon '{g.Name}': barrel heat {g.Heat:0.##} after {g.Shots} shots.");
                if (g.Heat >= g.Hard && !g.Overheated)
                {
                    g.Overheated = true;
                    Plugin.Logger.LogInfo($"Autocannon '{g.Name}': barrel at the hard heat limit ({g.Heat:0.##}): widest spread for about " +
                                          $"{g.Tau * MathF.Log(g.Heat):0.#} s.");
                }
            }

            // AI bursts.
            if (AiStepping)
            {
                float pause = Math.Max(0f, AutocannonRules.BurstPause?.Value ?? 1f);
                if (now - g.LastAiShot > Math.Max(0.75f * pause, 3f * g.Interval)) g.Burst = 0;
                g.LastAiShot = now;
                if (++g.Burst >= g.BurstMax)
                {
                    g.Burst = 0;
                    // Past the soft limit the pause lasts until the barrel is back to 0.8.
                    float cool = g.Heat > 1f ? g.Tau * MathF.Log(g.Heat / 0.8f) : 0f;
                    g.HoldUntil = now + Math.Max(pause, cool);
                    Plugin.Verb($"Autocannon '{g.Name}': AI burst of {g.BurstMax} done, pausing {Math.Max(pause, cool):0.##} s (heat {g.Heat:0.##}).");
                }
            }
        }
    }

    /// <summary>Marks the AI gunner's own shots, so only they are held to bursts.</summary>
    [HarmonyPatch(typeof(Sprocket.ArtificialIntelligence.GunnerAI), nameof(Sprocket.ArtificialIntelligence.GunnerAI.Step))]
    internal static class AutocannonAiStepPatch
    {
        private static void Prefix() { AutocannonFeed.AiStepping = true; }
        private static void Postfix() { AutocannonFeed.AiStepping = false; }
    }
    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.UpdateRequest))]
    internal static class AutocannonUpdateRequestPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(LoadTask __instance)
        {
            try
            {
                if (!AutocannonFeed.Handles(__instance)) return true;
                return AutocannonFeed.UpdateRequest(__instance);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Autocannon feed failed: {e}");
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.SetState))]
    internal static class AutocannonSetStatePatch
    {
        private static void Prefix(LoadTask __instance, LoadState newState)
        {
            if (newState != LoadState.Loaded) return;
            try { AutocannonFeed.OnLoaded(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Autocannon load completion failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Cancel))]
    internal static class AutocannonCancelPatch
    {
        private static void Prefix(LoadTask __instance)
        {
            try { AutocannonFeed.OnCancel(__instance); } catch { }
        }
    }

    [HarmonyPatch(typeof(WeaponBehaviour), nameof(WeaponBehaviour.CanFire), MethodType.Getter)]
    internal static class AutocannonRateGatePatch
    {
        private static void Postfix(WeaponBehaviour __instance, ref bool __result)
        {
            if (!__result) return;
            try { if (!AutocannonFeed.Ready(__instance)) __result = false; } catch { }
        }
    }

    [HarmonyPatch(typeof(CannonBehaviour), nameof(CannonBehaviour.FireInternal))]
    internal static class AutocannonFirePatch
    {
        private static void Prefix(CannonBehaviour __instance, out (Transform barrel, Quaternion rotation) __state)
        {
            __state = default;
            try { float rpm = AutocannonFeed.RpmOf(__instance); if (rpm > 0f) AutocannonFx.Begin(__instance, rpm, AutocannonFeed.CalibreOf(__instance)); } catch { }
            try { if (AutocannonFeed.SpreadBegin(__instance, out var barrel, out var rotation)) __state = (barrel, rotation); } catch { }
        }

        private static void Postfix(CannonBehaviour __instance, (Transform barrel, Quaternion rotation) __state)
        {
            AutocannonFx.End();
            try { if (__state.barrel != null) __state.barrel.localRotation = __state.rotation; } catch { }
            try { AutocannonFeed.Fired(__instance); } catch { }
            try { BreechModels.Fired(__instance); } catch { }
        }
    }
}
