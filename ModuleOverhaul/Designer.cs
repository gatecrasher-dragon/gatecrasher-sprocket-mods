using System;
using HarmonyLib;
using Sprocket.Validation;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Colliders;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Designer rules (design §2). Our parts sit on the vanilla radio component, which registers no "required
    /// space" collider, so it may clip anything. Each mod part gets the same box a fuel tank makes for itself
    /// (Fuel layer, Selection | RequiredSpace | PlacementSurface): the vanilla obstruction check then marks it
    /// invalid when it intersects another module, while armour plates may pass through it (overlay), exactly as
    /// for fuel tanks. Box = the radio component's size (transform scale applies), origin at the bottom face,
    /// as in Radio.BuildDamageModelColliders.
    /// Hook: postfix on VehicleComponent.InitiateBehaviour, the non-virtual caller of every component's
    /// Initiate (Radio.Initiate itself is a shared empty stub — never patch it).
    /// </summary>
    [HarmonyPatch(typeof(VehicleComponent), nameof(VehicleComponent.InitiateBehaviour))]
    internal static class PartSpacePatch
    {
        /// <summary>A part arrives at scale 1 (the radio's size): set it to its own size. A part already scaled (loaded, or
        /// resized by the player) is only clamped to its range.</summary>
        internal static void FixScale(Sprocket.Vehicles.Radios.Radio radio, Parts.Def def)
        {
            try
            {
                var vt = radio.VehicleTransform;
                if (vt == null) return;
                var want = new Vector3(def.Size.x / RadioSize.x, def.Size.y / RadioSize.y, def.Size.z / RadioSize.z);
                // The range is the part's own (an ERA brick switched to another variant takes that variant's range).
                bool sized = def.MaxSize != Vector3.zero;
                vt.minScale = sized ? new Vector3(def.MinSize.x / RadioSize.x, def.MinSize.y / RadioSize.y, def.MinSize.z / RadioSize.z) : want;
                vt.maxScale = sized ? new Vector3(def.MaxSize.x / RadioSize.x, def.MaxSize.y / RadioSize.y, def.MaxSize.z / RadioSize.z) : want;
                var s = vt.Scale;
                var a = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                bool fixedSize = def.MaxSize == Vector3.zero;   // never rescaled (Kontakt-1 and the other fixed parts)
                if ((fixedSize && (a - want).sqrMagnitude > 1e-6f) || ((a - Vector3.one).sqrMagnitude < 1e-6f && (want - Vector3.one).sqrMagnitude > 1e-6f))
                {
                    vt.Scale = new Vector3(want.x * Mathf.Sign(s.x), want.y * Mathf.Sign(s.y), want.z * Mathf.Sign(s.z));
                    Plugin.Verb($"{def.Title}: scale set to its size ({want.x:0.###}, {want.y:0.###}, {want.z:0.###}).");
                }
                vt.ReclampScale();
            }
            catch (Exception e) { Plugin.Logger.LogError($"Part scale fix failed: {e.Message}"); }
        }

        private const ColliderType SpaceType = (ColliderType)(2 | 8 | 16); // Selection | RequiredSpace | PlacementSurface
        private static readonly Vector3 RadioSize = new(0.317f, 0.178f, 0.206f);
        /// <summary>ERA space box across the face, as a share of the tile (about 3 mm in from each edge of a Kontakt-1).</summary>
        private const float EraInset = 0.97f;

        private static void Postfix(VehicleComponent __instance)
        {
            try
            {
                var tank = __instance.TryCast<Sprocket.Vehicles.FuelTanks.FuelTank>();
                if (tank != null) { FuelTankLook.Track(tank); return; }
                var radio = __instance.TryCast<Sprocket.Vehicles.Radios.Radio>();
                var def = Parts.Of(__instance);
                if (radio == null || def == null) return;
                FixScale(radio, def);
                var cols = __instance.Colliders;
                var boxes = new System.Collections.Generic.List<IVehicleBoxCollider>();
                if (cols != null)
                    for (int i = 0, n = new Il2CppSystem.Collections.Generic.IReadOnlyCollection<IVehicleCollider>(cols.Pointer).Count; i < n; i++)
                        if (cols[i]?.TryCast<IVehicleBoxCollider>() is IVehicleBoxCollider b) boxes.Add(b);
                if (def.Rf == RangefinderType.Stereoscopic)
                {
                    // One box per head and one for the pipe; RangefinderLook sizes them from the baseline.
                    while (boxes.Count < 3)
                    {
                        var nb = VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                        if (nb == null) return;
                        boxes.Add(nb);
                    }
                    RangefinderLook.Track(radio, boxes.GetRange(0, 3).ToArray());
                    Plugin.Verb("Required-space boxes added to Stereoscopic Rangefinder (heads and pipe).");
                    return;
                }
                if (def.Kind == ModuleKind.BustleAutoloader)
                {
                    // The box and the three pieces behind it (rammer housing, drive, controller); BustleLook sizes them.
                    while (boxes.Count < 4)
                    {
                        var nb = VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                        if (nb == null) return;
                        boxes.Add(nb);
                    }
                    BustleLook.Track(radio, def, boxes);
                    return;
                }
                if (def.Kind == ModuleKind.Autoloader)
                {
                    // The carousel: three crossing boxes for its cylinder (the MZ's low tier), and a ring of small boxes for the MZ's
                    // upright charges, which leave the centre open; AutoloaderLook sizes them from the radius and the round.
                    while (boxes.Count < 3 + AutoloaderLook.RingBoxes)
                    {
                        var nb = VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                        if (nb == null) return;
                        boxes.Add(nb);
                    }
                    AutoloaderLook.Track(radio, def, boxes);
                    return;
                }
                if (def.Rf == RangefinderType.Laser) RangefinderLook.Track(radio, null, laser: true);
                ModelLook.Track(radio, def);
                EraTileLook.Track(radio, def);
                if (def.Kind == ModuleKind.Era)
                {
                    // ERA tiles sit edge to edge: the space box is a little inside the tile across its face (x, z), so
                    // neighbours that touch do not count as obstructing each other. Local units: the part scale applies.
                    var es = radio.size; if (es.sqrMagnitude < 1e-6f) es = RadioSize;
                    if (EraTileLook.Has(def))
                    {
                        // Kontakt-1: steps along its length under the cover's top, so the wedge's slope leaves the space above
                        // it clear (a driver's view over it). EraTileLook lays them out for the variant and the mirror.
                        while (boxes.Count < EraTileLook.Steps(def))
                        {
                            var nb = VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                            if (nb == null) return;
                            boxes.Add(nb);
                        }
                        EraTileLook.Space(radio, boxes.ToArray(), EraTileLook.Steps(def), EraInset);
                        return;
                    }
                    var eb = boxes.Count > 0 ? boxes[0] : VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                    if (eb == null) return;
                    var inner = new Vector3(es.x * EraInset, es.y, es.z * EraInset);
                    eb.Set(inner, new Vector3(0f, es.y * 0.5f, 0f));
                    return;
                }
                if (boxes.Count > 0) return; // already has its box
                var box = VehicleColliders.NewBoxCollider(__instance, VehicleColliderLayer.Fuel, SpaceType, VehicleColliderOptions.None);
                if (box == null) return;
                var size = radio.size;
                if (size.sqrMagnitude < 1e-6f) size = RadioSize;
                box.Set(size, new Vector3(0f, size.y * 0.5f, 0f));
                Plugin.Verb($"Required-space box added to {Parts.Of(__instance).Title}.");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Part space box failed: {e.Message}"); }
        }
    }

    /// <summary>"Every vehicle must have a battery" (design §3): added to the vanilla obstruction criterion, which
    /// runs for every vehicle validity check and already holds the vehicle's part list.</summary>
    [HarmonyPatch(typeof(AllComponentsUnobstructedCriterion), nameof(AllComponentsUnobstructedCriterion.Validate))]
    internal static class BatteryRequiredPatch
    {
        private static void Postfix(AllComponentsUnobstructedCriterion __instance, IValidationIssueCollection collection)
        {
            try
            {
                if (!Power.RequireBattery.Value || collection == null) return;
                var reader = __instance.register;
                var items = reader?.Items;
                int count = items == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
                if (count == 0) return;
                bool anyPart = false;
                for (int i = 0; i < count; i++)
                {
                    var o = items[i];
                    if (o == null) continue;
                    var d = Parts.OfGuid(o.GUID);
                    if (d != null && d.Kind == ModuleKind.Battery) return;
                    anyPart = true;
                }
                if (anyPart) collection.Add(new ValidationIssue("Battery required"));
            }
            catch (Exception e) { Plugin.Logger.LogError($"Battery check failed: {e.Message}"); }
        }
    }
}

