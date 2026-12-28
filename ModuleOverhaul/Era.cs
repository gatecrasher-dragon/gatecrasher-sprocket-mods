using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Colliders;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Radios;
using UnityEngine;

namespace ModuleOverhaul
{
    internal enum EraType { None, Kontakt1, Kontakt5, Blazer, Custom }

    /// <summary>
    /// ERA (design §4e, research-era-plates.md). Each tile is an armour box in the damage model (priority 128) with a
    /// material of its own type: separate kinetic and HEAT values through Ammunition Overhaul's ExternalArmour
    /// (without it the tile is a plain box at its kinetic value). Any cannon shell or missile that hits the tile
    /// (projectile at least "Trigger calibre", spall ignored) sets it off; at the end of that frame the tile and
    /// every add-on plate structure parented to it vanish: renderers hidden, damage-model triangles made
    /// degenerate (shells pass), physics colliders off, health pool killed. Neighbours are unaffected.
    /// Built-in types are fixed in size and value; the Custom block is rescaled freely and protects by thickness
    /// (its smallest dimension) × a per-mm rate, capped. Decoration plates on an ERA tile are not armour.
    /// </summary>
    internal static class Era
    {
        internal sealed class Spec { internal ConfigEntry<float> Ke, Heat; internal float Density; internal string Label; }
        internal static readonly Dictionary<EraType, Spec> Specs = new();
        internal static ConfigEntry<float> TriggerCalibreMm, CustomKePerMm, CustomHeatPerMm, CustomKeCap, CustomHeatCap;

        internal static void Bind(ConfigFile cfg)
        {
            const string s = "ERA";
            TriggerCalibreMm = cfg.Bind(s, "Trigger calibre (mm)", 20f, "Smallest projectile that sets a tile off.");
            Add(cfg, s, EraType.Kontakt1, "Kontakt-1", 0f, 400f, 3001f);
            Add(cfg, s, EraType.Kontakt5, "Kontakt-5", 120f, 350f, 3002f);
            Add(cfg, s, EraType.Blazer, "Blazer", 0f, 350f, 3003f);
            CustomKePerMm = cfg.Bind(s, "Custom kinetic per mm", 0.5f, "Kinetic protection (mm RHA) per mm of block thickness.");
            CustomHeatPerMm = cfg.Bind(s, "Custom HEAT per mm", 5f, "HEAT protection (mm RHA) per mm of block thickness.");
            CustomKeCap = cfg.Bind(s, "Custom kinetic cap (mm)", 150f, "");
            CustomHeatCap = cfg.Bind(s, "Custom HEAT cap (mm)", 500f, "");
        }

        private static void Add(ConfigFile cfg, string s, EraType t, string label, float ke, float heat, float density) =>
            Specs[t] = new Spec
            {
                Label = label, Density = density,
                Ke = cfg.Bind(s, $"{label} kinetic (mm)", ke, ""),
                Heat = cfg.Bind(s, $"{label} HEAT (mm)", heat, ""),
            };

        /// <summary>Protection of a tile of this type and thickness (mm RHA).</summary>
        internal static void Protection(EraType t, float thicknessMm, out float ke, out float heat)
        {
            if (t == EraType.Custom)
            {
                ke = Mathf.Min(CustomKePerMm.Value * thicknessMm, CustomKeCap.Value);
                heat = Mathf.Min(CustomHeatPerMm.Value * thicknessMm, CustomHeatCap.Value);
                return;
            }
            var s = Specs[t];
            ke = s.Ke.Value; heat = s.Heat.Value;
        }

        // ---- materials ----

        private static readonly HashSet<string> registered = new();
        private static System.Reflection.MethodInfo externalRegister, externalReactive;
        private static bool lookedUp;

