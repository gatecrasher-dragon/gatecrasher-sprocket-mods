using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Blueprints;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;

namespace AmmoOverhaul
{
    /// <summary>
    /// Mixed loadouts in ammo racks and magazines (not charge racks, launcher crates or spare-magazine racks). The rack's
    /// own Ammo type stays its main type; the mix adds counts of other types, and whatever the mix does not claim is the
    /// main type. Saved on the rack blueprint. In battle each mixed rack keeps its per-type counts, and the rack's game type
    /// (StoredTypeID) is switched to the type about to be taken: the loader's wanted type in a rack, an even spread in a
    /// magazine. The fired round's type is the one taken.
    /// </summary>
    internal static class RackMix
    {
        internal const string SaveKey = "ammoOverhaulMix";
        /// <summary>Counts of the types other than the main one, per rack blueprint.</summary>
        internal static readonly Dictionary<IntPtr, int[]> Saved = new();

        internal static int[] MixOf(AmmoRackBlueprint bp)
        {
            if (bp == null || !Saved.TryGetValue(bp.Pointer, out var c)) return null;
            foreach (var n in c) if (n > 0) return c;
            return null;
        }

        internal static void SetMix(AmmoRackBlueprint bp, int[] c)
        {
            if (bp == null) return;
            bool any = false; if (c != null) foreach (var n in c) if (n > 0) any = true;
            if (any) Saved[bp.Pointer] = c; else Saved.Remove(bp.Pointer);
            try { bp.MarkModified(); } catch { }
        }

        /// <summary>Whether this kind of rack can hold a mix.</summary>
        internal static bool Allowed(RackKind kind, AmmoRack rack, ShellSlotBlueprint slot)
        {
            if (kind == RackKind.Charge) return false;
            try { if (rack != null && MagazineSpares.Of(rack) != null) return false; } catch { }
            try { if (slot != null && Launchers.Slots.Contains(slot.Pointer)) return false; } catch { }
            return true;
        }

        /// <summary>Rounds per type in a rack of this capacity: the mix, capped, and the main type filling the rest.</summary>
        /// <summary>An ammo box (magazine style Belt): its loadout is a repeating belt pattern, not counts (user, 2026-12-29).</summary>
        internal static bool IsBelt(RackKind kind, ShellSlotBlueprint slot) => kind == RackKind.Magazine && Magazines.StyleOf(slot) == MagazineStyle.Belt;

        /// <summary>
        /// An ammo box's belt pattern, in firing order: the main type as many times as set (at least once), then each
        /// other type; 1 AP and 2 HE give AP, HE, HE, repeated down the belt. Null when the box holds one type.
        /// </summary>
        internal static int[] Seq(AmmoRackBlueprint bp, ShellSlotBlueprint slot)
        {
            var mix = MixOf(bp);
            if (mix == null) return null;
            int main = AmmoCapacity.AmmoTypeOf(bp, slot);
            var seq = new List<int>();
            for (int r = 0; r < Math.Max(1, main < mix.Length ? mix[main] : 1); r++) seq.Add(main);
            bool other = false;
            for (int k = 0; k < mix.Length && k < AmmoKinds.Count; k++)
                if (k != main) for (int r = 0; r < mix[k]; r++) { seq.Add(k); other = true; }
            return other ? seq.ToArray() : null;
        }

        internal static int[] Counts(AmmoRackBlueprint bp, ShellSlotBlueprint slot, int capacity, bool belt = false)
        {
            if (belt)
            {
                var bc = new int[AmmoKinds.Count];
                var seq = Seq(bp, slot);
                if (seq == null) bc[AmmoCapacity.AmmoTypeOf(bp, slot)] = capacity;
                else for (int j = 0; j < capacity; j++) bc[seq[j % seq.Length]]++;
                return bc;
            }
            var c = new int[AmmoKinds.Count];
            int main = AmmoCapacity.AmmoTypeOf(bp, slot), used = 0;
            var mix = MixOf(bp);
            if (mix != null)
                for (int k = 0; k < c.Length && k < mix.Length; k++)
                {
                    if (k == main) continue;
                    c[k] = Math.Min(mix[k], Math.Max(0, capacity - used));
                    used += c[k];
                }
            c[main] += Math.Max(0, capacity - used);
            return c;
        }

