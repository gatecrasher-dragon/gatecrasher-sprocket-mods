using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;

namespace AmmoOverhaul
{
    /*
     * How vanilla loading works (read from GameAssembly.dll):
     *
     *  LoadTask.UpdateRequest()
     *    - Loading            -> rack.LoadAmmo(1) (round goes back), rack = null, state = Unloaded
     *    - Loaded + Consumed  -> state = Unloaded            (round was fired)
     *    - Loaded + Unused    -> rack.LoadAmmo(1), rack = null, state = Unloaded
     *    - if the current rack still matches the request it is reused, otherwise
     *      rackLookup.TryGet() picks the nearest matching rack (VehicleComponentPath distance to the
     *      breech) and the task computes:
     *          totalDistance = 2 * distance * LoaderRules.GetTravelDistanceModifier(...)
     *          pickupTime    = LoaderRules.CalculatePickupTime(...)
     *          dropoffTime   = LoaderRules.CalculateBreechRamTime(...)
     *    - rack.TakeShell(); request cleared; state = Loading (Loaded if never loaded before)
     *  LoadTask.Update() then runs prepare -> pickup -> travel -> dropoff using those values.
     *
     * This mod:
     *  - hides Projectile/Charge racks from the vanilla rack finder, so they are never treated as
     *    complete rounds;
     *  - in UpdateRequest picks the nearest Projectile Rack whose type matches the request and the
     *    nearest Charge Rack for the same shell size. Only when both exist may the cannon load;
     *  - fills the task with the two halves added together, each computed with the vanilla
     *    LoaderRules functions from its own distance to the breech;
     *  - takes one charge alongside the projectile and puts it back whenever vanilla puts the
     *    projectile back.
     */

    internal sealed class CustomRackEntry
    {
        public RackKind Kind;
        public AmmoRack Rack;
        public VehicleComponentPath Path;
    }

    internal sealed class FinderData
    {
        public readonly List<CustomRackEntry> Racks = new();
    }

    internal sealed class Pairing
    {
        public IntPtr Projectile;
        public AmmoRackBehaviour Charge;
        public bool ChargeHeld;
    }

    internal static class Loading
    {
        public static readonly Dictionary<IntPtr, FinderData> Finders = new();
        public static readonly Dictionary<IntPtr, Pairing> Pairings = new();

        public static bool TrySelectPair(FinderData data, AmmoRequest request,
            out AmmoRackBehaviour projectile, out float projectileDistance,
            out AmmoRackBehaviour charge, out float chargeDistance, out string rejected, string want = null)
        {
            projectile = null;
            charge = null;
            projectileDistance = float.MaxValue;
            chargeDistance = float.MaxValue;
            var reasons = new System.Text.StringBuilder();

            foreach (var entry in data.Racks)
            {
                AmmoRackBehaviour behaviour;
                try { behaviour = entry.Rack?.behaviour; }
                catch { reasons.Append($"[{entry.Kind}: destroyed] "); continue; }
                if (behaviour == null) { reasons.Append($"[{entry.Kind}: no behaviour] "); continue; }
                if (behaviour.AmountStored < 1) { reasons.Append($"[{entry.Kind}: empty] "); continue; }

                if (entry.Kind == RackKind.Projectile)
                {
                    RackMix.Prefer(behaviour, want);
                    if (!request.IsMatch(new IAmmoSource(behaviour.Pointer)))
                    {
                        reasons.Append($"[Projectile: no match, rack size {Describe(behaviour.ShellSizeID.Value)} type {behaviour.StoredTypeID.GetHashCode()}, " +
                                       $"cannon wants size {Describe(request.SizeID.Value)} type {request.TypeID.GetHashCode()}] ");
                        continue;
                    }
                    string label = AmmoSelect.LabelOf(behaviour);
                    if (want != null && label != want)
                    {
                        reasons.Append($"[Projectile: {label}, {want} selected] ");
                        continue;
                    }
                }
                else if (behaviour.ShellSizeID.Value != request.SizeID.Value)
                {
                    reasons.Append($"[Charge: size {Describe(behaviour.ShellSizeID.Value)} != cannon {Describe(request.SizeID.Value)}] ");
                    continue;
                }

                float distance = PathDistance(entry.Path);
                if (entry.Kind == RackKind.Projectile)
                {
                    if (distance < projectileDistance) { projectileDistance = distance; projectile = behaviour; }
                }
                else if (distance < chargeDistance)
                {
                    chargeDistance = distance;
                    charge = behaviour;
                }
            }

            if (projectile == null) reasons.Append("No usable projectile rack. ");
            if (charge == null) reasons.Append("No usable charge rack. ");
            rejected = reasons.ToString();
            return projectile != null && charge != null;
        }

