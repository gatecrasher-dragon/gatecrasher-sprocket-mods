using System;
using Sprocket.Vehicles;

namespace AmmoOverhaul
{
    /// <summary>
    /// The Launcher part: a copy of the vanilla cannon part (same "cannon" component types, so the
    /// game, crew, sights, racks and AI treat it as an ordinary cannon) under its own GUID and name.
    /// A cannon is a Launcher when the vehicle object it belongs to was made from that part.
    /// </summary>
    internal static class Launchers
    {
        public const string PartGuid = "d44d7114-dc8e-473d-9e32-fbce6c979182";
        public const string PartName = "launcher";

        /// <summary>Shell slot blueprints that belong to Launchers (seen in the designer or when built).</summary>
        public static readonly System.Collections.Generic.HashSet<IntPtr> Slots = new();
        private static readonly System.Collections.Generic.Dictionary<IntPtr, Sprocket.Vehicles.Cannons.Cannon> slotCannons = new();

        public static void NoteSlot(Sprocket.Vehicles.Cannons.Cannon cannon)
        {
            try
            {
                var slot = cannon?.ShellBlueprint;
                if (slot == null) return;
                Slots.Add(slot.Pointer);
                slotCannons[slot.Pointer] = cannon;
            }
            catch { }
        }

        /// <summary>True if the Launcher using this shell slot is built for a guided missile (tandem allowed).</summary>
        public static bool SlotIsGuided(IntPtr slot)
        {
            if (!slotCannons.TryGetValue(slot, out var cannon) || cannon == null || cannon.WasCollected) return false;
            return LauncherRuntime.SettingsOf(cannon).Guidance != Guidance.Rocket;
        }

        /// <summary>The Launcher using this shell slot, once its barrel has been built.</summary>
        public static Sprocket.Vehicles.Cannons.Cannon CannonOfSlot(IntPtr slot) =>
            slotCannons.TryGetValue(slot, out var c) && c != null && !c.WasCollected ? c : null;

        public static bool IsLauncherGuid(string guid) =>
            !string.IsNullOrEmpty(guid) && string.Equals(guid, PartGuid, StringComparison.OrdinalIgnoreCase);

        /// <summary>True if this component (a cannon or any of its parts) belongs to a Launcher part.</summary>
        public static bool Is(VehicleComponent component)
        {
            if (component == null) return false;
            try
            {
                var obj = component.VehicleObject;
                if (obj != null && IsLauncherGuid(obj.GUID)) return true;
                // A cannon is built from sub-parts (breech, barrel, segments) that are vehicle objects of
                // their own: look up the whole chain for the Launcher part.
                var chain = component.GetComponentsInParent<VehicleObject>(true);
                if (chain != null)
                    foreach (var o in chain)
                        if (o != null && IsLauncherGuid(o.GUID)) return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static readonly System.Collections.Generic.HashSet<IntPtr> described = new();

        /// <summary>Once per component: which part GUIDs the editor sees (to check Launcher detection).</summary>
        public static void Describe(VehicleComponent component)
        {
            try
            {
                if (component == null || !described.Add(component.Pointer)) return;
                var sb = new System.Text.StringBuilder();
                var own = component.VehicleObject;
                sb.Append($"Cannon editor: component '{component.name}', own object {own?.GUID ?? "<none>"}; chain:");
                var chain = component.GetComponentsInParent<VehicleObject>(true);
                if (chain != null) foreach (var o in chain) sb.Append($" '{o?.name}' {o?.GUID};");
                sb.Append($" -> Launcher: {Is(component)}.");
                Plugin.Logger.LogInfo(sb.ToString());
                LauncherLog.Info(sb.ToString());
            }
            catch (Exception e) { Plugin.Logger.LogInfo($"Cannon editor: part check failed ({e.Message})."); }
        }
    }
}
