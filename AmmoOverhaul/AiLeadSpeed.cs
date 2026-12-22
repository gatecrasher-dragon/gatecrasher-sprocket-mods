using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.ArtificialIntelligence;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.CrewSystems;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Tells AI gun layers the muzzle velocity of the round in the breech.
    ///
    /// The AI aims with Ballistics.CalculateInterceptPoint(target, velocity, pivot, LeadSpeed): flight
    /// time = distance / LeadSpeed, aim point = target + lead - gravity drop over that time. LeadSpeed
    /// comes from the gun layer's projectileSpeed (the cannon's vanilla muzzle velocity), so with
    /// per-type velocities the AI would mis-judge drop and lead. Before each fast tick (where the gun
    /// layers step) both values are set to the vanilla speed x the loaded round's velocity multiplier.
    /// The vanilla speed is remembered, and taken again if the game writes a new value.
    /// </summary>
    [HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.FastTick))]
    internal static class AiLeadSpeedPatch
    {
        private sealed class State
        {
            public Cannon Cannon;
            public float NextResolve;
            public float BaseLead = -1f, WrittenLead = -1f;
            public float BaseLayer = -1f, WrittenLayer = -1f;
            public int LoggedKind = -2;
        }

        private static readonly Dictionary<IntPtr, State> states = new Dictionary<IntPtr, State>();
        private static bool failedOnce;

        private static void Prefix(CommanderAI __instance)
        {
            try
            {
                var layers = __instance.gunLayers;
                if (layers == null) return;
                for (int i = 0; i < layers.Length; i++)
                {
                    var ai = layers[i];
                    if (ai != null) Update(ai);
                }
            }
            catch (Exception e)
            {
                if (!failedOnce) { failedOnce = true; Plugin.Logger.LogWarning($"AI lead speed update failed: {e.Message}"); }
            }
        }

        private static void Update(GunLayerAI ai)
        {
            if (!states.TryGetValue(ai.Pointer, out var s)) states[ai.Pointer] = s = new State();
            GunLayer layer = null;
            try { layer = ai.Layer?.TryCast<GunLayer>(); } catch { }

            if (s.Cannon == null || s.Cannon.WasCollected)
            {
                if (Time.time < s.NextResolve) return;
                s.NextResolve = Time.time + 2f;
                s.Cannon = Resolve(layer, ai.LeadSpeed);
                if (s.Cannon == null) return;
            }

            int kind = GunSight.BreechType(s.Cannon);
            if (kind < 0) kind = AmmoKinds.AP;
            Sprocket.Vehicles.AmmunitionStorage.ShellSlotBlueprint leadSlot = null;
            try { leadSlot = s.Cannon.ShellBlueprint; } catch { }
            float factor = AmmoKinds.VelocityMultiplier(kind, leadSlot);
            try { factor *= NeckedCase.VelocityFactorFor(leadSlot, s.Cannon.Blueprint, kind); } catch { }

            float lead = ai.LeadSpeed;
            if (Math.Abs(lead - s.WrittenLead) > 0.01f) s.BaseLead = lead; // the game set it: new vanilla value
            if (s.BaseLead > 0f)
            {
                s.WrittenLead = s.BaseLead * factor;
                if (Math.Abs(lead - s.WrittenLead) > 0.01f) ai.LeadSpeed = s.WrittenLead;
            }

            if (layer != null)
            {
                float speed = layer.projectileSpeed;
                if (Math.Abs(speed - s.WrittenLayer) > 0.01f) s.BaseLayer = speed;
                if (s.BaseLayer > 0f)
                {
                    s.WrittenLayer = s.BaseLayer * factor;
                    if (Math.Abs(speed - s.WrittenLayer) > 0.01f) layer.projectileSpeed = s.WrittenLayer;
                }
            }

            if (kind != s.LoggedKind)
            {
                s.LoggedKind = kind;
                Plugin.Verb($"AI gun layer: {AmmoKinds.Label(kind)} loaded, lead speed {s.BaseLead:0} -> {s.WrittenLead:0} m/s (x{factor:0.###}).");
            }
        }

        /// <summary>
        /// The cannon a gun layer aims: the one whose traverse or elevation mechanism is the layer's
        /// aimable. With no match the layer is left at its vanilla lead speed.
        /// </summary>
        private static Cannon Resolve(GunLayer layer, float leadSpeed)
        {
            if (layer == null) return null;
            var aimable = layer.aimable;
            if (aimable == null) return null;
            IntPtr target = aimable.Pointer;
            if (target == IntPtr.Zero) return null;

            // The aimable is not necessarily a Unity component, so never treat it as one: match it
            // against every cannon's aiming mechanisms instead (pointer comparison only).
            var cannons = UnityEngine.Object.FindObjectsOfType<Cannon>();
            if (cannons == null) return null;
            foreach (var c in cannons)
            {
                if (c == null) continue;
                try
                {
                    var h = c.HorizontalAimingMechanism;
                    var v = c.VerticalAimingMechanism;
                    if ((h != null && h.Pointer == target) || (v != null && v.Pointer == target)) return c;
                }
                catch { }
            }
            if (!unmatchedLogged)
            {
                unmatchedLogged = true;
                Plugin.Verb($"AI gun layer: no cannon uses this gun layer's aiming mechanism (lead speed {leadSpeed:0} m/s); left at vanilla.");
            }
            return null;
        }

        private static bool unmatchedLogged;
    }
}
