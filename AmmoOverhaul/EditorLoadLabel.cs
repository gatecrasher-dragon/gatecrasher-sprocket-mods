using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// The designer's load-path label (shown when an ammo rack or a cannon is selected) is drawn
    /// by VehicleEditorLoadUtilities.DrawLoadPath from the rack's own ShellLoadInfo and the path
    /// distance: pickup + ram + 2 x distance / (0.75 x speed multiplier), at full crew efficiency.
    ///
    /// For Projectile/Charge racks that label was wrong: the rack's ShellLoadInfo is computed while
    /// AmmoRack.Build runs with the slot shortened to one piece (see RackSlotLengthPatch), so a
    /// charge rack was timed as a full-mass projectile with the charge's length, and a projectile
    /// rack as a projectile alone without the trip for the charge. Neither is what the loader does.
    ///
    /// For those racks the label now shows this piece's share of the real two-piece load, timed by
    /// Loading.ComputeTwoPiece exactly as in battle: the projectile rack's label plus the charge
    /// rack's label equals the reload (players add the two labels up). The nearest rack of the
    /// other kind only supplies the projectile type (its mass can change the loading technique).
    /// Vanilla formats the label itself, so the original call is skipped and vanilla is
    /// called again with a load info and distance that make its own formula produce those times:
    ///   load info (30 kg, 0, M / 8 m) -> crane, speed multiplier 1, pickup + ram = 8 x length = M
    ///   distance = T x 0.75 / 2       -> travel = 2 x distance / 0.75 = T
    /// (Writing the replacement load info through the patched call's by-ref argument did not reach
    /// the native code: the label kept the rack's own projectile-only pickup and ram.)
    /// The path's distance is restored right after.
    /// </summary>
    [HarmonyPatch(typeof(VehicleEditorLoadUtilities), nameof(VehicleEditorLoadUtilities.DrawLoadPath))]
    internal static class EditorLoadLabelPatch
    {
        private static readonly HashSet<string> logged = new();
        [ThreadStatic] private static bool drawing;

        private static bool Prefix(VehicleComponentPath path, Sprocket.GizmoRendering.IGizmoDrawer visualizer)
        {
            if (drawing) return true; // our own call below
            try
            {
                if (path == null || visualizer == null) return true;
                bool rackIsA = true;
                var rack = AsRack(path, true);
                if (rack == null) { rackIsA = false; rack = AsRack(path, false); }
                if (rack == null) return true;
                var kind = RackKinds.Of(rack);
                if (kind == RackKind.Vanilla)
                {
                    // A whole-round rack cannot feed a gun set to Two-piece: no load path (the loaders ignore it too).
                    try
                    {
                        var gun = (rackIsA ? path.b : path.a)?.TryCast<Sprocket.Vehicles.Cannons.Cannon>();
                        if (gun != null && !Autocannons.Is(gun) && RodData.TwoPiece(gun.ShellBlueprint)) return false;
                    }
                    catch { }
                    return true;
                }
                try
                {
                    // Projectile and charge racks feed only a gun set to Two-piece: no load path otherwise (the loaders ignore them too).
                    var gun = (rackIsA ? path.b : path.a)?.TryCast<Sprocket.Vehicles.Cannons.Cannon>();
                    if (gun != null && !Autocannons.Is(gun) && !RodData.TwoPiece(gun.ShellBlueprint)) return false;
                }
                catch { }

                var target = rackIsA ? path.b : path.a;
                var targetLocal = rackIsA ? path.bLocalPosition : path.aLocalPosition;
                var slot = rack.shellSlotBlueprintSlot?.Blueprint;
                if (target == null || slot == null) return true;

                float own = path.distance;
                var partner = NearestPartner(rack, kind, slot, target, targetLocal, rackIsA, out float partnerDistance);

                var projectileRack = kind == RackKind.Projectile ? rack : partner;
                int ammoKind = projectileRack != null ? AmmoCapacity.AmmoTypeOf(projectileRack, slot) : AmmoKinds.AP;
                float projectileMass = slot.ProjectileMass * AmmoKinds.MassMultiplier(ammoKind, slot);
                float propellantMass = slot.PropellantMass * NeckedCase.MassFactor(slot);
                int calibre = slot.Diameter;
                int shellLength = 3 * calibre + slot.PropellantLength;

                // Each rack shows only its own piece's share of the load: the projectile rack the
                // projectile's pickup, trip and ram, the charge rack the charge's. The two labels
                // then add up to the real reload, which is how players read them.
                bool isProjectile = kind == RackKind.Projectile;
                float dP = isProjectile ? own : partnerDistance;
                float dC = isProjectile ? partnerDistance : own;
                if (partner == null) { if (isProjectile) dC = 0f; else dP = 0f; }

                var t = Loading.ComputeTwoPiece(calibre, shellLength, projectileMass, propellantMass, dP, dC, (int)Math.Round(calibre * ShellLength.Cal(slot, ammoKind)));
                float manipulation = isProjectile ? t.ProjPickup + t.ProjRam : t.ChgPickup + t.ChgRam;
                float travel = (isProjectile ? t.ProjTravel : t.ChgTravel) / Math.Max(1e-4f, 0.75f * t.FullSpeed);

                string key = $"{rack.Pointer}:{target.Pointer}:{manipulation:0.00}:{travel:0.00}";
                if (Plugin.Verbose.Value && logged.Add(key))
                    Plugin.Verb($"Designer load label, {kind} rack {calibre}mm: " +
                                (isProjectile
                                    ? $"projectile {t.ProjTech} @ {dP:0.00} m (pickup {t.ProjPickup:0.00}, ram {t.ProjRam:0.00})"
                                    : $"charge {t.ChgTech} @ {dC:0.00} m (pickup {t.ChgPickup:0.00}, ram {t.ChgRam:0.00})") +
                                $" -> {manipulation + travel:0.00} s ({travel:0.00} s travel), this piece's share of the reload.");

                var fake = new ShellLoadInfo(30f, 0f, Math.Max(0f, manipulation) / 8f);
                drawing = true;
                try
                {
                    path.distance = Math.Max(0f, travel) * 0.75f / 2f;
                    VehicleEditorLoadUtilities.DrawLoadPath(path, ref fake, visualizer);
                }
                finally
                {
                    path.distance = own;
                    drawing = false;
                }
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Load label for two-piece rack failed: {e.Message}");
                return true;
            }
        }

        private static AmmoRack AsRack(VehicleComponentPath path, bool a)
        {
            var c = a ? path.a : path.b;
            return c?.TryCast<AmmoRack>();
        }

        // Partner paths are path-found, so they are cached briefly instead of every frame.
        private sealed class CachedPath
        {
            public VehicleComponentPath Path;
            public float Time;
        }

        private static readonly Dictionary<(IntPtr rack, IntPtr target), CachedPath> paths = new();
        private static AmmoRack[] racks = Array.Empty<AmmoRack>();
        private static int racksFrame = -1;

        private static AmmoRack NearestPartner(AmmoRack rack, RackKind kind, ShellSlotBlueprint slot,
            VehicleComponent target, Vector3 targetLocal, bool rackIsA, out float distance)
        {
            distance = float.MaxValue;
            AmmoRack best = null;
            var want = kind == RackKind.Projectile ? RackKind.Charge : RackKind.Projectile;

            if (racksFrame != UnityEngine.Time.frameCount)
            {
                racksFrame = UnityEngine.Time.frameCount;
                var found = UnityEngine.Object.FindObjectsOfType<AmmoRack>();
                racks = found != null ? (AmmoRack[])found : Array.Empty<AmmoRack>();
            }

            var root = target.transform.root;
            foreach (var other in racks)
            {
                if (other == null || other.Pointer == rack.Pointer) continue;
                if (RackKinds.Of(other) != want) continue;
                if (other.transform.root != root) continue;
                var otherSlot = other.shellSlotBlueprintSlot?.Blueprint;
                if (otherSlot == null || otherSlot.Diameter != slot.Diameter || otherSlot.PropellantLength != slot.PropellantLength) continue;

                float d = PathDistance(other, target, targetLocal, rackIsA);
                if (d < distance)
                {
                    distance = d;
                    best = other;
                }
            }
            return best;
        }

        private static float PathDistance(AmmoRack rack, VehicleComponent target, Vector3 targetLocal, bool rackIsA)
        {
            var key = (rack.Pointer, target.Pointer);
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (!paths.TryGetValue(key, out var cached) || now - cached.Time > 0.5f)
            {
                var p = rackIsA ? new VehicleComponentPath(rack, target) : new VehicleComponentPath(target, rack);
                if (rackIsA) { p.aLocalPosition = rack.LoadLocalPosition; p.bLocalPosition = targetLocal; }
                else { p.aLocalPosition = targetLocal; p.bLocalPosition = rack.LoadLocalPosition; }
                p.updateRequired = true;
                p.Update();
                cached = new CachedPath { Path = p, Time = now };
                paths[key] = cached;
            }
            return cached.Path.distance;
        }
    }
}