        /// <summary>The damage-model material of a tile: a unique (rhaFactor, density) pair per type, and per whole mm
        /// of thickness for the Custom block, registered with Ammunition Overhaul for its kinetic and HEAT factors.</summary>
        internal static DamageModelParameters Material(EraType t, float thicknessMm)
        {
            float d = Mathf.Max(1f, Mathf.Round(thicknessMm));
            Protection(t, d, out float ke, out float heat);
            float game = Mathf.Max(ke, 1f) / d;
            float density = t == EraType.Custom ? 3100f + d : Specs[t].Density;
            string id = $"moduleOverhaul.era.{t}.{d:0}";
            if (registered.Add(id))
            {
                if (!lookedUp)
                {
                    lookedUp = true;
                    var ext = Type.GetType("AmmoOverhaul.ExternalArmour, AmmoOverhaul");
                    externalRegister = ext?.GetMethod("Register");
                    externalReactive = ext?.GetMethod("MarkReactive");
                    Plugin.Verb(externalRegister != null ? "ERA: kinetic/HEAT values through Ammunition Overhaul."
                                                         : "ERA: Ammunition Overhaul not found; tiles use their kinetic value only.");
                }
                try
                {
                    externalRegister?.Invoke(null, new object[]
                        { id, t == EraType.Custom ? "Custom ERA" : Specs[t].Label, game, density, game, heat / d, game, true });
                    externalReactive?.Invoke(null, new object[] { id }); // tandem main jets pass spent ERA
                }
                catch (Exception e) { Plugin.Logger.LogWarning($"ERA material registration failed: {e.Message}"); }
                Plugin.Verb($"ERA material {id}: {d:0} mm thick, KE {ke:0} mm, HEAT {heat:0} mm, density {density:0}.");
            }
            var p = default(DamageModelParameters);
            unsafe
            {
                byte* b = (byte*)&p; // RhaFactor 0, Density 4, SpallFactor 8, Priority 0xC (fields are read-only in the interop)
                *(float*)b = game; *(float*)(b + 4) = density; *(float*)(b + 8) = 0f; *(b + 0xC) = 128;
            }
            return p;
        }

        internal static float ThicknessMm(Vector3 sizeM) => Mathf.Min(sizeM.x, Mathf.Min(sizeM.y, sizeM.z)) * 1000f;

        /// <summary>World size of a radio-based part's box (radio size × the part's scale).</summary>
        internal static Vector3 WorldSize(Radio r)
        {
            // The part's scale as the designer sets it (it may sit on the model rather than the transform).
            var s = r.size;
            Vector3 ls;
            try { ls = r.VehicleTransform != null ? r.VehicleTransform.Scale : r.transform.lossyScale; } catch { ls = r.transform.lossyScale; }
            return new Vector3(s.x * Mathf.Abs(ls.x), s.y * Mathf.Abs(ls.y), s.z * Mathf.Abs(ls.z));
        }

        internal static EraType TypeOf(VehicleComponent c) => Parts.Of(c)?.Era ?? EraType.None;

        internal static bool IsEraObject(VehicleObject o) => o != null && Parts.OfGuid(o.GUID)?.Era is EraType t && t != EraType.None;

        /// <summary>An add-on plate structure whose parent is an ERA tile.</summary>
        internal static bool IsDecoration(PlateStructure p)
        {
            try
            {
                if (p == null || !p.Applique) return false;
                var parent = p.VehicleTransform?.Parent;
                return parent != null && IsEraObject(parent.VehicleObject);
            }
            catch { return false; }
        }

        // ---- battle state ----

        internal sealed class Tile
        {
            internal int Vuid;
            internal Radio Radio;
            internal readonly List<PlateStructure> Decorations = new();
            internal readonly List<(IntPtr Tris, int T)> Triangles = new();
            internal bool Spent;
        }

        private static readonly Dictionary<int, Tile> byVuid = new();
        private static readonly List<Tile> pending = new();