        private static string Describe(int sizeValue) => $"{sizeValue >> 16}mm x {sizeValue & 0xFFFF}mm";

        // UpdateRequest runs every frame while a cannon waits for ammo; only log when the reason changes.
        private static readonly Dictionary<IntPtr, string> LastRejection = new();

        public static void LogRejection(IntPtr task, string reason)
        {
            if (LastRejection.TryGetValue(task, out var last) && last == reason) return;
            LastRejection[task] = reason;
            Plugin.Verb("Cannot load: " + reason);
        }

        public static void ClearRejection(IntPtr task) => LastRejection.Remove(task);

        private static float PathDistance(VehicleComponentPath path)
        {
            if (path == null) return 0f;
            path.Update();
            return path.Distance;
        }

        /// <summary>
        /// The loader's work to bring one item from this rack to the breech, in the units LoadTask
        /// progresses: manipulation (pickup + ram, advanced at the loader's manipulation speed) and
        /// travel (advanced at the loader's travel speed). Same rules as a real load from that rack.
        /// </summary>
        public static void RackWork(AmmoRackBehaviour rack, RackKind kind, float distance, out float manipulation, out float travel)
        {
            ShellInfos(rack, out var full, out var proj, out var chg);
            var info = kind == RackKind.Projectile ? proj : kind == RackKind.Charge ? chg : full;
            var fullTech = LoaderRules.GetLoadTechnique(ref full);
            var tech = kind == RackKind.Vanilla ? fullTech : PieceTechnique(fullTech, ref info);
            float fullSpeed = LoaderRules.GetTravelSpeedMultiplier(fullTech, ref full);
            float speed = PieceTravelSpeed(tech, ref info);
            travel = 2f * distance * LoaderRules.GetTravelDistanceModifier(ref info, tech) * fullSpeed / Math.Max(1e-4f, speed);
            manipulation = LoaderRules.CalculatePickupTime(ref info, tech) + LoaderRules.CalculateBreechRamTime(ref info, tech);
        }

        /// <summary>Load info for the complete round, the projectile alone and the charge alone.</summary>
        public static void ShellInfos(AmmoRackBehaviour rack, out ShellLoadInfo full, out ShellLoadInfo proj, out ShellLoadInfo chg)
        {
            var size = rack.ShellSizeID;
            int calibre = size.Value >> 16;
            int shellLengthMm = size.Value & 0xFFFF;
            int propellantLengthMm = Math.Max(0, shellLengthMm - 3 * calibre);
            float projectileMass, propellantMass;
            try
            {
                projectileMass = size.ProjectileMass;
                propellantMass = size.PropellantMass;
            }
            catch
            {
                projectileMass = MathF.Pow(calibre, 3f) * 1.59e-5f;
                propellantMass = MathF.Pow(calibre * 0.0005f, 2f) * MathF.PI * propellantLengthMm * 0.001f * 1150f;
            }
            try
            {
                projectileMass *= AmmoKinds.MassMultiplierOfType(rack.StoredTypeID.Value);
                propellantMass *= NeckedCase.MassFactorOfType(rack.StoredTypeID.Value);
            }
            catch { }
            int projectileLengthMm = shellLengthMm - propellantLengthMm;
            try { projectileLengthMm = (int)Math.Round(projectileLengthMm * ShellLength.MassOfType(rack.StoredTypeID.Value)); } catch { } // projectile length
            full = new ShellLoadInfo(projectileMass, propellantMass, (projectileLengthMm + propellantLengthMm) * 0.001f);
            proj = new ShellLoadInfo(projectileMass, 0f, projectileLengthMm * 0.001f);
            chg = new ShellLoadInfo(0f, propellantMass, propellantLengthMm * 0.001f);
        }