        /// <summary>The type the rack is built for: the longest projectile it holds (the main type when unmixed).</summary>
        internal static int SizingType(AmmoRackBlueprint bp, ShellSlotBlueprint slot, RackKind kind)
        {
            int main = AmmoCapacity.AmmoTypeOf(bp, slot);
            var mix = MixOf(bp);
            if (mix == null || kind == RackKind.Charge || slot == null) return main;
            int best = main; float len = RackArt.ProjectileLengthM(main, slot, kind);
            for (int k = 0; k < mix.Length && k < AmmoKinds.Count; k++)
            {
                if (mix[k] <= 0) continue;
                float l = RackArt.ProjectileLengthM(k, slot, kind);
                if (l > len + 1e-5f) { len = l; best = k; }
            }
            return best;
        }

        /// <summary>Mean mass of one piece over the rack's counts.</summary>
        internal static float MeanPiece(RackKind kind, ShellSlotBlueprint slot, AmmoRackBlueprint bp, int capacity, int main)
        {
            var mix = MixOf(bp);
            if (mix == null || capacity <= 0) return RackMassPatch.PerPiece(kind, slot, main);
            var c = Counts(bp, slot, capacity);
            float sum = 0f; int n = 0;
            for (int k = 0; k < c.Length; k++) if (c[k] > 0) { sum += c[k] * RackMassPatch.PerPiece(kind, slot, k); n += c[k]; }
            return n > 0 ? sum / n : RackMassPatch.PerPiece(kind, slot, main);
        }

        // ------------------------------------------------------------------ art

        /// <summary>What the rack art depends on beyond its main type ("" unmixed).</summary>
        internal static string ArtSignature(AmmoRack rack)
        {
            try
            {
                var mix = MixOf(rack?.Blueprint);
                return mix == null ? "" : "|" + AutoloaderLoadout.Serialize(mix);
            }
            catch { return ""; }
        }

        /// <summary>
        /// Each stowed round's type, by its place in the rack (null unmixed). Racks fill whole vertical columns with one
        /// type where the counts allow (the main type first); magazines spread the types evenly through the feed.
        /// </summary>
        internal static int[] Layout(AmmoRack rack, ShellSlotBlueprint slot, Il2CppSystem.Collections.Generic.List<AmmoRackModel.ShellModel> models)
        {
            try
            {
                if (rack == null || models == null || models.Count == 0) return null;
                var bp = rack.Blueprint;
                var kind = RackKinds.Of(rack);
                if (MixOf(bp) == null || !Allowed(kind, rack, slot)) return null;
                int n = models.Count;
                bool belt = IsBelt(kind, slot);
                if (belt)
                {
                    var pattern = Seq(bp, slot);
                    if (pattern == null) return null;
                    var bt = new int[n];
                    for (int i = 0; i < n; i++) bt[i] = pattern[(n - 1 - i) % pattern.Length]; // the highest index fires first
                    return bt;
                }
                var counts = Counts(bp, slot, n);
                int main = AmmoCapacity.AmmoTypeOf(bp, slot);
                var types = new int[n];
                if (kind == RackKind.Magazine)
                {
                    var placed = new int[counts.Length];
                    for (int i = 0; i < n; i++)
                    {
                        int best = main; float lag = float.MinValue;
                        for (int k = 0; k < counts.Length; k++)
                        {
                            if (counts[k] <= placed[k]) continue;
                            float l = counts[k] * (i + 1f) / n - placed[k];
                            if (l > lag + 1e-6f) { lag = l; best = k; }
                        }
                        types[i] = best; placed[best]++;
                    }
                    return types;
                }
                // Racks: rounds sharing a place across (rack-local x, z) are one column, filled bottom up.
                var order = new List<int>();
                var keys = new Dictionary<int, UnityEngine.Vector3>();
                var t = rack.transform;
                for (int i = 0; i < n; i++)
                {
                    var s = models[i];
                    keys[i] = s == null ? UnityEngine.Vector3.zero : t.InverseTransformPoint(s.transform.position);
                    order.Add(i);
                }
                const float Q = 0.005f;
                order.Sort((a, b) =>
                {
                    var pa = keys[a]; var pb = keys[b];
                    int c = UnityEngine.Mathf.RoundToInt(pa.x / Q).CompareTo(UnityEngine.Mathf.RoundToInt(pb.x / Q));
                    if (c == 0) c = UnityEngine.Mathf.RoundToInt(pa.z / Q).CompareTo(UnityEngine.Mathf.RoundToInt(pb.z / Q));
                    if (c == 0) c = pa.y.CompareTo(pb.y);
                    return c != 0 ? c : a.CompareTo(b);
                });
                var seq = new List<int>();
                for (int r = 0; r < counts[main]; r++) seq.Add(main);
                for (int k = 0; k < counts.Length; k++) if (k != main) for (int r = 0; r < counts[k]; r++) seq.Add(k);
                for (int j = 0; j < n; j++) types[order[j]] = j < seq.Count ? seq[j] : main;
                return types;
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"Mixed rack layout failed: {e.Message}"); return null; }
        }