        /// <summary>After the damage model is built, before the renderer merge: record each tile, keep its renderers
        /// and its decorations' out of the merge, and list their damage-model triangles.</summary>
        internal static unsafe void Setup(Vehicle vehicle, IReadOnlyCompoundStructure model)
        {
            var radios = vehicle.GetComponentsInChildren<Radio>(true);
            if (radios == null || radios.Length == 0) return;
            var tiles = new List<Tile>();
            foreach (var r in radios)
            {
                if (TypeOf(r) == EraType.None) continue;
                var tile = new Tile { Radio = r, Vuid = Raw.I(r.Pointer, 0x20) };
                try { EraTileLook.Prebake(r); } catch (Exception e) { Plugin.Logger.LogError($"ERA prebake failed: {e.Message}"); }
                try { r.model?.TryCast<VehicleObjectModel>()?.MarkDynamic(); } catch { }
                var children = r.VehicleTransform?.Children;
                int n = children == null ? 0 : new Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleTransform>(children.Pointer).Count;
                for (int i = 0; i < n; i++)
                {
                    var comps = children[i]?.VehicleObject?.behaviours;
                    if (comps == null) continue;
                    foreach (var c in comps)
                    {
                        var p = c?.TryCast<PlateStructure>();
                        if (p == null || !p.Applique) continue;
                        tile.Decorations.Add(p);
                        foreach (var rr in new VehicleRenderer[] { p.highDetailRenderer, p.lowDetailRenderer, p.shadowProxyRenderer })
                            if (rr != null) *((byte*)rr.Pointer + 0x17) &= unchecked((byte)~1); // not Static: stays out of the merge
                    }
                }
                tiles.Add(tile);
                byVuid[tile.Vuid] = tile;
            }
            if (tiles.Count == 0) return;

            // Damage-model triangles of each tile (its decorations are not in the damage model).
            var cs = model?.TryCast<CompoundStructure>();
            if (cs == null) { Plugin.Verb("ERA: damage model is not a CompoundStructure; tiles cannot be removed."); return; }
            byte* csp = (byte*)cs.Pointer;
            IntPtr objects = *(IntPtr*)(csp + 0x48), meshes = *(IntPtr*)(csp + 0x50);
            if (objects == IntPtr.Zero || meshes == IntPtr.Zero) return;
            long objCount = *(long*)((byte*)objects + 0x18), meshCount = *(long*)((byte*)meshes + 0x18);
            var indexToTile = new Dictionary<int, Tile>();
            for (int i = 0; i < objCount; i++)
                if (byVuid.TryGetValue(*(int*)((byte*)objects + 0x20 + i * 8), out var t) && tiles.Contains(t)) indexToTile[i] = t;
            for (int m = 0; m < meshCount; m++)
            {
                byte* ms = (byte*)meshes + 0x20 + m * 0x58;
                IntPtr tris = *(IntPtr*)(ms + 0x18), map = *(IntPtr*)(ms + 0x30);
                if (tris == IntPtr.Zero || map == IntPtr.Zero) continue;
                long nTri = *(long*)((byte*)map + 0x18);
                for (int k = 0; k < nTri; k++)
                {
                    short obj = *(short*)((byte*)map + 0x20 + k * 4 + 2);
                    if (indexToTile.TryGetValue(obj, out var t)) t.Triangles.Add((tris, k));
                }
            }
            foreach (var t in tiles)
                Plugin.Verb($"ERA tile {t.Vuid}: {TypeOf(t.Radio)}, {t.Triangles.Count} triangles, {t.Decorations.Count} decoration(s).");
        }

        /// <summary>Before ApplyFragmentHits: hits on tiles never reach their health pools; a cannon-calibre,
        /// non-spall fragment sets the tile off (removed at the end of the frame).</summary>
        internal static unsafe void BeforeHits(PenetrationSimulation ps)
        {
            if (byVuid.Count == 0 || ps == null) return;
            byte* sim = (byte*)ps.Pointer;
            float calibre = *(float*)(sim + 0x48 + 4); // Penetrator.Diameter (m)
            bool cannon = calibre * 1000f >= TriggerCalibreMm.Value;
            IntPtr frags = *(IntPtr*)(sim + 0x80), objects = *(IntPtr*)(sim + 0x28), profiles = *(IntPtr*)(sim + 0x40);
            if (frags == IntPtr.Zero || objects == IntPtr.Zero) return;
            int count = Math.Min(*(int*)(sim + 0x88), (int)*(long*)((byte*)frags + 0x18));
            long objCount = *(long*)((byte*)objects + 0x18);
            long profCount = profiles == IntPtr.Zero ? 0 : *(long*)((byte*)profiles + 0x18);
            for (int i = 0; i < count; i++)
            {
                byte* f = (byte*)frags + 0x20 + (long)i * 0x50;
                IntPtr* slot = (IntPtr*)(f + 0x38);
                IntPtr hits = *slot;
                if (hits == IntPtr.Zero) continue;
                byte profile = *(f + 0x47);
                bool spall = profile < profCount && (*(int*)((byte*)profiles + 0x20 + profile * 24 + 0x14) & 2) != 0;
                long n = *(long*)((byte*)hits + 0x18), kept = 0;
                short* items = (short*)((byte*)hits + 0x20);
                for (long k = 0; k < n; k++)
                {
                    short idx = items[k];
                    if (idx >= 0 && idx < objCount && byVuid.TryGetValue(*(int*)((byte*)objects + 0x20 + idx * 8), out var tile))
                    {
                        if (cannon && !spall && !tile.Spent) { tile.Spent = true; pending.Add(tile); }
                        continue; // stripped
                    }
                    items[kept++] = idx;
                }
                if (kept == n) continue;
                if (kept == 0) *slot = IntPtr.Zero;
                else *(long*)((byte*)hits + 0x18) = kept;
            }
        }