        /// <summary>
        /// How one half of a two-piece round is handled. Vanilla picks the technique from the whole
        /// round, and a round with any piece of 30 kg or more is crane-loaded (pickup and ram each
        /// 4 s per metre of shell). Judged on its own, the lighter half of such a round would be
        /// carried and rammed by hand (about 1 s + 1 s/m), so a crane gun loaded much faster with
        /// two-piece racks than vanilla. A crane gun's halves therefore both go by crane.
        /// The same applies below crane: a two-hand round (or a vanilla two-piece round) can split
        /// into halves light and short enough for one hand, whose ram is twice as fast (0.5 s/m
        /// instead of 1 s/m). A half is never handled with a lighter technique than its gun.
        /// </summary>
        public static CannonLoadTechnique PieceTechnique(CannonLoadTechnique fullTech, ref ShellLoadInfo piece)
        {
            if (fullTech == CannonLoadTechnique.Crane) return CannonLoadTechnique.Crane;
            var tech = LoaderRules.GetLoadTechnique(ref piece);
            if (tech == CannonLoadTechnique.OneHand && fullTech != CannonLoadTechnique.OneHand)
                return CannonLoadTechnique.TwoHand;
            return tech;
        }

        /// <summary>
        /// Vanilla crane speed is CraneMinMass / mass, which is above 1 for a piece lighter than
        /// CraneMinMass; a crane never moves a piece faster than a loader walks, so it is capped at 1.
        /// </summary>
        public static float PieceTravelSpeed(CannonLoadTechnique tech, ref ShellLoadInfo piece)
        {
            float speed = LoaderRules.GetTravelSpeedMultiplier(tech, ref piece);
            return tech == CannonLoadTechnique.Crane ? Math.Min(1f, speed) : speed;
        }

        /// <summary>Ammo type (AmmoKinds: 0 AP, 1 APHE, 2 HE) of the round each loader last loaded, by LoadTask pointer.</summary>
        internal static readonly Dictionary<IntPtr, int> LoadedType = new();

        public static void ApplyTimings(LoadTask task, AmmoRackBehaviour projectile, float projectileDistance, float chargeDistance)
        {
            try { LoadedType[task.Pointer] = AmmoKinds.OfTypeId(projectile.StoredTypeID.Value); } catch { }
            var size = projectile.ShellSizeID;
            int calibre = size.Value >> 16;
            int shellLengthMm = size.Value & 0xFFFF;
            int propellantLengthMm = Math.Max(0, shellLengthMm - 3 * calibre);

            float projectileMass, propellantMass;
            try
            {
                projectileMass = size.ProjectileMass;
                propellantMass = size.PropellantMass;
            }
            catch
            {
                // Same formulas the game inlines in LoadTask.UpdateRequest.
                projectileMass = MathF.Pow(calibre, 3f) * 1.59e-5f;
                propellantMass = MathF.Pow(calibre * 0.0005f, 2f) * MathF.PI * propellantLengthMm * 0.001f * 1150f;
            }

            try
            {
                projectileMass *= AmmoKinds.MassMultiplierOfType(projectile.StoredTypeID.Value);
                propellantMass *= NeckedCase.MassFactorOfType(projectile.StoredTypeID.Value);
            }
            catch { }

            int projectileLengthMm = 3 * calibre;
            try { projectileLengthMm = (int)Math.Round(calibre * ShellLength.CalOfType(projectile.StoredTypeID.Value)); } catch { } // projectile length
            var t = ComputeTwoPiece(calibre, shellLengthMm, projectileMass, propellantMass, projectileDistance, chargeDistance, projectileLengthMm);
            task.currentLoadInfo = t.Full;
            task.totalDistance = t.ProjTravel + t.ChgTravel;
            task.pickupTime = t.ProjPickup + t.ChgPickup;
            task.dropoffTime = t.ProjRam + t.ChgRam;

            Plugin.Verb($"Load {calibre}mm: projectile {t.ProjTech} @ {projectileDistance:0.00}m " +
                        $"(pickup {t.ProjPickup:0.00}, travel {t.ProjTravel:0.00}, ram {t.ProjRam:0.00}) + " +
                        $"charge {t.ChgTech} @ {chargeDistance:0.00}m " +
                        $"(pickup {t.ChgPickup:0.00}, travel {t.ChgTravel:0.00}, ram {t.ChgRam:0.00}); " +
                        $"{t.ManipulationSeconds + t.TravelSeconds:0.00} s at full crew efficiency");
        }