        // ------------------------------------------------------------------ battle

        internal sealed class Live
        {
            public int[] Counts, Initial;
            /// <summary>An ammo box's repeating belt pattern, in firing order (null: not an ammo box).</summary>
            public int[] Seq;
            public ProjectileTypeID[] Ids;
            public bool[] Has;
            public bool Magazine;
            public int LastTaken = -1;
            public string Name;
        }

        private static readonly Dictionary<IntPtr, Live> live = new();   // AmmoRackBehaviour pointer
        private static readonly HashSet<IntPtr> plain = new();           // racks seen without a mix

        internal static Live Of(AmmoRackBehaviour b) => b != null && live.TryGetValue(b.Pointer, out var l) ? l : null;
        internal static bool IsMixed(AmmoRackBehaviour b) => Of(b) != null;

        /// <summary>Starts tracking a battle rack's mix (once; its stock as it stands, the main type giving way first).</summary>
        internal static void Track(AmmoRack rack)
        {
            AmmoRackBehaviour b = null;
            try { b = rack?.behaviour; } catch { }
            if (b == null || live.ContainsKey(b.Pointer) || plain.Contains(b.Pointer)) return;
            try
            {
                var bp = rack.Blueprint;
                var slot = rack.shellSlotBlueprintSlot?.Blueprint;
                var kind = RackKinds.Of(rack);
                if (MixOf(bp) == null || !Allowed(kind, rack, slot)) { plain.Add(b.Pointer); return; }
                bool belt = IsBelt(kind, slot);
                var beltSeq = belt ? Seq(bp, slot) : null;
                if (belt && beltSeq == null) { plain.Add(b.Pointer); return; }
                var counts = Counts(bp, slot, b.Capacity, belt);
                int main = AmmoCapacity.AmmoTypeOf(bp, slot);
                var l = new Live { Ids = new ProjectileTypeID[AmmoKinds.Count], Has = new bool[AmmoKinds.Count], Magazine = kind == RackKind.Magazine, Name = rack.name };
                var register = IProjectileTypeRegister.Instance;
                for (int k = 0; k < counts.Length; k++)
                {
                    if (counts[k] <= 0) continue;
                    var entry = AmmoKinds.Entry(slot, k);
                    if (entry != null && register != null && register.IsRegistered(entry.ProjectileTypeGuid)) { l.Ids[k] = register.GetID(entry.ProjectileTypeGuid); l.Has[k] = true; }
                    else if (k != main)
                    {
                        Plugin.Logger.LogWarning($"Mixed rack '{rack.name}': {AmmoKinds.Label(k)} is not a projectile type of this battle; its {counts[k]} rounds count as {AmmoKinds.Label(main)}.");
                        counts[main] += counts[k]; counts[k] = 0;
                    }
                }
                if (!l.Has[main]) { l.Ids[main] = b.StoredTypeID; l.Has[main] = true; }
                // Match the stock as it stands (the opening round may already be gone): the main type gives way first.
                int over = 0; foreach (var n in counts) over += n;
                over -= b.AmountStored;
                for (int pass = 0; over > 0 && pass < 2; pass++)
                    for (int k = 0; k < counts.Length && over > 0; k++)
                    {
                        if (pass == 0 && k != main) continue;
                        int d = Math.Min(over, counts[k]); counts[k] -= d; over -= d;
                    }
                l.Counts = counts;
                l.Initial = (int[])counts.Clone();
                l.Seq = beltSeq;
                live[b.Pointer] = l;
                Plugin.Verb($"Mixed rack '{rack.name}': {Describe(counts)}{(l.Magazine ? " (magazine: even spread)" : "")}.");
            }
            catch (Exception e) { plain.Add(b.Pointer); Plugin.Logger.LogWarning($"Mixed rack setup failed: {e.Message}"); }
        }