namespace ModuleOverhaul
{
    /// <summary>
    /// ERA decoration rules (research-era-plates.md §2), as designer issues next to the vanilla obstruction ones:
    ///  - only add-on plate structures may sit on an ERA tile (anything else would vanish with it, or survive it);
    ///  - a decoration may not be a Mirrored structure: its mirror half lives in the same object and would vanish
    ///    with this tile; mirror the tile instead, so each side has its own decoration.
    /// </summary>
    [HarmonyPatch(typeof(AllComponentsUnobstructedCriterion), nameof(AllComponentsUnobstructedCriterion.Validate))]
    internal static class EraDecorationRulesPatch
    {
        private static void Postfix(AllComponentsUnobstructedCriterion __instance, IValidationIssueCollection collection)
        {
            try
            {
                if (collection == null) return;
                var items = __instance.register?.Items;
                int count = items == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleObject>(items.Pointer).Count;
                for (int i = 0; i < count; i++)
                {
                    var tile = items[i];
                    if (!Era.IsEraObject(tile)) continue;
                    var children = tile.VehicleTransform?.Children;
                    int n = children == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleTransform>(children.Pointer).Count;
                    for (int k = 0; k < n; k++)
                    {
                        var child = children[k]?.VehicleObject;
                        if (child == null) continue;
                        if (Era.IsEraObject(child)) continue;   // another brick (a mirror copy, or a brick on a brick): not a decoration
                        Sprocket.Vehicles.PlateStructures.PlateStructure plate = null;
                        var comps = child.behaviours;
                        if (comps != null)
                            foreach (var c in comps)
                                if ((plate = c?.TryCast<Sprocket.Vehicles.PlateStructures.PlateStructure>()) != null) break;
                        string name = NameOf(__instance, child);
                        if (plate == null || !plate.Applique)
                            { collection.Add(new ValidationIssue($"Not allowed on ERA: {name}")); Plugin.Verb($"ERA rule: {name} on {tile.GUID} is not an add-on plate."); }
                        else if ((child.Flags & VehicleObjectFlags.Mirrored) != 0)
                            { collection.Add(new ValidationIssue("Mirrored ERA decoration")); Plugin.Verb($"ERA rule: mirrored decoration {name} on {tile.GUID}."); }
                    }
                }
            }
            catch (Exception e) { Plugin.Logger.LogError($"ERA decoration check failed: {e.Message}"); }
        }

        private static string NameOf(AllComponentsUnobstructedCriterion crit, VehicleObject o)
        {
            try { return ValidationUtils.GetPartLocalizedName(crit.assetDatabase, o) ?? o.GUID; }
            catch { return o.GUID; }
        }
    }
}