        /// <summary>Timings of one two-piece load, in the units LoadTask uses.</summary>
        internal struct TwoPieceTimings
        {
            public ShellLoadInfo Full;
            public CannonLoadTechnique ProjTech, ChgTech;
            public float FullSpeed;
            public float ProjPickup, ChgPickup, ProjRam, ChgRam;
            /// <summary>Travel in LoadTask distance units (progressed at 0.75 x efficiency x FullSpeed).</summary>
            public float ProjTravel, ChgTravel;

            /// <summary>Pickup + ram seconds at crew efficiency 1.</summary>
            public float ManipulationSeconds => ProjPickup + ChgPickup + ProjRam + ChgRam;
            /// <summary>Travel seconds at crew efficiency 1 (LoadContributeTask: speed 0.75 x multiplier).</summary>
            public float TravelSeconds => (ProjTravel + ChgTravel) / Math.Max(1e-4f, 0.75f * FullSpeed);
        }

        /// <summary>
        /// One two-piece load: the projectile from its rack and the charge from its rack, each half
        /// with the vanilla LoaderRules (technique per <see cref="PieceTechnique"/>).
        /// Shared by the in-battle loader and the designer's load-path label, so both agree.
        /// </summary>
        internal static TwoPieceTimings ComputeTwoPiece(int calibre, int shellLengthMm, float projectileMass, float propellantMass,
            float projectileDistance, float chargeDistance, int projectileLengthMm = -1)
        {
            // shellLengthMm is the vanilla round (3-calibre projectile + case); projectileLengthMm the real projectile.
            int propellantLengthMm = Math.Max(0, shellLengthMm - 3 * calibre);
            if (projectileLengthMm <= 0) projectileLengthMm = shellLengthMm - propellantLengthMm;
            var t = new TwoPieceTimings();
            t.Full = new ShellLoadInfo(projectileMass, propellantMass, (projectileLengthMm + propellantLengthMm) * 0.001f);
            var full = t.Full;
            var proj = new ShellLoadInfo(projectileMass, 0f, projectileLengthMm * 0.001f);
            var chg = new ShellLoadInfo(0f, propellantMass, propellantLengthMm * 0.001f);

            var fullTech = LoaderRules.GetLoadTechnique(ref full);
            t.ProjTech = PieceTechnique(fullTech, ref proj);
            t.ChgTech = PieceTechnique(fullTech, ref chg);

            // The crew's travel speed is applied for the task's (full round) load info, so each
            // half's travel is rescaled to the speed vanilla would use for that half on its own.
            t.FullSpeed = LoaderRules.GetTravelSpeedMultiplier(fullTech, ref full);
            float projSpeed = PieceTravelSpeed(t.ProjTech, ref proj);
            float chgSpeed = PieceTravelSpeed(t.ChgTech, ref chg);

            t.ProjTravel = 2f * projectileDistance * LoaderRules.GetTravelDistanceModifier(ref proj, t.ProjTech) * t.FullSpeed / Math.Max(1e-4f, projSpeed);
            t.ChgTravel = 2f * chargeDistance * LoaderRules.GetTravelDistanceModifier(ref chg, t.ChgTech) * t.FullSpeed / Math.Max(1e-4f, chgSpeed);

            t.ProjPickup = LoaderRules.CalculatePickupTime(ref proj, t.ProjTech);
            t.ChgPickup = LoaderRules.CalculatePickupTime(ref chg, t.ChgTech);
            t.ProjRam = LoaderRules.CalculateBreechRamTime(ref proj, t.ProjTech);
            t.ChgRam = LoaderRules.CalculateBreechRamTime(ref chg, t.ChgTech);
            return t;
        }