        internal static string Describe(int[] c)
        {
            var parts = new List<string>();
            for (int k = 0; k < c.Length; k++) if (c[k] > 0) parts.Add($"{c[k]} {AmmoKinds.Label(k)}");
            return string.Join(", ", parts);
        }

        private static int KindOf(Live l, ProjectileTypeID id)
        {
            for (int k = 0; k < l.Ids.Length; k++) if (l.Has[k] && l.Ids[k].Value == id.Value) return k;
            return -1;
        }

        /// <summary>Rounds of a type in a mixed rack (-1: not a mixed rack).</summary>
        internal static int CountOf(AmmoRackBehaviour b, int kind)
        {
            var l = Of(b);
            return l == null ? -1 : kind >= 0 && kind < l.Counts.Length ? l.Counts[kind] : 0;
        }

        /// <summary>Turns a mixed rack to this type when it holds some (a loader is about to take one); true if it did.</summary>
        internal static bool Prefer(AmmoRackBehaviour b, string label)
        {
            var l = Of(b);
            if (l == null || label == null) return false;
            int k = Array.IndexOf(AmmoKinds.Labels, label);
            if (k < 0 || l.Counts[k] <= 0 || !l.Has[k])
            {
                // None of it here: show a type it does hold, so a label test passes the rack by.
                for (int j = 0; j < l.Counts.Length; j++) if (j != k && l.Counts[j] > 0 && l.Has[j]) { b.StoredTypeID = l.Ids[j]; break; }
                return false;
            }
            b.StoredTypeID = l.Ids[k];
            return true;
        }

        /// <summary>The type the next take gives: a magazine's even spread (the type furthest ahead of its share), else the rack's set type while it lasts.</summary>
        private static int Next(Live l, AmmoRackBehaviour b)
        {
            int best = -1;
            if (l.Seq != null)
            {
                int start = 0, left = 0;
                foreach (var n in l.Initial) start += n;
                foreach (var n in l.Counts) left += n;
                int k = l.Seq[Math.Max(0, start - left) % l.Seq.Length];
                if (l.Counts[k] > 0) return k;
            }
            if (l.Magazine)
            {
                float most = -1f;
                for (int k = 0; k < l.Counts.Length; k++)
                {
                    if (l.Counts[k] <= 0) continue;
                    float share = l.Counts[k] / (float)Math.Max(1, l.Initial[k]);
                    if (share > most + 1e-6f) { most = share; best = k; }
                }
                return best;
            }
            int cur = KindOf(l, b.StoredTypeID);
            if (cur >= 0 && l.Counts[cur] > 0) return cur;
            int max = 0;
            for (int k = 0; k < l.Counts.Length; k++) if (l.Counts[k] > max) { max = l.Counts[k]; best = k; }
            return best;
        }

        [HarmonyPatch(typeof(AmmoRackBehaviour), nameof(AmmoRackBehaviour.TakeShell))]
        internal static class TakePatch
        {
            private static void Prefix(AmmoRackBehaviour __instance, out int __state)
            {
                __state = -1;
                try
                {
                    var l = Of(__instance);
                    if (l == null) return;
                    int k = Next(l, __instance);
                    if (k < 0) return;
                    __instance.StoredTypeID = l.Ids[k];
                    __state = k;
                }
                catch { }
            }

