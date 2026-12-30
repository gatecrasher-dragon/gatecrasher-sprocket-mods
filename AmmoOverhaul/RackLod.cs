using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Battle rendering of every ammo rack (vanilla, projectile, charge) and magazine:
    ///  - beyond the grey-box distance from the camera the rack shows the game's low-detail grey box
    ///    (AmmoRackModel.SetOptimizedModeActive, which vanilla only uses for designer overlays);
    ///  - closer, racks draw their rounds as usual, except box and drum magazines and ammo boxes, which are closed: their
    ///    body is drawn and the rounds inside are not. A shell tray is open and shows its rounds.
    /// A rack is in battle once AmmoRack.EnableBehaviour has run for it (the designer never enables behaviours).
    /// </summary>
    internal static class RackLod
    {
        internal static ConfigEntry<float> GreyBoxDistance;

        internal static void Bind(ConfigFile config)
        {
            GreyBoxDistance = config.Bind("Rack models", "Grey box distance (m)", 100f,
                "In battle, ammo racks and magazines farther than this from the camera are drawn as the game's grey box instead of their rounds.");
        }

        private sealed class Entry
        {
            public AmmoRack Rack;
            public AmmoRackModel Model;
            public int State = -1; // -1 unknown, 0 full model, 1 grey box
            public int Bodies = -1; // magazine bodies shown
        }

        private static readonly Dictionary<IntPtr, Entry> entries = new();
        private static readonly List<IntPtr> dead = new();
        private static float nextTick;

        internal static bool InBattle(AmmoRack rack)
        {
            try { return rack != null && entries.ContainsKey(rack.Pointer); } catch { return false; }
        }

        internal static void Register(AmmoRack rack)
        {
            if (rack == null) return;
            try
            {
                var model = rack.GetComponent<AmmoRackModel>() ?? rack.GetComponentInChildren<AmmoRackModel>(true);
                if (model == null) return;
                entries[rack.Pointer] = new Entry { Rack = rack, Model = model };
                MagazineDamage.Register(rack, model);
                ApplyClosed(rack, model);
            }
            catch (Exception e) { Plugin.Verb($"Rack model distance rule: register failed ({e.Message})."); }
        }

        /// <summary>Box and drum magazines in battle: hide the rounds inside (the body stays).</summary>
        internal static void ApplyClosed(AmmoRack rack, AmmoRackModel model)
        {
            if (!InBattle(rack) || (RackKinds.Of(rack) != RackKind.Magazine && MagazineSpares.Of(rack) == null)) return;
            var lodStyle = Magazines.StyleOf(rack.shellSlotBlueprintSlot?.Blueprint);
            bool closed = lodStyle != MagazineStyle.Tray;
            var root = model?.shellVisualizations?.Root;
            if (root != null && root.gameObject.activeSelf == closed) root.gameObject.SetActive(!closed);
        }

        internal static void Tick()
        {
            if (entries.Count == 0 || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.2f;
            Camera cam;
            try { cam = Camera.main; } catch { return; }
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            float limit = Math.Max(1f, GreyBoxDistance?.Value ?? 100f);
            dead.Clear();
            foreach (var kv in entries)
            {
                var e = kv.Value;
                try
                {
                    if (e.Model == null || e.Rack == null) { dead.Add(kv.Key); continue; }
                    float d = Vector3.Distance(eye, e.Model.transform.position);
                    // A little hysteresis so a rack at the limit does not flicker.
                    bool far = e.State == 1 ? d > limit * 0.95f : d > limit;
                    if (far && e.Model.lowDefinitionModel == null) far = false; // no grey box loaded: keep the rounds
                    int want = far ? 1 : 0;
                    // The game switches the grey box on by itself at times (a rebuild, an overlay): go by what the
                    // model shows now, not by what was last asked of it.
                    bool shown = far;
                    try { shown = e.Model.optimizedMode; } catch { }
                    if (want != e.State || shown != far)
                    {
                        e.Model.SetOptimizedModeActive(far);
                        e.State = want;
                    }
                    // Magazine bodies: none at grey-box range; a spare rack shows one per magazine that still has rounds.
                    int bodies = 1;
                    var spare = MagazineSpares.Of(e.Rack);
                    if (spare != null)
                    {
                        int stored = 0;
                        try { stored = e.Rack.behaviour?.AmountStored ?? 0; } catch { }
                        int cap = Math.Max(1, spare.Magazine.Capacity);
                        bodies = Math.Min(spare.Count, (stored + cap - 1) / cap);
                    }
                    else if (RackKinds.Of(e.Rack) != RackKind.Magazine) bodies = -2; // no bodies to manage
                    if (bodies != -2)
                    {
                        if (far) bodies = 0;
                        if (bodies != e.Bodies) { Magazines.ShowBodies(e.Rack, e.Model, bodies); e.Bodies = bodies; }
                    }
                }
                catch { dead.Add(kv.Key); }
            }
            foreach (var p in dead) entries.Remove(p);
        }

        internal static void Clear() => entries.Clear();
    }

    [HarmonyPatch(typeof(AmmoRack), nameof(AmmoRack.EnableBehaviour))]
    internal static class RackLodRegisterPatch
    {
        private static void Postfix(AmmoRack __instance) => RackLod.Register(__instance);
    }

    public class RackLodTicker : MonoBehaviour
    {
        public RackLodTicker(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            try { RackLod.Tick(); } catch { }
            try { AmmoBelts.Tick(); } catch { }
        }
    }
}