        public static bool IsCustom(FinderData data, IntPtr ammoSource)
        {
            foreach (var entry in data.Racks)
            {
                try
                {
                    var b = entry.Rack?.behaviour;
                    if (b != null && b.Pointer == ammoSource) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>Puts the held charge back when vanilla puts the projectile back.</summary>
        public static void ReturnCharge(LoadTask task, string reason)
        {
            if (!Pairings.TryGetValue(task.Pointer, out var pairing) || !pairing.ChargeHeld) return;
            var rack = task.rack;
            if (rack == null || rack.Pointer != pairing.Projectile) return;
            pairing.ChargeHeld = false;
            try
            {
                pairing.Charge?.LoadAmmo(1);
                Plugin.Verb($"Charge returned to rack ({reason}).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Could not return charge: {e.Message}");
            }
        }
    }

    /// <summary>Splits the cannon's rack list: vanilla racks stay with the vanilla finder.</summary>
    [HarmonyPatch(typeof(VehicleAmmoRackFinder), nameof(VehicleAmmoRackFinder.Refresh))]
    internal static class RackFinderRefreshPatch
    {
        private static void Postfix(VehicleAmmoRackFinder __instance)
        {
            try
            {
                var sources = __instance.sources;
                var paths = __instance.paths;
                if (sources == null || paths == null) return;

                bool keepVanilla = Plugin.VanillaRacksEnabled.Value;
                bool autocannon = false;
                try { autocannon = Autocannons.Is(__instance.component); } catch { }
                var data = new FinderData();
                if (autocannon) AutocannonFeed.ResetMagazines(__instance);
                // A gun set to Two-piece loads projectile and charge racks only: whole-round racks linked to it are invalid.
                bool twoPiece = false;
                try { twoPiece = !autocannon && RodData.TwoPiece(__instance.component?.TryCast<Sprocket.Vehicles.Cannons.Cannon>()?.ShellBlueprint); } catch { }
                int invalid = 0;
                int removed = 0;
                var vanillaSources = new List<IAmmoSourceComponent>();
                var vanillaPaths = new List<VehicleComponentPath>();

                for (int i = 0; i < sources.Length; i++)
                {
                    var source = sources[i];
                    var path = i < paths.Length ? paths[i] : null;
                    var rack = source?.TryCast<AmmoRack>();
                    var kind = rack != null ? RackKinds.Of(rack) : RackKind.Vanilla;

                    if (kind == RackKind.Magazine)
                    {
                        // Never a crew loading source: an autocannon is fed from its magazine directly.
                        if (autocannon) AutocannonFeed.NoteMagazine(__instance, rack, path);
                        removed++;
                    }
                    else if (kind == RackKind.Vanilla)
                    {
                        if (twoPiece) { invalid++; removed++; }
                        else if (keepVanilla || autocannon) // an autocannon's spare magazines are carried in ordinary racks
                        {
                            vanillaSources.Add(source);
                            vanillaPaths.Add(path);
                        }
                    }
                    else if (autocannon) { } // autocannons never take two-piece ammunition
                    else if (!twoPiece) { invalid++; removed++; } // projectile and charge racks feed only a gun set to Two-piece
                    else data.Racks.Add(new CustomRackEntry { Kind = kind, Rack = rack, Path = path });
                }

                if (data.Racks.Count == 0 && keepVanilla && removed == 0)
                {
                    Loading.Finders.Remove(__instance.Pointer);
                    return;
                }

                __instance.sources = new Il2CppReferenceArray<IAmmoSourceComponent>(vanillaSources.ToArray());
                __instance.paths = new Il2CppReferenceArray<VehicleComponentPath>(vanillaPaths.ToArray());
                Loading.Finders[__instance.Pointer] = data;

                int p = 0, c = 0;
                foreach (var e in data.Racks) { if (e.Kind == RackKind.Projectile) p++; else c++; }
                Plugin.Verb($"Rack finder: {p} projectile rack(s), {c} charge rack(s), {vanillaSources.Count} vanilla rack(s) in use." + (invalid > 0 ? $" {invalid} rack(s) ignored: {(twoPiece ? "whole rounds, the gun is two-piece" : "two-piece racks, the gun is not")}." : ""));
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Rack finder refresh failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.UpdateRequest))]
    internal static class LoadTaskUpdateRequestPatch
    {
        internal sealed class State
        {
            public bool Started;
            public AmmoSelect.VanillaFilter Filter;
        }

        private static void Prefix(LoadTask __instance, out State __state)
        {
            __state = new State();
            if (AutocannonFeed.Handles(__instance)) return; // fed from its magazine (AutocannonFeed)
            if (AutoloaderFeeds.Took(__instance)) return; // fed by an autoloader
            string want = null;
            try { want = AmmoSelect.Want(__instance); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Ammo selection failed: {e.Message}"); }
            try { __state.Filter = AmmoSelect.FilterVanilla(__instance, want); }
            catch (Exception e) { Plugin.Logger.LogWarning($"Ammo selection rack filter failed: {e.Message}"); }
            try
            {
                // Launchers load one-piece rounds only: never from Projectile + Charge rack pairs.
                if (LauncherRuntime.IsLauncherTask(__instance)) return;
                var lookup = __instance.rackLookup;
                if (lookup == null || !Loading.Finders.TryGetValue(lookup.Pointer, out var data)) return;

                // Mirror the vanilla state transitions first so a held charge can go back with its
                // projectile; vanilla then sees the Unloaded state and skips its own copy.
                var state = __instance.state;
                var request = __instance.currentRequest;
                if (state == LoadState.Loading ||
                    (state == LoadState.Loaded && request == LoadRequest.Unused))
                {
                    var rack = __instance.rack;
                    if (rack != null)
                    {
                        Loading.ReturnCharge(__instance, state == LoadState.Loading ? "load interrupted" : "round unloaded");
                        rack.LoadAmmo(1);
                        __instance.rack = null;
                    }
                    __instance.SetState(LoadState.Unloaded);
                }
                else if (state == LoadState.Loaded && request == LoadRequest.Consumed)
                {
                    if (Loading.Pairings.TryGetValue(__instance.Pointer, out var fired)) fired.ChargeHeld = false;
                    __instance.SetState(LoadState.Unloaded);
                }

                if (data.Racks.Count == 0) return;

                var ammoRequest = __instance.Request;
                ammoRequest.Amount = 1;
                if (Loading.TrySelectPair(data, ammoRequest, out var projectile, out float dP, out var charge, out float dC, out string rejected, want))
                {
                    Loading.ClearRejection(__instance.Pointer);
                    Loading.ApplyTimings(__instance, projectile, dP, dC);
                    __instance.rack = new IAmmoSource(projectile.Pointer);
                    Loading.Pairings[__instance.Pointer] = new Pairing { Projectile = projectile.Pointer, Charge = charge };
                    __state.Started = true;
                }
                else
                {
                    Loading.LogRejection(__instance.Pointer, rejected);
                    // No complete pair: never let vanilla reuse a projectile rack on its own.
                    var current = __instance.rack;
                    if (current != null && Loading.IsCustom(data, current.Pointer)) __instance.rack = null;
                    Loading.Pairings.Remove(__instance.Pointer);
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"UpdateRequest prefix failed: {e}");
            }
        }

        private static void Postfix(LoadTask __instance, State __state)
        {
            if (__state == null) return;
            AmmoSelect.Restore(__state.Filter);
            if (!__state.Started) return;
            try
            {
                if (__instance.currentRequest != LoadRequest.None) return; // load did not start
                if (!Loading.Pairings.TryGetValue(__instance.Pointer, out var pairing)) return;
                var rack = __instance.rack;
                if (rack == null || rack.Pointer != pairing.Projectile) return;

                if (pairing.Charge.TakeShell())
                {
                    pairing.ChargeHeld = true;
                    Plugin.Verb($"Took projectile ({new IAmmoSource(pairing.Projectile).AmountStored} left) " +
                                $"and charge ({pairing.Charge.AmountStored} left).");
                }
                else
                {
                    Plugin.Logger.LogWarning("Charge rack was empty when the load started.");
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"UpdateRequest postfix failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Cancel))]
    internal static class LoadTaskCancelPatch
    {
        private static void Prefix(LoadTask __instance)
        {
            try
            {
                if (__instance.state == LoadState.Loading) Loading.ReturnCharge(__instance, "load cancelled");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Cancel prefix failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(LoadTask), nameof(LoadTask.Unload))]
    internal static class LoadTaskUnloadPatch
    {
        private static void Prefix(LoadTask __instance)
        {
            try
            {
                if (__instance.state == LoadState.Loaded) Loading.ReturnCharge(__instance, "round unloaded");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Unload prefix failed: {e}");
            }
        }
    }
}