            private static void Postfix(AmmoRackBehaviour __instance, bool __result, int __state)
            {
                if (!__result || __state < 0) return;
                try
                {
                    var l = Of(__instance);
                    if (l == null) return;
                    l.Counts[__state] = Math.Max(0, l.Counts[__state] - 1);
                    l.LastTaken = __state;
                    int left = 0; foreach (var n in l.Counts) left += n;
                    // An emptied magazine is refilled from spares of one type: it is an ordinary magazine from then on.
                    if (l.Magazine && left == 0) { live.Remove(__instance.Pointer); plain.Add(__instance.Pointer); }
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(AmmoRackBehaviour), nameof(AmmoRackBehaviour.LoadAmmo))]
        internal static class LoadPatch
        {
            private static void Prefix(AmmoRackBehaviour __instance, out int __state)
            {
                __state = -1;
                try { if (Of(__instance) != null) __state = __instance.AmountStored; } catch { }
            }

            /// <summary>Rounds put back go to the type the rack is set to (a returned round: the type it was taken as).</summary>
            private static void Postfix(AmmoRackBehaviour __instance, int __state)
            {
                if (__state < 0) return;
                try
                {
                    var l = Of(__instance);
                    int added = __instance.AmountStored - __state;
                    if (l == null || added <= 0) return;
                    int k = KindOf(l, __instance.StoredTypeID);
                    if (k < 0) k = Math.Max(0, l.LastTaken);
                    l.Counts[k] += added;
                }
                catch { }
            }
        }

        /// <summary>A load from a mixed rack completes: the rack shows the type that was taken, so the gun loads that.</summary>
        [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.SetState))]
        internal static class LoadedPatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(LoadTask __instance, LoadState newState)
            {
                if (newState != LoadState.Loaded) return;
                try
                {
                    var b = __instance.rack?.TryCast<AmmoRackBehaviour>();
                    var l = Of(b);
                    if (l == null || l.LastTaken < 0) return;
                    b.StoredTypeID = l.Ids[l.LastTaken];
                }
                catch { }
            }

            private static void Postfix(LoadTask __instance, LoadState newState)
            {
                if (newState != LoadState.Loaded) return;
                try
                {
                    var b = __instance.rack?.TryCast<AmmoRackBehaviour>();
                    var l = Of(b);
                    if (l == null || l.LastTaken < 0) return;
                    var loaded = __instance.target?.LoadedProjectileTypeID;
                    if (loaded.HasValue)
                        Plugin.Verb($"Mixed rack '{l.Name}': {AmmoKinds.Label(l.LastTaken)} loaded (gun reports {AmmoKinds.Label(AmmoKinds.OfTypeId(loaded.Value.Value))}).");
                }
                catch { }
            }
        }
    }

    [HarmonyPatch(typeof(AmmoRackBlueprint), nameof(AmmoRackBlueprint.Save))]
    internal static class RackMixSavePatch
    {
        private static void Postfix(AmmoRackBlueprint __instance, IBlueprintSerializer info)
        {
            try
            {
                var c = RackMix.MixOf(__instance);
                if (c == null) return;
                string text = AutoloaderLoadout.Serialize(c);
                if (text.Length > 0) info.AddValue(RackMix.SaveKey, text);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Saving rack mix failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(AmmoRackBlueprint), nameof(AmmoRackBlueprint.Load))]
    internal static class RackMixLoadPatch
    {
        private static void Postfix(AmmoRackBlueprint __instance, IBlueprintDeserializer info)
        {
            try
            {
                string text = LauncherData.ReadOptionalString(info, RackMix.SaveKey);
                if (text != null) RackMix.Saved[__instance.Pointer] = AutoloaderLoadout.Parse(text);
                else RackMix.Saved.Remove(__instance.Pointer);
            }
            catch (Exception e) { Plugin.Logger?.LogWarning($"Loading rack mix failed: {e.Message}"); }
        }
    }
}