        /// <summary>Whether a world point lies inside an intact tile's armour box (a couple of millimetres of slack).</summary>
        internal static bool InIntactTile(Vector3 point)
        {
            if (!float.IsFinite(point.x)) return false;
            HashSet<IntPtr> battle = null;
            foreach (var t in byVuid.Values)   // battle: a spent tile no longer counts
            {
                if (t.Radio == null || !t.Radio) continue;
                (battle ??= new HashSet<IntPtr>()).Add(t.Radio.Pointer);
                if (!t.Spent && Inside(t.Radio, point)) return true;
            }
            // Designer (the penetration simulator): a set-off there is only the replay's look, so every tile counts.
            foreach (var r in EraTileLook.AllTiles())
                if ((battle == null || !battle.Contains(r.Pointer)) && Inside(r, point)) return true;
            return false;
        }

        private static bool Inside(Radio r, Vector3 point)
        {
            const float slack = 0.002f;
            var size = WorldSize(r);
            BakedLook.Anchor(r, out var at, out var rot, out _);
            var local = Quaternion.Inverse(rot) * (point - at) - new Vector3(0f, size.y * 0.5f, 0f);
            return Mathf.Abs(local.x) <= size.x * 0.5f + slack && Mathf.Abs(local.y) <= size.y * 0.5f + slack && Mathf.Abs(local.z) <= size.z * 0.5f + slack;
        }

        /// <summary>A burst at this world point sets off every intact tile whose box lies within reach of it.</summary>
        internal static void Burst(Vector3 point, float reach)
        {
            if (byVuid.Count == 0 || !float.IsFinite(point.x)) return;
            foreach (var t in byVuid.Values)
            {
                if (t.Spent || t.Radio == null || !t.Radio) continue;
                var size = WorldSize(t.Radio);
                BakedLook.Anchor(t.Radio, out var at, out var rot, out _);
                // Into the tile's frame (origin at its bottom face, unscaled); box centre half its height up.
                var local = Quaternion.Inverse(rot) * (point - at) - new Vector3(0f, size.y * 0.5f, 0f);
                var outside = new Vector3(Mathf.Max(0f, Mathf.Abs(local.x) - size.x * 0.5f),
                                          Mathf.Max(0f, Mathf.Abs(local.y) - size.y * 0.5f),
                                          Mathf.Max(0f, Mathf.Abs(local.z) - size.z * 0.5f));
                if (outside.sqrMagnitude > reach * reach) continue;
                t.Spent = true;
                pending.Add(t);
                Plugin.Verb($"ERA tile {t.Vuid} set off by a burst {outside.magnitude:0.00} m away.");
            }
        }

        /// <summary>End of frame: remove the tiles set off this frame, so a HEAT jet from the same shot still met them.</summary>
        internal static unsafe void Flush()
        {
            if (pending.Count == 0) return;
            foreach (var t in pending)
            {
                try
                {
                    foreach (var (tris, k) in t.Triangles)
                    {
                        int* tri = (int*)((byte*)tris + 0x20) + 3 * k;
                        tri[1] = tri[0]; tri[2] = tri[0];
                    }
                    if (t.Radio != null)
                    {
                        var grp = t.Radio.model?.TryCast<VehicleObjectModel>()?.model?.TryCast<VehicleRendererGroup>();
                        if (grp != null)
                        {
                            if (grp.lods != null) foreach (var r in grp.lods) r?.SetVisibleRequest(false);
                            grp.shadow?.SetVisibleRequest(false);
                        }
                        try { ShowTile(t, grp); }
                        catch (Exception e) { Plugin.Logger.LogError($"ERA destroyed look failed: {e.Message}"); }
                        Api.RaiseEraSetOff(t.Radio);
                        var m = Registry.Find(t.Radio);
                        if (m?.Pool != null)
                        {
                            Raw.F(m.Pool.Pointer, Raw.PoolCurrent, 0f);
                            m.Pool.MarkHealthModified();
                        }
                    }
                    foreach (var p in t.Decorations)
                    {
                        if (p == null) continue;
                        try { ShowDecoration(p, t.Radio); }
                        catch (Exception e) { Plugin.Logger.LogError($"ERA decoration look failed: {e.Message}"); }
                        p.highDetailRenderer?.SetVisibleRequest(false);
                        p.lowDetailRenderer?.SetVisibleRequest(false);
                        p.shadowProxyRenderer?.SetVisibleRequest(false);
                        if (p.physicsCollider != null) p.physicsCollider.enabled = false;
                        if (p.mirrorPhysicsCollider != null) p.mirrorPhysicsCollider.enabled = false;
                    }
                    Plugin.Verb($"ERA tile {t.Vuid} set off: {t.Triangles.Count} triangles and {t.Decorations.Count} decoration(s) removed.");
                }
                catch (Exception e) { Plugin.Logger.LogError($"ERA removal failed: {e.Message}"); }
            }
            pending.Clear();
        }

