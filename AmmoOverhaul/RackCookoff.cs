using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.Events.Flameouts;

namespace AmmoOverhaul
{
    /// <summary>
    /// Projectile racks holding AP shot carry only solid steel: no propellant and no filler, so a
    /// hit that would make a vanilla rack cook off does nothing beyond ordinary damage. The rack
    /// still takes damage and can be destroyed; vanilla then detaches its ammo store, so the
    /// loader can no longer draw shells from it.
    ///
    /// A vanilla rack cooks off by raising its FlameoutStarted event (from AmmoRack's health
    /// handler, or AmmoRackBehaviour.Detonate); the vehicle's FlameoutControlVehicleModule turns
    /// that into the explosion, fire jet and smoke. Its handler is skipped for AP projectile racks.
    /// </summary>
    internal static class RackCookoff
    {
        /// <summary>Ammo store (AmmoRackBehaviour) pointer -> kind of the rack that owns it.</summary>
        internal static readonly Dictionary<IntPtr, RackKind> KindByBehaviour = new();
        /// <summary>Ammo store (AmmoRackBehaviour) pointer -> the rack part that owns it (for where it explodes).</summary>
        internal static readonly Dictionary<IntPtr, AmmoRack> RackByBehaviour = new();

        internal static bool IsInert(AmmoRackBehaviour behaviour)
        {
            if (behaviour == null) return false;
            if (!KindByBehaviour.TryGetValue(behaviour.Pointer, out var kind) || kind != RackKind.Projectile) return false;
            try { return AmmoKinds.IsKinetic(AmmoKinds.OfTypeId(behaviour.StoredTypeID.Value)); }
            catch { return false; }
        }
    }

    [HarmonyPatch(typeof(AmmoRack), nameof(AmmoRack.EnableBehaviour))]
    internal static class RackCookoffRegisterPatch
    {
        private static void Postfix(AmmoRack __instance)
        {
            try
            {
                var behaviour = __instance.behaviour;
                if (behaviour == null) return;
                RackCookoff.KindByBehaviour[behaviour.Pointer] = RackKinds.Of(__instance);
                RackCookoff.RackByBehaviour[behaviour.Pointer] = __instance;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(FlameoutControlVehicleModule), nameof(FlameoutControlVehicleModule.OnFlameoutStart))]
    internal static class RackCookoffSuppressPatch
    {
        private static bool Prefix(Il2CppSystem.Object sender, FlameoutEventArgs e)
        {
            try
            {
                var behaviour = sender?.TryCast<AmmoRackBehaviour>();
                if (behaviour == null) return true;
                if (!RackCookoff.IsInert(behaviour)) { Explosion(behaviour); return true; }
                Plugin.Verb($"AP projectile rack hit hard enough to cook off: suppressed (solid shot, no explosive or propellant; " +
                            $"{behaviour.AmountStored} shells, vanilla flameout volume {e?.UnignitPropellantVolume:0.####}/{e?.IgnitPropellantVolume:0.####}).");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"Rack cook-off check failed, using vanilla behaviour: {ex.Message}");
                return true;
            }
        }

        /// <summary>The rack goes up: an ammo explosion sound at the rack.</summary>
        private static void Explosion(AmmoRackBehaviour behaviour)
        {
            try
            {
                if (!ShellSounds.Has(ShellSounds.Bank.ExplosionExtraLarge)) return;
                if (!RackCookoff.RackByBehaviour.TryGetValue(behaviour.Pointer, out var rack) || rack == null || rack.WasCollected) return;
                ShellSounds.AmmoExplosion(rack.transform.position);
            }
            catch (Exception ex) { Plugin.Verb($"Ammo explosion sound failed: {ex.Message}"); }
        }
    }
}
