using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Properties;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.AmmunitionStorage.Editor;
using UnityEngine;

namespace AmmoOverhaul
{
    /// <summary>
    /// Spare magazines. When a vehicle has a Magazine for a shell size, every ordinary ammo rack of that shell
    /// size carries full spare magazines (copies of that magazine) instead of loose rounds:
    ///  - magazines per rack = how many of the magazine's outer box fit in the rack's box, on each axis
    ///    (drums by their bounding box), in the magazine's own orientation;
    ///  - capacity (rounds) = magazines x the magazine's capacity, one ammunition type per rack as usual;
    ///  - mass = rounds + the magazine bodies (shell trays weigh nothing);
    ///  - the rack draws the magazines (bodies and rounds), and in battle hides a magazine once its rounds
    ///    are gone. The panel shows "Magazines".
    /// The autocannon's reload takes one magazine's worth of rounds from a rack (AutocannonFeed).
    /// </summary>
    internal static class MagazineSpares
    {
        internal sealed class Info
        {
            public Magazines.Layout Magazine;
            public int Count;
            public string Key;
        }

        private static readonly Dictionary<IntPtr, Info> infos = new();

        internal static Info Of(AmmoRack rack)
        {
            try { return rack != null && infos.TryGetValue(rack.Pointer, out var i) ? i : null; } catch { return null; }
        }

        internal static string UsedKey(AmmoRack rack) => Of(rack)?.Key;

        /// <summary>The vehicle's Magazine for this rack's shell size, if any.</summary>
        internal static AmmoRack MagazineFor(AmmoRack rack)
        {
            try
            {
                var root = rack?.VehicleRoot;
                if (root == null) return null;
                int size = rack.ShellSizeBlueprintID;
                foreach (var r in root.GetComponentsInChildren<AmmoRack>(true))
                    if (r != null && r.Pointer != rack.Pointer && r.ShellSizeBlueprintID == size && Magazines.IsMagazine(r)) return r;
            }
            catch { }
            return null;
        }

        /// <summary>AmmoRack.Build postfix for an ordinary rack. True if the rack carries spare magazines.</summary>
        internal static bool Apply(AmmoRack rack, ShellSlotBlueprint slot, float perRoundKg)
        {
            var magazine = MagazineFor(rack);
            if (magazine == null)
            {
                if (infos.Remove(rack.Pointer)) Magazines.RemoveBodies(rack);
                return false;
            }
            var l = Magazines.LayoutFor(magazine, slot);
            var bp = rack.Blueprint;
            if (l == null || bp == null) return false;

            Vector3 box = new(bp.Width / 1000f, bp.Height / 1000f, bp.Length / 1000f), m = l.Size;
            int nx = Math.Max(0, (int)MathF.Floor(box.x / m.x + 1e-3f));
            int ny = Math.Max(0, (int)MathF.Floor(box.y / m.y + 1e-3f));
            int nz = Math.Max(0, (int)MathF.Floor(box.z / m.z + 1e-3f));
            int count = nx * ny * nz;

            // Bottom layer first, so the top layer is the first to empty (the game hides the highest rounds first).
            var offsets = new List<Vector3>(count);
            for (int j = 0; j < ny; j++)
                for (int k = 0; k < nz; k++)
                    for (int i = 0; i < nx; i++)
                        offsets.Add(new Vector3(-nx * m.x / 2f + m.x / 2f + i * m.x, j * m.y, -nz * m.z / 2f + m.z / 2f + k * m.z));

            int rounds = count * l.Capacity;
            try
            {
                rack.capacity = rounds;
                rack.SetMass(rounds * perRoundKg + count * l.BodyMassKg, MassType.Ammunition);
            }
            catch (Exception e) { Plugin.Verb($"Spare magazine rack update failed: {e.Message}"); }
            infos[rack.Pointer] = new Info { Magazine = l, Count = count, Key = l.Key };
            try { Magazines.ApplyModel(rack, l, offsets); }
            catch (Exception e) { Plugin.Logger.LogError($"Spare magazine model failed: {e}"); }
            Plugin.Verb($"Spare magazine rack: {count} magazine(s) ({nx} x {ny} x {nz}) of {l.Capacity} = {rounds} rounds, " +
                        $"{rounds * perRoundKg + count * l.BodyMassKg:0.#} kg.");
            return true;
        }

        /// <summary>Mass shown in the rack panel for a magazine or spare rack (null: not one).</summary>
        internal static float? PanelMass(AmmoRack rack, ShellSlotBlueprint slot)
        {
            if (rack == null || slot == null) return null;
            int ammo = AmmoCapacity.AmmoTypeOf(rack, slot);
            float each = RackMassPatch.PerPiece(RackKind.Vanilla, slot, ammo);
            int capacity = Math.Max(0, rack.Capacity);
            if (Magazines.IsMagazine(rack))
            {
                var l = Magazines.LayoutOf(rack);
                return capacity * each + (l?.BodyMassKg ?? 0f);
            }
            var info = Of(rack);
            if (info == null) return null;
            return capacity * each + info.Count * info.Magazine.BodyMassKg;
        }
    }

    /// <summary>Rack panel: "Magazines" for a spare rack, and the mass with the magazine bodies.</summary>
    [HarmonyPatch(typeof(AmmoRackProperties), nameof(AmmoRackProperties.OnRebuild))]
    internal static class SpareRackPanelRebuildPatch
    {
        internal static readonly Dictionary<IntPtr, AmmoRack> Racks = new();

        private static void Postfix(AmmoRackProperties __instance, VehicleComponent component)
        {
            try
            {
                var rack = component?.TryCast<AmmoRack>();
                if (rack == null) return;
                Racks[__instance.Pointer] = rack;
                var mass = SpareRackMass(__instance, rack);
                if (mass.HasValue && __instance.Mass != null) __instance.Mass.Value = mass.Value;
            }
            catch (Exception e) { Plugin.Verb($"Spare rack panel update failed: {e.Message}"); }
        }

        private static float? SpareRackMass(AmmoRackProperties props, AmmoRack rack)
        {
            ShellSlotBlueprint slot = null;
            var target = props.Target;
            if (target == null || !props.blueprintSource.TryGetBlueprint(target.ShellSlotBlueprintID, out slot) || slot == null) return null;
            return MagazineSpares.PanelMass(rack, slot);
        }
    }

    [HarmonyPatch(typeof(AmmoRackProperties), nameof(AmmoRackProperties.OnGUI))]
    internal static class SpareRackPanelGuiPatch
    {
        private static readonly Dictionary<IntPtr, StringProperty> rows = new();

        private static void Postfix(AmmoRackProperties __instance, IGUILayout layout)
        {
            try
            {
                if (!SpareRackPanelRebuildPatch.Racks.TryGetValue(__instance.Pointer, out var rack) || rack == null) return;
                var info = MagazineSpares.Of(rack);
                if (info == null) return;
                if (!rows.TryGetValue(__instance.Pointer, out var row))
                    rows[__instance.Pointer] = row = new StringProperty("Magazines", "", "");
                row.Value = info.Count.ToString();
                new IGUIElementDrawer(layout.Pointer).Readonly(row);
            }
            catch (Exception e) { Plugin.Verb($"Spare rack panel row failed: {e.Message}"); }
        }
    }
}