        /// <summary>The set-off tile's destroyed look: an animated destroyed variant, or physics debris.</summary>
        private static void ShowTile(Tile t, VehicleRendererGroup grp)
        {
            var r = t.Radio;
            if (EraTileLook.SetOff(r)) return;            // a modelled tile: its own spent model and cover
            if (DestroyedLooks.UsePhysics(DestroyedLooks.TileMethod.Value)) { EraLook.Swap(r, grp); return; }
            Renderer source = null;
            if (grp?.lods != null) foreach (var lr in grp.lods) if (lr?.renderer != null) { source = lr.renderer; break; }
            var name = DestroyedLooks.Show("era." + TypeOf(r), r.transform, WorldSize(r), null,
                                           DestroyedLooks.Scorched(source, EraLook.Darken.Value),
                                           source != null ? source.gameObject.layer : r.gameObject.layer,
                                           r.transform.GetComponentInParent<Rigidbody>());
            Plugin.Verb($"ERA tile {t.Vuid}: destroyed look \"{name}\".");
        }

        /// <summary>A decoration's destroyed look: a variant built from a copy of its own mesh, or a physics prop.</summary>
        private static void ShowDecoration(PlateStructure p, Radio tile)
        {
            var vr = p.highDetailRenderer;
            var renderer = vr?.renderer;
            var mesh = vr?.SharedMesh;
            if (renderer == null || mesh == null) return;
            var at = renderer.transform;
            var material = DestroyedLooks.Scorched(renderer, EraLook.Darken.Value);
            var hull = at.GetComponentInParent<Rigidbody>() ?? tile?.transform.GetComponentInParent<Rigidbody>();
            if (DestroyedLooks.UsePhysics(DestroyedLooks.DecorationMethod.Value))
            {
                DecorationPhysics.Throw(at, mesh, material, renderer.gameObject.layer, hull, EraLook.CoverSpeed.Value * 0.7f, EraLook.CoverLifetime.Value);
                return;
            }
            var b = mesh.bounds;
            var ls = at.lossyScale;
            DestroyedLooks.Show("decoration", at, Vector3.Scale(b.size, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z))),
                                mesh, material, renderer.gameObject.layer, hull, unscaled: false);
        }

        /// <summary>Drops tiles of vehicles that no longer exist.</summary>
        internal static void Prune()
        {
            List<int> dead = null;
            foreach (var kv in byVuid) if (kv.Value.Radio == null || !kv.Value.Radio) (dead ??= new()).Add(kv.Key);
            if (dead != null) foreach (var k in dead) byVuid.Remove(k);
        }
    }

    /// <summary>ERA tiles replace the radio's module box with their armour box.</summary>
    [HarmonyPatch(typeof(Radio), nameof(Radio.BuildDamageModelColliders))]
    internal static class EraBoxPatch
    {
        private static bool Prefix(Radio __instance, IVehicleComponentDamageModelBuilder builder)
        {
            try
            {
                var type = Era.TypeOf(__instance);
                if (type == EraType.None || builder == null) return true;
                var size = Era.WorldSize(__instance);
                var tr = __instance.transform;
                // Where and how the game draws the part's model (turned onto the face it sits on; in battle the part's own
                // GameObject is not where the part is).
                BakedLook.Anchor(__instance, out var at, out var rot, out _);
                var matrix = Matrix4x4.TRS(at, rot, Vector3.one);
                Plugin.Verb($"ERA armour box: {size.x:0.###} x {size.y:0.###} x {size.z:0.###} m at {at} (part at {tr.position}), up {rot * Vector3.up}.");
                var mat = Era.Material(type, Era.ThicknessMm(size));
                // The part's origin is its bottom face; the box centre is half its height up, along the part's up.
                builder.AddBox(new VUID(Raw.I(__instance.Pointer, 0x20)), ref matrix, __instance.EntityID,
                               new Vector3(0f, size.y * 0.5f, 0f), Quaternion.identity, size, ref mat);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"ERA box failed: {e.Message}");
                return true;
            }
        }
    }

    /// <summary>Decorations on an ERA tile are not armour: they never enter the damage model.</summary>
    [HarmonyPatch(typeof(PlateStructure), nameof(PlateStructure.BuildDamageModelColliders))]
    internal static class EraDecorationArmourPatch
    {
        private static bool Prefix(PlateStructure __instance) => !Era.IsDecoration(__instance);
    }

    [HarmonyPatch(typeof(Vehicle), nameof(Vehicle.BuildDamageModel))]
    internal static class EraSetupPatch
    {
        private static void Postfix(Vehicle __instance, IReadOnlyCompoundStructure __result)
        {
            try { Era.Setup(__instance, __result); }
            catch (Exception e) { Plugin.Logger.LogError($"ERA setup failed: {e.Message}"); }
            try { ModelLook.Setup(__instance); } catch (Exception e) { Plugin.Logger.LogError($"Model look setup failed: {e.Message}"); }
            try { FuelTankLook.Setup(__instance); } catch (Exception e) { Plugin.Logger.LogError($"Fuel tank look setup failed: {e.Message}"); }
            try { TurbineModel.Setup(__instance); } catch (Exception e) { Plugin.Logger.LogError($"Turbine look setup failed: {e.Message}"); }
            try { PistonModel.Setup(__instance); } catch (Exception e) { Plugin.Logger.LogError($"Piston engine look setup failed: {e.Message}"); }
            try { RangefinderLook.Setup(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"Rangefinder setup failed: {e.Message}"); }
        }
    }

    [HarmonyPatch(typeof(PenetrationSimulation), nameof(PenetrationSimulation.ApplyFragmentHits))]
    internal static class EraHitPatch
    {
        private static void Prefix(PenetrationSimulation __instance)
        {
            try { Era.BeforeHits(__instance); }
            catch (Exception e) { Plugin.Logger.LogError($"ERA hit check failed: {e.Message}"); }
        }
    }
}

