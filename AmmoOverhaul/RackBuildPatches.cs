using System;
using System.Collections.Generic;
using HarmonyLib;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Vanilla sizes every rack slot for a complete round: length = 3 x calibre (projectile) +
    /// propellant length. A projectile rack only needs the projectile part, a charge rack only
    /// the propellant part, which changes how many fit in a given rack volume.
    ///
    /// The shortened length is only applied while AmmoRack.Build computes capacity and the model.
    /// It must be restored afterwards: AmmoRack.EnableBehaviour builds the rack's ProjectileSizeID
    /// (the key the loader matches against the cannon) from blueprint.ShellLength.
    /// </summary>
    [HarmonyPatch(typeof(AmmoRack), nameof(AmmoRack.SyncWithShellSlotBlueprint))]
    internal static class RackSlotLengthPatch
    {
        [ThreadStatic] internal static int BuildDepth;
        [ThreadStatic] internal static List<(AmmoRackBlueprint blueprint, ushort fullLength, ushort diameter)> Shortened;

        /// <summary>
        /// Make sure the shell slot offers APHE before vanilla validates the rack's shell type
        /// (vanilla resets the rack to the first entry if its GUID is not in the slot), and keep a
        /// rack on APHE when its shell slot changes.
        /// </summary>
        private static void Prefix(AmmoRackBlueprint blueprint, ShellSlotBlueprint shellBlueprint, out int __state)
        {
            __state = AmmoKinds.AP;
            if (blueprint == null || shellBlueprint == null) return;
            ApheShells.EnsureAphe(shellBlueprint); // also adds HE
            __state = AmmoKinds.OfGuid(blueprint.ShellTypeGuid);
        }

        private static void Postfix(AmmoRack __instance, AmmoRackBlueprint blueprint, ShellSlotBlueprint shellBlueprint, int __state)
        {
            // Keep an APHE or HE rack on its type when the shell slot changes.
            if (__state != AmmoKinds.AP && blueprint != null && AmmoKinds.OfGuid(blueprint.ShellTypeGuid) != __state)
            {
                var entry = AmmoKinds.Entry(shellBlueprint, __state);
                if (entry != null) blueprint.ShellTypeGuid = entry.ProjectileTypeGuid;
            }

            if (BuildDepth == 0 || blueprint == null || shellBlueprint == null) return;
            var kind = RackKinds.Of(__instance);
            int ammo = kind == RackKind.Charge ? AmmoKinds.AP : RackMix.SizingType(blueprint, shellBlueprint, kind);
            bool rod = AmmoKinds.IsRod(ammo);
            // Necked case: charge racks and vanilla racks hold rounds as wide as the case body.
            bool necked = kind != RackKind.Projectile && NeckedCase.IsNecked(shellBlueprint);
            // Projectile length (ShellLength, HEAT-FS's own base) and the inset into the case: every whole round differs from
            // the game's case + 3 calibres.
            bool longer = kind != RackKind.Charge;
            if (kind == RackKind.Vanilla && !rod && !necked && !longer) return;

            int diameter = shellBlueprint.Diameter;
            int propellant = shellBlueprint.PropellantLength;
            // APDS / APFSDS: the projectile is as long as the rod plus its tip / fins, not 3 calibres.
            int projectile = Math.Max(1, (int)Math.Round(RackArt.ProjectileLengthM(ammo, shellBlueprint, kind) * 1000f)); // as the model shows it
            int length = kind switch
            {
                RackKind.Projectile => projectile,
                RackKind.Charge => propellant,
                _ => projectile + propellant,
            };

            (Shortened ??= new()).Add((blueprint, blueprint.ShellLength, blueprint.ShellDiameter));
            blueprint.ShellLength = (ushort)Math.Clamp(length, 1, ushort.MaxValue);
            if (necked) blueprint.ShellDiameter = (ushort)Math.Clamp(NeckedCase.RackWidthMm(shellBlueprint), 1, ushort.MaxValue);
            // Magazines: snap the module to the magazine for this round before vanilla sizes the rack.
            if (kind == RackKind.Magazine) Magazines.LockSize(__instance, blueprint, shellBlueprint);
        }

        internal static void RestoreAll()
        {
            if (Shortened == null) return;
            for (int i = Shortened.Count - 1; i >= 0; i--)
            {
                try { Shortened[i].blueprint.ShellLength = Shortened[i].fullLength; Shortened[i].blueprint.ShellDiameter = Shortened[i].diameter; }
                catch { }
            }
            Shortened.Clear();
        }
    }

    /// <summary>Rack mass only counts the half of the round the rack actually stores.</summary>
    [HarmonyPatch(typeof(AmmoRack), nameof(AmmoRack.Build))]
    internal static class RackMassPatch
    {
        private static void Prefix() => RackSlotLengthPatch.BuildDepth++;

        /// <summary>Mass of one stored item: projectile, charge, or a complete round.</summary>
        internal static float PerPiece(RackKind kind, ShellSlotBlueprint slot, int ammoKind)
        {
            float projectileMass = slot.ProjectileMass;
            float propellantMass = slot.PropellantMass * NeckedCase.MassFactor(slot);
            projectileMass *= AmmoKinds.MassMultiplier(ammoKind, slot);
            return kind switch
            {
                RackKind.Projectile => projectileMass,
                RackKind.Charge => propellantMass,
                _ => projectileMass + propellantMass,
            };
        }

        private static void Postfix(AmmoRack __instance)
        {
            if (--RackSlotLengthPatch.BuildDepth <= 0)
            {
                RackSlotLengthPatch.BuildDepth = 0;
                RackSlotLengthPatch.RestoreAll();
            }

            try
            {
                var kind = RackKinds.Of(__instance);
                // Per-piece masses come from the cannon's shell slot, the same source the game uses
                // for a complete round, so projectile + charge always equals one vanilla round.
                var slot = __instance.shellSlotBlueprintSlot?.Blueprint;
                if (slot == null) return;
                // Rods: the launch mass (rod from its diameter and length, fins, sabot).
                int ammoKind = kind == RackKind.Charge ? AmmoKinds.AP : AmmoCapacity.AmmoTypeOf(__instance, slot);
                bool aphe = ammoKind != AmmoKinds.AP;
                if (kind != RackKind.Projectile && NeckedCase.IsNecked(slot)) NeckedCase.FixRackCost(__instance, slot);
                AmmoCost.Apply(__instance, slot, kind);
                if (kind == RackKind.Magazine)
                {
                    Magazines.AfterBuild(__instance, slot, PerPiece(RackKind.Vanilla, slot, ammoKind));
                    return;
                }
                // Ordinary racks of a shell size that has a Magazine carry spare magazines.
                if (kind == RackKind.Vanilla && MagazineSpares.Apply(__instance, slot, PerPiece(RackKind.Vanilla, slot, ammoKind))) return;
                if (kind == RackKind.Vanilla && !aphe && NeckedCase.IsStandard(slot) && RackMix.MixOf(__instance.Blueprint) == null) return; // vanilla mass untouched
                int capacity = Math.Max(0, __instance.capacity);
                float each = RackMix.MeanPiece(kind, slot, __instance.Blueprint, capacity, ammoKind);
                __instance.SetMass(capacity * each, MassType.Ammunition);
                Plugin.Verb($"{kind} rack{(aphe ? $" ({AmmoKinds.Label(ammoKind)})" : "")}: {capacity} x {each:0.###} kg = {capacity * each:0.##} kg " +
                            $"(full round {slot.ProjectileMass + slot.PropellantMass:0.###} kg, slot mass {slot.Mass:0.###} kg).");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Rack mass update failed: {e}");
            }
        }
    }

    /// <summary>
    /// Visuals. The vanilla model draws each stowed round as projectile mesh + propellant mesh.
    /// Projectile racks keep only the vanilla projectile mesh; charge racks draw a placeholder
    /// cylinder (generated at runtime) in the propellant slot.
    /// </summary>
    [HarmonyPatch(typeof(AmmoRackModel), nameof(AmmoRackModel.ApplyRenderers))]
    internal static class RackModelPatch
    {
        private static void Prefix(AmmoRackModel __instance, ref float propellantLength, ref float projectileLength, out RackKind __state)
        {
            __state = RackKinds.Of(__instance);
            // Split the slot between the pieces as the round really is: vanilla gives the projectile 3 x the rack's
            // shell diameter (the case body width for a necked case), and rods are longer than 3 calibres. The slot
            // length itself (RackSlotLengthPatch) is already the stored piece's real length.
            try
            {
                var rack = __instance.GetComponent<AmmoRack>() ?? __instance.GetComponentInParent<AmmoRack>();
                var slot = rack?.shellSlotBlueprintSlot?.Blueprint;
                int ammo = rack?.Blueprint != null && __state != RackKind.Charge ? RackMix.SizingType(rack.Blueprint, slot, __state) : AmmoKinds.AP;
                float total = propellantLength + projectileLength;
                if ((__state == RackKind.Vanilla || __state == RackKind.Magazine) && slot != null && slot.Diameter > 0 && slot.PropellantLength > 0 && total > 0f)
                {
                    float proj = RackArt.ProjectileLengthM(ammo, slot, __state) * 1000f;
                    projectileLength = total * proj / (proj + slot.PropellantLength);
                    propellantLength = total - projectileLength;
                }
            }
            catch { }
            if (__state == RackKind.Projectile)
            {
                projectileLength += propellantLength;
                propellantLength = 0f;
            }
            else if (__state == RackKind.Charge)
            {
                propellantLength += projectileLength;
                projectileLength = 0f;
            }
        }

        private static void Postfix(AmmoRackModel __instance, RackKind __state)
        {
            RackAssets.Capture(__instance); // the replay's shell model uses the rack projectile's mesh and material
            try { RackArt.Note(__instance); } catch { }
            bool necked = false;
            try
            {
                var rack = __instance.GetComponent<AmmoRack>() ?? __instance.GetComponentInParent<AmmoRack>();
                necked = __state != RackKind.Projectile && NeckedCase.IsNecked(rack?.shellSlotBlueprintSlot?.Blueprint);
            }
            catch { }
            // A magazine holds complete rounds, like a vanilla rack: both pieces stay drawn (only a necked case was
            // handled before, so a straight-cased round in a magazine lost its projectile).
            if ((__state == RackKind.Vanilla || __state == RackKind.Magazine) && !necked) return;
            try
            {
                var models = __instance.models;
                if (models == null) return;
                if (necked) { NeckedModels(models, __state); return; }
                for (int i = 0; i < models.Count; i++)
                {
                    var shell = models[i];
                    if (shell == null) continue;

                    if (__state == RackKind.Projectile)
                    {
                        if (shell.PropellantRenderer != null) shell.PropellantRenderer.enabled = false;
                        if (shell.ProjectileRenderer != null) shell.ProjectileRenderer.enabled = true;
                    }
                    else
                    {
                        if (shell.ProjectileRenderer != null) shell.ProjectileRenderer.enabled = false;
                        var filter = shell.PropellantMeshFilter;
                        if (filter != null) filter.sharedMesh = ChargeMesh.For(filter.sharedMesh);
                        if (shell.PropellantRenderer != null) shell.PropellantRenderer.enabled = true;
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Rack model update failed: {e}");
            }
        }
        /// <summary>
        /// Necked case (temporary low-poly model): the charge is drawn as a necked case as wide as the case
        /// body; in vanilla racks the projectile is narrowed back to calibre width.
        /// </summary>
        private static void NeckedModels(Il2CppSystem.Collections.Generic.List<AmmoRackModel.ShellModel> models, RackKind kind)
        {
            for (int i = 0; i < models.Count; i++)
            {
                var shell = models[i];
                if (shell == null) continue;
                var filter = shell.PropellantMeshFilter;
                var mesh = filter?.sharedMesh;
                if (mesh == null) continue;
                var b = mesh.bounds;
                int axis = b.size.x > b.size.z * 1.25f && b.size.x >= b.size.y ? 0 : b.size.y > b.size.z * 1.25f && b.size.y > b.size.x ? 1 : 2;
                // Which end the projectile sits at: the neck goes there.
                int front = 1;
                try
                {
                    var p = shell.ProjectileRenderer;
                    if (p != null)
                    {
                        Vector3 local = filter.transform.InverseTransformPoint(p.bounds.center);
                        front = local[axis] >= b.center[axis] ? 1 : -1;
                    }
                }
                catch { }
                // Shares of the case length from the real case: the rack draws the case at its full length.
                float neck = 0.08f, shoulder = 0.06f;
                try
                {
                    var rack = shell.GetComponentInParent<AmmoRack>();
                    var slot = rack?.shellSlotBlueprintSlot?.Blueprint;
                    if (slot != null && slot.PropellantLength > 0)
                    {
                        var (_, s, n) = NeckedCase.Lengths(slot.Diameter, slot.PropellantLength);
                        neck = n / slot.PropellantLength;
                        shoulder = s / slot.PropellantLength;
                    }
                }
                catch { }
                filter.sharedMesh = NeckedCase.CaseMesh(mesh, neck, shoulder, front);
                if (shell.PropellantRenderer != null) shell.PropellantRenderer.enabled = true;
                if (kind == RackKind.Charge)
                {
                    if (shell.ProjectileRenderer != null) shell.ProjectileRenderer.enabled = false;
                }
                else
                {
                    var pf = shell.ProjectileMeshFilter;
                    if (pf != null && pf.sharedMesh != null) pf.sharedMesh = NeckedCase.SlimProjectile(pf.sharedMesh);
                    if (shell.ProjectileRenderer != null) shell.ProjectileRenderer.enabled = true;
                }
            }
        }
    }

    /// <summary>Procedural placeholder cylinder fitted to the bounds of the vanilla propellant mesh.</summary>
    internal static class ChargeMesh
    {
        private const int Segments = 20;
        private static readonly Dictionary<IntPtr, Mesh> BySource = new();
        private static readonly HashSet<IntPtr> Generated = new();
        private static Mesh _fallback;

        public static Mesh For(Mesh source)
        {
            if (source != null)
            {
                if (Generated.Contains(source.Pointer)) return source;
                if (BySource.TryGetValue(source.Pointer, out var cached) && cached != null) return cached;
                var mesh = Build(source.bounds);
                BySource[source.Pointer] = mesh;
                return mesh;
            }
            return _fallback ??= Build(new Bounds(new Vector3(0f, 0f, 0.5f), new Vector3(1f, 1f, 1f)));
        }

        private static Mesh Build(Bounds bounds)
        {
            var size = bounds.size;
            // Rounds lie along Z; only pick another axis if it is clearly the long one.
            int axis = 2;
            if (size.x > size.z * 1.25f && size.x >= size.y) axis = 0;
            else if (size.y > size.z * 1.25f && size.y > size.x) axis = 1;

            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            float radius = Mathf.Max(1e-4f, 0.5f * Mathf.Min(size[u], size[v]));
            float half = Mathf.Max(1e-4f, 0.5f * size[axis]);
            Vector3 c = bounds.center;

            Vector3 Point(float a, float b, float h)
            {
                var p = c;
                p[u] += a;
                p[v] += b;
                p[axis] += h;
                return p;
            }
            Vector3 Dir(float a, float b, float h)
            {
                var d = Vector3.zero;
                d[u] = a;
                d[v] = b;
                d[axis] = h;
                return d;
            }

            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // Side wall.
            for (int i = 0; i <= Segments; i++)
            {
                float t = (float)i / Segments;
                float ang = t * Mathf.PI * 2f;
                float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                verts.Add(Point(ca * radius, sa * radius, -half)); normals.Add(Dir(ca, sa, 0)); uvs.Add(new Vector2(t, 0));
                verts.Add(Point(ca * radius, sa * radius, half)); normals.Add(Dir(ca, sa, 0)); uvs.Add(new Vector2(t, 1));
            }
            for (int i = 0; i < Segments; i++)
            {
                int a = i * 2, b = a + 1, n = a + 2, m = a + 3;
                tris.Add(a); tris.Add(n); tris.Add(b);
                tris.Add(b); tris.Add(n); tris.Add(m);
            }

            // End caps.
            foreach (float sign in new[] { -1f, 1f })
            {
                int centre = verts.Count;
                verts.Add(Point(0, 0, sign * half)); normals.Add(Dir(0, 0, sign)); uvs.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i <= Segments; i++)
                {
                    float ang = (float)i / Segments * Mathf.PI * 2f;
                    float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                    verts.Add(Point(ca * radius, sa * radius, sign * half));
                    normals.Add(Dir(0, 0, sign));
                    uvs.Add(new Vector2(0.5f + 0.5f * ca, 0.5f + 0.5f * sa));
                }
                for (int i = 0; i < Segments; i++)
                {
                    int a = centre + 1 + i, b = a + 1;
                    if (sign > 0) { tris.Add(centre); tris.Add(a); tris.Add(b); }
                    else { tris.Add(centre); tris.Add(b); tris.Add(a); }
                }
            }

            // (u, v, axis) is always a cyclic permutation of (x, y, z), so the winding above is
            // clockwise seen from outside (Unity's front face) for every axis choice.
            var mesh = new Mesh { name = "AmmoOverhaul_ChargeCylinder" };
            mesh.vertices = verts.ToArray();
            mesh.normals = normals.ToArray();
            mesh.uv = uvs.ToArray();
            mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Generated.Add(mesh.Pointer);
            return mesh;
        }
    }
    /// <summary>
    /// Necked cases: the rack model lays its rounds out from the blueprint's shell size. Make sure the
    /// round's width there is the case body's (wider than the calibre), so neighbours do not overlap.
    /// </summary>
    [HarmonyPatch(typeof(AmmoRackModel), nameof(AmmoRackModel.Build))]
    internal static class RackModelLayoutPatch
    {
        private static readonly HashSet<string> logged = new();

        private static void Prefix(AmmoRackModel __instance, ref AmmoRackModelBlueprint modelBlueprint)
        {
            try
            {
                var rack = __instance.GetComponent<AmmoRack>() ?? __instance.GetComponentInParent<AmmoRack>();
                var slot = rack?.shellSlotBlueprintSlot?.Blueprint;
                if (slot == null || slot.Diameter <= 0) return;
                var kind = RackKinds.Of(rack);
                bool necked = kind != RackKind.Projectile && NeckedCase.IsNecked(slot);
                Vector3 size = modelBlueprint.shellSize, before = size;
                float cal = slot.Diameter, width = NeckedCase.RackWidthMm(slot);
                // Units: whichever of mm or m the calibre shows up in.
                float unit = Math.Abs(Math.Min(size.x, Math.Min(size.y, size.z)) - cal) < Math.Abs(Math.Min(size.x, Math.Min(size.y, size.z)) - cal / 1000f) ? 1f : 0.001f;
                if (necked)
                    for (int k = 0; k < 3; k++)
                        if (size[k] < width * unit * 0.99f && size[k] <= cal * unit * 1.05f) size[k] = width * unit; // the two widths, not the length
                modelBlueprint.shellSize = size;
                string key = $"{rack.name}:{before}:{size}:{modelBlueprint.spacing}";
                if (logged.Add(key))
                    Plugin.Verb($"Rack model {kind}{(necked ? " necked" : "")}: shell size {before} -> {size}, spacing {modelBlueprint.spacing}, padding {modelBlueprint.padding}, " +
                                $"capacity {modelBlueprint.capacity}, propellant {modelBlueprint.propellantLength} (calibre {cal} mm, case body {width} mm).");
            }
            catch (Exception e) { Plugin.Verb($"Rack model layout check failed: {e.Message}"); }
        }
    }
}