namespace ModuleOverhaul
{
    /// <summary>
    /// ERA decorations are not armour, so they are not weighed and priced as steel: after the plate's own Build (and
    /// after Ammunition Overhaul's material pass), its armour mass and both armour costs are scaled by the decoration
    /// factors (a thin sheet by default).
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(Sprocket.Vehicles.PlateStructures.PlateStructure), nameof(Sprocket.Vehicles.PlateStructures.PlateStructure.Build))]
    internal static class EraDecorationMassPatch
    {
        internal static BepInEx.Configuration.ConfigEntry<float> MassFactor, CostFactor;

        internal static void Bind(BepInEx.Configuration.ConfigFile cfg)
        {
            MassFactor = cfg.Bind("ERA", "Decoration mass factor", 0.05f, "Mass of an ERA decoration as a share of the same plate in steel.");
            CostFactor = cfg.Bind("ERA", "Decoration cost factor", 0.05f, "Cost of an ERA decoration as a share of the same plate in steel.");
        }

        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.Last)]
        [HarmonyLib.HarmonyAfter("sprocket.ammooverhaul")]
        private static void Postfix(Sprocket.Vehicles.PlateStructures.PlateStructure __instance)
        {
            try
            {
                if (!Era.IsDecoration(__instance)) return;
                const Sprocket.Vehicles.MassType armour = Sprocket.Vehicles.MassType.Armour;
                float mass = __instance.GetMass(armour);
                float material = __instance.GetCost(armour, Sprocket.Vehicles.CostType.Material);
                float assembly = __instance.GetCost(armour, Sprocket.Vehicles.CostType.Assembly);
                __instance.SetMass(mass * MassFactor.Value, armour);
                __instance.SetCost(material * CostFactor.Value, armour, Sprocket.Vehicles.CostType.Material);
                __instance.SetCost(assembly * CostFactor.Value, armour, Sprocket.Vehicles.CostType.Assembly);
            }
            catch (System.Exception e) { Plugin.Logger.LogError($"ERA decoration mass failed: {e.Message}"); }
        }
    }
}
